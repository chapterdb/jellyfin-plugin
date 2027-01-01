using System.Net;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.ChapterDB.Configuration;
using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

public sealed class ConnectionCheckTests
{
    private const string Key = "synthetic-connection-key";

    [Fact]
    public async Task AValidKeyReportsWhoItIsAndItsScopesButNeverTheKey()
    {
        var handler = new Reply(HttpStatusCode.OK, """{"username":"example-user","key_name":"jellyfin","scopes":["read","submit"]}""");
        using var http = new HttpClient(handler);
        var result = await ConnectionCheck.RunAsync(http, "chapterdb.example", Key, new PluginConfiguration(), CancellationToken.None);

        Assert.True(result.Ok);
        Assert.True(result.Https);
        Assert.Equal("https://chapterdb.example/v1/keys/current", handler.Uri?.ToString());
        Assert.Equal(HttpMethod.Get, handler.Method);
        Assert.Equal(Key, handler.SentKey);
        Assert.Empty(result.Warnings);
        Assert.Equal(["read", "submit"], result.Scopes);
        Assert.Equal(498, result.Quota?.Remaining);
        Assert.DoesNotContain(Key, JsonSerializer.Serialize(result));
    }

    [Fact]
    public async Task MissingScopesAndPlainHttpAreWarnedAbout()
    {
        using var http = new HttpClient(new Reply(HttpStatusCode.OK, """{"username":"u","key_name":"k","scopes":["vote"]}"""));
        var config = new PluginConfiguration { ShareChapters = true };
        var result = await ConnectionCheck.RunAsync(http, "http://192.0.2.10:8000", Key, config, CancellationToken.None);
        Assert.True(result.Ok);
        Assert.False(result.Https);
        Assert.Equal(3, result.Warnings.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "did not accept")]
    [InlineData(HttpStatusCode.PermanentRedirect, "redirect")]
    [InlineData(HttpStatusCode.BadRequest, "HTTP 400")]
    public async Task FailuresSayWhatIsWrong(HttpStatusCode status, string expected)
    {
        using var http = new HttpClient(new Reply(status, "{}"));
        var result = await ConnectionCheck.RunAsync(http, "https://chapterdb.example", Key, new PluginConfiguration(), CancellationToken.None);
        Assert.False(result.Ok);
        Assert.Contains(expected, result.Message);
    }

    [Fact]
    public async Task NotAChapterDbServer()
    {
        using var http = new HttpClient(new Reply(HttpStatusCode.OK, "<html>login</html>"));
        var result = await ConnectionCheck.RunAsync(http, "https://example.org", Key, new PluginConfiguration(), CancellationToken.None);
        Assert.False(result.Ok);
        Assert.Contains("not like a ChapterDB server", result.Message);
    }

    [Fact]
    public async Task NoKeyIsReportedWithoutContactingTheServer()
    {
        var handler = new Reply(HttpStatusCode.OK, "{}");
        using var http = new HttpClient(handler);
        var result = await ConnectionCheck.RunAsync(http, null, "", new PluginConfiguration(), CancellationToken.None);
        Assert.False(result.Ok);
        Assert.Null(handler.Uri);
        Assert.Equal("https://chapterdb.net/", result.Url);
    }

    [Fact]
    public void EstimateCountsOnlyFilesWhoseLookupsReturnChapters()
    {
        var state = PluginState.InMemory(new Dictionary<string, FileRecord>
        {
            ["a"] = new() { LastCheckedAt = DateTimeOffset.UnixEpoch, LastLookupCharged = true },
            ["b"] = new() { LastCheckedAt = DateTimeOffset.UnixEpoch, LastLookupCharged = true },
            ["c"] = new() { LastCheckedAt = DateTimeOffset.UnixEpoch },
            ["d"] = new(),
        });
        var monthly = ConnectionCheck.Estimate(state, 30);
        Assert.Equal((4, 2, 1, 2.0), (monthly.TrackedFiles, monthly.FilesWithAnswers, monthly.FilesWithoutAnswers, monthly.UnitsPerMonth));
        Assert.Equal(0, ConnectionCheck.Estimate(state, 0).UnitsPerMonth);
        Assert.Equal(60, ConnectionCheck.Estimate(state, 1).UnitsPerMonth);
    }

    private sealed class Reply(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public Uri? Uri { get; private set; }
        public HttpMethod? Method { get; private set; }
        public string? SentKey { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri = request.RequestUri;
            Method = request.Method;
            SentKey = request.Headers.GetValues("X-API-Key").Single();
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            response.Headers.Add("X-RateLimit-Limit", "500");
            response.Headers.Add("X-RateLimit-Remaining", "498");
            if ((int)status is >= 300 and < 400)
            {
                response.Headers.Location = new Uri("https://chapterdb.example/");
            }

            return Task.FromResult(response);
        }
    }
}
