namespace Angelia.NET.Persistence;

/// <summary>
/// Lets one <c>post</c> insert at a time. Ids come from a sequence, and without this a later id
/// could commit before an earlier one: a reader that saw the later id would pass the earlier one
/// with its <c>after_id</c> and never see it. Taking turns keeps the commit order equal to the id
/// order. One server instance is the Spec's scope, so an in-process gate is enough. Registered
/// as a singleton in <c>AddAngelia</c>.
/// </summary>
public sealed class PostGate : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async ValueTask<Releaser> EnterAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Releaser(_gate);
    }

    public void Dispose() => _gate.Dispose();

    public readonly struct Releaser(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
