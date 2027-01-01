using Microsoft.Extensions.Logging;

namespace Angelia.NET.Agent.Server;

/// <summary>Logs the connection to the server when it changes: an outage of a night is not thousands of lines.</summary>
internal sealed class ProblemLog(ILogger logger, string what)
{
    private bool _connected;
    private string? _last;

    /// <summary>Takes the outcome of one call: what went wrong, or null.</summary>
    public void Report(string? problem)
    {
        if (problem is null && !_connected)
        {
            AgentLog.Works(logger, what);
        }
        else if (problem is not null && !string.Equals(problem, _last, StringComparison.Ordinal))
        {
            AgentLog.Fails(logger, what, problem);
        }

        _connected = problem is null;
        _last = problem;
    }
}
