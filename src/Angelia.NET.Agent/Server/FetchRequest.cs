namespace Angelia.NET.Agent.Server;

/// <summary>Asks for the requests for this machine.</summary>
/// <param name="TimeoutSeconds">How long the server may wait for one.</param>
internal sealed record FetchRequest(int TimeoutSeconds);
