using System.Text.Json;
using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

/// <summary>Same cases as the other ChapterDB clients: Fixtures/release-labels.json.</summary>
public class ReleaseLabelTests
{
    public static IEnumerable<object?[]> Cases()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "release-labels.json")));
        foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            yield return new object?[]
            {
                c.GetProperty("path").GetString(),
                c.GetProperty("source").ValueKind == JsonValueKind.Null ? null : c.GetProperty("source").GetString(),
                c.GetProperty("edition").ValueKind == JsonValueKind.Null ? null : c.GetProperty("edition").GetString(),
            };
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void MatchesSharedVectors(string path, string? source, string? edition)
    {
        Assert.Equal((source, edition), ReleaseLabel.Derive(path));
    }
}
