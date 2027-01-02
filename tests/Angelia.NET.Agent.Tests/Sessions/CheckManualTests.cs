using System.Reflection;
using System.Text.RegularExpressions;
using Angelia.NET.Agent.Sessions;
using Xunit;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>The table in docs/agent.md says of every point that the agent can report what it means and what to do.</summary>
[Collection(nameof(ChangesEnvironment))]
public sealed partial class CheckManualTests : IDisposable
{
    private readonly StandIn _claude = new();
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(60));

    public void Dispose()
    {
        _claude.Dispose();
        _cts.Dispose();
    }

    [Fact]
    public async Task The_manual_has_every_point_that_the_agent_reports_in_its_order()
    {
        var settings = _claude.Settings();
        var points = await _claude.Check(settings).RunAsync("app", SessionFolder.Find(settings, "app"), ["<name>"], _cts.Token);

        Assert.Equal(points.Select(static p => p.Name), InManual(), StringComparer.Ordinal);
    }

    [Fact]
    public void The_manual_has_every_name_of_a_point()
    {
        var names = typeof(CheckPoints).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(static f => (string)f.GetRawConstantValue()!)
            .Select(static n => string.Equals(n, CheckPoints.ToolPrefix, StringComparison.Ordinal) ? n + "<name>" : n);

        Assert.Equal(names.Order(StringComparer.Ordinal), InManual().Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    /// <summary>The names in the first column of the table below "The points of the check". A row without a meaning or an advice does not count.</summary>
    private static string[] InManual()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "docs", "agent.md")))
        {
            folder = folder.Parent ?? throw new InvalidOperationException("docs/agent.md is not above the tests.");
        }

        var manual = File.ReadAllText(Path.Combine(folder.FullName, "docs", "agent.md"));
        var part = manual.Split("\n## The points of the check\n")[1].Split("\n## ")[0];
        return [.. Row().Matches(part).Select(static m => m.Groups["name"].Value)];
    }

    [GeneratedRegex(@"^\| `(?<name>[^`]+)` \| [^|]*\w[^|]* \| [^|]*\w[^|]* \|$", RegexOptions.Multiline | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Row();
}
