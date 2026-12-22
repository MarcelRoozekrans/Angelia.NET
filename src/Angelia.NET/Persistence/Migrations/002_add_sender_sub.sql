-- The verified author of a post: the subject of the OAuth access token it came with. Null for a
-- post made with the shared secret and for every post from before v0.2. The tool output does not
-- show it; a later query API can (ADR-285).
ALTER TABLE messages ADD COLUMN sender_sub text NULL;
