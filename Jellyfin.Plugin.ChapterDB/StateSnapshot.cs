namespace Jellyfin.Plugin.ChapterDB;

/// <summary>
/// Read-only view of the plugin's state for the media segment provider. Jellyfin asks for segments item by
/// item during a library-wide scan; re-reading and parsing state.json each time costs O(items²) for a full
/// scan. The snapshot is reloaded only when the file changed (last write time or length).
/// </summary>
internal sealed class StateSnapshot
{
    private static readonly object Gate = new();
    private static StateSnapshot? _current;

    private StateSnapshot(string folder, DateTime written, long length, IReadOnlyDictionary<string, FileRecord> files)
    {
        Folder = folder;
        Written = written;
        Length = length;
        Files = files;
    }

    internal string Folder { get; }

    internal DateTime Written { get; }

    internal long Length { get; }

    internal IReadOnlyDictionary<string, FileRecord> Files { get; }

    /// <summary>How many times the file was actually read (for tests).</summary>
    internal static int Loads { get; private set; }

    internal static StateSnapshot For(string folder)
    {
        var file = new FileInfo(Path.Combine(folder, "state.json"));
        var written = file.Exists ? file.LastWriteTimeUtc : DateTime.MinValue;
        var length = file.Exists ? file.Length : -1;
        lock (Gate)
        {
            var current = _current;
            if (current is not null && current.Folder == folder && current.Written == written && current.Length == length)
            {
                return current;
            }

            Loads++;
            var state = PluginState.Load(folder);
            _current = new StateSnapshot(folder, written, length, new Dictionary<string, FileRecord>(state.Files));
            return _current;
        }
    }

    /// <summary>A read-only copy as a <see cref="PluginState"/> (for counting; never saved).</summary>
    internal PluginState AsState() => PluginState.InMemory(Files);

    internal static void Reset()
    {
        lock (Gate)
        {
            _current = null;
            Loads = 0;
        }
    }
}
