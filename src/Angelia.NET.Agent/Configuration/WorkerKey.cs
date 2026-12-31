namespace Angelia.NET.Agent.Configuration;

/// <summary>The worker key. It is a type of its own so that printing the settings, in a log or an error, never prints the key.</summary>
internal sealed class WorkerKey(string value)
{
    /// <summary>The key itself, only for the <c>Authorization</c> header.</summary>
    public string Reveal() => value;

    public override string ToString() => "(worker key)";
}
