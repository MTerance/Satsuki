-- MVP-B-001: run after MVP-A-001 on the business database, with web stopped on Apply.
PRAGMA foreign_keys=ON;
BEGIN IMMEDIATE;
CREATE TEMP TABLE MvpBGuard (Ok INTEGER NOT NULL CHECK(Ok=1));

INSERT INTO MvpBGuard
SELECT CASE WHEN
    EXISTS (SELECT 1 FROM SchemaMigrations WHERE Id='MVP-A-001')
    AND NOT EXISTS (SELECT 1 FROM SchemaMigrations WHERE Id='MVP-B-001')
    AND NOT EXISTS (SELECT 1 FROM pragma_foreign_key_check)
    AND (SELECT count(*) FROM GameModes WHERE Tag IN ('ARCADE','AKIBA_RUSH','AKIBA_QUEST'))=3
    -- MVP-A did not expose creation for other modes. Do not silently invent their configs.
    AND NOT EXISTS (
        SELECT 1 FROM Games g LEFT JOIN GameModes m ON m.Id=g.IdGameMode
        WHERE m.Id IS NULL OR m.Tag <> 'ARCADE'
    )
    THEN 1 ELSE 0 END;

CREATE TABLE GameDraftConfigurations (
    IdGame INTEGER PRIMARY KEY NOT NULL REFERENCES Games(Id) ON DELETE CASCADE,
    SchemaVersion INTEGER NOT NULL CHECK(SchemaVersion >= 1),
    CommonJson TEXT NOT NULL CHECK(json_valid(CommonJson) AND json_type(CommonJson)='object'),
    ModeJson TEXT CHECK(ModeJson IS NULL OR (json_valid(ModeJson) AND json_type(ModeJson)='object')),
    LegacyCompatible INTEGER NOT NULL CHECK(LegacyCompatible IN(0,1)),
    CHECK(LegacyCompatible=0 OR COALESCE(
        SchemaVersion=1 AND json_extract(CommonJson,'$.minimumPlayers')=2
           AND json_extract(CommonJson,'$.maximumPlayers')=8
           AND json_type(CommonJson,'$.sessionTimeLimitSeconds')='null',0))
);

CREATE TRIGGER TR_GameDraftConfigurations_Mode_Insert
BEFORE INSERT ON GameDraftConfigurations
WHEN NOT EXISTS (
    SELECT 1 FROM Games g JOIN GameModes m ON m.Id=g.IdGameMode
    WHERE g.Id=NEW.IdGame AND (
        (m.Tag='ARCADE' AND NEW.ModeJson IS NULL)
        OR (m.Tag IN('AKIBA_RUSH','AKIBA_QUEST') AND NEW.ModeJson IS NOT NULL AND NEW.LegacyCompatible=0)
    )
)
BEGIN
    SELECT RAISE(ABORT,'GameDraftConfigurations: incompatible mode configuration');
END;

CREATE TRIGGER TR_GameDraftConfigurations_Mode_Update
BEFORE UPDATE ON GameDraftConfigurations
WHEN NEW.IdGame IS NOT OLD.IdGame OR NOT EXISTS (
    SELECT 1 FROM Games g JOIN GameModes m ON m.Id=g.IdGameMode
    WHERE g.Id=NEW.IdGame AND (
        (m.Tag='ARCADE' AND NEW.ModeJson IS NULL)
        OR (m.Tag IN('AKIBA_RUSH','AKIBA_QUEST') AND NEW.ModeJson IS NOT NULL AND NEW.LegacyCompatible=0)
    )
)
BEGIN
    SELECT RAISE(ABORT,'GameDraftConfigurations: incompatible mode configuration');
END;

-- Preserve old Arcade rows and revisions. No duplication of the relational rounds.
INSERT INTO GameDraftConfigurations(IdGame,SchemaVersion,CommonJson,ModeJson,LegacyCompatible)
SELECT Id,1,'{"minimumPlayers":2,"maximumPlayers":8,"sessionTimeLimitSeconds":null}',NULL,1
FROM Games;

-- Existing Arcade write contracts create the same default draft in the same transaction.
CREATE TRIGGER TR_Games_DefaultArcadeDraft
AFTER INSERT ON Games
WHEN EXISTS(SELECT 1 FROM GameModes WHERE Id=NEW.IdGameMode AND Tag='ARCADE')
BEGIN
    INSERT INTO GameDraftConfigurations(IdGame,SchemaVersion,CommonJson,ModeJson,LegacyCompatible)
    VALUES(NEW.Id,1,'{"minimumPlayers":2,"maximumPlayers":8,"sessionTimeLimitSeconds":null}',NULL,1);
END;

INSERT INTO MvpBGuard
SELECT CASE WHEN
    (SELECT count(*) FROM GameDraftConfigurations)=(SELECT count(*) FROM Games)
    AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
    THEN 1 ELSE 0 END;
INSERT INTO SchemaMigrations(Id,AppliedAtUtc)
VALUES('MVP-B-001',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
DROP TABLE MvpBGuard;
COMMIT;
