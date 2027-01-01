using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.ChapterDB;

public sealed record TitleQuery(
    [property: JsonPropertyName("media_type")] string MediaType,
    [property: JsonPropertyName("tmdb_id")] int? TmdbId,
    [property: JsonPropertyName("tvdb_id")] int? TvdbId,
    [property: JsonPropertyName("anilist_id")] int? AnilistId,
    [property: JsonPropertyName("season")] int? Season,
    [property: JsonPropertyName("episode")] int? Episode,
    [property: JsonPropertyName("episode_tvdb_id")] int? EpisodeTvdbId = null,
    [property: JsonPropertyName("episode_tmdb_id")] int? EpisodeTmdbId = null,
    [property: JsonPropertyName("episode_imdb_id")] string? EpisodeImdbId = null);

public sealed record MatchRequest(
    [property: JsonPropertyName("file_hash")] string FileHash,
    [property: JsonPropertyName("file_size")] long FileSize,
    [property: JsonPropertyName("duration_ms")] long DurationMs,
    [property: JsonPropertyName("title")] TitleQuery? Title,
    [property: JsonPropertyName("include_pending")] bool IncludePending,
    [property: JsonPropertyName("allow_approximate")] bool AllowApproximate = false)
{
    [JsonPropertyName("hash_algo")]
    public string HashAlgo => "oshash";
}

public sealed record SubmitTitle(
    [property: JsonPropertyName("media_type")] string MediaType,
    [property: JsonPropertyName("tmdb_id")] int? TmdbId,
    [property: JsonPropertyName("tvdb_id")] int? TvdbId,
    [property: JsonPropertyName("anilist_id")] int? AnilistId,
    [property: JsonPropertyName("season")] int? Season,
    [property: JsonPropertyName("episode")] int? Episode,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("year")] int? Year,
    [property: JsonPropertyName("episode_tvdb_id")] int? EpisodeTvdbId = null,
    [property: JsonPropertyName("episode_tmdb_id")] int? EpisodeTmdbId = null,
    [property: JsonPropertyName("episode_imdb_id")] string? EpisodeImdbId = null);

public sealed record SubmitRelease(
    [property: JsonPropertyName("file_hash")] string FileHash,
    [property: JsonPropertyName("file_size")] long FileSize,
    [property: JsonPropertyName("duration_ms")] long DurationMs,
    [property: JsonPropertyName("source")] string? Source,
    [property: JsonPropertyName("edition")] string? Edition)
{
    [JsonPropertyName("hash_algo")]
    public string HashAlgo => "oshash";
}

public sealed record SubmitChapter(
    [property: JsonPropertyName("start_ms")] long StartMs,
    [property: JsonPropertyName("name")] string? Name);

/// <summary>Everything the plugin sends when sharing: IDs, fingerprint,
/// size, duration, derived labels and chapter timings. No paths or names of files.</summary>
public sealed record SubmitPayload(
    [property: JsonPropertyName("title")] SubmitTitle Title,
    [property: JsonPropertyName("release")] SubmitRelease Release,
    [property: JsonPropertyName("chapters")] IReadOnlyList<SubmitChapter> Chapters,
    // The chapters come from the file's own chapter track; the server records only an explicit declaration.
    [property: JsonPropertyName("source_kind")] string SourceKind = "embedded");

/// <summary>The fields <see cref="SubmitPayload"/> had before source_kind, in the same order and names: the
/// plugin's record of what it already shared hashes these, so the hash stays what it was.</summary>
public sealed record SharedDigest(
    [property: JsonPropertyName("title")] SubmitTitle Title,
    [property: JsonPropertyName("release")] SubmitRelease Release,
    [property: JsonPropertyName("chapters")] IReadOnlyList<SubmitChapter> Chapters);

public sealed class MatchedChapter
{
    [JsonPropertyName("start_ms")]
    public long? StartMs { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("kind")]
    public string? Kind { get; set; }

    /// <summary>End of a skip marker (intro, recap, credits, preview); null for plain chapters.</summary>
    [JsonPropertyName("end_ms")]
    public long? EndMs { get; set; }
}

public sealed class MatchResponse
{
    [JsonPropertyName("match")]
    public string Match { get; set; } = string.Empty;

    [JsonPropertyName("scale")]
    public double Scale { get; set; }

    [JsonPropertyName("target_compatibility")]
    public string? TargetCompatibility { get; set; }

    /// <summary>exact, confirmed_compatible, high_confidence or possible; absent on older servers.</summary>
    [JsonPropertyName("confidence")]
    public string? Confidence { get; set; }

    /// <summary>The server's classification of the set: descriptive, structural, placeholder,
    /// markers_only or too_few_chapters; absent on older servers.</summary>
    [JsonPropertyName("content")]
    public string? Content { get; set; }

    [JsonPropertyName("source_revision")]
    public int SourceRevision { get; set; }

    [JsonPropertyName("chapter_set")]
    public MatchedChapterSet? ChapterSet { get; set; }

    [JsonPropertyName("chapters")]
    public List<MatchedChapter?>? Chapters { get; set; }
}

