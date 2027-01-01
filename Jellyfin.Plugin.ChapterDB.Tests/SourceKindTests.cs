using System.Text.Json;
using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

public class SourceKindTests
{
    private static readonly SubmitTitle Title = new("movie", 603, null, null, null, null, "The Matrix", 1999);
    private static readonly SubmitRelease Release = new("8e245d9679d31e12", 12_909_756, 8_160_000, "bluray", null);
    private static readonly SubmitChapter[] Chapters = { new(0, "Main Title"), new(293_000, "Trinity Escapes") };

    [Fact]
    public void SubmissionsDeclareEmbeddedChapters()
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new SubmitPayload(Title, Release, Chapters)));
        Assert.Equal("embedded", doc.RootElement.GetProperty("source_kind").GetString());
    }

    [Fact]
    public void SharedDigestSerializesLikeThePayloadWithoutSourceKind()
    {
        // The record of what was already shared hashes these bytes; they must not change, or every file is resent.
        string shared = JsonSerializer.Serialize(new SharedDigest(Title, Release, Chapters));
        string payload = JsonSerializer.Serialize(new SubmitPayload(Title, Release, Chapters));
        Assert.Equal(payload.Replace(",\"source_kind\":\"embedded\"", string.Empty), shared);
        Assert.DoesNotContain("source_kind", shared);
    }
}
