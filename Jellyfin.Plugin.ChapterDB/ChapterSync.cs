using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Jellyfin.Data.Enums;
using MediaBrowser.Common;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.MediaInfo;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ChapterDB;

/// <summary>Fetches and revalidates navigation chapters and optionally shares local chapters.</summary>
public sealed partial class ChapterSync
{
    private const int MinChapters = 2;
    private const long TicksPerMs = TimeSpan.TicksPerMillisecond;

    // Days to wait after the 1st, 2nd, ... consecutive miss of an unchanged file.
    private static readonly int[] MissBackoffDays = [1, 3, 7, 14, 30];
    internal static readonly SemaphoreSlim RunLock = new(1, 1);

    private readonly JellyfinAccess _jellyfin;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger _logger;
    private readonly Func<int> _dummyChapterDuration;
    private readonly Func<string> _chapterName;
    private readonly Func<MediaInfoRequest, CancellationToken, Task<MediaInfo>> _probe;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<BaseItem, CancellationToken, Task>? _refreshSegments;
    private readonly List<BaseItem> _segmentsChanged = [];

    /// <summary>Items whose skip segments changed in this run (exposed for tests).</summary>
    internal IReadOnlyList<BaseItem> SegmentsChanged => _segmentsChanged;

    public ChapterSync(ILibraryManager libraryManager, IItemRepository itemRepository, IChapterManager chapterManager,
        IHttpClientFactory httpClientFactory, ILogger logger, IServerConfigurationManager serverConfiguration,
        ILocalizationManager localization, IMediaEncoder encoder, IMediaSegmentManager segmentManager)
        : this(new JellyfinAccess(libraryManager, itemRepository, chapterManager), httpClientFactory, logger,
            () => serverConfiguration.Configuration.DummyChapterDuration,
            () => localization.GetLocalizedString("ChapterNameValue"), encoder.GetMediaInfo,
#if JELLYFIN_10_11_OR_NEWER
            // 10.11 takes the item's library options, so a library's disabled segment providers stay disabled.
            refreshSegments: (item, ct) => segmentManager.RunSegmentPluginProviders(
                item, libraryManager.GetLibraryOptions(item), true, ct))
#else
            refreshSegments: (item, ct) => segmentManager.RunSegmentPluginProviders(item, true, ct))
