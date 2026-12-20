# ADR-285: Angelia.NET ships the MCP mailbox first and gets the ADR-265 shape in a later Spec

## Status

accepted (2026-12-20)

## Context

Product-line [ADR-265](https://github.com/MarcelRoozekrans/product-line/blob/main/docs/adr/0265-give-each-product-a-standalone-host-a-query-api-and-blazor-components.md) says every product that has a server part or keeps data gets a standalone host, a query API described by OpenAPI, Blazor components that use only that API, OIDC sign-in, OpenTelemetry, optional co-hosting and visibility as in Themis.NET.

Angelia.NET is an MCP server that keeps messages, so ADR-265 applies to it. Its first Spec, [Angelia.NET: let agent sessions message each other](../specs/angelia-net-let-agent-sessions-message-each-other.md), covers only the MCP mailbox: the tools `post`, `read`, `wait` and `list_channels`, a shared secret, and PostgreSQL storage. Specs are kept small, with separate functionality in its own Spec. OIDC sign-in is already planned as a separate Spec, which replaces the path secret for clients that cannot send a header.

Options considered: the ADR-265 shape later in its own Spec; an exception (Angelia.NET as a thin relay without a dashboard); or the full shape in the first Spec.

## Decision

* The first version of Angelia.NET is the MCP mailbox from its first Spec.
* The ADR-265 shape (query API, Blazor components, OIDC sign-in, OpenTelemetry, optional co-hosting, visibility) follows in its own Spec, together with or after the OIDC Spec.
* Angelia.NET is not exempt from ADR-265.

## Consequences

* v0.1 has a standalone host but no query API, components or OIDC; a dashboard is not possible until the later Spec.
* The data model of v0.1 must not block a later read-only query API over the same messages.
* Until the later Spec, the shared secret is the only access control.

## Open questions

* When the ADR-265 Spec for Angelia.NET is written.
