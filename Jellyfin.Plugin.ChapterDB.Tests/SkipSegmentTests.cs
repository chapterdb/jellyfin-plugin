using Jellyfin.Data.Enums;
using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

public class SkipSegmentTests
{
    private static MatchedChapter C(string kind, long start, long? end = null)
        => new() { Kind = kind, StartMs = start, EndMs = end, Name = kind };

    [Fact]
    public void KeepsSkipMarkersWithEndsClampedToTheFile()
    {
        var match = new MatchResponse
        {
            Chapters =
            [
                C("chapter", 0), C("intro", 90_000, 180_000), C("chapter", 180_000),
                C("credits", 1_290_000, 9_999_000), C("recap", 5_000), C("preview", 500, 400), null,
            ],
        };
        var segments = ChapterSync.SkipSegments(match, 1_420_000 * TimeSpan.TicksPerMillisecond);
        Assert.Equal(
            [new SkipSegment("intro", 90_000, 180_000), new SkipSegment("credits", 1_290_000, 1_420_000)],
            segments);
    }

    [Fact]
    public void ServesSegmentsOnlyForFilesFilledFromChapterDb()
    {
        var id = Guid.NewGuid();
        var segments = new[] { new SkipSegment("intro", 1_000, 2_000), new SkipSegment("credits", 5_000, 6_000) };
        Assert.Empty(SkipSegmentProvider.ToSegments(id, null));
        Assert.Empty(SkipSegmentProvider.ToSegments(id, new FileRecord { SkipSegments = segments }));

        var applied = new FileRecord
        {
            Applied = new AppliedChapterSet(7, 1, "d", []),
            SkipSegments = segments,
        };
        var dtos = SkipSegmentProvider.ToSegments(id, applied);
        Assert.Equal([MediaSegmentType.Intro, MediaSegmentType.Outro], dtos.Select(d => d.Type));
        Assert.Equal(1_000 * TimeSpan.TicksPerMillisecond, dtos[0].StartTicks);
        Assert.All(dtos, d => Assert.Equal(id, d.ItemId));
    }
}
