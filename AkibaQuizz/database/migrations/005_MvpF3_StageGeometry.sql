PRAGMA foreign_keys=ON;
BEGIN IMMEDIATE;
CREATE TEMP TABLE MvpF3Guard (Valid INTEGER NOT NULL CHECK(Valid=1));
INSERT INTO MvpF3Guard
SELECT CASE WHEN
    (SELECT COUNT(*) FROM SchemaMigrations WHERE Id IN ('MVP-A-001','MVP-B-001','MVP-E-001','MVP-F1-001'))=4
    AND NOT EXISTS(SELECT 1 FROM SchemaMigrations WHERE Id='MVP-F3-001')
    AND NOT EXISTS(SELECT 1 FROM sqlite_master WHERE name IN
        ('StageGeometryRevisions','StageGeometrySurfaces','StageGeometryConnections','AuditEvents_MvpF3_Previous'))
    AND (SELECT COUNT(*) FROM pragma_table_info('StageCaptures'))=11
    AND (SELECT COUNT(*) FROM pragma_table_info('StageCaptures') WHERE name IN
        ('Id','IdStage','VersionNumber','CaptureRevision','Name','ScenePath','ExportedAtUtc','ImportedAtUtc','ImageSha256','SemanticSha256','ManifestJson'))=11
    AND (SELECT COUNT(*) FROM pragma_table_info('AuditEvents'))=9
    AND (SELECT COUNT(*) FROM pragma_table_info('AuditEvents') WHERE name IN
        ('Id','OccurredAtUtc','EntityType','EntityId','Action','ActorType','ActorId','CorrelationId','DetailsJson'))=9
    AND (SELECT COUNT(*) FROM sqlite_master WHERE tbl_name='AuditEvents' AND type='index')=3
    AND (SELECT COUNT(*) FROM sqlite_master WHERE tbl_name='AuditEvents' AND type='index'
        AND name IN ('IX_AuditEvents_Date','IX_AuditEvents_Entity','IX_AuditEvents_Actor'))=3
    AND NOT EXISTS(SELECT 1 FROM sqlite_master WHERE tbl_name='AuditEvents' AND type='trigger')
    AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
    THEN 1 ELSE 0 END;

-- Official AQW revision numbers are local, scoped to stage and SSS profile.
-- Import is NOT publication and never mutates prior captures.
CREATE TABLE StageGeometryRevisions (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    IdStage INTEGER NOT NULL REFERENCES StageDecorations(Id) ON DELETE RESTRICT,
    IdCapture INTEGER NOT NULL REFERENCES StageCaptures(Id) ON DELETE RESTRICT,
    ProfileId TEXT NOT NULL COLLATE BINARY CHECK(length(ProfileId)=36 AND ProfileId=lower(ProfileId)),
    VersionNumber INTEGER NOT NULL CHECK(VersionNumber>=1),
    SurfaceRevision TEXT NOT NULL COLLATE BINARY CHECK(length(SurfaceRevision)=64 AND SurfaceRevision NOT GLOB '*[^0-9a-f]*'),
    ExportedAtUtc TEXT NOT NULL,
    ImportedAtUtc TEXT NOT NULL,
    ManifestJson TEXT NOT NULL CHECK(length(CAST(ManifestJson AS BLOB)) BETWEEN 1 AND 4194304
        AND json_valid(ManifestJson) AND json_type(ManifestJson)='object'),
    SurfaceCount INTEGER NOT NULL CHECK(SurfaceCount BETWEEN 1 AND 256),
    ConnectionCount INTEGER NOT NULL CHECK(ConnectionCount BETWEEN 0 AND 1024),
    UNIQUE(IdStage,ProfileId,VersionNumber),
    UNIQUE(IdStage,ProfileId,SurfaceRevision),
    CHECK(json_extract(ManifestJson,'$.schemaVersion') IS 2),
    CHECK(lower(json_extract(ManifestJson,'$.profileId')) IS ProfileId),
    CHECK(json_extract(ManifestJson,'$.surfaceRevision') IS SurfaceRevision),
    CHECK(json_type(ManifestJson,'$.surfaces') IS 'array' AND json_array_length(ManifestJson,'$.surfaces') IS SurfaceCount),
    CHECK(json_type(ManifestJson,'$.connections') IS 'array' AND json_array_length(ManifestJson,'$.connections') IS ConnectionCount)
);
CREATE INDEX IX_StageGeometryRevisions_Capture ON StageGeometryRevisions(IdCapture,Id DESC);
CREATE TRIGGER TR_StageGeometryRevisions_Capture BEFORE INSERT ON StageGeometryRevisions
WHEN NOT EXISTS (
    SELECT 1 FROM StageCaptures c JOIN StageDecorations s ON s.Id=c.IdStage
    WHERE c.Id=NEW.IdCapture AND c.IdStage=NEW.IdStage
    AND s.StageId IS json_extract(NEW.ManifestJson,'$.stageId')
    AND c.CaptureRevision IS json_extract(NEW.ManifestJson,'$.captureRevision')
    AND c.ImageSha256 IS json_extract(NEW.ManifestJson,'$.imageSha256')
)
BEGIN SELECT RAISE(ABORT,'StageGeometryRevisions: inconsistent capture'); END;

