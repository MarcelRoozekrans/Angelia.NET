using System.Text.Json;
using Angelia.NET.Common;

namespace Angelia.NET.Security;

public static class ProtectedResourceMetadataEndpoints
{
    /// <summary>
    /// Serves the metadata, without authentication, at the RFC 9728 path form for the resource and
    /// at the bare well-known path. <see cref="AccessGate"/> leaves both paths open.
    /// </summary>
    public static IEndpointRouteBuilder MapProtectedResourceMetadata(this IEndpointRouteBuilder endpoints, OAuthOptions oauth)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(ProtectedResourceMetadata.From(oauth), JsonContext.Default.ProtectedResourceMetadata);
        RequestDelegate serve = context =>
        {
            context.Response.ContentType = "application/json";
            return context.Response.Body.WriteAsync(body, context.RequestAborted).AsTask();
        };

        endpoints.MapGet(oauth.ResourceMetadataPath, serve);
        if (!string.Equals(oauth.ResourceMetadataPath, OAuthOptions.MetadataPath, StringComparison.Ordinal))
        {
            endpoints.MapGet(OAuthOptions.MetadataPath, serve);
        }

        return endpoints;
    }
}
