using System.Text.Json.Serialization;
using Angelia.NET.Features.AnswerCheck;
using Angelia.NET.Features.FetchRequests;
using Angelia.NET.Features.Heartbeat;
using Angelia.NET.Features.ReportSession;
using Angelia.NET.Workers;

namespace Angelia.NET.Common;

/// <summary>
/// Source-generated JSON for the worker endpoints. Unlike the tool results in <see cref="JsonContext"/> these are read
/// from a request too, so a missing or null property is an error and not a null in a type that does not allow it.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(HeartbeatRequest))]
[JsonSerializable(typeof(HeartbeatResult))]
[JsonSerializable(typeof(FetchRequest))]
[JsonSerializable(typeof(FetchResult))]
[JsonSerializable(typeof(SessionReport))]
[JsonSerializable(typeof(CheckReport))]
[JsonSerializable(typeof(WorkerError))]
internal sealed partial class WorkerJsonContext : JsonSerializerContext
{
}
