PRAGMA foreign_keys=ON;
BEGIN IMMEDIATE;

CREATE TEMP TABLE MvpF1Guard (Valid INTEGER NOT NULL CHECK(Valid=1));
INSERT INTO MvpF1Guard
SELECT CASE WHEN
    (SELECT COUNT(*) FROM SchemaMigrations WHERE Id IN ('MVP-A-001','MVP-B-001','MVP-E-001'))=3
    AND NOT EXISTS(SELECT 1 FROM SchemaMigrations WHERE Id='MVP-F1-001')
    AND (SELECT COUNT(*) FROM GameModes WHERE Tag IN ('ARCADE','AKIBA_RUSH','AKIBA_QUEST'))=3
    AND NOT EXISTS(SELECT 1 FROM sqlite_master WHERE name IN
        ('StageDecorations','StageMapImages','StageCaptures','AuditEvents_MvpF1_Previous'))
    AND (SELECT COUNT(*) FROM pragma_table_info('AuditEvents'))=9
    AND (SELECT COUNT(*) FROM pragma_table_info('AuditEvents') WHERE name IN
        ('Id','OccurredAtUtc','EntityType','EntityId','Action','ActorType','ActorId','CorrelationId','DetailsJson'))=9
    AND (SELECT COUNT(*) FROM sqlite_master WHERE tbl_name='AuditEvents' AND type='index')=3
    AND (SELECT COUNT(*) FROM sqlite_master WHERE tbl_name='AuditEvents' AND type='index'
        AND name IN ('IX_AuditEvents_Date','IX_AuditEvents_Entity','IX_AuditEvents_Actor'))=3
    AND NOT EXISTS(SELECT 1 FROM sqlite_master WHERE tbl_name='AuditEvents' AND type='trigger')
    AND (SELECT count(*) FROM ChallengeTypes)=8
    AND (SELECT count(*) FROM ChallengeTypeModes)=24
    AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
    THEN 1 ELSE 0 END;


-- AQW identifiers are independent of Godot UID and capture revision.
-- The latest imported capture is not an official published game version.
CREATE TABLE StageDecorations (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    StageId TEXT NOT NULL COLLATE BINARY UNIQUE CHECK(length(StageId) BETWEEN 7 AND 128),
    CreatedAtUtc TEXT NOT NULL
);
CREATE TABLE StageMapImages (
    Sha256 TEXT PRIMARY KEY NOT NULL COLLATE BINARY
        CHECK(length(Sha256)=64 AND Sha256 NOT GLOB '*[^0-9a-f]*'),
    WidthPx INTEGER NOT NULL CHECK(WidthPx BETWEEN 1 AND 4096),
    HeightPx INTEGER NOT NULL CHECK(HeightPx BETWEEN 1 AND 4096),
    Png BLOB NOT NULL CHECK(typeof(Png)='blob' AND length(Png) BETWEEN 33 AND 16777216)
);
CREATE TABLE StageCaptures (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    IdStage INTEGER NOT NULL REFERENCES StageDecorations(Id) ON DELETE RESTRICT,
    VersionNumber INTEGER NOT NULL CHECK(VersionNumber>=1),
    CaptureRevision TEXT NOT NULL COLLATE BINARY CHECK(length(CaptureRevision)=64 AND CaptureRevision NOT GLOB '*[^0-9a-f]*'),
    Name TEXT NOT NULL CHECK(length(trim(Name)) BETWEEN 1 AND 200),
    ScenePath TEXT NOT NULL CHECK(length(ScenePath) BETWEEN 7 AND 512),
    ExportedAtUtc TEXT NOT NULL,
    ImportedAtUtc TEXT NOT NULL,
    ImageSha256 TEXT NOT NULL REFERENCES StageMapImages(Sha256) ON DELETE RESTRICT,
    SemanticSha256 TEXT NOT NULL CHECK(length(SemanticSha256)=64 AND SemanticSha256 NOT GLOB '*[^0-9a-f]*'),
    ManifestJson TEXT NOT NULL CHECK(json_valid(ManifestJson) AND json_type(ManifestJson)='object'),
    UNIQUE(IdStage,VersionNumber),
    UNIQUE(IdStage,CaptureRevision),
    CHECK(json_extract(ManifestJson,'$.schemaVersion') IS 1),
    CHECK(json_extract(ManifestJson,'$.captureRevision') IS CaptureRevision),
    CHECK(json_extract(ManifestJson,'$.name') IS Name),
    CHECK(json_extract(ManifestJson,'$.scenePath') IS ScenePath),
    CHECK(json_extract(ManifestJson,'$.map.imageSha256') IS ImageSha256)
);
CREATE INDEX IX_StageCaptures_Image ON StageCaptures(ImageSha256);

