using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

/// <summary>The update notice: parsing chapterdb.net's release index (synthetic), the daily cache, and that the
/// request is a plain GET that fails silently.</summary>
public sealed class UpdateCheckTests : IDisposable
{
    private static readonly Version Current = new(0, 8, 0, 11);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "chapterdb-update-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    private static string Index(string releases) => """
        {"schema": 1, "plugins": {
          "emby": {"releases": [{"version": "9.9.9", "prerelease": true, "builds": [{"line": "4.8", "version": "9.9.9.0"}]}]},
          "jellyfin": {"name": "ChapterDB for Jellyfin", "releases": [
        """ + releases + "]}}}";

    private static string Release(string version, string date = "2027-02-01", bool prerelease = false, string notes = """["Faster lookups", "A fix"]""",
        string url = "https://github.com/chapterdb/jellyfin-plugin/releases/tag/v{0}", string? lines = null)
    {
        lines ??= string.Join(", ", new[] { ("10.10", 10), ("10.11", 11), ("12", 12) }
            .Select(l => "{\"line\": \"" + l.Item1 + "\", \"version\": \"" + version + "." + l.Item2 + "\"}"));
        string link = string.Format(System.Globalization.CultureInfo.InvariantCulture, url, version);
        return $$"""
            {"version": "{{version}}", "date": "{{date}}", "prerelease": {{(prerelease ? "true" : "false")}}, "notes": {{notes}},
             "url": "{{link}}", "builds": [{{lines}}]}
            """;
    }

    /// <summary>The exact output of chapterdb.net's /downloads/plugins.json route (synthetic files), so a change on
    /// either side that breaks the other shows up here.</summary>
    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    public void ReadsTheSiteIndex(int revision)
    {
        string body = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "site-plugins.json"));
        var update = UpdateCheck.Parse(body, new Version(0, 7, 0, revision));
        Assert.Equal("0.8.0", update?.Version);
        Assert.Equal($"0.8.0.{revision}", update!.BuildVersion);
        Assert.Equal("2027-01-02", update.Date);
        Assert.NotEmpty(update.Notes);
        Assert.Equal("https://github.com/chapterdb/jellyfin-plugin/releases/tag/v0.8.0", update.ReleaseUrl);
        Assert.Null(UpdateCheck.Parse(body, new Version(0, 8, 0, revision)));
    }

    [Theory]
    [InlineData(10, "10.10")]
    [InlineData(11, "10.11")]
    [InlineData(12, "12")]
    public void TheFourthNumberNamesTheJellyfinLine(int revision, string line)
        => Assert.Equal(line, UpdateCheck.LineOf(new Version(0, 8, 0, revision)));

    [Fact]
    public void FindsTheNewestStableReleaseForThisLine()
    {
        var update = UpdateCheck.Parse(Index(string.Join(",", Release("0.7.0"), Release("0.9.0"), Release("0.8.1"), Release("1.0.0", prerelease: true))), Current);
        Assert.NotNull(update);
        Assert.Equal("0.9.0", update!.Version);
        Assert.Equal("0.9.0.11", update.BuildVersion);
        Assert.Equal("2027-02-01", update.Date);
        Assert.Equal(["Faster lookups", "A fix"], update.Notes);
        Assert.Equal("https://github.com/chapterdb/jellyfin-plugin/releases/tag/v0.9.0", update.ReleaseUrl);
    }

    [Fact]
    public void NothingNewerMeansNoUpdate()
    {
        Assert.Null(UpdateCheck.Parse(Index(string.Join(",", Release("0.7.0"), Release("0.8.0"))), Current));
        Assert.Null(UpdateCheck.Parse(Index(Release("1.0.0", prerelease: true)), Current));
    }

    [Fact]
    public void AReleaseWithoutABuildForThisLineIsSkipped()
    {
        string onlyTwelve = """{"line": "12", "version": "0.9.0.12"}""";
        Assert.Null(UpdateCheck.Parse(Index(Release("0.9.0", lines: onlyTwelve)), Current));
        Assert.Equal("0.9.0", UpdateCheck.Parse(Index(Release("0.9.0", lines: onlyTwelve)), new Version(0, 8, 0, 12))?.Version);
    }

    [Fact]
    public void NotesAreTextAndCappedAndUntrustedLinksDropped()
    {
        string notes = "[\"<b>bold</b>\\u001b[31m\", 42, \"\", " + string.Join(",", Enumerable.Range(0, 20).Select(i => $"\"note {i}\"")) + "]";
        var update = UpdateCheck.Parse(Index(Release("0.9.0", notes: notes, url: "https://evil.example/{0}", date: "soon")), Current);
        Assert.NotNull(update);
        Assert.Equal("<b>bold</b> [31m", update!.Notes[0]); // shown with textContent, never as markup
        Assert.Equal(UpdateCheck.MaxNotes, update.Notes.Count);
        Assert.Null(update.ReleaseUrl);
        Assert.Null(update.Date);
    }

    [Theory]
    [InlineData("https://github.com/chapterdb/jellyfin-plugin/releases/tag/v0.9.0", true)]
    [InlineData("https://chapterdb.net/integrations/downloads", true)]
    [InlineData("http://github.com/chapterdb/jellyfin-plugin", false)]
    [InlineData("https://github.com/someone-else/jellyfin-plugin", false)]
    [InlineData("https://github.com.evil.example/chapterdb/x", false)]
    [InlineData("https://user@chapterdb.net/x", false)]
    [InlineData("javascript:alert(1)", false)]
    public void OnlyChapterDbReleaseLinksAreKept(string url, bool trusted) => Assert.Equal(trusted, UpdateCheck.IsTrustedReleaseUrl(url));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<html>Bad gateway</html>")]
    [InlineData("[]")]
    [InlineData("""{"plugins": {"jellyfin": {"releases": "soon"}}}""")]
    [InlineData("""{"plugins": {"jellyfin": {"releases": [{"version": "x", "builds": []}, 7, {"version": "0.9.0", "builds": [{"line": "10.11", "version": "nope"}]}]}}}""")]
    [InlineData("""{"plugins": {"jellyfin": {"releases": [{"version": "0.9.0", "builds": [{"line": "10.11", "version": "0.9.0.11"}""")]
    public void AnUnreadableIndexIsNoUpdate(string? body) => Assert.Null(UpdateCheck.Parse(body, Current));

    [Fact]
    public async Task APlainGetOnceADayThatLogsOnce()
    {
        var now = new DateTimeOffset(2027, 1, 10, 3, 0, 0, TimeSpan.Zero);
        var server = new Server(HttpStatusCode.OK, Index(Release("0.9.0")));
        var log = new ListLogger();
        var check = new UpdateCheck(() => new HttpClient(server, disposeHandler: false), _folder, Current, log, () => now);

        var view = await check.GetAsync(TimeSpan.FromHours(24), CancellationToken.None);
        Assert.Equal("0.9.0", view.Update?.Version);
        Assert.Equal("0.8.0.11", view.Current);
        Assert.Equal("10.11", view.Line);
        Assert.Equal(UpdateCheck.DownloadPage, view.DownloadPage);
        var request = Assert.Single(server.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(UpdateCheck.IndexUrl, request.Uri);
        Assert.Empty(request.Headers); // no key, no user agent, no identifiers
        Assert.Single(log.Lines, l => l.Contains("update available: 0.9.0", StringComparison.Ordinal));

        now = now.AddHours(23);
        Assert.Equal("0.9.0", (await check.GetAsync(TimeSpan.FromHours(24), CancellationToken.None)).Update?.Version);
        Assert.Single(server.Requests); // cached, also across instances (saved in the data folder)

        now = now.AddHours(2);
        var again = new UpdateCheck(() => new HttpClient(server, disposeHandler: false), _folder, Current, log, () => now);
        Assert.Equal("0.9.0", (await again.GetAsync(TimeSpan.FromHours(24), CancellationToken.None)).Update?.Version);
        Assert.Equal(2, server.Requests.Count);
        Assert.Single(log.Lines, l => l.Contains("update available", StringComparison.Ordinal)); // the same version isn't logged again
    }

    [Fact]
    public async Task OfflineIsSilentAndKeepsWhatWasKnown()
    {
        var now = new DateTimeOffset(2027, 1, 10, 3, 0, 0, TimeSpan.Zero);
        var server = new Server(HttpStatusCode.OK, Index(Release("0.9.0")));
        var log = new ListLogger();
        var check = new UpdateCheck(() => new HttpClient(server, disposeHandler: false), _folder, Current, log, () => now);
        await check.GetAsync(TimeSpan.FromHours(1), CancellationToken.None);

        server.Fail = true;
        now = now.AddHours(2);
        var view = await check.GetAsync(TimeSpan.FromHours(1), CancellationToken.None);
        Assert.Equal("0.9.0", view.Update?.Version);
        Assert.Equal(now, view.CheckedAt);

        server.Status = HttpStatusCode.BadGateway;
        server.Fail = false;
        now = now.AddHours(2);
        Assert.Equal("0.9.0", (await check.GetAsync(TimeSpan.FromHours(1), CancellationToken.None)).Update?.Version);
        Assert.DoesNotContain(log.Lines, l => l.Contains("Error", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AnyFetchFailureIsSilentAndCountsAsTheAttempt()
    {
        var now = new DateTimeOffset(2027, 1, 10, 3, 0, 0, TimeSpan.Zero);
        var server = new Server(HttpStatusCode.OK, "{}") { Throws = new FormatException("synthetic") };
        var check = new UpdateCheck(() => new HttpClient(server, disposeHandler: false), _folder, Current, new ListLogger(), () => now);
        Assert.Null((await check.GetAsync(TimeSpan.FromHours(1), CancellationToken.None)).Update);
        Assert.Null((await check.GetAsync(TimeSpan.FromHours(1), CancellationToken.None)).Update);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task NeverCheckedAndOfflineIsNoUpdate()
    {
        var server = new Server(HttpStatusCode.OK, "{}") { Fail = true };
        var check = new UpdateCheck(() => new HttpClient(server, disposeHandler: false), _folder, Current, new ListLogger());
        var view = await check.GetAsync(TimeSpan.FromHours(24), CancellationToken.None);
        Assert.Null(view.Update);
    }

    [Fact]
    public async Task AfterUpdatingTheSavedNoticeDisappears()
    {
        var now = new DateTimeOffset(2027, 1, 10, 3, 0, 0, TimeSpan.Zero);
        var server = new Server(HttpStatusCode.OK, Index(Release("0.9.0")));
        await new UpdateCheck(() => new HttpClient(server, disposeHandler: false), _folder, Current, new ListLogger(), () => now)
            .GetAsync(TimeSpan.FromHours(24), CancellationToken.None);
        var updated = new UpdateCheck(() => new HttpClient(server, disposeHandler: false), _folder, new Version(0, 9, 0, 11), new ListLogger(), () => now);
        Assert.Null((await updated.GetAsync(TimeSpan.FromHours(24), CancellationToken.None)).Update);
        Assert.Single(server.Requests);
    }

    private sealed class Server(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Uri, List<string> Headers)> Requests { get; } = [];
        public HttpStatusCode Status { get; set; } = status;
        public bool Fail { get; set; }
        public Exception? Throws { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri!.ToString(), request.Headers.Select(h => h.Key).ToList()));
            if (Throws is not null)
            {
                throw Throws;
            }

            if (Fail)
            {
                throw new HttpRequestException("synthetic: no network");
            }

            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private sealed class ListLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add($"{logLevel}: {formatter(state, exception)}");
    }
}
