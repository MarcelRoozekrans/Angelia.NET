namespace Angelia.NET.Agent.Server;

/// <summary>A session that the server takes for running.</summary>
/// <param name="Id">The id of the session.</param>
/// <param name="ResultAgeSeconds">How long ago it posted its last result, or null when it posted none.</param>
internal sealed record RunningSession(string Id, long? ResultAgeSeconds);
