namespace Angelia.NET.Security;

/// <summary>
/// How a request proves it may use the MCP endpoint: an OAuth access token, the shared secret,
/// or either, and next to those a key that can only read one inbox. A worker key opens only the
/// endpoints for the agents, and <see cref="SpawnClients"/> says whose tokens may use the tools for
/// sessions on machines. The endpoint is a security
/// boundary, so the server refuses to start with neither OAuth nor the secret, also when inbox or
/// worker keys are configured: an inbox key can only read, so nobody could send or acknowledge (fail closed,
/// product-line ADR-231).
/// </summary>
public sealed class AccessSettings
{
    private AccessSettings(SharedSecret? secret, OAuthOptions? oauth, InboxKeys inboxKeys, WorkerKeys workerKeys, SpawnClients spawnClients)
    {
        Secret = secret;
        OAuth = oauth;
        InboxKeys = inboxKeys;
        WorkerKeys = workerKeys;
        SpawnClients = spawnClients;
    }

    public SharedSecret? Secret { get; }

    public OAuthOptions? OAuth { get; }

    public InboxKeys InboxKeys { get; }

    public WorkerKeys WorkerKeys { get; }

    public SpawnClients SpawnClients { get; }

    public static AccessSettings FromConfiguration(IConfiguration configuration)
    {
        var oauth = OAuthOptions.FromConfiguration(configuration);
        var secret = SharedSecret.FromConfiguration(configuration);
        var inboxKeys = InboxKeys.FromConfiguration(configuration);
        var workerKeys = WorkerKeys.FromConfiguration(configuration);
        var spawnClients = SpawnClients.FromConfiguration(configuration);
        if (oauth is null && secret is null)
        {
            throw new InvalidOperationException(
                "Neither OAuth nor a shared secret is configured, so the server refuses to start. Set " +
                "Angelia__OAuth__Authority, Angelia__OAuth__Resource and Angelia__OAuth__RequiredGroup for OAuth " +
                "access tokens, or Angelia__Secret to a long random value that clients send as " +
                "'Authorization: Bearer <secret>', or both. " +
                "Inbox keys and worker keys do not count: they cannot send or post.");
        }

        // The secret is checked first, so such a key would get all of the secret's rights.
        if (secret is not null && inboxKeys.Contains(secret))
        {
            throw new InvalidOperationException(
                "An entry of Angelia__InboxKeys holds the hash of the shared secret, so the server refuses to start. " +
                "Generate a separate value for each inbox key.");
        }

        // A value has one kind of rights. The checks run in a fixed order, so without this the first would win silently.
        if ((secret is not null && workerKeys.Contains(secret)) || workerKeys.ContainsAny(inboxKeys))
        {
            throw new InvalidOperationException(
                "An entry of Angelia__Workers holds the hash of the shared secret or of an inbox key, so the server refuses to " +
                "start. Generate a separate value for each worker key.");
        }

        return new AccessSettings(secret, oauth, inboxKeys, workerKeys, spawnClients);
    }
}
