using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ChapterDB;

/// <summary>A newer release of this plugin for this server's Jellyfin line, from chapterdb.net's release index.</summary>
public sealed record UpdateInfo(
    string Version,
    string BuildVersion,
    string? Date,
    IReadOnlyList<string> Notes,
    string? ReleaseUrl);

/// <summary>What the settings page shows: this build, its Jellyfin line and the newer release, if any.</summary>
public sealed record UpdateView(
    string Current,
    string Line,
    UpdateInfo? Update,
    DateTimeOffset? CheckedAt,
    string DownloadPage);

/// <summary>Looks for a newer release in the public release index (a plain GET of a public JSON file: no API key,
/// no identifiers, no headers of its own). At most once a day from the scheduled runs, and when the settings page
/// opens (at most once an hour). Offline or any other failure: nothing happens, and nothing is ever disabled.</summary>
internal sealed class UpdateCheck
{
    internal const string IndexUrl = "https://chapterdb.net/downloads/plugins.json";
    internal const string DownloadPage = "https://chapterdb.net/integrations/downloads#jellyfin";
    internal const int MaxNotes = 8;

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly Func<HttpClient> _http;
    private readonly string _folder;
    private readonly Version _current;
    private readonly Func<DateTimeOffset> _now;
    private readonly ILogger _logger;

