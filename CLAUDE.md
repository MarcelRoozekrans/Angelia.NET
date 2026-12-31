# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

The instructions for this repo live in AGENTS.md, which other tools read too.

@AGENTS.md

## Current state

Milestone v0.1 is built and released as 0.1.0: the four tools on PostgreSQL, the shared secret, CI, the generated contract in `docs/contract/` and the container image, which `docs/hosting.md` covers. The build, test, publish and image commands are in AGENTS.md under Commands. CI builds the image and runs `tests/smoke/smoke.sh` against it; only the release workflow pushes it, to ghcr.io, when release-please cuts a release.

Milestone v0.2 is built: OAuth through Keycloak, Spec `docs/specs/angelia-net-let-mcp-clients-sign-in-through-keycloak.md`. Angelia.NET is a resource server for Keycloak access tokens next to the optional header secret, the path route `/mcp/<secret>` is gone, and a post made with a token stores its `sub` in `sender_sub`. The Keycloak side and the deployment settings are already live, so the 0.2 release only needs its image deployed; criteria 12 to 15 are then checked by hand, and the secret is rotated.

Milestone v0.3 is built: direct messages to sessions that are not listening, Spec `docs/specs/angelia-net-deliver-direct-messages-to-sessions-that-are-not-listening.md`. The tools `send`, `inbox` and `ack` keep a message in the recipient's inbox until it is acknowledged; the hook `clients/claude-code/angelia-inbox.sh` shows it to a local Claude Code session at its next prompt, and `docs/hosting.md` holds the instruction for cloud sessions. It ships as 0.3.0; after its image is deployed, criteria 11 and 12 are checked by hand.

Milestone v0.4 is built: an inbox key for the hook, Spec `docs/specs/angelia-net-let-the-inbox-hook-read-one-inbox-with-its-own-key.md`. Next to access tokens and the shared secret there is a third credential, an inbox key from the configuration list `Angelia:InboxKeys`, which can call `inbox` for one inbox and nothing else. The hook reads `ANGELIA_INBOX_KEY` and requires `ANGELIA_SUBJECT`; it no longer reads `ANGELIA_SECRET`. It ships as 0.4.0; after its image is deployed, the hook is moved to a key in the order `docs/hosting.md` gives, criterion 10 is checked by hand and the shared secret is rotated.

## Points from the Spec that are easy to miss

The Spec is `docs/specs/angelia-net-let-agent-sessions-message-each-other.md`. Its "Starting point" draft shows the logic only. Do not copy it as is: it uses SQLite, reflection-based tool discovery (`WithToolsFromAssembly`), a header-only token check with plain string comparison, and it lets the server start without a secret. All four go against the Spec's own criteria or the product-line standards.

* **`wait` must not lose a post.** Register for the channel's wake-up signal *before* reading, then sleep on it (criterion 4). The signals are in-process, which is why running more than one instance is out of scope.
* **Clamp inputs on the server.** `read` clamps `limit` to 1–200. `wait` clamps `timeout_seconds` to 1–50 so a call stays under MCP client timeouts.
* **Three credentials, one header.** `Authorization: Bearer <value>` on `/mcp`: a value that matches the secret, compared in constant time, passes; a value that matches an inbox key, compared the same way, passes as a caller of its own kind that can only call `inbox` for its own inbox; any other value is validated as a Keycloak access token. The path form `/mcp/<secret>` of v0.1 is removed and gets 401, but its segment stays redacted in logs and the request span, because old clients keep sending it. Refuse to start with neither OAuth nor a secret, inbox keys or not, or with OAuth or an inbox key only partly configured. Never log the secret, a key or a token: application logs, telemetry and error responses must not contain them.
* **Token checks are exact.** Asymmetric algorithms only, `iss` equal to the authority, the resource in `aud` with no trailing-slash tolerance, 30 s skew, and the required group, else 403. `SigningKeys` owns the key cache: an unknown `kid` fetches the JWKS, one attempt a minute with failures counted, and the request that brought the new key waits for that fetch; keys are due again after 5 minutes, an empty JWKS withdraws them all, a failed fetch keeps them, and they are dropped an hour after the last successful fetch. The tests serve their own JWKS from `TestIdentityProvider` and move the cache's clock with `ManualTime`.
* **Keep the data model open for later.** ADR-285 puts a read-only query API, Blazor components and OIDC in a later Spec, so the v0.1 message table must not block a query API over the same messages.
* **The contract is a build output.** `docs/contract/` is generated from the tool definitions and CI fails when it is stale. Regenerate it in the same change as any change to a tool's name, description or input schema, with the command in AGENTS.md; `ContractTests` fails when it is stale.
* **An inbox is (subject, name).** A token caller always uses its own `sub`; one that passes `subject` gets a tool error, and a token without `sub` has no inbox. A secret caller may pass any `subject`; without it, it uses the secret scope, a null subject. A caller with an inbox key may pass only the subject of its key, and uses that one without it. Direct messages never show up in `read`, `wait` or `list_channels`.
* **`ack` must never hide an unsent message.** `send` takes `SendGate` so commits follow the id order, and `ack` clamps the cursor to the inbox's newest committed message and only moves it forward. `inbox` returns `newest_id` read after its messages, takes the wake-up signal before it reads, and has a fixed batch of 50 with no `limit`.
* **The hook never blocks a prompt and never acknowledges.** Whatever goes wrong, it prints at most one line and exits 0; it never prints the key.
* Client criteria are checked by hand after a deploy, not in CI: 8 to 10 of the first Spec, 12 to 15 of the OAuth Spec, 11 and 12 of the direct-messages Spec, 10 of the inbox key Spec.
