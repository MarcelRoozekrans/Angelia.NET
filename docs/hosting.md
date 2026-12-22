# Hosting Angelia.NET

Angelia.NET runs as one container next to a PostgreSQL database, behind a reverse proxy that terminates TLS.

## Build the image

From the repository root:

```sh
docker build -t angelia-net .
```

The `Dockerfile` publishes the server as a Native AOT binary and copies it onto a chiseled base image, which has no shell or package manager. The container runs as the user `app`, without root rights, and listens on port 8080. Native AOT does not cross-compile, so build the image on a machine with the architecture it will run on. Each release publishes the image as `ghcr.io/marcelroozekrans/angelia.net:<version>`, from the release workflow; CI builds and smoke-tests it on every pull request without pushing it. CI covers linux/amd64, the architecture the home lab runs on; an arm64 image builds from the same `Dockerfile` on an arm64 machine but is not tested.

## Run it

```sh
docker run -d --name angelia -p 8080:8080 \
  -e Angelia__Secret="$(openssl rand -hex 32)" \
  -e ConnectionStrings__Postgres="Host=db.example.com;Port=5432;Username=angelia;Password=...;Database=angelia" \
  angelia-net
```

The server applies its database migrations at start-up, so the database user must be allowed to create tables in that database. Run one instance: `wait` is woken by in-process signals, so a second instance would not see posts made through the first.

## Environment variables

| Variable | Required | What it is |
|---|---|---|
| `Angelia__Secret` | yes | The shared secret. Use a long random value, such as `openssl rand -hex 32`. Without it the server refuses to start. |
| `ConnectionStrings__Postgres` | yes | The PostgreSQL connection string. |
| `ASPNETCORE_HTTP_PORTS` | no | The port to listen on. The image sets 8080. |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | no | An OTLP endpoint for traces and metrics. Without it nothing is exported. |
| `PGGSSENCMODE` | no | The image sets `disable`, because it has no Kerberos libraries. |

## Clients and the secret

MCP clients connect to `https://<host>/mcp` and send `Authorization: Bearer <secret>`. Clients that cannot send headers, such as claude.ai custom connectors, use `https://<host>/mcp/<secret>` instead. A request without the right secret gets 401. The health checks are open, so a proxy or orchestrator needs no secret.

## Health checks

| Path | Healthy when | Use it for |
|---|---|---|
| `/healthz` | the server runs | liveness: restart the container when it fails |
| `/readyz` | the server runs and PostgreSQL answers within 5 seconds | readiness: send no traffic while it fails |

Both answer `Healthy` with 200 or `Unhealthy` with 503, and nothing else. Do not use `/readyz` as a liveness check: during a database outage the orchestrator would restart a server that is fine and only waiting for the database.

## Reverse proxy

Put the server behind a reverse proxy that serves HTTPS, and send it the whole path.

**Mask the path secret in the proxy's access logs.** With the path form, the secret is part of the URL, so a proxy that logs request paths writes it to disk. Angelia.NET keeps the secret out of its own logs and traces, but it cannot reach the proxy's logs. Configure the proxy to replace the segment after `/mcp/` before it logs the request, or to leave `/mcp/` requests out of the access log.

`wait` holds a request open for up to 50 seconds, so the proxy's read timeout for `/mcp` must be longer than that.

If the secret leaks anyway, set a new value for `Angelia__Secret`, restart the container and update the clients.
