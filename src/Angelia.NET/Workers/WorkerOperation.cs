using System.Text.Json.Serialization.Metadata;

namespace Angelia.NET.Workers;

/// <summary>Describes a worker endpoint in its endpoint metadata; the contract in <c>docs/contract/</c> is generated from it.</summary>
/// <param name="Summary">What the endpoint does.</param>
/// <param name="Request">The JSON it takes.</param>
/// <param name="Limits">What the endpoint accepts beyond the types: a JSON object with JSON Schema keywords per property of the request. Keywords in <c>items</c> and <c>properties</c> are added to what the type gives.</param>
/// <param name="Response">The JSON it answers with 200, or null when it answers 204.</param>
public sealed record WorkerOperation(string Summary, JsonTypeInfo Request, string Limits, JsonTypeInfo? Response);
