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
  -e Angelia__OAuth__Authority="https://<auth host>/realms/<realm>" \
  -e Angelia__OAuth__Resource="https://<host>/mcp" \
  -e Angelia__OAuth__RequiredGroup="angelia-users" \
  -e Angelia__Secret="$(openssl rand -hex 32)" \
  -e ConnectionStrings__Postgres="Host=db.example.com;Port=5432;Username=angelia;Password=...;Database=angelia" \
  angelia-net
```

Configure OAuth, the secret or both. The server refuses to start with neither, and with the OAuth settings only partly set.

It needs PostgreSQL 15 or newer: the inbox table uses `UNIQUE NULLS NOT DISTINCT`. Check the server version before upgrading an existing deployment to 0.3, because an older server makes the migration fail at start-up.

The server applies its database migrations at start-up, so the database user must be allowed to create tables in that database. Run one instance: `wait` and `inbox` are woken by in-process signals, so a second instance would not see posts and sends made through the first.

## Environment variables

| Variable | Required | What it is |
|---|---|---|
| `Angelia__OAuth__Authority` | with OAuth | The authorization server's issuer, such as `https://<auth host>/realms/<realm>` for Keycloak. A token's `iss` must equal it exactly. Absolute https. |
| `Angelia__OAuth__Resource` | with OAuth | The public URL of the MCP endpoint, `https://<host>/mcp`. A token's `aud` must contain it, and the Protected Resource Metadata names it. Absolute https. |
| `Angelia__OAuth__RequiredGroup` | with OAuth | The group a token's `groups` claim must contain, such as `angelia-users`. A valid token without it gets 403. |
| `Angelia__Secret` | without OAuth | The shared secret, for clients without a browser sign-in such as scripts and the smoke test. Use a long random value, such as `openssl rand -hex 32`. |
| `ConnectionStrings__Postgres` | yes | The PostgreSQL connection string. |
| `ASPNETCORE_HTTP_PORTS` | no | The port to listen on. The image sets 8080. |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | no | An OTLP endpoint for traces and metrics. Without it nothing is exported. |
| `PGGSSENCMODE` | no | The image sets `disable`, because it has no Kerberos libraries. |

## Clients

MCP clients connect to `https://<host>/mcp`. What a refused request gets depends on the configuration:

* With OAuth, a request without credentials gets 401 with `WWW-Authenticate: Bearer resource_metadata="https://<host>/.well-known/oauth-protected-resource/mcp", scope="angelia"`. An invalid or expired token gets the same challenge with `error="invalid_token", ` in front, and a valid token without the required group gets 403 with `error="insufficient_scope", ` in front. The metadata, at that URL and at `/.well-known/oauth-protected-resource`, names the authorization server, so a client finds out where to sign in on its own. It is open, like the health checks.
* With the secret only, a refused request gets 401 with `WWW-Authenticate: Bearer`, and there is no metadata: its paths get 401 too.

The health checks are open in both, so a proxy or orchestrator needs no credentials.

A request is let through with either:

* `Authorization: Bearer <access token>`, a token from the authorization server. Its signature must verify against a key from the issuer's JWKS, with an asymmetric algorithm; its `iss` must equal `Angelia__OAuth__Authority`, its `aud` must contain `Angelia__OAuth__Resource`, `exp` and `nbf` must hold with 30 seconds of clock skew, and `groups` must contain `Angelia__OAuth__RequiredGroup`. The keys are cached and fetched again, at most once a minute, for an unknown `kid` or once they are 5 minutes old, so a key rotation needs no restart and a withdrawn key stops being trusted within minutes. The JWKS the issuer serves is authoritative: an empty one withdraws every key. When the keys cannot be obtained, tokens get 401 and the secret still works. Only a network error, a failed status or a response that is not a JWKS, a JSON object with a `keys` array, counts as a failed fetch; keys already fetched then keep validating, so a token issued before the outage works until it expires or until an hour after the last successful fetch, whichever comes first. To revoke a key at once while the authorization server cannot be reached, unset the `Angelia__OAuth__*` settings and restart, so Angelia.NET accepts the secret only. That needs `Angelia__Secret` set, or the server refuses to start, and only clients that send the secret keep access; OAuth clients lose it until OAuth is back.
* `Authorization: Bearer <secret>`, the shared secret, when it is configured.

