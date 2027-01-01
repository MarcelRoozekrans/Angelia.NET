using Angelia.NET.Mcp;
using Xunit;

namespace Angelia.NET.UnitTests.Mcp;

public sealed class McpToolsTests
{
    [Fact]
    public void Tool_names_are_unique()
    {
        var names = McpTools.All.Select(t => t.Definition.Name).ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Every_tool_has_a_description_and_an_object_input_schema()
    {
        Assert.All(McpTools.All, tool =>
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.Definition.Description));
            Assert.Equal("object", tool.Definition.InputSchema.GetProperty("type").GetString());
        });
    }

    [Fact]
    public void Only_inbox_is_open_to_inbox_keys() =>
        Assert.Equal(["inbox"], McpTools.All.Where(t => t.OpenToInboxKeys).Select(t => t.Definition.Name), StringComparer.Ordinal);

    [Fact]
    public void The_tools_for_sessions_on_machines_are_only_for_the_allowed_clients() =>
        Assert.Equal(["list_machines", "check_session", "spawn_session", "list_sessions", "stop_session"], McpTools.All.Where(t => t.SpawnClientsOnly).Select(t => t.Definition.Name), StringComparer.Ordinal);
}
