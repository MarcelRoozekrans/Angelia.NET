using System.Text.RegularExpressions;

namespace Angelia.NET.Agent.Sessions;

/// <summary>Reads what git logged about the HEAD of a worktree.</summary>
internal static partial class HeadLog
{
    /// <summary>
    /// The commits that HEAD left while it was on no branch, out of <c>git reflog show --format='%H %gs' HEAD</c>, the
    /// newest first. A checkout logs the branch that it leaves, or the commit when there is none; a new branch at that
    /// commit takes it along. <c>git rebase &lt;upstream&gt; &lt;branch&gt;</c> leaves a commit too, but logs only the
    /// branch that it goes to, so that is compared with the last one. The name of a branch that was checked out with
    /// <c>--detach</c> looks the same as the branch itself.
    /// </summary>
    public static IReadOnlyList<string> LeftCommits(string log)
    {
        var left = new List<string>();
        string? on = null;
        string? last = null;
        string? rebased = null;
        foreach (var line in log.Split('\n').Reverse())
        {
            var (commit, action) = line.IndexOf(' ', StringComparison.Ordinal) is > 0 and var space ? (line[..space], line[(space + 1)..]) : (line, "");
            if (Checkout().Match(action) is { Success: true } checkout)
            {
                if (checkout.Groups["commit"] is { Success: true } from && !string.Equals(from.Value, commit, StringComparison.Ordinal))
                {
                    left.Add(from.Value);
                }

                on = checkout.Groups["to"].Value;
            }
            else if (RebaseStart().IsMatch(action))
            {
                rebased = last;
            }
            else if (RebaseTo().Match(action) is { Success: true } rebase)
            {
                // Without a start the branch was up to date, and this is the only line.
                var branch = rebase.Groups["branch"].Value;
                if ((rebased ?? last) is { } before && !string.Equals(on, branch, StringComparison.Ordinal))
                {
                    left.Add(before);
                }

                on = branch;
                rebased = null;
            }

            last = commit;
        }

        return left;
    }

    [GeneratedRegex("^checkout: moving from (?:(?<commit>[0-9a-f]{40,64})|.+) to (?<to>.+)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Checkout();

    [GeneratedRegex("^rebase[^:]* \\(start\\): ", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RebaseStart();

    [GeneratedRegex("^rebase[^:]*(?: \\((?:finish|abort)\\): returning to refs/heads/|(?<!\\)): checkout )(?<branch>.+)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RebaseTo();
}
