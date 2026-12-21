PRAGMA foreign_keys=ON;
BEGIN IMMEDIATE;
CREATE TEMP TABLE MvpF6Guard(Valid INTEGER NOT NULL CHECK(Valid=1));
INSERT INTO MvpF6Guard SELECT CASE WHEN
 (SELECT count(*) FROM SchemaMigrations WHERE Id IN
 ('MVP-A-001','MVP-B-001','MVP-E-001','MVP-F1-001','MVP-F3-001','MVP-F4-001','MVP-F5-001'))=7
 AND NOT EXISTS(SELECT 1 FROM SchemaMigrations WHERE Id='MVP-F6-001')
 AND NOT EXISTS(SELECT 1 FROM sqlite_master WHERE name='BoardGameplayDrafts')
 AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
 THEN 1 ELSE 0 END;
-- Cell UUIDs are deliberately not foreign keys to mutable placement rows.
-- A stale draft remains readable, and cannot be silently rebased.
CREATE TABLE BoardGameplayDrafts(
 IdGame INTEGER PRIMARY KEY REFERENCES Games(Id) ON DELETE CASCADE,
 IdBoard INTEGER NOT NULL REFERENCES BoardLayouts(Id) ON DELETE RESTRICT,
 BoardRevision INTEGER NOT NULL CHECK(typeof(BoardRevision)='integer' AND BoardRevision>=1),
 GameRevision INTEGER NOT NULL CHECK(typeof(GameRevision)='integer' AND GameRevision>=1),
 Revision INTEGER NOT NULL CHECK(typeof(Revision)='integer' AND Revision>=1),
 SchemaVersion INTEGER NOT NULL CHECK(SchemaVersion=1),
 ConfigurationJson TEXT NOT NULL CHECK(json_valid(ConfigurationJson) AND json_type(ConfigurationJson)='object'),
 UpdatedAtUtc TEXT NOT NULL
);
CREATE INDEX IX_BoardGameplayDrafts_Board ON BoardGameplayDrafts(IdBoard);
CREATE TRIGGER TR_BoardGameplayDrafts_Insert BEFORE INSERT ON BoardGameplayDrafts
WHEN NEW.Revision<>1 OR NOT EXISTS(
 SELECT 1 FROM Games g JOIN GameModes m ON m.Id=g.IdGameMode
 JOIN BoardLayouts b ON b.Id=NEW.IdBoard
 WHERE g.Id=NEW.IdGame AND g.IsArchived=0 AND m.Tag IN ('AKIBA_RUSH','AKIBA_QUEST')
 AND g.DraftRevision=NEW.GameRevision AND b.Revision=NEW.BoardRevision)
BEGIN SELECT RAISE(ABORT,'BoardGameplayDrafts: invalid reference or revision'); END;
CREATE TRIGGER TR_BoardGameplayDrafts_Update BEFORE UPDATE ON BoardGameplayDrafts
WHEN NEW.IdGame<>OLD.IdGame OR NEW.Revision<>OLD.Revision+1 OR NOT EXISTS(
 SELECT 1 FROM Games g JOIN GameModes m ON m.Id=g.IdGameMode
 JOIN BoardLayouts b ON b.Id=NEW.IdBoard
 WHERE g.Id=NEW.IdGame AND g.IsArchived=0 AND m.Tag IN ('AKIBA_RUSH','AKIBA_QUEST')
 AND g.DraftRevision=NEW.GameRevision AND b.Revision=NEW.BoardRevision)
BEGIN SELECT RAISE(ABORT,'BoardGameplayDrafts: invalid reference or revision'); END;
INSERT INTO SchemaMigrations(Id,AppliedAtUtc)
VALUES('MVP-F6-001',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO MvpF6Guard SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
 AND NOT EXISTS(SELECT 1 FROM BoardGameplayDrafts) THEN 1 ELSE 0 END;
DROP TABLE MvpF6Guard;
COMMIT;
