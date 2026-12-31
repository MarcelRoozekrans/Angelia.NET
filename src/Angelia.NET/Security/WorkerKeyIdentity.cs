using System.Security.Claims;

namespace Angelia.NET.Security;

/// <summary>
/// Marks a request that came with a worker key, so it is never read as the shared secret, which
/// is a request without a user. As with <see cref="InboxKeyIdentity"/>, the mark is the type itself
/// and not a claim, so no access token can carry it. Only <see cref="AccessGate"/> puts it on a request.
/// </summary>
public sealed class WorkerKeyIdentity : ClaimsIdentity
{
    public const string Scheme = "WorkerKey";

    private WorkerKeyIdentity(string machine)
        : base(Scheme) => Machine = machine;

    /// <summary>The machine the key belongs to.</summary>
    public string Machine { get; }

    public static ClaimsPrincipal PrincipalFor(string machine) => new(new WorkerKeyIdentity(machine));
}
