namespace Angelia.NET.Persistence;

/// <summary>
/// The gate for <c>send</c>: an <c>ack</c> up to an id would otherwise hide, for good, a message
/// with a lower id that commits after it.
/// </summary>
public sealed class SendGate : InsertGate;
