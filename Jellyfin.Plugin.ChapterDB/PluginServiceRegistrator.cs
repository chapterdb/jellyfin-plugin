using System.Net;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.ChapterDB;

/// <inheritdoc />
public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    internal const string HttpClientName = "ChapterDB";

    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddHttpClient(HttpClientName)
            // Bounds the decompressed body buffered by SendAsync, including error responses.
            .ConfigureHttpClient(client =>
            {
                client.MaxResponseContentBufferSize = 1024 * 1024;
                // One stalled request must not hold up a library run for long.
                client.Timeout = TimeSpan.FromSeconds(30);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.All,
            });
        // Jellyfin 10.10+ resolves media segment providers from DI.
        serviceCollection.AddSingleton<IMediaSegmentProvider, SkipSegmentProvider>();
    }
}
