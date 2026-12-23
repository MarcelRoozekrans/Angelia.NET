namespace Angelia.NET.Common;

/// <summary>Wake-ups per channel: <c>post</c> notifies, <c>wait</c> sleeps.</summary>
public sealed class ChannelSignals() : WakeSignals<string>(StringComparer.Ordinal);
