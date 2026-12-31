namespace Angelia.NET.Workers;

/// <param name="Status">One of <see cref="SessionStatus"/>.</param>
/// <param name="Error">Why it failed, or null.</param>
/// <param name="Unreported">Whether the server gave up on it because the agent said nothing. It may run all the same.</param>
public sealed record SessionState(string Status, string? Error, bool Unreported)
{
    /// <summary>Whether it is certain that the session has no process any more.</summary>
    public bool HasEnded => !SessionStatus.IsActive(Status) && !Unreported;
}
