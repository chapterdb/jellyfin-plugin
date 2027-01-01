using System.Text.Json;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.ChapterDB;

public sealed record AppliedChapterSet(long SetId, int Revision, string Digest, ChapterInfo[] OriginalChapters);

/// <summary>A skip marker from the applied ChapterDB set, served as a Jellyfin media segment.</summary>
public sealed record SkipSegment(string Kind, long StartMs, long EndMs);

/// <summary>A match ChapterDB offered that was not applied automatically (not an exact match):
/// waits for the administrator's decision. ExistingDigest is the item's chapter list when it
/// was offered; accepting is refused if that list changed since.</summary>
public sealed record StoredSuggestion(MatchResponse Match, string ExistingDigest, DateTimeOffset OfferedAt);

/// <summary>A chapter set the administrator rejected or undid: not offered or applied again
/// for this file until ChapterDB's set or its revision changes.</summary>
public sealed record DismissedChapterSet(long SetId, int Revision);

/// <summary>One fingerprint and its chapter provenance, stored in the plugin data folder.</summary>
public sealed class FileRecord
{
    public long Size { get; set; }
    public long ModifiedTicks { get; set; }
    public string Hash { get; set; } = string.Empty;
    public string? Path { get; set; }

    // Older state only has this flag. It cannot establish ownership of the chapter list.
    public bool AppliedFromChapterDb { get; set; }
    public AppliedChapterSet? Applied { get; set; }
    public SkipSegment[]? SkipSegments { get; set; }

    // A replacement can inherit stale Jellyfin metadata from the previous file at the same item ID.
    public string? PreviousFileChapterDigest { get; set; }
    public bool LegacyReplacement { get; set; }
    public DateTimeOffset? LastCheckedAt { get; set; }

    // The lookup settings in force at LastCheckedAt; a change forces a fresh check.
    public string? LastCheckedQuery { get; set; }

    // Consecutive lookups of this unchanged file that found nothing usable (drives the retry backoff).
    public int Misses { get; set; }

    public StoredSuggestion? Suggested { get; set; }

    public DismissedChapterSet? Dismissed { get; set; }

    // Embedded chapter starts found by probing this fingerprint; null until probed.
    public long[]? EmbeddedChapterStarts { get; set; }
    public string? SubmittedDigest { get; set; }
}

public sealed class PluginState
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private readonly string _path;

    private PluginState(string path, Dictionary<string, FileRecord> files)
    {
        _path = path;
        Files = files;
    }

    /// <summary>Keyed by Jellyfin item ID.</summary>
    public Dictionary<string, FileRecord> Files { get; }

    public static PluginState Load(string folder)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "state.json");
        try
        {
            if (File.Exists(path))
            {
                var files = JsonSerializer.Deserialize<Dictionary<string, FileRecord>>(File.ReadAllText(path), Json);
                return new PluginState(path, files ?? new());
            }
        }
        catch (JsonException)
        {
            // Corrupt state only costs a re-hash; start over.
        }

        return new PluginState(path, new());
    }

    public void Save()
    {
        string tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Files, Json));
        File.Move(tmp, _path, overwrite: true);
    }

    /// <summary>Fingerprint of the file, reusing the stored one while size and mtime are unchanged.</summary>
    public FileRecord Fingerprint(string itemId, string path)
    {
        var info = new FileInfo(path);
        long size = info.Length;
        long modified = info.LastWriteTimeUtc.Ticks;
        Files.TryGetValue(itemId, out var previous);
        if (previous is not null && previous.Size == size && previous.ModifiedTicks == modified
            && previous.Hash.Length == 16 && (previous.Path is null || previous.Path == path))
        {
            previous.Path = path;
            return previous;
        }

        string hash = OsHash.Compute(path);
        info.Refresh();
        if (size != info.Length || modified != info.LastWriteTimeUtc.Ticks)
        {
            throw new IOException("The media file changed while it was being fingerprinted");
        }

        var record = new FileRecord
        {
            Size = size,
            ModifiedTicks = modified,
            Hash = hash,
            Path = path,
            PreviousFileChapterDigest = previous?.Applied?.Digest ?? previous?.PreviousFileChapterDigest,
            LegacyReplacement = previous is { AppliedFromChapterDb: true } or { LegacyReplacement: true },
        };
        Files[itemId] = record;
        return record;
    }

    /// <summary>True while <paramref name="record"/> is still this item's fingerprint and the
    /// file's size and mtime still match it. Cheap: no re-hash.</summary>
    public bool IsCurrent(string itemId, string path, FileRecord record)
    {
        if (!Files.TryGetValue(itemId, out var stored) || !ReferenceEquals(stored, record) || record.Path != path)
        {
            return false;
        }

        var info = new FileInfo(path);
        return info.Exists && info.Length == record.Size && info.LastWriteTimeUtc.Ticks == record.ModifiedTicks;
    }
}
