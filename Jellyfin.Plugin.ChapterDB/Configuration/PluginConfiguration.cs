using System.Text.Json.Serialization;
using System.Xml.Serialization;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.ChapterDB.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>ChapterDB API base URL, e.g. https://chapterdb.example.com.</summary>
    public string ApiUrl { get; set; } = string.Empty;

    /// <summary>API key with read and/or submit scopes for the selected operations.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Also use pending chapter sets. On by default: most sets are still
    /// awaiting confirmations, and verified sets still win when both exist.</summary>
    public bool IncludePending { get; set; } = true;

    /// <summary>Which one-time settings upgrades have run. Missing (0) in configurations
    /// saved before 0.3.1, which <see cref="Upgrade"/> then brings forward.</summary>
    public int SettingsVersion { get; set; }

    /// <summary>The settings version this release writes.</summary>
    public const int CurrentSettingsVersion = 1;

    /// <summary>Brings an older saved configuration forward. Returns true if anything changed.</summary>
    public bool Upgrade()
    {
        if (SettingsVersion >= CurrentSettingsVersion)
        {
            return false;
        }

        // 0.3.1: pending sets on, since almost no sets are verified yet and the
        // old default left most files unmatched.
        IncludePending = true;
        SettingsVersion = CurrentSettingsVersion;
        return true;
    }

    /// <summary>Allow runtime and PAL candidates without recorded target compatibility.
    /// On by default, like the v0.2 "same running time" option it replaces.</summary>
    public bool AllowApproximateMatches { get; set; } = true;

    /// <summary>Advanced: also apply approximate matches the server rates high_confidence
    /// (corroborated, unambiguous; about 88% right in ChapterDB's tests). Off by default:
    /// only exact fingerprint matches are applied without asking.
    /// Matches rated "possible", and matches from servers that don't rate them, are never applied.</summary>
    public bool AutoApplyHighConfidence { get; set; }

    /// <summary>The v0.2 name of <see cref="AllowApproximateMatches"/>. Read from older
    /// saved configurations so their choice carries over; never written again, and
    /// hidden from the dashboard API so a stale value cannot override the new one.</summary>
    [JsonIgnore]
    public bool AllowRuntimeMatches
    {
        get => AllowApproximateMatches;
        set => AllowApproximateMatches = value;
    }

    /// <summary>Tells XmlSerializer not to write <see cref="AllowRuntimeMatches"/>.</summary>
    public bool ShouldSerializeAllowRuntimeMatches() => false;

    /// <summary>Existing installations always performed lookups. Keep that default
    /// independently of the opt-in to sharing.</summary>
    public bool EnrichLibrary { get; set; } = true;

    /// <summary>Opt-in: submit chapters found in this library's files to ChapterDB.
    /// Needs the "submit" scope on the API key. Off by default.</summary>
    public bool ShareChapters { get; set; }
}
