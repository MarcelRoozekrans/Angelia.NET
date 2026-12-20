using System.Security.Cryptography;
using System.Text;

namespace Angelia.NET.Security;

/// <summary>
/// The one shared secret that guards the MCP endpoint. It comes from configuration,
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
    /// Reads the secret. The endpoint is a security boundary, so without a secret the server
    /// does not start (fail closed, product-line ADR-231).
    /// </summary>
    public static SharedSecret FromConfiguration(IConfiguration configuration)
    {
        var secret = configuration[ConfigurationKey];
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException(
                "No shared secret is configured, so the server refuses to start. Set the environment variable " +
                "Angelia__Secret to a long random value; MCP clients send it as 'Authorization: Bearer <secret>' " +
                "or call /mcp/<secret>.");
        }

        return new SharedSecret(Hash(secret));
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
