using System.Net;
using System.Text;
using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

public sealed class UpgradeOfferTests
{
    private const string Checkout = "https://chapterdb.net/account/membership?choose=supporter#checkout";
    private const string Expected = "ChapterDB monthly allowance used (500/500). Supporter gives 25,000/month for $4.99/month: " + Checkout;
    private static readonly Uri Server = new("http://192.168.1.5:8000/");

    private static string Body(string? message = "default", string next = "default", string url = Checkout)
    {
        string nextJson = next == "default"
            ? $$"""{"tier": "supporter", "name": "Supporter", "monthly": 25000, "monthly_total": 25000, "per_minute": 60, "price_cents": 499, "currency": "USD", "price": "$4.99/month", "url": "{{url}}"}"""
            : next;
        string messageJson = message == "default" ? $"\"{Expected}\"" : message is null ? "null" : System.Text.Json.JsonSerializer.Serialize(message);
        return $$"""
            {"detail": "Monthly API allowance used up; it resets on the 1st at 00:00 UTC",
             "upgrade": {"scope": "month", "tier": "member", "tier_name": "Free", "used": 500, "allowance": 500,
               "resets_at": "2027-02-01T00:00:00Z", "next": {{nextJson}}, "url": "{{url}}",
               "plans_url": "https://chapterdb.net/account/membership", "usage_url": "https://chapterdb.net/account/usage",
               "message": {{messageJson}}
             }
            }
            """;
    }

    [Fact]
    public void UsesTheServerMessageAndLink()
    {
        var offer = UpgradeOffers.Parse(Body(), Server);
        Assert.Equal(new UpgradeOffer(Expected, Checkout), offer);
    }

    [Fact]
    public void BuildsTheMessageFromTheFieldsWithoutOne()
    {
        Assert.Equal(new UpgradeOffer(Expected, Checkout), UpgradeOffers.Parse(Body(message: ""), Server));
        Assert.Equal(new UpgradeOffer(Expected, Checkout), UpgradeOffers.Parse(Body(message: null), Server));
    }

    [Fact]
    public void TopPlanLinksToThePlansPage()
    {
        const string plans = "https://chapterdb.net/account/membership";
        var offer = UpgradeOffers.Parse(Body(message: null, next: "null", url: plans), Server);
        Assert.Equal(new UpgradeOffer("ChapterDB monthly allowance used (500/500). Compare plans: " + plans, plans), offer);
    }

