using Angelia.NET.Agent.Sessions;
using Xunit;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>What a command that ended says about its output.</summary>
public sealed class CommandTests
{
    private static readonly Dictionary<string, string?> Nothing = new(StringComparer.Ordinal);

    [Fact]
    public async Task An_output_that_something_still_holds_open_is_not_whole()
    {
        var whole = await Command.RunAsync("/bin/sh", ["-c", "echo x"], "/", Nothing, CancellationToken.None);
        var open = await Command.RunAsync("/bin/sh", ["-c", "sleep 3 & echo x"], "/", Nothing, CancellationToken.None);

        var openError = await Command.RunAsync("/bin/sh", ["-c", "sleep 3 > /dev/null & echo x"], "/", Nothing, CancellationToken.None);

        Assert.Equal(new CommandResult(0, "x\n", "", Whole: true, ErrorWhole: true), whole);
        Assert.Equal(new CommandResult(0, "x\n", "", Whole: false, ErrorWhole: false), open);
        Assert.Equal(new CommandResult(0, "x\n", "", Whole: true, ErrorWhole: false), openError);
    }
}
