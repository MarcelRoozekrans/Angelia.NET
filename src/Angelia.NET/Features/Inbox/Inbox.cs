using System.Data.Async;
using System.Text.Json;
using Angelia.NET.Common;
using Angelia.NET.Mcp;
using ModelContextProtocol.Protocol;
using ZeroAlloc.Inject;
using ZeroAlloc.Mediator.Validation;
using ZeroAlloc.ORM;
using ZeroAlloc.Results;
using ZeroAlloc.Validation;

namespace Angelia.NET.Features.Inbox;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, result and tool co-located.

/// <summary>
/// The unacknowledged messages of the inbox (<see cref="Subject"/>, <see cref="Name"/>), oldest
/// first, at most <see cref="BatchSize"/>, and the id of its newest message. With a
/// <see cref="Timeout"/> above zero it waits until there is a message or the time runs out.
/// </summary>
[Validate]
public readonly record struct InboxQuery(
    [property: DisplayName("name"), Matches(@"\S", Message = "'{PropertyName}' must not be empty.")] string Name,
    string? Subject,
    TimeSpan Timeout)
    : IRequest<Result<InboxResult, ValidationError>>
{
    /// <summary>Fixed, so the context a hook puts into a session stays small.</summary>
    public const int BatchSize = 50;

    public const int MinTimeoutSeconds = 0;

    /// <summary>Keeps one call under the timeouts MCP clients put on a tool call, as for <c>wait</c>.</summary>
    public const int MaxTimeoutSeconds = 50;

    public const int DefaultTimeoutSeconds = 0;

    public static TimeSpan ClampTimeout(long seconds) =>
        TimeSpan.FromSeconds(Math.Clamp(seconds, MinTimeoutSeconds, MaxTimeoutSeconds));
}

/// <param name="Messages">The unacknowledged messages, oldest first, at most <see cref="InboxQuery.BatchSize"/>.</param>
/// <param name="NewestId">
/// The id of the inbox's newest message at the time of the call, acknowledged or not, or 0 when it has none. A
/// turn that has acknowledged up to the <c>newest_id</c> of its first call is done, however many arrive meanwhile.
/// </param>
public sealed record InboxResult(IReadOnlyList<DirectMessage> Messages, long NewestId);

[Scoped]
public sealed partial class InboxHandler(IAsyncDbConnection conn, InboxSignals signals)
    : IRequestHandler<InboxQuery, Result<InboxResult, ValidationError>>
{
    public async ValueTask<Result<InboxResult, ValidationError>> Handle(InboxQuery query, CancellationToken ct)
    {
        var messages = query.Timeout > TimeSpan.Zero
            ? await signals.WaitAsync(
                new InboxAddress(query.Subject, query.Name),
                token => ReadAsync(query.Subject, query.Name, token),
                query.Timeout,
                ct).ConfigureAwait(false)
            : await ReadAsync(query.Subject, query.Name, ct).ConfigureAwait(false);

        // Read after the messages, so it is never below the highest id among them.
        var newestId = await NewestIdAsync(query.Subject, query.Name, ct).ConfigureAwait(false);
        return Result<InboxResult, ValidationError>.Success(new InboxResult(messages, newestId));
    }

    private async ValueTask<IReadOnlyList<DirectMessage>> ReadAsync(string? subject, string name, CancellationToken ct)
    {
        var rows = await ReadUnacknowledgedAsync(subject, name, InboxQuery.BatchSize, ct).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return [];
        }

        var messages = new DirectMessage[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            messages[i] = new DirectMessage(row.Id, row.Sender, row.Body, new DateTimeOffset(row.SentAt, TimeSpan.Zero));
        }

        return messages;
    }

    // "recipient_sub = @subject OR (@subject IS NULL AND recipient_sub IS NULL)" matches the secret
    // scope's null subject too, and unlike IS NOT DISTINCT FROM it can use the inbox index.
    [Query("""
        SELECT m.id, m.sender, m.body, m.sent_at
        FROM direct_messages m
        WHERE (m.recipient_sub = @subject OR (@subject IS NULL AND m.recipient_sub IS NULL))
          AND m.recipient = @name
          AND m.id > COALESCE((
            SELECT c.acked_id
            FROM inbox_cursors c
            WHERE (c.recipient_sub = @subject OR (@subject IS NULL AND c.recipient_sub IS NULL))
              AND c.recipient = @name), 0)
        ORDER BY m.id
        LIMIT @limit
        """)]
    private partial Task<IReadOnlyList<DirectMessageRow>> ReadUnacknowledgedAsync(string? subject, string name, int limit, CancellationToken ct);

    [Query("""
        SELECT COALESCE(max(id), 0)
        FROM direct_messages
        WHERE (recipient_sub = @subject OR (@subject IS NULL AND recipient_sub IS NULL))
          AND recipient = @name
        """)]
    private partial Task<long> NewestIdAsync(string? subject, string name, CancellationToken ct);

    private sealed record DirectMessageRow(long Id, string Sender, string Body, DateTime SentAt);
}

public static class InboxTool
{
    public static McpTool Tool { get; } = new(
        new Tool
        {
            Name = "inbox",
            Description =
                "Read your inbox: the direct messages not yet acknowledged with ack, oldest first, at most 50, and " +
                "newest_id, the id of the inbox's newest message. Handle them, call ack with the highest id you handled, " +
                "and call inbox again until you have acknowledged up to the newest_id of your first call. Returns at once " +
                "by default; with timeout_seconds it waits up to that long for a message.",
            InputSchema = JsonElement.Parse("""
                {
                  "type": "object",
                  "properties": {
                    "name": { "type": "string", "description": "Your inbox name, such as 'claude-code-session'." },
                    "timeout_seconds": { "type": "integer", "description": "How long to wait for a message when there is none, from 0 to 50 seconds. 0 returns at once.", "default": 0, "minimum": 0, "maximum": 50 },
                    "subject": { "type": "string", "description": "With the shared secret: the token subject whose inbox to read. With an inbox key: only the subject of that key, which is also used without this. A call with an access token always uses its own subject and gets an error when it passes this." }
                  },
                  "required": ["name"]
                }
                """),
        },
        InvokeAsync,
        OpenToInboxKeys: true);

    private static async ValueTask<CallToolResult> InvokeAsync(
        IServiceProvider services, IDictionary<string, JsonElement>? arguments, ToolCaller caller, CancellationToken ct)
    {
        var args = new ToolArguments(arguments);
        var query = new InboxQuery(
            args.InboxName(caller),
            args.InboxSubject(caller),
            InboxQuery.ClampTimeout(args.OptionalInt64("timeout_seconds", InboxQuery.DefaultTimeoutSeconds)));
        if (args.HasErrors)
        {
            return ToolResults.Error(args.Errors);
        }

        var result = await services.GetRequiredService<IMediator>().Send(query, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? ToolResults.Json(result.Value, JsonContext.Default.InboxResult)
            : ToolResults.Error(result.Error);
    }
}
