using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Angelia.NET.Security;

/// <summary>
/// The authorization server's OpenID configuration and signing keys, cached. An unknown
/// <c>kid</c> asks for a refresh, and this class lets at most one through per
/// <see cref="AccessTokens.RefreshInterval"/>, counting failed fetches too. Microsoft.IdentityModel's
/// own limit counts only successful fetches when refresh is blocking, so during an outage every
/// request with an unknown key would fetch again.
/// </summary>
internal sealed class SigningKeyCache : ConfigurationManager<OpenIdConnectConfiguration>
{
    private readonly RefreshGate _gate;

    public SigningKeyCache(string metadataAddress, IDocumentRetriever documents, TimeProvider time)
        : base(metadataAddress, new OpenIdConnectConfigurationRetriever(), documents)
    {
        _gate = new RefreshGate(time, AccessTokens.RefreshInterval);
        RefreshInterval = AccessTokens.RefreshInterval;
    }

    public override void RequestRefresh()
    {
        if (_gate.TryEnter())
        {
            base.RequestRefresh();
        }
    }

    /// <summary>
    /// Installs the cache on the JWT bearer options. Registered before <c>AddJwtBearer</c>, so it
    /// runs before the handler's own post-configure step, which then keeps this manager.
    /// </summary>
    internal sealed class Installer(OAuthOptions oauth, TimeProvider time) : IPostConfigureOptions<JwtBearerOptions>
    {
        public void PostConfigure(string? name, JwtBearerOptions options)
        {
            if (!string.Equals(name, AccessTokens.Scheme, StringComparison.Ordinal) || options.ConfigurationManager is not null)
            {
                return;
            }

#pragma warning disable CA2000 // The back channel lives as long as the options, like the one the handler builds itself.
            var backchannel = new HttpClient(options.BackchannelHttpHandler ?? new HttpClientHandler())
            {
                Timeout = options.BackchannelTimeout,
                MaxResponseContentBufferSize = 10 * 1024 * 1024,
            };
#pragma warning restore CA2000
            options.Backchannel = backchannel;
            options.ConfigurationManager = new SigningKeyCache(
                oauth.Authority.TrimEnd('/') + "/.well-known/openid-configuration",
                new HttpDocumentRetriever(backchannel) { RequireHttps = options.RequireHttpsMetadata },
                time);
        }
    }
}
