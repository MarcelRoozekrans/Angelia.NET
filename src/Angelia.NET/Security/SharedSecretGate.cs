using Microsoft.Net.Http.Headers;

namespace Angelia.NET.Security;

/// <summary>
/// Lets a request through only with the shared secret, in one of two forms:
/// <list type="bullet">
///   <item><description><c>Authorization: Bearer &lt;secret&gt;</c> on <c>/mcp</c>, for clients that can send headers;</description></item>
///   <item><description><c>/mcp/&lt;secret&gt;</c>, for clients that cannot, such as a claude.ai custom connector.
///   The gate then rewrites the path to <c>/mcp</c>, so routing, the endpoint and everything
///   after it never see the secret.</description></item>
/// </list>
/// Every other request gets 401, apart from the health checks <c>/healthz</c> and <c>/readyz</c>,
/// which return only the status. A secret in the
/// path that does not match gets 401 even with a correct header.
/// </summary>
public static class SharedSecretGate
{
    private static readonly PathString Mcp = new("/mcp");
    private static readonly PathString Live = new("/healthz");
    private static readonly PathString Ready = new("/readyz");

    public static IApplicationBuilder UseSharedSecret(this IApplicationBuilder app, SharedSecret secret) =>
        app.Use(next => context => Check(context, secret) ? next(context) : Refuse(context));

    private static bool Check(HttpContext context, SharedSecret secret)
    {
        var request = context.Request;
        if (request.Path.Equals(Live, StringComparison.Ordinal) || request.Path.Equals(Ready, StringComparison.Ordinal))
        {
            return true;
        }

        if (!request.Path.StartsWithSegments(Mcp, StringComparison.Ordinal, out var rest) || !rest.HasValue || string.Equals(rest.Value, "/", StringComparison.Ordinal))
        {
            return HasBearer(request, secret);
        }

        // /mcp/<secret>[/...]: the first segment after /mcp is the secret.
        var value = rest.Value.AsSpan(1);
        var end = value.IndexOf('/');
        var candidate = end < 0 ? value : value[..end];
        if (!secret.Matches(candidate))
        {
            return false;
        }

        request.Path = end < 0 ? Mcp : Mcp.Add(new PathString(value[end..].ToString()));
        return true;
    }

    private static bool HasBearer(HttpRequest request, SharedSecret secret)
    {
        var header = request.Headers[HeaderNames.Authorization];
        if (header.Count != 1)
        {
            return false;
        }

        var value = header[0].AsSpan();
        const string scheme = "Bearer ";
        return value.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)
            && secret.Matches(value[scheme.Length..]);
    }

    private static Task Refuse(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers[HeaderNames.WWWAuthenticate] = "Bearer";
        return Task.CompletedTask;
    }
}
