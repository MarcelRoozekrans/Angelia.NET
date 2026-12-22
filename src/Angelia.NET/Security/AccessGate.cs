using Microsoft.AspNetCore.Authentication;
using Microsoft.Net.Http.Headers;

namespace Angelia.NET.Security;

/// <summary>
/// Lets a request through only with valid credentials, in one of these forms:
/// <list type="bullet">
///   <item><description><c>Authorization: Bearer &lt;value&gt;</c>: a value that matches the shared secret is accepted,
///   compared in constant time; any other value is validated as an OAuth access token by
///   <see cref="AccessTokens"/>, and must also carry the required group;</description></item>
///   <item><description><c>/mcp/&lt;secret&gt;</c>, for clients that cannot send headers, such as a claude.ai custom
///   connector without OAuth. The gate then rewrites the path to <c>/mcp</c>, so routing, the
///   endpoint and everything after it never see the secret.</description></item>
/// </list>
/// The health checks <c>/healthz</c> and <c>/readyz</c> and, with OAuth, the Protected Resource
/// Metadata are open. Every other request without valid credentials gets 401, with a challenge
/// that points to the metadata when OAuth is configured; a valid token without the required
/// group gets 403. A secret in the path that does not match gets 401 even with a correct header.
/// </summary>
public static class AccessGate
{
    private const string BearerScheme = "Bearer ";

    private static readonly PathString Mcp = new("/mcp");
    private static readonly PathString Live = new("/healthz");
    private static readonly PathString Ready = new("/readyz");

    public static IApplicationBuilder UseAccessGate(this IApplicationBuilder app, AccessSettings access)
    {
        var challenge = access.OAuth is { } oauth ? new Challenge(oauth) : null;
        var logger = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AccessGate));
        return app.Use(next => context => CheckAsync(context, next, access, challenge, logger));
    }

    private static async Task CheckAsync(HttpContext context, RequestDelegate next, AccessSettings access, Challenge? challenge, ILogger logger)
    {
        var request = context.Request;
        if (IsOpen(request.Path, access.OAuth))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        if (request.Path.StartsWithSegments(Mcp, StringComparison.Ordinal, out var rest) && rest.HasValue && !string.Equals(rest.Value, "/", StringComparison.Ordinal))
        {
            if (!MatchesPathSecret(request, rest.Value, access.Secret))
            {
                Refuse(context, StatusCodes.Status401Unauthorized, challenge?.Missing);
                return;
            }

            await next(context).ConfigureAwait(false);
            return;
        }

        var bearer = Bearer(request);
        if (bearer.IsEmpty)
        {
            Refuse(context, StatusCodes.Status401Unauthorized, challenge?.Missing);
            return;
        }

        if (access.Secret?.Matches(bearer) == true)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        if (access.OAuth is null || challenge is null)
        {
            Refuse(context, StatusCodes.Status401Unauthorized, null);
            return;
        }

        await context.RequestServices.GetRequiredService<SigningKeys>()
            .EnsureAsync(SigningKeys.KidOf(bearer), context.RequestAborted).ConfigureAwait(false);
        var result = await context.AuthenticateAsync(AccessTokens.Scheme).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            Refuse(context, StatusCodes.Status401Unauthorized, challenge.InvalidToken);
            return;
        }

        if (!result.Principal.HasClaim(OAuthOptions.GroupsClaim, access.OAuth.RequiredGroup))
        {
            SecurityLog.GroupMissing(logger);
            Refuse(context, StatusCodes.Status403Forbidden, challenge.InsufficientScope);
            return;
        }

        context.User = result.Principal;
        await next(context).ConfigureAwait(false);
    }

    private static bool IsOpen(PathString path, OAuthOptions? oauth) =>
        path.Equals(Live, StringComparison.Ordinal)
        || path.Equals(Ready, StringComparison.Ordinal)
        || (oauth is not null
            && (path.Equals(OAuthOptions.MetadataPath, StringComparison.Ordinal)
                || path.Equals(oauth.ResourceMetadataPath, StringComparison.Ordinal)));

    /// <summary><c>/mcp/&lt;secret&gt;[/...]</c>: the first segment after <c>/mcp</c> is the secret.</summary>
    private static bool MatchesPathSecret(HttpRequest request, string rest, SharedSecret? secret)
    {
        var value = rest.AsSpan(1);
        var end = value.IndexOf('/');
        var candidate = end < 0 ? value : value[..end];
        if (secret?.Matches(candidate) != true)
        {
            return false;
        }

        request.Path = end < 0 ? Mcp : Mcp.Add(new PathString(value[end..].ToString()));
        return true;
    }

    /// <summary>The value of the one <c>Authorization: Bearer</c> header, or empty.</summary>
    private static ReadOnlySpan<char> Bearer(HttpRequest request)
    {
        var header = request.Headers[HeaderNames.Authorization];
        if (header.Count != 1)
        {
            return default;
        }

        var value = header[0].AsSpan();
        return value.StartsWith(BearerScheme, StringComparison.OrdinalIgnoreCase)
            ? value[BearerScheme.Length..]
            : default;
    }

    private static void Refuse(HttpContext context, int status, string? challenge)
    {
        context.Response.StatusCode = status;
        context.Response.Headers[HeaderNames.WWWAuthenticate] = challenge ?? "Bearer";
    }

    /// <summary>The <c>WWW-Authenticate</c> values of RFC 6750 and RFC 9728, built once.</summary>
    private sealed class Challenge
    {
        public Challenge(OAuthOptions oauth)
        {
            var parameters = $"resource_metadata=\"{oauth.ResourceMetadataUrl}\", scope=\"{OAuthOptions.Scope}\"";
            Missing = "Bearer " + parameters;
            InvalidToken = "Bearer error=\"invalid_token\", " + parameters;
            InsufficientScope = "Bearer error=\"insufficient_scope\", " + parameters;
        }

        public string Missing { get; }

        public string InvalidToken { get; }

        public string InsufficientScope { get; }
    }
}
