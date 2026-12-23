# Angelia.NET: let MCP clients sign in through Keycloak

Status: agreed (Marcel, 2026-12-22). Written 2026-12-22. Keycloak as the authorization server, pre-registered clients, the header secret kept, the path secret removed, the token subject recorded, a required group and offline tokens were decided by Marcel on 2026-12-22.

## Goal

MCP clients reach Angelia.NET with an OAuth access token from the home lab's Keycloak, so the claude.ai connector no longer needs a secret in its URL.

## Context

* Product: Angelia.NET. The first Spec is [Angelia.NET: let agent sessions message each other](angelia-net-let-agent-sessions-message-each-other.md); its Out list named OAuth as a Spec of its own.
* ADR references: ADR-285 is in `docs/adr/` of this repository; ADR-222, ADR-225, ADR-231, ADR-239, ADR-262 and ADR-265 are product-line ADRs in https://github.com/MarcelRoozekrans/product-line/tree/main/docs/adr.
* Why: v0.1 has one shared secret. claude.ai custom connectors cannot send a header, so they call `/mcp/<secret>`. A secret in a URL can end up in browser history, connector settings and logs, and rotating it means reconfiguring every client.
* Authorization server: Keycloak, the identity provider that already runs in the home lab with Marcel's accounts (decided 2026-12-22). The first Spec said "likely through MagicLink.NET"; MagicLink.NET is not deployed anywhere, and ADR-265 names MagicLink.NET only where there is no identity provider. Below, `<auth host>` is Keycloak's public host name, `<realm>` the realm people sign in to, and `<host>` Angelia.NET's public host name.
* The MCP authorization model: the MCP server is an OAuth 2.1 resource server. It publishes Protected Resource Metadata (RFC 9728), answers an unauthenticated request with 401 and a `WWW-Authenticate` header that points to that metadata, and validates the bearer token it is given. The client finds the authorization server through the metadata, runs the authorization code flow with PKCE in the user's browser, and sends the access token as `Authorization: Bearer <token>`. Angelia.NET never sees a password and never issues tokens.
* Keycloak's realm, clients and scopes are code: homelab-gitops `platform/keycloak-config`, applied by keycloak-config-cli on every Argo CD sync. keycloak-config-cli manages only what that config lists. The realm has 5-minute access tokens and a 24-hour SSO session cap.
* Native AOT is a requirement (ADR-222). Token validation and the metadata document must not use runtime reflection; JSON goes through the source-generated context. The MCP C# SDK in use (2.5) ships an authentication handler that serves the metadata and the `WWW-Authenticate` challenge; ASP.NET Core ships JWT bearer validation. Either is used only if the AOT publish in CI stays free of AOT and trimming warnings; otherwise Angelia.NET owns a small validator (ADR-225).

## Design

### Resource server

* The resource is `https://<host>/mcp`, configured as `Angelia:OAuth:Resource`. It is also the audience a token must carry.
* `GET /.well-known/oauth-protected-resource/mcp` (the RFC 9728 path form for the resource `/mcp`) and `GET /.well-known/oauth-protected-resource` both return the metadata, without authentication:

  ```json
  {
    "resource": "https://<host>/mcp",
    "authorization_servers": ["https://<auth host>/realms/<realm>"],
    "scopes_supported": ["angelia"],
    "bearer_methods_supported": ["header"]
  }
  ```

* A request to `/mcp` without credentials gets 401 with `WWW-Authenticate: Bearer resource_metadata="https://<host>/.well-known/oauth-protected-resource/mcp", scope="angelia"`. A token that fails validation gets the same 401 with `error="invalid_token"`.
* A token is accepted when all of these hold:
  * its signature verifies against a key from the realm's JWKS, found through the issuer's OpenID configuration. Only asymmetric algorithms are accepted; `none` and HMAC algorithms are refused;
  * `iss` equals `Angelia:OAuth:Authority` exactly, which is `https://<auth host>/realms/<realm>`;
  * `aud` contains the resource;
  * `exp` and `nbf` hold, with at most 30 seconds of clock skew;
  * the `groups` claim contains `Angelia:OAuth:RequiredGroup`, which is `angelia-users`. A valid token without the group gets 403 with `error="insufficient_scope"`.
