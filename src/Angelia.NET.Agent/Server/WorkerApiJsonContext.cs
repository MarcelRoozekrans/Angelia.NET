using System.Text.Json.Serialization;

namespace Angelia.NET.Agent.Server;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(HeartbeatRequest))]
internal sealed partial class WorkerApiJsonContext : JsonSerializerContext
{
}
