using System.Text.Json.Serialization.Metadata;

namespace Angelia.NET.Workers;

/// <summary>Describes a worker endpoint in its endpoint metadata; the contract in <c>docs/contract/</c> is generated from it.</summary>
/// <param name="Summary">What the endpoint does.</param>
/// <param name="Request">The JSON it takes.</param>
/// <param name="Response">The JSON it answers with 200, or null when it answers 204.</param>
public sealed record WorkerOperation(string Summary, JsonTypeInfo Request, JsonTypeInfo? Response);
