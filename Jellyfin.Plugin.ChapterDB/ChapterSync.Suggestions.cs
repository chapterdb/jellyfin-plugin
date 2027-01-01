using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ChapterDB;

/// <summary>One entry of a chapter list as the suggestions page shows it. Kind is "chapter" or
/// the skip-marker type ChapterDB sent (intro, credits, recap, preview).</summary>
public sealed record ChapterView(long StartMs, long? EndMs, string? Name, string Kind);

/// <summary>A suggestion with the item's current chapters beside the proposed ones.</summary>
public sealed record SuggestionView(string ItemId, string Name, long SetId, int Revision, string Match,
    string? Compatibility, string? Confidence, string? Content, string Explanation, DateTimeOffset OfferedAt,
    bool Stale, IReadOnlyList<ChapterView> Existing, IReadOnlyList<ChapterView> Proposed);

/// <summary>Chapters the plugin applied; CanUndo while they are unchanged since.</summary>
public sealed record AppliedView(string ItemId, string Name, long SetId, int Revision, int Chapters,
    int OriginalChapters, bool CanUndo);

/// <summary>The administrator's decisions about matches that were not applied automatically
/// view, compare, accept, reject (until ChapterDB's set changes) and
/// undo. Chapters the user or the file provided are never replaced: suggestions exist only for
/// items whose chapters are empty, Jellyfin's generated placeholders or ChapterDB's own.</summary>
public sealed partial class ChapterSync
{
    internal const string BusyMessage = "A ChapterDB run is in progress; try again when it finishes.";

    public Task<IReadOnlyList<SuggestionView>> GetSuggestionsAsync(string folder) => Locked(folder, false, Suggestions);

    public Task<string> AcceptAsync(string folder, string itemId) => Locked(folder, true, s => Accept(s, itemId));

    public Task<string> RejectAsync(string folder, string itemId) => Locked(folder, true, s => Reject(s, itemId));

    public Task<IReadOnlyList<AppliedView>> GetAppliedAsync(string folder) => Locked(folder, false, Applied);

    public Task<string> UndoAsync(string folder, string itemId) => Locked(folder, true, s => Undo(s, itemId));

    private async Task<T> Locked<T>(string folder, bool save, Func<PluginState, T> action)
    {
        // Same lock as library runs: never edit the state file or chapters while a run is using them.
        if (!await RunLock.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false))
        {
            throw new InvalidOperationException(BusyMessage);
        }

