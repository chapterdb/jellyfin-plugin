using System.Net;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.ChapterDB.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

/// <summary>Whole library runs over synthetic files and a fake ChapterDB: failures, limits,
/// de-duplication, pruning and the order of skip-marker lookups.</summary>
public sealed class RunTests
{
    private const string Key = "synthetic-key-for-tests";

    [Fact]
    public async Task ABrokenAnswerCostsOneItemNotTheRun()
    {
        using var run = new LibraryRun(5);
        run.Respond = (item, _) => item == 1 ? (HttpStatusCode.OK, "this is not json") : NotFound;
        await run.RunAsync();
        Assert.Equal("completed", run.Status.Outcome);
        Assert.Equal(1, run.Status.Counts["failed"]);
        Assert.Equal(4, run.Status.Counts["no match"]);
        Assert.Equal(5, run.Status.Requests);
        Assert.Single(run.Status.Errors);
    }

    [Fact]
    public async Task UnreachableServerStopsAfterTenFailuresInARow()
    {
        using var run = new LibraryRun(15);
        run.Respond = (_, _) => throw new HttpRequestException("Connection refused");
        await run.RunAsync();
        Assert.Equal("stopped", run.Status.Outcome);
        Assert.Equal(ChapterSync.MaxConsecutiveFailures, run.Status.Requests);
        Assert.Contains("in a row", run.Status.Message);
    }

    [Fact]
    public async Task TimeoutsCountAsFailuresNotCancellation()
    {
        using var run = new LibraryRun(3);
        run.Respond = (item, _) => item == 0 ? throw new TaskCanceledException("timeout") : NotFound;
        await run.RunAsync();
        Assert.Equal("completed", run.Status.Outcome);
        Assert.Equal(1, run.Status.Counts["failed"]);
        Assert.Contains("did not answer in time", run.Status.Errors.Single());
    }

    [Fact]
    public async Task ARedirectStopsTheRunWithTheAddressToUse()
    {
        using var run = new LibraryRun(3);
        run.Respond = (_, _) => (HttpStatusCode.PermanentRedirect, string.Empty);
        run.Location = new Uri("https://chapterdb.example/v1/match");
        var error = await Assert.ThrowsAsync<ChapterDbConfigException>(run.RunAsync);
        Assert.Contains("https://chapterdb.example", error.Message);
        Assert.Single(run.Requests);
    }

    [Fact]
    public async Task ExhaustedMonthlyAllowanceStopsLookupsAtOnce()
    {
        using var run = new LibraryRun(4);
        run.Respond = (_, _) => (HttpStatusCode.TooManyRequests, "{}");
        run.LimitScope = "month";
        await run.RunAsync();
        Assert.Equal("stopped", run.Status.Outcome);
        Assert.Single(run.Requests);
    }

    [Fact]
    public async Task TheUpgradeOfferIsKeptForTheSettingsPageAndClearedByTheNextRun()
    {
        using var run = new LibraryRun(4);
        const string url = "https://chapterdb.net/account/membership?choose=supporter#checkout";
        run.Respond = (_, _) => (HttpStatusCode.TooManyRequests,
            $$$"""{"detail": "Monthly API allowance used up", "upgrade": {"scope": "month", "used": 500, "allowance": 500, "message": "ChapterDB monthly allowance used (500/500). Supporter gives 25,000/month: {{{url}}}", "url": "{{{url}}}"}}""");
        run.LimitScope = "month";
        await run.RunAsync();
        Assert.Equal("stopped", run.Status.Outcome);
        Assert.Single(run.Requests);
        Assert.Equal(new UpgradeOffer("ChapterDB monthly allowance used (500/500). Supporter gives 25,000/month: " + url, url), run.Status.Upgrade);

        run.Respond = (_, _) => NotFound;
        run.LimitScope = null;
        run.Now = run.Now.AddDays(31);
        await run.RunAsync();
        Assert.Null(run.Status.Upgrade);
    }

