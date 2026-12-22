using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Angelia.NET.Security;

/// <summary>
/// Validates OAuth access tokens with ASP.NET Core's JWT bearer handler, which stays free of AOT
/// and trimming warnings. <see cref="AccessGate"/> calls it only for a bearer value that is not
/// the shared secret.
/// </summary>
public static class AccessTokens
{
    public const string Scheme = JwtBearerDefaults.AuthenticationScheme;

    /// <summary>The longest a clock may be off when <c>exp</c> and <c>nbf</c> are checked.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    /// <summary>The soonest the JWKS is fetched again after the last fetch, also for an unknown <c>kid</c>.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);

    /// <summary>Asymmetric algorithms only: <c>none</c> and the HMAC algorithms are refused.</summary>
    public static readonly IReadOnlyList<string> Algorithms =
    [
        SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSha384, SecurityAlgorithms.RsaSha512,
        SecurityAlgorithms.RsaSsaPssSha256, SecurityAlgorithms.RsaSsaPssSha384, SecurityAlgorithms.RsaSsaPssSha512,
        SecurityAlgorithms.EcdsaSha256, SecurityAlgorithms.EcdsaSha384, SecurityAlgorithms.EcdsaSha512,
    ];

    /// <summary>Microsoft.IdentityModel's switch for refreshing the OpenID configuration while the caller waits.</summary>
    public const string BlockingRefreshSwitch = "Switch.Microsoft.IdentityModel.UpdateConfigAsBlocking";

    /// <summary>ASP.NET Core's switch that stops a sole authentication scheme from becoming the default.</summary>
    public const string SuppressAutoDefaultSchemeSwitch = "Microsoft.AspNetCore.Authentication.SuppressAutoDefaultScheme";

    public static IServiceCollection AddAccessTokens(this IServiceCollection services, OAuthOptions oauth)
    {
        // By default Microsoft.IdentityModel refreshes the signing keys in the background, so the
        // request that brings an unknown kid still fails and only the next one passes. Blocking
        // refresh fetches the JWKS before the token is validated again, so the first token signed
        // with a rotated key is accepted. Set before the library first reads its switches.
        AppContext.SetSwitch(BlockingRefreshSwitch, isEnabled: true);

        // With one scheme, ASP.NET Core would make it the default, and the authentication middleware
        // that the host adds by itself would run it on every request, logging a shared secret as a
        // rejected token. AccessGate calls the scheme by name, so no default is needed.
        AppContext.SetSwitch(SuppressAutoDefaultSchemeSwitch, isEnabled: true);

        // Before AddJwtBearer, so it runs before the handler's own post-configure step.
        services.AddSingleton<IPostConfigureOptions<JwtBearerOptions>>(sp =>
            new SigningKeyCache.Installer(oauth, sp.GetService<TimeProvider>() ?? TimeProvider.System));

        services.AddAuthentication().AddJwtBearer(Scheme, options =>
        {
            // The signing keys come from the JWKS that the issuer's OpenID configuration names.
            options.Authority = oauth.Authority;
            options.RequireHttpsMetadata = true;
            options.MapInboundClaims = false;
            options.SaveToken = false;
            options.IncludeErrorDetails = false;

            // A key rotation needs no restart: an unknown kid fetches the JWKS again, at most once a
            // minute, which SigningKeyCache enforces.
            options.RefreshOnIssuerKeyNotFound = true;
            options.RefreshInterval = RefreshInterval;

            options.TokenValidationParameters = ValidationParameters(oauth);

            // A failed validation is logged with its reason only, never with the token.
            options.Events = new JwtBearerEvents
            {
                OnAuthenticationFailed = static context =>
                {
                    var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AccessTokens));
                    var reason = context.Exception.GetType().Name;
                    SecurityLog.TokenRejected(logger, reason);
                    return Task.CompletedTask;
                },
            };
        });

        return services;
    }

    private static TokenValidationParameters ValidationParameters(OAuthOptions oauth) =>
        new()
        {
            ValidateIssuer = true,
            ValidIssuer = oauth.Authority,
            IssuerValidator = (issuer, _, _) => string.Equals(issuer, oauth.Authority, StringComparison.Ordinal)
                ? issuer
                : throw new SecurityTokenInvalidIssuerException("The token's issuer is not the configured authority."),
            ValidateAudience = true,
            ValidAudience = oauth.Resource,
            IgnoreTrailingSlashWhenValidatingAudience = false,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = ClockSkew,
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = Algorithms,
            NameClaimType = "sub",
        };
}
