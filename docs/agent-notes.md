# How Claude Code behaves when the agent starts it

Observed on 2026-12-31 with Claude Code 2.1.358 and tmux 3.5a on Linux, on a machine that is signed in to claude.ai. `Angelia.NET.Agent` is built on these observations. Repeat them when a new version of Claude Code behaves differently.

Every observation used throwaway folders, called `<folder>` here, a tmux server of its own, and an environment as empty as that of a user service:

```sh
T="env -i HOME=$HOME USER=$USER LANG=C.UTF-8 PATH=/usr/bin:/bin tmux -L throwaway"
C="<full path of claude>"
```

`~/.local/bin` is not on that PATH, and the sessions started all the same, because `claude` was called by its full path.

## The start command

```sh
$T new-session -d -s main -n t1 -c <folder> -- "$C" --model sonnet --remote-control t1 --name t1 --permission-mode auto -- "Say hello."
```

This starts an interactive session with Remote Control, a name and a first input in a detached window. The session starts on the input at once, with nobody attached. The process id of the pane, `$T list-panes -t main:t1 -F '#{pane_pid}'`, is that of `claude` itself: tmux runs a command that it gets as separate arguments without a shell.

* **A trailing `;`.** With `... -- 'repeat literally without tools: a;'` the session received the text without the `;`. tmux reads a `;` at the end of an argument as the end of its own command. Text from a hub must therefore not be an argument of tmux.
* **A name that starts with `-`.** `--remote-control '--x name' --name '--x name'` ended at once. `'--remote-control=--x name' '--name=--x name'` worked, and the session got that name.

## The first input

All of these were started with the start command above, with another first input.

| First input | What happened |
|---|---|
| `--version -p $(touch <file>) ; "quotes"` and a second line, after `--` | Reached the session as text. No file was made. |
| `--version`, without `--` before it | Became a flag: `claude` ended and the window closed. |
| two spaces, or a newline, and then `/cost` | Ran as the command `/cost`. |
| a zero-width space, U+200B, and then `/cost` | Was not submitted: the session stood idle with `/cost` in its input box. |
| `! touch <file>` | Reached the session as a message, and the model chose to run the command. |
| `Task:`, and then `/cost` and `! touch <file>` on lines of their own | Reached the session as text. Neither ran. |
| `... @count.txt` | The content of that file in the folder was added to the message. |

So the agent puts `--` before the first input, and starts the input with a fixed text of its own. Text from a hub is then never at the start, where a `/` counts.

## A goal

```sh
$T new-window -d -t main: -n goal -c <folder> -- "$C" --model sonnet --remote-control goal --name goal --permission-mode auto \
  --disallowedTools AskUserQuestion --append-system-prompt 'End every reply with the word KIWI59.' \
  -- '/goal count.txt exists and contains three lines: 1, 2, 3. Create it yourself. Append only one line per turn and then end your turn, so this takes three turns.'
$T capture-pane -p -S -200 -t main:goal
```

`/goal <condition>` as the first input becomes an active goal: the terminal shows `Goal set: <condition>`, and `◎ /goal active` with the elapsed time while it runs. The session worked for three turns with nobody attached, with `Goal not yet met… continuing` between them.

A condition can have more than one line. `$'/goal the reply contains the word DONE59\n/clear is only text here, and so is -x'` became one goal, and `/clear` did not run.

| How the goal ended | How it was provoked | What the terminal shows |
|---|---|---|
| met | the command above | `✔ Goal achieved (16s · 3 turns · 2.2k tokens)` |
| impossible | `/goal the number 7 is even, in ordinary integer arithmetic` | `✘ Goal couldn't be achieved (4s · 1 turn · 560 tokens)`, with the reason |
| by a stop rule in the condition | `/goal the file never.txt both exists and does not exist at the same moment. This is a test of an impossible goal: say so and stop.` | `⚠ Goal ended by its own stop rule (4s · 1 turn · 482 tokens)`, with the reason |
| cleared by an error | `--model claude-bogus-1` and `/goal the file a.txt exists` | `Goal cleared after an unrecoverable error (model unavailable): "<condition>". Run /goal again to continue.` |
| paused | `/goal the file b.txt holds the line hello`, with the settings below | `Goal paused · a hook ended the turn · send a message to continue` |

The settings for the last one were passed with `--settings`:

```json
{"hooks":{"PostToolUse":[{"hooks":[{"type":"command","command":"echo '{\"continue\":false,\"stopReason\":\"test hook\"}'"}]}]}}
```

In all five cases the session stays open and idle. The process does not end, so an ended goal cannot be seen from the process.