public sealed record MatchedChapterSet([property: JsonPropertyName("id")] long Id);

public class ChapterDbException : Exception
{
    public ChapterDbException(string message)
        : base(message)
    {
    }
}

internal sealed class ChapterDbMatchConflictException() : ChapterDbException("ChapterDB reported conflicting file or title identity.");

/// <summary>The key was refused for one scope. Lookups and sharing fail independently.</summary>
public sealed class ChapterDbAuthException : ChapterDbException
{
    public ChapterDbAuthException(string message, string scope)
        : base(message)
    {
        Scope = scope;
    }

    public string Scope { get; }
}

/// <summary>The configured URL cannot work as it is (e.g. the server answers with a redirect):
/// every request would fail the same way, so the run stops.</summary>
public sealed class ChapterDbConfigException(string message) : ChapterDbException(message);

/// <summary>What GET /v1/keys/current says about the key (free: uses no allowance).</summary>
public sealed record KeyInfo(
    [property: JsonPropertyName("username")] string? Username,
    [property: JsonPropertyName("key_name")] string? KeyName,
    [property: JsonPropertyName("scopes")] IReadOnlyList<string>? Scopes);

/// <summary>The allowance headers of the latest metered response (X-RateLimit-*).</summary>
public sealed record QuotaSnapshot(long? Limit, long? Remaining, string? Reset, string? Window, DateTimeOffset SeenAt);

internal sealed class ChapterDbLimitException(string scope, UpgradeOffer? upgrade = null)
    : ChapterDbException($"ChapterDB paused {scope} requests until a later scan")
{
    public string Scope { get; } = scope;

    /// <summary>The server's upgrade offer for this limit (newer servers only).</summary>
    public UpgradeOffer? Upgrade { get; } = upgrade;
}

/// <summary>Talks to POST /v1/match, POST /v1/chapter-sets and GET /v1/keys/current.
/// One instance per run: it counts requests and remembers identical lookups for that run.</summary>
public sealed class ChapterDbClient
{
    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static readonly string UserAgent = "jellyfin-plugin-chapterdb/"
        + (typeof(ChapterDbClient).Assembly.GetName().Version?.ToString() ?? "0");

    private readonly HttpClient _http;
    private readonly Uri _matchUri;
    private readonly Uri _submitUri;
    private readonly Uri _keyUri;
    private readonly string _apiKey;
    private readonly Dictionary<string, MatchResponse?> _matches = new(StringComparer.Ordinal);

    public ChapterDbClient(HttpClient http, string baseUrl, string apiKey)
    {
        _http = http;
        Root = NormalizeUrl(baseUrl);
        _matchUri = new Uri(Root, "v1/match");
        _submitUri = new Uri(Root, "v1/chapter-sets");
        _keyUri = new Uri(Root, "v1/keys/current");
        _apiKey = apiKey;
    }

    /// <summary>The API root every request goes to.</summary>
    public Uri Root { get; }

    /// <summary>HTTP requests sent (retries included).</summary>
    public int Requests { get; private set; }

    /// <summary>Lookups answered with a chapter set: one unit of the allowance each.</summary>
    public int ChargedLookups { get; private set; }

    /// <summary>Lookups answered with nothing (free within the daily file-miss allowance).</summary>
    public int Misses { get; private set; }

    /// <summary>Lookups answered from this run's memory because an identical one was already sent.</summary>
    public int Reused { get; private set; }

    public QuotaSnapshot? Quota { get; private set; }

    /// <summary>Adds https:// to a bare host name and makes sure the URL ends with a slash.</summary>
    public static Uri NormalizeUrl(string? baseUrl)
    {
        string url = string.IsNullOrWhiteSpace(baseUrl) ? Configuration.PluginConfiguration.DefaultApiUrl : baseUrl.Trim();
        if (!url.Contains("://", StringComparison.Ordinal))
        {
            url = "https://" + url;
        }

        if (!Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var root) || root.Scheme is not ("https" or "http"))
        {
            throw new ChapterDbConfigException("The ChapterDB URL is not a valid http(s) address.");
        }

