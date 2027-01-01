namespace Angelia.NET.Agent.Sessions;

/// <summary>What became of a <see cref="CheckPoint"/>.</summary>
internal static class CheckOutcome
{
    public const string Ok = "ok";

    /// <summary>It is not in order, or that could not be determined.</summary>
    public const string Failed = "failed";

    /// <summary>It needs something that failed itself, so it was not looked at.</summary>
    public const string NotChecked = "not_checked";
}
