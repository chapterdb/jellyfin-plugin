using Jellyfin.Plugin.ChapterDB.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.ChapterDB;

/// <summary>Synchronizes chapters in the selected direction.</summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public static readonly Guid PluginId = Guid.Parse("108c71eb-b0db-4a22-96e5-125287d8bb3c");

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        bool savedBefore = File.Exists(ConfigurationFilePath); // checked before Configuration loads it
        if (Configuration.Upgrade(savedBefore))
        {
            SaveConfiguration();
        }
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "ChapterDB";

    public override Guid Id => PluginId;

    public override string Description => "Contribute chapters from your library, fill missing chapters from ChapterDB, or do both.";

    /// <summary>A dashboard save never carries the saved API key (it is write-only there), so an
    /// update without a new key keeps the current one. <see cref="SetApiKey"/> replaces or removes it.</summary>
    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        if (configuration is PluginConfiguration next && string.IsNullOrWhiteSpace(next.ApiKey))
        {
            next.ApiKey = Configuration.ApiKey;
        }

        base.UpdateConfiguration(configuration);
    }

    /// <summary>Saves a new API key, or removes the saved one when <paramref name="key"/> is empty.</summary>
    public void SetApiKey(string? key)
    {
        Configuration.ApiKey = key?.Trim() ?? string.Empty;
        SaveConfiguration();
    }

    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo
        {
            Name = Name,
            EmbeddedResourcePath = $"{GetType().Namespace}.Configuration.configPage.html",
        };
    }
}
