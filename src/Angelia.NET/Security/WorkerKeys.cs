using System.Security.Cryptography;

namespace Angelia.NET.Security;

/// <summary>
/// The worker keys of the configuration list <c>Angelia:Workers</c>: one per machine, with which the
/// agent on that machine reports and fetches its requests, and nothing else. An entry holds the
/// machine's name and the SHA-256 hash of its key, never the key (product-line ADR-230).
/// </summary>
public sealed class WorkerKeys
{
    public const string ConfigurationKey = "Angelia:Workers";

    private readonly Entry[] _entries;

    private WorkerKeys(Entry[] entries)
    {
        _entries = entries;
        Machines = [.. entries.Select(e => e.Machine)];
    }

    /// <summary>The names of the machines, in the order of the configuration.</summary>
    public IReadOnlyList<string> Machines { get; }

    /// <summary>
    /// Reads the keys, and refuses to start when an entry is not complete and valid, or a machine or
    /// a hash is listed twice (fail closed, product-line ADR-231). An error names the setting and
    /// never its value, which may be a key that was put there by mistake.
    /// </summary>
    public static WorkerKeys FromConfiguration(IConfiguration configuration)
    {
        var section = configuration.GetSection(ConfigurationKey);
        if (!string.IsNullOrWhiteSpace(section.Value))
        {
            throw new InvalidOperationException(
                "Angelia__Workers must be a list, such as Angelia__Workers__0__Name, so the server refuses to start.");
        }

        var entries = new List<Entry>();
        foreach (var child in section.GetChildren())
        {
            var machine = Machine(child);
            var hash = CredentialHash.Parse(child["Sha256"])
                ?? throw new InvalidOperationException(
                    $"{Setting(child, "Sha256")} must be the SHA-256 hash of a worker key, as 64 hexadecimal digits, so the server refuses to start.");

            // Machine names are part of a URL path and of what a hub types, so a difference in case only is no difference.
            if (entries.Exists(e => string.Equals(e.Machine, machine, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    $"The machine in {Setting(child, "Name")} is listed twice in Angelia__Workers, so the server refuses to start.");
            }

            if (entries.Exists(e => e.Hash.AsSpan().SequenceEqual(hash)))
            {
                throw new InvalidOperationException(
                    $"The hash in {Setting(child, "Sha256")} is listed twice in Angelia__Workers, so the server refuses to start.");
            }

            entries.Add(new Entry(hash, machine));
        }

        return new WorkerKeys([.. entries]);
    }

    /// <summary>
    /// The machine that <paramref name="candidate"/> is the key of, or null. Compares with every
    /// entry in constant time, so the time taken does not tell which one matched.
    /// </summary>
    public string? Find(ReadOnlySpan<char> candidate)
    {
        if (_entries.Length == 0)
        {
            return null;
        }

        var hash = CredentialHash.Of(candidate);
        string? found = null;
        foreach (var entry in _entries)
        {
            if (CryptographicOperations.FixedTimeEquals(hash, entry.Hash))
            {
                found = entry.Machine;
            }
        }

        return found;
    }

    /// <summary>True when one of the keys is <paramref name="secret"/> itself.</summary>
    public bool Contains(SharedSecret secret) => Array.Exists(_entries, e => secret.HasHash(e.Hash));

    /// <summary>True when one of the keys is also one of <paramref name="inboxKeys"/>.</summary>
    public bool ContainsAny(InboxKeys inboxKeys) => Array.Exists(_entries, e => inboxKeys.HasHash(e.Hash));

    private static string Machine(IConfigurationSection entry)
    {
        var name = entry["Name"];
        return name is not null && WorkerNames.IsValid(name)
            ? name
            : throw new InvalidOperationException(
                $"{Setting(entry, "Name")} must be the name of a machine: {WorkerNames.Rule}. The server refuses to start.");
    }

    private static string Setting(IConfigurationSection entry, string name) => $"Angelia__Workers__{entry.Key}__{name}";

    private readonly record struct Entry(byte[] Hash, string Machine);
}
