using MediaBrowser.Controller;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ChapterDB;

/// <summary>Dashboard → Scheduled Tasks. Runs daily and on demand.</summary>
public sealed class FetchChaptersTask : IScheduledTask
{
    private readonly ChapterSync _sync;
    private readonly UpdateCheck? _updates;

    public FetchChaptersTask(ILibraryManager libraryManager, IItemRepository itemRepository, IChapterManager chapterManager,
        IHttpClientFactory httpClientFactory, ILogger<FetchChaptersTask> logger,
        IServerConfigurationManager serverConfiguration, ILocalizationManager localization, IMediaEncoder encoder,
        IMediaSegmentManager segmentManager)
    {
        _sync = new ChapterSync(libraryManager, itemRepository, chapterManager, httpClientFactory, logger, serverConfiguration, localization, encoder, segmentManager);
        _updates = UpdateCheck.ForPlugin(httpClientFactory, logger);
    }

    public string Name => "Fetch chapters from ChapterDB";

    public string Key => "ChapterDBFetchChapters";

    public string Description => "Runs the selected ChapterDB mode to contribute local chapters, enrich the library, or both.";

    public string Category => "ChapterDB";

    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        _updates?.StartDaily(); // at most once a day, in the background; never delays or stops the run
        return _sync.RunAsync(progress, cancellationToken);
    }

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
#if JELLYFIN_10_11_OR_NEWER
            Type = TaskTriggerInfoType.IntervalTrigger,
#else
            Type = TaskTriggerInfo.TriggerInterval,
#endif
            IntervalTicks = TimeSpan.FromHours(24).Ticks,
        };
    }
}

/// <summary>Runs after every library scan, so new files get chapters right away.</summary>
public sealed class FetchChaptersAfterScan : ILibraryPostScanTask
{
    private readonly ChapterSync _sync;
    private readonly UpdateCheck? _updates;

    public FetchChaptersAfterScan(ILibraryManager libraryManager, IItemRepository itemRepository, IChapterManager chapterManager,
        IHttpClientFactory httpClientFactory, ILogger<FetchChaptersAfterScan> logger,
        IServerConfigurationManager serverConfiguration, ILocalizationManager localization, IMediaEncoder encoder,
        IMediaSegmentManager segmentManager)
    {
        _sync = new ChapterSync(libraryManager, itemRepository, chapterManager, httpClientFactory, logger, serverConfiguration, localization, encoder, segmentManager);
        _updates = UpdateCheck.ForPlugin(httpClientFactory, logger);
    }

    public Task Run(IProgress<double> progress, CancellationToken cancellationToken)
    {
        _updates?.StartDaily();
        return _sync.RunAsync(progress, cancellationToken);
    }
}
