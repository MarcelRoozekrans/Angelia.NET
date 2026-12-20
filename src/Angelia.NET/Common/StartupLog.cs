namespace Angelia.NET.Common;

/// <summary>Source-generated log messages written while the server starts.</summary>
internal static partial class StartupLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Applied {Count} migrations on start-up")]
    public static partial void MigrationsApplied(ILogger logger, int count);
}