* The JWKS is cached. An unknown `kid` triggers one refresh, at most once a minute, so a key rotation in Keycloak needs no restart. When the signing keys cannot be obtained, token requests get 401 (fail closed, ADR-231). Keys already fetched keep validating while Keycloak is down, as token validation is offline: a token that was issued before the outage works until it expires, at most one access token lifetime, 5 minutes in the realm, or until an hour after the last successful fetch, whichever comes first. Fetched keys are due again after 5 minutes, and the JWKS Keycloak serves is authoritative, an empty one too, so a withdrawn key, or every key at once, stops being trusted within minutes while Keycloak is reachable. Only a network error, a failed status or a response that is not a JWKS, a JSON object with a `keys` array, counts as a failed fetch. Marcel decided this on 2026-12-22. Requests with the header secret still work, and `/readyz` does not depend on Keycloak.
* Tokens, like the secret, never reach a log, a trace or an error response. A failed validation is logged with its reason only.

### The shared secret

* `Authorization: Bearer <secret>` stays, for clients without a browser login: the CI smoke test and scripts. A bearer value that matches the secret, compared as now in constant time, is accepted; any other bearer value is validated as a token.
* The secret becomes optional. The server starts with OAuth configured, the secret configured, or both, and refuses to start with neither. It also refuses to start when the OAuth settings are only partly there (fail closed, ADR-231).
* The path form `/mcp/<secret>` is removed in the release that ships OAuth. After that deploy, Marcel reconnects the claude.ai connector to `https://<host>/mcp` with OAuth. A request to `/mcp/<anything>` then gets 401, also with a valid header, and is refused before routing so the segment never reaches routing's logs. The redaction of the segment after `/mcp` in logs and the request span stays: a client that was not reconfigured keeps sending the secret in the path, and that secret is still valid in the header. The reverse proxy keeps masking `/mcp/` in its access logs as well. Once the claude.ai connector uses OAuth, Marcel rotates the secret, because it has been in a URL. A rollback to v0.1 brings the path route back, so it uses the rotated secret and needs the connector set back to the path form.

### How each client gets a token

Each client type gets its own pre-registered public client in Keycloak: authorization code flow with PKCE (S256), no client secret, no direct access grants, exact redirect URIs. Keycloak's anonymous dynamic client registration stays closed, so nothing outside git can add a client.

| Client | Keycloak client id | How it is configured | Redirect URI |
| --- | --- | --- | --- |
| claude.ai custom connector | `angelia-claude-ai` | URL `https://<host>/mcp`, client id under Advanced settings | claude.ai's MCP OAuth callback |
| Claude Code | `angelia-claude-code` | `claude mcp add --transport http --client-id angelia-claude-code --callback-port <port> angelia https://<host>/mcp` | `http://localhost:<port>/callback` |
| opencode | `angelia-opencode` | remote MCP server with `oauth.client_id` set to `angelia-opencode` and `oauth.redirect_uri` set to the redirect URI | `http://127.0.0.1:19876/mcp/oauth/callback` |

Claude Code and opencode both get a fixed redirect URI, because some versions otherwise pick a free port at random and Keycloak only accepts an exact match. Claude Code fixes the host and path of its callback and takes the port from `--callback-port`. opencode's default port depends on the version: its current config, servers under `mcp.servers` with snake_case OAuth fields, picks a free port unless `oauth.redirect_uri` or `oauth.callback_port` is set, while older releases with the deprecated camelCase config default to `http://127.0.0.1:19876/mcp/oauth/callback`. So opencode sets `oauth.redirect_uri` to that URI explicitly, which fixes the port and path in every version; older releases call it `oauth.redirectUri`. This was checked against opencode's docs and config schema on 2026-12-23. The redirect URIs were checked against the clients' docs and source on 2026-12-22, then written into the Keycloak config and `docs/hosting.md`; a wildcard redirect URI is not allowed.

The pre-registered clients have `angelia` and `offline_access` as default scopes. With an offline token a connector keeps working as long as it is used at least once in Keycloak's offline session idle time (30 days by default), not just for the 24-hour SSO session. Marcel can revoke an offline session in Keycloak at any time.

Clients may send the RFC 8707 `resource` parameter. Keycloak does not set the audience from it, so the audience comes from the `angelia` scope's audience mapper.

### Keycloak configuration

All of it goes in homelab-gitops `platform/keycloak-config`, in the realm file of `<realm>`, through a pull request there:

* a client scope `angelia` with an audience mapper that adds `https://<host>/mcp` to the access token, and a group membership mapper that adds the `groups` claim (flat names) to the access token;
* a group `angelia-users`, with Marcel's account as a member;
* the three clients from the table above.

No secret is needed in that config: the clients are public. Angelia.NET's own settings (`Angelia:OAuth:Authority`, `Angelia:OAuth:Resource`, `Angelia:OAuth:RequiredGroup`) are not secret and go in the deployment's configuration in homelab-gitops `apps/angelia`.

