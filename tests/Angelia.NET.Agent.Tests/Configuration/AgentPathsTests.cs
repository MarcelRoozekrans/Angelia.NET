using Angelia.NET.Agent.Configuration;
using Xunit;

namespace Angelia.NET.Agent.Tests.Configuration;

public sealed class AgentPathsTests
{
    [Fact]
    public void A_state_folder_whose_socket_path_is_too_long_is_refused_by_name()
    {
        // "/angelia-agent/tmux.sock" is 24 bytes, of the 107 that fit.
        Assert.True(Load(("XDG_STATE_HOME", "/" + new string('s', 82))).IsSuccess);

        var error = Load(("XDG_STATE_HOME", "/" + new string('s', 83))).Error;
        Assert.Contains("XDG_STATE_HOME", error, StringComparison.Ordinal);
        Assert.Contains("is 108 bytes long", error, StringComparison.Ordinal);

        // Bytes count, not characters.
        Assert.False(Load(("XDG_STATE_HOME", "/" + new string('\u00e9', 42))).IsSuccess);
    }

    [Fact]
    public void The_folder_of_Claude_Code_is_handed_on_only_when_it_is_set()
    {
        Assert.Null(Load().Value.ClaudeConfigDir);

        var paths = Load(("CLAUDE_CONFIG_DIR", "/srv/x/../claude")).Value;
        Assert.Equal("/srv/claude", paths.ClaudeConfigDir);
        Assert.Equal("/srv/claude", paths.ClaudeFolder);
        Assert.Equal("/srv/claude/.claude.json", paths.ClaudeConfig);
    }

    private static ZeroAlloc.Results.Result<AgentPaths, string> Load(params (string Name, string Value)[] environment) =>
        AgentPaths.FromEnvironment(name => environment.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.Ordinal)).Value);
}
