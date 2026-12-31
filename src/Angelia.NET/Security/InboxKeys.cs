using System.Security.Cryptography;

namespace Angelia.NET.Security;

/// <summary>
/// The inbox keys of the configuration list <c>Angelia:InboxKeys</c>: credentials that can call
/// <c>inbox</c> for one inbox and nothing else. An entry holds the SHA-256 hash of its key, never
/// the key (product-line ADR-230). An inbox can have more than one key, so a key can be replaced
/// without a gap.
/// </summary>
public sealed class InboxKeys
{
    public const string ConfigurationKey = "Angelia:InboxKeys";

    private readonly Entry[] _entries;

    private InboxKeys(Entry[] entries) => _entries = entries;

    public bool IsEmpty => _entries.Length == 0;

    /// <summary>
    /// Reads the keys, and refuses to start when an entry is not complete and valid or a hash is
    /// listed twice (fail closed, product-line ADR-231). An error names the setting and never its
    /// value, which may be a key that was put there by mistake.
    /// </summary>
    public static InboxKeys FromConfiguration(IConfiguration configuration)
    {
        var section = configuration.GetSection(ConfigurationKey);
        if (!string.IsNullOrWhiteSpace(section.Value))
        {
            throw new InvalidOperationException(
                "Angelia__InboxKeys must be a list, such as Angelia__InboxKeys__0__Sha256, so the server refuses to start.");
        }

        var entries = new List<Entry>();
        foreach (var child in section.GetChildren())
        {
            var hash = Hash(child);
            var key = new InboxKey(Required(child, "Subject"), Required(child, "Name"));
            if (entries.Exists(e => e.Hash.AsSpan().SequenceEqual(hash)))
            {
                throw new InvalidOperationException(
                    $"The hash in {Setting(child, "Sha256")} is listed twice in Angelia__InboxKeys, so the server refuses to start.");
            }

            entries.Add(new Entry(hash, key));
        }

        return new InboxKeys([.. entries]);
    }

    /// <summary>
    /// The inbox that <paramref name="candidate"/> is a key for, or null. Compares with every
    /// entry in constant time, so the time taken does not tell which one matched.
    /// </summary>
    public InboxKey? Find(ReadOnlySpan<char> candidate)
    {
        if (IsEmpty)
        {
            return null;
        }

        var hash = CredentialHash.Of(candidate);
        InboxKey? found = null;
        foreach (var entry in _entries)
        {
            if (CryptographicOperations.FixedTimeEquals(hash, entry.Hash))
            {
                found = entry.Key;
            }
        }

        return found;
    }

    /// <summary>True when one of the keys is <paramref name="secret"/> itself.</summary>
    public bool Contains(SharedSecret secret) => Array.Exists(_entries, e => secret.HasHash(e.Hash));

    /// <summary>True when <paramref name="hash"/> is the SHA-256 hash of one of the keys.</summary>
    public bool HasHash(byte[] hash) => Array.Exists(_entries, e => CryptographicOperations.FixedTimeEquals(hash, e.Hash));

    private static byte[] Hash(IConfigurationSection entry) =>
        CredentialHash.Parse(entry["Sha256"])
            ?? throw new InvalidOperationException(
                $"{Setting(entry, "Sha256")} must be the SHA-256 hash of an inbox key, as 64 hexadecimal digits, so the server refuses to start.");

    private static string Required(IConfigurationSection entry, string name)
    {
        var value = entry[name];
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"{Setting(entry, name)} is required for an inbox key, so the server refuses to start.")
            : value;
    }

    private static string Setting(IConfigurationSection entry, string name) => $"Angelia__InboxKeys__{entry.Key}__{name}";

    private readonly record struct Entry(byte[] Hash, InboxKey Key);
}
