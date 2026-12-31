namespace Angelia.NET.Security;

/// <summary>
/// The OAuth clients of <c>Angelia:Spawn:AllowedClients</c>: only a call with an access token that
/// one of them asked for may use the tools for sessions on machines. Every session signs in as the
/// same person, so the client is what tells a chat of that person from a session on a machine, which
/// must not start others by itself. Without the setting nobody may.
/// </summary>
public sealed class SpawnClients
{
    public const string ConfigurationKey = "Angelia:Spawn:AllowedClients";

    private readonly string[] _clients;

    private SpawnClients(string[] clients) => _clients = clients;

    /// <summary>Reads the list, and refuses to start when it is a single value or has a blank entry, since neither can be meant.</summary>
    public static SpawnClients FromConfiguration(IConfiguration configuration)
    {
        var section = configuration.GetSection(ConfigurationKey);
        if (!string.IsNullOrWhiteSpace(section.Value))
        {
            throw new InvalidOperationException(
                "Angelia__Spawn__AllowedClients must be a list, such as Angelia__Spawn__AllowedClients__0, so the server refuses to start.");
        }

        var clients = new List<string>();
        foreach (var child in section.GetChildren())
        {
            clients.Add(string.IsNullOrWhiteSpace(child.Value)
                ? throw new InvalidOperationException(
                    $"Angelia__Spawn__AllowedClients__{child.Key} must be the id of an OAuth client, so the server refuses to start.")
                : child.Value.Trim());
        }

        return new SpawnClients([.. clients]);
    }

    public bool Allows(string? client) => client is not null && _clients.Contains(client, StringComparer.Ordinal);
}
