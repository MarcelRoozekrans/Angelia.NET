namespace Angelia.NET.Persistence;

/// <summary>
/// The gate for <c>post</c>: a <c>read</c> or <c>wait</c> past <c>after_id</c> would otherwise
/// skip a message that commits late.
/// </summary>
public sealed class PostGate : InsertGate;
