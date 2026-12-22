using System.Security.Claims;

namespace Angelia.NET.Mcp;

/// <summary>
/// Who made a tool call. <see cref="Subject"/> is the <c>sub</c> claim of the OAuth access token
/// the call came with, or null when it came with the shared secret, which names nobody.
/// </summary>
public readonly record struct ToolCaller(string? Subject)
{
    /// <summary>The token subject claim, kept as Keycloak sends it because inbound claims are not mapped.</summary>
    public const string SubjectClaim = "sub";

    /// <summary>
    /// Reads the caller from the request's user. <c>AccessGate</c> sets that user only for a valid
    /// token, so an unauthenticated user means the shared secret.
    /// </summary>
    public static ToolCaller From(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true && user.FindFirst(SubjectClaim)?.Value is { Length: > 0 } subject
            ? new ToolCaller(subject)
            : default;
}
