namespace Angelia.NET.Security;

/// <summary>
/// The OAuth settings that make Angelia.NET a resource server for access tokens from one
/// authorization server, such as a Keycloak realm. None of them is secret.
/// </summary>
public sealed class OAuthOptions
{
    public const string AuthorityKey = "Angelia:OAuth:Authority";
    public const string ResourceKey = "Angelia:OAuth:Resource";
    public const string RequiredGroupKey = "Angelia:OAuth:RequiredGroup";

    /// <summary>The one scope a client asks for; the Protected Resource Metadata lists it.</summary>
    public const string Scope = "angelia";

    /// <summary>The claim that lists the groups of the token's subject, as flat names.</summary>
    public const string GroupsClaim = "groups";

    /// <summary>The RFC 9728 well-known path; the metadata of the resource <c>/mcp</c> is at this path plus <c>/mcp</c>.</summary>
    public const string MetadataPath = "/.well-known/oauth-protected-resource";

    private OAuthOptions(string authority, Uri resource, string requiredGroup)
    {
        Authority = authority;

        // As configured, not normalised: Uri would drop an explicit default port, and the
        // audience check compares strings.
        Resource = resource.OriginalString;
        RequiredGroup = requiredGroup;
        ResourceMetadataPath = string.Equals(resource.AbsolutePath, "/", StringComparison.Ordinal) ? MetadataPath : MetadataPath + resource.AbsolutePath.TrimEnd('/');
        ResourceMetadataUrl = resource.GetLeftPart(UriPartial.Authority) + ResourceMetadataPath;
    }

    /// <summary>The issuer a token must carry, exactly, such as <c>https://&lt;auth host&gt;/realms/&lt;realm&gt;</c>.</summary>
    public string Authority { get; }

    /// <summary>The resource, such as <c>https://&lt;host&gt;/mcp</c>; also the audience a token must carry.</summary>
    public string Resource { get; }

    /// <summary>The group a token's <c>groups</c> claim must contain.</summary>
    public string RequiredGroup { get; }

    /// <summary>The path form of the metadata for <see cref="Resource"/>, such as <c>/.well-known/oauth-protected-resource/mcp</c>.</summary>
    public string ResourceMetadataPath { get; }

    /// <summary>The absolute URL of the metadata, which the 401 challenge points to.</summary>
    public string ResourceMetadataUrl { get; }

    /// <summary>
    /// Reads the settings. Returns null when none of them is set, and refuses to start when only
    /// some are, or when one is not valid (fail closed, product-line ADR-231).
    /// </summary>
    public static OAuthOptions? FromConfiguration(IConfiguration configuration)
    {
        var authority = configuration[AuthorityKey];
        var resource = configuration[ResourceKey];
        var group = configuration[RequiredGroupKey];
        var set = new[] { authority, resource, group }.Count(v => !string.IsNullOrWhiteSpace(v));
        if (set == 0)
        {
            return null;
        }

        if (set < 3)
        {
            throw new InvalidOperationException(
                "The OAuth settings are only partly configured, so the server refuses to start. Set all of " +
                "Angelia__OAuth__Authority, Angelia__OAuth__Resource and Angelia__OAuth__RequiredGroup, or none of them.");
        }

        return new OAuthOptions(
            HttpsUri(authority!, "Angelia__OAuth__Authority").OriginalString,
            HttpsUri(resource!, "Angelia__OAuth__Resource"),
            group!.Trim());
    }

    private static Uri HttpsUri(string value, string name)
    {
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException(
                $"{name} must be an absolute https URL without a query or fragment, so the server refuses to start.");
        }

        return uri;
    }
}
