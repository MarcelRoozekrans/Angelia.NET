using System.Security.Cryptography;
using System.Text;

namespace Angelia.NET.Security;

/// <summary>
/// The SHA-256 hash of a credential, so neither its content nor its length leaks through the
/// timing of a comparison, and the credential itself is not kept.
/// </summary>
internal static class CredentialHash
{
    public static byte[] Of(ReadOnlySpan<char> value)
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

    /// <summary>A configured hash, 64 hexadecimal digits, or null when <paramref name="value"/> is anything else.</summary>
    public static byte[]? Parse(string? value) =>
        value?.Length == SHA256.HashSizeInBytes * 2 && value.All(char.IsAsciiHexDigit) ? Convert.FromHexString(value) : null;
}
