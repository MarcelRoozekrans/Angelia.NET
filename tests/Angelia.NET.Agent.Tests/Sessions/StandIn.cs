using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Sessions;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>
/// A stand-in for the <c>claude</c> command and its files. It records its arguments, folder and environment, and makes
/// a session file as Claude Code does. The folder that it offers is a real git clone with a remote of its own. The paths
/// have a space, so a missing quote would show.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class StandIn : IDisposable
{
    public static readonly SessionTimings Timings = new(TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(28));

    private readonly string _root = Directory.CreateTempSubdirectory("angelia agent ").FullName;

    public StandIn()
    {
        Plain = Directory.CreateDirectory(Path.Combine(_root, "plain")).FullName;
        Origin = Path.Combine(_root, "origin.git");
        Folder = Path.Combine(_root, "work");
        Git(_root, "init", "--quiet", "--bare", "--initial-branch=main", Origin);
        Git(_root, "clone", "--quiet", Origin, Folder);
        Commit("first");
        Git(Folder, "push", "--quiet", "origin", "main");
        Claude = Path.Combine(_root, "claude");
        Directory.CreateDirectory(Path.Combine(_root, "claude-files", "sessions"));
        Paths = new AgentPaths(
            Path.Combine(_root, "state"),
            Path.Combine(_root, "claude-files"),
            Path.Combine(_root, "claude.json"),
            AgentBinary());
        Trust(Folder);
        Directory.CreateDirectory(Path.Combine(_root, "answers"));
        Answer("auth status", """{"loggedIn":true,"authMethod":"claude.ai"}""");
        Answer("mcp list --json", """{"name":"my mailbox","type":"http","displayUrl":"http://localhost/mcp","state":"connected"}""");
        Answer("mcp list", "my mailbox: http://localhost/mcp (HTTP) - ✔ Connected");
        Answer("plugin list --json", """[{"id":"unattended@a","enabled":true},{"id":"ci-watch@a","enabled":true},{"id":"coderabbit-merge@b","enabled":true}]""");
        Behave(Ready);
    }

    /// <summary>What the stand-in does once it has recorded its start: say that it is ready, and wait.</summary>
    public static string Ready => """echo "{\"bridgeSessionId\":\"session_test\"}" > "$files/sessions/$$.json"; exec sleep 600""";

    /// <summary>Holds the stand-in up until <see cref="Release"/>.</summary>
    public const string UntilReleased = """until [ -e "$root/released" ]; do sleep 0.05; done""" + "\n";

    /// <summary>An id of its own: a stop ends every process on the machine with that id, also one of a test that runs next to it.</summary>
    public static string NewId() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    /// <summary>The folder with the key <c>app</c>: a clone of <see cref="Origin"/>.</summary>
    public string Folder { get; }

    /// <summary>The bare repository that is the remote of <see cref="Folder"/>. Its default branch is <c>main</c>.</summary>
    public string Origin { get; }

    /// <summary>A folder that is not in a git repository.</summary>
    public string Plain { get; }

    public string Claude { get; }

    public AgentPaths Paths { get; }

    public AgentSettings Settings(Uri? server = null, string machine = "machine-one", string key = "key", int maxSessions = 2) => new(
        server ?? new Uri("http://localhost:8080"),
        machine,
        new WorkerKey(key),
        Claude,
        "auto",
        maxSessions,
        new Dictionary<string, string>(StringComparer.Ordinal) { ["app"] = Folder },
        TimeSpan.FromHours(24),
        TimeSpan.FromSeconds(1));

    /// <summary>The check that the agent does before a start.</summary>
    public SessionCheck Check(AgentSettings settings, SessionTimings? timings = null) => new(
        new FolderCheck(new FolderTrust(Paths), timings ?? Timings), new ClaudeCheck(settings, Paths, timings ?? Timings));

    /// <summary>Replaces what the stand-in prints for a command that is not a session, such as <c>mcp list</c>, and its exit code.</summary>
    public void Answer(string command, string output, int exitCode = 0) =>
        AnswerWith(command, $"cat <<'END'\n{output}\nEND\nexit {exitCode.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>Replaces what the stand-in does for a command that is not a session.</summary>
    public void AnswerWith(string command, string script) => File.WriteAllText(Path.Combine(_root, "answers", command), script + "\n");

    /// <summary>Replaces what the stand-in does after it recorded its start. A command that is not a session gets its answer before that, and records nothing.</summary>
    public void Behave(string script) => WriteCommand(Claude, $"""
            #!/bin/bash
            root='{_root}'; files="$root/claude-files"
            if [ -e "$root/answers/$*" ]; then . "$root/answers/$*"; exit; fi
            printf '%s\0' "$@" > "$root/$ANGELIA_AGENT_SESSION.args"
            pwd > "$root/$ANGELIA_AGENT_SESSION.pwd"
            env -0 > "$root/$ANGELIA_AGENT_SESSION.env"
            {script}
            """);

    /// <summary>
    /// Writes a command that can be started at once. Linux does not start a file that is open for writing, and a process
    /// that another test starts at that moment holds what this one has open. So a process of its own writes the file.
    /// </summary>
    public static void WriteCommand(string path, string script)
    {
        var text = path + ".text";
        File.WriteAllText(text, script);
        using var install = System.Diagnostics.Process.Start("install", ["-m", "700", "--", text, path]);
        install.WaitForExit();
        if (install.ExitCode != 0)
        {
            throw new InvalidOperationException($"install gave exit code {install.ExitCode.ToString(CultureInfo.InvariantCulture)}.");
        }
    }

    /// <summary>Runs git, apart from the configuration of whoever runs the tests, and returns its output.</summary>
    public static string Git(string folder, params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo("git", ["-c", "user.name=test", "-c", "user.email=test@example.com", .. arguments])
        {
            UseShellExecute = false,
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        using var process = System.Diagnostics.Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0
            ? output.TrimEnd('\n')
            : throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {error.GetAwaiter().GetResult()}");
    }

    /// <summary>Commits a file to the branch that <see cref="Folder"/> is on.</summary>
    public void Commit(string name)
    {
        File.WriteAllText(Path.Combine(Folder, name), name);
        Git(Folder, "add", name);
        Git(Folder, "commit", "--quiet", "--message", name);
    }

    /// <summary>Commits files to the default branch of <see cref="Origin"/>, behind the back of <see cref="Folder"/>. Returns the commit.</summary>
    public string CommitToOrigin(params string[] names)
    {
        var other = Path.Combine(_root, "other " + NewId());
        Git(_root, "clone", "--quiet", Origin, other);
        foreach (var name in names)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(other, name))!);
            File.WriteAllText(Path.Combine(other, name), name);
        }

        Git(other, "add", "--all");
        Git(other, "commit", "--quiet", "--message", "from someone else");
        Git(other, "push", "--quiet", "origin", "HEAD");
        return Git(other, "rev-parse", "HEAD");
    }

    /// <summary>Makes a git hook of <see cref="Folder"/>, which its worktrees share.</summary>
    public void Hook(string name, string script)
    {
        var path = Path.Combine(Folder, ".git", "hooks", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"#!/bin/bash\nroot='{_root}'\n{script}\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>Everything about the clone that a session must leave alone: its branch, index, files, refs and worktrees.</summary>
    public string StateOfClone() => string.Join(
        '\n',
        Git(Folder, "symbolic-ref", "HEAD"),
        Git(Folder, "status", "--porcelain"),
        Git(Folder, "diff", "HEAD"),
        Git(Folder, "for-each-ref"),
        Git(Folder, "worktree", "list", "--porcelain"));

    public void Release() => File.WriteAllText(Path.Combine(_root, "released"), "");

    public void Trust(params string[] folders)
    {
        var projects = new JsonObject();
        foreach (var folder in folders)
        {
            projects[folder] = new JsonObject { ["hasTrustDialogAccepted"] = true };
        }

        File.WriteAllText(Paths.ClaudeConfig, new JsonObject { ["projects"] = projects }.ToJsonString());
    }

    /// <summary>Where the worktree of a session is.</summary>
    public string Worktree(string id) => Path.Combine(Paths.Worktrees, id);

    public bool WasStarted(string id) => File.Exists(Path.Combine(_root, id + ".args"));

    public string[] Arguments(string id) => Recorded(id, "args").Split('\0')[..^1];

    public string StartedIn(string id) => Recorded(id, "pwd").TrimEnd('\n');

    public string[] EnvironmentOf(string id) => Recorded(id, "env").Split('\0');

    /// <summary>The processes that carry the id, found in another way than the agent does.</summary>
    public static IReadOnlyList<int> Processes(string id) => Where(pid => Read(pid, "environ").Contains("ANGELIA_AGENT_SESSION=" + id, StringComparison.Ordinal));

    /// <summary>The processes with this text in their command line.</summary>
    public static IReadOnlyList<int> WithArgument(string text) => Where(pid => Read(pid, "cmdline").Contains(text, StringComparison.Ordinal));

    private static IReadOnlyList<int> Where(Func<int, bool> condition) =>
    [
        .. Directory.EnumerateDirectories("/proc")
            .Select(static p => int.TryParse(Path.GetFileName(p), NumberStyles.None, CultureInfo.InvariantCulture, out var pid) ? pid : 0)
            .Where(pid => pid != 0 && condition(pid)),
    ];

    public void Dispose()
    {
        // Every process that the stand-ins of this test started, and then their tmux server.
        foreach (var args in Directory.EnumerateFiles(_root, "*.args"))
        {
            foreach (var pid in Processes(Path.GetFileNameWithoutExtension(args)))
            {
                _ = Native.Kill(pid, Native.SigKill);
            }
        }

        Tmux("kill-server");
        Directory.Delete(_root, recursive: true);
    }

    /// <summary>Runs a tmux command on the server of the agent and returns its output.</summary>
    public string Tmux(params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo("tmux", ["-S", Paths.TmuxSocket, "-f", "/dev/null", .. arguments])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }

    /// <summary>
    /// The agent in the output of its own project, <c>src/Angelia.NET.Agent/bin/...</c>. The copy next to a test can miss
    /// assemblies that the framework of the test has.
    /// </summary>
    private static string AgentBinary()
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var repository = output.Parent!.Parent!.Parent!.Parent!.Parent!;
        return Path.Combine(repository.FullName, "src", "Angelia.NET.Agent", "bin", output.Parent.Name, output.Name, "Angelia.NET.Agent");
    }

    private static string Read(int pid, string file)
    {
        try
        {
            return File.ReadAllText(string.Create(CultureInfo.InvariantCulture, $"/proc/{pid}/{file}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private string Recorded(string id, string what) => File.ReadAllText(Path.Combine(_root, $"{id}.{what}"));
}
