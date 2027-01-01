using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

public class SuggestionSegmentsTests
{
    [Fact]
    public void SameSegmentsTreatsNullAndEmptyAlike()
    {
        // Accept and undo queue a segment refresh only when the skip markers really change.
        Assert.True(ChapterSync.SameSegments(null, []));
        var intro = new SkipSegment("intro", 0, 90_000);
        Assert.False(ChapterSync.SameSegments([intro], null));
        Assert.True(ChapterSync.SameSegments([intro], [new SkipSegment("intro", 0, 90_000)]));
    }
}
