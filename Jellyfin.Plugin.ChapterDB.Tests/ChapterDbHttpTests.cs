using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Jellyfin.Plugin.ChapterDB.Tests;

public sealed class ChapterDbHttpTests
{
    [Fact]
    public async Task ConfiguredClientDoesNotForwardApiKeyAcrossRedirect()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var origin = new TcpListener(IPAddress.Loopback, 0);
        using var destination = new TcpListener(IPAddress.Loopback, 0);
        origin.Start();
        destination.Start();
        string location = $"http://{destination.LocalEndpoint}/different-origin";
        var redirect = ReplyAsync(origin, $"HTTP/1.1 307 Temporary Redirect\r\nLocation: {location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", timeout.Token);
        var diverted = ReplyAsync(destination, "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}", timeout.Token);

        var services = new ServiceCollection();
        new PluginServiceRegistrator().RegisterServices(services, null!);
        using var provider = services.BuildServiceProvider();
        using var http = provider.GetRequiredService<IHttpClientFactory>().CreateClient(PluginServiceRegistrator.HttpClientName);
        var client = new ChapterDbClient(http, $"http://{origin.LocalEndpoint}", "synthetic-api-key");
        try
        {
            var error = await Assert.ThrowsAsync<ChapterDbConfigException>(() =>
                client.MatchAsync(new MatchRequest("0123456789012345", 256, 48000, null, false), timeout.Token));
            Assert.Contains("HTTP 307", error.Message);
            Assert.Contains("X-API-Key: synthetic-api-key", await redirect, StringComparison.OrdinalIgnoreCase);
            Assert.False(diverted.IsCompleted);
        }
        finally
        {
            timeout.Cancel();
            try
            {
                await diverted;
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfiguredClientRejectsOversizedDecompressedResponses(bool compressed)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var origin = new TcpListener(IPAddress.Loopback, 0);
        origin.Start();
        byte[] body = Encoding.UTF8.GetBytes("{}" + new string(' ', 1024 * 1024));
        if (compressed)
        {
            using var encoded = new MemoryStream();
            using (var gzip = new GZipStream(encoded, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                gzip.Write(body);
            }
            body = encoded.ToArray();
        }
        string encoding = compressed ? "Content-Encoding: gzip\r\n" : string.Empty;
        var served = ReplyAsync(origin,
            $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n{encoding}Content-Length: {body.Length}\r\nConnection: close\r\n\r\n",
            timeout.Token, body);
        var services = new ServiceCollection();
        new PluginServiceRegistrator().RegisterServices(services, null!);
        using var provider = services.BuildServiceProvider();
        using var http = provider.GetRequiredService<IHttpClientFactory>().CreateClient(PluginServiceRegistrator.HttpClientName);
        var client = new ChapterDbClient(http, $"http://{origin.LocalEndpoint}", "synthetic-api-key");
        try
        {
            await Assert.ThrowsAsync<HttpRequestException>(() =>
                client.MatchAsync(new MatchRequest("0123456789012345", 256, 48000, null, false), timeout.Token));
        }
        finally
        {
            timeout.Cancel();
            try { await served; }
            catch (OperationCanceledException) { }
            catch (IOException) { } // The bounded client can close before the response finishes writing.
        }
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(30, 30)]
    [InlineData(86_400, 86_400)]
    public void RetryAfterIsNeverShortened(int advertisedSeconds, int expectedSeconds)
    {
        var retryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(advertisedSeconds));
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), ChapterDbClient.GetThrottleDelay(retryAfter, DateTimeOffset.UnixEpoch));
    }

    [Theory]
    [InlineData(-10, 0)]
    [InlineData(12, 12)]
    [InlineData(60, 60)]
    public void RetryAfterDateNeverRetriesEarly(int secondsAhead, int expectedSeconds)
    {
        var now = DateTimeOffset.UnixEpoch;
        var retryAfter = new RetryConditionHeaderValue(now.AddSeconds(secondsAhead));
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), ChapterDbClient.GetThrottleDelay(retryAfter, now));
    }

    [Fact]
    public void MissingRetryAfterUsesExistingDefault()
        => Assert.Equal(TimeSpan.FromSeconds(5), ChapterDbClient.GetThrottleDelay(null, DateTimeOffset.UnixEpoch));

    private static async Task<string> ReplyAsync(TcpListener listener, string response, CancellationToken ct, byte[]? body = null)
    {
        using var socket = await listener.AcceptTcpClientAsync(ct);
        using var stream = socket.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var headers = new StringBuilder();
        while (await reader.ReadLineAsync(ct) is { Length: > 0 } line)
        {
            headers.AppendLine(line);
        }

        await stream.WriteAsync(Encoding.ASCII.GetBytes(response), ct);
        if (body is not null)
        {
            await stream.WriteAsync(body, ct);
        }
        return headers.ToString();
    }
}
