using System.Text.Json.Serialization;
using Angelia.NET.Features.ListChannels;
using Angelia.NET.Features.Post;
using Angelia.NET.Features.Read;
using Angelia.NET.Features.Wait;

namespace Angelia.NET.Common;

/// <summary>
/// Source-generated JSON for every tool result, so serialization needs no reflection under
/// Native AOT. A tool that returns a new type registers it here.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(PostResult))]
[JsonSerializable(typeof(ReadResult))]
[JsonSerializable(typeof(WaitResult))]
[JsonSerializable(typeof(ListChannelsResult))]
internal sealed partial class JsonContext : JsonSerializerContext
{
}
