using Angelia.NET.Agent.Sessions;
using Xunit;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>How a command ends.</summary>
public sealed class CommandTests
{
    private static readonly Dictionary<string, string?> Nothing = new(StringComparer.Ordinal);

    [Fact]
    public async Task A_command_ends_although_something_that_it_left_behind_holds_its_output_open()
    {
        var started = TimeProvider.System.GetTimestamp();

        var result = await Command.RunAsync("/bin/sh", ["-c", "sleep 20 & echo x; echo y >&2; exit 3"], "/", Nothing, CancellationToken.None);

        Assert.Equal(new CommandResult(3, "x\n", "y\n"), result);
        Assert.InRange(TimeProvider.System.GetElapsedTime(started), TimeSpan.Zero, TimeSpan.FromSeconds(15));
    }
}
