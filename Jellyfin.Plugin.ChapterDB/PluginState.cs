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

/// <summary>The ChapterDB set whose skip markers this file uses while keeping its own chapters
/// (or having none ChapterDB could supply).</summary>
public sealed record MarkerSource(long SetId, int Revision);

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

    // Skip markers taken from ChapterDB without its chapters; SkipSegments holds them.
    public MarkerSource? MarkerSet { get; set; }

    // The last lookup returned a chapter set (and so used a unit); drives the usage estimate.
    public bool LastLookupCharged { get; set; }

    // Set whenever this item's skip markers changed (or it replaced a file that had some) and Jellyfin's
    // stored segments must be refreshed. Saved, and cleared only after Jellyfin's segment providers ran
    // for the item, so a cancelled, failed or crashed run can't leave stale skip buttons behind.
    // Stored under its 0.7 pre-release name.
    [System.Text.Json.Serialization.JsonPropertyName("ReplacedWithSegments")]
    public bool SegmentRefreshPending { get; set; }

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

    /// <summary>Set when state.json could not be read and the backup (or an empty state) was used.</summary>
    public string? LoadProblem { get; private init; }

    internal static PluginState InMemory(IReadOnlyDictionary<string, FileRecord> files)
        => new(string.Empty, new Dictionary<string, FileRecord>(files));

    public static PluginState Load(string folder)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "state.json");
        if (!File.Exists(path))
        {
            return new PluginState(path, new());
        }

        if (TryRead(path) is { } files)
        {
            return new PluginState(path, files);
        }

        // Keep the unreadable file for inspection, then fall back to the copy of the last run's start.
        string kept = path + ".corrupt";
        try
        {
            File.Copy(path, kept, overwrite: true);
        }
        catch (IOException)
        {
        }

        var backup = TryRead(path + ".bak");
        return new PluginState(path, backup ?? new())
        {
            LoadProblem = backup is null
                ? $"state.json could not be read (kept as {Path.GetFileName(kept)}); starting again: files are fingerprinted and looked up again, and earlier rejections and undo history are lost."
                : $"state.json could not be read (kept as {Path.GetFileName(kept)}); using the backup from the start of the previous run.",
        };
    }

    private static Dictionary<string, FileRecord>? TryRead(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, FileRecord>>(File.ReadAllText(path), Json) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Save()
    {
        string tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Files, Json));
        File.Move(tmp, _path, overwrite: true);
    }

    /// <summary>Copies the state as it is on disk to state.json.bak (once per run, before changes).</summary>
    public void Backup()
    {
        if (File.Exists(_path) && LoadProblem is null)
        {
            File.Copy(_path, _path + ".bak", overwrite: true);
        }
    }

    /// <summary>Forgets items that are no longer in the library. Only after a run that saw every item.</summary>
    public int Prune(IReadOnlySet<string> itemIds)
    {
        var gone = Files.Keys.Where(id => !itemIds.Contains(id)).ToList();
        gone.ForEach(id => Files.Remove(id));
        return gone.Count;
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
            // Still pending if the file is replaced again before the last refresh succeeded.
            SegmentRefreshPending = previous is { SkipSegments.Length: > 0 } or { SegmentRefreshPending: true },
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
