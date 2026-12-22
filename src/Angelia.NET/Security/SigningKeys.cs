using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace Angelia.NET.Security;

/// <summary>
/// The authorization server's signing keys, fetched from the JWKS that its OpenID configuration
/// names and kept in memory. Angelia.NET owns this cache (product-line ADR-225) so its rules are
/// exact:
/// <list type="bullet">
///   <item><description>at most one fetch per <see cref="AccessTokens.RefreshInterval"/>, failed fetches included, and
///   only one at a time; callers that arrive during a fetch wait for it;</description></item>
///   <item><description>a token with an unknown <c>kid</c> asks for a fetch, so a key rotation needs no restart;</description></item>
///   <item><description>keys older than <see cref="MaxAge"/> are fetched again on the next token. The JWKS the
///   authorization server serves is authoritative, an empty one too, so a withdrawn key, or every key at
///   once, stops being trusted within minutes while the server is reachable;</description></item>
///   <item><description>a failed fetch, meaning a network error, a status other than success or a response that is
///   not a JWKS, meaning not a JSON object with a <c>keys</c> array, keeps the keys there are. Tokens issued before an outage then keep validating offline until
///   they expire or until <see cref="HardLimit"/> after the last successful fetch, whichever comes first.
///   Without keys every token gets 401 (fail closed).</description></item>
/// </list>
/// </summary>
public sealed class SigningKeys
{
    /// <summary>The name of the <see cref="HttpClient"/> the keys are fetched with.</summary>
    public const string HttpClientName = "Angelia.NET.SigningKeys";

    /// <summary>The longest one fetch of the OpenID configuration and the JWKS may take together.</summary>
    public static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(30);

    /// <summary>How long fetched keys are used before the next token fetches them again.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long after the last successful fetch the keys are trusted at all. Well past an access
    /// token's lifetime, so an outage that starts soon after a fetch ends no token issued before it;
    /// one that starts later can, when this limit comes before the token's expiry.
    /// </summary>
    public static readonly TimeSpan HardLimit = TimeSpan.FromHours(1);

    private readonly OAuthOptions _oauth;
    private readonly IHttpClientFactory _http;
    private readonly TimeProvider _time;
    private readonly ILogger<SigningKeys> _logger;
    private readonly RefreshGate _gate;
    private readonly Lock _lock = new();
    private Snapshot _current = new([], new HashSet<string>(StringComparer.Ordinal), long.MinValue);
    private Task? _fetch;

    public SigningKeys(OAuthOptions oauth, IHttpClientFactory http, TimeProvider time, ILogger<SigningKeys> logger)
    {
        _oauth = oauth;
        _http = http;
        _time = time;
        _logger = logger;
        _gate = new RefreshGate(time, AccessTokens.RefreshInterval);
    }

    /// <summary>The keys the JWT bearer handler checks a signature against.</summary>
    public IReadOnlyList<SecurityKey> Keys
    {
        get
        {
            var current = Volatile.Read(ref _current);
            return current.FetchedAt != long.MinValue && _time.GetElapsedTime(current.FetchedAt) < HardLimit ? current.Keys : [];
        }
    }

    /// <summary>
    /// Makes sure the keys are there, current and hold <paramref name="kid"/>, fetching them when
    /// not and when the refresh interval allows it. Never throws for a failed fetch: the token then
    /// fails validation against the keys there are.
    /// </summary>
    public Task EnsureAsync(string? kid, CancellationToken cancellationToken)
    {
        var current = Volatile.Read(ref _current);
        var fresh = current.FetchedAt != long.MinValue && _time.GetElapsedTime(current.FetchedAt) < MaxAge;
        if (fresh && (kid is null || current.Kids.Contains(kid)))
        {
            return Task.CompletedTask;
        }

        Task fetch;
        lock (_lock)
        {
            // A completed task means no fetch is running. A fetch can complete before it is stored,
            // so it never clears this field itself.
            if (_fetch is null || _fetch.IsCompleted)
            {
                if (!_gate.TryEnter())
                {
                    return Task.CompletedTask;
                }

                _fetch = FetchAsync();
            }

            fetch = _fetch;
        }

        return fetch.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// The <c>kid</c> in a compact JWT's header, ignoring surrounding white space, or null when
    /// there is none or the value is not a JWT.
    /// </summary>
    public static string? KidOf(ReadOnlySpan<char> token)
    {
        // The JWT bearer handler trims the header value too, so extra spaces after "Bearer" must
        // not change the padding below.
        token = token.Trim();
        var end = token.IndexOf('.');
        if (end <= 0 || end > 4096)
        {
            return null;
        }

        var header = token[..end].ToString().Replace('-', '+').Replace('_', '/');
        header = header.PadRight(header.Length + ((4 - (header.Length % 4)) % 4), '=');
        var bytes = new byte[header.Length];
        if (!Convert.TryFromBase64String(header, bytes, out var count))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(bytes.AsMemory(0, count));
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("kid", out var kid)
                && kid.ValueKind == JsonValueKind.String
                ? kid.GetString()
                : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // InvalidOperationException: a kid that is not valid UTF-16, such as a lone surrogate.
            return null;
        }
    }

    private async Task FetchAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(FetchTimeout, _time);
            var client = _http.CreateClient(HttpClientName);
            var jwksUri = await JwksUriAsync(client, timeout.Token).ConfigureAwait(false);
            var json = await client.GetStringAsync(jwksUri, timeout.Token).ConfigureAwait(false);
            // A JWKS is the issuer's answer, also when it holds no usable key: it then withdrew them
            // all. A response that is not a JWKS, such as an error object, counts as a failed fetch.
            RequireKeysArray(json);
            var keys = new JsonWebKeySet(json).GetSigningKeys().ToArray();

            var kids = keys.Select(k => k.KeyId).OfType<string>().ToHashSet(StringComparer.Ordinal);
            Volatile.Write(ref _current, new Snapshot(keys, kids, _time.GetTimestamp()));
        }
#pragma warning disable CA1031 // A failed fetch keeps the keys there are; the reason is logged, never the response.
        catch (Exception e)
#pragma warning restore CA1031
        {
            var reason = e.GetType().Name;
            SecurityLog.KeyFetchFailed(_logger, reason);
        }
    }

    private static void RequireKeysArray(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("keys", out var keys)
            || keys.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("The response is not a JWKS: it has no keys array.");
        }
    }

    private async Task<Uri> JwksUriAsync(HttpClient client, CancellationToken cancellationToken)
    {
        var address = new Uri(_oauth.Authority.TrimEnd('/') + "/.well-known/openid-configuration");
        using var response = await client.GetAsync(address, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        if (!root.TryGetProperty("issuer", out var issuer) || !string.Equals(issuer.GetString(), _oauth.Authority, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The OpenID configuration names another issuer.");
        }

        if (!root.TryGetProperty("jwks_uri", out var jwks)
            || !Uri.TryCreate(jwks.GetString(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The OpenID configuration has no https jwks_uri.");
        }

        return uri;
    }

    private sealed record Snapshot(IReadOnlyList<SecurityKey> Keys, IReadOnlySet<string> Kids, long FetchedAt);
}