    [Fact]
    public async Task AnOldServerLimitHasNoOffer()
    {
        using var run = new LibraryRun(2);
        run.Respond = (_, _) => (HttpStatusCode.TooManyRequests, """{"detail": "Monthly API allowance used up"}""");
        run.LimitScope = "month";
        await run.RunAsync();
        Assert.Equal("stopped", run.Status.Outcome);
        Assert.Null(run.Status.Upgrade);
    }

    [Fact]
    public async Task TheSameFileTwiceInARunIsLookedUpOnce()
    {
        using var run = new LibraryRun(2, sameFile: true);
        run.Respond = (_, _) => NotFound;
        await run.RunAsync();
        Assert.Single(run.Requests);
        Assert.Equal(1, run.Client.Reused);
    }

    [Fact]
    public async Task ItemsRemovedFromTheLibraryAreForgottenAfterACompleteRun()
    {
        using var run = new LibraryRun(3);
        run.Respond = (_, _) => NotFound;
        await run.RunAsync();
        Assert.Equal(3, PluginState.Load(run.Folder).Files.Count);

        run.Items.RemoveAt(0);
        run.Now += TimeSpan.FromDays(1);
        await run.RunAsync();
        Assert.Equal(2, PluginState.Load(run.Folder).Files.Count);
    }

    [Fact]
    public async Task SkipMarkersForOwnChaptersAreLookedUpAfterFilesThatNeedChapters()
    {
        using var run = new LibraryRun(2);
        // The first item has chapters of its own; the second has none.
        run.Chapters[run.Items[0].Id] = [At(0, "Opening"), At(50, "Finale")];
        run.Respond = (item, _) => item == 0 ? ExactMatch : NotFound;
        await run.RunAsync();

        Assert.Equal([1, 0], run.Requests.Select(r => r.Item).ToArray());
        var own = PluginState.Load(run.Folder).Files[run.Items[0].Id.ToString("N")];
        Assert.NotNull(own.MarkerSet);
        Assert.Equal(2, own.SkipSegments!.Length);
        Assert.Equal("Opening", run.Chapters[run.Items[0].Id][0].Name); // untouched
        Assert.Equal(2, SkipSegmentProvider.ToSegments(run.Items[0].Id, own).Count);
        Assert.Equal(1, run.Status.Counts["skip markers for own chapters"]);
    }

    [Fact]
    public async Task OwnChapterMarkerLookupsNeverAskForApproximateMatches()
    {
        using var run = new LibraryRun(1);
        run.Chapters[run.Items[0].Id] = [At(0, "Opening"), At(50, "Finale")];
        run.Respond = (_, _) => NotFound;
        await run.RunAsync();
        Assert.False(run.Requests.Single().Body.GetProperty("allow_approximate").GetBoolean());
    }

    [Fact]
    public async Task TurningOffOwnChapterMarkersRemovesThem()
    {
        using var run = new LibraryRun(1);
        run.Chapters[run.Items[0].Id] = [At(0, "Opening"), At(50, "Finale")];
        run.Respond = (_, _) => ExactMatch;
        await run.RunAsync();
        Assert.NotNull(PluginState.Load(run.Folder).Files.Single().Value.MarkerSet);

        run.Config.SkipMarkersForOwnChapters = false;
        await run.RunAsync();
        var record = PluginState.Load(run.Folder).Files.Single().Value;
        Assert.Null(record.MarkerSet);
        Assert.Empty(SkipSegmentProvider.ToSegments(run.Items[0].Id, record));
        Assert.Single(run.Requests);
    }

    [Fact]
    public async Task AReplacedFilesPendingSegmentRefreshIsClearedOnceDone()
    {
        using var run = new LibraryRun(1);
        run.Respond = (_, _) => ExactMatch;
        await run.RunAsync();
        File.AppendAllText(run.Items[0].Path!, "replaced");
        run.Respond = (_, _) => NotFound;
        run.Now += TimeSpan.FromDays(1);
        await run.RunAsync();
        var record = PluginState.Load(run.Folder).Files.Single().Value;
        Assert.False(record.SegmentRefreshPending);
        Assert.Null(record.SkipSegments);
    }

