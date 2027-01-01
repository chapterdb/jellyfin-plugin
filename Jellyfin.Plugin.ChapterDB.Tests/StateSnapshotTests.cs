using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

[Collection("StateSnapshot")]
public class StateSnapshotTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cdb-snapshot-" + Guid.NewGuid().ToString("N"));

    public StateSnapshotTests()
    {
        StateSnapshot.Reset();
    }

    public void Dispose()
    {
        StateSnapshot.Reset();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    private void Save(params (string Id, SkipSegment[] Segments)[] items)
    {
        var state = PluginState.Load(_folder);
        foreach (var (id, segments) in items)
        {
            state.Files[id] = new FileRecord { Applied = new AppliedChapterSet(1, 1, "d", []), SkipSegments = segments };
        }

        state.Save();
    }

    [Fact]
    public void ReadsTheFileOncePerVersion()
    {
        Save(("a", [new SkipSegment("intro", 1000, 2000)]));
        for (var i = 0; i < 500; i++)
        {
            Assert.True(StateSnapshot.For(_folder).Files.ContainsKey("a"));
        }

        Assert.Equal(1, StateSnapshot.Loads);
    }

    [Fact]
    public void ReloadsWhenTheFileChanges()
    {
        Save(("a", [new SkipSegment("intro", 1000, 2000)]));
        Assert.False(StateSnapshot.For(_folder).Files.ContainsKey("b"));
        Save(("a", [new SkipSegment("intro", 1000, 2000)]), ("b", [new SkipSegment("credits", 5000, 6000)]));
        File.SetLastWriteTimeUtc(Path.Combine(_folder, "state.json"), DateTime.UtcNow.AddSeconds(5));
        Assert.True(StateSnapshot.For(_folder).Files.ContainsKey("b"));
        Assert.Equal(2, StateSnapshot.Loads);
    }

    [Fact]
    public void MissingStateServesNothing()
    {
        Directory.CreateDirectory(_folder);
        Assert.Empty(StateSnapshot.For(_folder).Files);
    }
}
