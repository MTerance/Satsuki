PRAGMA foreign_keys=ON;
BEGIN IMMEDIATE;
CREATE TEMP TABLE MvpIGuard(Valid INTEGER NOT NULL CHECK(Valid=1));
INSERT INTO MvpIGuard SELECT CASE WHEN
 (SELECT count(*) FROM SchemaMigrations WHERE Id IN
 ('MVP-A-001','MVP-B-001','MVP-E-001','MVP-F1-001','MVP-F3-001','MVP-F4-001','MVP-F5-001','MVP-F6-001','MVP-G-001','MVP-H-001'))=10
 AND NOT EXISTS(SELECT 1 FROM SchemaMigrations WHERE Id='MVP-I-001')
 AND NOT EXISTS(SELECT 1 FROM sqlite_master WHERE name IN ('PublishedGameVersions','PublishedGameAssets','PublishedAssetBlobs'))
 AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
 THEN 1 ELSE 0 END;

-- Historical snapshots deliberately do not FK to mutable editorial data.
CREATE TABLE PublishedGameVersions(
 GameId INTEGER NOT NULL CHECK(GameId>0),
 Version INTEGER NOT NULL CHECK(Version>0),
 Name TEXT NOT NULL CHECK(length(trim(Name))>=2),
 ModeTag TEXT NOT NULL CHECK(ModeTag IN ('ARCADE','AKIBA_RUSH','AKIBA_QUEST')),
 GameRevision INTEGER NOT NULL CHECK(GameRevision>0),
 SchemaVersion INTEGER NOT NULL CHECK(SchemaVersion=1),
 SnapshotJson TEXT NOT NULL CHECK(json_valid(SnapshotJson) AND json_type(SnapshotJson)='object'
 AND length(CAST(SnapshotJson AS BLOB)) BETWEEN 1 AND 33554432),
 SnapshotSha256 TEXT NOT NULL CHECK(length(SnapshotSha256)=64 AND SnapshotSha256 NOT GLOB '*[^0-9a-f]*'),
 PublishedAtUtc TEXT NOT NULL,
 AssetCount INTEGER NOT NULL CHECK(AssetCount>=0),
 AssetBytes INTEGER NOT NULL CHECK(AssetBytes BETWEEN 0 AND 268435456),
 PRIMARY KEY(GameId,Version)
);
CREATE TABLE PublishedAssetBlobs(
 Sha256 TEXT PRIMARY KEY NOT NULL CHECK(length(Sha256)=64 AND Sha256 NOT GLOB '*[^0-9a-f]*'),
 SizeBytes INTEGER NOT NULL CHECK(SizeBytes BETWEEN 1 AND 67108864),
 Bytes BLOB NOT NULL CHECK(typeof(Bytes)='blob' AND length(Bytes)=SizeBytes)
);
-- Child rows inserted before the parent in the publication transaction.
-- Once the publication exists, adding another file is forbidden.
CREATE TABLE PublishedGameAssets(
 GameId INTEGER NOT NULL,
 Version INTEGER NOT NULL,
 AssetKey TEXT NOT NULL CHECK(length(AssetKey) BETWEEN 1 AND 80 AND AssetKey NOT GLOB '*[^a-z0-9-]*'),
 Sha256 TEXT NOT NULL REFERENCES PublishedAssetBlobs(Sha256),
 PRIMARY KEY(GameId,Version,AssetKey),
 FOREIGN KEY(GameId,Version) REFERENCES PublishedGameVersions(GameId,Version) DEFERRABLE INITIALLY DEFERRED
);
CREATE INDEX IX_PublishedGameVersions_Date ON PublishedGameVersions(PublishedAtUtc DESC,GameId,Version DESC);
CREATE TRIGGER TR_PublishedVersion_Insert BEFORE INSERT ON PublishedGameVersions
WHEN NEW.Version<>COALESCE((SELECT MAX(Version) FROM PublishedGameVersions WHERE GameId=NEW.GameId),0)+1
 OR NOT EXISTS(SELECT 1 FROM Games g JOIN GameModes m ON m.Id=g.IdGameMode
 WHERE g.Id=NEW.GameId AND g.IsArchived=0 AND g.DraftRevision=NEW.GameRevision AND m.Tag=NEW.ModeTag AND g.Name=NEW.Name)
 OR NEW.AssetCount<>(SELECT COUNT(*) FROM PublishedGameAssets a WHERE a.GameId=NEW.GameId AND a.Version=NEW.Version)
 OR NEW.AssetBytes<>COALESCE((SELECT SUM(b.SizeBytes) FROM PublishedGameAssets a JOIN PublishedAssetBlobs b ON b.Sha256=a.Sha256
 WHERE a.GameId=NEW.GameId AND a.Version=NEW.Version),0)
 OR COALESCE(json_extract(NEW.SnapshotJson,'$.schemaVersion'),0)<>1
 OR COALESCE(json_extract(NEW.SnapshotJson,'$.game.id'),0)<>NEW.GameId
 OR COALESCE(json_extract(NEW.SnapshotJson,'$.game.draftRevision'),0)<>NEW.GameRevision
 OR COALESCE(json_extract(NEW.SnapshotJson,'$.game.name'),'')<>NEW.Name
 OR COALESCE(json_extract(NEW.SnapshotJson,'$.game.modeTag'),'')<>NEW.ModeTag
 OR COALESCE(json_array_length(NEW.SnapshotJson,'$.assets'),-1)<>NEW.AssetCount
 OR EXISTS(SELECT 1 FROM json_each(NEW.SnapshotJson,'$.assets') j
 WHERE NOT EXISTS(SELECT 1 FROM PublishedGameAssets a JOIN PublishedAssetBlobs b ON b.Sha256=a.Sha256
 WHERE a.GameId=NEW.GameId AND a.Version=NEW.Version AND a.AssetKey=json_extract(j.value,'$.key')
 AND a.Sha256=json_extract(j.value,'$.sha256') AND b.SizeBytes=json_extract(j.value,'$.sizeBytes')))
 OR (SELECT COUNT(DISTINCT json_extract(value,'$.key')) FROM json_each(NEW.SnapshotJson,'$.assets'))<>NEW.AssetCount
