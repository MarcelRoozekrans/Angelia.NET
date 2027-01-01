using System.Text.Json.Serialization;

namespace Angelia.NET.Agent.Sessions;

[JsonSerializable(typeof(LaunchFile))]
[JsonSerializable(typeof(ClaudeProcess))]
internal sealed partial class LaunchFileJsonContext : JsonSerializerContext
{
}
