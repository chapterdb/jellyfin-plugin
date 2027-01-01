using System.Text.Json;

namespace Jellyfin.Plugin.ChapterDB;

/// <summary>One plan from the server's public GET /v1/membership: API units a month and the price (none for free).</summary>
public sealed record Plan(
    string Tier,
    long Monthly,
    long? PriceCents);

/// <summary>The plans line on the settings page. Numbers always come from the server, never from the plugin.</summary>
public sealed record Plans(
    string Currency,
    IReadOnlyList<Plan> Tiers,
    string Url)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static (string Server, DateTimeOffset Until, Plans? Value)? _cache;

    /// <summary>Cached for an hour (a failure for five minutes), so opening the page doesn't ask every time.
    /// Sends no API key. Null when the server doesn't answer or doesn't offer plans.</summary>
    internal static async Task<Plans?> FetchAsync(IHttpClientFactory factory, string apiUrl, CancellationToken ct)
    {
        Uri root;
        try
        {
            root = ChapterDbClient.NormalizeUrl(apiUrl);
        }
        catch (Exception ex) when (ex is UriFormatException or ChapterDbConfigException)
        {
            return null;
        }

        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (_cache is { } c && c.Server == root.AbsoluteUri && c.Until > now)
            {
                return c.Value;
            }

            Plans? plans = null;
            try
            {
                using var http = factory.CreateClient(PluginServiceRegistrator.HttpClientName);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                using var response = await http.GetAsync(new Uri(root, "v1/membership"), timeout.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    plans = Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                plans = null;
            }

            _cache = (root.AbsoluteUri, now + (plans is null ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(1)), plans);
            return plans;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Plans from a /v1/membership body, cheapest first; null when it has none.</summary>
    internal static Plans? Parse(string? body)
    {
        if (string.IsNullOrEmpty(body))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("tiers", out var tiers) || tiers.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var prices = root.TryGetProperty("prices", out var p) && p.ValueKind == JsonValueKind.Object ? p : (JsonElement?)null;
            var list = new List<Plan>();
            foreach (var tier in tiers.EnumerateObject())
            {
                if (tier.Value.ValueKind != JsonValueKind.Object || tier.Name.Length is 0 or > 40
                    || !tier.Value.TryGetProperty("monthly", out var m) || m.ValueKind != JsonValueKind.Number || !m.TryGetInt64(out long monthly) || monthly <= 0)
                {
                    continue;
                }

                long? price = prices is { } pr && pr.TryGetProperty(tier.Name, out var c) && c.ValueKind == JsonValueKind.Number
                    && c.TryGetInt64(out long cents) && cents >= 0 ? cents : null;
                list.Add(new Plan(UpgradeOffers.Clean(tier.Name), monthly, price));
            }

            string currency = root.TryGetProperty("currency", out var cur) && cur.ValueKind == JsonValueKind.String
                ? UpgradeOffers.Clean(cur.GetString()) : "USD";
            return list.Count == 0 ? null
                : new Plans(currency.Length is > 0 and <= 8 ? currency : "USD", list.OrderBy(t => t.Monthly).ToList(), UpgradeOffers.PlansFallback);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
