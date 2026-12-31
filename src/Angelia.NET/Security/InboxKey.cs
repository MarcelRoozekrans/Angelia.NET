namespace Angelia.NET.Security;

/// <summary>The one inbox a configured key can read: the inbox <paramref name="Name"/> of the subject <paramref name="Subject"/>.</summary>
public sealed record InboxKey(string Subject, string Name);
