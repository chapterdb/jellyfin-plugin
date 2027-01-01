using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

public class SubmitChaptersTests
{
    private static ChapterInfo At(double seconds, string? name = null)
        => new() { StartPositionTicks = (long)(seconds * TimeSpan.TicksPerSecond), Name = name };

    [Fact]
    public void SortsDedupesClipsAndPreservesGenericNamesOfUnknownOrigin()
    {
        var result = ChapterSync.ToSubmitChapters(new[]
        {
            At(600, "Chapter 3"),
            At(0, "Main Title"),
            At(300, "  Chapter 2  "),
            At(300, "duplicate"),         // same start: dropped
            At(900, "Chapter 7"),         // not its position, so it's a real name: kept
            At(7200, "after the end"),    // past the duration: dropped
        }, durationMs: 7_000_000);

        Assert.Equal(new[] { 0L, 300_000, 600_000, 900_000 }, result.Select(c => c.StartMs));
        Assert.Equal(new string?[] { "Main Title", "Chapter 2", "Chapter 3", "Chapter 7" }, result.Select(c => c.Name));
    }
}

public class ImdbIdTests
{
    [Theory]
    [InlineData("tt0579539", "tt0579539")]
    [InlineData(" tt0133093 ", "tt0133093")]
    [InlineData("nm0000206", null)]
    [InlineData("tt12", null)]
    [InlineData("ttabcdefg", null)]
    [InlineData(null, null)]
    public void OnlyWellFormedImdbIdsAreSent(string? input, string? expected)
        => Assert.Equal(expected, ChapterSync.ImdbId(input));
}
