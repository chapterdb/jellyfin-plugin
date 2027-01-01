using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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

internal sealed class ChapterDbLimitException(string scope)
    : ChapterDbException($"ChapterDB paused {scope} requests until a later scan")
{
    public string Scope { get; } = scope;
}

/// <summary>Talks to POST /v1/match.</summary>
public sealed class ChapterDbClient
{
    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    private readonly Uri _matchUri;
    private readonly Uri _submitUri;
    private readonly string _apiKey;

    public ChapterDbClient(HttpClient http, string baseUrl, string apiKey)
    {
        _http = http;
        string url = baseUrl.Trim();
        if (!url.Contains("://", StringComparison.Ordinal))
        {
            url = "http://" + url; // a bare host means plain HTTP, as in the other ChapterDB clients
        }

        var root = new Uri(url.TrimEnd('/') + "/");
        _matchUri = new Uri(root, "v1/match");
        _submitUri = new Uri(root, "v1/chapter-sets");
        _apiKey = apiKey;
    }

    /// <summary>Returns null when ChapterDB has nothing for this file.</summary>
    public async Task<MatchResponse?> MatchAsync(MatchRequest request, CancellationToken ct)
    {
        using var response = await SendAsync(_matchUri, request, "read", ct).ConfigureAwait(false);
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
        using var response = await SendAsync(_submitUri, payload, "submit", ct).ConfigureAwait(false);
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

    private async Task<HttpResponseMessage> SendAsync<T>(Uri uri, T body, string scope, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = JsonContent.Create(body, options: Json),
            };
            message.Headers.Add("X-API-Key", _apiKey);
            message.Headers.UserAgent.ParseAdd("jellyfin-plugin-chapterdb/0.6.1");
            // Reads `confidence` and applies only exact matches without asking; other matches
            // become suggestions the administrator confirms one by one (manual selection).
            message.Headers.Add("X-ChapterDB-Capabilities", "match-confidence, match-candidates");

            var response = await _http.SendAsync(message, ct).ConfigureAwait(false);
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
                    response.Dispose();
                    throw new ChapterDbLimitException(scope);
                }

                response.Dispose();
                await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                continue;
            }

            if ((int)response.StatusCode >= 500 && attempt < 3)
            {
                response.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct).ConfigureAwait(false);
                continue;
            }

            return response;
        }
    }
}
