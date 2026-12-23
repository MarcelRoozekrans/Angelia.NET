namespace Angelia.NET.Persistence;

/// <summary>
/// Lets one insert into a table at a time. Ids come from a sequence, and without this a later id
/// could commit before an earlier one: a reader that saw the later id would pass the earlier one
/// and never see it. Taking turns keeps the commit order equal to the id order. One server
/// instance is the Specs' scope, so an in-process gate is enough. Each table that needs it has a
/// gate of its own, registered as a singleton in <c>AddAngelia</c>.
/// </summary>
public abstract class InsertGate : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async ValueTask<Releaser> EnterAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Releaser(_gate);
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _gate.Dispose();
        }
    }

    public readonly struct Releaser(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
