using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace Angelia.NET.Security;

/// <summary>
/// Validates OAuth access tokens with ASP.NET Core's JWT bearer handler, which stays free of AOT
/// and trimming warnings. <see cref="AccessGate"/> calls it only for a bearer value that is
/// neither the shared secret nor an inbox key.
/// </summary>
public static class AccessTokens
{
    public const string Scheme = JwtBearerDefaults.AuthenticationScheme;

    /// <summary>The longest a clock may be off when <c>exp</c> and <c>nbf</c> are checked.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    /// <summary>The soonest the keys are fetched again after the last attempt, failed or not, also for an unknown <c>kid</c>.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);

    /// <summary>Asymmetric algorithms only: <c>none</c> and the HMAC algorithms are refused.</summary>
    public static readonly IReadOnlyList<string> Algorithms =
    [
        SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSha384, SecurityAlgorithms.RsaSha512,
        SecurityAlgorithms.RsaSsaPssSha256, SecurityAlgorithms.RsaSsaPssSha384, SecurityAlgorithms.RsaSsaPssSha512,
        SecurityAlgorithms.EcdsaSha256, SecurityAlgorithms.EcdsaSha384, SecurityAlgorithms.EcdsaSha512,
    ];

    /// <summary>ASP.NET Core's switch that stops a sole authentication scheme from becoming the default.</summary>
    public const string SuppressAutoDefaultSchemeSwitch = "Microsoft.AspNetCore.Authentication.SuppressAutoDefaultScheme";

    public static IServiceCollection AddAccessTokens(this IServiceCollection services, OAuthOptions oauth)
    {
        // With one scheme, ASP.NET Core would make it the default, and the authentication middleware
        // that the host adds by itself would run it on every request, logging a shared secret as a
        // rejected token. AccessGate calls the scheme by name, so no default is needed.
        AppContext.SetSwitch(SuppressAutoDefaultSchemeSwitch, isEnabled: true);

        services.AddHttpClient(SigningKeys.HttpClientName);
        services.AddSingleton(sp => new SigningKeys(
            oauth,
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetService<TimeProvider>() ?? TimeProvider.System,
            sp.GetRequiredService<ILogger<SigningKeys>>()));

        services.AddAuthentication().AddJwtBearer(Scheme, _ => { });

        // No Authority and no metadata address: the handler builds no configuration manager of its
        // own. SigningKeys owns fetching and caching the keys, and AccessGate makes sure they are
        // current before the handler validates.
        services.AddOptions<JwtBearerOptions>(Scheme).Configure<SigningKeys>((options, keys) =>
        {
            options.MapInboundClaims = false;
            options.SaveToken = false;
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = ValidationParameters(oauth, keys);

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

    private static TokenValidationParameters ValidationParameters(OAuthOptions oauth, SigningKeys keys) =>
        new()
        {
            IssuerSigningKeyResolver = (_, _, _, _) => keys.Keys,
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
