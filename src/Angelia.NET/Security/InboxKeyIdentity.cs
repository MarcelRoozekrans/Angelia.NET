using System.Security.Claims;

namespace Angelia.NET.Security;

/// <summary>
/// Marks a request that came with an inbox key, so it is never read as the shared secret, which
/// is a request without a user. The mark is the type itself and not a claim, so no access token
/// can carry it. Only <see cref="AccessGate"/> puts it on a request.
/// </summary>
public sealed class InboxKeyIdentity : ClaimsIdentity
{
    public const string Scheme = "InboxKey";

    private InboxKeyIdentity(InboxKey key)
        : base(Scheme) => Key = key;

    public InboxKey Key { get; }

    public static ClaimsPrincipal PrincipalFor(InboxKey key) => new(new InboxKeyIdentity(key));
}
