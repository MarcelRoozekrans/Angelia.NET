# The worker agent

`Angelia.NET.Agent` lets a hub, such as a claude.ai chat, start a Claude Code session on one of your machines, follow it and stop it. It is a small program for Linux that runs as a user service. It connects out to your Angelia.NET server, asks for work, and starts each session in a tmux window of its own. It opens no port, and nothing connects to the machine.

**Starting a session is running code on that machine.** What a hub can do there is limited by the config of the agent, which only you can change: which folders, how many sessions and which permission mode. Read [Safety](#safety) before you install it.

## What the machine needs first

* **Linux on x64 with glibc 2.39 or newer**, such as Debian 13 or Ubuntu 24.04, with systemd and **tmux**.
* **Claude Code, signed in to claude.ai.** Run `claude auth login` and sign in with your account. Remote Control does not work with an API key or a token from `claude setup-token`.
* **Angelia connected in Claude Code**, so a session can post its result. Either the claude.ai connector of your account or a server added with `claude mcp add --scope user`; see [Configuring each client](hosting.md#configuring-each-client). Sign in to it once, and check with `/mcp` that it is connected.
* **Permission to post.** Allow the tool in `~/.claude/settings.json`, with the name the server has on this machine. Without it the post can be refused, also in the mode `auto`, and then the hub hears nothing:

  ```json
  { "permissions": { "allow": ["mcp__angelia__post"] } }
  ```

  The check does not see this one, so look at it yourself.

* **Three plugins** of the marketplace [superpowers-extensions](https://github.com/MarcelRoozekrans/superpowers-extensions): `unattended`, which decides what a session does when nobody answers, and `ci-watch` and `coderabbit-merge`, with which it gets a pull request merged.

  ```sh
  claude plugin marketplace add MarcelRoozekrans/superpowers-extensions
  claude plugin install unattended
  claude plugin install ci-watch
  claude plugin install coderabbit-merge
  ```

  Their hooks run `node`, so that must be on the `PATH` of the service in step 5 below. One that a version manager such as nvm put in your home folder is not. The check does not see this one either.

* **A git clone** for every folder that you want to offer. The folder is the clone or a folder in it. Its remote `origin` must have a default branch, and the agent must be able to reach it without a question, so with a key or a saved sign-in that works from a user service. `git ls-remote --symref origin HEAD` in the folder shows both.

* **Trusted folders.** Run `claude` once in every folder that you want to offer and accept the trust dialog, and any question about an MCP server in that folder. In a git repository the root counts, also for a folder in it and for its worktrees. The agent never accepts trust itself: it refuses a folder that is not trusted, and ends a session that gets stuck in a dialog.

* **A permission mode that does not ask**, which is a setting of the agent: see [The permission mode](#the-permission-mode).

The agent checks most of these before every start, and [The points of the check](#the-points-of-the-check) says what to do about each one that fails. The server must be at least the version of the agent; see [Upgrade](#upgrade).

## Install it

**1. Make a worker key** on the machine, readable by you only, and show its hash:

```sh
mkdir -p ~/.config/angelia-agent
(umask 077; rm -f ~/.config/angelia-agent/worker.key; openssl rand -hex 32 | tr -d '\n' > ~/.config/angelia-agent/worker.key)
sha256sum < ~/.config/angelia-agent/worker.key | cut -d ' ' -f 1
```

**2. Add the machine to the server**, with that hash, and allow the client of your hub. For a claude.ai chat that is the client id you gave to the connector, `angelia-claude-ai`. Restart the server. [Machines](hosting.md#machines) has the details.

```sh
  -e Angelia__Workers__0__Name="<machine>" \
  -e Angelia__Workers__0__Sha256="<sha256 of the key>" \
  -e Angelia__Spawn__AllowedClients__0="angelia-claude-ai" \
```

**3. Download the agent** of a [release](https://github.com/MarcelRoozekrans/Angelia.NET/releases) and check it:

```sh
cd "$(mktemp -d)"
base=https://github.com/MarcelRoozekrans/Angelia.NET/releases/download/v<version>
curl -fLO "$base/Angelia.NET.Agent-linux-x64" -fLO "$base/Angelia.NET.Agent-linux-x64.sha256" &&
  sha256sum --check Angelia.NET.Agent-linux-x64.sha256 &&
  install -D -m 755 Angelia.NET.Agent-linux-x64 ~/.local/bin/angelia-agent
```

**4. Write the config**, `~/.config/angelia-agent/config.json`:

```json
{
  "server": "https://<host>",
  "machine": "<machine>",
  "worker_key_file": "worker.key",
  "claude": "/home/<user>/.local/bin/claude",
  "permission_mode": "auto",
  "max_sessions": 2,
  "folders": {
    "app": "/home/<user>/projects/app"
  }
}
```

**5. Add the service**, `~/.config/systemd/user/angelia-agent.service`, after `mkdir -p ~/.config/systemd/user`:

```ini
[Unit]
Description=Angelia.NET worker agent

[Service]
ExecStart=%h/.local/bin/angelia-agent
# The sessions find their tools on this PATH.
Environment=PATH=%h/.local/bin:/usr/local/bin:/usr/bin:/bin
# Only the agent is stopped with the service. The sessions run on, and the next start takes them over.
KillMode=process
# When a session runs out of memory, only that process ends.
OOMPolicy=continue
Restart=always
RestartSec=10
# 78 means that the config is wrong. Trying again does not help.
RestartPreventExitStatus=78

[Install]
WantedBy=default.target
```

**6. Start it**, now and at every boot. Without `enable-linger` your services, and the sessions with them, end when you log out. When it says `Access denied`, run `sudo loginctl enable-linger "$USER"` once.

```sh
loginctl enable-linger
systemctl --user daemon-reload
systemctl --user enable --now angelia-agent
journalctl --user -u angelia-agent -n 20
```

The log says `The heartbeat works` once the server knows the machine, and `list_machines` in your hub shows it as online. When something in the config is wrong, the agent does not start and the log names the setting.

## Upgrade

Keep this order:

1. **The server.** An older server does not know everything that a newer agent sends.
2. **The plugins**, on every machine, because the new agent starts no session without them. Install what is missing as in "What the machine needs first", and update what is there:

   ```sh
   claude plugin marketplace update superpowers-extensions
   claude plugin update unattended@superpowers-extensions
   claude plugin update ci-watch@superpowers-extensions
   claude plugin update coderabbit-merge@superpowers-extensions
   ```

3. **The agent**, on every machine. Repeat step 3 of "Install it" and run `systemctl --user restart angelia-agent`. Use `install` as there and not `cp`: a session holds the old file open, and `cp` cannot write over that.

Sessions keep running, with what they were started with. Then ask your hub for a `check_session` on each machine.

## The config

`~/.config/angelia-agent/config.json`, or the file after `--config`. A setting that does not exist is an error, so a typing mistake does not go unnoticed. Comments are allowed. Restart the service after a change.

| Setting | Required | What it is |
|---|---|---|
| `server` | yes | The address of the server without a path, `https://<host>`. Plain http is refused, except to the machine itself, because the worker key goes over this connection. |
| `machine` | yes | The name of this machine, as in `Angelia__Workers__<n>__Name`. |
| `worker_key_file` | one of these | A file with the worker key. A relative path starts at the folder of the config. |
| `worker_key` | one of these | The key itself. Prefer the file, so that the config holds no secret. The environment variable `ANGELIA_WORKER_KEY` works too and goes before both. |
| `claude` | yes | The full path of the `claude` command. Use the path that `command -v claude` prints and not the versioned file it links to, so that updates of Claude Code are picked up. |
| `permission_mode` | yes | The permission mode of every session: `auto`, `dontAsk` or `bypassPermissions`. The config also takes `acceptEdits`, `manual` and `plan`, but these ask, so no session starts with them. See [The permission mode](#the-permission-mode). |
| `max_sessions` | yes | How many sessions may run at the same time, from 1 to 100. A request above it is refused, not queued. |
| `folders` | yes | The folders a session may start in, at most 100: a short key, which is all that a hub sees, and the full path. |
| `result_timeout_hours` | no | How long a session stays open after it posted its last result, when the hub does not stop it. 24 by default; a fraction such as `0.5` works. |
| `heartbeat_seconds` | no | How often the agent reports that it is there, from 1 to 300. 15 by default. After three missed reports the machine is offline. |

Two agents for one account share their files. Run one agent per account.

## The permission mode

A session that a hub starts has nobody in front of it. A goal keeps the session working, but it approves nothing: with a mode that asks for permission, the session would stand still at the first question. So the mode decides what happens unattended:

* `auto` lets Claude Code decide for itself which actions are safe, and normally does not stop to ask. It suits goals. After it refused an action 3 times in a row or 20 times in all, [Claude Code asks for permission again](https://code.claude.com/docs/en/permission-modes).
* `dontAsk` never asks: it refuses everything that your allow rules do not name. It is the strictest mode that still works unattended, when those rules cover the work.
* `acceptEdits`, `plan` and `manual` ask, so the agent refuses to start a session with them.
* `bypassPermissions` runs everything without a check. Use it only on a machine or in a container that you can afford to lose. Claude Code asks once to accept this mode, so start it by hand first.

A hub cannot choose or change the mode. Your own allow and deny rules in `~/.claude/settings.json` and in the project apply as well. So do your `ask` rules: an action that matches one waits for your permission in every mode but `dontAsk`, which refuses it. Keep those out of what a session needs.

## Safety

* **Who can start a session.** Only a signed-in user, through an OAuth client in `Angelia__Spawn__AllowedClients`. The shared secret, an inbox key and a worker key cannot, and without that setting nobody can.
* **What a session can reach.** It runs as your Linux user, with everything that user can read, change and run. The folder is where it starts, not a wall around it. For a real boundary, run the agent under an account of its own.
* **What the text of a hub can do.** It reaches the session as a task and nothing else: not as an option of `claude`, a shell command or another slash command. It is still an instruction to an agent with your rights, so allow only clients that you trust.
* **Why a session cannot start others.** Otherwise one bad instruction, for example in a web page that a session reads, could start sessions on all your machines. Two things prevent it. Claude Code signs in to Angelia with a client id of its own, `angelia-claude-code`, which is not in the list. And because a session can also use the claude.ai connector of your account, which has the client id of a chat, the agent starts every session with the five tools for machines turned off. That stops a session that follows a bad instruction with its tools. It is no wall against code that the session runs: that code has your sign-in of Claude Code. To shut that door too, set `"disableClaudeAiConnectors": true` in `~/.claude/settings.json` on the machine and connect Angelia with `claude mcp add`.
* **What the server knows.** Folder keys, names, tasks, the tools that a hub named, states, Remote Control links, whether the worktree of a session stayed, and why a start failed, which can name plugins and MCP servers of the machine. It holds no path of a folder, no worker key, only its hash, and no login of the machine.
* **What others can read.** The channel of a session is an ordinary channel, so everyone who may use your server can read a result. The sessions are told to put no secrets in it.

When a worker key leaks, whoever has it can read the tasks for that one machine and report wrong states for it. It cannot start or stop anything. Make a new key, replace the hash on the server and restart both.

## Use it from a claude.ai chat

The chat needs the Angelia connector, with the client id that is in the list. Then ask for it in your own words, for example:

> Use Angelia. See which machines are online, check whether a session that needs GitHub can start, and start one on `workstation` in the folder `app` with this goal: the test suite passes without skipped tests, and the change is on a branch with an open pull request. Wait for its result, tell me what it did, and then stop the session.

The chat uses these tools for it:

1. `list_machines` shows each machine, whether it is online, and its folder keys.
2. `check_session` says whether the session could start, and starts nothing. It takes the same input as `spawn_session`, so also exactly one of `goal` and `prompt`:

   ```json
   {
     "machine": "workstation",
     "folder": "app",
     "name": "green tests",
     "goal": "The test suite passes without skipped tests, and the change is on a branch with an open pull request. Or stop after 20 turns.",
     "tools": ["github"]
   }
   ```

   `tools` is what the session needs next to Angelia: `github` for the GitHub CLI, or the name of an MCP server on that machine. Leave it out when it needs nothing else. The answer has `ready`, and every point with its outcome. For a point that failed it says what to do on the machine; [The points of the check](#the-points-of-the-check) explains them all.
3. `spawn_session` starts the session, with that same input, and returns its `id` and its `channel`:

   ```json
   {
     "machine": "workstation",
     "folder": "app",
     "name": "green tests",
     "goal": "The test suite passes without skipped tests, and the change is on a branch with an open pull request. Or stop after 20 turns.",
     "tools": ["github"]
   }
   ```

   With `goal` the session works, turn after turn, until the goal holds and its result is posted. With `prompt` instead it does a task once. The machine does the check again first, and when a point fails it starts nothing and names them all.

   A session asks no questions and never waits for an answer, so settle every question before the start. What it still needs to know is in its result.
4. `wait` on the channel of the session returns its message. A result starts with `Result: done`, `Result: failed` or `Result: blocked`, with a summary and open questions. One that is blocked says what it needs.
5. `list_sessions` shows the state of every session you started, its Remote Control link and whether a result was posted. Look there when `wait` keeps returning nothing: a session that could not reach Angelia posts no result.
6. `stop_session` ends the session and everything it started.

A good goal says what must be true at the end and how that shows, and has a limit such as a number of turns. The agent adds that the result must be posted.

## The points of the check

`check_session` reports these points, and `spawn_session` starts nothing when one of them fails. Each is `ok`, `failed` or `not_checked`. The last one means that it could not be looked at because of another point, so solve that one first. Solve them on the machine, as the user that the agent runs as, and check again.

| Point | What it means | What to do when it failed |
|---|---|---|
| `folder` | The folder is in the config of the agent and exists. | Choose a folder that `list_machines` shows, or correct `folders` in the config and restart the agent. |
| `folder_trust` | You accepted that Claude Code trusts the folder. In a git repository that is the trust of its root. | Run `claude` in the folder once and accept the trust dialog. |
| `git_clone` | The folder is in a git clone with a remote `origin`, so a session can get a worktree of its own. | Run `git remote get-url origin` in the folder and solve what it says, or offer a folder in a clone. git must be on the `PATH` of the service. |
| `git_remote` | `origin` can be reached without a question and has a default branch. It is not checked as long as the folder is not trusted. | Run `git ls-remote --symref origin HEAD` in the folder and solve what it says. When it works there but not for the agent, it needs something that only your terminal has, such as a key in an `ssh-agent`. |
| `claude_sign_in` | Claude Code is signed in to claude.ai, which Remote Control needs. | Run `claude auth login` and sign in with the claude.ai account. An API key does not work. |
| `permission_mode` | The mode in the config does not ask. | Set `permission_mode` to `auto`, `dontAsk` or `bypassPermissions` and restart the agent. Read [The permission mode](#the-permission-mode) first: the last one is dangerous, and you must accept it once by hand. |
| `mcp_servers` | No MCP server in the folder, for example of its `.mcp.json`, waits for your approval. | Run `claude` in the folder once and answer for each server. When the servers could not be listed, run `claude mcp list` there and solve what it says. |
| `angelia` | Claude Code is connected to this Angelia server, so the session can post its result. The address of the connection must have the same host as `server` in the config; its name does not matter. | Add the server, with that host, as a claude.ai connector or with `claude mcp add --scope user`, and sign in to it with `/mcp`. |
| `plugins` | `unattended`, `ci-watch` and `coderabbit-merge` are installed and enabled. | Install the ones it names as in [What the machine needs first](#what-the-machine-needs-first), or turn them on with `claude plugin enable <plugin>`. |
| `tool:<name>` | One for each name in `tools`. `github`: the GitHub CLI is signed in to github.com. Any other name: an MCP server with that name is connected. For a claude.ai connector the name works with and without `claude.ai` in front of it. | `github`: run `gh auth status` and solve what it says, or sign in with `gh auth login`. When it works there but not for the agent, `gh` is not on the `PATH` of the service, or its sign-in is in a variable that only your terminal has. Any other: run `claude mcp list` in the folder to see the names and states, and add the server or sign in to it with `/mcp`. |

Also when every point is in order, some things can still go wrong, because the check does not look at them:

* **Permission to post.** Without the rule in [What the machine needs first](#what-the-machine-needs-first) the result of the session may not arrive.
* **A permission later on.** An `ask` rule of yours, or `auto` after it refused too much, can still make a session stand still. See [The permission mode](#the-permission-mode).
* **`node` on the `PATH` of the service.** Without it the hooks of the plugins do not run, and the session misses the rules of `unattended`. It still cannot show a question menu.
* **The latest default branch of `origin`.** The check looks at your clone, whatever branch that is on. When you offer a folder in the clone that the default branch does not have, no worktree can be made for it. When the default branch has an MCP server that your clone does not have yet, the session stops at its start dialogs.
* **The mode `bypassPermissions`** that you never accepted by hand can also stop a session at its start dialogs.
* **The number of sessions.** `spawn_session` refuses one above `max_sessions`.
* **The task.** Whether it is clear is up to you and the hub.

## Follow a session yourself

* **In the Claude app** or at the link from `list_sessions`. The session has the name that the hub gave it. You can steer it there, or take over. It asks you no questions.
* **On the machine**, in tmux: `tmux -S ~/.local/state/angelia-agent/tmux.sock attach -t <id>`. Leave with `Ctrl-b d`.

A session that ended its task stays open until the hub stops it or the time-out passes. When you end `claude` yourself, the agent reports the session as stopped.

## The worktree of a session

Every session works in a git worktree of its own, `~/.local/state/angelia-agent/worktrees/<id>`, which starts at the latest commit of the default branch of `origin`. Your clone stays as it is. Files that git does not track there, such as a `.env` or installed packages, are not in the worktree, so a session makes what it needs or says in its result what is missing.

The worktree stays after the session, and the agent never removes it. `list_sessions` says so, and the log of the agent has the path. To remove one:

1. Look at what is in it, with `git status`, `git fetch origin` and `git log HEAD --not --branches --remotes` in the folder. Without the fetch, the last one also shows commits of `origin` that your clone does not have yet. With it, it shows only the commits that are on no branch. Those are lost with the worktree, so give them a branch with `git branch <name>` when you want to keep them. `git reflog` shows older ones, for example from before an amend.
2. Run `git worktree remove --force <folder>` in the clone. `--force` also removes changes and untracked files.

`git worktree list` in the clone shows all of them.

## When something is wrong

| What you see | What it means |
|---|---|
| `the server does not know this worker key` | The hash on the server is not that of this key. Hash it without a line break, and restart the server. |
| `the worker key is for a machine with another name` | `machine` in the config is not the name in the server's entry. |
| `spawn_session` says that the machine is not ready | It names every point that failed, with what to do about it. Nothing was started. Solve them all on the machine and start again. [The points of the check](#the-points-of-the-check) says more about each. |
| `check_session` says that the machine did not answer in time | The agent is older than the server and does not know the check, or it is busy or gone. Look at `journalctl --user -u angelia-agent`, and [upgrade](#upgrade) the agent. |
| `spawn_session` says that the session did not get past its start dialogs | Run `claude` in that folder, with the latest default branch of `origin` in it, and answer what it asks, such as a new MCP server. |
| A session runs, but no result comes | Open it through Remote Control. It may stand still at a permission, as [The permission mode](#the-permission-mode) explains, the post may have been refused because the tool is not in your allow rules, or Angelia is not connected in Claude Code there. |
| The tools for machines are refused in your chat | The client id of its connector is not in `Angelia__Spawn__AllowedClients`. |

## Remove it

Stop your sessions first, and look at their worktrees as in "The worktree of a session": the last command below deletes every one that is left, with everything in it. After that, `git worktree prune` in each clone makes git forget them. Then:

```sh
systemctl --user disable --now angelia-agent
tmux -S ~/.local/state/angelia-agent/tmux.sock kill-server
rm -r ~/.local/bin/angelia-agent ~/.config/angelia-agent ~/.config/systemd/user/angelia-agent.service ~/.local/state/angelia-agent
```

Remove the entry of the machine from the server and restart it.
