namespace Angelia.NET.Agent.Sessions;

/// <summary>Runs <c>git</c> without a shell, a prompt or an optional lock.</summary>
internal static class Git
{
    /// <summary>
    /// A command that fails answers every question, in git and in ssh. Without it ssh would ask on the terminal when the
    /// agent runs in one.
    /// </summary>
    private const string NoAnswer = "false";

    private static readonly Dictionary<string, string?> Environment = new(StringComparer.Ordinal)
    {
        ["GIT_TERMINAL_PROMPT"] = "0",
        ["GIT_ASKPASS"] = NoAnswer,
        ["SSH_ASKPASS"] = NoAnswer,
        ["SSH_ASKPASS_REQUIRE"] = "force",
        ["GCM_INTERACTIVE"] = "never",
        ["GIT_OPTIONAL_LOCKS"] = "0",

        // These would lead git to another repository than that of the folder.
        ["GIT_DIR"] = null,
        ["GIT_WORK_TREE"] = null,
        ["GIT_COMMON_DIR"] = null,
        ["GIT_INDEX_FILE"] = null,
        ["GIT_OBJECT_DIRECTORY"] = null,
    };

    /// <summary>The output of a git command in <paramref name="folder"/>, or null when it failed.</summary>
    public static async Task<string?> RunAsync(string folder, IReadOnlyList<string> arguments, CancellationToken ct) =>
        await ExecuteAsync(folder, arguments, ct).ConfigureAwait(false) is { Code: 0 } result ? result.Output : null;

    /// <summary>How a git command in <paramref name="folder"/> ended, or null when there is no git.</summary>
    public static Task<CommandResult?> ExecuteAsync(string folder, IReadOnlyList<string> arguments, CancellationToken ct) =>
        Command.RunAsync("git", arguments, folder, Environment, ct);
}
