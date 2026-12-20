namespace Angelia.NET.Common;

/// <summary>A message as the tools return it.</summary>
/// <param name="Id">Increases with every post on the server, across channels.</param>
/// <param name="Channel">The channel it was posted to.</param>
/// <param name="From">The sender's name, as the poster gave it.</param>
/// <param name="Body">The message text.</param>
/// <param name="At">When it was stored, in UTC.</param>
public sealed record Message(long Id, string Channel, string From, string Body, DateTimeOffset At);
