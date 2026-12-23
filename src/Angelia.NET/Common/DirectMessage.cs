namespace Angelia.NET.Common;

/// <summary>A direct message as <c>inbox</c> returns it.</summary>
/// <param name="Id">Increases with every send on the server, across inboxes.</param>
/// <param name="From">The sender's name, as the sender gave it.</param>
/// <param name="Body">The message text.</param>
/// <param name="At">When it was stored, in UTC.</param>
public sealed record DirectMessage(long Id, string From, string Body, DateTimeOffset At);
