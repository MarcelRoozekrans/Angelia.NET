using System.Text.Json.Serialization;

namespace Angelia.NET.Agent.Server;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(HeartbeatRequest))]
[JsonSerializable(typeof(HeartbeatResponse))]
[JsonSerializable(typeof(FetchRequest))]
[JsonSerializable(typeof(FetchResponse))]
[JsonSerializable(typeof(SessionReport))]
[JsonSerializable(typeof(CheckReport))]
internal sealed partial class WorkerApiJsonContext : JsonSerializerContext
{
}
