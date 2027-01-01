using System.Diagnostics;
using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Sessions;
using Xunit;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>Whether a session can get a worktree of a folder, with real git clones.</summary>
[Collection(nameof(ChangesEnvironment))]
public sealed class FolderCheckTests : IDisposable
{
    private const string AllOk = "folder ok, folder_trust ok, git_clone ok, git_remote ok";

    private readonly StandIn _claude = new();
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(60));

    public void Dispose()
    {
        _claude.Dispose();
        _cts.Dispose();
    }

    [Fact]
    public async Task A_trusted_clone_is_in_order_also_from_a_folder_in_it_and_from_a_worktree_of_it()
    {
        var inside = Directory.CreateDirectory(Path.Combine(_claude.Folder, "src")).FullName;
        var worktree = Path.Combine(_claude.Plain, "worktree");
        StandIn.Git(_claude.Folder, "worktree", "add", "--quiet", "--detach", worktree);

        Assert.Equal(AllOk, await CheckAsync());
        Assert.Equal(AllOk, await CheckAsync(inside));
        Assert.Equal(AllOk, await CheckAsync(worktree));
    }

    [Fact]
    public async Task A_folder_that_is_not_trusted_fails_and_its_remote_is_not_asked()
    {
        _claude.Trust();
        var asked = UseSsh("touch");

        Assert.Equal("folder ok, folder_trust failed, git_clone ok, git_remote not_checked", await CheckAsync());
        Assert.False(File.Exists(asked));
    }

    [Fact]
    public async Task The_repository_that_git_uses_must_be_trusted_also_when_a_broken_one_is_nearer()
    {
        var inside = Directory.CreateDirectory(Path.Combine(_claude.Folder, "src")).FullName;
        Directory.CreateDirectory(Path.Combine(inside, ".git"));
        _claude.Trust(inside);

        Assert.Equal("folder ok, folder_trust failed, git_clone ok, git_remote not_checked", await CheckAsync(inside));

        _claude.Trust(inside, _claude.Folder);

        Assert.Equal(AllOk, await CheckAsync(inside));
    }

    [Fact]
    public async Task A_clone_whose_name_ends_in_a_newline_is_in_order()
    {
        var clone = Path.Combine(_claude.Plain, "clone\n");
        StandIn.Git(_claude.Plain, "clone", "--quiet", _claude.Origin, clone);
        _claude.Trust(clone);

        Assert.Equal(AllOk, await CheckAsync(clone));
    }

    [Fact]
    public async Task Without_the_folder_nothing_else_is_checked()
    {
        const string expected = "folder failed, folder_trust not_checked, git_clone not_checked, git_remote not_checked";
        Assert.Equal(expected, await CheckAsync(key: "docs"));

        Directory.Delete(_claude.Folder, recursive: true);

        Assert.Equal(expected, await CheckAsync());
    }

    [Fact]
    public async Task A_folder_that_is_not_in_a_clone_with_an_origin_fails()
    {
        const string expected = "folder ok, folder_trust ok, git_clone failed, git_remote not_checked";
        _claude.Trust(_claude.Folder, _claude.Plain, _claude.Origin);
        Assert.Equal(expected, await CheckAsync(_claude.Plain));
        Assert.Equal(expected, await CheckAsync(_claude.Origin));

        StandIn.Git(_claude.Folder, "remote", "rename", "origin", "upstream");

        Assert.Equal(expected, await CheckAsync());
    }

    [Theory]
    [InlineData("gone")]
    [InlineData("empty")]
    [InlineData("detached")]
    [InlineData("no such branch")]
    public async Task A_remote_that_cannot_be_reached_or_has_no_default_branch_fails(string remote)
    {
        switch (remote)
        {
            case "gone":
                Directory.Delete(_claude.Origin, recursive: true);
                break;
            case "empty":
                Directory.Delete(_claude.Origin, recursive: true);
                StandIn.Git(_claude.Plain, "init", "--quiet", "--bare", _claude.Origin);
                break;
            case "detached":
                StandIn.Git(_claude.Origin, "update-ref", "--no-deref", "HEAD", StandIn.Git(_claude.Folder, "rev-parse", "HEAD"));
                break;
            default:
                StandIn.Git(_claude.Origin, "symbolic-ref", "HEAD", "refs/heads/other");
                break;
        }

        Assert.Equal("folder ok, folder_trust ok, git_clone ok, git_remote failed", await CheckAsync());
    }

    [Fact]
    public async Task A_remote_that_does_not_answer_fails_in_time_and_leaves_no_process()
    {
        var seconds = Random.Shared.Next(100_000, 900_000).ToString(System.Globalization.CultureInfo.InvariantCulture);
        UseSsh($"sleep {seconds};");
        var clock = Stopwatch.StartNew();

        Assert.Equal("folder ok, folder_trust ok, git_clone ok, git_remote failed", await CheckAsync(timings: StandIn.Timings with { Command = TimeSpan.FromSeconds(2) }));

        Assert.InRange(clock.Elapsed, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(8));
        while (StandIn.WithArgument(seconds).Count > 0)
        {
            await Task.Delay(20, _cts.Token);
        }

        Assert.Equal(TimeSpan.FromSeconds(10), SessionTimings.Default.Command);
    }

    [Fact]
    public async Task Git_cannot_ask_anything_and_does_not_get_the_worker_key()
    {
        var environment = UseSsh("env >");
        Environment.SetEnvironmentVariable(AgentConfigFile.KeyVariable, "key-that-must-not-be-shown");
        try
        {
            await CheckAsync();
        }
        finally
        {
            Environment.SetEnvironmentVariable(AgentConfigFile.KeyVariable, null);
        }

        var lines = await File.ReadAllLinesAsync(environment, _cts.Token);
        Assert.Contains("GIT_TERMINAL_PROMPT=0", lines, StringComparer.Ordinal);
        Assert.Contains("GIT_ASKPASS=false", lines, StringComparer.Ordinal);
        Assert.Contains("SSH_ASKPASS=false", lines, StringComparer.Ordinal);
        Assert.Contains("SSH_ASKPASS_REQUIRE=force", lines, StringComparer.Ordinal);
        Assert.Contains("GIT_OPTIONAL_LOCKS=0", lines, StringComparer.Ordinal);
        Assert.DoesNotContain(lines, l => l.Contains("key-that-must-not-be-shown", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_state_of_the_clone_does_not_matter_and_stays_as_it_was()
    {
        // The remote is ahead, so a fetch would show.
        _claude.Commit("second");
        StandIn.Git(_claude.Folder, "push", "--quiet", "origin", "main");
        StandIn.Git(_claude.Folder, "update-ref", "refs/remotes/origin/main", "HEAD~1");
        StandIn.Git(_claude.Folder, "switch", "--quiet", "--create", "other");
        _claude.Commit("third");
        await File.WriteAllTextAsync(Path.Combine(_claude.Folder, "first"), "changed", _cts.Token);
        await File.WriteAllTextAsync(Path.Combine(_claude.Folder, "staged"), "x", _cts.Token);
        StandIn.Git(_claude.Folder, "add", "staged");
        await File.WriteAllTextAsync(Path.Combine(Directory.CreateDirectory(Path.Combine(_claude.Folder, "docs", "planning")).FullName, "QUEUE.md"), "- [ ] open", _cts.Token);
        using var session = Process.Start(new ProcessStartInfo("sleep", ["600"]) { WorkingDirectory = _claude.Folder })!;
        try
        {
            var before = Snapshot();

            Assert.Equal(AllOk, await CheckAsync());

            Assert.Equal(before, Snapshot());
        }
        finally
        {
            session.Kill();
        }
    }

    /// <summary>Every file and folder of the clone, its git folder included, with its content and the time it was written.</summary>
    private string[] Snapshot() =>
    [
        .. new DirectoryInfo(_claude.Folder).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
            .Select(static f => $"{f.FullName} {f.LastWriteTimeUtc:O} {(f is FileInfo file ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file.FullName))) : "")}")
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>
    /// Gives the clone a remote over ssh, and <paramref name="command"/> with a file behind it as its ssh command. Returns
    /// that file.
    /// </summary>
    private string UseSsh(string command)
    {
        var file = Path.Combine(_claude.Plain, "ssh");
        StandIn.Git(_claude.Folder, "remote", "set-url", "origin", "ssh://example.invalid/repository");
        StandIn.Git(_claude.Folder, "config", "core.sshCommand", $"{command} '{file}'; false");
        return file;
    }

    private async Task<string> CheckAsync(string? folder = null, string key = "app", SessionTimings? timings = null)
    {
        var settings = _claude.Settings();
        if (folder is not null)
        {
            settings = settings with { Folders = new Dictionary<string, string>(StringComparer.Ordinal) { ["app"] = folder } };
        }

        var points = await new FolderCheck(new FolderTrust(_claude.Paths), timings ?? StandIn.Timings).RunAsync(key, SessionFolder.Find(settings, key), _cts.Token);

        // A failed point says what to do, and no point says where the folder is.
        Assert.All(points, p => Assert.Equal(string.Equals(p.Outcome, "failed", StringComparison.Ordinal), p.Advice is not null));
        Assert.All(points, p => Assert.DoesNotContain(Path.GetDirectoryName(_claude.Folder)!, p.Advice ?? "", StringComparison.Ordinal));
        return string.Join(", ", points.Select(p => $"{p.Name} {p.Outcome}"));
    }
}
