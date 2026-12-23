using System.Security.Claims;

namespace Angelia.NET.Mcp;

/// <summary>
/// Who made a tool call. <see cref="ByToken"/> is true when the call came with an OAuth access
/// token, and <see cref="Subject"/> is then its <c>sub</c> claim, or null for a token without one.
/// A call with the shared secret has neither: the secret names nobody.
/// </summary>
public readonly record struct ToolCaller(string? Subject, bool ByToken)
{
    /// <summary>The token subject claim, kept as Keycloak sends it because inbound claims are not mapped.</summary>
    public const string SubjectClaim = "sub";

    /// <summary>
    /// Reads the caller from the request's user. <c>AccessGate</c> sets that user only for a valid
    /// token, so an unauthenticated user means the shared secret.
    /// </summary>
    public static ToolCaller From(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true
            ? new ToolCaller(user.FindFirst(SubjectClaim)?.Value is { Length: > 0 } subject ? subject : null, ByToken: true)
            : default;
}
