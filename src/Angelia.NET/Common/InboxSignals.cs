namespace Angelia.NET.Common;

/// <summary>Wake-ups per inbox: <c>send</c> notifies, <c>inbox</c> with a timeout sleeps.</summary>
public sealed class InboxSignals() : WakeSignals<InboxAddress>(EqualityComparer<InboxAddress>.Default);
