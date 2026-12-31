namespace Angelia.NET.Workers;

/// <summary>The states of a session, as the agent reports them and <c>list_sessions</c> shows them.</summary>
public static class SessionStatus
{
    public const string Starting = "starting";
    public const string Running = "running";
    public const string Failed = "failed";
    public const string Stopped = "stopped";

    public static bool IsKnown(string value) => value is Starting or Running or Failed or Stopped;

    /// <summary>Whether a session with this status has, or can still get, a process on its machine.</summary>
    public static bool IsActive(string value) => value is Starting or Running;
}
