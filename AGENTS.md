# Working on Angelia.NET

These rules are for any AI coding session that builds Angelia.NET, including unattended runs.

## Start here

* Read the product-line standards first: https://github.com/MarcelRoozekrans/product-line/blob/main/standards.md. They hold the rules for every product in the line (Native AOT, warnings as errors, ZeroAlloc libraries first, Result values, no EF Core in applications, security boundaries that fail closed, and the rules for unattended build sessions). The decisions behind them are in that repository's `docs/adr/`.
* Then read every Spec in `docs/specs/` and every ADR in `docs/adr/` of this repository. They say what Angelia.NET does and why. The issues of a milestone each link to their Spec.
* From the start of the build, these documents are the source. If a criterion changes while building, update the Spec in `docs/specs/` in the same pull request and mention it in the issue.

## No superpowers skills

Do not use the superpowers skills (`superpowers:*`) in this repository. Work straight from the Specs in `docs/specs/` and the ADRs in `docs/adr/`.

## Unattended runs

When you are given one goal, such as "finish milestone v0.1", work through the issues of that milestone in the order of their dependencies, following the unattended rules in `standards.md`. At the end, leave a short summary in the milestone's last pull request or in a comment on its issues: what was built, and which open questions were written down.

## What is specific to Angelia.NET

* Angelia.NET is an MCP server over Streamable HTTP: a mailbox through which separate agent sessions post and read messages on named channels, and send each other direct messages that wait in an inbox until the recipient acknowledges them.
* `Angelia.NET.Agent`, in the same repository, is a worker agent for Linux machines: a hub starts Claude Code sessions on a machine through the server and that agent.
* It starts from the ZeroAlloc template `za-vertical-slice` (`dotnet new install ZeroAlloc.Templates`), one slice per MCP tool (product-line ADR-264).
* Storage is PostgreSQL through ZeroAlloc.ORM with plain SQL migrations (product-line ADR-228). Tests run against a real PostgreSQL; CI provides it as a service container.
* Native AOT is a requirement (product-line ADR-222): tool registration and JSON serialization use source generation, no runtime reflection.
* The server refuses to start with neither OAuth nor a secret configured, also when it has inbox or worker keys, or with OAuth or an inbox key only partly configured (product-line ADR-231).
* The MCP tool list, the worker endpoints and the Protected Resource Metadata are generated into `docs/contract/` and CI fails when they are stale (product-line ADR-262).
* Target .NET 10. Package ids, if any, are `Angelia.NET` and `Angelia.NET.*` (product-line ADR-013).

## Commands

The integration tests and the server need PostgreSQL. Start one with Docker and point both at it:

```sh
docker run -d --name angelia-pg -e POSTGRES_USER=angelia -e POSTGRES_PASSWORD=angelia -p 127.0.0.1:55432:5432 postgres:19
export ANGELIA_TEST_POSTGRES="Host=localhost;Port=55432;Username=angelia;Password=angelia;Database=angelia"   # tests: each fixture creates and drops a database of its own
export ConnectionStrings__Postgres="$ANGELIA_TEST_POSTGRES"   # the server; migrations run at start-up
export Angelia__Secret="$(openssl rand -hex 32)"   # the server refuses to start with neither the secret nor OAuth
# Optional, for OAuth access tokens; all three or none. Tests bring their own authorization server.
# export Angelia__OAuth__Authority="https://<auth host>/realms/<realm>" Angelia__OAuth__Resource="https://<host>/mcp" Angelia__OAuth__RequiredGroup="angelia-users"
```

```sh
dotnet build -c Release                     # whole solution; warnings, AOT and trimming warnings are errors
dotnet test                                 # unit, convention and integration tests
dotnet test tests/Angelia.NET.IntegrationTests --filter "FullyQualifiedName~McpEndpointTests"   # one class or test
ANGELIA_UPDATE_CONTRACT=1 dotnet test tests/Angelia.NET.IntegrationTests --filter FullyQualifiedName~ContractTests   # regenerate docs/contract after a tool change
dotnet publish src/Angelia.NET -c Release -r linux-x64   # Native AOT binary; needs clang
dotnet publish src/Angelia.NET.Agent -c Release -r linux-x64   # the agent, also Native AOT
dotnet run --project src/Angelia.NET        # run the server locally; MCP endpoint at /mcp
docker build -t angelia-net .                # the container image; see docs/hosting.md
ANGELIA_URL=http://localhost:8080 ANGELIA_SECRET="$Angelia__Secret" tests/smoke/smoke.sh   # smoke-test a running server; add ANGELIA_RESOURCE and ANGELIA_AUTHORITY when it has OAuth
# Test the Claude Code inbox hook against a running server. Start the server with an inbox key for a test inbox:
#   key="$(openssl rand -hex 32)"
#   export Angelia__InboxKeys__0__Sha256="$(printf %s "$key" | sha256sum | cut -d ' ' -f 1)" Angelia__InboxKeys__0__Subject=hook-test-user Angelia__InboxKeys__0__Name=hook-test
ANGELIA_URL=http://localhost:8080 ANGELIA_SECRET="$Angelia__Secret" ANGELIA_TEST_INBOX_KEY="$key" ANGELIA_TEST_SUBJECT=hook-test-user ANGELIA_TEST_NAME=hook-test tests/hook/hook-test.sh
```