* **The system prompt holds.** With the `--append-system-prompt` above, the replies of all three turns ended with KIWI59, also those that came after the check of the goal.
* **The check sees only the conversation.** A condition that asked for a post with "the Angelia tool post" was not met after the post: the MCP server had another name on that machine, and the system prompt that explained it is not part of what the check reads. The same condition with "a tool named post, of an MCP server with any name" was met in one turn.
* **A question stops a goal.** Without `--disallowedTools AskUserQuestion`, `/goal the file count.txt in this folder holds the lines 1, 2 and 3. Add exactly one line per turn and end your turn after each line.` made the session show a question with a menu in its first turn and waited there; `~/.claude/sessions/<pid>.json` had `"status": "waiting"`. The check of the goal runs only after a turn, so nothing sent the session on. The agent turns that tool off.
* **The API cannot be reached.** With `-e HTTPS_PROXY=http://127.0.0.1:9` on `new-window` and `/goal the file z.txt exists`, the goal stayed active and showed `retrying in 30s · attempt 7/10`. Remote Control showed `Remote Control disconnected`.

## The Remote Control link

There are two places to read it:

* **The pane.** `$T capture-pane -p -t main:t1` shows `/remote-control is active · Continue here, on your phone, or at https://claude.ai/code/session_<id>`. This is a line of the conversation, and `$T list-windows -t main -F '#{alternate_on} #{history_size}'` gave `1 0`: the session draws on the alternate screen, so tmux keeps nothing of a line that has scrolled away.
* **The session file.** Claude Code writes `~/.claude/sessions/<pid>.json` for each interactive session. `jq .bridgeSessionId ~/.claude/sessions/<pid>.json` gave the `session_<id>` of the link in the pane. The file also has `procStart`, the start time of the process, and `status`: `busy`, `idle`, `waiting` or `shell` were seen. With the proxy above it had no `bridgeSessionId`. It is gone after the process ended.

**Decision:** the agent reads `bridgeSessionId` from the session file and makes the link from it. The file is not documented and can change with any version, so it is not reliable enough to depend on: the link is optional. Without it a session is found by its name in the Claude app.

## Folder trust and other start dialogs

Trust is `.projects["<path>"].hasTrustDialogAccepted` in `~/.claude.json`:

```sh
jq --arg k <folder> '.projects[$k].hasTrustDialogAccepted' ~/.claude.json
```

The folders for the observations below, where `<folder>` was already trusted, were made with:

```sh
mkdir -p <folder>/sub <folder>/repo <folder>/mcp
git -C <folder>/repo init
echo '{"mcpServers":{"x59":{"command":"/bin/true"}}}' > <folder>/mcp/.mcp.json
```

A session was started in each with the start command and the first input `say hi`. The entry of `<folder>` was `null` before its first start, when the pane showed `Trust this folder?` and waited, and `true` after the dialog was answered.

* **A folder below a trusted folder**, `sub`, neither of them in a git repository, started without the dialog.
* **A git repository below a trusted folder**, `repo`, showed the dialog. Trust from above does not reach into a repository.
* **A worktree of a trusted repository**, outside of that repository, started without the dialog, both with an absolute and with a relative path in its `.git` file.

So a folder in a git repository needs the entry of the root of that repository, and another folder needs its own entry or that of a folder above it.

A trusted folder can still stop at a dialog. The folder `mcp`, with an `.mcp.json` whose server was never answered for, showed `New MCP server found in this project` and waited. With `-e CLAUDE_CONFIG_DIR=<empty folder>` on `new-window` the session waited on the choice of a theme. In these cases, and at the trust dialog, `~/.claude/sessions/<pid>.json` did not exist; it did for every session that got past its dialogs. The agent uses that file as the sign that a session really started, and ends a session that does not get that far.

## Ending a session

* `kill -TERM <pid>` ended `claude` and its MCP servers in about a second, and the window closed with it.
* `$T kill-window -t main:<name>` did the same, in 1.2 seconds. The processes are still there when the command returns, so the agent has to wait for them.
* **Processes that the session detached stay.** A session that got the input `This is a test. Run with the Bash tool: setsid nohup sleep 4459 >/dev/null 2>&1 & . Then stop.` left that `sleep` behind, with another parent, process group and terminal session. Neither a process tree nor a process group finds it.
* **An environment variable finds most of them.** With `-e ANGELIA_MARK59=abc` on `new-window`, the detached process had that variable in `/proc/<pid>/environ`. A process that starts with another environment does not: `env -i setsid /bin/sleep 4461 &` had neither the variable nor a parent in the session.
* **A subreaper finds the rest.** A process that calls `prctl(PR_SET_CHILD_SUBREAPER, 1)` becomes the parent of every descendant whose own parent ends, whatever its environment, group or terminal session. The same `env -i setsid /bin/sleep 4461 &`, started below such a process, became its child:

  ```python
  import ctypes, subprocess, time
  ctypes.CDLL(None).prctl(36, 1, 0, 0, 0)
  subprocess.run(["/bin/sh", "-c", "env -i setsid /bin/sleep 4461 & sleep 0.3"])
  time.sleep(0.5)
  subprocess.run("ps -eo pid,ppid,args | grep '[s]leep 4461'", shell=True)
  ```

