using Xunit;

namespace Angelia.NET.Agent.Tests;

public sealed class AgentProgramTests
{
    [Fact]
    public void It_knows_its_version() => Assert.Equal("0.0.0-dev", AgentProgram.Version);

    [Fact]
    public async Task It_exits_with_a_configuration_error_when_it_cannot_start()
    {
        using var folder = new TempFolder();

        Assert.Equal(AgentProgram.ConfigurationError, await AgentProgram.Main(["--config", folder.Write("config.json", "{}")]));
        Assert.Equal(AgentProgram.ConfigurationError, await AgentProgram.Main(["--config"]));
        Assert.Equal(AgentProgram.ConfigurationError, await AgentProgram.Main(["--key", "x"]));
    }
}