BEGIN SELECT RAISE(ABORT,'publication: inconsistent snapshot or version'); END;
CREATE TRIGGER TR_PublishedAssets_Insert BEFORE INSERT ON PublishedGameAssets
WHEN EXISTS(SELECT 1 FROM PublishedGameVersions WHERE GameId=NEW.GameId AND Version=NEW.Version)
BEGIN SELECT RAISE(ABORT,'publication sealed'); END;
CREATE TRIGGER TR_PublishedVersions_Update BEFORE UPDATE ON PublishedGameVersions BEGIN SELECT RAISE(ABORT,'immutable publication'); END;
CREATE TRIGGER TR_PublishedVersions_Delete BEFORE DELETE ON PublishedGameVersions BEGIN SELECT RAISE(ABORT,'immutable publication'); END;
CREATE TRIGGER TR_PublishedAssets_Update BEFORE UPDATE ON PublishedGameAssets BEGIN SELECT RAISE(ABORT,'immutable publication asset'); END;
CREATE TRIGGER TR_PublishedAssets_Delete BEFORE DELETE ON PublishedGameAssets BEGIN SELECT RAISE(ABORT,'immutable publication asset'); END;
CREATE TRIGGER TR_PublishedBlobs_Insert BEFORE INSERT ON PublishedAssetBlobs
WHEN EXISTS(SELECT 1 FROM PublishedAssetBlobs WHERE Sha256=NEW.Sha256 AND (SizeBytes<>NEW.SizeBytes OR Bytes<>NEW.Bytes))
BEGIN SELECT RAISE(ABORT,'immutable publication blob'); END;
CREATE TRIGGER TR_PublishedBlobs_Update BEFORE UPDATE ON PublishedAssetBlobs BEGIN SELECT RAISE(ABORT,'immutable publication blob'); END;
CREATE TRIGGER TR_PublishedBlobs_Delete BEFORE DELETE ON PublishedAssetBlobs BEGIN SELECT RAISE(ABORT,'immutable publication blob'); END;
INSERT INTO SchemaMigrations(Id,AppliedAtUtc) VALUES('MVP-I-001',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO MvpIGuard SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
 AND NOT EXISTS(SELECT 1 FROM PublishedGameVersions) THEN 1 ELSE 0 END;
DROP TABLE MvpIGuard;
COMMIT;
