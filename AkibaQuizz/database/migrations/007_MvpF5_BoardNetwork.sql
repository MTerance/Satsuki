PRAGMA foreign_keys=ON;
BEGIN IMMEDIATE;
CREATE TEMP TABLE MvpF5Guard (Valid INTEGER NOT NULL CHECK(Valid=1));
INSERT INTO MvpF5Guard SELECT CASE WHEN
    (SELECT count(*) FROM SchemaMigrations WHERE Id IN
      ('MVP-A-001','MVP-B-001','MVP-E-001','MVP-F1-001','MVP-F3-001','MVP-F4-001'))=6
    AND NOT EXISTS(SELECT 1 FROM SchemaMigrations WHERE Id='MVP-F5-001')
    AND (SELECT count(*) FROM pragma_table_info('BoardLayouts'))=6
    AND (SELECT count(*) FROM pragma_table_info('BoardLayoutCells'))=8
    AND NOT EXISTS(SELECT 1 FROM sqlite_master WHERE name IN ('BoardLayoutLinks','BoardLayoutLinkSteps'))
    AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
 THEN 1 ELSE 0 END;
-- ALTER with defaults preserves all existing IDs, coordinates, revisions and audit records.
ALTER TABLE BoardLayouts ADD COLUMN DefaultDiameter REAL NOT NULL DEFAULT 2
    CHECK(typeof(DefaultDiameter)='real' AND DefaultDiameter BETWEEN .05 AND 1000);
ALTER TABLE BoardLayouts ADD COLUMN MinimumSpacing REAL NOT NULL DEFAULT 0
    CHECK(typeof(MinimumSpacing)='real' AND MinimumSpacing BETWEEN 0 AND 1000);
ALTER TABLE BoardLayoutCells ADD COLUMN Diameter REAL NULL
    CHECK(Diameter IS NULL OR (typeof(Diameter)='real' AND Diameter BETWEEN .05 AND 1000));
ALTER TABLE BoardLayoutCells ADD COLUMN Role TEXT NOT NULL DEFAULT 'Normal'
    CHECK(Role IN ('Normal','Start','Finish'));

CREATE TABLE BoardLayoutLinks (
    IdBoard INTEGER NOT NULL,
    IdGeometry INTEGER NOT NULL,
    LinkId TEXT NOT NULL CHECK(length(LinkId)=36 AND LinkId=lower(LinkId)),
    FromCellId TEXT NOT NULL,
    ToCellId TEXT NOT NULL,
    Bidirectional INTEGER NOT NULL CHECK(Bidirectional IN (0,1)),
    PRIMARY KEY(IdBoard,LinkId),
    UNIQUE(IdBoard,IdGeometry,LinkId),
    UNIQUE(IdBoard,FromCellId,ToCellId),
    FOREIGN KEY(IdBoard,IdGeometry) REFERENCES BoardLayouts(Id,IdGeometry) ON DELETE RESTRICT,
    FOREIGN KEY(IdBoard,FromCellId) REFERENCES BoardLayoutCells(IdBoard,CellId) ON DELETE RESTRICT,
    FOREIGN KEY(IdBoard,ToCellId) REFERENCES BoardLayoutCells(IdBoard,CellId) ON DELETE RESTRICT,
    CHECK(FromCellId<>ToCellId)
) WITHOUT ROWID;
CREATE INDEX IX_BoardLayoutLinks_To ON BoardLayoutLinks(IdBoard,ToCellId);
CREATE UNIQUE INDEX UX_BoardLayoutLinks_Pair ON BoardLayoutLinks(IdBoard,
    CASE WHEN FromCellId<ToCellId THEN FromCellId ELSE ToCellId END,
    CASE WHEN FromCellId<ToCellId THEN ToCellId ELSE FromCellId END);
CREATE TABLE BoardLayoutLinkSteps (
    IdBoard INTEGER NOT NULL,
    IdGeometry INTEGER NOT NULL,
    LinkId TEXT NOT NULL,
    Position INTEGER NOT NULL CHECK(typeof(Position)='integer' AND Position BETWEEN 1 AND 64),
    ConnectionId TEXT NOT NULL,
    Reverse INTEGER NOT NULL CHECK(Reverse IN (0,1)),
    PRIMARY KEY(IdBoard,LinkId,Position),
    UNIQUE(IdBoard,LinkId,ConnectionId),
    FOREIGN KEY(IdBoard,IdGeometry,LinkId) REFERENCES BoardLayoutLinks(IdBoard,IdGeometry,LinkId) ON DELETE CASCADE,
    FOREIGN KEY(IdGeometry,ConnectionId) REFERENCES StageGeometryConnections(IdGeometry,ConnectionId) ON DELETE RESTRICT
) WITHOUT ROWID;
CREATE TRIGGER TR_BoardLayoutLinkSteps_Direction BEFORE INSERT ON BoardLayoutLinkSteps
WHEN NOT EXISTS (
 SELECT 1 FROM StageGeometryConnections c
 JOIN BoardLayoutLinks l ON l.IdBoard=NEW.IdBoard AND l.IdGeometry=NEW.IdGeometry AND l.LinkId=NEW.LinkId
 WHERE c.IdGeometry=NEW.IdGeometry AND c.ConnectionId=NEW.ConnectionId
 AND (c.Bidirectional=1 OR (NEW.Reverse=0 AND l.Bidirectional=0))
)
BEGIN SELECT RAISE(ABORT,'BoardLayoutLinkSteps: invalid direction'); END;
-- Repository replaces the network atomically together with the parent revision.
CREATE TRIGGER TR_BoardLayoutLinks_NoUpdate BEFORE UPDATE ON BoardLayoutLinks
BEGIN SELECT RAISE(ABORT,'BoardLayoutLinks: replace through board revision'); END;
CREATE TRIGGER TR_BoardLayoutLinkSteps_NoUpdate BEFORE UPDATE ON BoardLayoutLinkSteps
BEGIN SELECT RAISE(ABORT,'BoardLayoutLinkSteps: replace through board revision'); END;
INSERT INTO SchemaMigrations(Id,AppliedAtUtc)
VALUES('MVP-F5-001',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO MvpF5Guard SELECT CASE WHEN
 NOT EXISTS(SELECT 1 FROM BoardLayoutLinks)
 AND NOT EXISTS(SELECT 1 FROM BoardLayoutLinkSteps)
 AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
 THEN 1 ELSE 0 END;
DROP TABLE MvpF5Guard;
COMMIT;