    [Fact]
    public async Task AFailedSegmentRefreshStaysPendingForTheNextRun()
    {
        using var run = new LibraryRun(1);
        run.Respond = (_, _) => ExactMatch;
        await run.RunAsync();
        File.AppendAllText(run.Items[0].Path!, "replaced");
        run.Respond = (_, _) => NotFound;
        run.RefreshFails = true;
        run.Now += TimeSpan.FromDays(1);
        run.Refreshed.Clear();
        await run.RunAsync();
        Assert.Single(run.Refreshed);
        Assert.True(PluginState.Load(run.Folder).Files.Single().Value.SegmentRefreshPending);

        File.AppendAllText(run.Items[0].Path!, "replaced again"); // before the refresh ever worked
        run.Now += TimeSpan.FromDays(1);
        await run.RunAsync();
        Assert.True(PluginState.Load(run.Folder).Files.Single().Value.SegmentRefreshPending);

        run.RefreshFails = false;
        run.Refreshed.Clear();
        run.Now += TimeSpan.FromDays(1);
        await run.RunAsync(); // no lookup is due, but the pending refresh runs
        Assert.Single(run.Refreshed);
        Assert.False(PluginState.Load(run.Folder).Files.Single().Value.SegmentRefreshPending);
    }

    [Fact]
    public async Task ScatteredFailuresBetweenFinishedItemsDoNotStopTheRun()
    {
        using var run = new LibraryRun(24);
        run.Respond = (_, _) => ExactMatch;
        await run.RunAsync();
        // Every other file is replaced and then fails for a non-lookup reason; the files between them are
        // finished and make no request, which must still count as items that worked.
        for (int i = 0; i < 24; i += 2)
        {
            File.AppendAllText(run.Items[i].Path!, "replaced");
        }

        run.Respond = (_, _) => throw new InvalidOperationException("synthetic Jellyfin failure");
        run.Now += TimeSpan.FromDays(1);
        await run.RunAsync();
        Assert.Equal("completed", run.Status.Outcome);
        Assert.Equal(12, run.Status.Counts["failed"]);
    }

