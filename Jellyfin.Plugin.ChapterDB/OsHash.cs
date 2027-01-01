using System.Buffers.Binary;

namespace Jellyfin.Plugin.ChapterDB;

/// <summary>
/// OpenSubtitles hash: file size plus the 64-bit little-endian sums of the first
/// and last 64 KiB. Must produce exactly what the other ChapterDB clients produce
/// (for example ChapterDB Connect), including for files under 64 KiB.
/// </summary>
public static class OsHash
{
    private const int Chunk = 64 * 1024;

    public static string Compute(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.RandomAccess);
        long size = stream.Length;
        ulong hash = unchecked((ulong)size);

        var head = ReadUpTo(stream, 0, Chunk);
        var tail = ReadUpTo(stream, Math.Max(0, size - Chunk), Chunk);
        unchecked
        {
            hash += SumWords(head);
            hash += SumWords(tail);
        }

        return hash.ToString("x16");
    }

    private static byte[] ReadUpTo(Stream stream, long offset, int count)
    {
        stream.Seek(offset, SeekOrigin.Begin);
        var buf = new byte[count];
        int total = 0;
        while (total < count)
        {
            int n = stream.Read(buf, total, count - total);
            if (n == 0)
            {
                break;
            }

            total += n;
        }

        // Zero-pad to whole 8-byte words, as the other ChapterDB clients do.
        int padded = (total + 7) / 8 * 8;
        Array.Resize(ref buf, padded);
        return buf;
    }

    private static ulong SumWords(byte[] buf)
    {
        ulong sum = 0;
        unchecked
        {
            for (int i = 0; i < buf.Length; i += 8)
            {
                sum += BinaryPrimitives.ReadUInt64LittleEndian(buf.AsSpan(i, 8));
            }
        }

        return sum;
    }
}
