-- MVP-A-001: run once against the AkibaQuiz business database (not OrchardCore.db).
-- Use a client which stops on the first SQL error. Close it on error to roll back.
PRAGMA foreign_keys = ON;
BEGIN IMMEDIATE;

CREATE TABLE IF NOT EXISTS SchemaMigrations (
    Id TEXT PRIMARY KEY NOT NULL,
    AppliedAtUtc TEXT NOT NULL
);

CREATE TEMP TABLE MvpAGuard (Ok INTEGER NOT NULL CHECK (Ok = 1));

INSERT INTO MvpAGuard
SELECT CASE WHEN
    NOT EXISTS (SELECT 1 FROM SchemaMigrations WHERE Id = 'MVP-A-001')
    AND (SELECT COUNT(*) FROM GameModes) = 0
    AND NOT EXISTS (SELECT 1 FROM pragma_foreign_key_check)
    AND NOT EXISTS (
        SELECT 1 FROM Games g
        WHERE length(trim(g.Name)) < 2 OR NOT EXISTS (
            SELECT 1 FROM GameRounds r WHERE r.IdGame = g.Id
        )
    )
    AND NOT EXISTS (
        SELECT IdGame FROM GameRounds GROUP BY IdGame
        HAVING min(Position) <> 1 OR max(Position) <> count(*)
            OR count(DISTINCT Position) <> count(*)
    )
    AND NOT EXISTS (
        SELECT 1 FROM GameRounds r
        WHERE NOT EXISTS (SELECT 1 FROM RoundQuestions q WHERE q.IdGameRound = r.Id)
    )
    AND NOT EXISTS (
        SELECT IdGameRound FROM RoundQuestions GROUP BY IdGameRound
        HAVING min(Position) <> 1 OR max(Position) <> count(*)
            OR count(DISTINCT Position) <> count(*)
    )
    AND NOT EXISTS (
        SELECT 1 FROM RoundQuestions
        WHERE IdListQuestionsAnswers IS NOT NULL
           OR ((IdQuestionAnswer IS NULL) = (IdQCMQuestion IS NULL))
           OR (IdQuestionAnswer IS NOT NULL AND IdQuestionAnswer <= 0)
           OR (IdQCMQuestion IS NOT NULL AND IdQCMQuestion <= 0)
    )
    AND NOT EXISTS (
        SELECT IdGameRound, IdQuestionAnswer FROM RoundQuestions
        WHERE IdQuestionAnswer IS NOT NULL
        GROUP BY IdGameRound, IdQuestionAnswer HAVING count(*) > 1
    )
    AND NOT EXISTS (
        SELECT IdGameRound, IdQCMQuestion FROM RoundQuestions
        WHERE IdQCMQuestion IS NOT NULL
        GROUP BY IdGameRound, IdQCMQuestion HAVING count(*) > 1
    )
    THEN 1 ELSE 0 END;

-- No hard-coded numerical mode IDs. All resolution uses stable tags.
CREATE UNIQUE INDEX UX_GameModes_Tag ON GameModes(Tag COLLATE BINARY);
INSERT INTO GameModes (Name, Tag, DateCreation, DateUpdated, Author)
VALUES
    ('Arcade', 'ARCADE', strftime('%Y-%m-%dT%H:%M:%fZ','now'),
     strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'MVP-A-001'),
    ('Akiba Rush', 'AKIBA_RUSH', strftime('%Y-%m-%dT%H:%M:%fZ','now'),
     strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'MVP-A-001'),
    ('Akiba Quest', 'AKIBA_QUEST', strftime('%Y-%m-%dT%H:%M:%fZ','now'),
     strftime('%Y-%m-%dT%H:%M:%fZ','now'), 'MVP-A-001');

-- Additive migration: preserve every existing game, round and question ID.
-- The FK is filled before the required-mode trigger is installed.
ALTER TABLE Games ADD COLUMN IdGameMode INTEGER REFERENCES GameModes(Id);
ALTER TABLE Games ADD COLUMN DraftRevision INTEGER NOT NULL DEFAULT 1
    CHECK (DraftRevision >= 1);
ALTER TABLE Games ADD COLUMN IsArchived INTEGER NOT NULL DEFAULT 0
    CHECK (IsArchived IN (0,1));

UPDATE Games SET IdGameMode = (SELECT Id FROM GameModes WHERE Tag = 'ARCADE');

CREATE INDEX IX_Games_Mode_Archived ON Games(IdGameMode, IsArchived);

CREATE TRIGGER TR_Games_Mode_Required_Insert
BEFORE INSERT ON Games
WHEN NEW.IdGameMode IS NULL OR NOT EXISTS (
    SELECT 1 FROM GameModes WHERE Id = NEW.IdGameMode
)
BEGIN
    SELECT RAISE(ABORT, 'Games: valid explicit game mode required');
END;

CREATE TRIGGER TR_Games_Mode_Immutable_Update
BEFORE UPDATE OF IdGameMode ON Games
WHEN NEW.IdGameMode IS NOT OLD.IdGameMode
BEGIN
    SELECT RAISE(ABORT, 'Games: game mode cannot be changed');
END;

CREATE TRIGGER TR_GameModes_Tag_Immutable_Update
BEFORE UPDATE OF Tag ON GameModes
WHEN NEW.Tag IS NOT OLD.Tag
BEGIN
    SELECT RAISE(ABORT, 'GameModes: tag cannot be changed');
END;

CREATE TRIGGER TR_GameModes_Official_Delete
BEFORE DELETE ON GameModes
WHEN OLD.Tag IN ('ARCADE','AKIBA_RUSH','AKIBA_QUEST')
BEGIN
    SELECT RAISE(ABORT, 'GameModes: official mode cannot be deleted');
END;

INSERT INTO MvpAGuard
SELECT CASE WHEN
    (SELECT COUNT(*) FROM GameModes) = 3
    AND NOT EXISTS (
        SELECT 1 FROM Games g
        LEFT JOIN GameModes gm ON gm.Id = g.IdGameMode
        WHERE gm.Id IS NULL OR gm.Tag <> 'ARCADE' OR g.DraftRevision <> 1
              OR g.IsArchived <> 0
    )
    AND NOT EXISTS (SELECT 1 FROM pragma_foreign_key_check)
    THEN 1 ELSE 0 END;

INSERT INTO SchemaMigrations (Id, AppliedAtUtc)
VALUES ('MVP-A-001', strftime('%Y-%m-%dT%H:%M:%fZ','now'));

DROP TABLE MvpAGuard;
COMMIT;
