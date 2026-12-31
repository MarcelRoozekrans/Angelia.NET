namespace Angelia.NET.Security;

/// <summary>
/// How a request proves it may use the MCP endpoint: an OAuth access token, the shared secret,
/// or either, and next to those a key that can only read one inbox. The endpoint is a security
/// boundary, so the server refuses to start with neither OAuth nor the secret, also when inbox
/// keys are configured: a key can only read, so nobody could send or acknowledge (fail closed,
/// product-line ADR-231).
/// </summary>
public sealed class AccessSettings
{
    private AccessSettings(SharedSecret? secret, OAuthOptions? oauth, InboxKeys inboxKeys)
    {
        Secret = secret;
        OAuth = oauth;
        InboxKeys = inboxKeys;
    }

    public SharedSecret? Secret { get; }

    public OAuthOptions? OAuth { get; }

    public InboxKeys InboxKeys { get; }

    public static AccessSettings FromConfiguration(IConfiguration configuration)
    {
        var oauth = OAuthOptions.FromConfiguration(configuration);
        var secret = SharedSecret.FromConfiguration(configuration);
        var inboxKeys = InboxKeys.FromConfiguration(configuration);
        if (oauth is null && secret is null)
        {
            throw new InvalidOperationException(
                "Neither OAuth nor a shared secret is configured, so the server refuses to start. Set " +
                "Angelia__OAuth__Authority, Angelia__OAuth__Resource and Angelia__OAuth__RequiredGroup for OAuth " +
                "access tokens, or Angelia__Secret to a long random value that clients send as " +
                "'Authorization: Bearer <secret>', or both. " +
                "Inbox keys do not count: a key can only read its inbox.");
        }

        // The secret is checked first, so such a key would get all of the secret's rights.
        if (secret is not null && inboxKeys.Contains(secret))
        {
            throw new InvalidOperationException(
                "An entry of Angelia__InboxKeys holds the hash of the shared secret, so the server refuses to start. " +
                "Generate a separate value for each inbox key.");
        }

        return new AccessSettings(secret, oauth, inboxKeys);
    }
}
