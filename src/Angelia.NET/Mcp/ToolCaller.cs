using System.Security.Claims;
using Angelia.NET.Security;

namespace Angelia.NET.Mcp;

/// <summary>
/// Who made a tool call. <see cref="ByToken"/> is true when the call came with an OAuth access
/// token, and <see cref="Subject"/> is then its <c>sub</c> claim, or null for a token without one.
/// <see cref="InboxKey"/> is set when the call came with an inbox key, which can only read that
/// inbox; <see cref="Subject"/> is then the key's subject.
/// <see cref="Client"/> is the OAuth client that asked for the token, its <c>azp</c> claim.
/// A call with the shared secret has none of these: the secret names nobody.
/// </summary>
public readonly record struct ToolCaller(string? Subject, bool ByToken, InboxKey? InboxKey = null, string? Client = null)
{
    /// <summary>The token subject claim, kept as Keycloak sends it because inbound claims are not mapped.</summary>
    public const string SubjectClaim = "sub";

    /// <summary>The subject, for a tool with <see cref="McpTool.SpawnClientsOnly"/>: such a tool is only called for a token with one.</summary>
    public string RequiredSubject => Subject ?? throw new InvalidOperationException("The caller has no subject.");

    /// <summary>The claim with the client a token was issued to.</summary>
    public const string ClientClaim = "azp";

    /// <summary>
    /// Reads the caller from the request's user. <c>AccessGate</c> sets that user only for a valid
    /// token or an inbox key, so an unauthenticated user means the shared secret. A worker key does not
    /// get this far; should it ever, it is no caller of a tool.
    /// </summary>
    public static ToolCaller From(ClaimsPrincipal? user)
    {
        if (user?.Identity is InboxKeyIdentity { Key: var key })
        {
            return new ToolCaller(key.Subject, ByToken: false, key);
        }

        if (user?.Identity is WorkerKeyIdentity)
        {
            throw new InvalidOperationException("A worker key cannot call a tool.");
        }

        return user?.Identity?.IsAuthenticated == true
            ? new ToolCaller(user.FindFirst(SubjectClaim)?.Value is { Length: > 0 } subject ? subject : null, ByToken: true, Client: ClientOf(user))
            : default;
    }

    /// <summary>The one client a token names. A token that names more than one is of none in particular.</summary>
    private static string? ClientOf(ClaimsPrincipal user) =>
        user.FindAll(ClientClaim).Take(2).ToArray() is [{ Value: { Length: > 0 } client }] ? client : null;
}
