using Angelia.NET.Features.Ack;
using Angelia.NET.Features.CheckSession;
using Angelia.NET.Features.Inbox;
using Angelia.NET.Features.ListChannels;
using Angelia.NET.Features.ListMachines;
using Angelia.NET.Features.ListSessions;
using Angelia.NET.Features.Post;
using Angelia.NET.Features.Read;
using Angelia.NET.Features.Send;
using Angelia.NET.Features.SpawnSession;
using Angelia.NET.Features.StopSession;
using Angelia.NET.Features.Wait;

namespace Angelia.NET.Mcp;

/// <summary>
/// The tool list, written out by hand. Each slice under <c>Features/</c> exposes one
/// <see cref="McpTool"/> and adds one line here, the way the template lists its endpoints:
/// no attribute scan and no reflection, so the list is fixed at compile time and safe for
/// Native AOT.
/// </summary>
public static class McpTools
{
    public static IReadOnlyList<McpTool> All { get; } =
    [
        PostTool.Tool,
        ReadTool.Tool,
        WaitTool.Tool,
        ListChannelsTool.Tool,
        SendTool.Tool,
        InboxTool.Tool,
        AckTool.Tool,
        ListMachinesTool.Tool,
        CheckSessionTool.Tool,
        SpawnSessionTool.Tool,
        ListSessionsTool.Tool,
        StopSessionTool.Tool,
    ];
}