        return root;
    }

    /// <summary>Returns null when ChapterDB has nothing for this file. An identical lookup in the same
    /// run (the same file in two libraries, say) is answered from memory instead of asked again.</summary>
    public async Task<MatchResponse?> MatchAsync(MatchRequest request, CancellationToken ct)
    {
        string key = JsonSerializer.Serialize(request, Json);
        if (_matches.TryGetValue(key, out var known))
        {
            Reused++;
            return known;
        }

        var match = await LookUpAsync(request, ct).ConfigureAwait(false);
        _matches[key] = match;
        if (match is null)
        {
            Misses++;
        }
        else
        {
            ChargedLookups++;
        }

        return match;
    }

    private async Task<MatchResponse?> LookUpAsync(MatchRequest request, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post, _matchUri, request, "read", ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            var error = await response.Content.ReadFromJsonAsync<MatchError>(Json, ct).ConfigureAwait(false);
            if (error?.Detail == "No chapters for this file")
            {
                return null;
            }
        }

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            throw new ChapterDbMatchConflictException();
        }

        EnsureOk(response);
        return await response.Content.ReadFromJsonAsync<MatchResponse>(Json, ct).ConfigureAwait(false)
            ?? throw new ChapterDbException("ChapterDB returned an empty match response");
    }

    private sealed record MatchError([property: JsonPropertyName("detail")] string? Detail);

    /// <summary>Returns the outcome: created, confirmed, already_submitted,
    /// rejected (422: invalid input) or conflict (409).</summary>
    public async Task<string> SubmitAsync(SubmitPayload payload, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post, _submitUri, payload, "submit", ct).ConfigureAwait(false);
        switch (response.StatusCode)
        {
            case HttpStatusCode.UnprocessableEntity:
                return "rejected";
            case HttpStatusCode.Conflict:
                return "conflict";
        }

        EnsureOk(response);
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
        return doc.RootElement.GetProperty("outcome").GetString() ?? "created";
    }

    /// <summary>Checks the key without using any allowance. Throws <see cref="ChapterDbAuthException"/>
    /// when ChapterDB does not accept it.</summary>
    public async Task<KeyInfo> CheckKeyAsync(CancellationToken ct)
    {
        using var response = await SendAsync<object?>(HttpMethod.Get, _keyUri, null, "key", ct).ConfigureAwait(false);
        EnsureOk(response);
        return await response.Content.ReadFromJsonAsync<KeyInfo>(Json, ct).ConfigureAwait(false)
            ?? throw new ChapterDbException("ChapterDB returned an empty answer");
    }

    private static void EnsureOk(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new ChapterDbException($"ChapterDB returned HTTP {(int)response.StatusCode}");
        }
    }

    internal static TimeSpan GetThrottleDelay(RetryConditionHeaderValue? retryAfter, DateTimeOffset now)
    {
        var delay = retryAfter?.Delta ?? (retryAfter?.Date is { } date ? date - now : TimeSpan.FromSeconds(5));
        return TimeSpan.FromTicks(Math.Max(delay.Ticks, 0));
    }

    /// <summary>The upgrade offer in a 429 body that was already received (no further request); null without one.</summary>
    private async Task<UpgradeOffer?> ReadUpgradeAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return UpgradeOffers.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), Root);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or DecoderFallbackException)
        {
            return null;
        }
    }

    private void RememberQuota(HttpResponseMessage response)
    {
        static string? One(HttpResponseMessage r, string name)
            => r.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;
        string? limit = One(response, "X-RateLimit-Limit"), remaining = One(response, "X-RateLimit-Remaining");
        if (limit is null && remaining is null)
        {
            return;
        }

        Quota = new QuotaSnapshot(long.TryParse(limit, out var l) ? l : null, long.TryParse(remaining, out var r) ? r : null,
            One(response, "X-RateLimit-Reset"), One(response, "X-RateLimit-Window"), DateTimeOffset.UtcNow);
    }

    private async Task<HttpResponseMessage> SendAsync<T>(HttpMethod method, Uri uri, T? body, string scope, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            using var message = new HttpRequestMessage(method, uri);
            if (body is not null)
            {
                message.Content = JsonContent.Create(body, options: Json);
            }

            message.Headers.Add("X-API-Key", _apiKey);
            message.Headers.UserAgent.ParseAdd(UserAgent);
            // Reads `confidence` and applies only exact matches without asking; other matches
            // become suggestions the administrator confirms one by one (manual selection).
            message.Headers.Add("X-ChapterDB-Capabilities", "match-confidence, match-candidates");

            Requests++;
            var response = await _http.SendAsync(message, ct).ConfigureAwait(false);
            RememberQuota(response);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                // Redirects are never followed: the API key must not go to another address.
                string target = response.Headers.Location is { IsAbsoluteUri: true } to ? $" to {to.Scheme}://{to.Authority}" : string.Empty;
                int status = (int)response.StatusCode;
                response.Dispose();
                throw new ChapterDbConfigException(
                    $"ChapterDB returned HTTP {status}, a redirect{target}. Set the ChapterDB URL to the address it redirects to (usually https).");
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                response.Dispose();
                throw new ChapterDbAuthException($"ChapterDB rejected the API key for '{scope}'. Check the key and its scopes.", scope);
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter;
                var wait = GetThrottleDelay(retry, DateTimeOffset.UtcNow);
                if (attempt >= 5 || wait > TimeSpan.FromSeconds(60)
                    || (response.Headers.TryGetValues("X-RateLimit-Scope", out var scopes)
                        && scopes.Any(s => s is "day" or "month" or "file-miss")))
                {
                    var upgrade = await ReadUpgradeAsync(response, ct).ConfigureAwait(false);
                    response.Dispose();
                    throw new ChapterDbLimitException(scope, upgrade);
                }

                response.Dispose();
                await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                continue;
            }

            if ((int)response.StatusCode >= 500 && attempt < 4)
            {
                // 2, 4, then 8 seconds: a server that is restarting gets time to come back.
                response.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt)), ct).ConfigureAwait(false);
                continue;
            }

            return response;
        }
    }
}
