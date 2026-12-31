using System.Net;
using ZeroAlloc.Rest;

namespace Angelia.NET.Agent.Server;

/// <summary>Puts a failed call into words for the log. The words come from here or from the exception, never from the request.</summary>
internal static class HttpErrors
{
    public static string Describe(this HttpError error) => error.Kind switch
    {
        HttpErrorKind.Status when error.StatusCode == HttpStatusCode.Unauthorized => "the server does not know this worker key",
        HttpErrorKind.Status when error.StatusCode == HttpStatusCode.Forbidden => "the worker key is for a machine with another name",
        HttpErrorKind.Status => $"the server answered with status {(int)error.StatusCode}",
        HttpErrorKind.Timeout => "the server did not answer in time",
        _ => error.Message ?? "the connection failed",
    };
}
