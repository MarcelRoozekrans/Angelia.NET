namespace Angelia.NET.Agent.Sessions;

/// <summary>One thing that must be in order before a session that nobody watches can start.</summary>
/// <param name="Name">One of <see cref="CheckPoints"/>.</param>
/// <param name="Outcome">One of <see cref="CheckOutcome"/>.</param>
/// <param name="Advice">For a failed point what is wrong and what to do. It goes to the hub, so it never holds the path of a folder.</param>
internal sealed record CheckPoint(string Name, string Outcome, string? Advice = null)
{
    public static CheckPoint Ok(string name) => new(name, CheckOutcome.Ok);

    public static CheckPoint Failed(string name, string advice) => new(name, CheckOutcome.Failed, advice);

    public static CheckPoint NotChecked(string name) => new(name, CheckOutcome.NotChecked);
}
