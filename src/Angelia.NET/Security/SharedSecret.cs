using System.Security.Cryptography;
using System.Text;

namespace Angelia.NET.Security;

/// <summary>
/// The shared secret that guards the MCP endpoint next to OAuth access tokens. It comes from configuration,
/// <c>Angelia:Secret</c>, which the environment variable <c>Angelia__Secret</c> sets, never from
/// the database or a file in the repository (product-line ADR-230). Only its SHA-256 hash is
/// kept, and every comparison hashes the candidate and compares the two hashes in constant time,
/// so neither the content nor the length of the secret leaks through timing.
/// </summary>
public sealed class SharedSecret
{
    public const string ConfigurationKey = "Angelia:Secret";

    private readonly byte[] _hash;

    private SharedSecret(byte[] hash) => _hash = hash;

    /// <summary>
    /// Reads the secret, or returns null when none is configured. The secret is optional next to
    /// OAuth; <see cref="AccessSettings"/> refuses to start when neither is configured.
    /// </summary>
    public static SharedSecret? FromConfiguration(IConfiguration configuration)
    {
        var secret = configuration[ConfigurationKey];
        return string.IsNullOrWhiteSpace(secret) ? null : new SharedSecret(Hash(secret));
    }

    /// <summary>True when <paramref name="candidate"/> is the secret, compared in constant time.</summary>
    public bool Matches(ReadOnlySpan<char> candidate) =>
        CryptographicOperations.FixedTimeEquals(Hash(candidate), _hash);

    private static byte[] Hash(ReadOnlySpan<char> value)
    {
        var bytes = new byte[Encoding.UTF8.GetMaxByteCount(value.Length)];
        try
        {
            var count = Encoding.UTF8.GetBytes(value, bytes);
            return SHA256.HashData(bytes.AsSpan(0, count));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}
