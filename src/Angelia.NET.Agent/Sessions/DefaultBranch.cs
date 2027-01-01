namespace Angelia.NET.Agent.Sessions;

/// <summary>The default branch of the remote <c>origin</c>, as the remote names it now.</summary>
/// <param name="Ref">Its full name, such as <c>refs/heads/main</c>.</param>
/// <param name="Commit">Its latest commit.</param>
internal sealed record DefaultBranch(string Ref, string Commit)
{
    private const string HeadLine = "\tHEAD";
    private const string RefLine = "ref: ";

    /// <summary>The git command that asks the remote. It changes nothing in the clone.</summary>
    public static readonly IReadOnlyList<string> Question = ["ls-remote", "--symref", "origin", "HEAD"];

    /// <summary>
    /// Reads the answer: <c>ref: refs/heads/main HEAD</c> and then <c>&lt;commit&gt; HEAD</c>, each with a tab before HEAD.
    /// Null when HEAD of the remote is not on a branch, or that branch has no commit.
    /// </summary>
    public static DefaultBranch? Parse(string answer)
    {
        var lines = answer.Split('\n').Where(static l => l.EndsWith(HeadLine, StringComparison.Ordinal)).Select(static l => l[..^HeadLine.Length]).ToArray();
        var name = lines.FirstOrDefault(static l => l.StartsWith(RefLine + "refs/heads/", StringComparison.Ordinal));
        var commit = lines.FirstOrDefault(static l => !l.StartsWith(RefLine, StringComparison.Ordinal));
        return name is null || commit is null ? null : new DefaultBranch(name[RefLine.Length..], commit);
    }
}
