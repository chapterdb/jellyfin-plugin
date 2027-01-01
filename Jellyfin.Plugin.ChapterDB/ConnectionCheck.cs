using Jellyfin.Plugin.ChapterDB.Configuration;

namespace Jellyfin.Plugin.ChapterDB;

/// <summary>The result of the settings page's "Test connection". Never contains the key.</summary>
public sealed record ConnectionResult(bool Ok, string? Url, bool Https, string Message, string? Username,
    string? KeyName, IReadOnlyList<string> Scopes, IReadOnlyList<string> Warnings, QuotaSnapshot? Quota);

/// <summary>An estimate of the plugin's steady monthly use, from what the last lookups returned.</summary>
public sealed record UsageEstimate(int TrackedFiles, int FilesWithAnswers, int FilesWithoutAnswers,
    int CorrectionCheckDays, double UnitsPerMonth, string Explanation);

public sealed record StatusView(RunStatus LastRun, UsageEstimate Estimate, bool Configured, string? Url);

internal static class ConnectionCheck
{
    /// <summary>Calls GET /v1/keys/current, which uses none of the account's allowance.</summary>
    internal static async Task<ConnectionResult> RunAsync(HttpClient http, string? url, string? key,
        PluginConfiguration config, CancellationToken ct)
    {
        ChapterDbClient client;
        try
        {
            client = new ChapterDbClient(http, url ?? string.Empty, key ?? string.Empty);
        }
        catch (ChapterDbConfigException ex)
        {
            return Fail(null, false, ex.Message);
        }

        string root = client.Root.ToString();
        bool https = client.Root.Scheme == "https";
        if (string.IsNullOrWhiteSpace(key))
        {
            return Fail(root, https, "No API key saved. Create one on your ChapterDB account page, paste it here and save.");
        }

        try
        {
            var info = await client.CheckKeyAsync(ct).ConfigureAwait(false);
            var scopes = info.Scopes ?? [];
            var warnings = new List<string>();
            if (!https)
            {
                warnings.Add("The connection is not encrypted (http): the API key travels in clear text. Use https unless this is a server on your own network.");
            }

            if (config.EnrichLibrary && !scopes.Contains("read"))
            {
                warnings.Add("The key has no \"read\" scope, so it cannot look up chapters. Create a key with read access.");
            }

            if (config.ShareChapters && !scopes.Contains("submit"))
            {
                warnings.Add("Contributing is on but the key has no \"submit\" scope; sharing will be skipped.");
            }

            return new ConnectionResult(true, root, https, $"Connected as {info.Username} with key \"{info.KeyName}\".",
                info.Username, info.KeyName, scopes, warnings, client.Quota);
        }
        catch (ChapterDbAuthException)
        {
            return Fail(root, https, "ChapterDB did not accept this API key (it may be mistyped, revoked or expired).");
        }
        catch (ChapterDbException ex)
        {
            return Fail(root, https, ex.Message);
        }
        catch (HttpRequestException ex)
        {
            return Fail(root, https, $"Could not reach ChapterDB: {ex.Message}");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return Fail(root, https, "ChapterDB did not answer in time.");
        }
        catch (System.Text.Json.JsonException)
        {
            return Fail(root, https, "The server answered, but not like a ChapterDB server. Check the URL.");
        }
    }

    private static ConnectionResult Fail(string? url, bool https, string message)
        => new(false, url, https, message, null, null, [], [], null);

    internal static UsageEstimate Estimate(PluginState state, int correctionDays)
    {
        int answered = state.Files.Values.Count(r => r.LastCheckedAt is not null && r.LastLookupCharged);
        int unanswered = state.Files.Values.Count(r => r.LastCheckedAt is not null && !r.LastLookupCharged);
        double units = correctionDays <= 0 ? 0 : Math.Round(answered * 30.0 / correctionDays, 1);
        string explanation = correctionDays <= 0
            ? "Files with a ChapterDB answer are checked again only when the file or the lookup settings change, so an unchanged library uses no units. New files use one unit each when ChapterDB has chapters for them."
            : $"{answered} files with a ChapterDB answer are checked about every {correctionDays} days: about {units:0.#} units a month, plus one unit for each new file ChapterDB has chapters for. Lookups that find nothing use no units (within the daily allowance for them).";
        return new UsageEstimate(state.Files.Count, answered, unanswered, correctionDays, units, explanation);
    }
}
