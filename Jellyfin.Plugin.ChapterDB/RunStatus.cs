using System.Text.Json;

namespace Jellyfin.Plugin.ChapterDB;

/// <summary>What the last run did, for the settings page. Stored as status.json beside state.json.
/// Holds counts and short messages only: no API key, file paths or item names.</summary>
public sealed class RunStatus
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>completed, stopped (with <see cref="Message"/>), cancelled or failed.</summary>
    public string Outcome { get; set; } = "never";
    public string? Message { get; set; }
    public int Items { get; set; }
    public int Requests { get; set; }
    public int ChargedLookups { get; set; }
    public int Misses { get; set; }
    public int Reused { get; set; }
    public int Failures { get; set; }
    public Dictionary<string, int> Counts { get; set; } = new();
    public List<string> Errors { get; set; } = [];
    public QuotaSnapshot? Quota { get; set; }

    /// <summary>The server's upgrade offer when this run stopped at the allowance or read limit (newer servers only).
    /// Replaced by every run, so it disappears once a run no longer hits the limit.</summary>
    public UpgradeOffer? Upgrade { get; set; }

    public static string PathIn(string folder) => Path.Combine(folder, "status.json");

    public static RunStatus Load(string folder)
    {
        try
        {
            string path = PathIn(folder);
            return File.Exists(path) ? JsonSerializer.Deserialize<RunStatus>(File.ReadAllText(path), Json) ?? new() : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return new();
        }
    }

    public void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        string path = PathIn(folder), tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }

    public void AddError(string message)
    {
        Failures++;
        if (Errors.Count < 10)
        {
            Errors.Add(message.Length > 300 ? message[..300] : message);
        }
    }
}
