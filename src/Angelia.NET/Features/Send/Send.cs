using System.Data.Async;
using System.Text.Json;
using Angelia.NET.Common;
using Angelia.NET.Mcp;
using Angelia.NET.Persistence;
using ModelContextProtocol.Protocol;
using ZeroAlloc.Inject;
using ZeroAlloc.Mediator.Validation;
using ZeroAlloc.ORM;
using ZeroAlloc.Results;
using ZeroAlloc.Validation;

namespace Angelia.NET.Features.Send;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, result and tool co-located.

/// <summary>
/// Stores a direct message for the inbox (<see cref="RecipientSub"/>, <see cref="To"/>). A blank
/// recipient, sender or body is a validation failure. <see cref="RecipientSub"/> is the subject the
/// inbox belongs to, null for the secret scope; <see cref="SenderSub"/> is the access token's
/// subject, or null for a send made with the shared secret.
/// </summary>
[Validate]
public readonly record struct SendCommand(
    [property: DisplayName("to"), Matches(@"\S", Message = "'{PropertyName}' must not be empty.")] string To,
    [property: DisplayName("from"), Matches(@"\S", Message = "'{PropertyName}' must not be empty.")] string From,
    [property: DisplayName("body"), Matches(@"\S", Message = "'{PropertyName}' must not be empty.")] string Body,
    string? RecipientSub,
    string? SenderSub)
    : IRequest<Result<long, ValidationError>>;

public sealed record SendResult(long Id);

[Scoped]
public sealed partial class SendHandler(IAsyncDbConnection conn, SendGate gate, InboxSignals signals)
    : IRequestHandler<SendCommand, Result<long, ValidationError>>
{
    public async ValueTask<Result<long, ValidationError>> Handle(SendCommand cmd, CancellationToken ct)
    {
        long id;
        using (await gate.EnterAsync(ct).ConfigureAwait(false))
        {
            id = await InsertDirectMessageAsync(cmd.RecipientSub, cmd.To, cmd.From, cmd.SenderSub, cmd.Body, ct).ConfigureAwait(false);
        }

        // The insert has committed, so a woken inbox finds the message.
        signals.Notify(new InboxAddress(cmd.RecipientSub, cmd.To));

        return Result<long, ValidationError>.Success(id);
    }

    [Command(
        """
        INSERT INTO direct_messages (recipient_sub, recipient, sender, sender_sub, body)
        VALUES (@recipientSub, @recipient, @sender, @senderSub, @body)
        RETURNING id
        """,
        Kind = CommandKind.Identity)]
    private partial Task<long> InsertDirectMessageAsync(
        string? recipientSub, string recipient, string sender, string? senderSub, string body, CancellationToken ct);
}

public static class SendTool
{
    public static McpTool Tool { get; } = new(
        new Tool
        {
            Name = "send",
            Description =
                "Send a direct message to another session's inbox, by the inbox name that session reads. It stays there " +
                "until that session acknowledges it, so the session gets it at its next turn even if it is not listening " +
                "now. Returns the message id.",
            InputSchema = JsonElement.Parse("""
                {
                  "type": "object",
                  "properties": {
                    "to": { "type": "string", "description": "The recipient's inbox name, such as 'claude-code-session'." },
                    "from": { "type": "string", "description": "Who is speaking, such as 'cloud' or 'local'." },
                    "body": { "type": "string", "description": "The message text. Markdown is fine." },
                    "subject": { "type": "string", "description": "Only with the shared secret: the token subject whose inbox to send to. A call with an access token always uses its own subject and gets an error when it passes this." }
                  },
                  "required": ["to", "from", "body"]
                }
                """),
        },
        InvokeAsync);

    private static async ValueTask<CallToolResult> InvokeAsync(
        IServiceProvider services, IDictionary<string, JsonElement>? arguments, ToolCaller caller, CancellationToken ct)
    {
        var args = new ToolArguments(arguments);
        var command = new SendCommand(
            args.RequiredString("to"),
            args.RequiredString("from"),
            args.RequiredString("body"),
            args.InboxSubject(caller),
            caller.Subject);
        if (args.HasErrors)
        {
            return ToolResults.Error(args.Errors);
        }

        var result = await services.GetRequiredService<IMediator>().Send(command, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? ToolResults.Json(new SendResult(result.Value), JsonContext.Default.SendResult)
            : ToolResults.Error(result.Error);
    }
}
