using System.Text.Json.Serialization;

namespace Angelia.NET.Agent.Sessions;

[JsonSerializable(typeof(LaunchFile))]
internal sealed partial class LaunchFileJsonContext : JsonSerializerContext
{
}