#endif
    {
    }

    internal ChapterSync(JellyfinAccess jellyfin, IHttpClientFactory httpClientFactory, ILogger logger,
        Func<int> dummyChapterDuration, Func<string> chapterName, Func<MediaInfoRequest, CancellationToken, Task<MediaInfo>> probe,
        Func<DateTimeOffset>? now = null, Func<BaseItem, CancellationToken, Task>? refreshSegments = null)
    {
        _refreshSegments = refreshSegments;
        _jellyfin = jellyfin;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _dummyChapterDuration = dummyChapterDuration;
        _chapterName = chapterName;
        _probe = probe;
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>After this many items in a row whose lookup failed (server errors, timeouts, broken
    /// answers), the run stops: ChapterDB is unreachable and the rest would fail the same way.</summary>
    internal const int MaxConsecutiveFailures = 10;

    public async Task RunAsync(IProgress<double> progress, CancellationToken ct)
    {
        var plugin = Plugin.Instance;
        var config = plugin?.Configuration;
        if (plugin is null || config is null || string.IsNullOrWhiteSpace(config.ApiKey))
        {
            _logger.LogInformation("ChapterDB: not configured yet (save an API key on the plugin page)");
            return;
        }

        // The post-scan task and the scheduled task can overlap; one at a time.
        if (!await RunLock.WaitAsync(0, ct).ConfigureAwait(false))
        {
            _logger.LogInformation("ChapterDB: a run is already in progress");
            return;
        }

        var status = new RunStatus { StartedAt = _now(), Outcome = "running" };
        try
        {
            using var http = _httpClientFactory.CreateClient(PluginServiceRegistrator.HttpClientName);
            var client = new ChapterDbClient(http, config.ApiUrl, config.ApiKey);
            try
            {
                await RunLockedAsync(client, plugin.DataFolderPath, config, status, progress, ct).ConfigureAwait(false);
            }
            finally
            {
                status.Requests = client.Requests;
                status.ChargedLookups = client.ChargedLookups;
                status.Misses = client.Misses;
                status.Reused = client.Reused;
                status.Quota = client.Quota ?? RunStatus.Load(plugin.DataFolderPath).Quota;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            status.Outcome = "cancelled";
            throw;
        }
        catch (ChapterDbConfigException ex)
        {
            status.Outcome = "stopped";
            status.Message = ex.Message;
            _logger.LogError("ChapterDB: {Message}", ex.Message);
        }
        finally
        {
            status.FinishedAt = _now();
            if (status.Outcome == "running")
            {
                status.Outcome = "failed";
            }

            try
            {
                status.Save(plugin.DataFolderPath);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("ChapterDB: could not save the run status: {Message}", ex.Message);
            }
            finally
            {
                RunLock.Release(); // always, or every later run, Accept and Undo would report "busy"
            }
        }
    }

    internal async Task RunLockedAsync(ChapterDbClient client, string folder, Configuration.PluginConfiguration config,
        RunStatus status, IProgress<double> progress, CancellationToken ct)
    {
        var state = PluginState.Load(folder);
        if (state.LoadProblem is { } problem)
        {
            _logger.LogWarning("ChapterDB: {Problem}", problem);
            status.AddError(problem);
        }

        state.Backup();
        var items = _jellyfin.GetItems(new InternalItemsQuery
        {
            IncludeItemTypes = new[] { BaseItemKind.Movie, BaseItemKind.Episode },
            IsVirtualItem = false,
            Recursive = true,
        });

        _segmentsChanged.Clear();
        var stats = status.Counts;
        var upgrade = new UpgradeNotice();
        void Count(string key) => stats[key] = stats.GetValueOrDefault(key) + 1;
        bool lookups = config.EnrichLibrary, sharing = config.ShareChapters;
        bool markers = lookups && config.SkipMarkersForOwnChapters;
        var ownChapters = new List<BaseItem>();
        int failuresInARow = 0; // lookups that failed with no successful request between them
        int itemFailuresInARow = 0; // items that failed for another reason with no successful item between them
        bool sawEverything = true;
        var saved = System.Diagnostics.Stopwatch.StartNew();
        status.Items = items.Count;

        // Pass 1: fill and refresh chapters, share. Pass 2: skip markers for files that keep their own
        // chapters, so those lookups never use the allowance before files that need chapters.
        try
        {
            for (int pass = 1; pass <= 2; pass++)
            {
                var batch = pass == 1 ? items : ownChapters;
                for (int i = 0; i < batch.Count; i++)
                {
                    if (pass == 2 && !lookups)
                    {
                        break;
                    }

                    ct.ThrowIfCancellationRequested();
                    progress.Report(pass == 1
                        ? 100.0 * i / Math.Max(1, items.Count + ownChapters.Count)
                        : 100.0 * (items.Count + i) / Math.Max(1, items.Count + ownChapters.Count));
                    var item = batch[i];
                    if (string.IsNullOrEmpty(item.Path) || !File.Exists(item.Path) || item.RunTimeTicks is not > 0)
                    {
                        Count("no file");
                        continue;
                    }

                    int requestsBefore = client.Requests;
                    try
                    {
                        if (pass == 1)
                        {
                            if (await ProcessItemAsync(client, state, item, config, lookups, sharing, ct, Count).ConfigureAwait(false))
                            {
                                if (markers)
                                {
                                    ownChapters.Add(item);
                                }
                                else if (state.Files.TryGetValue(item.Id.ToString("N"), out var own))
                                {
                                    DropMarkersOnly(own, item); // the option was turned off
                                }
                            }
                        }
                        else
                        {
                            await MarkersForOwnChaptersAsync(client, state, item, config, ct, Count).ConfigureAwait(false);
                        }

                        if (client.Requests > requestsBefore)
                        {
                            failuresInARow = 0;
                        }

                        itemFailuresInARow = 0;
                    }
                    catch (ChapterDbException ex) when (ex is ChapterDbAuthException or ChapterDbLimitException)
                    {
                        // Scope failures and exhausted allowances stop only the affected operation.
                        string scope = ex is ChapterDbAuthException auth ? auth.Scope : ((ChapterDbLimitException)ex).Scope;
                        _logger.LogError("ChapterDB: {Message}", ex.Message);
                        status.AddError(ex.Message);
                        if (upgrade.Offer((ex as ChapterDbLimitException)?.Upgrade))
                        {
                            status.Upgrade = upgrade.Shown;
                            _logger.LogWarning("ChapterDB: {Upgrade}", upgrade.Shown!.Message);
                        }

                        sawEverything = false;
                        if (scope == "submit")
                        {
                            sharing = false;
                        }
                        else
                        {
                            lookups = false;
                        }

                        if (!lookups && !sharing)
                        {
                            status.Outcome = "stopped";
                            status.Message = ex.Message;
                            break;
                        }
                    }
                    catch (ChapterDbMatchConflictException)
                    {
                        Count("identity conflict");
                        _logger.LogWarning("ChapterDB: conflicting identity for {Name}", item.Name);
                    }
                    catch (ChapterDbConfigException)
                    {
                        throw; // the URL itself is wrong: every request would fail the same way
                    }
                    catch (Exception ex) when (IsLookupFailure(ex, ct))
                    {
                        // One bad answer or a network blip costs this item, not the run.
                        Count("failed");
                        sawEverything = false;
                        string message = ex is TaskCanceledException ? "ChapterDB did not answer in time" : ex.Message;
                        _logger.LogWarning("ChapterDB: could not process {Name}: {Message}", item.Name, message);
                        status.AddError(message);
                        if (++failuresInARow >= MaxConsecutiveFailures)
                        {
                            status.Outcome = "stopped";
                            status.Message = $"ChapterDB failed {MaxConsecutiveFailures} lookups in a row ({message}); the run stopped and the next one carries on.";
                            _logger.LogError("ChapterDB: {Message}", status.Message);
                            break;
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // A local problem with this file (unreadable, moved during the run).
                        Count("failed");
                        _logger.LogWarning("ChapterDB: could not process {Name}: {Message}", item.Name, ex.Message);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        ct.ThrowIfCancellationRequested(); // a failure caused by stopping the task is a cancellation
                        // Anything else (a media probe or a Jellyfin call failing) costs this item, not the run;
                        // the same failure on every item still stops it.
                        Count("failed");
                        sawEverything = false;
                        _logger.LogWarning(ex, "ChapterDB: could not process {Name}", item.Name);
                        status.AddError(ex.Message);
                        if (++itemFailuresInARow >= MaxConsecutiveFailures)
                        {
                            status.Outcome = "stopped";
                            status.Message = $"{MaxConsecutiveFailures} items in a row failed ({ex.Message}); the run stopped.";
                            _logger.LogError("ChapterDB: {Message}", status.Message);
                            break;
                        }
                    }

                    if (saved.Elapsed > TimeSpan.FromSeconds(30))
                    {
                        try
                        {
                            state.Save();
                        }
                        catch (IOException ex)
                        {
                            _logger.LogWarning("ChapterDB: could not save state.json yet ({Message}); trying again later", ex.Message);
                        }

                        saved.Restart();
                    }
                }

                if (status.Outcome == "stopped")
                {
                    break;
                }
            }
        }
        catch (Exception)
        {
            // The run ends early (cancelled, a wrong URL, or an unexpected failure): keep what it learned
            // since the last save, so the next run doesn't look the same files up (and use units) again.
            SaveQuietly(state);
            throw;
        }

        if (sawEverything && status.Outcome != "stopped")
        {
            int pruned = state.Prune(items.Select(i => i.Id.ToString("N")).ToHashSet());
            if (pruned > 0)
            {
                Count("forgotten (no longer in the library)");
            }
        }

        state.Save();
        progress.Report(100);
        await RefreshAndClearAsync(state, ct).ConfigureAwait(false);
        if (status.Outcome == "running")
        {
            status.Outcome = "completed";
        }

        _logger.LogInformation("ChapterDB: finished ({Requests} requests, {Charged} returned chapters). {Stats}",
            client.Requests, client.ChargedLookups,
            stats.Count == 0 ? "nothing to do" : string.Join(", ", stats.OrderBy(s => s.Key).Select(s => $"{s.Key}={s.Value}")));
    }

    private static bool IsLookupFailure(Exception ex, CancellationToken ct)
        => ex is HttpRequestException or JsonException or NotSupportedException
            || (ex is ChapterDbException && ex is not ChapterDbConfigException)
            || (ex is TaskCanceledException && !ct.IsCancellationRequested);

    /// <summary>Fills, refreshes or shares one item's chapters. Returns true when the item keeps chapters of
    /// its own (from the file or a person), which ChapterDB never replaces.</summary>
    internal async Task<bool> ProcessItemAsync(ChapterDbClient client, PluginState state, BaseItem item,
        Configuration.PluginConfiguration config, bool lookups, bool sharing, CancellationToken ct, Action<string> count)
    {
        var chapters = _jellyfin.GetChapters(item);
        bool possiblyGenerated = HasDummySignature(chapters, item.RunTimeTicks!.Value);
        string id = item.Id.ToString("N");
        if (!state.Files.ContainsKey(id) && !(lookups && chapters.Count == 0)
            && !((lookups || sharing) && possiblyGenerated) && !(sharing && chapters.Count >= MinChapters))
        {
            return chapters.Count > 0;
        }

        var record = state.Fingerprint(id, item.Path);
        NoteReplacedSegments(record, item);
        long durationMs = item.RunTimeTicks.Value / TicksPerMs;
        if (record.Size <= 0 || durationMs is <= 0 or > 24 * 60 * 60 * 1000)
        {
            count("unusable file");
            return false;
        }

        string currentDigest = ChapterDigest(chapters);
        bool restoredOriginal = false;
        if (record.AppliedFromChapterDb || (record.Applied is { } applied && currentDigest != applied.Digest))
        {
            // Legacy state and user edits cannot safely be refreshed or submitted, unless the
            // plugin's chapters are simply gone: Jellyfin re-probed the file (e.g. Refresh
            // metadata -> Replace all) and saved its own empty or generated list in their place.
            restoredOriginal = chapters.Count > 0
                && record.Applied is { } previous && ChapterDigest(previous.OriginalChapters) == currentDigest;
            bool discarded = chapters.Count == 0 || restoredOriginal
                || (possiblyGenerated && await EmbeddedChapterStartsAsync(item, record, ct).ConfigureAwait(false) is { Length: 0 });
            if (!discarded)
            {
                return false;
            }

            record.Applied = null;
            record.AppliedFromChapterDb = false;
            record.LegacyReplacement = false;
            record.PreviousFileChapterDigest = null;
            record.LastCheckedAt = null;
            count("reset");
            _logger.LogInformation("ChapterDB: chapters it applied to {Name} were replaced by Jellyfin; filling again", item.Name);
        }

        bool managed = record.Applied is not null || currentDigest == record.PreviousFileChapterDigest;
        bool generated = false;
        if (!managed && (possiblyGenerated || record.LegacyReplacement) && chapters.Count > 0)
        {
            if (await EmbeddedChapterStartsAsync(item, record, ct).ConfigureAwait(false) is not { } embedded)
            {
                return false;
            }

            generated = possiblyGenerated && embedded.Length == 0;
            if (record.LegacyReplacement && !generated
                && !chapters.Select(c => c.StartPositionTicks).SequenceEqual(embedded))
            {
                return false;
            }
        }

        // A restored original list was established as replaceable when the plugin first filled it.
        if (managed || generated || restoredOriginal || chapters.Count == 0)
        {
            if (lookups)
            {
                await FillAsync(client, state, record, item, config, chapters, currentDigest, managed, ct, count).ConfigureAwait(false);
            }

            return false;
        }

        if (sharing && chapters.Count >= MinChapters && state.IsCurrent(id, item.Path, record))
        {
            await ShareAsync(client, record, item, chapters, ct, count).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Skip markers for a file that keeps its own chapters: only from a match that would apply
    /// without asking (the exact file, or high confidence when that option is on), never changing chapters.</summary>
    internal async Task MarkersForOwnChaptersAsync(ChapterDbClient client, PluginState state, BaseItem item,
        Configuration.PluginConfiguration config, CancellationToken ct, Action<string> count)
    {
        string id = item.Id.ToString("N");
        var record = state.Fingerprint(id, item.Path);
        NoteReplacedSegments(record, item);
        long runtimeTicks = item.RunTimeTicks!.Value;
        if (record.Size <= 0 || runtimeTicks / TicksPerMs is <= 0 or > 24 * 60 * 60 * 1000 || record.Applied is not null)
        {
            return;
        }

        // Its own key: a file whose chapters are later removed is looked up for chapters straight away.
        bool approximate = config.AllowApproximateMatches && config.AutoApplyHighConfidence;
        string query = string.Join('|', config.ApiUrl.Trim(), config.IncludePending, approximate, "markers");
        var now = _now();
        if (record.LastCheckedAt is { } last && record.LastCheckedQuery == query && last <= now
            && now - last < RecheckDelay(record, config.CorrectionCheckDays))
        {
            count("checked recently");
            return;
        }

        if (record.LastCheckedQuery != query)
        {
            record.Misses = 0;
        }

        var title = TitleFor(item);
        var match = await client.MatchAsync(
            new MatchRequest(record.Hash, record.Size, runtimeTicks / TicksPerMs, title is null ? null : ToQuery(title),
                config.IncludePending, approximate),
            ct).ConfigureAwait(false);
        record.LastCheckedAt = now;
        record.LastCheckedQuery = query;
        record.LastLookupCharged = match is not null;

        var segments = match is { ChapterSet.Id: > 0, SourceRevision: > 0 } && AppliesWithoutAsking(match, config)
                       && !IsDismissed(record, match)
            ? SkipSegments(match, runtimeTicks)
            : [];
        if (match is null)
        {
            record.Misses++;
        }
        else
        {
            record.Misses = 0; // answered: checked again on the correction schedule, not the miss backoff
        }

        if (!state.IsCurrent(id, item.Path, record))
        {
            return;
        }

        var before = record.SkipSegments;
        if (segments.Length > 0)
        {
            record.MarkerSet = new MarkerSource(match!.ChapterSet!.Id, match.SourceRevision);
            record.SkipSegments = segments;
            count("skip markers for own chapters");
        }
        else
        {
            record.MarkerSet = null;
            record.SkipSegments = null;
            count(match is null ? "no markers" : "no usable markers");
        }

        if (!SameSegments(before, record.SkipSegments))
        {
            QueueSegmentRefresh(record, item);
        }
    }

    /// <summary>Re-queues a refresh saved as pending by an earlier run (a replaced file that had skip
    /// markers, or a change whose refresh never ran or failed).</summary>
    private void NoteReplacedSegments(FileRecord record, BaseItem item)
    {
        if (record.SegmentRefreshPending && !_segmentsChanged.Exists(i => i.Id == item.Id))
        {
            _segmentsChanged.Add(item); // cleared after the refresh succeeds (RefreshAndClearAsync)
        }
    }

    /// <summary>The item's skip markers changed: Jellyfin's stored segments must be refreshed. The pending
    /// flag is saved with the record, so the refresh survives a run that stops before it.</summary>
    internal void QueueSegmentRefresh(FileRecord record, BaseItem item)
    {
        record.SegmentRefreshPending = true;
        if (!_segmentsChanged.Exists(i => i.Id == item.Id))
        {
            _segmentsChanged.Add(item);
        }
    }

    private static bool IsDismissed(FileRecord record, MatchResponse match)
        => record.Dismissed is { } dismissed && dismissed.SetId == match.ChapterSet?.Id && dismissed.Revision == match.SourceRevision;

    /// <summary>Takes only the skip markers of a match that brings no usable chapters (markers only, or
    /// too few chapters) for a file ChapterDB has not applied chapters to. Returns false when there are none.</summary>
    private bool TakeMarkersOnly(FileRecord record, BaseItem item, MatchResponse match, Configuration.PluginConfiguration config, long runtimeTicks)
    {
        if (record.Applied is not null || !AppliesWithoutAsking(match, config) || IsDismissed(record, match)
            || match.ChapterSet is not { Id: > 0 } || match.SourceRevision <= 0
            || SkipSegments(match, runtimeTicks) is not { Length: > 0 } segments)
        {
            return false;
        }

        var before = record.SkipSegments;
        record.MarkerSet = new MarkerSource(match.ChapterSet.Id, match.SourceRevision);
        record.SkipSegments = segments;
        if (!SameSegments(before, segments))
        {
            QueueSegmentRefresh(record, item);
        }

        return true;
    }

    private void DropMarkersOnly(FileRecord record, BaseItem item)
    {
        if (record.MarkerSet is null)
        {
            return;
        }

        record.MarkerSet = null;
        if (record.Applied is null && record.SkipSegments is { Length: > 0 })
        {
            record.SkipSegments = null;
            QueueSegmentRefresh(record, item);
        }
    }

    private bool HasDummySignature(IReadOnlyList<ChapterInfo> chapters, long runtimeTicks)
    {
        long interval = _dummyChapterDuration() * TimeSpan.TicksPerSecond;
        if (interval <= 0 || runtimeTicks <= interval || runtimeTicks > TimeSpan.FromHours(12).Ticks
            || chapters.Count != runtimeTicks / interval)
        {
            return false;
        }

        string format = _chapterName();
        for (int i = 0; i < chapters.Count; i++)
        {
            if (chapters[i].StartPositionTicks != i * interval
                || chapters[i].Name != string.Format(CultureInfo.InvariantCulture, format, (i + 1).ToString(CultureInfo.InvariantCulture)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Starts of the chapters embedded in the file, probed once per fingerprint.
    /// Null when the origin of the item's chapters cannot be established.</summary>
    private async Task<long[]?> EmbeddedChapterStartsAsync(BaseItem item, FileRecord record, CancellationToken ct)
    {
        if (record.EmbeddedChapterStarts is { } known)
        {
            return known;
        }

        var media = await ProbeAsync(item, ct).ConfigureAwait(false);
        if (media?.Chapters is not { } embedded || media.MediaStreams?.Any(s => s.Type == MediaStreamType.Video) != true)
        {
            return null;
        }

        return record.EmbeddedChapterStarts = embedded.Select(c => c.StartPositionTicks).ToArray();
    }

    private async Task<MediaInfo?> ProbeAsync(BaseItem item, CancellationToken ct)
    {
        if (item is not Video { VideoType: VideoType.VideoFile, IsShortcut: false })
        {
            return null;
        }

        try
        {
            return await _probe(new MediaInfoRequest
            {
                ExtractChapters = true,
                MediaType = DlnaProfileType.Video,
                MediaSource = new MediaSourceInfo { Path = item.Path, Protocol = MediaProtocol.File },
            }, ct).ConfigureAwait(false);
        }
        catch (FfmpegException)
        {
            _logger.LogDebug("ChapterDB: could not establish chapter origin for {Name}", item.Name);
            return null;
        }
    }

    private async Task FillAsync(ChapterDbClient client, PluginState state, FileRecord record, BaseItem item,
        Configuration.PluginConfiguration config, IReadOnlyList<ChapterInfo> original, string currentDigest, bool managed,
        CancellationToken ct, Action<string> count)
    {
        // Same file, same settings, checked within the day: nothing new to learn yet.
        string query = string.Join('|', config.ApiUrl.Trim(), config.IncludePending, config.AllowApproximateMatches,
            config.AutoApplyHighConfidence);
        var now = _now();
        if (record.LastCheckedAt is { } last && record.LastCheckedQuery == query && last <= now
            && now - last < RecheckDelay(record, config.CorrectionCheckDays))
        {
            count("checked recently");
            return;
        }

        if (record.LastCheckedQuery != query)
        {
            record.Misses = 0; // new settings: start the backoff again
        }

        var title = TitleFor(item);
        long runtimeTicks = item.RunTimeTicks!.Value;
        var match = await client.MatchAsync(
            new MatchRequest(record.Hash, record.Size, runtimeTicks / TicksPerMs, title is null ? null : ToQuery(title),
                config.IncludePending, config.AllowApproximateMatches),
            ct).ConfigureAwait(false);
        record.LastCheckedAt = now;
        record.LastCheckedQuery = query;
        record.LastLookupCharged = match is not null;

        IReadOnlyList<ChapterInfo>? chapters;
        if (match is null)
        {
            record.Misses++;
            record.Suggested = null; // ChapterDB withdrew whatever it offered
            DropMarkersOnly(record, item);
            count("no match");
            if (!managed)
            {
                return;
            }

            chapters = record.Applied?.OriginalChapters ?? [];
        }
        else if (match.ChapterSet is not { Id: > 0 } || match.SourceRevision <= 0
            || !IsUsableMatch(match, config.AllowApproximateMatches)
            || (chapters = NavigationChapters(match, runtimeTicks)) is null)
        {
            record.Suggested = null; // whatever was offered before is no longer on offer
            if (TakeMarkersOnly(record, item, match, config, runtimeTicks))
            {
                // No chapters to add, but skip markers for this exact file.
                record.Misses = 0;
                count("skip markers only");
                return;
            }

            record.Misses++; // nothing this file can use
            DropMarkersOnly(record, item);
            count("unusable match");
            return;
        }
        else if (record.Dismissed is { } dismissed && dismissed.SetId == match.ChapterSet!.Id
                 && dismissed.Revision == match.SourceRevision)
        {
            // Rejected or undone by the administrator: not offered again until the set changes.
            record.Misses++;
            record.Suggested = null;
            count("dismissed by you");
            return;
        }
        else if (record.Applied is { } accepted && accepted.SetId == match.ChapterSet!.Id
                 && accepted.Revision == match.SourceRevision && !AppliesWithoutAsking(match, config))
        {
            // A suggestion the administrator accepted earlier: already applied, nothing new.
            record.Misses = 0;
            record.Suggested = null;
            count("accepted earlier");
            return;
        }
        else if (!AppliesWithoutAsking(match, config))
        {
            // An approximate match: a suggestion for the administrator, never applied silently
            // by design. Dashboard → Plugins → ChapterDB → Suggestions.
            // Checked again daily like any match, so a corrected or withdrawn set updates or
            // removes the suggestion before anyone accepts a stale one.
            record.Misses = 0;
            record.Suggested = new StoredSuggestion(match, currentDigest, now);
            count("suggestion waiting for you");
            return;
        }

        if (match is not null)
        {
            record.Misses = 0;
            record.Suggested = null;
        }

        // The library scan or a user could have changed metadata while the HTTP request was in flight.
        ct.ThrowIfCancellationRequested();
        if (!state.IsCurrent(item.Id.ToString("N"), item.Path, record)
            || item.RunTimeTicks != runtimeTicks || ChapterDigest(_jellyfin.GetChapters(item)) != currentDigest)
        {
            return;
        }

        string digest = ChapterDigest(chapters);
        if (digest != currentDigest)
        {
            _jellyfin.SaveChapters(item, chapters);
        }

        var segmentsBefore = record.SkipSegments;
        if (match is null)
        {
            record.Applied = null;
            record.SkipSegments = null;
            count("retracted");
            _logger.LogInformation("ChapterDB: retracted its chapters for {Name}", item.Name);
        }
        else
        {
            record.Applied = new AppliedChapterSet(match.ChapterSet!.Id, match.SourceRevision, digest,
                record.Applied?.OriginalChapters ?? (managed ? [] : original.ToArray()));
            record.MarkerSet = null;
            record.SkipSegments = SkipSegments(match, runtimeTicks);
            if (digest != currentDigest)
            {
                count(managed ? "refreshed" : "filled");
                _logger.LogInformation("ChapterDB: saved {Count} chapters for {Name} ({Match}, {Compatibility})",
                    chapters.Count, item.Name, match.Match, match.TargetCompatibility);
            }
        }

        if (!SameSegments(segmentsBefore, record.SkipSegments))
        {
            QueueSegmentRefresh(record, item);
        }

        record.PreviousFileChapterDigest = null;
        record.LegacyReplacement = false;
        if (digest != currentDigest)
        {
            state.Save();
        }
    }

    private void SaveQuietly(PluginState state)
    {
        try
        {
            state.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("ChapterDB: could not save state.json ({Message})", ex.Message);
        }
    }

    internal static bool SameSegments(SkipSegment[]? a, SkipSegment[]? b)
        => (a ?? []).SequenceEqual(b ?? []);

    /// <summary>Jellyfin keeps stored media segments until a provider run overwrites them, so a retracted, rejected
    /// or changed ChapterDB set must re-run the providers for that item; otherwise stale skip buttons remain.
    /// Runs after state.json is saved, because the provider reads it.</summary>
    internal async Task RefreshAndClearAsync(PluginState state, CancellationToken ct)
    {
        // A replaced file's pending refresh stays in state.json until it succeeds.
        bool cleared = false;
        foreach (var item in await RefreshChangedSegmentsAsync(ct).ConfigureAwait(false))
        {
            if (state.Files.TryGetValue(item.Id.ToString("N"), out var r) && r.SegmentRefreshPending)
            {
                r.SegmentRefreshPending = false;
                cleared = true;
            }
        }

        if (cleared)
        {
            state.Save();
        }
    }

    private async Task<List<BaseItem>> RefreshChangedSegmentsAsync(CancellationToken ct)
    {
        var done = new List<BaseItem>();
        if (_refreshSegments is null)
        {
            done.AddRange(_segmentsChanged.DistinctBy(i => i.Id));
            _segmentsChanged.Clear();
            return done;
        }

        foreach (var item in _segmentsChanged.DistinctBy(i => i.Id).ToList())
        {
            try
            {
                await _refreshSegments(item, ct).ConfigureAwait(false);
                done.Add(item);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("ChapterDB: could not refresh skip segments for {Name}: {Message}", item.Name, ex.Message);
            }
        }

        _segmentsChanged.Clear();
        return done;
    }

    /// <summary>How long an unchanged file waits before it is looked up again: after an answer (a match,
    /// suggestion or markers), <paramref name="correctionDays"/> days to pick up corrections (0: never,
    /// until the file or the settings change); after consecutive misses 1, 3, 7, 14, then 30 days.
    /// Spread by up to 10% per file so a library's checks don't all come due in one run.</summary>
    internal static TimeSpan RecheckDelay(FileRecord record, int correctionDays)
    {
        int days;
        if (record.Misses <= 0)
        {
            if (correctionDays <= 0)
            {
                return TimeSpan.MaxValue;
            }

            days = Math.Min(correctionDays, 365);
            if (days < 7)
            {
                return TimeSpan.FromDays(days); // short schedules stay exact: a daily run checks daily
            }
        }
        else
        {
            days = MissBackoffDays[Math.Min(record.Misses, MissBackoffDays.Length) - 1];
        }

        int spread = 0;
        foreach (char c in record.Hash)
        {
            spread = ((spread * 31) + c) % 21;
        }

        return TimeSpan.FromDays(days * (1 + ((spread - 10) / 100.0)));
    }

    /// <summary>Exact fingerprint matches only, unless the advanced option allows approximate
    /// matches the server rates high_confidence.</summary>
    internal static bool AppliesWithoutAsking(MatchResponse match, Configuration.PluginConfiguration config)
        => (match.Match, match.TargetCompatibility) is ("exact", "exact")
            || (config.AutoApplyHighConfidence && config.AllowApproximateMatches && match.Confidence == "high_confidence");

    private static bool IsUsableMatch(MatchResponse match, bool allowApproximate)
        => (match.Match, match.TargetCompatibility) switch
        {
            ("exact", "exact") => true,
            ("runtime" or "pal", "confirmed") => true,
            ("runtime" or "pal", "candidate") => allowApproximate,
            _ => false,
        };

    /// <summary>Intro, recap, credits and preview markers of the matched set, clamped to the file.
    /// Markers without an end, or that are empty or overlap the end, are dropped.</summary>
    internal static SkipSegment[] SkipSegments(MatchResponse match, long runtimeTicks)
    {
        long runtimeMs = runtimeTicks / TicksPerMs;
        return (match.Chapters ?? [])
            .Where(c => c is { Kind: "intro" or "recap" or "credits" or "preview", StartMs: long, EndMs: long })
            .Select(c => new SkipSegment(c!.Kind!, c.StartMs!.Value, Math.Min(c.EndMs!.Value, runtimeMs)))
            .Where(s => s.StartMs >= 0 && s.EndMs > s.StartMs)
            .OrderBy(s => s.StartMs)
            .ToArray();
    }

    private static List<ChapterInfo>? NavigationChapters(MatchResponse match, long runtimeTicks)
    {
        var ordinary = match.Chapters?.Where(c => c?.Kind == "chapter").ToArray();
        if (ordinary is not { Length: >= MinChapters })
        {
            return null;
        }

        var chapters = new List<ChapterInfo>(ordinary.Length);
        long previous = -1;
        foreach (var chapter in ordinary)
        {
            if (chapter!.StartMs is not long start || start <= previous || start > long.MaxValue / TicksPerMs
                || start * TicksPerMs >= runtimeTicks)
            {
                return null;
            }

            chapters.Add(new ChapterInfo { StartPositionTicks = start * TicksPerMs, Name = chapter.Name });
            previous = start;
        }

        return chapters;
    }

    private async Task ShareAsync(ChapterDbClient client, FileRecord record, BaseItem item,
        IReadOnlyList<ChapterInfo> chapters, CancellationToken ct, Action<string> count)
    {
        var title = TitleFor(item);
        if (title is null)
        {
            count("no ids");
            return;
        }

        var (source, edition) = ReleaseLabel.Derive(item.Path);
        var payload = new SubmitPayload(
            title,
            new SubmitRelease(record.Hash, record.Size, item.RunTimeTicks!.Value / TicksPerMs, source, edition),
            ToSubmitChapters(chapters, item.RunTimeTicks.Value / TicksPerMs));
        if (payload.Chapters.Count < MinChapters)
        {
            return;
        }

        // Hash the shared fields as before, without source_kind, so files already shared aren't sent again.
        string digest = Digest(new SharedDigest(payload.Title, payload.Release, payload.Chapters));
        if (record.SubmittedDigest == digest)
        {
            count("unchanged");
            return;
        }

        string outcome = await client.SubmitAsync(payload, ct).ConfigureAwait(false);
        record.SubmittedDigest = digest;
        count($"shared: {outcome}");
        _logger.LogDebug("ChapterDB: shared {Name}: {Outcome}", item.Name, outcome);
    }

    /// <summary>Converts local navigation points to milliseconds, sorted and de-duplicated.</summary>
    internal static List<SubmitChapter> ToSubmitChapters(IEnumerable<ChapterInfo> chapters, long durationMs)
    {
        var seen = new HashSet<long>();
        return chapters
            .Where(c => c.StartPositionTicks >= 0)
            .Select(c => (Ms: c.StartPositionTicks / TicksPerMs, c.Name))
            .Where(c => c.Ms < durationMs)
            .OrderBy(c => c.Ms)
            .Where(c => seen.Add(c.Ms))
            .Select(c =>
            {
                string? name = string.IsNullOrWhiteSpace(c.Name) ? null : c.Name.Trim();
                return new SubmitChapter(c.Ms, name is { Length: > 200 } ? name[..200] : name);
            })
            .ToList();
    }

    private static string ChapterDigest(IReadOnlyList<ChapterInfo> chapters)
        => Digest(chapters.Select(c => new { c.StartPositionTicks, Name = c.Name ?? string.Empty }));

    private static string Digest<T>(T value)
        => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    private static SubmitTitle? TitleFor(BaseItem item)
    {
        switch (item)
        {
            case Episode ep when ep.Series is not null && ep.IndexNumber is not null
                                 && (ep.IndexNumberEnd is null || ep.IndexNumberEnd == ep.IndexNumber):
                // Series IDs say which show; the episode's own IDs say which
                // episode, whatever numbering (DVD, aired, absolute) is in use.
                return Title("episode", ep.Series, ep.ParentIndexNumber, ep.IndexNumber, null, null) is { } t
                    ? t with
                    {
                        EpisodeTvdbId = ParseId(ep.GetProviderId(MetadataProvider.Tvdb)),
                        EpisodeTmdbId = ParseId(ep.GetProviderId(MetadataProvider.Tmdb)),
                        EpisodeImdbId = ImdbId(ep.GetProviderId(MetadataProvider.Imdb)),
                    }
                    : null;
            case Episode:
                return null;
            default:
                return Title("movie", item, null, null, item.Name, item.ProductionYear);
        }
    }

    private static SubmitTitle? Title(string mediaType, BaseItem idSource, int? season, int? episode, string? name, int? year)
    {
        int? tmdb = ParseId(idSource.GetProviderId(MetadataProvider.Tmdb));
        int? tvdb = ParseId(idSource.GetProviderId(MetadataProvider.Tvdb));
        int? anilist = ParseId(idSource.ProviderIds.TryGetValue("AniList", out var a) ? a : null);
        if (tmdb is null && tvdb is null && anilist is null)
        {
            return null;
        }

        return new SubmitTitle(mediaType, tmdb, tvdb, anilist, season, episode,
            name is { Length: > 500 } ? name[..500] : name, year is >= 1870 and <= 2100 ? year : null);
    }

    private static TitleQuery ToQuery(SubmitTitle t)
        => new(t.MediaType, t.TmdbId, t.TvdbId, t.AnilistId, t.Season, t.Episode, t.EpisodeTvdbId, t.EpisodeTmdbId, t.EpisodeImdbId);

    internal static string? ImdbId(string? value)
    {
        string v = value?.Trim() ?? string.Empty;
        return v.Length is >= 7 and <= 12 && v.StartsWith("tt", StringComparison.Ordinal) && v[2..].All(char.IsAsciiDigit) ? v : null;
    }

    private static int? ParseId(string? value)
        => int.TryParse(value, out var id) && id > 0 ? id : null;
}
