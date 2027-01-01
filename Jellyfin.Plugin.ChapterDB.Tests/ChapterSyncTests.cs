using System.Net;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.ChapterDB.Configuration;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

public sealed class ChapterSyncTests
{
    [Fact]
    public async Task ExhaustedLookupDoesNotRetractOrBlockSharing()
    {
        using var run = new SyncRun();
        run.Config.ShareChapters = true;
        run.Replies.Enqueue((HttpStatusCode.TooManyRequests, "{}"));
        var limit = await Assert.ThrowsAsync<ChapterDbLimitException>(() => run.ProcessAsync());
        Assert.Equal("read", limit.Scope);
        Assert.Null(run.Record.LastCheckedAt);
        Assert.Equal(0, run.Store.Writes);
        run.Config.EnrichLibrary = false;
        run.Store.Current = [At(0, "Opening"), At(49, "Finale")];
        run.Replies.Enqueue((HttpStatusCode.Created, """{"outcome":"created"}"""));
        await run.ProcessAsync();
        Assert.Equal("/v1/chapter-sets", run.Requests.Last().Route);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ModesSeparateMissingAndEmbeddedChapters(bool enrich, bool share)
    {
        using var run = new SyncRun();
        run.Config.EnrichLibrary = enrich;
        run.Config.ShareChapters = share;
        if (enrich) run.NotFound();
        await run.ProcessAsync();
        Assert.Equal(enrich ? 1 : 0, run.Requests.Count);
        if (enrich) Assert.Equal("/v1/match", run.Requests.Single().Route);
        run.Store.Current = [At(0, "Opening"), At(49, "Finale")];
        if (share) run.Replies.Enqueue((HttpStatusCode.Created, """{"outcome":"created"}"""));
        await run.ProcessAsync();
        await run.ProcessAsync();
        Assert.Equal(share ? 1 : 0, run.Requests.Count(r => r.Route == "/v1/chapter-sets"));
        Assert.Equal(0, run.Store.Writes);
    }

    [Theory]
    // Only exact matches apply without asking; approximate ones only
    // with the advanced option, and only when the server rates them high_confidence.
    [InlineData("runtime", "candidate", false, false, null, false)]
    [InlineData("runtime", "candidate", true, false, "high_confidence", false)]
    [InlineData("pal", "candidate", true, true, "possible", false)]
    [InlineData("pal", "confirmed", false, true, "confirmed_compatible", false)]
    [InlineData("runtime", "candidate", true, true, null, false)]
    [InlineData("runtime", "candidate", true, true, "high_confidence", true)]
    [InlineData("exact", "exact", false, false, "exact", true)]
    public async Task LookupSendsActualSizeAndAppliesOnlySafeMatches(string method, string compatibility, bool optIn,
        bool highConfidence, string? confidence, bool eligible)
    {
        using var run = new SyncRun();
        run.Config.AllowApproximateMatches = optIn;
        run.Config.AutoApplyHighConfidence = highConfidence;

        run.Match(method: method, compatibility: compatibility, confidence: confidence);
        await run.ProcessAsync();

        var request = Assert.Single(run.Requests).Body;
        Assert.Equal(32, request.GetProperty("file_size").GetInt64());
        Assert.Equal(optIn, request.GetProperty("allow_approximate").GetBoolean());
        Assert.Equal(123, request.GetProperty("title").GetProperty("tmdb_id").GetInt32());
        Assert.Equal(eligible ? 1 : 0, run.Store.Writes);
        if (eligible)
        {
            Assert.Equal(new[] { 0L, 40 * TimeSpan.TicksPerSecond }, run.Starts);
        }
    }

    [Theory]
    [InlineData("""[{"kind":"intro","start_ms":0,"end_ms":12000},{"kind":"credits","start_ms":85000,"end_ms":90000}]""")]
    [InlineData("""[{"kind":"chapter","start_ms":0},{"kind":"intro","start_ms":0,"end_ms":12000}]""")]
    [InlineData("""[{"kind":"chapter","start_ms":-1},{"kind":"chapter","start_ms":10000}]""")]
    [InlineData("""[{"kind":"chapter","start_ms":0},{"kind":"chapter","start_ms":90000}]""")]
    [InlineData("""[{"kind":"chapter","start_ms":0},{"kind":"chapter","start_ms":9223372036854775807}]""")]
    [InlineData("""[{"kind":"chapter","start_ms":10000},{"kind":"chapter","start_ms":0}]""")]
    [InlineData("""[{"kind":"chapter","start_ms":10000},{"kind":"chapter","start_ms":10000}]""")]
    [InlineData("""[{"kind":"chapter","start_ms":0},{"kind":"chapter","name":"Missing start"}]""")]
    public async Task InvalidOrdinaryListNeverWritesOrReportsAChapterFill(string chapters)
    {
        using var run = new SyncRun();
        run.Match(chapters);

        await run.ProcessAsync();

        Assert.Equal(0, run.Store.Writes);
        Assert.DoesNotContain("filled", run.Stats);
        Assert.Null(run.Record.Applied);
    }

    [Fact]
    public async Task ManagedChaptersFollowCorrectionsAndRetractWhenTheSourceIsUnavailable()
    {
        using var run = new SyncRun();
        run.Match();
        run.Match("""[{"kind":"chapter","start_ms":0,"name":"Corrected"},{"kind":"chapter","start_ms":50000}]""", 2);
        run.NotFound();

        await run.ProcessAsync();
        Assert.Equal(new[] { 0L, 40 * TimeSpan.TicksPerSecond }, run.Starts);
        Assert.Equal(81, run.Record.Applied?.SetId);
        Assert.Equal(1, run.Record.Applied?.Revision);
        Assert.NotNull(run.Record.Applied?.Digest);
        Assert.NotNull(run.Record.LastCheckedAt);
        run.ReloadState();

        await run.ProcessAsync();
        Assert.Equal(new[] { 0L, 50 * TimeSpan.TicksPerSecond }, run.Starts);
        Assert.Equal(2, run.Record.Applied?.Revision);
        run.ReloadState();

        await run.ProcessAsync();
        Assert.Empty(run.Store.Current);
        Assert.Null(run.Record.Applied);
        Assert.Contains("retracted", run.Stats);
    }

    [Fact]
    public async Task SkipSegmentChangesAreQueuedForAJellyfinRefresh()
    {
        using var run = new SyncRun();
        run.Match();
        run.NotFound();

        await run.ProcessAsync();
        Assert.Equal(2, run.Record.SkipSegments!.Length);
        Assert.Single(run.SegmentsChanged);  // segments appeared: Jellyfin must store them
        run.ReloadState();

        await run.ProcessAsync();
        Assert.Contains("retracted", run.Stats);
        Assert.Null(run.Record.SkipSegments);
        Assert.Single(run.SegmentsChanged);  // and gone: Jellyfin must drop its stored ones too (queued once)
        Assert.True(run.Record.SegmentRefreshPending); // saved until the refresh has run
    }

    [Fact]
    public void SegmentComparisonTreatsMissingAndEmptyAlike()
    {
        Assert.True(ChapterSync.SameSegments(null, []));
        Assert.False(ChapterSync.SameSegments([new SkipSegment("intro", 1, 2)], null));
        Assert.True(ChapterSync.SameSegments([new SkipSegment("intro", 1, 2)], [new SkipSegment("intro", 1, 2)]));
    }

    [Fact]
    public async Task InvalidRefreshResponseLeavesManagedChaptersAlone()
    {
        using var run = new SyncRun();
        run.Match();
        run.Match("""[{"kind":"intro","start_ms":0,"end_ms":10000}]""", 2);

        await run.ProcessAsync();
        await run.ProcessAsync();

        Assert.Equal(1, run.Store.Writes);
        Assert.Equal(1, run.Record.Applied?.Revision);
        Assert.DoesNotContain("retracted", run.Stats);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, """{"detail":"Not Found"}""")]
    [InlineData(HttpStatusCode.Conflict, """{"detail":"Contradictory identity"}""")]
    public async Task UnreliableLookupLeavesManagedChaptersAlone(HttpStatusCode status, string body)
    {
        using var run = new SyncRun();
        run.Match();
        run.Replies.Enqueue((status, body));

        await run.ProcessAsync();

        await Assert.ThrowsAnyAsync<ChapterDbException>(run.ProcessAsync);
        Assert.Equal(1, run.Store.Writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocalEditPreventsRetractionAndContribution(bool editDuringLookup)
    {
        using var run = new SyncRun();
        run.Config.ShareChapters = true;
        run.Match();
        run.NotFound();

        await run.ProcessAsync();
        Action edit = () => run.Store.Current = [At(5, "My only chapter")];
        if (editDuringLookup)
        {
            run.BeforeResponse = edit;
        }
        else
        {
            edit();
        }

        run.ReloadState();
        await run.ProcessAsync();

        Assert.Equal(editDuringLookup ? 2 : 1, run.Requests.Count);
        Assert.Equal("My only chapter", Assert.Single(run.Store.Current).Name);
        Assert.Equal(1, run.Store.Writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FileReplacementResetsProvenanceWithoutSharingStaleChapterDbData(bool newChapters)
    {
        using var run = new SyncRun();
        run.Config.ShareChapters = true;
        run.Match();
        await run.ProcessAsync();
        string originalHash = run.Record.Hash;
        run.ReloadState();
        var modified = File.GetLastWriteTimeUtc(run.Item.Path);
        File.WriteAllBytes(run.Item.Path, Enumerable.Repeat((byte)1, 32).ToArray());
        // Same size; the new mtime is what tells the cached fingerprint apart.
        File.SetLastWriteTimeUtc(run.Item.Path, modified.AddMinutes(1));

        if (newChapters)
        {
            run.Store.Current = [At(0, "New cut"), At(49, "New ending")];
            run.Replies.Enqueue((HttpStatusCode.Created, """{"outcome":"created"}"""));
        }
        else
        {
            run.NotFound();
        }

        await run.ProcessAsync();

        Assert.NotEqual(originalHash, run.Record.Hash);
        Assert.Null(run.Record.Applied);
        var submission = run.Requests[1];
        Assert.Equal(newChapters ? "/v1/chapter-sets" : "/v1/match", submission.Route);
        Assert.Equal(newChapters ? 2 : 0, run.Store.Current.Count);
    }

    [Fact]
    public async Task ReplacementWhileWaitingForMatchPreventsSavingTheOldTimeline()
    {
        using var run = new SyncRun();
        run.Match();
        run.BeforeResponse = () => File.WriteAllBytes(run.Item.Path, new byte[43]);

        await run.ProcessAsync();

        Assert.Equal(0, run.Store.Writes);
        Assert.Null(run.Record.Applied);
    }

    [Theory]
    [InlineData(30, false, 1, true)]
    [InlineData(30, true, 1, false)]
    [InlineData(29, false, 0, false)]
    public async Task OnlyTheConfiguredLocalizedPatternWithoutEmbeddedChaptersCanBeReplaced(
        long middleStart, bool embedded, int probes, bool replaced)
    {
        using var run = new SyncRun();
        run.Store.Current = [At(0, "Kapitel 1"), At(middleStart, "Kapitel 2"), At(60, "Kapitel 3")];
        run.ProbedChapters = embedded ? run.Store.Current.ToArray() : [];
        run.Match();
        run.NotFound();

        await run.ProcessAsync();

        Assert.Equal(probes, run.Probes);
        Assert.Equal(replaced ? 1 : 0, run.Store.Writes);
        if (replaced)
        {
            await run.ProcessAsync();
            Assert.Equal(new[] { "Kapitel 1", "Kapitel 2", "Kapitel 3" }, run.Store.Current.Select(c => c.Name));
        }
    }

    [Fact]
    public async Task ExistingLoneAuthoredChapterIsPreserved()
    {
        using var run = new SyncRun();
        run.Store.Current = [At(0, "A deliberate opening marker")];

        await run.ProcessAsync();

        Assert.Empty(run.Requests);
        Assert.Equal(0, run.Store.Writes);
    }

    [Fact]
    public async Task ReplaceAllMetadataWipeIsRefilled()
    {
        using var run = new SyncRun();
        run.Match();
        await run.ProcessAsync();
        run.ReloadState();

        // Jellyfin's "Refresh metadata -> Replace all" re-probes the file and saves its own empty list.
        run.Store.Current = [];
        run.Match();
        await run.ProcessAsync(TimeSpan.FromMinutes(5));

        Assert.Contains("reset", run.Stats);
        Assert.Equal(2, run.Requests.Count);
        Assert.Equal(new[] { 0L, 40 * TimeSpan.TicksPerSecond }, run.Starts);
        Assert.Equal(81, run.Record.Applied?.SetId);
    }

    [Fact]
    public async Task RegeneratedPlaceholdersAfterReprobeAreRefilledAndStillRetractToThem()
    {
        using var run = new SyncRun();
        ChapterInfo[] placeholders = [At(0, "Kapitel 1"), At(30, "Kapitel 2"), At(60, "Kapitel 3")];
        run.Store.Current = placeholders;
        run.Match();
        await run.ProcessAsync();
        Assert.Equal(1, run.Probes);
        run.ReloadState();

        run.Store.Current = placeholders.ToArray();
        run.Match();
        run.NotFound();
        await run.ProcessAsync();
        Assert.Contains("reset", run.Stats);
        Assert.Equal(1, run.Probes); // the probe result is remembered for this fingerprint
        Assert.Equal(new[] { 0L, 40 * TimeSpan.TicksPerSecond }, run.Starts);

        await run.ProcessAsync();
        Assert.Contains("retracted", run.Stats);
        Assert.Equal(new[] { "Kapitel 1", "Kapitel 2", "Kapitel 3" }, run.Store.Current.Select(c => c.Name));
    }

    [Fact]
    public async Task RestoredOriginalListIsRefilledEvenIfThePlaceholderPatternChanged()
    {
        using var run = new SyncRun();
        run.Store.Current = [At(0, "Kapitel 1"), At(30, "Kapitel 2"), At(60, "Kapitel 3")];
        run.Match();
        await run.ProcessAsync();
        run.ReloadState();

        run.DummySeconds = 20; // the server's dummy chapter interval changed since
        run.Store.Current = [At(0, "Kapitel 1"), At(30, "Kapitel 2"), At(60, "Kapitel 3")];
        run.Match();
        await run.ProcessAsync();

        Assert.Contains("reset", run.Stats);
        Assert.Equal(new[] { 0L, 40 * TimeSpan.TicksPerSecond }, run.Starts);
    }

    [Fact]
    public async Task LegacyFilledItemIsRefilledAfterAWipeButOtherwiseLeftAlone()
    {
        using var run = new SyncRun();
        run.Store.Current = [At(0, "Legacy A"), At(40, "Legacy B")];
        run.Fingerprint().AppliedFromChapterDb = true; // v0.2 state

        await run.ProcessAsync();
        Assert.Empty(run.Requests);
        Assert.Equal(0, run.Store.Writes);

        run.Store.Current = [];
        run.Match();
        await run.ProcessAsync();

        Assert.Contains("reset", run.Stats);
        Assert.False(run.Record.AppliedFromChapterDb);
        Assert.Equal(81, run.Record.Applied?.SetId);
        Assert.Equal(2, run.Store.Current.Count);
    }

    [Fact]
    public async Task LocalEditsAreStillNotTreatedAsAWipe()
    {
        using var run = new SyncRun();
        run.Match();
        await run.ProcessAsync();
        run.Store.Current = [At(0, "Mine"), At(10, "Also mine")];

        await run.ProcessAsync();

        Assert.DoesNotContain("reset", run.Stats);
        Assert.Single(run.Requests);
        Assert.Equal("Mine", run.Store.Current[0].Name);
    }

    [Fact]
    public async Task PlaceholderItemWithoutMatchIsProbedOncePerFingerprint()
    {
        using var run = new SyncRun();
        run.Store.Current = [At(0, "Kapitel 1"), At(30, "Kapitel 2"), At(60, "Kapitel 3")];
        for (int i = 0; i < 3; i++)
        {
            run.NotFound();
            // Past the miss backoff (1, 3, then 7 days), so every round looks the file up.
            await run.ProcessAsync(TimeSpan.FromDays(8));
            run.ReloadState();
        }

        Assert.Equal(1, run.Probes);
        Assert.Equal(3, run.Requests.Count);
        Assert.Equal(0, run.Store.Writes);
    }

    [Fact]
    public async Task ItemsCheckedWithinADayAreNotQueriedAgainUnlessTheFileOrSettingsChange()
    {
        using var run = new SyncRun();
        run.Match();
        await run.ProcessAsync();
        run.ReloadState();

        await run.ProcessAsync(TimeSpan.FromHours(23));
        Assert.Single(run.Requests);
        Assert.Contains("checked recently", run.Stats);

        run.Config.IncludePending = false;
        run.Match();
        await run.ProcessAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(2, run.Requests.Count);

        File.WriteAllBytes(run.Item.Path, new byte[40]);
        run.Match();
        await run.ProcessAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(3, run.Requests.Count);

        run.Match();
        await run.ProcessAsync(TimeSpan.FromHours(27));
        Assert.Equal(4, run.Requests.Count);
    }

    [Fact]
    public async Task MissesBackOffOneThreeSevenDays()
    {
        using var run = new SyncRun();
        run.NotFound();
        await run.ProcessAsync();
        run.ReloadState();
        Assert.Single(run.Requests);

        // Second lookup: a day (+-10%) later.
        run.NotFound();
        await run.ProcessAsync(TimeSpan.FromHours(27));
        run.ReloadState();
        Assert.Equal(2, run.Requests.Count);

        // Now three days: two days on, nothing is asked.
        await run.ProcessAsync(TimeSpan.FromDays(2));
        run.ReloadState();
        Assert.Equal(2, run.Requests.Count);
        Assert.Contains("checked recently", run.Stats);

        run.NotFound();
        await run.ProcessAsync(TimeSpan.FromDays(1.5));
        run.ReloadState();
        Assert.Equal(3, run.Requests.Count);
        Assert.Equal(3, run.Record.Misses);
    }

    [Fact]
    public async Task AMatchResetsTheBackoff()
    {
        using var run = new SyncRun();
        run.NotFound();
        await run.ProcessAsync();
        run.ReloadState();
        run.Match();
        await run.ProcessAsync(TimeSpan.FromHours(27));
        run.ReloadState();
        Assert.Equal(0, run.Record.Misses);
        Assert.InRange(ChapterSync.RecheckDelay(run.Record, 30).TotalDays, 27, 33);
    }

    [Fact]
    public void RecheckDelayIsSpreadAndCapped()
    {
        var a = new FileRecord { Hash = "00000000000000aa", Misses = 9 };
        var b = new FileRecord { Hash = "00000000000000ab", Misses = 9 };
        Assert.InRange(ChapterSync.RecheckDelay(a, 30).TotalDays, 27, 33);
        Assert.NotEqual(ChapterSync.RecheckDelay(a, 30), ChapterSync.RecheckDelay(b, 30));
    }

    // ---- confirmation workflow ---------------------------------------------------------------

    [Fact]
    public async Task ApproximateMatchBecomesASuggestionShownBesideTheCurrentChapters()
    {
        using var run = new SyncRun();
        run.Match(method: "runtime", compatibility: "candidate", confidence: "possible");
        await run.ProcessAsync();

        Assert.Equal(0, run.Store.Writes);
        Assert.Contains("suggestion waiting for you", run.Stats);
        var s = Assert.Single(run.Suggestions());
        Assert.Equal("possible", s.Confidence);
        Assert.False(s.Stale);
        Assert.Empty(s.Existing);
        Assert.Equal(new[] { "chapter", "credits", "chapter", "intro" }, s.Proposed.Select(c => c.Kind));
        Assert.Contains("Possible match", s.Explanation);
    }

    [Fact]
    public async Task AcceptingAppliesOnlyChaptersAndIsNotOfferedAgain()
    {
        using var run = new SyncRun();
        run.Match(method: "runtime", compatibility: "candidate", confidence: "possible");
        await run.ProcessAsync();

        Assert.Empty(run.SegmentsChanged);
        Assert.Equal("Applied.", run.Accept());
        Assert.Equal(1, run.Store.Writes);
        Assert.Equal(new[] { 0L, 40 * TimeSpan.TicksPerSecond }, run.Starts); // skip markers are not chapters
        Assert.Single(run.SegmentsChanged); // but they become skip segments, like an automatic match's
        Assert.Empty(run.Suggestions());

        run.ReloadState();
        run.Match(method: "runtime", compatibility: "candidate", confidence: "possible");
        await run.ProcessAsync();
        Assert.Contains("accepted earlier", run.Stats);
        Assert.Empty(run.Suggestions());
        Assert.Equal(1, run.Store.Writes);
    }

    [Fact]
    public async Task UndoingAnAcceptedSuggestionDropsItsSkipSegments()
    {
        using var run = new SyncRun();
        run.Match(method: "runtime", compatibility: "candidate", confidence: "possible");
        await run.ProcessAsync();
        Assert.Equal("Applied.", run.Accept());
        Assert.Single(run.SegmentsChanged);
        Assert.StartsWith("Undone.", run.Undo());
        Assert.Single(run.SegmentsChanged); // Jellyfin must drop the stored skip buttons too (queued once)
    }

    [Fact]
    public async Task RejectedSuggestionStaysAwayUntilTheSetChanges()
    {
        using var run = new SyncRun();
        run.Match(method: "runtime", compatibility: "candidate", confidence: "possible");
        await run.ProcessAsync();
        Assert.StartsWith("Rejected.", run.Reject());

        run.ReloadState();
        run.Match(method: "runtime", compatibility: "candidate", confidence: "possible");
        await run.ProcessAsync(TimeSpan.FromDays(31));
        Assert.Contains("dismissed by you", run.Stats);
        Assert.Empty(run.Suggestions());

        run.ReloadState();
        run.Match(revision: 2, method: "runtime", compatibility: "candidate", confidence: "possible");
        await run.ProcessAsync(TimeSpan.FromDays(31));
        Assert.Single(run.Suggestions()); // a corrected set is offered again
    }

    [Fact]
    public async Task AcceptingIsRefusedWhenTheItemsChaptersChangedSince()
    {
        using var run = new SyncRun();
        run.Match(method: "runtime", compatibility: "candidate", confidence: "possible");
        await run.ProcessAsync();
        run.Store.SaveChapters(run.Item.Id, [At(0, "Mine"), At(30, "Also mine")]);

        Assert.True(Assert.Single(run.Suggestions()).Stale);
        Assert.Contains("changed since", run.Accept());
        Assert.Equal("Mine", run.Store.Current[0].Name);
    }

    [Fact]
    public async Task UndoRestoresThePreviousChaptersAndStopsReapplying()
    {
        using var run = new SyncRun();
        run.Match();
        await run.ProcessAsync();
        Assert.Equal(1, run.Store.Writes);
        Assert.True(Assert.Single(run.Applied()).CanUndo);

        Assert.StartsWith("Undone.", run.Undo());
        Assert.Empty(run.Store.Current);

        run.ReloadState();
        run.Match();
        await run.ProcessAsync();
        Assert.Contains("dismissed by you", run.Stats);
        Assert.Empty(run.Store.Current);
    }

    [Fact]
    public async Task UndoNeverRestoresOntoAReplacedFile()
    {
        using var run = new SyncRun();
        run.Match();
        await run.ProcessAsync();
        Assert.Equal(1, run.Store.Writes);
        File.WriteAllBytes(run.Item.Path, new byte[64]); // replaced under the same item

        Assert.False(Assert.Single(run.Applied()).CanUndo);
        Assert.Contains("replaced", run.Undo());
        Assert.Equal(1, run.Store.Writes);
    }

    [Fact]
    public async Task SuggestionIsCheckedDailyAndWithdrawnWhenTheMatchBecomesUnusable()
    {
        using var run = new SyncRun();
        run.Match(method: "runtime", compatibility: "candidate", confidence: "possible");
        await run.ProcessAsync();
        Assert.Single(run.Suggestions());
        Assert.Equal(0, run.Record.Misses);

        run.ReloadState();
        run.Match(chapters: """[{"kind":"intro","start_ms":0,"end_ms":7000}]""", revision: 2,
            method: "runtime", compatibility: "candidate", confidence: "possible");
        await run.ProcessAsync();
        Assert.Contains("unusable match", run.Stats);
        Assert.Empty(run.Suggestions());
        Assert.StartsWith("No suggestion", run.Accept());
    }

    [Fact]
    public async Task UndoLeavesEditedChaptersAlone()
    {
        using var run = new SyncRun();
        run.Match();
        await run.ProcessAsync();
        run.Store.SaveChapters(run.Item.Id, [At(0, "Edited by hand"), At(30, "Also edited")]);

        Assert.False(Assert.Single(run.Applied()).CanUndo);
        Assert.Contains("edited since", run.Undo());
        Assert.Equal("Edited by hand", run.Store.Current[0].Name);
    }

    [Fact]
    public void UnchangedFileReusesItsStoredFingerprint()
    {
        using var run = new SyncRun();
        var first = run.Fingerprint();
        first.Hash = "00000000000000aa"; // a re-hash would have produced a new record
        Assert.Same(first, run.Fingerprint());

        var modified = File.GetLastWriteTimeUtc(run.Item.Path);
        File.SetLastWriteTimeUtc(run.Item.Path, modified.AddSeconds(1));
        Assert.NotSame(first, run.Fingerprint());
        Assert.NotEqual("00000000000000aa", run.Record.Hash);
    }

    // ---- 0.7: correction schedule, markers-only matches ------------------------------------------

    [Fact]
    public async Task MatchedFilesAreCheckedOnTheCorrectionSchedule()
    {
        using var run = new SyncRun();
        run.Config.CorrectionCheckDays = 30;
        run.Match();
        await run.ProcessAsync();
        await run.ProcessAsync(TimeSpan.FromDays(26));
        Assert.Single(run.Requests);
        Assert.Contains("checked recently", run.Stats);

        run.Match();
        await run.ProcessAsync(TimeSpan.FromDays(8)); // 34 days: past 30 days + 10%
        Assert.Equal(2, run.Requests.Count);
    }

    [Fact]
    public async Task ZeroCorrectionDaysChecksAgainOnlyWhenTheFileChanges()
    {
        using var run = new SyncRun();
        run.Config.CorrectionCheckDays = 0;
        run.Match();
        await run.ProcessAsync();
        await run.ProcessAsync(TimeSpan.FromDays(400));
        Assert.Single(run.Requests);

        File.WriteAllBytes(run.Item.Path, new byte[48]);
        run.Match();
        await run.ProcessAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(2, run.Requests.Count);
    }

    [Fact]
    public async Task SuggestionsFollowTheCorrectionSchedule()
    {
        using var run = new SyncRun();
        run.Config.CorrectionCheckDays = 7;
        run.Match(method: "runtime", compatibility: "candidate", confidence: "possible");
        await run.ProcessAsync();
        await run.ProcessAsync(TimeSpan.FromDays(6));
        Assert.Single(run.Requests);
        Assert.Single(run.Suggestions());
    }

    [Fact]
    public async Task MarkersOnlyExactMatchGivesSkipSegmentsWithoutChangingChapters()
    {
        using var run = new SyncRun();
        run.Match(chapters: """[{"kind":"intro","start_ms":0,"end_ms":7000},{"kind":"credits","start_ms":79000,"end_ms":89000}]""");
        await run.ProcessAsync();
        Assert.Contains("skip markers only", run.Stats);
        Assert.Equal(0, run.Store.Writes);
        Assert.NotNull(run.Record.MarkerSet);
        Assert.Equal(2, SkipSegmentProvider.ToSegments(run.Item.Id, run.Record).Count);
        Assert.Single(run.SegmentsChanged);

        // Withdrawn: the markers go too.
        run.NotFound();
        await run.ProcessAsync(TimeSpan.FromDays(2));
        Assert.Null(run.Record.MarkerSet);
        Assert.Empty(SkipSegmentProvider.ToSegments(run.Item.Id, run.Record));
    }

    [Fact]
    public async Task AReplacedFileHasItsOldSkipSegmentsRefreshed()
    {
        using var run = new SyncRun();
        run.Match();
        await run.ProcessAsync();
        Assert.Single(run.SegmentsChanged);

        File.WriteAllBytes(run.Item.Path, new byte[56]); // a different file, same item
        run.NotFound();
        await run.ProcessAsync();
        Assert.Contains(run.Item, run.SegmentsChanged);
        Assert.Empty(SkipSegmentProvider.ToSegments(run.Item.Id, run.Record));

        // Saved until a refresh succeeds, so a run that stops before refreshing doesn't lose it.
        run.ReloadState();
        Assert.True(run.Record.SegmentRefreshPending);
    }

    [Fact]
    public async Task ApproximateMarkersOnlyMatchIsNotUsed()
    {
        using var run = new SyncRun();
        run.Match(chapters: """[{"kind":"intro","start_ms":0,"end_ms":7000}]""", method: "runtime", compatibility: "candidate", confidence: "possible");
        await run.ProcessAsync();
        Assert.Contains("unusable match", run.Stats);
        Assert.Null(run.Record.MarkerSet);
        Assert.Empty(SkipSegmentProvider.ToSegments(run.Item.Id, run.Record));
    }

    [Fact]
    public async Task OwnChaptersAreReportedSoTheirMarkersCanBeLookedUpLater()
    {
        using var run = new SyncRun();
        run.Store.Current = [At(0, "Opening"), At(49, "Finale")];
        Assert.True(await run.ProcessOwnAsync());
        Assert.Empty(run.Requests);
    }

    /// <summary>One matched file, a run every day for 180 days: how many lookups return chapters
    /// (one unit each) under each correction schedule. The numbers go into the publication report.</summary>
    [Theory]
    [InlineData(1, 180, 180)] // 0.6 behaviour: a check every day
    [InlineData(7, 22, 27)]
    [InlineData(30, 6, 7)]
    [InlineData(90, 2, 3)]
    [InlineData(0, 1, 1)]
    public async Task UsageOfOneMatchedFileOverHalfAYear(int correctionDays, int fewest, int most)
    {
        using var run = new SyncRun();
        run.Config.CorrectionCheckDays = correctionDays;
        for (int day = 0; day < 180; day++)
        {
            run.Match();
            await run.ProcessAsync(TimeSpan.FromDays(1));
            if (run.Replies.Count > 0)
            {
                run.Replies.Clear(); // not asked today
            }
        }

        Assert.InRange(run.Requests.Count, fewest, most);
    }

    private static ChapterInfo At(long seconds, string? name) =>
        new() { StartPositionTicks = seconds * TimeSpan.TicksPerSecond, Name = name };

    private sealed class SyncRun : HttpMessageHandler
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "chapterdb-plugin-test-" + Guid.NewGuid());
        private readonly HttpClient _http;
        private readonly ChapterSync _sync;
        private ChapterDbClient _client;
        private PluginState _state;

        public SyncRun()
        {
            _state = PluginState.Load(_folder);
            string path = Path.Combine(_folder, "generated-fixture.mkv");
            File.WriteAllBytes(path, new byte[32]);
            Item = new Movie { Id = Guid.NewGuid(), Path = path, Name = "Fixture", RunTimeTicks = 90 * TimeSpan.TicksPerSecond };
            Item.ProviderIds["Tmdb"] = "123";
            _http = new HttpClient(this, disposeHandler: false);
            _client = new ChapterDbClient(_http, "https://chapterdb.invalid", "test-key");
            var access = new JellyfinAccess(new JellyfinAccessTests.Library(Item), new object(), Store);
            _sync = new ChapterSync(access, new FixedClientFactory(_http), NullLogger.Instance, () => DummySeconds, () => "Kapitel {0}",
                (request, _) =>
                {
                    Assert.Equal(Item.Path, request.MediaSource.Path);
                    Assert.True(request.ExtractChapters);
                    Probes++;
                    return Task.FromResult(new MediaInfo
                    {
                        Chapters = ProbedChapters,
                        MediaStreams = [new MediaStream { Type = MediaStreamType.Video }],
                    });
                },
                () => Now);
        }

        public IReadOnlyList<MediaBrowser.Controller.Entities.BaseItem> SegmentsChanged => _sync.SegmentsChanged;

        public Movie Item { get; }
        public ChapterStore Store { get; } = new();
        // Daily correction checks, as before 0.7: the timing tests below were written for them.
        public PluginConfiguration Config { get; } = new() { CorrectionCheckDays = 1 };
        public List<string> Stats { get; } = [];
        public List<(string Route, JsonElement Body)> Requests { get; } = [];
        public Queue<(HttpStatusCode Status, string Body)> Replies { get; } = new();
        public Action? BeforeResponse { get; set; }
        public FileRecord Record => _state.Files[Item.Id.ToString("N")];
        public long[] Starts => Store.Current.Select(c => c.StartPositionTicks).ToArray();
        public ChapterInfo[] ProbedChapters { get; set; } = [];
        public int Probes { get; private set; }
        public int DummySeconds { get; set; } = 30;
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public void Match(string chapters = """[{"kind":"chapter","start_ms":0,"end_ms":40000,"name":"Opening"},{"kind":"credits","start_ms":79000,"end_ms":89000},{"kind":"chapter","start_ms":40000,"name":"Second act"},{"kind":"intro","start_ms":0,"end_ms":7000}]""",
            int revision = 1, string method = "exact", string compatibility = "exact", string? confidence = null)
            => Replies.Enqueue((HttpStatusCode.OK, $$"""{"match":"{{method}}","scale":1.0,"target_compatibility":"{{compatibility}}","confidence":{{(confidence is null ? "null" : $"\"{confidence}\"")}},"source_revision":{{revision}},"source":{"id":4},"chapter_set":{"id":81,"status":"verified"},"chapters":{{chapters}}}"""));

        public void NotFound() => Replies.Enqueue((HttpStatusCode.NotFound, """{"detail":"No chapters for this file"}"""));

        /// <summary>Runs one item pass; by default a day after the previous one, past the recheck interval.</summary>
        public Task ProcessAsync() => ProcessAsync(TimeSpan.FromHours(25));

        public Task ProcessAsync(TimeSpan later)
        {
            Now += later;
            _client = new ChapterDbClient(_http, "https://chapterdb.invalid", "test-key"); // one client per run, as in a library run
            return _sync.ProcessItemAsync(_client, _state, Item, Config, Config.EnrichLibrary, Config.ShareChapters, CancellationToken.None, Stats.Add);
        }

        public Task<bool> ProcessOwnAsync()
            => _sync.ProcessItemAsync(_client, _state, Item, Config, Config.EnrichLibrary, Config.ShareChapters, CancellationToken.None, Stats.Add);

        public FileRecord Fingerprint() => _state.Fingerprint(Item.Id.ToString("N"), Item.Path);

        public IReadOnlyList<SuggestionView> Suggestions() => _sync.Suggestions(_state);

        public string Accept() => _sync.Accept(_state, Item.Id.ToString("N"));

        public string Reject() => _sync.Reject(_state, Item.Id.ToString("N"));

        public IReadOnlyList<AppliedView> Applied() => _sync.Applied(_state);

        public string Undo() => _sync.Undo(_state, Item.Id.ToString("N"));

        public void ReloadState()
        {
            _state.Save();
            _state = PluginState.Load(_folder);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _http.Dispose();
                Directory.Delete(_folder, recursive: true);
            }

            base.Dispose(disposing);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Requests.Add((request.RequestUri!.AbsolutePath, body.RootElement.Clone()));
            BeforeResponse?.Invoke();
            var response = Replies.Dequeue();
            var reply = new HttpResponseMessage(response.Status)
            {
                Content = new StringContent(response.Body, Encoding.UTF8, "application/json"),
            };
            if (response.Status == HttpStatusCode.TooManyRequests)
                reply.Headers.Add("X-RateLimit-Scope", "file-miss");
            return reply;
        }
    }

    public sealed class ChapterStore
    {
        public IReadOnlyList<ChapterInfo> Current { get; set; } = [];
        public int Writes { get; private set; }
        public IReadOnlyList<ChapterInfo> GetChapters(Guid id) => Current;

        public void SaveChapters(Guid id, IReadOnlyList<ChapterInfo> chapters)
        {
            Current = chapters;
            Writes++;
        }
    }

    private sealed class FixedClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
}