CREATE TRIGGER TR_StageCaptures_Manifest_Insert BEFORE INSERT ON StageCaptures
WHEN NOT EXISTS (
    SELECT 1 FROM StageDecorations s JOIN StageMapImages i ON i.Sha256=NEW.ImageSha256
    WHERE s.Id=NEW.IdStage
      AND s.StageId IS json_extract(NEW.ManifestJson,'$.stageId')
      AND i.WidthPx IS json_extract(NEW.ManifestJson,'$.map.widthPx')
      AND i.HeightPx IS json_extract(NEW.ManifestJson,'$.map.heightPx')
)
BEGIN SELECT RAISE(ABORT,'StageCaptures: inconsistent manifest'); END;
-- Historical capture identity, geometry and bytes cannot be overwritten/deleted.
CREATE TRIGGER TR_StageDecorations_NoUpdate BEFORE UPDATE ON StageDecorations
BEGIN SELECT RAISE(ABORT,'StageDecorations: immutable'); END;
CREATE TRIGGER TR_StageDecorations_NoDelete BEFORE DELETE ON StageDecorations
BEGIN SELECT RAISE(ABORT,'StageDecorations: immutable'); END;
CREATE TRIGGER TR_StageMapImages_NoUpdate BEFORE UPDATE ON StageMapImages
BEGIN SELECT RAISE(ABORT,'StageMapImages: immutable'); END;
CREATE TRIGGER TR_StageMapImages_NoDelete BEFORE DELETE ON StageMapImages
BEGIN SELECT RAISE(ABORT,'StageMapImages: immutable'); END;
CREATE TRIGGER TR_StageCaptures_NoUpdate BEFORE UPDATE ON StageCaptures
BEGIN SELECT RAISE(ABORT,'StageCaptures: immutable'); END;
CREATE TRIGGER TR_StageCaptures_NoDelete BEFORE DELETE ON StageCaptures
BEGIN SELECT RAISE(ABORT,'StageCaptures: immutable'); END;

-- Extend the existing audit entity CHECK, without discarding history or
-- recycling the AUTOINCREMENT high-water mark. No table references AuditEvents.
CREATE TEMP TABLE MvpF1AuditSequence AS
    SELECT COALESCE((SELECT seq FROM sqlite_sequence WHERE name='AuditEvents'),0) AS Seq;
ALTER TABLE AuditEvents RENAME TO AuditEvents_MvpF1_Previous;
CREATE TABLE AuditEvents (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    OccurredAtUtc TEXT NOT NULL,
    EntityType TEXT NOT NULL CHECK(EntityType IN ('QuestionAnswer','QCM','Game','Category','Tag','Challenge','StageCapture')),
    EntityId INTEGER NOT NULL CHECK(EntityId>0),
    Action TEXT NOT NULL CHECK(Action IN ('Create','Update','Delete')),
    ActorType TEXT NOT NULL CHECK(ActorType IN ('OrchardUser','AdminApi','System')),
    ActorId TEXT NOT NULL CHECK(length(ActorId) BETWEEN 1 AND 128),
    CorrelationId TEXT NULL,
    DetailsJson TEXT NULL
);
INSERT INTO AuditEvents(Id,OccurredAtUtc,EntityType,EntityId,Action,ActorType,ActorId,CorrelationId,DetailsJson)
SELECT Id,OccurredAtUtc,EntityType,EntityId,Action,ActorType,ActorId,CorrelationId,DetailsJson
FROM AuditEvents_MvpF1_Previous;
INSERT INTO MvpF1Guard
SELECT CASE WHEN (SELECT count(*) FROM AuditEvents)=(SELECT count(*) FROM AuditEvents_MvpF1_Previous)
    AND NOT EXISTS(SELECT * FROM AuditEvents_MvpF1_Previous EXCEPT SELECT * FROM AuditEvents)
    THEN 1 ELSE 0 END;
DROP TABLE AuditEvents_MvpF1_Previous;
CREATE INDEX IX_AuditEvents_Date ON AuditEvents(OccurredAtUtc DESC,Id DESC);
CREATE INDEX IX_AuditEvents_Entity ON AuditEvents(EntityType,EntityId,OccurredAtUtc DESC,Id DESC);
CREATE INDEX IX_AuditEvents_Actor ON AuditEvents(ActorType,ActorId,OccurredAtUtc DESC);
UPDATE sqlite_sequence SET seq=max(seq,(SELECT Seq FROM MvpF1AuditSequence)) WHERE name='AuditEvents';
INSERT INTO sqlite_sequence(name,seq) SELECT 'AuditEvents',Seq FROM MvpF1AuditSequence
WHERE NOT EXISTS(SELECT 1 FROM sqlite_sequence WHERE name='AuditEvents');


INSERT INTO SchemaMigrations(Id,AppliedAtUtc)
VALUES('MVP-F1-001',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO MvpF1Guard SELECT CASE WHEN
    (SELECT count(*) FROM StageDecorations)=0
    AND (SELECT count(*) FROM StageCaptures)=0
    AND (SELECT count(*) FROM StageMapImages)=0
    AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
    THEN 1 ELSE 0 END;
DROP TABLE MvpF1AuditSequence;
DROP TABLE MvpF1Guard;
COMMIT;
