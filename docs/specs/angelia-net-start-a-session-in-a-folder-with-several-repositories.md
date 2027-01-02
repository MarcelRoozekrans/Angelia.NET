# Angelia.NET: start a session in a folder with several repositories

Status: agreed (Marcel, 2027-01-02). Written the same day from a chat with Marcel, and planned as v0.7.

## Goal

A hub can start one session that works on several repositories at once, in a folder that holds them side by side.

## Context

* Product: Angelia.NET.
* Follows [Angelia.NET: start a session only when nothing is left to ask](angelia-net-start-a-session-only-when-nothing-is-left-to-ask.md) (v0.6). That Spec gives every session a git worktree of one clone, and a folder that is not a git clone fails the check.
* Why: Marcel has folders that hold several repositories which belong together, and works on them in one session (2027-01-02). Such a folder is no git repository itself. One holds about 16 of them, with a `CLAUDE.md` and an `.mcp.json` of its own that no repository contains.
* Today a Remote Control server serves these folders. Its sessions work in the clones themselves, so two sessions can get in each other's way.
* The first step towards starting every session on a machine through Angelia.NET, without Remote Control servers next to it.

## Design

* **The config says that a folder is a group.** The agent does not guess it. Its repositories are the git clones directly in that folder.
* **The hub names the repositories** the session needs, with a new optional argument `repositories` on `check_session` and `spawn_session`. `list_machines` shows which ones a group has, by name and without a path.
* **One folder per session, with a worktree for each named repository** under its own name, at the latest commit of its default branch. So a path such as `../other-repository` works as it does in the group itself.
* **The session folder is a hidden folder inside the group.** It then gets the trust and the `CLAUDE.md` of the group by itself, as the trial below showed.
* **The instructions of each repository count too.** The agent passes the worktrees with `--add-dir` and sets `CLAUDE_CODE_ADDITIONAL_DIRECTORIES_CLAUDE_MD=1`.
* **The MCP servers of the group work only when Marcel approved them for the group himself.** The agent passes the names of exactly those servers in `--settings`, as `enabledMcpjsonServers`. It approves nothing on its own: a server that is not approved fails the check.
* **The check runs for the group and for every named repository,** and names the repository with each point that fails. Marcel trusts the group and each of its clones once, by hand.
* Everything else stays as in v0.6: no questions, a result on its own channel, and worktrees that stay.

### Trial on 2027-01-02

Tried on a Linux machine with Claude Code 2.1.358, in a made-up group with two repositories and one MCP server. Each row is the first start in a new session folder, with the group already trusted.

| Session starts in | Dialog that stops it | Sees the group's `CLAUDE.md` | Sees a repository's `CLAUDE.md` |
|-------------------|----------------------|----------------------------|-------------------------------|
| A folder inside the group | MCP server           | yes                        | no                            |
| The group itself  | none                 | yes                        | no                            |
| One of the worktrees | trust and MCP server, once per clone | yes                        | yes                           |
| A folder outside the group, with links to both files | trust and MCP server | yes                        | no                            |
| **A folder inside the group, with the three settings of the design** | **none**             | **yes**                    | **yes**                       |

* In every row the session could call the MCP server, after the approval where one was asked.
* **The MCP approval of the group does not reach a folder in it.** An approval given in the session folder is forgotten at the next start. That is why the agent has to pass it.
* **Each clone needs its own trust,** also inside a trusted group. Without it, a worktree passed with `--add-dir` brings up one more dialog.
* **A worktree is no wall.** When told to, a session in `auto` mode changed a file in the clone next to its session folder, without asking.

Limits: one run per row, one MCP server, and not started through the agent.

## Scope

**In**

* Groups in the agent's config, in `list_machines`, in the check and in the start.

**Out**

* Groups in groups, and repositories from different groups in one session.
* One pull request over several repositories. Each repository gets its own.
* Cloning a repository that is not on the machine.
* Removing worktrees: https://github.com/MarcelRoozekrans/Angelia.NET/issues/95.

## Acceptance criteria

1. Given a group with three clones, when a hub starts a session with two of them, then the session has a worktree of those two, side by side, and the clones stay as they were.
2. Two sessions in the same group, with the same repository, run at the same time without touching each other's files.
3. A name that is not in the group, a clone that is not trusted or whose `origin` cannot be reached, and an MCP server of the group that is not approved each fail the check by name, and nothing is started or left behind.
4. The session starts without a dialog, has read the `CLAUDE.md` of the group and of each named repository, and can call a tool of an approved MCP server of the group.
5. `repositories` on a folder that is not a group is refused, and a start in such a folder works as in v0.6.
6. By hand: a chat starts a session in a real group that changes two repositories and opens a pull request in each.

## Open questions

None.

* Decided by Marcel on 2027-01-02: a session gets only the repositories that the hub names. Without names the check fails and lists them.
* Answered by the trial of 2027-01-02: a session folder inside the group gets the trust and the `CLAUDE.md` of the group, and needs three settings for the rest.
* Decided by Marcel on 2027-01-02: a session cannot add a repository halfway. It ends as blocked and says which one it needs, and the hub starts a new session with it.

## Tasks

Milestone [v0.7: start a session in a folder with several repositories](https://github.com/MarcelRoozekrans/Angelia.NET/milestone/7):

1. A start no longer fails when the last other session closes at that moment: https://github.com/MarcelRoozekrans/Angelia.NET/issues/94.
2. The agent knows groups, and `list_machines` shows them: https://github.com/MarcelRoozekrans/Angelia.NET/issues/102.
3. A hub names the repositories (criteria 3 and 5): https://github.com/MarcelRoozekrans/Angelia.NET/issues/103.
4. The agent checks the group and every named repository (criterion 3): https://github.com/MarcelRoozekrans/Angelia.NET/issues/104.
5. The session starts with a worktree for each (criteria 1, 2 and 4): https://github.com/MarcelRoozekrans/Angelia.NET/issues/105.
6. The manual describes groups: https://github.com/MarcelRoozekrans/Angelia.NET/issues/106. Criterion 6 is checked by hand after the release.

## Status

agreed
