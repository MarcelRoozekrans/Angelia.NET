using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Angelia.NET.IntegrationTests;

/// <summary>
/// An authorization server in memory: it serves an OpenID configuration and a JWKS through
/// <see cref="Handler"/>, which the host's JWT bearer handler uses as its back channel, and signs
/// access tokens with its RSA keys. CI needs no Keycloak.
/// </summary>
public sealed class TestIdentityProvider : IDisposable
{
    public const string Authority = "https://auth.test/realms/test";
    public const string Resource = "https://angelia.test/mcp";
    public const string Group = "angelia-users";
    public const string HubClient = "hub-client";
    public const string JwksUri = Authority + "/protocol/openid-connect/certs";

    private readonly Lock _lock = new();
    private readonly List<(string Kid, RSA Key)> _published = [];
    private int _jwksFetches;
    private int _requests;

    public TestIdentityProvider()
    {
        Handler = new BackChannel(this);
        PublishNewKey();
    }

    /// <summary>The back channel to the in-memory endpoints.</summary>
    public HttpMessageHandler Handler { get; }

    /// <summary>How often the JWKS was fetched.</summary>
    public int JwksFetches => Volatile.Read(ref _jwksFetches);

    /// <summary>How many requests reached the back channel, failed ones included.</summary>
    public int Requests => Volatile.Read(ref _requests);

    /// <summary>When true, the JWKS is served with no keys.</summary>
    public bool ServeEmptyJwks { get; set; }

    /// <summary>When set, the JWKS URL answers 200 with this body instead of the key set.</summary>
    public string? JwksBodyOverride { get; set; }

    /// <summary>When true, the back channel fails as if the authorization server were down.</summary>
    public bool Unreachable { get; set; }

    /// <summary>The key the next token is signed with, unless a test picks another.</summary>
    public (string Kid, RSA Key) Current
    {
        get
        {
            lock (_lock)
            {
                return _published[^1];
            }
        }
    }

    /// <summary>Adds a key to the JWKS and makes it the current one, as a key rotation in Keycloak does.</summary>
    public (string Kid, RSA Key) PublishNewKey()
    {
        var key = ("kid-" + Guid.NewGuid().ToString("N"), RSA.Create(2048));
        lock (_lock)
        {
            _published.Add(key);
        }

        return key;
    }

    /// <summary>Takes a key out of the JWKS, as withdrawing a compromised key in Keycloak does.</summary>
    public void Withdraw(string kid)
    {
        lock (_lock)
        {
            _published.RemoveAll(k => string.Equals(k.Kid, kid, StringComparison.Ordinal));
        }
    }

    /// <summary>The claims of a token that passes every check.</summary>
    public static JsonObject ValidClaims(string subject = "user-1")
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return new JsonObject
        {
            ["iss"] = Authority,
            ["aud"] = new JsonArray("account", Resource),
            ["sub"] = subject,
            ["iat"] = now,
            ["nbf"] = now - 5,
            ["exp"] = now + 300,
            ["scope"] = "angelia offline_access",
            ["groups"] = new JsonArray(Group, "other"),
        };
    }

    /// <summary>A valid token, signed with the current key.</summary>
    public string CreateToken(string subject = "user-1") => CreateToken(ValidClaims(subject));

    /// <summary>A valid token of the client that this host allows to start sessions.</summary>
    public string CreateHubToken(string subject = "user-1") => CreateToken(subject, HubClient);

    /// <summary>A valid token issued to <paramref name="client"/>.</summary>
    public string CreateToken(string subject, string client)
    {
        var claims = ValidClaims(subject);
        claims["azp"] = client;
        return CreateToken(claims);
    }

    /// <summary>A token with these claims, signed with RS256 and the current key.</summary>
    public string CreateToken(JsonObject claims)
    {
        var (kid, key) = Current;
        return Sign(claims, kid, key);
    }

    /// <summary>A token signed with RS256 by <paramref name="key"/>, whose header names <paramref name="kid"/>.</summary>
    public static string Sign(JsonObject claims, string kid, RSA key)
    {
        var input = Encode(new JsonObject { ["alg"] = "RS256", ["typ"] = "JWT", ["kid"] = kid }) + "." + Encode(claims);
        var signature = key.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return input + "." + Base64Url(signature);
    }

    /// <summary>An unsigned token, <c>alg: none</c>.</summary>
    public string CreateUnsignedToken() =>
        Encode(new JsonObject { ["alg"] = "none", ["typ"] = "JWT", ["kid"] = Current.Kid }) + "." + Encode(ValidClaims()) + ".";

    /// <summary>
    /// An HS256 token whose HMAC key is the current public key's modulus, the classic algorithm
    /// confusion attack on a server that would accept any algorithm.
    /// </summary>
    public string CreateHmacToken()
    {
        var (kid, key) = Current;
        var input = Encode(new JsonObject { ["alg"] = "HS256", ["typ"] = "JWT", ["kid"] = kid }) + "." + Encode(ValidClaims());
        var secret = key.ExportParameters(includePrivateParameters: false).Modulus!;
        return input + "." + Base64Url(HMACSHA256.HashData(secret, Encoding.ASCII.GetBytes(input)));
    }

    public void Dispose()
    {
        Handler.Dispose();
        lock (_lock)
        {
            foreach (var (_, key) in _published)
            {
                key.Dispose();
            }
        }
    }

    private static string Encode(JsonObject value) => Base64Url(Encoding.UTF8.GetBytes(value.ToJsonString()));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private string Jwks()
    {
        var keys = new JsonArray();
        lock (_lock)
        {
            foreach (var (kid, key) in ServeEmptyJwks ? [] : _published)
            {
                var parameters = key.ExportParameters(includePrivateParameters: false);
                keys.Add(new JsonObject
                {
                    ["kid"] = kid,
                    ["kty"] = "RSA",
                    ["alg"] = "RS256",
                    ["use"] = "sig",
                    ["n"] = Base64Url(parameters.Modulus!),
                    ["e"] = Base64Url(parameters.Exponent!),
                });
            }
        }

        return new JsonObject { ["keys"] = keys }.ToJsonString();
    }

    private static string OpenIdConfiguration() => new JsonObject
    {
        ["issuer"] = Authority,
        ["authorization_endpoint"] = Authority + "/protocol/openid-connect/auth",
        ["token_endpoint"] = Authority + "/protocol/openid-connect/token",
        ["jwks_uri"] = JwksUri,
        ["id_token_signing_alg_values_supported"] = new JsonArray("RS256"),
    }.ToJsonString();

    private sealed class BackChannel(TestIdentityProvider provider) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref provider._requests);
            if (provider.Unreachable)
            {
                throw new HttpRequestException("The test authorization server is unreachable.");
            }

            var url = request.RequestUri?.AbsoluteUri;
            string? body = null;
            if (string.Equals(url, Authority + "/.well-known/openid-configuration", StringComparison.Ordinal))
            {
                body = OpenIdConfiguration();
            }
            else if (string.Equals(url, JwksUri, StringComparison.Ordinal))
            {
                Interlocked.Increment(ref provider._jwksFetches);
                body = provider.JwksBodyOverride ?? provider.Jwks();
            }

            return Task.FromResult(body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
