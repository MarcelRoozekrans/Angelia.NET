using System.Text.Json;
using System.Text.Json.Serialization;

namespace Angelia.NET.Agent.Configuration;

/// <summary>Reads the config file. A setting that does not exist is an error, so a typing mistake is not ignored.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AgentConfig))]
internal sealed partial class AgentConfigJsonContext : JsonSerializerContext
{
}
