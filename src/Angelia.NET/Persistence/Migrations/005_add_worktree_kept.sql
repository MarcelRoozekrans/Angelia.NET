-- Whether the git worktree of a session stayed on its machine when it ended, because something in it would be lost or
-- because that is not certain. The agent says so in its last report; an older agent makes no worktrees and never does.
ALTER TABLE sessions ADD COLUMN worktree_kept boolean NOT NULL DEFAULT false;
