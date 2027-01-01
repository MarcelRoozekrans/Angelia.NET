namespace Angelia.NET.Agent.Sessions;

/// <summary>The states of a session, as the server knows them.</summary>
internal static class SessionStatus
{
    public const string Starting = "starting";
    public const string Running = "running";
    public const string Failed = "failed";
    public const string Stopped = "stopped";
}
