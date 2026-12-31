using System.Collections.Concurrent;

namespace Angelia.NET.Agent.Tests.Server;

/// <summary>Answers the agent's requests in place of a server, and keeps them.</summary>
internal sealed class FakeServer(Func<int, HttpResponseMessage> answer) : HttpMessageHandler
{
    private int _count;

    public ConcurrentQueue<(Uri Address, string? Authorization, string Body)> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue((request.RequestUri!, request.Headers.Authorization?.ToString(), body));
        return answer(Interlocked.Increment(ref _count));
    }
}
