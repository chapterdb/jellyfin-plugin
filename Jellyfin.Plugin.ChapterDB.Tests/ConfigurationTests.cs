using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Serialization;
using Jellyfin.Plugin.ChapterDB.Configuration;
using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

public sealed class ConfigurationTests
{
    private static readonly XmlSerializer Xml = new(typeof(PluginConfiguration));

    [Fact]
    public void SkipMarkerLookupsForOwnChaptersAreOptInAfterAnUpdateButOnForNewInstalls()
    {
        const string saved06 = """
            <PluginConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <ApiUrl>https://chapterdb.net</ApiUrl>
              <ApiKey>example-key</ApiKey>
              <SettingsVersion>1</SettingsVersion>
            </PluginConfiguration>
            """;
        var updated = (PluginConfiguration)Xml.Deserialize(new StringReader(saved06))!;
        Assert.True(updated.Upgrade(savedBefore: true));
        Assert.False(updated.SkipMarkersForOwnChapters);

        // Turned on by the administrator afterwards: saved with the new version, so it stays on.
        updated.SkipMarkersForOwnChapters = true;
        var xml = new StringWriter();
        Xml.Serialize(xml, updated);
        var reloaded = (PluginConfiguration)Xml.Deserialize(new StringReader(xml.ToString()))!;
        Assert.False(reloaded.Upgrade(savedBefore: true));
        Assert.True(reloaded.SkipMarkersForOwnChapters);

        var fresh = new PluginConfiguration();
        Assert.True(fresh.Upgrade(savedBefore: false));
        Assert.True(fresh.SkipMarkersForOwnChapters);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacySharingKeepsEnrichmentAndContributionOnlyRoundTrips(bool share)
    {
        string saved = $"<PluginConfiguration><ShareChapters>{(share ? "true" : "false")}</ShareChapters></PluginConfiguration>";
        var config = (PluginConfiguration)Xml.Deserialize(new StringReader(saved))!;
        config.Upgrade();
        Assert.True(config.EnrichLibrary);
        Assert.Equal(share, config.ShareChapters);
        config.ShareChapters = true;
        config.EnrichLibrary = false;
        using var writer = new StringWriter();
        Xml.Serialize(writer, config);
        var restored = (PluginConfiguration)Xml.Deserialize(new StringReader(writer.ToString()))!;
        Assert.True(restored.ShareChapters);
        Assert.False(restored.EnrichLibrary);
    }

    [Fact]
    public void ApproximateMatchesAreOnByDefault()
        => Assert.True(new PluginConfiguration().AllowApproximateMatches);

    [Fact]
    public void HighConfidenceAutoApplyIsOffByDefault()
        => Assert.False(new PluginConfiguration().AutoApplyHighConfidence);

    [Fact]
    public void PendingSetsAreOnForNewInstalls()
    {
        var config = new PluginConfiguration();
        config.Upgrade();
        Assert.True(config.IncludePending);
        Assert.False(config.Upgrade());
    }

    [Fact]
    public void OlderSavedSettingsTurnPendingOnOnceThenKeepTheUsersChoice()
    {
        string saved = """
            <?xml version="1.0" encoding="utf-8"?>
            <PluginConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <ApiUrl>https://chapterdb.example</ApiUrl>
              <IncludePending>false</IncludePending>
              <AllowApproximateMatches>true</AllowApproximateMatches>
              <ShareChapters>false</ShareChapters>
            </PluginConfiguration>
            """;
        var config = (PluginConfiguration)Xml.Deserialize(new StringReader(saved))!;
        Assert.True(config.Upgrade());
        Assert.True(config.IncludePending);

        // Turned off again after the upgrade: saved with the new version, so it stays off.
        config.IncludePending = false;
        var xml = new StringWriter();
        Xml.Serialize(xml, config);
        var reloaded = (PluginConfiguration)Xml.Deserialize(new StringReader(xml.ToString()))!;
        Assert.False(reloaded.Upgrade());
        Assert.False(reloaded.IncludePending);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void V02RuntimeMatchSettingCarriesOver(bool previous)
    {
        string saved = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <PluginConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <ApiUrl>https://chapterdb.example</ApiUrl>
              <IncludePending>false</IncludePending>
              <AllowRuntimeMatches>{previous.ToString().ToLowerInvariant()}</AllowRuntimeMatches>
              <ShareChapters>false</ShareChapters>
            </PluginConfiguration>
            """;

        var config = (PluginConfiguration)Xml.Deserialize(new StringReader(saved))!;

        Assert.Equal(previous, config.AllowApproximateMatches);
    }

    [Fact]
    public void LegacyNameIsNeitherWrittenNorExposedToTheDashboard()
    {
        var config = new PluginConfiguration { AllowApproximateMatches = false };
        var xml = new StringWriter();
        Xml.Serialize(xml, config);
        Assert.DoesNotContain("AllowRuntimeMatches", xml.ToString());
        Assert.Contains("<AllowApproximateMatches>false</AllowApproximateMatches>", xml.ToString());

        string json = JsonSerializer.Serialize(config);
        Assert.DoesNotContain("AllowRuntimeMatches", json);

        // A dashboard save carrying a stale legacy value must not override the new setting.
        var posted = JsonSerializer.Deserialize<PluginConfiguration>("""{"AllowApproximateMatches":false,"AllowRuntimeMatches":true}""")!;
        Assert.False(posted.AllowApproximateMatches);
    }

    [Fact]
    public void ApiKeyIsWriteOnlyForTheDashboardButSavedOnTheServer()
    {
        var config = new PluginConfiguration { ApiKey = "synthetic-secret" };
        string json = JsonSerializer.Serialize(config);
        Assert.DoesNotContain("synthetic-secret", json);
        Assert.Contains("\"HasApiKey\":true", json);

        var xml = new StringWriter();
        Xml.Serialize(xml, config);
        Assert.Contains("<ApiKey>synthetic-secret</ApiKey>", xml.ToString());
        Assert.DoesNotContain("ApiKeyInput", xml.ToString());
        Assert.DoesNotContain("HasApiKey", xml.ToString());
        Assert.Equal("synthetic-secret", ((PluginConfiguration)Xml.Deserialize(new StringReader(xml.ToString()))!).ApiKey);

        // A dashboard save: a new key replaces the old one; none (or blank) leaves the key to the plugin.
        Assert.Equal("typed-key", JsonSerializer.Deserialize<PluginConfiguration>("""{"ApiKey":" typed-key "}""")!.ApiKey);
        Assert.Equal(string.Empty, JsonSerializer.Deserialize<PluginConfiguration>("""{"ApiKey":""}""")!.ApiKey);
        Assert.Equal(string.Empty, JsonSerializer.Deserialize<PluginConfiguration>("""{"HasApiKey":true}""")!.ApiKey);
    }

    [Fact]
    public void NewInstallsUseThePublicServiceAndMonthlyCorrectionChecks()
    {
        var config = new PluginConfiguration();
        Assert.Equal("https://chapterdb.net", config.ApiUrl);
        Assert.Equal(30, config.CorrectionCheckDays);
        Assert.True(config.SkipMarkersForOwnChapters);
    }

    [Fact]
    public void AnEmptySavedUrlBecomesThePublicServiceOnceAndAnOwnServerIsKept()
    {
        var empty = (PluginConfiguration)Xml.Deserialize(new StringReader(
            "<PluginConfiguration><ApiUrl></ApiUrl><SettingsVersion>1</SettingsVersion></PluginConfiguration>"))!;
        Assert.True(empty.Upgrade());
        Assert.Equal("https://chapterdb.net", empty.ApiUrl);

        var own = (PluginConfiguration)Xml.Deserialize(new StringReader(
            "<PluginConfiguration><ApiUrl>http://192.0.2.10:8000</ApiUrl><SettingsVersion>1</SettingsVersion><IncludePending>false</IncludePending></PluginConfiguration>"))!;
        Assert.True(own.Upgrade());
        Assert.Equal("http://192.0.2.10:8000", own.ApiUrl);
        Assert.False(own.IncludePending); // the 0.3.1 upgrade does not run twice
    }

    [Theory]
    [InlineData("chapterdb.example.com", "https://chapterdb.example.com/v1/match")]
    [InlineData("  chapterdb.example.com:8000/ ", "https://chapterdb.example.com:8000/v1/match")]
    [InlineData("https://chapterdb.example.com/", "https://chapterdb.example.com/v1/match")]
    [InlineData("http://192.0.2.10:8000", "http://192.0.2.10:8000/v1/match")]
    [InlineData("", "https://chapterdb.net/v1/match")]
    public async Task UrlWithoutSchemeDefaultsToHttps(string configured, string expected)
    {
        var handler = new Recorder();
        using var http = new HttpClient(handler);
        var client = new ChapterDbClient(http, configured, "key");

        Assert.Null(await client.MatchAsync(new MatchRequest("0123456789012345", 256, 48000, null, false), CancellationToken.None));
        Assert.Equal(expected, handler.Uri?.ToString());
    }

    private sealed class Recorder : HttpMessageHandler
    {
        public Uri? Uri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("""{"detail":"No chapters for this file"}""", Encoding.UTF8, "application/json"),
            });
        }
    }
}
