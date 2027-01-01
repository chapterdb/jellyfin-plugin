using MediaBrowser.Controller;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ChapterDB.Api;

/// <summary>The settings page's API (Dashboard → Plugins → ChapterDB). Administrators only.
/// Suggestions, undo and status work on the plugin's local state and this server's chapters; only
/// TestConnection contacts ChapterDB (GET /v1/keys/current, which uses no allowance).</summary>
[ApiController]
[Route("ChapterDB")]
[Authorize(Policy = "RequiresElevation")]
public sealed class ChapterDbController : ControllerBase
{
    private readonly ChapterSync _sync;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger _logger;

    public ChapterDbController(ILibraryManager libraryManager, IItemRepository itemRepository, IChapterManager chapterManager,
        IHttpClientFactory httpClientFactory, ILogger<ChapterDbController> logger,
        IServerConfigurationManager serverConfiguration, ILocalizationManager localization, IMediaEncoder encoder,
        IMediaSegmentManager segmentManager)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _sync = new ChapterSync(libraryManager, itemRepository, chapterManager, httpClientFactory, logger,
            serverConfiguration, localization, encoder, segmentManager);
    }

    private static string Folder => Plugin.Instance?.DataFolderPath
        ?? throw new InvalidOperationException("The ChapterDB plugin is not loaded.");

    [HttpGet("Suggestions")]
    public Task<ActionResult<IReadOnlyList<SuggestionView>>> Suggestions() => Run(() => _sync.GetSuggestionsAsync(Folder));

    [HttpPost("Suggestions/{itemId}/Accept")]
    public Task<ActionResult<Outcome>> Accept(string itemId) => Decide(() => _sync.AcceptAsync(Folder, itemId));

    [HttpPost("Suggestions/{itemId}/Reject")]
    public Task<ActionResult<Outcome>> Reject(string itemId) => Decide(() => _sync.RejectAsync(Folder, itemId));

    [HttpGet("Applied")]
    public Task<ActionResult<IReadOnlyList<AppliedView>>> Applied() => Run(() => _sync.GetAppliedAsync(Folder));

    [HttpPost("Applied/{itemId}/Undo")]
    public Task<ActionResult<Outcome>> Undo(string itemId) => Decide(() => _sync.UndoAsync(Folder, itemId));

    /// <summary>Checks the URL and key. Values left empty fall back to the saved ones, so the page can
    /// test a key before saving it. The key is never sent back.</summary>
    [HttpPost("TestConnection")]
    public async Task<ActionResult<ConnectionResult>> TestConnection([FromBody] ConnectionTest? body, CancellationToken ct)
    {
        var config = Plugin.Instance?.Configuration ?? new Configuration.PluginConfiguration();
        string? url = string.IsNullOrWhiteSpace(body?.ApiUrl) ? config.ApiUrl : body.ApiUrl;
        string? key = string.IsNullOrWhiteSpace(body?.ApiKey) ? config.ApiKey : body.ApiKey.Trim();
        using var http = _httpClientFactory.CreateClient(PluginServiceRegistrator.HttpClientName);
        return Ok(await ConnectionCheck.RunAsync(http, url, key, config, ct).ConfigureAwait(false));
    }

    /// <summary>The last run, the last allowance headers ChapterDB sent, and the estimated monthly use.</summary>
    [HttpGet("Status")]
    public ActionResult<StatusView> Status()
    {
        var config = Plugin.Instance?.Configuration ?? new Configuration.PluginConfiguration();
        var state = StateSnapshot.For(Folder);
        var estimate = ConnectionCheck.Estimate(state.AsState(), config.CorrectionCheckDays);
        return Ok(new StatusView(RunStatus.Load(Folder), estimate, config.HasApiKey,
            string.IsNullOrWhiteSpace(config.ApiUrl) ? null : config.ApiUrl));
    }

    /// <summary>Whether chapterdb.net lists a newer release for this Jellyfin line (checked at most once an hour from
    /// here, a plain GET of the public release index). Never fails: offline means "nothing known".</summary>
    [HttpGet("Update")]
    public async Task<ActionResult<UpdateView>> Update(CancellationToken ct)
    {
        var check = UpdateCheck.ForPlugin(_httpClientFactory, _logger)
            ?? throw new InvalidOperationException("The ChapterDB plugin is not loaded.");
        return Ok(await check.GetAsync(TimeSpan.FromHours(1), ct).ConfigureAwait(false));
    }

    /// <summary>The server's public plans (GET /v1/membership, no API key sent), for the settings page.</summary>
    [HttpGet("Plans")]
    public async Task<ActionResult<Plans>> GetPlans(CancellationToken ct)
    {
        string? apiUrl = Plugin.Instance?.Configuration?.ApiUrl;
        var plans = await Plans.FetchAsync(_httpClientFactory, apiUrl ?? string.Empty, ct).ConfigureAwait(false);
        return plans is null ? NotFound() : Ok(plans);
    }

    /// <summary>Replaces the saved API key, or removes it when the key is empty.</summary>
    [HttpPost("ApiKey")]
    public ActionResult<Outcome> SetApiKey([FromBody] ConnectionTest? body)
    {
        var plugin = Plugin.Instance ?? throw new InvalidOperationException("The ChapterDB plugin is not loaded.");
        plugin.SetApiKey(body?.ApiKey);
        return Ok(new Outcome(plugin.Configuration.HasApiKey ? "API key saved." : "API key removed."));
    }

    public sealed record ConnectionTest(string? ApiUrl, string? ApiKey);

    public sealed record Outcome(string Message);

    private async Task<ActionResult<Outcome>> Decide(Func<Task<string>> action)
        => await Run(async () => new Outcome(await action().ConfigureAwait(false))).ConfigureAwait(false);

    private async Task<ActionResult<T>> Run<T>(Func<Task<T>> action)
    {
        try
        {
            return Ok(await action().ConfigureAwait(false));
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new Outcome(ex.Message));
        }
    }
}
