-- Whether the git worktree of a session that ended is still on its machine, because something in it would be lost. The
-- agent says so in its last report; an older agent makes no worktrees and never does.
ALTER TABLE sessions ADD COLUMN worktree_kept boolean NOT NULL DEFAULT false;
