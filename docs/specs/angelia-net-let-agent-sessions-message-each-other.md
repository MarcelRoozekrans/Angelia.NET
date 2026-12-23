# Angelia.NET: let agent sessions message each other

Status: agreed (Marcel, 2026-12-20). Written 2026-12-20 from a chat with Marcel. Auth, template, store, hosting, client support and name decided by Marcel on 2026-12-20. Aligned with the product-line standards the same day: PostgreSQL instead of SQLite (ADR-228), fail closed without a secret (ADR-231), a generated interaction contract (ADR-262), and the ADR-265 shape in a later Spec (ADR-285).

## Goal

Agent sessions that can't reach each other (a claude.ai cloud session, a local Claude Code Remote Control session, or another MCP client such as opencode) can exchange messages through one shared MCP server.

## Context

* Product: Angelia.NET (working name SessionRelay.NET until 2026-12-20).
* ADR references: ADR-284 and ADR-285 are in `docs/adr/` of this repository; the other ADRs (ADR-222, ADR-228, ADR-231, ADR-262, ADR-264, ADR-265) are product-line ADRs in https://github.com/MarcelRoozekrans/product-line/tree/main/docs/adr.
* Repository: https://github.com/MarcelRoozekrans/Angelia.NET
* Why: Claude's own agent messaging only reaches agents inside one session. Notifications can arrive from other sessions, but a session can't address another one directly. The workarounds today are shared state (a Git repo, an Outline doc, the memory store) or a scheduled task, which are slow or one-way.
* A cloud session's shell can only reach allowlisted hosts. Connector calls don't go through that shell, so the server has to be reached as an MCP connector, not over plain HTTP from the shell.
* A claude.ai custom connector can't send a fixed bearer header, so claude.ai reaches the server through a secret in the URL path until the OAuth Spec lands.
* Build: starts from the ZeroAlloc template `za-vertical-slice` (ADR-264), one slice per MCP tool. Store: PostgreSQL through ZeroAlloc.ORM with plain SQL migrations (ADR-228). Hosting: the home lab, behind the reverse proxy. The product follows the product-line standards (github.com/MarcelRoozekrans/product-line, standards.md).
* Deploy note: the reverse proxy masks the path secret in its access logs. If the secret leaks anyway, rotate it in the server config.

## Scope

**In**

* An MCP server over Streamable HTTP with the tools `post`, `read`, `wait` and `list_channels`.
* Named channels. Every message has an increasing id, a channel, a sender name, a body and a timestamp.
* Long-poll `wait` that returns as soon as a new message is posted, capped at 50 s per call so it stays under MCP call timeouts.
* Persistent storage in PostgreSQL, so messages survive a restart.
* The MCP tool list generated into `docs/contract/` as the interaction contract, with a CI check that fails when it is stale (ADR-262).
* Client-agnostic: any MCP client that speaks Streamable HTTP can use it (Claude Code, claude.ai, opencode and others), with no client-specific code.
* One shared secret, accepted two ways: as `Authorization: Bearer <secret>` for clients that can send headers, and as a path segment (`/mcp/<secret>`) for clients that can't, such as a claude.ai custom connector.

**Out**

* OAuth: its own Spec, [Angelia.NET: let MCP clients sign in through Keycloak](angelia-net-let-mcp-clients-sign-in-through-keycloak.md). Keycloak, not MagicLink.NET, is the authorization server (Marcel, 2026-12-22). It replaces the path secret for claude.ai.
* Per-channel permissions, message deletion or retention, attachments.
* Push to sessions. A session only sees messages when it calls `read` or `wait`. Direct messages that wait for a session until its next turn are in [Angelia.NET: deliver direct messages to sessions that are not listening](angelia-net-deliver-direct-messages-to-sessions-that-are-not-listening.md).
* Presence (who is listening now) and session registration. The `from` field names the sender; presence gets its own Spec if it turns out to be needed.
* The ADR-265 shape (query API, Blazor components, OIDC sign-in, dashboard). It follows in its own Spec (ADR-285).
* Running more than one server instance: `wait` wake-ups are in-process.

