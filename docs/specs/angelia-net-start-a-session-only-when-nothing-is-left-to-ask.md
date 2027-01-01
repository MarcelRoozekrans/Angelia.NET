# Angelia.NET: start a session only when nothing is left to ask

Status: agreed (Marcel, 2026-12-31). Written 2026-12-31 from a chat with Marcel, who asked for sessions that have no questions anymore: everything is asked, or checked, before a session starts. Changed the same day with Marcel's agreement: it builds on skills that already exist in superpowers-extensions instead of new ones. Updated with Marcel's agreement on 2027-01-01, before the build of v0.6; "Open questions" lists what was decided.

## Goal

A worker session never has to ask a human anything, because the hub asked every question and checked every condition before it started the session.

## Context

* Product: Angelia.NET.
* Builds on [Angelia.NET: let a hub session hand tasks to worker sessions on remote machines](angelia-net-let-a-hub-session-hand-tasks-to-worker-sessions-on-remote-machines.md) (v0.5, released as 0.4.3). This Spec follows it, and replaces its waiting message.
* Why: a session that waits for an answer stands still, often at night. The trial for https://github.com/MarcelRoozekrans/Angelia.NET/issues/59 showed that a question menu stops even a session with a goal, and that a trust prompt or an unanswered MCP server prompt keeps a session from starting.
* What exists: harness-lab checks an issue before its runner may build it: the form is complete, no acceptance line contradicts the code, and Verify passes on the unchanged base (product-line ADR-269, in https://github.com/MarcelRoozekrans/product-line/tree/main/docs/adr). The same idea applies here.
* What also exists, in https://github.com/MarcelRoozekrans/superpowers-extensions: `ready-check` checks plans before an unattended run and asks about every gap; `unattended` denies questions in a session, lets it decide by a fixed policy and logs each choice; `coderabbit-merge` and `ci-watch` see a pull request through to its merge. They do not cover this case yet: `ready-check` knows no GitHub milestone, `unattended` ends a single task at a commit without a pull request, and an unattended session does not merge in a repository that CodeRabbit reviews.
* A question has one of two causes, and they need different checks: the **work** is not clear, or the **machine** is not ready. Only a reader can judge the first. A program can check the second.

## Design

### Is the work clear? Checked by the hub

The hub is the chat with Marcel, so it can still ask. Before it starts a session it goes through a fixed list:

* The goal has an end that can be shown: closed issues, green tests, a published page.
* The Spec is agreed and has no open question that touches the work.
* Every issue has its form filled in, and its acceptance lines do not contradict the code or each other.
* Verify passes on the unchanged base (product-line ADR-269).
* The limits are stated: what the session may merge, publish, delete or spend, and what stays with Marcel.
* What the session does when something unexpected comes up is stated: decide it within the Spec, or leave that part out, record it and go on.

Everything the list leaves open is put to Marcel in one round, each question with a proposal. The hub then shows what it will start, and starts it after his go-ahead.

The list is the skill `ready-check`, extended with GitHub milestones. Every hub session can load it, so each one checks the same things. It ends in the goal for the session.

### Is the machine ready? Checked by the agent

A new tool, `check_session`, takes the same input as `spawn_session` and starts nothing. The agent on the machine answers, for each point, whether it is in order:

* the folder is allowed and trusted, and no MCP server in it waits for approval;
* Claude Code is signed in to claude.ai;
* the permission mode does not ask;
* the folder is in a git clone whose remote `origin` can be reached, so a worktree can be made from its default branch. A folder that is not in a git clone fails;
* the session can reach Angelia and the tools the hub names, such as GitHub. The hub names them in `tools`, an optional argument of both `check_session` and `spawn_session`: `github`, or the name of an MCP server on the machine;
* the plugins `unattended`, `ci-watch` and `coderabbit-merge` are installed.

`spawn_session` runs the same check first and refuses to start when a point fails, with every failed point in the error.

### A worktree for every session

* The agent starts every session in a git worktree of its own, outside the clone, at the latest commit of the default branch of `origin`. Sessions cannot overwrite each other's files or switch each other's branch, and several can work on one repository at the same time.
* What is in the clone does not matter: uncommitted changes, another branch, an open session or an old queue file there neither stop a session nor reach it. The check therefore does not look at them. Files that git does not track, such as `.claude/settings.local.json`, are not in the worktree either.
* When a session has ended, in whatever way, the agent removes its worktree if nothing would be lost: no uncommitted or untracked files, and every commit on a branch. Ignored files do not count. When in doubt, it stays. So every commit that the worktree was ever at has to be on a branch, also one that the session replaced itself, for example with an amend or a rebase, or whose branch it deleted after a merge. A file that git was told not to look at, a worktree that the session made inside its own, submodules that it checked out, a rebase that it did not finish, or a process that cannot be ended, keep it there too. Branches live in the clone and stay. Otherwise the worktree stays, and `list_sessions` says so.
* A worktree keeps work apart. It is no security boundary: the session still runs with all rights of the user.

### No questions in the session

* The agent starts every session with `unattended` switched on. Its hook denies questions, and its policy says how the session decides and what it leaves for Marcel. The question menu of Claude Code is off as well, so a session without the hook cannot ask either.
* `unattended` gets a milestone mode: one branch and one pull request per issue, in order, with every choice logged in the pull request. It needs no other superpowers skill, because a repository can rule those out.
* In that mode a fresh Claude, one that did not write the code, reviews every pull request. The session merges its own pull request once such a review of the latest commit has no open finding and CI is green. A risky pull request also waits for CodeRabbit's approval of the latest commit; when the review limit is reached, the session waits and asks for the review again, at most three times. Without an approval after that, the issue is blocked and names the pull request. Risky is a change to sign-in or permissions, to keys, or to code that starts or stops sessions.
* The waiting message disappears. A session that cannot go on posts its result as blocked, with what it needs.
* Marcel can still open a session through Remote Control and steer it. It just never waits for him.

## Scope

**In**

* The skill with the list, and its use by the hub before each start.
* `check_session`, and the same check inside `spawn_session`.
* A git worktree of its own for every session, made and removed by the agent.
* Turning off questions for prompt sessions, and removing the waiting message.
* The milestone mode of `unattended`, and unattended merging in `ci-watch` and `coderabbit-merge`.

**Out**

* Judging inside Angelia.NET whether a goal is clear. The server cannot read a Spec; that is the hub's work.
* Merging a release pull request, releasing, deploying or force-pushing. `unattended` already leaves those to Marcel.
* Fixing what the check finds, such as accepting trust or signing in. The check names it, and Marcel does it.
* The issue runner of harness-lab, which has its own check.
* Going on in the worktree of an earlier session, and copying untracked files into a new one.

## Acceptance criteria

1. `check_session` returns every point with its outcome and starts nothing.
2. `spawn_session` refuses to start when a point fails, and names all failed points at once.
3. An untrusted folder, an MCP server that waits for approval, a missing claude.ai login, a permission mode that asks, a folder that is not in a git clone and a remote that cannot be reached are each found, with a test for each.
4. No session shows a question menu or posts a waiting message. A session that cannot go on posts blocked, with what it needs.
5. The skill leads to one round of questions, each with a proposal, and to no start while a question is open.
6. By hand: a chat is asked to start a milestone with a gap in it, such as an issue without Verify. It asks about the gap first, and starts the session only after the answer.
7. An unattended session works through a milestone with one pull request per issue. It merges each one only after a fresh Claude has reviewed the latest commit and CI is green, and a risky one only after CodeRabbit has approved the latest commit as well. It never merges a release pull request.
8. Every choice the session made on its own is listed in the pull request it belongs to.
9. Two sessions started in the same folder run at the same time, each in a worktree of its own from the latest default branch. The branch and the files of the clone stay as they were.
10. After a session has ended, its worktree is gone when nothing would be lost. Otherwise it is still there, and `list_sessions` says so.

## Open questions

None. Decided by Marcel on 2026-12-31: the skill lives in the superpowers-extensions repository.

Decided by Marcel on 2027-01-01:

* The hub names the tools a session needs in one optional argument, `tools`, on both tools.
* Every session gets a git worktree of its own. This replaces three points of the check that were agreed earlier: a clean and up-to-date clone, no other open session in it, and no open item in an old queue file.
* A fresh Claude reviews every pull request, and only risky ones also wait for CodeRabbit.
* GitHub milestones are the queue.
* A folder that is not a git clone fails the check.

## Tasks

Planned as two parts. The skills do not depend on v0.5. The issues for Angelia.NET were created once v0.5 was merged, so their acceptance lines could be checked against the code they change.

In superpowers-extensions, all three in https://github.com/MarcelRoozekrans/superpowers-extensions/pull/215:

1. `ready-check` checks a GitHub milestone and ends in a goal (criteria 5 and 6).
2. `unattended` gets a milestone mode (criteria 7 and 8).
3. `ci-watch` and `coderabbit-merge` merge unattended, and wait for CodeRabbit on risky pull requests (criterion 7).

In Angelia.NET, milestone [v0.6: start a session only when nothing is left to ask](https://github.com/MarcelRoozekrans/Angelia.NET/milestone/6), which starts with the bug [#78](https://github.com/MarcelRoozekrans/Angelia.NET/issues/78):

4. The agent checks whether a machine is ready, and the server offers `check_session` (criteria 1 and 3): [#79](https://github.com/MarcelRoozekrans/Angelia.NET/issues/79), [#80](https://github.com/MarcelRoozekrans/Angelia.NET/issues/80) and [#81](https://github.com/MarcelRoozekrans/Angelia.NET/issues/81).
5. Every session gets a git worktree of its own (criteria 9 and 10): [#86](https://github.com/MarcelRoozekrans/Angelia.NET/issues/86). `spawn_session` runs the check first and names every failed point (criterion 2): [#82](https://github.com/MarcelRoozekrans/Angelia.NET/issues/82).
6. Every session starts with `unattended` switched on and cannot ask, and the waiting message is gone (criterion 4): [#83](https://github.com/MarcelRoozekrans/Angelia.NET/issues/83).
7. The documentation of the agent describes the check and what to do about each failed point: [#84](https://github.com/MarcelRoozekrans/Angelia.NET/issues/84).

Criterion 6 is checked by hand after the release.

## Status

agreed
