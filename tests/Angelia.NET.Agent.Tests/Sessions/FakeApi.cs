using System.Collections.Concurrent;
using System.Net;
using Angelia.NET.Agent.Server;
using ZeroAlloc.Rest;
using ZeroAlloc.Results;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>A server that hands out what a test gives it and answers each report as the test says.</summary>
internal sealed class FakeApi : IWorkerApi
{
    private int _heartbeats;

    public ConcurrentQueue<FetchResponse?> Requests { get; } = new();

    public ConcurrentQueue<(string Id, SessionReport Report)> Reports { get; } = new();

    public ConcurrentQueue<(string Id, CheckReport Report)> Checks { get; } = new();

    /// <summary>The status that the next reports get. Without one a report is fine.</summary>
    public ConcurrentQueue<HttpStatusCode> Answers { get; } = new();

    /// <summary>The sessions that the server takes for running.</summary>
    public IReadOnlyList<RunningSession> Running { get; set; } = [];

    /// <summary>How many heartbeats came in. The agent is done with the answer to one before it sends the next.</summary>
    public int Heartbeats => Volatile.Read(ref _heartbeats);

    public Task<Result<HeartbeatResponse, HttpError>> HeartbeatAsync(string machine, HeartbeatRequest body, CancellationToken ct)
    {
        var running = Running;
        Interlocked.Increment(ref _heartbeats);
        return Task.FromResult(Result<HeartbeatResponse, HttpError>.Success(new HeartbeatResponse(running)));
    }

    /// <summary>A null in the queue is a failed call.</summary>
    public async Task<Result<FetchResponse, HttpError>> FetchAsync(string machine, FetchRequest body, CancellationToken ct)
    {
        FetchResponse? response;
        while (!Requests.TryDequeue(out response))
        {
            await Task.Delay(20, ct);
        }

        return response is null
            ? Result<FetchResponse, HttpError>.Failure(Error(HttpStatusCode.BadGateway))
            : Result<FetchResponse, HttpError>.Success(response);
    }

    public Task<UnitResult<HttpError>> ReportAsync(string machine, string id, SessionReport body, CancellationToken ct)
    {
        Reports.Enqueue((id, body));
        return Task.FromResult(Answers.TryDequeue(out var status) ? UnitResult<HttpError>.Failure(Error(status)) : UnitResult<HttpError>.Success());
    }

    public Task<UnitResult<HttpError>> AnswerAsync(string machine, string id, CheckReport body, CancellationToken ct)
    {
        Checks.Enqueue((id, body));
        return Task.FromResult(Answers.TryDequeue(out var status) ? UnitResult<HttpError>.Failure(Error(status)) : UnitResult<HttpError>.Success());
    }

    private static HttpError Error(HttpStatusCode status) => new(status, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal), null);
}