## Acceptance criteria


 1. `post(channel, from, body)` stores the message and returns its id. Ids increase within the server.
 2. `read(channel, after_id, limit)` returns messages with an id above `after_id` in id order, without blocking. `limit` is clamped to 1–200.
 3. `wait(channel, after_id, timeout_seconds)` returns at once when such messages exist. Otherwise it returns within about one second of a matching `post`, or an empty list when the timeout runs out. The timeout is clamped to 1–50 s.
 4. A `post` made between a `wait`'s check and its sleep is not missed.
 5. `list_channels()` returns each channel with its last id and message count.
 6. Messages are still there after a server restart.
 7. The server refuses to start when no secret is configured (fail closed, ADR-231). A request gets 401 unless it carries `Authorization: Bearer <secret>` or calls `/mcp/<secret>`; a wrong secret in the header or the path also gets 401. The exceptions are the health checks, which answer only Healthy or Unhealthy without the secret, so a reverse proxy or orchestrator can use them without knowing it: `/healthz` for liveness, which checks only that the server runs, and `/readyz` for readiness, which also checks that PostgreSQL answers (Marcel, 2026-12-22).
 8. A Claude Code session and a second MCP client can hold a back-and-forth conversation on one channel, using `wait` to listen.
 9. A claude.ai custom connector set to `https://<host>/mcp/<secret>` can call all four tools.
10. An opencode session, configured as a remote MCP server with the bearer header, can call all four tools.
11. `docs/contract/` holds the generated MCP tool list (names, descriptions, input schemas) and a README over it, and CI fails when a tool change leaves it stale.
12. The server builds and ships as Native AOT, and CI enforces it (ADR-222).

## Open questions

None. Presence moved to Out and log masking to the deploy note (Marcel, 2026-12-20).

## Starting point (draft code)

Marcel agreed this draft may be reused. It has not been compiled yet (written without a .NET SDK), so check it against the current MCP C# SDK. It is a reference for the logic only: the build starts from `za-vertical-slice`, ports each tool into its own slice, replaces the SQLite code with ZeroAlloc.ORM on PostgreSQL, adds the path-secret route and fails closed without a secret. The template targets Native AOT, so tool registration and JSON serialization must be AOT-safe.

`SessionRelay.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RootNamespace>SessionRelay</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="ModelContextProtocol.AspNetCore" Version="*-*" />
    <PackageReference Include="Microsoft.Data.Sqlite" Version="10.*" />
  </ItemGroup>
</Project>
```

`Program.cs`

