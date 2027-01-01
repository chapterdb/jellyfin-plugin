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

/// <summary>The suggestions page's API (Dashboard → Plugins → ChapterDB). Administrators only.
/// Everything here works on the plugin's local state and this server's chapters; nothing is
/// sent to ChapterDB.</summary>
[ApiController]
[Route("ChapterDB")]
[Authorize(Policy = "RequiresElevation")]
public sealed class ChapterDbController : ControllerBase
{
    private readonly ChapterSync _sync;

    public ChapterDbController(ILibraryManager libraryManager, IItemRepository itemRepository, IChapterManager chapterManager,
        IHttpClientFactory httpClientFactory, ILogger<ChapterDbController> logger,
        IServerConfigurationManager serverConfiguration, ILocalizationManager localization, IMediaEncoder encoder,
        IMediaSegmentManager segmentManager)
    {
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