-- Stable, revision-relative identities for future BoardCells FKs.
-- The exact spatial vectors and geometry remain in the signed-by-hash JSON document.
CREATE TABLE StageGeometrySurfaces (
    IdGeometry INTEGER NOT NULL REFERENCES StageGeometryRevisions(Id) ON DELETE RESTRICT,
    SurfaceId TEXT NOT NULL COLLATE BINARY CHECK(length(SurfaceId)=36 AND SurfaceId=lower(SurfaceId)),
    Name TEXT NOT NULL CHECK(length(trim(Name)) BETWEEN 1 AND 100),
    Level TEXT NOT NULL CHECK(length(trim(Level)) BETWEEN 1 AND 40),
    PlacementAllowed INTEGER NOT NULL CHECK(PlacementAllowed IN (0,1)),
    TraversalAllowed INTEGER NOT NULL CHECK(TraversalAllowed IN (0,1)),
    PRIMARY KEY(IdGeometry,SurfaceId)
) WITHOUT ROWID;
CREATE TRIGGER TR_StageGeometrySurfaces_Manifest BEFORE INSERT ON StageGeometrySurfaces
WHEN NOT EXISTS (
    SELECT 1 FROM StageGeometryRevisions r,json_each(r.ManifestJson,'$.surfaces') j
    WHERE r.Id=NEW.IdGeometry AND lower(json_extract(j.value,'$.id')) IS NEW.SurfaceId
    AND json_extract(j.value,'$.name') IS NEW.Name AND json_extract(j.value,'$.level') IS NEW.Level
    AND json_extract(j.value,'$.placementAllowed') IS NEW.PlacementAllowed
    AND json_extract(j.value,'$.traversalAllowed') IS NEW.TraversalAllowed
)
BEGIN SELECT RAISE(ABORT,'StageGeometrySurfaces: inconsistent manifest'); END;

CREATE TABLE StageGeometryConnections (
    IdGeometry INTEGER NOT NULL REFERENCES StageGeometryRevisions(Id) ON DELETE RESTRICT,
    ConnectionId TEXT NOT NULL COLLATE BINARY CHECK(length(ConnectionId)=36 AND ConnectionId=lower(ConnectionId)),
    Name TEXT NOT NULL CHECK(length(trim(Name)) BETWEEN 1 AND 100),
    Kind TEXT NOT NULL CHECK(Kind IN ('Walk','Ramp','Stairs','Elevator','Teleport','Custom')),
    Bidirectional INTEGER NOT NULL CHECK(Bidirectional IN (0,1)),
    FromSurfaceId TEXT NOT NULL COLLATE BINARY,
    ToSurfaceId TEXT NOT NULL COLLATE BINARY,
    FromU REAL NOT NULL CHECK(FromU BETWEEN 0 AND 1),
    FromV REAL NOT NULL CHECK(FromV BETWEEN 0 AND 1),
    ToU REAL NOT NULL CHECK(ToU BETWEEN 0 AND 1),
    ToV REAL NOT NULL CHECK(ToV BETWEEN 0 AND 1),
    PRIMARY KEY(IdGeometry,ConnectionId),
    FOREIGN KEY(IdGeometry,FromSurfaceId) REFERENCES StageGeometrySurfaces(IdGeometry,SurfaceId) ON DELETE RESTRICT,
    FOREIGN KEY(IdGeometry,ToSurfaceId) REFERENCES StageGeometrySurfaces(IdGeometry,SurfaceId) ON DELETE RESTRICT,
    CHECK(FromSurfaceId<>ToSurfaceId)
) WITHOUT ROWID;
CREATE TRIGGER TR_StageGeometryConnections_Manifest BEFORE INSERT ON StageGeometryConnections
WHEN NOT EXISTS (
    SELECT 1 FROM StageGeometryRevisions r,json_each(r.ManifestJson,'$.connections') j
    JOIN StageGeometrySurfaces a ON a.IdGeometry=r.Id AND a.SurfaceId=NEW.FromSurfaceId
    JOIN StageGeometrySurfaces b ON b.IdGeometry=r.Id AND b.SurfaceId=NEW.ToSurfaceId
    WHERE r.Id=NEW.IdGeometry AND lower(json_extract(j.value,'$.id')) IS NEW.ConnectionId
    AND json_extract(j.value,'$.name') IS NEW.Name AND json_extract(j.value,'$.kind') IS NEW.Kind
    AND json_extract(j.value,'$.bidirectional') IS NEW.Bidirectional
    AND lower(json_extract(j.value,'$.from.surfaceId')) IS NEW.FromSurfaceId
    AND lower(json_extract(j.value,'$.to.surfaceId')) IS NEW.ToSurfaceId
    AND CAST(json_extract(j.value,'$.from.u') AS REAL) IS NEW.FromU
    AND CAST(json_extract(j.value,'$.from.v') AS REAL) IS NEW.FromV
    AND CAST(json_extract(j.value,'$.to.u') AS REAL) IS NEW.ToU
    AND CAST(json_extract(j.value,'$.to.v') AS REAL) IS NEW.ToV
    AND a.TraversalAllowed=1 AND b.TraversalAllowed=1
)
BEGIN SELECT RAISE(ABORT,'StageGeometryConnections: inconsistent manifest or traversal'); END;
CREATE TRIGGER TR_StageGeometryRevisions_NoUpdate BEFORE UPDATE ON StageGeometryRevisions
BEGIN SELECT RAISE(ABORT,'StageGeometryRevisions: immutable'); END;
CREATE TRIGGER TR_StageGeometryRevisions_NoDelete BEFORE DELETE ON StageGeometryRevisions
BEGIN SELECT RAISE(ABORT,'StageGeometryRevisions: immutable'); END;
CREATE TRIGGER TR_StageGeometrySurfaces_NoUpdate BEFORE UPDATE ON StageGeometrySurfaces
BEGIN SELECT RAISE(ABORT,'StageGeometrySurfaces: immutable'); END;
CREATE TRIGGER TR_StageGeometrySurfaces_NoDelete BEFORE DELETE ON StageGeometrySurfaces
BEGIN SELECT RAISE(ABORT,'StageGeometrySurfaces: immutable'); END;
CREATE TRIGGER TR_StageGeometryConnections_NoUpdate BEFORE UPDATE ON StageGeometryConnections
BEGIN SELECT RAISE(ABORT,'StageGeometryConnections: immutable'); END;
CREATE TRIGGER TR_StageGeometryConnections_NoDelete BEFORE DELETE ON StageGeometryConnections
BEGIN SELECT RAISE(ABORT,'StageGeometryConnections: immutable'); END;

