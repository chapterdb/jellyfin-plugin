using System.Text;
using System.Text.Json;

namespace Jellyfin.Plugin.ChapterDB;

/// <summary>The upgrade offer a ChapterDB server may attach to a 429 for the monthly allowance or the read burst
/// limit (<c>upgrade</c> in the JSON body). <see cref="Url"/> is set only when it points at chapterdb.net or at the
/// configured server's own origin, so the settings page may show it as a link.</summary>
public sealed record UpgradeOffer(string Message, string? Url);

internal static class UpgradeOffers
{
    internal const int MaxLength = 300;
    private const string Public = "https://chapterdb.net";

    /// <summary>The offer in a 429 body, or null: old servers send none, and anything malformed counts as none.</summary>
    internal static UpgradeOffer? Parse(string? body, Uri? server)
    {
        if (string.IsNullOrEmpty(body) || body.Length > 64 * 1024)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("upgrade", out var up) || up.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var next = up.TryGetProperty("next", out var n) && n.ValueKind == JsonValueKind.Object ? n : (JsonElement?)null;
            string? url = new[] { next is { } x ? Str(x, "url") : null, Str(up, "url"), Str(up, "plans_url") }
                .FirstOrDefault(u => u is not null && IsTrusted(u, server)); // an untrusted link is neither linked nor written into the message
            string message = Clean(Str(up, "message"));
            if (message.Length == 0)
            {
                message = Build(up, next, url);
            }

            return message.Length == 0 ? null : new UpgradeOffer(message, url);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Build(JsonElement up, JsonElement? next, string? url)
    {
        var line = new StringBuilder("ChapterDB ");
        line.Append(Str(up, "scope") == "month" ? "monthly allowance used" : "read limit reached");
        if (Int(up, "used") is { } used && Int(up, "allowance") is { } allowance)
        {
            line.Append(FormattableString.Invariant($" ({used:N0}/{allowance:N0})"));
        }

        string name = next is { } x ? Clean(Str(x, "name")) : string.Empty;
        long? monthly = next is { } y ? Int(y, "monthly") : null;
        string price = next is { } z ? Clean(Str(z, "price")) : string.Empty;
        if (name.Length > 0 && monthly is { } m)
        {
            line.Append(FormattableString.Invariant($". {name} gives {m:N0}/month"));
            if (price.Length > 0)
            {
                line.Append(" for ").Append(price);
            }
        }
        else if (name.Length > 0)
        {
            line.Append(". Next plan: ").Append(name);
        }
        else if (url is null)
        {
            return string.Empty; // nothing to offer
        }
        else
        {
            line.Append(". Compare plans");
        }

        if (url is not null)
        {
            line.Append(": ").Append(url);
        }

        return Clean(line.ToString());
    }

    /// <summary>Text only: control characters become spaces, runs of white space collapse, at most 300 characters.</summary>
    internal static string Clean(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var text = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            text.Append(char.IsControl(c) ? ' ' : c);
        }

        string cleaned = string.Join(' ', text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return cleaned.Length > MaxLength ? cleaned[..MaxLength] : cleaned;
    }

    /// <summary>https://chapterdb.net/..., or the configured server's own scheme, host and port.</summary>
    internal static bool IsTrusted(string url, Uri? server)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !string.IsNullOrEmpty(u.UserInfo))
        {
            return false;
        }

        if (u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && string.Equals(u.Host, "chapterdb.net", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return server is not null && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            && Uri.Compare(u, server, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
    }

    internal static string PlansFallback => Public + "/membership";

    private static bool IsWebUrl(string? value)
        => value is not null && value.Length <= MaxLength && !value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            && Uri.TryCreate(value, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);

    private static string? Str(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Int(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) && n >= 0 ? n : null;
}

/// <summary>Logs the upgrade offer once per run, however many requests hit the limit.</summary>
internal sealed class UpgradeNotice
{
    internal UpgradeOffer? Shown { get; private set; }

    /// <summary>True the first time an offer arrives in this run (log it then); false afterwards or without one.</summary>
    internal bool Offer(UpgradeOffer? offer)
    {
        if (offer is null || Shown is not null)
        {
            return false;
        }

        Shown = offer;
        return true;
    }
}
