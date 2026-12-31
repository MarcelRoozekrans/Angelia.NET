namespace Angelia.NET.Workers;

/// <summary>What a worker endpoint answers when it refuses a request.</summary>
public sealed record WorkerError(string Error);
