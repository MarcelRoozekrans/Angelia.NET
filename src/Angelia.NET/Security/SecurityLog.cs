namespace Angelia.NET.Security;

/// <summary>Source-generated log messages of the access checks. None of them carries a token, the secret or an inbox key.</summary>
internal static partial class SecurityLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Rejected an access token: {Reason}")]
    public static partial void TokenRejected(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not fetch the signing keys; the keys there are stay in use: {Reason}")]
    public static partial void KeyFetchFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Refused a valid access token without the required group")]
    public static partial void GroupMissing(ILogger logger);
}
