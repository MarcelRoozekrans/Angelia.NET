namespace Angelia.NET.Security;

/// <summary>
/// The OAuth 2.0 Protected Resource Metadata (RFC 9728) that tells an MCP client which
/// authorization server issues tokens for <c>/mcp</c>.
/// </summary>
public sealed record ProtectedResourceMetadata(
    string Resource,
    IReadOnlyList<string> AuthorizationServers,
    IReadOnlyList<string> ScopesSupported,
    IReadOnlyList<string> BearerMethodsSupported)
{
    public static ProtectedResourceMetadata From(OAuthOptions oauth) =>
        new(oauth.Resource, [oauth.Authority], [OAuthOptions.Scope], ["header"]);
}
