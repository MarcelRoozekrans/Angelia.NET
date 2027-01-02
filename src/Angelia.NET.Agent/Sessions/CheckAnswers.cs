using System.Net;
using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Server;
using Microsoft.Extensions.Logging;
using ZeroAlloc.Rest;

namespace Angelia.NET.Agent.Sessions;

/// <summary>Does the checks that a hub asks for, and sends each answer to the server.</summary>
internal sealed class CheckAnswers(IWorkerApi api, AgentSettings settings, SessionCheck check, SessionTimings timings, ILogger<CheckAnswers> logger)
{
    /// <summary>Does one check. Sending the answer is tried again only while the hub can still be waiting for it.</summary>
    public async Task AnswerAsync(CheckRequest request, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timings.Answer);
        try
        {
            var report = new CheckReport(await check.RunAsync(request.Folder, SessionFolder.Find(settings, request.Folder), request.Tools, deadline.Token).ConfigureAwait(false));
            while (true)
            {
                var sent = await api.AnswerAsync(settings.Machine, request.Id, report, deadline.Token).ConfigureAwait(false);
                if (sent.IsSuccess)
                {
                    return;
                }

                AgentLog.CheckNotAnswered(logger, sent.Error.Describe());
                if (sent.Error is { Kind: HttpErrorKind.Status, StatusCode: HttpStatusCode.NotFound or HttpStatusCode.BadRequest })
                {
                    return;
                }

                await Task.Delay(timings.Retry, deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            AgentLog.CheckNotAnswered(logger, "it took too long");
        }
    }
}
