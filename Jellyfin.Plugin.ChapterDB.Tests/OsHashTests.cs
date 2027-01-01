using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

/// <summary>
/// The plugin's hash must equal Connect's byte for byte, or exact-file lookups
/// silently miss. These vectors are shared with ChapterDB Connect's
/// tests.
/// </summary>
public class OsHashTests
{
    public static IEnumerable<object[]> Vectors()
    {
        yield return new object[] { Enumerable.Range(0, 300_001).Select(i => (byte)((i * 7 + 13) % 256)).ToArray(), "bfff3f7fc004b3e1" };
        yield return new object[] { "abc"u8.ToArray(), "0000000000c6c4c5" };
        yield return new object[] { Enumerable.Repeat((byte)0xFF, 200_000).ToArray(), "000000000002cd40" };
        yield return new object[] { Enumerable.Range(0, 65_536).Select(i => (byte)(i % 251)).ToArray(), "d48b4000b76d0d86" };
    }

    [Theory]
    [MemberData(nameof(Vectors))]
    public void MatchesConnect(byte[] data, string expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, data);
            Assert.Equal(expected, OsHash.Compute(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