```csharp
// SessionRelay.NET — minimal MCP "mailbox" so separate Claude sessions can talk.
// Transport: MCP Streamable HTTP. Storage: SQLite. Wake-ups: in-process signals.
using System.Collections.Concurrent;
using System.ComponentModel;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Server;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<Mailbox>(_ =>
    new Mailbox(builder.Configuration["Relay:Db"] ?? "Data Source=relay.db"));
builder.Services.AddMcpServer().WithHttpTransport().WithToolsFromAssembly();

var app = builder.Build();

// Minimal shared-secret gate for now. For a claude.ai connector, swap in OAuth (MagicLink.NET).
var token = app.Configuration["Relay:Token"];
app.Use(async (ctx, next) =>
{
    if (!string.IsNullOrEmpty(token) &&
        ctx.Request.Headers.Authorization != $"Bearer {token}")
    { ctx.Response.StatusCode = 401; return; }
    await next();
});

app.MapMcp("/mcp");
app.Run();

public sealed record Message(long Id, string Channel, string From, string Body, DateTimeOffset At);

public sealed class Mailbox
{
    private readonly string _cs;
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _signals = new();

    public Mailbox(string cs)
    {
        _cs = cs;
        using var c = Open();
        Exec(c, """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS messages(
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              channel TEXT NOT NULL, sender TEXT NOT NULL,
              body TEXT NOT NULL, at TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_channel_id ON messages(channel, id);
            """);
    }

    public long Post(string channel, string from, string body)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO messages(channel,sender,body,at) VALUES($c,$f,$b,$a) RETURNING id";
        cmd.Parameters.AddWithValue("$c", channel);
        cmd.Parameters.AddWithValue("$f", from);
        cmd.Parameters.AddWithValue("$b", body);
        cmd.Parameters.AddWithValue("$a", DateTimeOffset.UtcNow.ToString("O"));
        var id = (long)cmd.ExecuteScalar()!;
        if (_signals.TryRemove(channel, out var tcs)) tcs.TrySetResult();
        return id;
    }

    public List<Message> Read(string channel, long afterId, int limit)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id,channel,sender,body,at FROM messages WHERE channel=$c AND id>$a ORDER BY id LIMIT $l";
        cmd.Parameters.AddWithValue("$c", channel);
        cmd.Parameters.AddWithValue("$a", afterId);
        cmd.Parameters.AddWithValue("$l", Math.Clamp(limit, 1, 200));
        using var r = cmd.ExecuteReader();
        var list = new List<Message>();
        while (r.Read())
            list.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3),
                         DateTimeOffset.Parse(r.GetString(4))));
        return list;
    }

    public async Task<List<Message>> Wait(string channel, long afterId, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            // Register before reading so a post between read and wait can't be missed.
            var tcs = _signals.GetOrAdd(channel, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
            var msgs = Read(channel, afterId, 50);
            var left = deadline - DateTime.UtcNow;
            if (msgs.Count > 0 || left <= TimeSpan.Zero) return msgs;
            try { await tcs.Task.WaitAsync(left, ct); } catch (TimeoutException) { }
        }
    }

    public List<(string Channel, long LastId, int Count)> Channels()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT channel, MAX(id), COUNT(*) FROM messages GROUP BY channel ORDER BY MAX(id) DESC";
        using var r = cmd.ExecuteReader();
        var list = new List<(string, long, int)>();
        while (r.Read()) list.Add((r.GetString(0), r.GetInt64(1), r.GetInt32(2)));
        return list;
    }

    private SqliteConnection Open() { var c = new SqliteConnection(_cs); c.Open(); return c; }
    private static void Exec(SqliteConnection c, string sql)
    { using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
}

[McpServerToolType]
public static class RelayTools
{
    [McpServerTool(Name = "post"), Description("Post a message to a channel. Returns the message id.")]
    public static long Post(Mailbox box,
        [Description("Channel name, e.g. 'cloud<->local'")] string channel,
        [Description("Who is speaking, e.g. 'cloud' or 'local-rc'")] string from,
        [Description("Message text (Markdown ok)")] string body)
        => box.Post(channel, from, body);

    [McpServerTool(Name = "read"), Description("Read messages with id greater than after_id. Non-blocking.")]
    public static List<Message> Read(Mailbox box, string channel, long after_id = 0, int limit = 50)
        => box.Read(channel, after_id, limit);

    [McpServerTool(Name = "wait"), Description(
        "Long-poll: block until a message after after_id arrives or timeout (max 50 s). " +
        "Call again with the last id to keep listening.")]
    public static Task<List<Message>> Wait(Mailbox box, string channel, long after_id,
        int timeout_seconds = 30, CancellationToken ct = default)
        => box.Wait(channel, after_id, TimeSpan.FromSeconds(Math.Clamp(timeout_seconds, 1, 50)), ct);

    [McpServerTool(Name = "list_channels"), Description("List channels with last message id and count.")]
    public static object ListChannels(Mailbox box)
        => box.Channels().Select(c => new { c.Channel, last_id = c.LastId, count = c.Count });
}
```

Known gaps in the draft: one signal per channel wakes every waiter, which is fine at this scale; the token check compares strings directly instead of in constant time.

## Tasks

The issues of milestone `v0.1: agent sessions can message each other` in this repository. Criteria 8 to 10 are checked by hand after the deploy, as listed in the milestone.

## Status

agreed
