using System.Net.Http.Headers;
using System.Text;

namespace Angelia.NET.IntegrationTests;

/// <summary>Requests to the worker endpoints, as the agent on a machine sends them.</summary>
internal static class WorkerRequests
{
    public const string Heartbeat = """{"folders":["app","docs"],"max_sessions":2,"interval_seconds":15}""";

    /// <summary>Posts <paramref name="json"/> to <c>/workers/{machine}/{path}</c>, with a bearer header when <paramref name="bearer"/> is given.</summary>
    public static async Task<HttpResponseMessage> PostWorkerAsync(
        this HttpClient http, string machine, string path, string json, string? bearer, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/workers/{machine}/{path}", UriKind.Relative))
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        return await http.SendAsync(request, ct);
    }
}
