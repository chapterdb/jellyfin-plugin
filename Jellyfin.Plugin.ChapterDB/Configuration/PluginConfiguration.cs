using System.Text.Json.Serialization;
using System.Xml.Serialization;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.ChapterDB.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>The public ChapterDB service. Self-hosted or test servers can be set instead.</summary>
    public const string DefaultApiUrl = "https://chapterdb.net";

    /// <summary>ChapterDB API base URL. A bare host name means https.</summary>
    public string ApiUrl { get; set; } = DefaultApiUrl;

    /// <summary>API key with read and/or submit scopes for the selected operations. Stored in the
    /// plugin's XML configuration on this server; never returned by the dashboard API
    /// (<see cref="HasApiKey"/> says whether one is saved).</summary>
    [JsonIgnore]
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Write-only view of <see cref="ApiKey"/> for the dashboard: a non-empty value posted
    /// as "ApiKey" replaces the saved key; reading it always gives nothing, so the key never goes
    /// back to a browser. Not written to the XML file (the real key is).</summary>
    [XmlIgnore]
    [JsonPropertyName("ApiKey")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ApiKeyInput
    {
        get => null;
        set
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                ApiKey = value.Trim();
            }
        }
    }

    /// <summary>Whether a key is saved (shown on the settings page instead of the key).</summary>
    public bool HasApiKey => !string.IsNullOrWhiteSpace(ApiKey);

    /// <summary>Days between checks of a file that already has a ChapterDB match, to pick up
    /// corrections: 7, 30 (default) or 90; 0 checks again only when the file or the lookup settings
    /// change. Each check that returns a chapter set uses one unit of the account's allowance, so
    /// this sets most of the plugin's monthly use. Files without a match back off on their own
    /// schedule (1, 3, 7, 14, then 30 days) and don't use units.</summary>
    public int CorrectionCheckDays { get; set; } = 30;

    /// <summary>Files with their own chapters keep them; with this on, the plugin still asks
    /// ChapterDB for skip markers (intro, credits, recap, preview) of that exact file and serves them
    /// as Jellyfin media segments. Looked up after everything else in a run, so it never takes the
    /// allowance from files that need chapters. On for new installations; an installation updated
    /// from 0.6 or earlier starts with it off (those lookups use units 0.6 never used), until the
    /// administrator turns it on.</summary>
    public bool SkipMarkersForOwnChapters { get; set; } = true;

    /// <summary>Also use pending chapter sets. On by default: most sets are still
    /// awaiting confirmations, and verified sets still win when both exist.</summary>
    public bool IncludePending { get; set; } = true;

    /// <summary>Which one-time settings upgrades have run. Missing (0) in configurations
    /// saved before 0.3.1, which <see cref="Upgrade"/> then brings forward.</summary>
    public int SettingsVersion { get; set; }

    /// <summary>The settings version this release writes.</summary>
    public const int CurrentSettingsVersion = 2;

    /// <summary>Brings an older saved configuration forward. Returns true if anything changed.
    /// <paramref name="savedBefore"/> says whether a configuration file already existed (an update
    /// rather than a new installation).</summary>
    public bool Upgrade(bool savedBefore = true)
    {
        if (SettingsVersion >= CurrentSettingsVersion)
        {
            return false;
        }

        if (SettingsVersion < 1)
        {
            // 0.3.1: pending sets on, since almost no sets are verified yet and the
            // old default left most files unmatched.
            IncludePending = true;
        }

        if (SettingsVersion < 2 && string.IsNullOrWhiteSpace(ApiUrl))
        {
            // 0.7.0: an empty URL means the public service (the plugin did nothing without one).
            ApiUrl = DefaultApiUrl;
        }

        if (SettingsVersion < 2 && savedBefore)
        {
            // 0.7.0: skip-marker lookups for files with their own chapters are new API use, so an
            // existing installation opts in; new installations have them on.
            SkipMarkersForOwnChapters = false;
        }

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