The path form `https://<host>/mcp/<secret>` of 0.1 is removed: it gets 401, also with the right secret.

### The authorization server

Angelia.NET never issues tokens and never sees a password. For Keycloak, the realm `<realm>` needs:

* a client scope `angelia` with an audience mapper that adds `https://<host>/mcp` to the access token, and a group membership mapper that adds a `groups` claim with flat group names, not full paths, to the access token;
* the group named in `Angelia__OAuth__RequiredGroup`, with the people who may use Angelia.NET as members;
* one public client per client type: authorization code flow with PKCE (S256), no client secret, no direct access grants, `angelia` and `offline_access` as default scopes, and the exact redirect URIs below, never a wildcard. Leave anonymous dynamic client registration closed.

| Client | Keycloak client id | Redirect URIs |
| --- | --- | --- |
| claude.ai custom connector | `angelia-claude-ai` | `https://claude.ai/api/mcp/auth_callback` and `https://claude.com/api/mcp/auth_callback` |
| Claude Code | `angelia-claude-code` | `http://localhost:<port>/callback`, with the port you pass to `--callback-port` |
| opencode | `angelia-opencode` | `http://127.0.0.1:19876/mcp/oauth/callback`, set as the client's `redirect_uri` |

With `offline_access`, a client keeps working as long as it is used at least once in Keycloak's offline session idle time, 30 days by default. An offline session can be revoked in Keycloak at any time.

### Configuring each client

* **claude.ai:** add a custom connector with the URL `https://<host>/mcp`, and under Advanced settings the OAuth client id `angelia-claude-ai`. Connecting opens the Keycloak sign-in.
* **Claude Code:** the host and path of its callback are fixed, `--callback-port` sets only the port, which must match the client's redirect URI:

  ```sh
  claude mcp add --transport http --client-id angelia-claude-code --callback-port <port> angelia https://<host>/mcp
  ```

* **opencode:** a remote MCP server under `mcp.servers` with an OAuth client id and an explicit `redirect_uri`, the exact URI registered in Keycloak. opencode's current config uses snake_case OAuth fields; without `redirect_uri` or `callback_port` it picks a free port, which Keycloak refuses. The listener takes its port from `redirect_uri`. Older opencode releases with the deprecated config, servers directly under `mcp` and camelCase fields, use `oauth.redirectUri` and default to this same URI.

  ```json
  {
    "mcp": {
      "servers": {
        "angelia": {
          "type": "remote",
          "url": "https://<host>/mcp",
          "oauth": {
            "client_id": "angelia-opencode",
            "redirect_uri": "http://127.0.0.1:19876/mcp/oauth/callback"
          }
        }
      }
    }
  }
  ```

* **Scripts and the smoke test:** `Authorization: Bearer <secret>`.

### Switching from 0.1

1. Configure the authorization server and set the three `Angelia__OAuth__*` variables, then deploy the release.
2. Reconnect the claude.ai connector to `https://<host>/mcp` with the client id above; the path form no longer works.
3. Rotate `Angelia__Secret`, because it has been in a URL, and update the scripts that use it.

A rollback to 0.1 brings the path route back. It then needs the rotated secret, and the claude.ai connector set back to `https://<host>/mcp/<secret>`.

## Direct messages

Next to the channels, a session can send a message to another session by name with `send`. The message waits in the recipient's inbox until the recipient acknowledges it with `ack`, so it arrives at the recipient's next turn even when that session was idle or busy with something else when it was sent. An MCP server cannot wake an idle session itself; the hook and the instruction below make sure the session looks at the start of each turn.

An inbox is the pair of a subject and a name:

* The subject is the `sub` of the caller's access token. Every session of one person signs in as the same Keycloak user, so they share a subject and can message each other; another Keycloak user's inboxes are out of reach. Keycloak puts `sub` in the access token through its `basic` client scope, so keep that scope on the clients. A token without `sub` has no inbox and gets a tool error.
* The name is a free label that tells the sessions apart, such as `claude-code-session` or `cloud-reviewer`.
* A caller with the shared secret has no subject of its own. It passes `subject` to act on that subject's inboxes, or leaves it out for the secret scope. A caller with a token that passes `subject` gets a tool error.

The subject is the user id of the person's Keycloak account: in the admin console under Users, open the user and copy its ID.

### The inbox hook for local Claude Code

