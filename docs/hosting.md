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

Configure OAuth, the secret or both. The server refuses to start with neither, and with the OAuth settings only partly set. [Inbox keys](#inbox-keys) are extra: a server with only inbox keys refuses to start. [Worker keys](#machines) do not count either.

It needs PostgreSQL 15 or newer: the inbox table uses `UNIQUE NULLS NOT DISTINCT`. Check the server version before upgrading an existing deployment to 0.3, because an older server makes the migration fail at start-up.

The server applies its database migrations at start-up, so the database user must be allowed to create tables in that database. Run one instance: `wait` and `inbox` are woken by in-process signals, so a second instance would not see posts and sends made through the first.

## Environment variables

| Variable | Required | What it is |
|---|---|---|
| `Angelia__OAuth__Authority` | with OAuth | The authorization server's issuer, such as `https://<auth host>/realms/<realm>` for Keycloak. A token's `iss` must equal it exactly. Absolute https. |
| `Angelia__OAuth__Resource` | with OAuth | The public URL of the MCP endpoint, `https://<host>/mcp`. A token's `aud` must contain it, and the Protected Resource Metadata names it. Absolute https. |
| `Angelia__OAuth__RequiredGroup` | with OAuth | The group a token's `groups` claim must contain, such as `angelia-users`. A valid token without it gets 403. |
| `Angelia__Secret` | without OAuth | The shared secret, for clients without a browser sign-in such as scripts and the smoke test. Use a long random value, such as `openssl rand -hex 32`. |
| `Angelia__InboxKeys__<n>__Sha256` | per inbox key | The SHA-256 hash of the key, as 64 hexadecimal digits. Never the key itself. `<n>` numbers the entries from 0. See [Inbox keys](#inbox-keys). |
| `Angelia__InboxKeys__<n>__Subject` | per inbox key | The subject whose inbox the key reads: the user id of the Keycloak account. |
| `Angelia__InboxKeys__<n>__Name` | per inbox key | The name of the inbox the key reads. |
| `Angelia__Workers__<n>__Name` | per machine | The name of a machine that may run sessions: 1 to 64 letters, digits, `-`, `_` or `.`, starting with a letter or digit. See [Machines](#machines). |
| `Angelia__Workers__<n>__Sha256` | per machine | The SHA-256 hash of the machine's worker key, as 64 hexadecimal digits. Never the key itself. |
| `Angelia__Spawn__AllowedClients__<n>` | no | The id of an OAuth client whose tokens may use the tools for machines. Without it nobody may. See [Machines](#machines). |
| `ConnectionStrings__Postgres` | yes | The PostgreSQL connection string. |
| `ASPNETCORE_HTTP_PORTS` | no | The port to listen on. The image sets 8080. |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | no | An OTLP endpoint for traces and metrics. Without it nothing is exported. |
| `PGGSSENCMODE` | no | The image sets `disable`, because it has no Kerberos libraries. |

## Clients

MCP clients connect to `https://<host>/mcp`. What a refused request gets depends on the configuration:

* With OAuth, a request without credentials gets 401 with `WWW-Authenticate: Bearer resource_metadata="https://<host>/.well-known/oauth-protected-resource/mcp", scope="angelia"`. An invalid or expired token gets the same challenge with `error="invalid_token", ` in front, and a valid token without the required group gets 403 with `error="insufficient_scope", ` in front. The metadata, at that URL and at `/.well-known/oauth-protected-resource`, names the authorization server, so a client finds out where to sign in on its own. It is open, like the health checks.
* With the secret only, a refused request gets 401 with `WWW-Authenticate: Bearer`, and there is no metadata: its paths get 401 too.

The health checks are open in both, so a proxy or orchestrator needs no credentials.

A request is let through with one of:

* `Authorization: Bearer <access token>`, a token from the authorization server. Its signature must verify against a key from the issuer's JWKS, with an asymmetric algorithm; its `iss` must equal `Angelia__OAuth__Authority`, its `aud` must contain `Angelia__OAuth__Resource`, `exp` and `nbf` must hold with 30 seconds of clock skew, and `groups` must contain `Angelia__OAuth__RequiredGroup`. The keys are cached and fetched again, at most once a minute, for an unknown `kid` or once they are 5 minutes old, so a key rotation needs no restart and a withdrawn key stops being trusted within minutes. The JWKS the issuer serves is authoritative: an empty one withdraws every key. When the keys cannot be obtained, tokens get 401 and the secret still works. Only a network error, a failed status or a response that is not a JWKS, a JSON object with a `keys` array, counts as a failed fetch; keys already fetched then keep validating, so a token issued before the outage works until it expires or until an hour after the last successful fetch, whichever comes first. To revoke a key at once while the authorization server cannot be reached, unset the `Angelia__OAuth__*` settings and restart, so Angelia.NET accepts the secret only. That needs `Angelia__Secret` set, or the server refuses to start, and only clients that send the secret keep access; OAuth clients lose it until OAuth is back.
* `Authorization: Bearer <secret>`, the shared secret, when it is configured.
* `Authorization: Bearer <inbox key>`, a key from `Angelia__InboxKeys`, which can only read one inbox.

A fourth credential, the worker key of a machine, works on the endpoints below `/workers` only, and nothing else works there. See [Machines](#machines).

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
* A caller with an [inbox key](#inbox-keys) can only read the inbox of its key.

The subject is the user id of the person's Keycloak account: in the admin console under Users, open the user and copy its ID.

### Inbox keys

An inbox key is a credential for one inbox. It is made for the inbox hook, which would otherwise need the shared secret.

* A key can call `inbox` for the subject and name of its entry. It may leave `subject` out; any other subject or name is a tool error.
* A key cannot call any other tool: not `send` or `ack`, and none of the channel tools. Each gives a tool error and changes nothing.
* A key cannot read the secret scope, because every key has a subject.
* A server with only inbox keys refuses to start. Nobody could send or acknowledge there, so configure OAuth or the shared secret too.

**Make and add a key.** Generate a long random value and its hash:

```sh
key="$(openssl rand -hex 32)"
printf 'key:    %s\n' "$key"
printf 'sha256: %s\n' "$(printf %s "$key" | sha256sum | cut -d ' ' -f 1)"
```

The key goes to the machine that runs the hook, as `ANGELIA_INBOX_KEY`. The hash goes to the server. Both are 64 hexadecimal digits, so the server cannot tell when they are swapped; it then answers the key with 401. Hash the value without a line break, as `printf %s` does. `echo` adds one, and the hash is then of another value.

Add an entry with the hash, the subject and the inbox name to the server's environment, and restart the server:

```sh
  -e Angelia__InboxKeys__0__Sha256="<sha256 of the key>" \
  -e Angelia__InboxKeys__0__Subject="<user id of the Keycloak account>" \
  -e Angelia__InboxKeys__0__Name="<inbox name>" \
```

The next key gets number 1, and so on. The server refuses to start, and names the setting, when a hash is not valid, a subject or name is missing, a hash is listed twice, or a hash is that of the shared secret.

**Replace a key without a gap.** An inbox can have more than one key:

1. Make a new key and add a second entry with the same subject and name. Restart the server; both keys work.
2. Set `ANGELIA_INBOX_KEY` to the new key on the machine that runs the hook, and start its sessions again.
3. Remove the entry of the old key and restart the server.

**Revoke a key.** Remove its entry and restart the server. The key then gets 401, like any other invalid credential. Do this at once when a key leaks; whoever has it can read that inbox, and nothing else, until the restart.

### The inbox hook for local Claude Code

`clients/claude-code/angelia-inbox.sh` runs as a `SessionStart` and a `UserPromptSubmit` hook. It calls `inbox` and puts the unacknowledged messages into the session's context, with a line asking the session to call `ack` once it has handled them. It never acknowledges on its own, so a message the session did not get to comes back at the next prompt. With no unread messages it prints nothing, and when the server can't be reached it prints one short line and lets the prompt through. It needs `curl` and `jq`.

The hook can't use Claude Code's own sign-in, so it calls with an [inbox key](#inbox-keys), which can read this one inbox and nothing else. It no longer reads `ANGELIA_SECRET`. The hook cannot tell what kind of credential `ANGELIA_INBOX_KEY` holds, so never put the shared secret there: the server would accept it, and the session would hold full access again. The hook needs four environment variables, and without one of them it makes no call and prints one line that names what is missing:

| Variable | What it is |
|---|---|
| `ANGELIA_URL` | The server, `https://<host>`. |
| `ANGELIA_NAME` | This session's inbox name, the `to` other sessions send to. It must be the name in the key's entry. |
| `ANGELIA_INBOX_KEY` | The inbox key. |
| `ANGELIA_SUBJECT` | The subject whose inbox to read: the user id of your Keycloak account. It must be the subject in the key's entry, or the server refuses the call and the hook prints one line and no messages. |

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

Keep the key out of a settings file that is committed. Set the variables in the shell that starts Claude Code, or under `env` in `.claude/settings.local.json`, which stays local. A key is for one inbox name, so `ANGELIA_NAME` and `ANGELIA_INBOX_KEY` go together: a session with another inbox name needs a key of its own. Do not put the shared secret in the environment of a session.

The session acknowledges through its own Angelia connection, the one `claude mcp add` sets up in [Configuring each client](#configuring-each-client), because a key cannot call `ack`. Which inbox that connection acts on depends on how it signed in, and the hook's last line says what to do:

* Signed in as the Keycloak user whose id is in `ANGELIA_SUBJECT`, it acts on the same inbox as the hook, without `subject`.
* With the shared secret, it passes `subject`.
* Signed in as someone else, it does not acknowledge: the `ack` would move the cursor of another inbox, and could hide messages nobody saw.

### Moving a hook from the shared secret to a key

Up to 0.3 the hook called with the shared secret, from `ANGELIA_SECRET`. The new hook does not read that variable, so the key comes first. Do this in order:

1. Deploy the server, 0.4 or newer. The old hook keeps working.
2. [Make a key](#inbox-keys) for the hook's inbox, add its entry to the server configuration and restart the server.
3. Only for a hook that ran without `ANGELIA_SUBJECT`: it read the secret scope, the inbox without a subject, which no key can read. First have every sender that uses the shared secret pass `subject`, the subject in the key's entry, to `send`, or stop it until it does. Wait until every `send` they made without `subject` has returned: a call that is still under way can add a message to the old inbox after you emptied it. Then, over a connection that uses the shared secret, call `inbox` with the hook's inbox name and without `subject`, handle the messages and `ack` them, until none are left.
4. On the machine that runs the hook, set `ANGELIA_INBOX_KEY` and `ANGELIA_SUBJECT`, and remove `ANGELIA_SECRET`.
5. Replace the hook script on that machine with the one of the new release, and restart the Claude Code sessions there from an environment that has the new variables and not `ANGELIA_SECRET`. A running session keeps the environment it started with.
6. Only for a hook that ran without `ANGELIA_SUBJECT`: look in the old inbox once more, as in step 3, and handle and `ack` what is there. This finds the messages of a sender that step 3 missed; if there are any, move that sender over and check again.
7. Rotate the shared secret, because every session that ran the hook has held it: set a new value for `Angelia__Secret`, restart the server and update the scripts and clients that use it.

### The instruction for cloud and claude.ai sessions

A cloud or claude.ai session can't run the hook: its shell only reaches allowlisted hosts, and its connector calls don't go through that shell. It reads its inbox through the connector instead. Paste this into a project's CLAUDE.md or a session prompt, with the inbox name filled in:

> Your Angelia inbox name is `<name>`. At the start of each turn, call `inbox` with that name and note its `newest_id`. Then repeat: handle the messages it returned, call `ack` with their highest id, and stop once that id reaches the noted `newest_id` or the batch is empty; otherwise call `inbox` again.

`inbox` returns at most 50 messages. `newest_id` bounds the turn: a sender that keeps sending cannot keep a session draining, and what arrives after the last batch waits for the next turn.


## Machines

A hub, such as a claude.ai chat, can ask with `check_session` whether a machine is ready, start a Claude Code session there with `spawn_session`, see its sessions with `list_sessions` and stop one with `stop_session`. `list_machines` shows which machines are there. An agent on each machine reports to the server and fetches its requests with a worker key of its own. [The worker agent](agent.md) explains how to install it and how to use these tools. The server never connects to a machine: it holds no SSH key, no login and no worker key, only the hash of each key.

**Make a worker key**, one per machine:

```sh
key="$(openssl rand -hex 32)"                              # goes to the machine
printf %s "$key" | sha256sum | cut -d ' ' -f 1             # goes to the server's configuration
```

Add the machine to the server's environment and restart the server:

```sh
  -e Angelia__Workers__0__Name="<machine>" \
  -e Angelia__Workers__0__Sha256="<sha256 of the key>" \
```

A worker key can report and fetch requests for its own machine and nothing else. It cannot call an MCP tool, and the shared secret, an inbox key or an access token does not work in its place. The server refuses to start when an entry is not complete, a machine or a hash is listed twice, or a hash is also that of the shared secret or an inbox key. To revoke a key, replace its hash or remove its entry and restart the server.

**Allow a client.** The tools for machines need an access token, and only of an OAuth client in this list:

```sh
  -e Angelia__Spawn__AllowedClients__0="<client id>" \
```

The server compares it with the token's `azp` claim, which Keycloak fills with the client that signed in. Every session of one person signs in as the same user, so the client is what tells a claude.ai chat from a Claude Code session on a machine. Without the setting nobody can use these tools; with the shared secret or an inbox key they never work. A caller sees and stops only the sessions that its own user started.

The channel of a session, `session-<id>`, is an ordinary channel: every caller that can use the channel tools can read it and post on it.

A machine is online while its agent reports. It is offline when three reports in a row stay away, and after a restart of the server until its next report.

## Health checks

| Path | Healthy when | Use it for |
|---|---|---|
| `/healthz` | the server runs | liveness: restart the container when it fails |
| `/readyz` | the server runs and PostgreSQL answers within 5 seconds | readiness: send no traffic while it fails |

Both answer `Healthy` with 200 or `Unhealthy` with 503, and nothing else. Do not use `/readyz` as a liveness check: during a database outage the orchestrator would restart a server that is fine and only waiting for the database.

## Reverse proxy

Put the server behind a reverse proxy that serves HTTPS, and send it the whole path.

**Route `/workers/` too when machines have an agent.** The agents call `/workers/<machine>/...` on the same host. These paths hold no secret. A call waits up to 50 seconds for a request, so the read timeout below holds for them too.

**Keep masking `/mcp/` in the proxy's access logs.** The path form is removed, but a client that was not reconfigured keeps sending the secret in the URL, so a proxy that logs request paths writes it to disk. Angelia.NET keeps it out of its own logs and traces, but it cannot reach the proxy's logs. Configure the proxy to replace the segment after `/mcp/` before it logs the request, or to leave `/mcp/` requests out of the access log. Never log the `Authorization` header: it holds the secret, an inbox key, a worker key or an access token.

`wait`, and `inbox` with a timeout, hold a request open for up to 50 seconds, so the proxy's read timeout for `/mcp` must be longer than that.

If the secret leaks anyway, set a new value for `Angelia__Secret`, restart the container and update the clients that use it. A leaked access token expires with the realm's access token lifespan; revoke the session in the authorization server to stop its refresh. For a leaked inbox key, see [Inbox keys](#inbox-keys).
