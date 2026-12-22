namespace Angelia.NET.Security;

/// <summary>
/// Keeps a secret given in the path, <c>/mcp/&lt;secret&gt;</c>, out of logs and traces. The route
/// is gone since v0.2, but a client that was not reconfigured keeps sending the secret there.
/// </summary>
public static class SecretRedaction
{
    public const string Placeholder = "/mcp/{secret}";

    private static readonly PathString Mcp = new("/mcp");

    /// <summary>
    /// <c>/mcp/anything</c> becomes <c>/mcp/{secret}</c>, whether or not it is the right secret,
    /// since a near miss can give the secret away too. Any other path is returned as it is.
    /// </summary>
    public static string RedactPath(PathString path) =>
        path.StartsWithSegments(Mcp, StringComparison.Ordinal, out var rest) && rest.HasValue && !string.Equals(rest.Value, "/", StringComparison.Ordinal)
            ? Placeholder
            : path.Value ?? string.Empty;
}