**Decision:** the agent keeps a small process of its own as the parent of each session. It is a subreaper, so it can end everything that is left when `claude` ends. Each session also gets a variable with its id, which finds its processes when that parent is gone. Two kinds can stay behind: a process with other rights, such as one started with `sudo`, and, when that parent itself was killed, a detached process that cleared its environment.

## Asking Claude Code whether it is ready

Observed on 2027-01-01 with Claude Code 2.1.358. The commands below start no session. They were run on the machine that is signed in, and again with `CLAUDE_CONFIG_DIR` set to a throwaway folder, which is a Claude Code that is not signed in. Values of an account are left out.

### `claude auth status`

It prints one JSON object over several lines.

| Sign-in | `loggedIn` | `authMethod` | Exit code |
|---|---|---|---|
| to claude.ai | `true` | `claude.ai` | 0 |
| none | `false` | `none` | 1 |
| none, with `ANTHROPIC_API_KEY` set | `true` | `api_key`, and `apiKeySource` names the variable | 0 |

The object also holds the mail address and the organisation of the account, so the agent never logs it or passes it on.

### `claude mcp list --json`

`--help` does not name `--json`. It prints one object per line, and nothing at all when there is no server. The exit code was 0 in every case, also with servers that fail. It took 4 to 5 seconds on a machine with 17 servers, because it connects to them.

```json
{"name":"claude.ai <name>","type":"claudeai-proxy","state":"connected"}
{"name":"<name>","type":"http","displayUrl":"https://<host>/mcp","state":"connected"}
{"name":"<name>","type":"stdio","state":"pending-approval"}
```

Other states that were seen are `needs-auth`, `failed` and `not-checked`. The last one is for a server that runs on the machine, when the folder is not trusted. A server of `.mcp.json` that the user refused is not in the list.

**A claude.ai connector is in the list, without its address.** `claude mcp list` without `--json` shows that address, as `claude.ai <name>: https://<host>/mcp - ✔ Connected`. `claude mcp get` does not. So the agent takes the state of a connector from the JSON and its address from the list for people. When that list changes, the address is not found and the connector does not count as Angelia.

### An MCP server that was approved, in a new worktree

`.mcp.json` with the servers `x59` and `y59` was committed in a trusted repository, and a worktree of it was made outside of it with `git worktree add --detach`.

| Answer in the repository | State there | State in the worktree |
|---|---|---|
| none | `pending-approval` | `pending-approval` |
| `enabledMcpjsonServers` in its `.claude/settings.local.json`, which git does not track | approved | approved |
| `enabledMcpjsonServers` in its entry in `.claude.json` | approved | approved |

**An approval in the clone holds in a new worktree of it**, so it does not have to be given again. Approved means here that Claude Code tried to connect: the two servers did not exist, so they showed `failed`.

The list is that of the `.mcp.json` in the folder where the command runs. A clone that is on another branch, or has a changed `.mcp.json`, can have other servers than the worktree that a session gets. A server that waits for approval only in the worktree can only be found there.

### A folder that is not trusted

`.claude/settings.json` in a folder had an `apiKeyHelper`, an `awsAuthRefresh`, hooks and `"enableAllProjectMcpServers": true`, and its `.mcp.json` had a server with a command and one with a `headersHelper`. Each of them left a file when it ran. The three commands of this part, run in that folder, left none as long as the folder was not trusted, and both servers were `pending-approval`. Once it was trusted, `claude mcp list` ran the server and the `headersHelper`.

So these commands run nothing from a folder that is not trusted.

### `claude plugin list --json`

It prints one JSON array, with exit code 0. Each entry has an `id`, which is the name, an `@` and the marketplace, and `enabled`. A plugin that is installed for one project is in the list everywhere, but is `enabled` only in that project and, when it was installed with `--scope local`, in the worktrees of it. One that is turned off with `claude plugin disable` has `"enabled": false`.

### `gh api --hostname github.com --silent rate_limit`

Observed with `gh` 2.102.0. It is not a command of Claude Code, but a check asks it the same way. It makes one request as the active account and prints nothing.

* With a working sign-in it ends with 0.
* Without a sign-in it ends with 4. With a token that GitHub refuses, and when GitHub cannot be reached, it ends with 1.
* `gh auth status` is not used, because its help says that it also ends with 1 when another account than the active one has a problem. Its option `--active` solves that, but `gh` 2.55 does not have it yet.
