namespace Angelia.NET.Workers;

/// <summary>One thing that an agent looked at.</summary>
/// <param name="Name">What it is, such as <c>folder_trust</c> or <c>tool:github</c>.</param>
/// <param name="Outcome"><c>ok</c>, <c>failed</c> or <c>not_checked</c>.</param>
/// <param name="Advice">For a failed point what is wrong and what to do on the machine.</param>
public sealed record CheckPoint(string Name, string Outcome, string? Advice = null)
{
    public const string Ok = "ok";

    public const string Failed = "failed";

    /// <summary>It needs something that failed itself.</summary>
    public const string NotChecked = "not_checked";

    public const int MaxNameLength = 80;

    public const int MaxAdviceLength = 2000;

    public bool IsValid() =>
        Name.Length is > 0 and <= MaxNameLength
        && (Outcome is Ok or Failed or NotChecked)
        && !(Advice?.Length > MaxAdviceLength);
}
