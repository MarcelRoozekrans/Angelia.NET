namespace Angelia.NET.Workers;

/// <param name="Status">One of <see cref="SessionStatus"/>.</param>
/// <param name="Error">Why it failed, or null.</param>
public sealed record SessionState(string Status, string? Error);
