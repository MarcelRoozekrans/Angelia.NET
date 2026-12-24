namespace Angelia.NET.Common;

/// <summary>
/// One inbox: the token subject it belongs to, or null for the secret scope, and its name, a free
/// label such as <c>claude-code-session</c>. Both compare ordinally.
/// </summary>
public readonly record struct InboxAddress(string? Subject, string Name);