    [Fact]
    public async Task AFailureWhileTheTaskIsCancelledEndsAsACancellationAndKeepsWhatTheRunLearned()
    {
        using var run = new LibraryRun(3);
        run.Respond = (item, _) =>
        {
            if (item == 0)
            {
                return NotFound;
            }

            run.Cancel.Cancel(); // the task is stopped while item 1's lookup is in flight...
            throw new InvalidOperationException("synthetic failure caused by stopping"); // ...and it fails
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(run.RunAsync);

        // Item 0's miss was saved, so the next run doesn't ask for it again (or use a unit for it).
        var state = PluginState.Load(run.Folder);
        Assert.True(state.Files.ContainsKey(run.Items[0].Id.ToString("N")));
        run.Cancel = new CancellationTokenSource();
        run.Requests.Clear();
        run.Respond = (_, _) => NotFound;
        await run.RunAsync();
        Assert.DoesNotContain(run.Requests, r => r.Item == 0);
    }

    [Fact]
    public async Task AChangedMarkerRefreshThatFailedStaysPendingAndUndoClearsIt()
    {
        using var run = new LibraryRun(1);
        run.Respond = (_, _) => NamedMatch(intro: 5000);
        await run.RunAsync();

        // A correction changes the markers, but Jellyfin's segment refresh fails (or the run stops first).
        run.Respond = (_, _) => NamedMatch(intro: 6000, revision: 3);
        run.RefreshFails = true;
        run.Now += TimeSpan.FromDays(40);
        await run.RunAsync();
        Assert.True(PluginState.Load(run.Folder).Files.Single().Value.SegmentRefreshPending);

        // Undo changes the markers again; its refresh works, which also settles the pending one.
        run.RefreshFails = false;
        run.Refreshed.Clear();
        Assert.StartsWith("Undone.", await run.UndoAsync(0));
        Assert.Single(run.Refreshed);
        var record = PluginState.Load(run.Folder).Files.Single().Value;
        Assert.False(record.SegmentRefreshPending);
        Assert.Null(record.SkipSegments);
    }

    [Fact]
    public async Task APendingRefreshFromAnEarlierRunIsRetriedEvenWhenNothingChanged()
    {
        using var run = new LibraryRun(1);
        run.Respond = (_, _) => ExactMatch;
        run.RefreshFails = true; // the first refresh never reaches Jellyfin
        await run.RunAsync();
        Assert.True(PluginState.Load(run.Folder).Files.Single().Value.SegmentRefreshPending);

        run.RefreshFails = false;
        run.Refreshed.Clear();
        run.Now += TimeSpan.FromDays(1); // nothing is due for a lookup
        await run.RunAsync();
        Assert.Single(run.Refreshed);
        Assert.False(PluginState.Load(run.Folder).Files.Single().Value.SegmentRefreshPending);
    }

    [Fact]
    public async Task AFailureOnEveryItemStopsTheRun()
    {
        using var run = new LibraryRun(12);
        run.Respond = (_, _) => throw new InvalidOperationException("synthetic Jellyfin failure");
        await run.RunAsync();
        Assert.Equal("stopped", run.Status.Outcome);
        Assert.Equal(ChapterSync.MaxConsecutiveFailures, run.Status.Counts["failed"]);
    }

    [Fact]
    public async Task StatusHoldsCountsAndQuotaButNeitherKeyNorPaths()
    {
        using var run = new LibraryRun(2);
        run.Respond = (item, _) => item == 0 ? ExactMatch : (HttpStatusCode.OK, "{broken");
        await run.RunAsync();
        run.Status.Save(run.Folder);
        string saved = File.ReadAllText(RunStatus.PathIn(run.Folder));
        Assert.DoesNotContain(Key, saved);
        Assert.DoesNotContain(run.Folder.Replace("\\", "\\\\"), saved);
        Assert.DoesNotContain("fixture-", saved);
        Assert.Equal(480, run.Status.Quota?.Remaining);
        Assert.Equal(1, run.Status.ChargedLookups);
    }

    [Fact]
    public async Task UnreadableStateFallsBackToTheBackupAndSaysSo()
    {
        using var run = new LibraryRun(1);
        run.Respond = (_, _) => NotFound;
        await run.RunAsync();
        run.Now += TimeSpan.FromDays(2);
        await run.RunAsync(); // the start of this run backs up the good state
        File.WriteAllText(Path.Combine(run.Folder, "state.json"), "{ truncated");

        var state = PluginState.Load(run.Folder);
        Assert.Single(state.Files);
        Assert.Contains("backup", state.LoadProblem);
        Assert.True(File.Exists(Path.Combine(run.Folder, "state.json.corrupt")));
    }

    private static (HttpStatusCode, string) NotFound => (HttpStatusCode.NotFound, """{"detail":"No chapters for this file"}""");

    private static (HttpStatusCode, string) ExactMatch => (HttpStatusCode.OK,
        """{"match":"exact","scale":1.0,"target_compatibility":"exact","confidence":"exact","source_revision":2,"source":{"id":4},"chapter_set":{"id":77,"status":"verified"},"chapters":[{"kind":"intro","start_ms":5000,"end_ms":15000},{"kind":"credits","start_ms":80000,"end_ms":89000}]}""");

    private static (HttpStatusCode, string) NamedMatch(int intro, int revision = 2) => (HttpStatusCode.OK,
        "{\"match\":\"exact\",\"scale\":1.0,\"target_compatibility\":\"exact\",\"confidence\":\"exact\",\"source_revision\":" + revision
        + ",\"source\":{\"id\":4},\"chapter_set\":{\"id\":78,\"status\":\"verified\"},\"chapters\":[{\"kind\":\"chapter\",\"start_ms\":0,\"name\":\"Opening\"},"
        + "{\"kind\":\"chapter\",\"start_ms\":40000,\"name\":\"Middle\"},{\"kind\":\"intro\",\"start_ms\":" + intro + ",\"end_ms\":" + (intro + 10000)
        + "},{\"kind\":\"credits\",\"start_ms\":80000,\"end_ms\":89000}]}");

    private static ChapterInfo At(long seconds, string? name) =>
        new() { StartPositionTicks = seconds * TimeSpan.TicksPerSecond, Name = name };

    private sealed class LibraryRun : HttpMessageHandler
    {
        private readonly HttpClient _http;
        private readonly ChapterSync _sync;

        public LibraryRun(int count, bool sameFile = false)
        {
            Directory.CreateDirectory(Folder);
            for (int i = 0; i < count; i++)
            {
                string path = Path.Combine(Folder, $"fixture-{(sameFile ? 0 : i)}.mkv");
                var bytes = new byte[256];
                bytes[0] = (byte)(sameFile ? 0 : i + 1);
                File.WriteAllBytes(path, bytes);
                var item = new Movie { Id = Guid.NewGuid(), Path = path, Name = $"Fixture {i}", RunTimeTicks = (90 + (sameFile ? 0 : i)) * TimeSpan.TicksPerSecond };
                item.ProviderIds["Tmdb"] = sameFile ? "100" : (100 + i).ToString(System.Globalization.CultureInfo.InvariantCulture);
                Items.Add(item);
            }

            _http = new HttpClient(this, disposeHandler: false);
            var access = new JellyfinAccess(new Library(Items), new object(), new JellyfinAccessTests.ChapterManager(Chapters));
            _sync = new ChapterSync(access, new FixedClientFactory(_http), NullLogger.Instance, () => 30, () => "Chapter {0}",
                (_, _) => Task.FromResult(new MediaInfo { Chapters = [], MediaStreams = [new MediaStream { Type = MediaStreamType.Video }] }),
                () => Now, (item, _) =>
                {
                    Refreshed.Add(item.Id);
                    return RefreshFails ? throw new InvalidOperationException("synthetic refresh failure") : Task.CompletedTask;
                });
        }

        public List<Guid> Refreshed { get; } = [];
        public CancellationTokenSource Cancel { get; set; } = new();

        public Task<string> UndoAsync(int item) => _sync.UndoAsync(Folder, Items[item].Id.ToString("N"));
        public bool RefreshFails { get; set; }

        public string Folder { get; } = Path.Combine(Path.GetTempPath(), "chapterdb-run-test-" + Guid.NewGuid());
        public List<BaseItem> Items { get; } = [];
        public Dictionary<Guid, IReadOnlyList<ChapterInfo>> Chapters { get; } = new();
        public PluginConfiguration Config { get; } = new();
        public Func<int, JsonElement, (HttpStatusCode Status, string Body)> Respond { get; set; } = (_, _) => NotFound;
        public Uri? Location { get; set; }
        public string? LimitScope { get; set; }
        public List<(int Item, JsonElement Body)> Requests { get; } = [];
        public DateTimeOffset Now { get; set; } = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        public RunStatus Status { get; private set; } = new();
        public ChapterDbClient Client { get; private set; } = null!;

        public async Task RunAsync()
        {
            Status = new RunStatus { Outcome = "running" };
            Client = new ChapterDbClient(_http, Config.ApiUrl, Key);
            try
            {
                await _sync.RunLockedAsync(Client, Folder, Config, Status, new Progress<double>(), Cancel.Token);
            }
            finally
            {
                Status.Requests = Client.Requests;
                Status.ChargedLookups = Client.ChargedLookups;
                Status.Quota = Client.Quota;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _http.Dispose();
                Directory.Delete(Folder, recursive: true);
            }

            base.Dispose(disposing);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var element = body.RootElement.Clone();
            // Items are told apart by their running time (90 s + index).
            int item = (int)(element.GetProperty("duration_ms").GetInt64() / 1000) - 90;
            Requests.Add((item, element));
            var (status, text) = Respond(item, element);
            var reply = new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
            reply.Headers.Add("X-RateLimit-Limit", "500");
            reply.Headers.Add("X-RateLimit-Remaining", "480");
            if (Location is not null)
            {
                reply.Headers.Location = Location;
            }

            if (LimitScope is not null)
            {
                reply.Headers.Add("X-RateLimit-Scope", LimitScope);
            }

            return reply;
        }
    }

    private sealed class Library(List<BaseItem> items)
    {
        public IReadOnlyList<BaseItem> GetItemList(InternalItemsQuery query) => items.ToList();
        public BaseItem? GetItemById(Guid id) => items.FirstOrDefault(i => i.Id == id);
    }

    private sealed class FixedClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
}