## Layout

* `src/Angelia.NET/Features/<Tool>/` holds one slice per MCP tool: the mediator request, its handler and a static `<Name>Tool` class with the tool's definition and invoker. Each tool is listed by hand in `Mcp/McpTools.cs`, so registration needs no reflection; the convention tests check the slice shape.
* A tool reads its arguments with `Mcp/ToolArguments.cs` and sends its request through the mediator. Expected failures come back as `Result` values; the validation behavior returns `Result<T, ValidationError>` instead of throwing, and `Mcp/ToolResults.cs` turns them into MCP tool errors. Tool results are JSON from the source-generated `Common/JsonContext.cs`.
* Direct messages are the slices `Send`, `Inbox` and `Ack`, over the tables `direct_messages` and `inbox_cursors`. An inbox is an `InboxAddress`, the token subject and a name; `ToolArguments.InboxSubject` decides which subject a call acts on, and `ToolArguments.InboxName` keeps an inbox key to its own inbox. `send` inserts under `SendGate` and `post` under `PostGate`, both an `InsertGate`, so commits follow the id order. `wait` sleeps on `ChannelSignals` and `inbox` with a timeout on `InboxSignals`, both a `WakeSignals` in `Common/`.
* `clients/claude-code/angelia-inbox.sh` is the hook that shows a local Claude Code session its inbox, which it reads with an inbox key from `ANGELIA_INBOX_KEY`; it does not read `ANGELIA_SECRET`; `tests/hook/hook-test.sh` tests it against a running server, and CI runs it against the container image.
* `Persistence/Migrations/*.sql` are plain SQL migrations, embedded and applied at start-up by ZeroAlloc.ORM's `MigrationRunner`. Each slice holds its own `[Query]` or `[Command]` SQL.
* `Security/` guards the endpoint. `AccessGate` accepts `Authorization: Bearer <value>`: a value that matches the shared secret passes, a value that matches an inbox key passes as a caller that can only read one inbox, and any other value is validated as an OAuth access token by `AccessTokens`, ASP.NET Core's JWT bearer handler, against the keys `SigningKeys` fetches and caches, at most one fetch a minute, and must carry the required group, or it gets 403. Everything else gets 401, with a challenge that points to the Protected Resource Metadata when OAuth is on. Any path below `/mcp`, the removed path form `/mcp/<secret>`, gets 401 before routing even with a valid header, so the secret in it never reaches routing's logs. Only the health checks `/healthz`, liveness, and `/readyz`, readiness with a PostgreSQL check in `Persistence/DatabaseHealthCheck.cs`, and with OAuth the metadata are open. `OAuthOptions` reads the three OAuth settings and `ProtectedResourceMetadataEndpoints` serves the metadata from them; `RefreshGate` is the one-fetch-a-minute limit and `SecurityLog` the security log messages. `AccessSettings` refuses to start with neither OAuth nor a secret, or with the OAuth settings only partly there. The secret and the inbox keys are compared as SHA-256 hashes in constant time. Neither the secret, a key nor a token may reach a log or a trace: the hosting diagnostics stay at Warning in code, a rejected token is logged with its reason only, and `SecretRedaction` replaces the segment after `/mcp/` in the request span's `url.path`, because an old client may still send the secret there.
* `Workers/` holds what the agents on machines use: `WorkerEndpoints` maps `POST /workers/{machine}/...`, which are not MCP tools, and `Machines` keeps in memory what each machine last reported. `WorkerKeys` reads `Angelia:Workers`, a name and a key hash per machine. `AccessGate` lets only a worker key through to a path below `/workers`, compared without regard to case as routing does, and refuses a worker key everywhere else; it marks the request with a `WorkerKeyIdentity`, and `WorkerEndpoints` checks that its machine is the one in the path. A worker endpoint is mapped with `MapWorkerPost`, registers its JSON types in `Common/WorkerJsonContext.cs` and ends up in `docs/contract/worker-openapi.json`.
* `src/Angelia.NET.Agent/` is the agent, a console app for Linux that connects out to the server and opens no port. `docs/agent.md` is its manual, and the release workflow attaches its binary to a release. It does not share code with the server; `docs/contract/worker-openapi.json` is what they agree on, and `tests/Angelia.NET.IntegrationTests/Agent/` runs the two against each other. `Configuration/AgentConfigFile` reads the config, checks every setting and names the wrong ones, never the worker key, which is a `WorkerKey` so that printing the settings does not show it. `Server/IWorkerApi` is the ZeroAlloc.Rest client; `ServerConnection` makes it by hand, without `IHttpClientFactory`, whose logging would see the key, follows no redirect and uses a proxy only for https. `Server/HeartbeatService` reports at every interval and logs only a change.
* The agent's `Sessions/` starts and stops Claude Code. `docs/agent-notes.md` holds the behaviour of Claude Code and tmux that it is built on. Text of a hub is in two places only, the name behind `=` and the first input behind fixed text, both made in `ClaudeCommand`, and it never becomes an argument of tmux: `Tmux` starts the agent's own binary with `launch` and a file, and `Launcher` starts `claude` without a shell. The checker of a goal sees only the conversation, so the condition may not depend on the system prompt or on the name of the MCP server. The launcher stays as the parent of the session: it is a child subreaper, so a process that detaches or clears its environment becomes its child, and it ends everything that is left once `claude` has ended. Every process of a session also carries `ANGELIA_AGENT_SESSION=<id>` in its environment; the agent finds and ends them by it, in `SessionProcesses`, and by nothing else. `SessionManager` checks folder and maximum again and runs `SessionCheck` before it makes a worktree, so a machine that is not ready refuses with every failed point and nothing is made or fetched, `RequestService` fetches, `WatchService` sees a session end, and `ReportService` sends each state until the server has it. The agent keeps no list of sessions on disk: the tmux server outlives it, so after a restart `WatchService` takes over the sessions it finds there before anything else runs. The answer to a heartbeat lists the sessions the server takes for running with the age of their last result; `SessionManager.ToStop` picks the ones that are gone and the ones past the result time-out. The tests run a real tmux with `StandIn` for `claude`, in a real git clone.
* `FolderCheck` says for a folder, as a list of `CheckPoint`, whether a worktree for a session can be made from it. It changes nothing in the clone, a point that cannot be determined is failed, and no advice holds a path. `Command` runs such a command without a shell and `Git` adds what keeps git from asking anything. A command that can run something from the configuration of a folder runs only once the trust of that folder is accepted.
* `ClaudeCheck` adds the points about Claude Code: the sign-in, the permission mode, MCP servers that wait for approval, the connection to Angelia and the plugins. It reads what the commands in `docs/agent-notes.md` print and never logs that, because it holds account data. These commands also run in a folder that is not trusted, because Claude Code then runs nothing from it itself. `SessionCheck` runs both checks and gives one list. In the tests `StandIn.Answer` sets what `claude` prints, and it is ready by default, because every start runs the check.
* `check_session` is the slice `CheckSession` for a hub and `AnswerCheck` for the agent. It takes the input of `spawn_session`, which both read and refuse through `SessionRequest`. `Checks` keeps a check in memory for as long as its call waits; the fetch of the agent hands it out once, after its transaction, and `CheckAnswers` in the agent runs `SessionCheck` and posts the points. Nothing about a check is in the database. The tools that a hub names to `spawn_session` are, in the column `tools`, one on each line, because the agent checks them before the start.
* `Worktrees` gives every session a git worktree of its own in `<state>/worktrees/<id>`, at the latest commit of the default branch of `origin`. It writes no branch and no remote-tracking ref in the clone: it fetches the commit without a ref. Starts in one clone take turns. The agent never removes a worktree that a session was started in, because it cannot tell for certain that nothing in it is still needed; removing them is https://github.com/MarcelRoozekrans/Angelia.NET/issues/95. Only one that it could not finish is cleared away, in the same start and before any session is in it. When an agent is killed while it makes one, that one stays too. The report of the end of a session says whether the folder is there, and nothing else about it; its path is in the log and never in a report.
* Sessions are the slices `SpawnSession`, `ListSessions` and `StopSession` for a hub and `FetchRequests` and `ReportSession` for the agent, over the table `sessions`. `SpawnGate` makes counting a machine's sessions and adding one a single step. The agent long-polls `requests` on `WorkerSignals`; the statement that marks a request as fetched also returns it, so it is handed out at most once. The tools sleep on `SessionSignals` until the agent reports. `SessionLifecycle` holds what they share: it takes back a request nobody fetched and fails a session nobody reported on. An agent's last report always counts, because it sees the process. `SessionText` refuses text that cannot be meant as text, such as a prompt that starts with `/`, and `SessionMessages` says which message on a session's channel is a result.
* A tool about machines or their sessions sets `SpawnClientsOnly` on its `McpTool`: `McpServerSetup` then refuses every caller but a token with a `sub` and an `azp` in `Angelia:Spawn:AllowedClients`, read by `SpawnClients`. Without that setting it refuses everyone.
* An inbox key can call `inbox` for one inbox and nothing else. `InboxKeys` reads the list `Angelia:InboxKeys`, the hash, subject and name of each key, and refuses to start on an invalid or duplicate entry; `AccessSettings` also refuses a key that is the shared secret. A request without a user is read as the shared secret, so `AccessGate` marks a request with a key with an `InboxKeyIdentity`, which `ToolCaller` reads back. A tool is closed to keys unless its `McpTool` sets `OpenToInboxKeys`; `McpServerSetup` checks that before the tool runs. A tool that opens itself must limit the call to the key's inbox.
* `Mcp/McpServerSetup.cs` serves `tools/list` and `tools/call` from that list over Streamable HTTP, in stateless mode.

## Commits

* Conventional commits. No AI signatures and no nested parentheses in a commit body (see `standards.md`, Public text).
