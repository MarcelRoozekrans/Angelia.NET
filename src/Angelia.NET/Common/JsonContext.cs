using System.Text.Json.Serialization;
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
using Angelia.NET.Security;

namespace Angelia.NET.Common;

/// <summary>
/// Source-generated JSON for every tool result and the Protected Resource Metadata, so serialization needs no reflection under
/// Native AOT. A tool that returns a new type registers it here.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(PostResult))]
[JsonSerializable(typeof(ReadResult))]
[JsonSerializable(typeof(WaitResult))]
[JsonSerializable(typeof(ListChannelsResult))]
[JsonSerializable(typeof(SendResult))]
[JsonSerializable(typeof(InboxResult))]
[JsonSerializable(typeof(AckResult))]
[JsonSerializable(typeof(ListMachinesResult))]
[JsonSerializable(typeof(CheckSessionResult))]
[JsonSerializable(typeof(SpawnSessionResult))]
[JsonSerializable(typeof(StopSessionResult))]
[JsonSerializable(typeof(ListSessionsResult))]
[JsonSerializable(typeof(ProtectedResourceMetadata))]
internal sealed partial class JsonContext : JsonSerializerContext
{
}
