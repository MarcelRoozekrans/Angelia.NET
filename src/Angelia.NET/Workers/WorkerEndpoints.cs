using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Angelia.NET.Common;
using Angelia.NET.Security;
using ZeroAlloc.Results;

namespace Angelia.NET.Workers;

/// <summary>
/// Maps the endpoints for the agents on the machines, <c>/workers/{machine}/...</c>. They are not MCP
/// tools, so a hub does not see them. <see cref="AccessGate"/> lets only a worker key through to them,
/// and each request checks again here that it came with the key of the machine in its path.
/// </summary>
public static class WorkerEndpoints
{
    public const string Prefix = "/workers";

    private const string MachineParameter = "machine";

    /// <summary>
    /// Maps <c>POST /workers/{machine}/&lt;path&gt;</c>. <paramref name="handle"/> gets the machine of the key and the
    /// request's JSON. Success is answered with 204, and a failure with its status and message.
    /// <paramref name="limits"/> are the <see cref="WorkerOperation.Limits"/> that it checks, for the contract.
    /// </summary>
    public static void MapWorkerPost<TRequest>(
        this IEndpointRouteBuilder endpoints,
        string path,
        string summary,
        JsonTypeInfo<TRequest> requestType,
        string limits,
        Func<HttpContext, string, TRequest, ValueTask<UnitResult<WorkerFailure>>> handle)
        where TRequest : class =>
        endpoints.MapPost($"{Prefix}/{{{MachineParameter}}}/{path}", async context =>
        {
            if (await ReadAsync(context, requestType).ConfigureAwait(false) is not { } read)
            {
                return;
            }

            var result = await handle(context, read.Machine, read.Request).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                context.Response.StatusCode = StatusCodes.Status204NoContent;
            }
            else
            {
                await RefuseAsync(context, result.Error.Status, result.Error.Message).ConfigureAwait(false);
            }
        }).WithMetadata(new WorkerOperation(summary, requestType, limits, Response: null));

    /// <summary>As the overload without a response type, with the result's value answered as JSON with 200.</summary>
    public static void MapWorkerPost<TRequest, TResponse>(
        this IEndpointRouteBuilder endpoints,
        string path,
        string summary,
        JsonTypeInfo<TRequest> requestType,
        string limits,
        JsonTypeInfo<TResponse> responseType,
        Func<HttpContext, string, TRequest, ValueTask<Result<TResponse, WorkerFailure>>> handle)
        where TRequest : class =>
        endpoints.MapPost($"{Prefix}/{{{MachineParameter}}}/{path}", async context =>
        {
            if (await ReadAsync(context, requestType).ConfigureAwait(false) is not { } read)
            {
                return;
            }

            var result = await handle(context, read.Machine, read.Request).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                await context.Response.WriteAsJsonAsync(result.Value, responseType, cancellationToken: context.RequestAborted).ConfigureAwait(false);
            }
            else
            {
                await RefuseAsync(context, result.Error.Status, result.Error.Message).ConfigureAwait(false);
            }
        }).WithMetadata(new WorkerOperation(summary, requestType, limits, responseType));

    /// <summary>The machine and the JSON of a request, or null when it was refused and answered.</summary>
    private static async ValueTask<(string Machine, TRequest Request)?> ReadAsync<TRequest>(HttpContext context, JsonTypeInfo<TRequest> type)
        where TRequest : class
    {
        if (context.User.Identity is not WorkerKeyIdentity { Machine: var machine }
            || !string.Equals(context.Request.RouteValues[MachineParameter] as string, machine, StringComparison.Ordinal))
        {
            await RefuseAsync(context, StatusCodes.Status403Forbidden, "This worker key is not for this machine.").ConfigureAwait(false);
            return null;
        }

        TRequest? request = null;
        try
        {
            if (context.Request.HasJsonContentType())
            {
                request = await context.Request.ReadFromJsonAsync(type, context.RequestAborted).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // Not JSON, or in a character set that does not exist. Answered below: the message can hold a part of the body.
        }

        if (request is null)
        {
            await RefuseAsync(context, StatusCodes.Status400BadRequest, "The body is not the JSON this endpoint takes.").ConfigureAwait(false);
            return null;
        }

        return (machine, request);
    }

    private static Task RefuseAsync(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new WorkerError(message), WorkerJsonContext.Default.WorkerError, cancellationToken: context.RequestAborted);
    }
}
