# The Angelia.NET container image: the host in src/Angelia.NET, published as a Native AOT binary on a chiseled base
# image without a shell or package manager. Build it from the repository root:
#
#   docker build -t angelia-net .
#
# It builds for the platform it runs on. Native AOT does not cross-compile between linux/amd64 and linux/arm64, so each
# image is built on a machine of its own architecture.
#
# Every setting comes from environment variables; see docs/hosting.md. CI builds and smoke-tests the image on every pull
# request; the release workflow publishes it as ghcr.io/marcelroozekrans/angelia.net:<version>.

# The SDK that global.json pins. The build and runtime images share one Ubuntu release, so the binary links against
# the same glibc it runs on.
FROM mcr.microsoft.com/dotnet/sdk:11.0-resolute-aot AS build
# Set by BuildKit to the architecture of the image being built.
ARG TARGETARCH
# The version the server reports to MCP clients in serverInfo. The release workflow passes the release version; any
# other build reports 0.0.0-dev.
ARG VERSION=0.0.0-dev
WORKDIR /source
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/ src/
RUN case "$TARGETARCH" in \
      amd64) rid=linux-x64 ;; \
      arm64) rid=linux-arm64 ;; \
      *) echo "No Native AOT build for architecture '$TARGETARCH'." >&2; exit 1 ;; \
    esac \
    && case "$VERSION" in \
      *[!0-9A-Za-z.+-]*|'') echo "VERSION '$VERSION' is not a version." >&2; exit 1 ;; \
    esac \
    && dotnet publish src/Angelia.NET -c Release -r "$rid" -o /app -p:Version="$VERSION"

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0-resolute-chiseled
WORKDIR /app
# Npgsql tries GSS encryption on every new connection by default, which makes the runtime load libgssapi_krb5. The
# chiseled base image has no Kerberos libraries, so each start would log that the library cannot be loaded, although
# the connection goes on without it. Override with PGGSSENCMODE, or the GSS Encryption Mode option of the connection
# string.
ENV PGGSSENCMODE=disable
COPY --from=build /app/Angelia.NET ./
# The base image runs as the non-root user app, UID 1654, and listens on port 8080; see ASPNETCORE_HTTP_PORTS.
USER app
EXPOSE 8080
ENTRYPOINT ["./Angelia.NET"]