### Who posted

* `from` stays a free label in the tool contract, because one person runs several sessions that need telling apart.
* When a post comes in with a token, the server stores the token's `sub` in a new nullable column `sender_sub`. A post made with the header secret stores null. The tool output does not change, so `docs/contract/` keeps its tool list.

### Data model and ADR-285

Migration `002` adds `sender_sub text NULL` to `messages`. Existing rows keep null. ADR-285 requires that v0.1's data model does not block a later read-only query API; this change keeps that open and gives the later ADR-265 Spec a verified author to show or filter on, under the visibility rules of ADR-239. The query API, Blazor components and OIDC sign-in for people stay in that later Spec. Its dashboard sign-in can use the same realm and the same `angelia-users` group, through a client of its own.

### Contract

ADR-262 puts what a product offers to the outside into `docs/contract/`. The Protected Resource Metadata is part of that: it is generated into `docs/contract/` with `<host>`, `<auth host>` and `<realm>` as placeholders, and the existing CI check fails when it is stale.

## Scope

**In**

* Angelia.NET as an OAuth 2.1 resource server for Keycloak access tokens, with Protected Resource Metadata and the 401 challenge.
* Pre-registered Keycloak clients for claude.ai, Claude Code and opencode, the `angelia` scope and the `angelia-users` group, in homelab-gitops.
* The header secret as an optional second method; the server starts with either or both.
* Removing the `/mcp/<secret>` path form.
* Recording the token subject of a post.
* Updating `docs/hosting.md`, the smoke test and `AGENTS.md` for the new settings and the removed route.

**Out**

* Dynamic client registration and Client ID Metadata Documents. Another MCP client gets a pre-registered client of its own in the Keycloak config.
* Machine clients with the client credentials grant. The header secret covers them for now.
* Per-channel permissions or roles beyond the one group.
* The ADR-265 shape (query API, Blazor components, OIDC sign-in for people, dashboard). It follows in its own Spec (ADR-285).
* Showing the verified author in the tool output.

## Acceptance criteria

 1. `GET /.well-known/oauth-protected-resource/mcp` and `GET /.well-known/oauth-protected-resource` return the metadata above without authentication.
 2. A request to `/mcp` without credentials gets 401 with a `WWW-Authenticate` header that carries `resource_metadata` pointing to the metadata of criterion 1.
 3. A request with a valid Keycloak access token that carries the audience and the required group can call all four tools.
 4. A token gets 401 when its signature does not verify, its algorithm is `none` or HMAC, its issuer differs, its audience lacks the resource, or it has expired. A valid token without the required group gets 403. Integration tests cover each case with tokens signed by a test key served from an in-process JWKS endpoint, so CI needs no Keycloak.
 5. A new signing key in the JWKS is picked up without a restart.
 6. `Authorization: Bearer <secret>` still works when the secret is configured. The server refuses to start with neither OAuth nor a secret configured, or with OAuth only partly configured.
 7. `/mcp/<secret>` gets 401, also with the correct secret, and the segment after `/mcp` stays redacted in logs and the request span. A test checks that a request to the removed route does not put the secret in an exported span.
 8. A post made with a token stores the token's `sub` in `sender_sub`; a post made with the secret stores null. The tool output is unchanged.
 9. Tokens and the secret appear in no log, trace or error response.
10. The Protected Resource Metadata is generated into `docs/contract/` and CI fails when it is stale.
11. The server still builds and ships as Native AOT with no AOT or trimming warnings (ADR-222).
12. After the deploy, a claude.ai custom connector set to `https://<host>/mcp` with client id `angelia-claude-ai` signs in through Keycloak and can call all four tools.
13. After the deploy, Claude Code added with `--client-id angelia-claude-code` signs in through Keycloak and can call all four tools.
14. After the deploy, an opencode session with `oauth.client_id` set to `angelia-opencode` and `oauth.redirect_uri` set to `http://127.0.0.1:19876/mcp/oauth/callback` signs in through Keycloak and can call all four tools.
15. A connector that is used at least once every 30 days keeps working without a new sign-in.

Criteria 12 to 15 are checked by hand after the deploy, not in CI.

## Open questions

None. The redirect URIs of the three clients are looked up while building; that is a fact to check, not a decision.

## Tasks

The issues of a milestone for this Spec in this repository, created once the Spec is agreed, plus one pull request in homelab-gitops for the Keycloak config and the deployment settings. That pull request is merged before the Angelia.NET release is deployed. Criteria 12 to 15 are listed in the milestone as checks by hand.

## Status

agreed
