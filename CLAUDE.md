# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

The instructions for this repo live in AGENTS.md, which other tools read too.

@AGENTS.md

## Current state

Milestone v0.1 is built: the four tools on PostgreSQL, the shared secret, CI, the generated contract in `docs/contract/` and the container image, which `docs/hosting.md` covers. The build, test, publish and image commands are in AGENTS.md under Commands. CI builds the image and runs `tests/smoke/smoke.sh` against it; only the release workflow pushes it, to ghcr.io, when release-please cuts a release.

## Points from the Spec that are easy to miss

The Spec is `docs/specs/angelia-net-let-agent-sessions-message-each-other.md`. Its "Starting point" draft shows the logic only. Do not copy it as is: it uses SQLite, reflection-based tool discovery (`WithToolsFromAssembly`), a header-only token check with plain string comparison, and it lets the server start without a secret. All four go against the Spec's own criteria or the product-line standards.

* **`wait` must not lose a post.** Register for the channel's wake-up signal *before* reading, then sleep on it (criterion 4). The signals are in-process, which is why running more than one instance is out of scope.
* **Clamp inputs on the server.** `read` clamps `limit` to 1–200. `wait` clamps `timeout_seconds` to 1–50 so a call stays under MCP client timeouts.
* **One secret, two routes.** `Authorization: Bearer <secret>` on `/mcp` and the path form `/mcp/<secret>` for claude.ai custom connectors, which cannot send headers. Compare in constant time, return 401 for a missing or wrong secret, and refuse to start when none is configured. Never log the secret: application logs, telemetry and error responses must not contain it, so redact the `/mcp/<secret>` segment before the request path is logged. The reverse proxy masking its own access logs, from the Spec's deploy note, does not cover the application.
* **Keep the data model open for later.** ADR-285 puts a read-only query API, Blazor components and OIDC in a later Spec, so the v0.1 message table must not block a query API over the same messages.
* **The contract is a build output.** `docs/contract/` is generated from the tool definitions and CI fails when it is stale. Regenerate it in the same change as any change to a tool's name, description or input schema, with the command in AGENTS.md; `ContractTests` fails when it is stale.
* Criteria 8 to 10 (Claude Code, claude.ai and opencode clients) are checked by hand after a deploy, not in CI.