    [Fact]
    public void ServerMessageIsCleanedAndCapped()
    {
        var offer = UpgradeOffers.Parse(Body(message: "line\r\n\u001b[31m<b>red</b> " + new string('x', 500)), Server);
        Assert.NotNull(offer);
        Assert.StartsWith("line [31m<b>red</b> x", offer!.Message); // text, never markup: the page sets textContent
        Assert.Equal(UpgradeOffers.MaxLength, offer.Message.Length);
        Assert.DoesNotContain('\n', offer.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<html>Too many requests</html>")]
    [InlineData("""{"detail": "Monthly API allowance used up"}""")]
    [InlineData("""{"detail": "x", "upgrade": null}""")]
    [InlineData("""{"detail": "x", "upgrade": "buy now"}""")]
    [InlineData("""{"detail": "x", "upgrade": []}""")]
    [InlineData("""{"detail": "x", "upgrade": {"message": 42, "next": "nope", "used": "lots"}}""")]
    [InlineData("""["not", "an", "object"]""")]
    [InlineData("""{"upgrade": {"message": "trunc""")]
    public void AbsentOrMalformedOfferIsNone(string? body)
    {
        Assert.Null(UpgradeOffers.Parse(body, Server));
    }

    [Fact]
    public void RunStatusKeepsTheOfferAcrossASave()
    {
        string folder = Path.Combine(Path.GetTempPath(), "chapterdb-upgrade-" + Guid.NewGuid().ToString("N"));
        try
        {
            new RunStatus { Outcome = "stopped", Upgrade = new UpgradeOffer(Expected, Checkout) }.Save(folder);
            Assert.Equal(new UpgradeOffer(Expected, Checkout), RunStatus.Load(folder).Upgrade);
            new RunStatus { Outcome = "completed" }.Save(folder);
            Assert.Null(RunStatus.Load(folder).Upgrade);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }

    [Theory]
    [InlineData("https://chapterdb.net/account/membership", true)]
    [InlineData("http://192.168.1.5:8000/account/membership", true)] // the configured server's own origin
    [InlineData("http://chapterdb.net/account/membership", false)]
    [InlineData("https://chapterdb.net.evil.example/x", false)]
    [InlineData("https://user@chapterdb.net/x", false)]
    [InlineData("https://chapterdb.net:8443/x", false)]
    [InlineData("http://192.168.1.5:9000/x", false)]
    [InlineData("javascript:alert(1)", false)]
    public void OnlyTrustedLinksAreKept(string url, bool trusted)
    {
        Assert.Equal(trusted, UpgradeOffers.IsTrusted(url, Server));
        var offer = UpgradeOffers.Parse(Body(url: url), Server);
        if (url.StartsWith("http", StringComparison.Ordinal))
        {
            // An untrusted link gives way to the next trusted one (here plans_url).
            Assert.Equal(trusted ? url : "https://chapterdb.net/account/membership", offer?.Url);
        }
    }

    [Fact]
    public void AnUntrustedNextLinkGivesWayToATrustedOneAndIsNeverWritten()
    {
        var offer = UpgradeOffers.Parse(Body(message: null, next: """{"name": "Supporter", "monthly": 25000, "url": "https://evil.example/buy"}"""), Server);
        Assert.Equal(Checkout, offer!.Url);
        Assert.DoesNotContain("evil.example", offer.Message, StringComparison.Ordinal);
        string none = Body(message: null, next: "null", url: "https://evil.example/x").Replace("https://chapterdb.net/account/membership", "https://evil.example/y", StringComparison.Ordinal);
        Assert.Null(UpgradeOffers.Parse(none, Server)); // no plan name and no trusted link: nothing to offer
    }

    [Fact]
    public void NoticeIsShownOncePerRun()
    {
        var notice = new UpgradeNotice();
        var offer = new UpgradeOffer(Expected, Checkout);
        Assert.False(notice.Offer(null));
        Assert.True(notice.Offer(offer));
        Assert.False(notice.Offer(offer));
        Assert.False(notice.Offer(new UpgradeOffer("another", null)));
        Assert.Same(offer, notice.Shown);
    }

    [Fact]
    public async Task LimitCarriesTheOfferWithoutFurtherRequests()
    {
        var handler = new Reply(Body(), "month");
        var client = new ChapterDbClient(new HttpClient(handler), "http://192.168.1.5:8000", "synthetic-api-key");
        var limit = await Assert.ThrowsAsync<ChapterDbLimitException>(() =>
            client.MatchAsync(new MatchRequest("0123456789012345", 256, 48000, null, false), CancellationToken.None));
        Assert.Equal(Expected, limit.Upgrade?.Message);
        Assert.Equal("read", limit.Scope);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task OldServerLimitIsUnchanged()
    {
        var handler = new Reply("""{"detail": "Monthly API allowance used up"}""", "month");
        var client = new ChapterDbClient(new HttpClient(handler), "http://192.168.1.5:8000", "synthetic-api-key");
        var limit = await Assert.ThrowsAsync<ChapterDbLimitException>(() =>
            client.MatchAsync(new MatchRequest("0123456789012345", 256, 48000, null, false), CancellationToken.None));
        Assert.Null(limit.Upgrade);
        Assert.Equal("ChapterDB paused read requests until a later scan", limit.Message);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public void PlansComeFromTheServerCheapestFirst()
    {
        var plans = Plans.Parse("""
            {"enabled": true, "currency": "USD", "prices": {"supporter": 499, "supporter_plus": 999, "patron": 1999},
             "tiers": {"patron": {"monthly": 250000, "keys": 10, "minute": 600},
                       "member": {"monthly": 500, "keys": 1, "minute": 30},
                       "supporter_plus": {"monthly": 100000, "keys": 5, "minute": 300},
                       "supporter": {"monthly": 25000, "keys": 3, "minute": 60},
                       "broken": {"monthly": "lots"}}}
            """);
        Assert.NotNull(plans);
        Assert.Equal("USD", plans!.Currency);
        Assert.Equal(new[] { "member", "supporter", "supporter_plus", "patron" }, plans.Tiers.Select(t => t.Tier));
        Assert.Equal(new long[] { 500, 25000, 100000, 250000 }, plans.Tiers.Select(t => t.Monthly));
        Assert.Equal(new long?[] { null, 499, 999, 1999 }, plans.Tiers.Select(t => t.PriceCents));
        Assert.Equal("https://chapterdb.net/membership", plans.Url);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("<html></html>")]
    [InlineData("""{"tiers": []}""")]
    [InlineData("""{"tiers": {}}""")]
    public void NoPlansWithoutTiers(string? body) => Assert.Null(Plans.Parse(body));

    private sealed class Reply(string body, string scope) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            response.Headers.Add("X-RateLimit-Scope", scope);
            response.Headers.Add("Retry-After", "86400");
            return Task.FromResult(response);
        }
    }
}
