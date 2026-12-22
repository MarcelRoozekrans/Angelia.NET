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

namespace Angelia.NET.Features.Post;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, result and tool co-located.

/// <summary>
/// Stores a message on a channel. A blank channel, sender or body is a validation failure.
/// <see cref="SenderSub"/> is the access token's subject, or null for a post made with the shared secret.
/// </summary>
[Validate]
public readonly record struct PostCommand(
    [property: DisplayName("channel"), Matches(@"\S", Message = "'{PropertyName}' must not be empty.")] string Channel,
    [property: DisplayName("from"), Matches(@"\S", Message = "'{PropertyName}' must not be empty.")] string From,
    [property: DisplayName("body"), Matches(@"\S", Message = "'{PropertyName}' must not be empty.")] string Body,
    string? SenderSub = null)
    : IRequest<Result<long, ValidationError>>;

public sealed record PostResult(long Id);

[Scoped]
public sealed partial class PostHandler(IAsyncDbConnection conn, PostGate gate, ChannelSignals signals)
    : IRequestHandler<PostCommand, Result<long, ValidationError>>
{
    public async ValueTask<Result<long, ValidationError>> Handle(PostCommand cmd, CancellationToken ct)
    {
        long id;
        using (await gate.EnterAsync(ct).ConfigureAwait(false))
        {
            id = await InsertMessageAsync(cmd.Channel, cmd.From, cmd.Body, cmd.SenderSub, ct).ConfigureAwait(false);
        }

        // The insert has committed, so a woken wait finds the message.
        signals.Notify(cmd.Channel);

        return Result<long, ValidationError>.Success(id);
    }

    [Command(
        "INSERT INTO messages (channel, sender, body, sender_sub) VALUES (@channel, @sender, @body, @senderSub) RETURNING id",
        Kind = CommandKind.Identity)]
    private partial Task<long> InsertMessageAsync(string channel, string sender, string body, string? senderSub, CancellationToken ct);
}

public static class PostTool
{
    public static McpTool Tool { get; } = new(
        new Tool
        {
            Name = "post",
            Description = "Post a message to a channel. Returns the message id.",
            InputSchema = JsonElement.Parse("""
                {
                  "type": "object",
                  "properties": {
                    "channel": { "type": "string", "description": "Channel name, such as 'cloud-local'." },
                    "from": { "type": "string", "description": "Who is speaking, such as 'cloud' or 'local'." },
                    "body": { "type": "string", "description": "The message text. Markdown is fine." }
                  },
                  "required": ["channel", "from", "body"]
                }
                """),
        },
        InvokeAsync);

    private static async ValueTask<CallToolResult> InvokeAsync(
        IServiceProvider services, IDictionary<string, JsonElement>? arguments, ToolCaller caller, CancellationToken ct)
    {
        var args = new ToolArguments(arguments);
        var command = new PostCommand(args.RequiredString("channel"), args.RequiredString("from"), args.RequiredString("body"), caller.Subject);
        if (args.HasErrors)
        {
            return ToolResults.Error(args.Errors);
        }

        var result = await services.GetRequiredService<IMediator>().Send(command, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? ToolResults.Json(new PostResult(result.Value), JsonContext.Default.PostResult)
            : ToolResults.Error(result.Error);
    }
}
