using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.ChapterDB;

/// <summary>
/// Derives a release's source and edition from its file path, inside Jellyfin.
/// Only the labels are sent. Every ChapterDB client derives the same labels;
/// the cases are in Jellyfin.Plugin.ChapterDB.Tests/Fixtures/release-labels.json. Only words after the year or SxxEyy
/// marker count, so "Washington DC" or "Uncut Gems" in a title are ignored.
/// </summary>
public static partial class ReleaseLabel
{
    private static readonly HashSet<string> Disc = new() { "bluray", "bdrip", "brrip", "bdremux", "remux", "bdmv", "bd25", "bd50" };
    private static readonly HashSet<string> Uhd = new() { "uhd", "2160p", "4k" };
    private static readonly HashSet<string> WebRip = new() { "webrip" };
    private static readonly HashSet<string> Web = new() { "webdl", "web", "amzn", "nf", "dsnp", "hmax", "atvp", "hulu", "pcok", "itunes" };
    private static readonly HashSet<string> Tv = new() { "hdtv", "pdtv", "dsr", "tvrip", "hdtvrip" };
    private static readonly HashSet<string> Dvd = new() { "dvd", "dvdrip", "dvd5", "dvd9" };

    private static readonly (string[][] Phrases, string Label)[] Editions =
    {
        (new[] { new[] { "directors", "cut" }, new[] { "director", "cut" }, new[] { "dc" } }, "Director's Cut"),
        (new[] { new[] { "final", "cut" } }, "Final Cut"),
        (new[] { new[] { "extended" } }, "Extended"),
        (new[] { new[] { "ultimate" } }, "Ultimate"),
        (new[] { new[] { "unrated" } }, "Unrated"),
        (new[] { new[] { "uncut" } }, "Uncut"),
        (new[] { new[] { "theatrical" } }, "Theatrical"),
        (new[] { new[] { "special", "edition" } }, "Special Edition"),
        (new[] { new[] { "imax" } }, "IMAX"),
    };

    [GeneratedRegex(@"\{edition-([^}]+)\}", RegexOptions.IgnoreCase)]
    private static partial Regex EditionTag();

    [GeneratedRegex(@"^(19|20)\d\d$")]
    private static partial Regex Year();

    [GeneratedRegex(@"^(s\d{1,3}e\d{1,4}|\d{1,2}x\d{1,3})$")]
    private static partial Regex Episode();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonWord();

    [GeneratedRegex(@"\.[A-Za-z0-9]{2,4}$")]
    private static partial Regex Extension();

    public static (string? Source, string? Edition) Derive(string path)
    {
        var segments = path.Split('/', '\\').Where(s => s.Length > 0).ToArray();
        string baseName = segments.Length > 0 ? segments[^1] : string.Empty;
        string parent = segments.Length > 1 ? segments[^2] : string.Empty;
        string stem = Extension().Replace(baseName, string.Empty);

        var stemWords = Tokens(stem);
        var parentWords = Tokens(parent);
        string? source = Source(stemWords) ?? Source(parentWords);
        string? edition = Tag(stem) ?? Tag(parent) ?? Edition(stemWords) ?? Edition(parentWords);
        return (source, edition);
    }

    private static List<string> Tokens(string name)
    {
        var words = NonWord().Split(name.ToLowerInvariant().Replace("'", string.Empty))
            .Where(w => w.Length > 0).ToList();
        int anchor = -1;
        for (int i = 0; i < words.Count; i++)
        {
            if (Year().IsMatch(words[i]) || Episode().IsMatch(words[i]))
            {
                anchor = i;
            }
        }

        return words.Skip(anchor + 1).ToList();
    }

    private static bool Has(List<string> words, string[] seq)
    {
        for (int i = 0; i + seq.Length <= words.Count; i++)
        {
            if (seq.Select((s, j) => words[i + j] == s).All(x => x))
            {
                return true;
            }
        }

        return false;
    }

    private static string? Source(List<string> words)
    {
        var set = new HashSet<string>(words);
        bool disc = set.Overlaps(Disc) || Has(words, new[] { "blu", "ray" });
        if (disc)
        {
            return set.Overlaps(Uhd) ? "uhd-bluray" : "bluray";
        }

        if (set.Overlaps(WebRip) || Has(words, new[] { "web", "rip" }))
        {
            return "webrip";
        }

        if (set.Overlaps(Web))
        {
            return "web-dl";
        }

        if (set.Overlaps(Tv))
        {
            return "tv";
        }

        return set.Overlaps(Dvd) ? "dvd" : null;
    }

    private static string? Tag(string name)
    {
        var m = EditionTag().Match(name);
        if (!m.Success)
        {
            return null;
        }

        string tag = string.Join(' ', m.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (tag.Length > 50)
        {
            tag = tag[..50];
        }

        return tag.Any(char.IsAsciiLetter) ? tag : null;
    }

    private static string? Edition(List<string> words)
    {
        foreach (var (phrases, label) in Editions)
        {
            if (phrases.Any(p => Has(words, p)))
            {
                return label;
            }
        }

        return null;
    }
}