`clients/claude-code/angelia-inbox.sh` runs as a `SessionStart` and a `UserPromptSubmit` hook. It calls `inbox` and puts the unacknowledged messages into the session's context, with a line asking the session to call `ack` once it has handled them. It never acknowledges on its own, so a message the session did not get to comes back at the next prompt. With no unread messages it prints nothing, and when the server can't be reached it prints one short line and lets the prompt through. It needs `curl` and `jq`.

The hook can't use Claude Code's own sign-in, so it calls with the shared secret and names the subject. It reads four environment variables:

| Variable | What it is |
|---|---|
| `ANGELIA_URL` | The server, `https://<host>`. |
| `ANGELIA_NAME` | This session's inbox name, the `to` other sessions send to. |
| `ANGELIA_SECRET` | The shared secret. |
| `ANGELIA_SUBJECT` | The subject whose inbox to read: the user id of your Keycloak account. Without it, the hook reads the secret scope. |

Copy the script to `~/.claude/hooks/angelia-inbox.sh`, make it executable, and add it to `.claude/settings.json`:

```json
{
  "hooks": {
    "SessionStart": [
      { "hooks": [{ "type": "command", "command": "$HOME/.claude/hooks/angelia-inbox.sh", "timeout": 15 }] }
    ],
    "UserPromptSubmit": [
      { "hooks": [{ "type": "command", "command": "$HOME/.claude/hooks/angelia-inbox.sh", "timeout": 15 }] }
    ]
  }
}
```

Keep the secret out of a settings file that is committed. Set the variables in the shell that starts Claude Code, or under `env` in `.claude/settings.local.json`, which stays local. `ANGELIA_NAME` differs per session, so set it per project or per start, such as `ANGELIA_NAME=claude-code-session claude`.

The session acknowledges through its own Angelia connection, the one `claude mcp add` sets up in [Configuring each client](#configuring-each-client). Signed in as the Keycloak user whose id is in `ANGELIA_SUBJECT`, it acts on the same inbox as the hook, without `subject`. Without `ANGELIA_SUBJECT` the hook reads the secret's own inbox, which a signed-in connection cannot reach: an `ack` over it would move the cursor of the user's inbox instead, and could hide messages nobody saw. Then acknowledge over a connection that uses the shared secret, without `subject`. The hook's ack line says which of the two applies.

### The instruction for cloud and claude.ai sessions

A cloud or claude.ai session can't run the hook: its shell only reaches allowlisted hosts, and its connector calls don't go through that shell. It reads its inbox through the connector instead. Paste this into a project's CLAUDE.md or a session prompt, with the inbox name filled in:

> Your Angelia inbox name is `<name>`. At the start of each turn, call `inbox` with that name and note its `newest_id`. Then repeat: handle the messages it returned, call `ack` with their highest id, and stop once that id reaches the noted `newest_id` or the batch is empty; otherwise call `inbox` again.

`inbox` returns at most 50 messages. `newest_id` bounds the turn: a sender that keeps sending cannot keep a session draining, and what arrives after the last batch waits for the next turn.

## Health checks

| Path | Healthy when | Use it for |
|---|---|---|
| `/healthz` | the server runs | liveness: restart the container when it fails |
| `/readyz` | the server runs and PostgreSQL answers within 5 seconds | readiness: send no traffic while it fails |

Both answer `Healthy` with 200 or `Unhealthy` with 503, and nothing else. Do not use `/readyz` as a liveness check: during a database outage the orchestrator would restart a server that is fine and only waiting for the database.

## Reverse proxy

Put the server behind a reverse proxy that serves HTTPS, and send it the whole path.

**Keep masking `/mcp/` in the proxy's access logs.** The path form is removed, but a client that was not reconfigured keeps sending the secret in the URL, so a proxy that logs request paths writes it to disk. Angelia.NET keeps it out of its own logs and traces, but it cannot reach the proxy's logs. Configure the proxy to replace the segment after `/mcp/` before it logs the request, or to leave `/mcp/` requests out of the access log. Never log the `Authorization` header: it holds the secret or an access token.

`wait`, and `inbox` with a timeout, hold a request open for up to 50 seconds, so the proxy's read timeout for `/mcp` must be longer than that.

If the secret leaks anyway, set a new value for `Angelia__Secret`, restart the container and update the clients that use it. A leaked access token expires with the realm's access token lifespan; revoke the session in the authorization server to stop its refresh.
