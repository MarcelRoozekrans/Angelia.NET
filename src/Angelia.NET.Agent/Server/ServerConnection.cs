using System.Net.Http.Headers;
using Angelia.NET.Agent.Configuration;
using ZeroAlloc.Rest.SystemTextJson;

namespace Angelia.NET.Agent.Server;

/// <summary>
/// The agent's connection to the server, which the agent always opens itself. The client is made by hand and not by
/// <c>IHttpClientFactory</c>, whose logging handlers would see the header with the worker key.
/// </summary>
internal sealed class ServerConnection : IDisposable
{
    private readonly HttpClient _http;

    public ServerConnection(AgentSettings settings, HttpMessageHandler handler)
    {
        _http = new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = settings.Server,
            Timeout = TimeSpan.FromSeconds(70),
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.WorkerKey.Reveal());
        Api = new WorkerApiClient(_http, new SystemTextJsonSerializer(WorkerApiJsonContext.Default));
    }

    public IWorkerApi Api { get; }

    /// <summary>
    /// The way to <paramref name="server"/>. It follows no redirect, so the key goes to the configured server only, and
    /// an http address on this machine is reached directly, because a proxy would get the key in the clear.
    /// </summary>
    public static HttpMessageHandler CreateHandler(Uri server) => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = string.Equals(server.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal),
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    };

    public void Dispose() => _http.Dispose();
}
