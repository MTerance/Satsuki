PRAGMA foreign_keys=ON;
BEGIN IMMEDIATE;
CREATE TEMP TABLE MvpF4Guard (Valid INTEGER NOT NULL CHECK(Valid=1));
INSERT INTO MvpF4Guard
SELECT CASE WHEN
    (SELECT COUNT(*) FROM SchemaMigrations WHERE Id IN ('MVP-A-001','MVP-B-001','MVP-E-001','MVP-F1-001','MVP-F3-001'))=5
    AND NOT EXISTS(SELECT 1 FROM SchemaMigrations WHERE Id='MVP-F4-001')
    AND NOT EXISTS(SELECT 1 FROM sqlite_master WHERE name IN
        ('BoardLayouts','BoardLayoutCells','BoardLayoutGrids','AuditEvents_MvpF4_Previous'))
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


-- MVP-F4: draft geometry independent of game rules and published versions.
CREATE TABLE BoardLayouts (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    IdGeometry INTEGER NOT NULL REFERENCES StageGeometryRevisions(Id) ON DELETE RESTRICT,
    Name TEXT NOT NULL CHECK(length(trim(Name)) BETWEEN 1 AND 120),
    Revision INTEGER NOT NULL CHECK(typeof(Revision)='integer' AND Revision>=1),
    CreatedAtUtc TEXT NOT NULL,
    UpdatedAtUtc TEXT NOT NULL,
    UNIQUE(Id,IdGeometry)
);
CREATE INDEX IX_BoardLayouts_Geometry ON BoardLayouts(IdGeometry,Id);
CREATE TRIGGER TR_BoardLayouts_Reference BEFORE UPDATE ON BoardLayouts
WHEN NEW.Id<>OLD.Id OR NEW.IdGeometry<>OLD.IdGeometry OR NEW.CreatedAtUtc<>OLD.CreatedAtUtc OR NEW.Revision<>OLD.Revision+1
BEGIN SELECT RAISE(ABORT,'BoardLayouts: immutable reference or invalid revision'); END;
CREATE TABLE BoardLayoutCells (
    IdBoard INTEGER NOT NULL,
    IdGeometry INTEGER NOT NULL,
    CellId TEXT NOT NULL COLLATE BINARY CHECK(length(CellId)=36 AND CellId=lower(CellId)),
    SurfaceId TEXT NOT NULL COLLATE BINARY,
    U REAL NOT NULL CHECK(typeof(U)='real' AND U BETWEEN 0 AND 1),
    V REAL NOT NULL CHECK(typeof(V)='real' AND V BETWEEN 0 AND 1),
    RotationDegrees REAL NOT NULL CHECK(typeof(RotationDegrees)='real' AND RotationDegrees>=0 AND RotationDegrees<360),
    Label TEXT NOT NULL CHECK(length(Label)<=80),
    PRIMARY KEY(IdBoard,CellId),
    FOREIGN KEY(IdBoard,IdGeometry) REFERENCES BoardLayouts(Id,IdGeometry) ON DELETE RESTRICT,
    FOREIGN KEY(IdGeometry,SurfaceId) REFERENCES StageGeometrySurfaces(IdGeometry,SurfaceId) ON DELETE RESTRICT
) WITHOUT ROWID;
CREATE TABLE BoardLayoutGrids (
    IdBoard INTEGER NOT NULL,
    IdGeometry INTEGER NOT NULL,
    SurfaceId TEXT NOT NULL COLLATE BINARY,
    Snap INTEGER NOT NULL CHECK(Snap IN (0,1)),
    Step REAL NOT NULL CHECK(typeof(Step)='real' AND Step BETWEEN .05 AND 1000),
    PRIMARY KEY(IdBoard,SurfaceId),
    FOREIGN KEY(IdBoard,IdGeometry) REFERENCES BoardLayouts(Id,IdGeometry) ON DELETE RESTRICT,
    FOREIGN KEY(IdGeometry,SurfaceId) REFERENCES StageGeometrySurfaces(IdGeometry,SurfaceId) ON DELETE RESTRICT
) WITHOUT ROWID;

CREATE TRIGGER TR_BoardLayoutCells_INSERT_Placement BEFORE INSERT ON BoardLayoutCells
WHEN NOT EXISTS(SELECT 1 FROM StageGeometrySurfaces s
    WHERE s.IdGeometry=NEW.IdGeometry AND s.SurfaceId=NEW.SurfaceId AND s.PlacementAllowed=1)
BEGIN SELECT RAISE(ABORT,'BoardLayoutCells: placement forbidden'); END;

CREATE TRIGGER TR_BoardLayoutCells_UPDATE_Placement BEFORE UPDATE ON BoardLayoutCells
WHEN NOT EXISTS(SELECT 1 FROM StageGeometrySurfaces s
    WHERE s.IdGeometry=NEW.IdGeometry AND s.SurfaceId=NEW.SurfaceId AND s.PlacementAllowed=1)
