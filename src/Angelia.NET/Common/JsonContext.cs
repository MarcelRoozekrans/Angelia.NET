using System.Text.Json.Serialization;
using Angelia.NET.Features.Post;
using Angelia.NET.Features.Read;

namespace Angelia.NET.Common;

/// <summary>
/// Source-generated JSON for every tool result, so serialization needs no reflection under
/// Native AOT. A tool that returns a new type registers it here.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(PostResult))]
[JsonSerializable(typeof(ReadResult))]
internal sealed partial class JsonContext : JsonSerializerContext
{
}
