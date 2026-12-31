namespace Angelia.NET.Workers;

/// <summary>An expected failure of a worker request.</summary>
/// <param name="Message">What was wrong, for the agent's log.</param>
/// <param name="Status">The HTTP status it is answered with.</param>
public sealed record WorkerFailure(string Message, int Status = StatusCodes.Status400BadRequest);
