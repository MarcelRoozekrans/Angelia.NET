using System.Text.Json;
using Angelia.NET.Agent.Configuration;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// Checks whether Claude Code could work in a folder without asking anything: signed in, allowed to act, connected to
/// Angelia and with the plugins that a session needs. It asks the <c>claude</c> command and starts no session.
/// </summary>
internal sealed class ClaudeCheck(AgentSettings settings, AgentPaths paths, SessionTimings timings)
{
    /// <summary>The most names that one point gives, and the longest: they can come from a file in the folder.</summary>
    private const int MaxNames = 10;

    private const int MaxNameLength = 60;

    /// <summary>The modes that never wait for an answer. <c>dontAsk</c> refuses instead.</summary>
    private static readonly string[] ModesThatDoNotAsk = ["auto", "dontAsk", "bypassPermissions"];

    private static readonly Dictionary<string, string?> GitHubEnvironment = new(StringComparer.Ordinal)
    {
        ["GH_PROMPT_DISABLED"] = "1",
        ["GH_NO_UPDATE_NOTIFIER"] = "1",
    };

    private static readonly string[] Plugins = ["unattended", "ci-watch", "coderabbit-merge"];

    /// <summary>
    /// Every point, in a fixed order, and then one for each of <paramref name="tools"/>, names that are only compared.
    /// <paramref name="folder"/> is the path of the folder with the key <paramref name="key"/>, or null when there is
    /// none; then only what does not need it is checked. Its trust does not matter here: in a folder that is not trusted
    /// these commands run nothing from it, see docs/agent-notes.md.
    /// </summary>
    public async Task<IReadOnlyList<CheckPoint>> RunAsync(string key, string? folder, IReadOnlyList<string> tools, CancellationToken ct)
    {
        if (folder is null)
        {
            return
            [
                CheckPoint.NotChecked(CheckPoints.ClaudeSignIn),
                PermissionMode(),
                CheckPoint.NotChecked(CheckPoints.McpServers),
                CheckPoint.NotChecked(CheckPoints.Angelia),
                CheckPoint.NotChecked(CheckPoints.Plugins),
                .. tools.Select(static t => CheckPoint.NotChecked(CheckPoints.ToolPrefix + t)),
            ];
        }

        var status = AskAsync(folder, ["auth", "status"], ct);
        var servers = AskAsync(folder, ["mcp", "list", "--json"], ct);
        var list = AskAsync(folder, ["mcp", "list"], ct);
        var plugins = AskAsync(folder, ["plugin", "list", "--json"], ct);

        // A request that counts towards no limit, made as the active account, which is the one a session uses.
        var github = tools.Any(IsGitHub) ? AskAsync("gh", folder, ["api", "--hostname", "github.com", "--silent", "rate_limit"], GitHubEnvironment, ct) : Task.FromResult<string?>(null);
        await Task.WhenAll(status, servers, list, plugins, github).ConfigureAwait(false);

        var signedIn = await github.ConfigureAwait(false) is not null;
        var known = await servers.ConfigureAwait(false) is { } output ? McpServer.ParseAll(output) : null;
        return
        [
            SignIn(await status.ConfigureAwait(false)),
            PermissionMode(),
            Approval(key, known),
            Angelia(known, await list.ConfigureAwait(false) ?? ""),
            Installed(await plugins.ConfigureAwait(false)),
            .. tools.Select(t => IsGitHub(t) ? GitHub(t, signedIn) : Connected(t, known)),
        ];
    }

    private static CheckPoint SignIn(string? status) =>
        Read(status, static s =>
            s.ValueKind == JsonValueKind.Object
            && s.TryGetProperty("loggedIn", out var signedIn) && signedIn.ValueKind == JsonValueKind.True
            && s.TryGetProperty("authMethod", out var method) && method.ValueKind == JsonValueKind.String && method.ValueEquals("claude.ai"))
            ? CheckPoint.Ok(CheckPoints.ClaudeSignIn)
            : CheckPoint.Failed(
                CheckPoints.ClaudeSignIn,
                "Claude Code on this machine does not say that it is signed in to claude.ai. Run claude auth login there and sign in with the claude.ai account; an API key does not work.");

    private CheckPoint PermissionMode() =>
        ModesThatDoNotAsk.Contains(settings.PermissionMode, StringComparer.Ordinal)
            ? CheckPoint.Ok(CheckPoints.PermissionMode)
            : CheckPoint.Failed(
                CheckPoints.PermissionMode,
                $"The permission mode {settings.PermissionMode} asks, and nobody answers. Set 'permission_mode' in the config of the agent to {string.Join(", ", ModesThatDoNotAsk[..^1])} or {ModesThatDoNotAsk[^1]}, and restart the agent.");

