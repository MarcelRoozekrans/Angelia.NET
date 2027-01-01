using System.Net;
using System.Text.Json;

namespace Angelia.NET.IntegrationTests.Workers;

/// <summary>
/// Stands in for the agent on a machine: it sends a heartbeat, and answers each request to start or stop a session with
/// the report that <see cref="OnSpawn"/> and <see cref="OnStop"/> give, or not at all when they give null.
/// </summary>
internal sealed class AgentDouble : IAsyncDisposable
{
    public const string Link = "https://claude.ai/code/session_test";

    private readonly HttpClient _http;
    private readonly string _machine;
    private readonly string _key;
    private readonly CancellationTokenSource _stop = new();
    private Task _loop = Task.CompletedTask;

    public AgentDouble(HttpClient http, string machine, string key)
    {
        _http = http;
        _machine = machine;
        _key = key;
    }

    /// <summary>Every request the agent got, in order.</summary>
    public List<JsonElement> Spawns { get; } = [];

    public List<string> Stops { get; } = [];

    public List<JsonElement> Checks { get; } = [];

    /// <summary>The answer to a check, or null for an agent that does not know checks.</summary>
    public Func<JsonElement, string?> OnCheck { get; set; } = _ => """{"points":[{"name":"folder","outcome":"ok"}]}""";

    public Func<JsonElement, string?> OnSpawn { get; set; } = _ => $$"""{"status":"running","link":"{{Link}}"}""";

    public Func<string, string?> OnStop { get; set; } = _ => """{"status":"stopped"}""";

    public async Task<JsonElement> BeatAsync(CancellationToken ct)
    {
        using var response = await _http.PostWorkerAsync(_machine, "heartbeat", WorkerRequests.Heartbeat, _key, ct);
        response.EnsureSuccessStatusCode();
        return JsonElement.Parse(await response.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Sends a heartbeat and starts answering requests.</summary>
    public async Task StartAsync(CancellationToken ct)
    {
        await BeatAsync(ct);
        _loop = LoopAsync(_stop.Token);
    }

    public async Task<JsonElement> FetchAsync(int timeoutSeconds, CancellationToken ct)
    {
        using var response = await _http.PostWorkerAsync(_machine, "requests", $$"""{"timeout_seconds":{{timeoutSeconds}}}""", _key, ct);
        response.EnsureSuccessStatusCode();
        return JsonElement.Parse(await response.Content.ReadAsStringAsync(ct));
    }

    public async Task<HttpStatusCode> ReportAsync(string id, string json, CancellationToken ct)
    {
        using var response = await _http.PostWorkerAsync(_machine, "sessions/" + id, json, _key, ct);
        return response.StatusCode;
    }

    public async Task<HttpStatusCode> AnswerCheckAsync(string id, string json, CancellationToken ct)
    {
        using var response = await _http.PostWorkerAsync(_machine, "checks/" + id, json, _key, ct);
        return response.StatusCode;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try
        {
            await _loop;
        }
        catch (OperationCanceledException)
        {
            // The loop was waiting for a request.
        }

        _stop.Dispose();
        _http.Dispose();
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (true)
        {
            var requests = await FetchAsync(20, ct);
            foreach (var spawn in requests.GetProperty("spawn").EnumerateArray())
            {
                Spawns.Add(spawn);
                await AnswerAsync(spawn.GetProperty("id").GetString()!, OnSpawn(spawn), ct);
            }

            foreach (var check in requests.GetProperty("check").EnumerateArray())
            {
                Checks.Add(check);
                if (OnCheck(check) is { } answer)
                {
                    await AnswerCheckAsync(check.GetProperty("id").GetString()!, answer, ct);
                }
            }

            foreach (var id in requests.GetProperty("stop").EnumerateArray().Select(s => s.GetString()!))
            {
                Stops.Add(id);
                await AnswerAsync(id, OnStop(id), ct);
            }
        }
    }

    private async Task AnswerAsync(string id, string? report, CancellationToken ct)
    {
        if (report is not null && await ReportAsync(id, report, ct) is not HttpStatusCode.NoContent and var status)
        {
            throw new InvalidOperationException($"The report got {status}.");
        }
    }
}
