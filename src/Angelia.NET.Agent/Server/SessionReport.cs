namespace Angelia.NET.Agent.Server;

/// <summary>The state of one session.</summary>
/// <param name="Status">One of the values in <see cref="Sessions.SessionStatus"/>.</param>
/// <param name="Link">The Remote Control link, when it is known.</param>
/// <param name="Error">Why the session failed.</param>
internal sealed record SessionReport(string Status, string? Link = null, string? Error = null);