    internal UpdateCheck(Func<HttpClient> http, string folder, Version current, ILogger logger, Func<DateTimeOffset>? now = null)
    {
        _http = http;
        _folder = folder;
        _current = current;
        _logger = logger;
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>The check for the running plugin (the real server), or null when the plugin isn't loaded.</summary>
    internal static UpdateCheck? ForPlugin(IHttpClientFactory factory, ILogger logger)
        => Plugin.Instance is { } plugin
            ? new UpdateCheck(() => factory.CreateClient(PluginServiceRegistrator.HttpClientName), plugin.DataFolderPath,
                typeof(Plugin).Assembly.GetName().Version ?? new Version(0, 0), logger)
            : null;

    /// <summary>"10.10", "10.11" or "12": the fourth version number names the Jellyfin line (JellyfinTarget.props).</summary>
    internal static string LineOf(Version version) => version.Revision switch
    {
        10 => "10.10",
        11 => "10.11",
        12 => "12",
        var r => r.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>Starts the daily check without waiting for it; never throws.</summary>
    internal void StartDaily()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await GetAsync(TimeSpan.FromHours(24), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug("ChapterDB: update check skipped ({Error})", ex.GetType().Name);
            }
        });
    }

    /// <summary>The saved result when it is younger than <paramref name="maxAge"/>, otherwise a fresh check.</summary>
    internal async Task<UpdateView> GetAsync(TimeSpan maxAge, CancellationToken ct)
    {
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var saved = Load();
            var now = _now();
            if (saved.CheckedAt is not { } at || now - at >= maxAge || at > now)
            {
                saved.CheckedAt = now; // also after a failure: at most one attempt per interval
                string? body = await FetchAsync(ct).ConfigureAwait(false);
                if (body is not null)
                {
                    saved.Update = Parse(body, _current);
                }

                if (saved.Update is { } found && found.BuildVersion != saved.Logged)
                {
                    saved.Logged = found.BuildVersion;
                    _logger.LogInformation(
                        "ChapterDB: plugin update available: {Version} (this is {Current}). Dashboard → Plugins → Catalog offers it; what's new: {Url}",
                        found.Version, _current, found.ReleaseUrl ?? DownloadPage);
                }

                Save(saved);
            }

            var update = saved.Update is { } u && Version.TryParse(u.BuildVersion, out var v) && v > _current ? u : null;
            return new UpdateView(_current.ToString(), LineOf(_current), update, saved.CheckedAt, DownloadPage);
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<string?> FetchAsync(CancellationToken ct)
    {
        try
        {
            using var http = _http();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var request = new HttpRequestMessage(HttpMethod.Get, IndexUrl);
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
    }

    /// <summary>The newest stable release for this build's Jellyfin line that is newer than <paramref name="current"/>;
    /// null when there is none or the index can't be read.</summary>
    internal static UpdateInfo? Parse(string? body, Version current)
    {
        if (string.IsNullOrEmpty(body) || body.Length > 1024 * 1024)
        {
            return null;
        }

        string line = LineOf(current);
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("plugins", out var plugins) || plugins.ValueKind != JsonValueKind.Object
                || !plugins.TryGetProperty("jellyfin", out var plugin) || plugin.ValueKind != JsonValueKind.Object
                || !plugin.TryGetProperty("releases", out var releases) || releases.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            (Version Build, UpdateInfo Info)? best = null;
            foreach (var release in releases.EnumerateArray())
            {
                if (release.ValueKind != JsonValueKind.Object
                    || (release.TryGetProperty("prerelease", out var pre) && pre.ValueKind != JsonValueKind.False)
                    || Str(release, "version") is not { } name || !Version.TryParse(name, out _)
                    || !release.TryGetProperty("builds", out var builds) || builds.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var b in builds.EnumerateArray())
                {
                    if (b.ValueKind != JsonValueKind.Object || Str(b, "line") != line
                        || Str(b, "version") is not { } bv || !Version.TryParse(bv, out var build) || build <= current
                        || (best is { } x && build <= x.Build))
                    {
                        continue;
                    }

                    best = (build, new UpdateInfo(name, build.ToString(), DateOf(release), NotesOf(release), ReleaseUrlOf(release)));
                }
            }

            return best?.Info;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A link to the release on GitHub (chapterdb's repositories) or on chapterdb.net; anything else is dropped.</summary>
    internal static bool IsTrustedReleaseUrl(string? url)
        => url is not null && url.Length <= 300 && Uri.TryCreate(url, UriKind.Absolute, out var u)
            && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && string.IsNullOrEmpty(u.UserInfo)
            && ((string.Equals(u.Host, "github.com", StringComparison.OrdinalIgnoreCase) && u.AbsolutePath.StartsWith("/chapterdb/", StringComparison.OrdinalIgnoreCase))
                || string.Equals(u.Host, "chapterdb.net", StringComparison.OrdinalIgnoreCase));

    private static string? ReleaseUrlOf(JsonElement release) => Str(release, "url") is { } url && IsTrustedReleaseUrl(url) ? url : null;

    private static string? DateOf(JsonElement release)
        => Str(release, "date") is { } d && DateOnly.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

    private static List<string> NotesOf(JsonElement release)
    {
        var notes = new List<string>();
        if (release.TryGetProperty("notes", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var n in list.EnumerateArray())
            {
                string text = n.ValueKind == JsonValueKind.String ? UpgradeOffers.Clean(n.GetString()) : string.Empty;
                if (text.Length > 0 && notes.Count < MaxNotes)
                {
                    notes.Add(text);
                }
            }
        }

        return notes;
    }

    private static string? Str(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal sealed class Saved
    {
        [JsonPropertyName("checkedAt")] public DateTimeOffset? CheckedAt { get; set; }

        [JsonPropertyName("update")] public UpdateInfo? Update { get; set; }

        /// <summary>The newer version already logged, so the log says it once, not every day.</summary>
        [JsonPropertyName("logged")] public string? Logged { get; set; }
    }

    private string PathOf() => Path.Combine(_folder, "update.json");

    internal Saved Load()
    {
        try
        {
            return JsonSerializer.Deserialize<Saved>(File.ReadAllText(PathOf()), Json) ?? new Saved();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new Saved();
        }
    }

    private void Save(Saved saved)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            string path = PathOf(), tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(saved, Json));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug("ChapterDB: could not save the update check ({Error})", ex.GetType().Name);
        }
    }
}
