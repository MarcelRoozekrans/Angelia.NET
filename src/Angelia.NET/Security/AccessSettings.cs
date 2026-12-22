namespace Angelia.NET.Security;

/// <summary>
/// How a request proves it may use the MCP endpoint: an OAuth access token, the shared secret,
/// or either. The endpoint is a security boundary, so the server refuses to start with neither
/// (fail closed, product-line ADR-231).
/// </summary>
public sealed class AccessSettings
{
    private AccessSettings(SharedSecret? secret, OAuthOptions? oauth)
    {
        Secret = secret;
        OAuth = oauth;
    }

    public SharedSecret? Secret { get; }

    public OAuthOptions? OAuth { get; }

    public static AccessSettings FromConfiguration(IConfiguration configuration)
    {
        var oauth = OAuthOptions.FromConfiguration(configuration);
        var secret = SharedSecret.FromConfiguration(configuration);
        if (oauth is null && secret is null)
        {
            throw new InvalidOperationException(
                "Neither OAuth nor a shared secret is configured, so the server refuses to start. Set " +
                "Angelia__OAuth__Authority, Angelia__OAuth__Resource and Angelia__OAuth__RequiredGroup for OAuth " +
                "access tokens, or Angelia__Secret to a long random value that clients send as " +
                "'Authorization: Bearer <secret>', or both.");
        }

        return new AccessSettings(secret, oauth);
    }
}
