using Angelia.NET.Agent.Configuration;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// Checks whether a worktree for a session that nobody watches can be made from a folder. It changes nothing: it fetches
/// nothing and writes nothing into the clone. What is in the clone, such as uncommitted changes, does not matter,
/// because a session never works in the clone itself.
/// </summary>
internal sealed class FolderCheck(AgentSettings settings, FolderTrust trust, SessionTimings timings)
{
    private const string HeadLine = "\tHEAD";

    /// <summary>Every point of the folder with the key <paramref name="key"/>, in a fixed order.</summary>
    public async Task<IReadOnlyList<CheckPoint>> RunAsync(string key, CancellationToken ct)
    {
        var found = SessionFolder.Find(settings, key);
        if (!found.IsSuccess)
        {
            return
            [
                CheckPoint.Failed(CheckPoints.Folder, found.Error + " Choose a folder that list_machines shows, or correct 'folders' in the config of the agent."),
                CheckPoint.NotChecked(CheckPoints.FolderTrust),
                CheckPoint.NotChecked(CheckPoints.GitClone),
                CheckPoint.NotChecked(CheckPoints.GitRemote),
            ];
        }

        var folder = found.Value;
        var trusted = trust.IsAccepted(folder);

        // One deadline for every git command together, so the answer comes in time.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timings.Command);
        var clone = await HoldsAsync(IsCloneAsync(folder, deadline.Token), ct).ConfigureAwait(false);

        // Asking the remote can run a command from the configuration of the clone, so only once the user trusts it.
        bool? remote = clone && trusted ? await HoldsAsync(HasDefaultBranchAsync(folder, deadline.Token), ct).ConfigureAwait(false) : null;
        return
        [
            CheckPoint.Ok(CheckPoints.Folder),
            trusted
                ? CheckPoint.Ok(CheckPoints.FolderTrust)
                : CheckPoint.Failed(CheckPoints.FolderTrust, $"The trust of the folder '{key}' is not accepted on this machine. Start claude in it once and accept the trust dialog."),
            clone
                ? CheckPoint.Ok(CheckPoints.GitClone)
                : CheckPoint.Failed(
                    CheckPoints.GitClone,
                    $"The folder '{key}' is not in a git clone with a remote 'origin', or git cannot read it or is not on the PATH of the agent. Run git remote get-url origin in the folder on the machine and solve what it says, or offer a folder in a clone."),
            remote switch
            {
                null => CheckPoint.NotChecked(CheckPoints.GitRemote),
                true => CheckPoint.Ok(CheckPoints.GitRemote),
                false => CheckPoint.Failed(
                    CheckPoints.GitRemote,
                    $"The remote 'origin' of the folder '{key}' cannot be reached without a question, or has no default branch. Run git ls-remote --symref origin HEAD in the folder on the machine and solve what it says."),
            },
        ];
    }

    /// <summary>The answer of <paramref name="question"/>. One that did not come in time is a no.</summary>
    private static async Task<bool> HoldsAsync(Task<bool> question, CancellationToken ct)
    {
        try
        {
            return await question.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>A bare repository has no top level, and no folder that a session could start in.</summary>
    private static async Task<bool> IsCloneAsync(string folder, CancellationToken ct) =>
        await Git.RunAsync(folder, ["rev-parse", "--show-toplevel"], ct).ConfigureAwait(false) is not null
        && await Git.RunAsync(folder, ["remote", "get-url", "origin"], ct).ConfigureAwait(false) is not null;

    /// <summary>
    /// Whether the remote names the branch that its HEAD is on, and that branch has a commit:
    /// <c>ref: refs/heads/main HEAD</c> and then <c>&lt;commit&gt; HEAD</c>, each with a tab before HEAD.
    /// </summary>
    private static async Task<bool> HasDefaultBranchAsync(string folder, CancellationToken ct)
    {
        var lines = (await Git.RunAsync(folder, ["ls-remote", "--symref", "origin", "HEAD"], ct).ConfigureAwait(false) ?? "")
            .Split('\n').Where(static l => l.EndsWith(HeadLine, StringComparison.Ordinal)).ToArray();
        return lines.Any(static l => l.StartsWith("ref: refs/heads/", StringComparison.Ordinal))
            && lines.Any(static l => !l.StartsWith("ref: ", StringComparison.Ordinal));
    }
}
