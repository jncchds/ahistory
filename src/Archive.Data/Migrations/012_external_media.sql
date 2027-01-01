-- Files the archive knows and does not hold (decisions.md D40).
--
-- A copy beside the save stays the default. These rows exist only for an import that was told to
-- leave its files where they are, and a save with none of them is self-contained.

-- Where a file can be read from when it is not in the media folder.
--
-- The path is inside the export folder, with forward slashes, and the folder is the import's own
-- source_path. That one is absolute and always was; where it is on THIS machine, when it has moved,
-- is a setting of the machine and never written here (P7).
--
-- The hash is what makes this safe. The next export of the same account reuses a name like
-- photos/photo_3.jpg for another picture, so a file that no longer matches is not shown.
-- modified_unix_ms only saves reading it again to find that out.
--
-- A row is removed when the file is copied in, so "is anything outside?" is "is this empty?".
CREATE TABLE media_location (
    media_hash       TEXT    NOT NULL REFERENCES media (hash) ON DELETE CASCADE,
    import_id        TEXT    NOT NULL REFERENCES import (id) ON DELETE CASCADE,
    path             TEXT    NOT NULL,
    modified_unix_ms INTEGER NOT NULL,
    PRIMARY KEY (media_hash, import_id, path)
) STRICT;

CREATE INDEX ix_media_location_import ON media_location (import_id);

-- What an attachment is, when there is no file to have a media row. Left on Telegram until someone
-- opens it, a video should say that it is one, and how large, before it is fetched.
ALTER TABLE message_media ADD COLUMN expected_kind  TEXT;
ALTER TABLE message_media ADD COLUMN expected_bytes INTEGER;