CREATE TEMP TABLE MvpF3AuditSequence AS
    SELECT COALESCE((SELECT seq FROM sqlite_sequence WHERE name='AuditEvents'),0) AS Seq;
ALTER TABLE AuditEvents RENAME TO AuditEvents_MvpF3_Previous;
CREATE TABLE AuditEvents (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    OccurredAtUtc TEXT NOT NULL,
    EntityType TEXT NOT NULL CHECK(EntityType IN ('QuestionAnswer','QCM','Game','Category','Tag','Challenge','StageCapture','StageGeometryRevision')),
    EntityId INTEGER NOT NULL CHECK(EntityId>0),
    Action TEXT NOT NULL CHECK(Action IN ('Create','Update','Delete')),
    ActorType TEXT NOT NULL CHECK(ActorType IN ('OrchardUser','AdminApi','System')),
    ActorId TEXT NOT NULL CHECK(length(ActorId) BETWEEN 1 AND 128),
    CorrelationId TEXT NULL,
    DetailsJson TEXT NULL
);
INSERT INTO AuditEvents(Id,OccurredAtUtc,EntityType,EntityId,Action,ActorType,ActorId,CorrelationId,DetailsJson)
SELECT Id,OccurredAtUtc,EntityType,EntityId,Action,ActorType,ActorId,CorrelationId,DetailsJson
FROM AuditEvents_MvpF3_Previous;
INSERT INTO MvpF3Guard
SELECT CASE WHEN (SELECT count(*) FROM AuditEvents)=(SELECT count(*) FROM AuditEvents_MvpF3_Previous)
    AND NOT EXISTS(SELECT * FROM AuditEvents_MvpF3_Previous EXCEPT SELECT * FROM AuditEvents)
    THEN 1 ELSE 0 END;
DROP TABLE AuditEvents_MvpF3_Previous;
CREATE INDEX IX_AuditEvents_Date ON AuditEvents(OccurredAtUtc DESC,Id DESC);
CREATE INDEX IX_AuditEvents_Entity ON AuditEvents(EntityType,EntityId,OccurredAtUtc DESC,Id DESC);
CREATE INDEX IX_AuditEvents_Actor ON AuditEvents(ActorType,ActorId,OccurredAtUtc DESC);
UPDATE sqlite_sequence SET seq=max(seq,(SELECT Seq FROM MvpF3AuditSequence)) WHERE name='AuditEvents';
INSERT INTO sqlite_sequence(name,seq) SELECT 'AuditEvents',Seq FROM MvpF3AuditSequence
WHERE NOT EXISTS(SELECT 1 FROM sqlite_sequence WHERE name='AuditEvents');


INSERT INTO SchemaMigrations(Id,AppliedAtUtc)
VALUES('MVP-F3-001',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO MvpF3Guard SELECT CASE WHEN
    (SELECT count(*) FROM StageGeometryRevisions)=0
    AND (SELECT count(*) FROM StageGeometrySurfaces)=0
    AND (SELECT count(*) FROM StageGeometryConnections)=0
    AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
    THEN 1 ELSE 0 END;
DROP TABLE MvpF3AuditSequence;
DROP TABLE MvpF3Guard;
COMMIT;