BEGIN SELECT RAISE(ABORT,'BoardLayoutCells: placement forbidden'); END;

CREATE TRIGGER TR_BoardLayoutGrids_INSERT_Placement BEFORE INSERT ON BoardLayoutGrids
WHEN NOT EXISTS(SELECT 1 FROM StageGeometrySurfaces s
    WHERE s.IdGeometry=NEW.IdGeometry AND s.SurfaceId=NEW.SurfaceId AND s.PlacementAllowed=1)
BEGIN SELECT RAISE(ABORT,'BoardLayoutGrids: placement forbidden'); END;

CREATE TRIGGER TR_BoardLayoutGrids_UPDATE_Placement BEFORE UPDATE ON BoardLayoutGrids
WHEN NOT EXISTS(SELECT 1 FROM StageGeometrySurfaces s
    WHERE s.IdGeometry=NEW.IdGeometry AND s.SurfaceId=NEW.SurfaceId AND s.PlacementAllowed=1)
BEGIN SELECT RAISE(ABORT,'BoardLayoutGrids: placement forbidden'); END;

CREATE TRIGGER TR_BoardLayoutCells_Max BEFORE INSERT ON BoardLayoutCells
WHEN (SELECT count(*) FROM BoardLayoutCells WHERE IdBoard=NEW.IdBoard)>=2000
BEGIN SELECT RAISE(ABORT,'BoardLayoutCells: limit'); END;
CREATE TEMP TABLE MvpF4AuditSequence AS
    SELECT COALESCE((SELECT seq FROM sqlite_sequence WHERE name='AuditEvents'),0) AS Seq;
ALTER TABLE AuditEvents RENAME TO AuditEvents_MvpF4_Previous;
CREATE TABLE AuditEvents (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    OccurredAtUtc TEXT NOT NULL,
    EntityType TEXT NOT NULL CHECK(EntityType IN ('QuestionAnswer','QCM','Game','Category','Tag','Challenge','StageCapture','StageGeometryRevision','BoardLayout')),
    EntityId INTEGER NOT NULL CHECK(EntityId>0),
    Action TEXT NOT NULL CHECK(Action IN ('Create','Update','Delete')),
    ActorType TEXT NOT NULL CHECK(ActorType IN ('OrchardUser','AdminApi','System')),
    ActorId TEXT NOT NULL CHECK(length(ActorId) BETWEEN 1 AND 128),
    CorrelationId TEXT NULL,
    DetailsJson TEXT NULL
);
INSERT INTO AuditEvents(Id,OccurredAtUtc,EntityType,EntityId,Action,ActorType,ActorId,CorrelationId,DetailsJson)
SELECT Id,OccurredAtUtc,EntityType,EntityId,Action,ActorType,ActorId,CorrelationId,DetailsJson
FROM AuditEvents_MvpF4_Previous;
INSERT INTO MvpF4Guard
SELECT CASE WHEN (SELECT count(*) FROM AuditEvents)=(SELECT count(*) FROM AuditEvents_MvpF4_Previous)
    AND NOT EXISTS(SELECT * FROM AuditEvents_MvpF4_Previous EXCEPT SELECT * FROM AuditEvents)
    THEN 1 ELSE 0 END;
DROP TABLE AuditEvents_MvpF4_Previous;
CREATE INDEX IX_AuditEvents_Date ON AuditEvents(OccurredAtUtc DESC,Id DESC);
CREATE INDEX IX_AuditEvents_Entity ON AuditEvents(EntityType,EntityId,OccurredAtUtc DESC,Id DESC);
CREATE INDEX IX_AuditEvents_Actor ON AuditEvents(ActorType,ActorId,OccurredAtUtc DESC);
UPDATE sqlite_sequence SET seq=max(seq,(SELECT Seq FROM MvpF4AuditSequence)) WHERE name='AuditEvents';
INSERT INTO sqlite_sequence(name,seq) SELECT 'AuditEvents',Seq FROM MvpF4AuditSequence
WHERE NOT EXISTS(SELECT 1 FROM sqlite_sequence WHERE name='AuditEvents');



INSERT INTO SchemaMigrations(Id,AppliedAtUtc)
VALUES('MVP-F4-001',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO MvpF4Guard SELECT CASE WHEN
    (SELECT count(*) FROM BoardLayouts)=0
    AND (SELECT count(*) FROM BoardLayoutCells)=0
    AND (SELECT count(*) FROM BoardLayoutGrids)=0
    AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
    THEN 1 ELSE 0 END;
DROP TABLE MvpF4AuditSequence;
DROP TABLE MvpF4Guard;
COMMIT;