        try
        {
            var state = PluginState.Load(folder);
            var result = action(state);
            if (save)
            {
                state.Save();
                // Accept and undo change which skip buttons apply; the segment provider reads state.json,
                // so Jellyfin's stored segments are refreshed after it is saved (as after a library run).
                await RefreshAndClearAsync(state, CancellationToken.None).ConfigureAwait(false);
            }

            return result;
        }
        finally
        {
            RunLock.Release();
        }
    }

    internal IReadOnlyList<SuggestionView> Suggestions(PluginState state)
    {
        var views = new List<SuggestionView>();
        foreach (var (id, record) in state.Files)
        {
            if (record.Suggested is not { } s || ItemFor(id) is not { } item)
            {
                continue;
            }

            var existing = _jellyfin.GetChapters(item);
            bool stale = item.Path is null || !state.IsCurrent(id, item.Path, record)
                || ChapterDigest(existing) != s.ExistingDigest;
            views.Add(new SuggestionView(id, item.Name ?? id, s.Match.ChapterSet?.Id ?? 0, s.Match.SourceRevision,
                s.Match.Match, s.Match.TargetCompatibility, s.Match.Confidence, s.Match.Content, Explain(s.Match),
                s.OfferedAt, stale,
                existing.Select(c => new ChapterView(c.StartPositionTicks / TicksPerMs, null, c.Name, "chapter")).ToList(),
                (s.Match.Chapters ?? []).Where(c => c?.StartMs is not null)
                    .Select(c => new ChapterView(c!.StartMs!.Value, c.EndMs, c.Name, c.Kind ?? "chapter")).ToList()));
        }

        return views.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal string Accept(PluginState state, string itemId)
    {
        if (!state.Files.TryGetValue(itemId, out var record) || record.Suggested is not { } s)
        {
            return "No suggestion for this item.";
        }

        if (ItemFor(itemId) is not { Path: not null, RunTimeTicks: > 0 } item || !state.IsCurrent(itemId, item.Path, record))
        {
            record.Suggested = null;
            return "The file changed since; it will be looked up again.";
        }

        var current = _jellyfin.GetChapters(item);
        if (ChapterDigest(current) != s.ExistingDigest)
        {
            record.Suggested = null;
            return "The item's chapters changed since the suggestion; nothing was applied.";
        }

        if (NavigationChapters(s.Match, item.RunTimeTicks!.Value) is not { } chapters)
        {
            record.Suggested = null;
            return "These chapters don't fit this file; nothing was applied.";
        }

        string digest = ChapterDigest(chapters);
        _jellyfin.SaveChapters(item, chapters);
        record.Applied = new AppliedChapterSet(s.Match.ChapterSet!.Id, s.Match.SourceRevision, digest,
            record.Applied?.OriginalChapters ?? current.ToArray());
        record.Suggested = null;
        record.Dismissed = null;
        record.MarkerSet = null; // the applied set's own markers take over
        record.PreviousFileChapterDigest = null;
        record.LegacyReplacement = false;
        SetSkipSegments(record, item, item.RunTimeTicks is > 0 ? SkipSegments(s.Match, item.RunTimeTicks.Value) : null);
        _logger.LogInformation("ChapterDB: applied {Count} chapters to {Name} after confirmation ({Match}, {Confidence})",
            chapters.Count, item.Name, s.Match.Match, s.Match.Confidence);
        return "Applied.";
    }

    internal string Reject(PluginState state, string itemId)
    {
        if (!state.Files.TryGetValue(itemId, out var record) || record.Suggested is not { } s)
        {
            return "No suggestion for this item.";
        }

        record.Dismissed = new DismissedChapterSet(s.Match.ChapterSet?.Id ?? 0, s.Match.SourceRevision);
        record.Suggested = null;
        return "Rejected. It won't be offered again unless ChapterDB's chapters for it change.";
    }

    internal IReadOnlyList<AppliedView> Applied(PluginState state)
    {
        var views = new List<AppliedView>();
        foreach (var (id, record) in state.Files)
        {
            if (record.Applied is not { } a || ItemFor(id) is not { } item)
            {
                continue;
            }

            var current = _jellyfin.GetChapters(item);
            views.Add(new AppliedView(id, item.Name ?? id, a.SetId, a.Revision, current.Count, a.OriginalChapters.Length,
                ChapterDigest(current) == a.Digest && item.Path is not null && state.IsCurrent(id, item.Path, record)));
        }

        return views.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal string Undo(PluginState state, string itemId)
    {
        if (!state.Files.TryGetValue(itemId, out var record) || record.Applied is not { } a || ItemFor(itemId) is not { } item)
        {
            return "Nothing applied by ChapterDB for this item.";
        }

        // The saved chapters belong to the file ChapterDB applied to; never put them on a replacement.
        if (item.Path is null || !state.IsCurrent(itemId, item.Path, record))
        {
            return "The file was replaced since ChapterDB applied its chapters; nothing was restored.";
        }

        if (ChapterDigest(_jellyfin.GetChapters(item)) != a.Digest)
        {
            return "The chapters were edited since ChapterDB applied them; left as they are.";
        }

        // Back to what the item had before: no chapters or Jellyfin's generated ones.
        _jellyfin.SaveChapters(item, a.OriginalChapters);
        record.Applied = null;
        record.Dismissed = new DismissedChapterSet(a.SetId, a.Revision);
        record.Suggested = null;
        SetSkipSegments(record, item, null);
        _logger.LogInformation("ChapterDB: undid its chapters for {Name}", item.Name);
        return "Undone. The item has its previous chapters again.";
    }

    private void SetSkipSegments(FileRecord record, BaseItem item, SkipSegment[]? segments)
    {
        if (!SameSegments(record.SkipSegments, segments))
        {
            record.SkipSegments = segments;
            QueueSegmentRefresh(record, item);
        }
    }

    private BaseItem? ItemFor(string itemId)
        => Guid.TryParseExact(itemId, "N", out var guid) ? _jellyfin.GetItem(guid) : null;

    private static string Explain(MatchResponse match)
    {
        string how = match.Match switch
        {
            "exact" => "This exact file is in ChapterDB.",
            "pal" => "Chapters from another copy of this title at PAL speed; the times are scaled to your file.",
            _ => "Chapters from another copy of this title with the same running time.",
        };
        string trust = match.Confidence switch
        {
            "exact" => string.Empty,
            "confirmed_compatible" => " A person confirmed that copy matches files like yours.",
            "high_confidence" => " High confidence: other copies agree on this chapter layout and none conflicts. Still compare before accepting.",
            "possible" => " Possible match: the layout couldn't be corroborated. Compare the times with your file before accepting.",
            _ => " Not rated (the ChapterDB server is older). Compare carefully.",
        };
        string names = match.Content switch
        {
            "descriptive" => " The chapters have scene names.",
            "structural" => " The chapters are named by structure (Opening, Part A, Ending), not by scene.",
            "placeholder" => " The chapters have no real names.",
            _ => string.Empty,
        };
        return how + trust + names;
    }
}
