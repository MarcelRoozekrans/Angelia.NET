using System.Globalization;
using Angelia.NET.Mcp;
using ZeroAlloc.Results;

namespace Angelia.NET.Workers;

/// <summary>
/// What a hub asks for: a session on <see cref="Machine"/>, in the folder with the key <see cref="Folder"/>, with exactly
/// one of <see cref="Goal"/> and <see cref="Prompt"/>. <c>spawn_session</c> and <c>check_session</c> take the same input
/// and refuse the same.
/// </summary>
/// <param name="Machine">The name of the machine.</param>
/// <param name="Folder">The key of the folder.</param>
/// <param name="Name">The name of the session, or null.</param>
/// <param name="Goal">Text of the hub, or null.</param>
/// <param name="Prompt">Text of the hub, or null.</param>
/// <param name="Tools">What the session needs next to Angelia, by name. Names are only ever compared.</param>
public sealed record SessionRequest(string Machine, string Folder, string? Name, string? Goal, string? Prompt, IReadOnlyList<string> Tools)
{
    public const int MaxTools = 10;

    public const int MaxToolName = 60;

    private static readonly string[] Arguments = ["machine", "folder", "name", "goal", "prompt", "tools"];

    /// <summary>The input schema of a tool that takes a request. <paramref name="tools"/> says what it does with the tools.</summary>
    public static string Schema(string tools) => $$"""
        {
          "type": "object",
          "properties": {
            "machine": { "type": "string", "description": "The name of an online machine." },
            "folder": { "type": "string", "description": "The key of one of the machine's folders." },
            "name": { "type": "string", "description": "The name of the session in the Claude app. Without it the server makes one from the folder.", "maxLength": {{SessionText.MaxName}} },
            "goal": { "type": "string", "description": "The condition the session works towards. It must be something the session can show, and can hold a limit such as 'or stop after 20 turns'.", "maxLength": {{SessionText.MaxGoal}} },
            "prompt": { "type": "string", "description": "A task the session does once. It must not start with '/'.", "maxLength": {{SessionText.MaxPrompt}} },
            "tools": { "type": "array", "description": "What the session needs next to Angelia: 'github', or the name of an MCP server on the machine. {{tools}}", "maxItems": {{MaxTools}}, "items": { "type": "string", "maxLength": {{MaxToolName}} } }
          },
          "required": ["machine", "folder"],
          "additionalProperties": false
        }
        """;

    /// <summary>Reads the arguments of a call. What is wrong with them is in <paramref name="args"/>.</summary>
    public static SessionRequest Read(ToolArguments args)
    {
        args.AllowOnly(Arguments);
        return new SessionRequest(
            args.RequiredString("machine"),
            args.RequiredString("folder"),
            args.OptionalString("name"),
            args.OptionalString("goal"),
            args.OptionalString("prompt"),
            args.OptionalStrings("tools"));
    }

    /// <summary>The machine, when it is online and has the folder and the request is valid. Otherwise why not.</summary>
    public Result<Machine, string> FindMachine(Machines machines)
    {
        if (Refusal() is { } refusal)
        {
            return Result<Machine, string>.Failure(refusal);
        }

        if (machines.Find(Machine) is not { } machine)
        {
            return Result<Machine, string>.Failure($"There is no machine '{Machine}'. list_machines shows the machines.");
        }

        if (!machine.Online)
        {
            return Result<Machine, string>.Failure(Offline(machine.Name));
        }

        return machine.Folders.Contains(Folder, StringComparer.Ordinal)
            ? Result<Machine, string>.Success(machine)
            : Result<Machine, string>.Failure(
                $"The machine '{machine.Name}' has no folder '{Folder}'. Its folders are: {string.Join(", ", machine.Folders)}.");
    }

    /// <summary>The error for a machine that has sent no heartbeat for a while.</summary>
    public static string Offline(string machine) => $"The machine '{machine}' is offline, so nothing was started.";

    private string? Refusal() => (Goal, Prompt) switch
    {
        (null, null) => "Give a 'goal' or a 'prompt'.",
        (not null, not null) => "Give a 'goal' or a 'prompt', not both.",
        ({ } goal, null) => SessionText.CheckGoal(goal),
        (null, { } prompt) => SessionText.CheckPrompt(prompt),
    }
    ?? (Name is null ? null : SessionText.CheckName(Name))
    ?? CheckTools();

    private string? CheckTools() =>
        Tools.Count <= MaxTools && Tools.All(static t => t.Length <= MaxToolName && !string.IsNullOrWhiteSpace(t) && !t.Any(char.IsControl))
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"'tools' must be at most {MaxTools} names of 1 to {MaxToolName} characters, without control characters.");
}
