using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller;
using MediaBrowser.Model;
using MediaBrowser.Model.MediaSegments;

namespace Jellyfin.Plugin.ChapterDB;

/// <summary>
/// Serves the intro, recap, credits and preview markers of the
/// ChapterDB set the plugin applied as Jellyfin media segments (10.10+), so clients can show skip
/// buttons. Reads only the plugin's own state: no network call happens here. Served for files whose
/// chapters came from ChapterDB, and for files whose skip markers did (their own chapters stay).
/// </summary>
public sealed class SkipSegmentProvider : IMediaSegmentProvider
{
    private const long TicksPerMs = TimeSpan.TicksPerMillisecond;

    /// <inheritdoc />
    public string Name => "ChapterDB";

    /// <inheritdoc />
    public ValueTask<bool> Supports(BaseItem item) => ValueTask.FromResult(item is Movie or Episode);

    /// <inheritdoc />
    public Task<IReadOnlyList<MediaSegmentDto>> GetMediaSegments(MediaSegmentGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var plugin = Plugin.Instance;
        if (plugin is null)
        {
            return Task.FromResult<IReadOnlyList<MediaSegmentDto>>([]);
        }

        // One parsed snapshot per state.json version, not one parse per item (a full scan asks item by item).
        StateSnapshot.For(plugin.DataFolderPath).Files.TryGetValue(request.ItemId.ToString("N"), out var record);
        return Task.FromResult(ToSegments(request.ItemId, record));
    }

#if JELLYFIN_12_OR_NEWER
    /// <inheritdoc />
    /// <remarks>Nothing to clean up: segments come from the plugin's own state, no data is extracted per item.</remarks>
    public Task CleanupExtractedData(Guid itemId, CancellationToken cancellationToken) => Task.CompletedTask;

#endif
    internal static IReadOnlyList<MediaSegmentDto> ToSegments(Guid itemId, FileRecord? record)
    {
        if (record is null || (record.Applied is null && !record.AppliedFromChapterDb && record.MarkerSet is null))
        {
            return [];
        }

        return (record.SkipSegments ?? [])
            .Select(s => (Type: TypeOf(s.Kind), s.StartMs, s.EndMs))
            .Where(s => s.Type is not null && s.EndMs > s.StartMs)
            .Select(s => new MediaSegmentDto
            {
                Id = Guid.NewGuid(),
                ItemId = itemId,
                Type = s.Type!.Value,
                StartTicks = s.StartMs * TicksPerMs,
                EndTicks = s.EndMs * TicksPerMs,
            })
            .ToList();
    }

    internal static MediaSegmentType? TypeOf(string kind) => kind switch
    {
        "intro" => MediaSegmentType.Intro,
        "credits" => MediaSegmentType.Outro,
        "recap" => MediaSegmentType.Recap,
        "preview" => MediaSegmentType.Preview,
        _ => null,
    };
}
