PRAGMA foreign_keys=ON;
BEGIN IMMEDIATE;
CREATE TEMP TABLE MvpHGuard(Valid INTEGER NOT NULL CHECK(Valid=1));
INSERT INTO MvpHGuard SELECT CASE WHEN
 (SELECT count(*) FROM SchemaMigrations WHERE Id IN
 ('MVP-A-001','MVP-B-001','MVP-E-001','MVP-F1-001','MVP-F3-001','MVP-F4-001','MVP-F5-001','MVP-F6-001','MVP-G-001'))=9
 AND NOT EXISTS(SELECT 1 FROM SchemaMigrations WHERE Id='MVP-H-001')
 AND NOT EXISTS(SELECT 1 FROM sqlite_master WHERE name='BoardRuleDrafts')
 AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
 THEN 1 ELSE 0 END;
-- Historical board and game revisions are logical references; preserve stale
-- drafts for explicit rebase when game, physical board or F6 configuration changes.
CREATE TABLE BoardRuleDrafts(
 IdGame INTEGER PRIMARY KEY REFERENCES BoardGameplayDrafts(IdGame) ON DELETE CASCADE,
 GameRevision INTEGER NOT NULL CHECK(typeof(GameRevision)='integer' AND GameRevision>=1),
 IdBoard INTEGER NOT NULL CHECK(typeof(IdBoard)='integer' AND IdBoard>=1),
 BoardRevision INTEGER NOT NULL CHECK(typeof(BoardRevision)='integer' AND BoardRevision>=1),
 GameplayRevision INTEGER NOT NULL CHECK(typeof(GameplayRevision)='integer' AND GameplayRevision>=1),
 Revision INTEGER NOT NULL CHECK(typeof(Revision)='integer' AND Revision>=1),
 SchemaVersion INTEGER NOT NULL CHECK(SchemaVersion=1),
 ConfigurationJson TEXT NOT NULL CHECK(json_valid(ConfigurationJson) AND json_type(ConfigurationJson)='object'),
 UpdatedAtUtc TEXT NOT NULL
);
CREATE TRIGGER TR_BoardRuleDrafts_Insert BEFORE INSERT ON BoardRuleDrafts
WHEN NEW.Revision<>1 OR NOT EXISTS(
 SELECT 1 FROM BoardGameplayDrafts f
 JOIN Games g ON g.Id=f.IdGame JOIN GameModes m ON m.Id=g.IdGameMode JOIN BoardLayouts b ON b.Id=f.IdBoard
 WHERE f.IdGame=NEW.IdGame AND f.IdBoard=NEW.IdBoard AND g.IsArchived=0
 AND m.Tag IN ('AKIBA_RUSH','AKIBA_QUEST')
 AND g.DraftRevision=NEW.GameRevision AND f.GameRevision=NEW.GameRevision
 AND b.Revision=NEW.BoardRevision AND f.BoardRevision=NEW.BoardRevision AND f.Revision=NEW.GameplayRevision)
BEGIN SELECT RAISE(ABORT,'BoardRuleDrafts: invalid reference or revision'); END;
CREATE TRIGGER TR_BoardRuleDrafts_Update BEFORE UPDATE ON BoardRuleDrafts
WHEN NEW.IdGame<>OLD.IdGame OR NEW.Revision<>OLD.Revision+1 OR NOT EXISTS(
 SELECT 1 FROM BoardGameplayDrafts f
 JOIN Games g ON g.Id=f.IdGame JOIN GameModes m ON m.Id=g.IdGameMode JOIN BoardLayouts b ON b.Id=f.IdBoard
 WHERE f.IdGame=NEW.IdGame AND f.IdBoard=NEW.IdBoard AND g.IsArchived=0
 AND m.Tag IN ('AKIBA_RUSH','AKIBA_QUEST')
 AND g.DraftRevision=NEW.GameRevision AND f.GameRevision=NEW.GameRevision
 AND b.Revision=NEW.BoardRevision AND f.BoardRevision=NEW.BoardRevision AND f.Revision=NEW.GameplayRevision)
BEGIN SELECT RAISE(ABORT,'BoardRuleDrafts: invalid reference or revision'); END;
INSERT INTO SchemaMigrations(Id,AppliedAtUtc)
VALUES('MVP-H-001',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO MvpHGuard SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
 AND NOT EXISTS(SELECT 1 FROM BoardRuleDrafts) THEN 1 ELSE 0 END;
DROP TABLE MvpHGuard;
COMMIT;