    private static CheckPoint Approval(string key, IReadOnlyList<McpServer>? servers)
    {
        if (servers is null)
        {
            return CheckPoint.Failed(
                CheckPoints.McpServers,
                $"Claude Code did not list its MCP servers in the folder '{key}'. Run claude mcp list in it on the machine and solve what it says.");
        }

        var waiting = servers.Where(static s => s.WaitsForApproval).Select(static s => s.Name).ToArray();
        return waiting.Length == 0
            ? CheckPoint.Ok(CheckPoints.McpServers)
            : CheckPoint.Failed(
                CheckPoints.McpServers,
                $"MCP servers that wait for approval in the folder '{key}': {Names(waiting)}. Start claude in it once on the machine and answer for each of them.");
    }

    /// <summary>The name of the server is the choice of the user, so only its address counts.</summary>
    private CheckPoint Angelia(IReadOnlyList<McpServer>? servers, string list) =>
        servers?.Any(s => s.IsConnected && IsThisServer(s.Url ?? s.FindUrl(list))) == true
            ? CheckPoint.Ok(CheckPoints.Angelia)
            : CheckPoint.Failed(
                CheckPoints.Angelia,
                "No connected MCP server of Claude Code on this machine has the address of this Angelia server, so a session could not post its result. Add it as a claude.ai connector or with claude mcp add, and sign in to it with /mcp.");

    private bool IsThisServer(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && string.Equals(uri.Host, settings.Server.Host, StringComparison.OrdinalIgnoreCase);

    private static CheckPoint Installed(string? plugins)
    {
        var missing = Plugins.Where(p => !Read(plugins, list => list.ValueKind == JsonValueKind.Array && list.EnumerateArray().Any(e => IsEnabled(e, p)))).ToArray();
        return missing.Length == 0
            ? CheckPoint.Ok(CheckPoints.Plugins)
            : CheckPoint.Failed(
                CheckPoints.Plugins,
                $"Plugins that Claude Code does not show as installed and enabled: {Names(missing)}. Install them from the marketplace superpowers-extensions with claude plugin install, or enable them with claude plugin enable.");
    }

    /// <summary>The id of a plugin is its name, an <c>@</c> and its marketplace, which the user can have given another name.</summary>
    private static bool IsEnabled(JsonElement plugin, string name) =>
        plugin.ValueKind == JsonValueKind.Object
        && plugin.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString()!.StartsWith(name + "@", StringComparison.Ordinal)
        && plugin.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.True;

    private static bool IsGitHub(string tool) => string.Equals(tool, "github", StringComparison.OrdinalIgnoreCase);

    private static CheckPoint GitHub(string tool, bool signedIn) =>
        signedIn
            ? CheckPoint.Ok(CheckPoints.ToolPrefix + tool)
            : CheckPoint.Failed(
                CheckPoints.ToolPrefix + tool,
                "The GitHub CLI on this machine is not signed in to github.com, cannot reach it, or is not on the PATH of the agent. Run gh auth status there and solve what it says, or sign in with gh auth login.");

    private static CheckPoint Connected(string tool, IReadOnlyList<McpServer>? servers) =>
        servers?.Any(s => s.IsConnected && string.Equals(McpServer.ShortName(s.Name), McpServer.ShortName(tool), StringComparison.OrdinalIgnoreCase)) == true
            ? CheckPoint.Ok(CheckPoints.ToolPrefix + tool)
            : CheckPoint.Failed(
                CheckPoints.ToolPrefix + tool,
                $"Claude Code on this machine has no connected MCP server with the name {Names([tool])}. Run claude mcp list in the folder there to see the names and states, and add the server or sign in to it with /mcp.");

    private static string Names(string[] names)
    {
        var shown = string.Join(", ", names.Take(MaxNames).Select(static n =>
            string.Concat((n.Length > MaxNameLength ? n[..MaxNameLength] : n).Select(static c => char.IsControl(c) || char.IsSurrogate(c) ? '?' : c))));
        return names.Length > MaxNames ? $"{shown} and {names.Length - MaxNames} more" : shown;
    }

    /// <summary>What <paramref name="question"/> says about the JSON, or no when it is none.</summary>
    private static bool Read(string? json, Func<JsonElement, bool> question)
    {
        try
        {
            using var document = JsonDocument.Parse(json ?? "");
            return question(document.RootElement);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // Not JSON, or a text in it that is no text, such as half a surrogate pair.
            return false;
        }
    }

    /// <summary>What <c>claude</c> answers, or null when it fails or takes too long. It gets the folder of Claude Code that a session gets.</summary>
    private Task<string?> AskAsync(string folder, string[] arguments, CancellationToken ct) =>
        AskAsync(
            settings.Claude,
            folder,
            arguments,
            new Dictionary<string, string?>(StringComparer.Ordinal) { [AgentPaths.ClaudeConfigDirVariable] = paths.ClaudeConfigDir },
            ct);

    /// <summary>What a command says, or null when it fails or takes too long.</summary>
    private async Task<string?> AskAsync(string file, string folder, string[] arguments, IReadOnlyDictionary<string, string?> environment, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timings.Command);
        try
        {
            return await Command.RunAsync(file, arguments, folder, environment, deadline.Token).ConfigureAwait(false) is { Code: 0 } result ? result.Output : null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }
}
