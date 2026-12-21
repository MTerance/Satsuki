PRAGMA foreign_keys=ON;
BEGIN IMMEDIATE;
CREATE TEMP TABLE MvpGGuard(Valid INTEGER NOT NULL CHECK(Valid=1));
INSERT INTO MvpGGuard SELECT CASE WHEN
 (SELECT count(*) FROM SchemaMigrations WHERE Id IN
 ('MVP-A-001','MVP-B-001','MVP-E-001','MVP-F1-001','MVP-F3-001','MVP-F4-001','MVP-F5-001','MVP-F6-001'))=8
 AND NOT EXISTS(SELECT 1 FROM SchemaMigrations WHERE Id='MVP-G-001')
 AND NOT EXISTS(SELECT 1 FROM sqlite_master WHERE name IN('BoardMechanics','BoardMechanicRevisions'))
 AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
 THEN 1 ELSE 0 END;
CREATE TABLE BoardMechanics(
 Code TEXT NOT NULL PRIMARY KEY CHECK(length(Code) BETWEEN 1 AND 64 AND Code NOT GLOB '*[^A-Z0-9_]*' AND substr(Code,1,1) GLOB '[A-Z0-9]'),
 Kind TEXT NOT NULL CHECK(Kind IN('Object','Bonus','Malus','Event')),
 Type TEXT NOT NULL CHECK(length(Type) BETWEEN 1 AND 64),
 Name TEXT NOT NULL CHECK(length(trim(Name)) BETWEEN 1 AND 120),
 Description TEXT NOT NULL CHECK(length(Description)<=2000),
 Revision INTEGER NOT NULL CHECK(typeof(Revision)='integer' AND Revision>=1),
 IsArchived INTEGER NOT NULL CHECK(IsArchived IN(0,1)),
 SchemaVersion INTEGER NOT NULL CHECK(SchemaVersion=1),
 ConfigurationJson TEXT NOT NULL CHECK(json_valid(ConfigurationJson) AND json_type(ConfigurationJson)='object'),
 UpdatedAtUtc TEXT NOT NULL
);
CREATE TABLE BoardMechanicRevisions(
 Code TEXT NOT NULL REFERENCES BoardMechanics(Code) ON DELETE RESTRICT,
 Revision INTEGER NOT NULL CHECK(typeof(Revision)='integer' AND Revision>=1),
 AtUtc TEXT NOT NULL,ActorType TEXT NOT NULL,ActorId TEXT NOT NULL,
 SnapshotJson TEXT NOT NULL CHECK(json_valid(SnapshotJson) AND json_type(SnapshotJson)='object'),
 PRIMARY KEY(Code,Revision)
);
CREATE TRIGGER TR_BoardMechanics_Insert BEFORE INSERT ON BoardMechanics
WHEN NEW.Revision<>1 BEGIN SELECT RAISE(ABORT,'New mechanic revision must be 1'); END;
CREATE TRIGGER TR_BoardMechanics_Update BEFORE UPDATE ON BoardMechanics
WHEN NEW.Code<>OLD.Code OR NEW.Kind<>OLD.Kind OR NEW.Type<>OLD.Type OR NEW.Revision<>OLD.Revision+1
BEGIN SELECT RAISE(ABORT,'Immutable mechanic identity or invalid revision'); END;
CREATE TRIGGER TR_BoardMechanics_Delete BEFORE DELETE ON BoardMechanics
BEGIN SELECT RAISE(ABORT,'Archive mechanics instead of deleting'); END;
CREATE TRIGGER TR_BoardMechanicRevisions_Update BEFORE UPDATE ON BoardMechanicRevisions
BEGIN SELECT RAISE(ABORT,'Mechanic history is immutable'); END;
CREATE TRIGGER TR_BoardMechanicRevisions_Delete BEFORE DELETE ON BoardMechanicRevisions
BEGIN SELECT RAISE(ABORT,'Mechanic history is immutable'); END;
CREATE TRIGGER TR_BoardMechanicRevisions_Insert BEFORE INSERT ON BoardMechanicRevisions
WHEN NOT EXISTS(SELECT 1 FROM BoardMechanics m WHERE m.Code=NEW.Code AND m.Revision=NEW.Revision)
BEGIN SELECT RAISE(ABORT,'Mechanic history revision mismatch'); END;

-- Default values are editable proposals; no fake challenge/category reference.
INSERT INTO BoardMechanics VALUES('SECOND_DIE','Object','SECOND_DIE','Second dé','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('TELEPORT','Object','TELEPORT','Téléportation','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('SWAP_POSITION','Object','SWAP_POSITION','Échange de position','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('EXTRA_TURN','Object','EXTRA_TURN','Tour supplémentaire','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('SECOND_CHANCE','Object','SECOND_CHANCE','Seconde chance','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('CHANGE_QUESTION','Object','CHANGE_QUESTION','Changement de question','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('CHANGE_CATEGORY','Object','CHANGE_CATEGORY','Changement de catégorie','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('DOUBLE_REWARD','Object','DOUBLE_REWARD','Double récompense','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"MultiplierPercent":200},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('TRANSFORM_CELL','Object','TRANSFORM_CELL','Transformation de case','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"DurationTurns":2},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('BONUS_POINTS','Bonus','ADD_POINTS','Gain de points','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"Points":10},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('BONUS_RANDOM_ITEM','Bonus','RANDOM_ITEM','Objet aléatoire','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('MALUS_POINTS','Malus','LOSE_POINTS','Perte de points','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"Points":10},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('MALUS_DIFFICULTY','Malus','FORCE_DIFFICULTY','Difficulté imposée','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"Difficulty":7},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('MALUS_MOVEMENT','Malus','FORCE_MOVEMENT','Déplacement forcé','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"Steps":2},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('MALUS_CATEGORY','Malus','FORCE_CATEGORY','Catégorie imposée','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{},"challengeIds":[],"categoryIds":[],"trigger":null}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('CADEAU_MOMO','Event','CADEAU_MOMO','Cadeau de Momo','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"DuplicatePoints":10},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Cell","Manual"],"logic":"All","conditions":[],"scope":"Player","mascot":"Momo","announcement":"Cadeau de Momo !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('RASSEMBLEMENT','Event','RASSEMBLEMENT','Rassemblement','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"DurationSeconds":30},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Cell","Manual"],"logic":"All","conditions":[],"scope":"Board","mascot":"Satsuki","announcement":"Rassemblement !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('INVASION_BONUS','Event','INVASION_BONUS','Invasion de bonus','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"CellCount":3,"DurationTurns":2},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Cell","Manual"],"logic":"All","conditions":[],"scope":"Board","mascot":"Momo","announcement":"Invasion de bonus !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('RENOUVELLEMENT','Event','RENOUVELLEMENT','Renouvellement','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"DurationTurns":2},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Cell","Manual"],"logic":"All","conditions":[],"scope":"Board","mascot":"Satsuki","announcement":"Renouvellement !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('CASE_EXCEPTIONNELLE','Event','CASE_EXCEPTIONNELLE','Case exceptionnelle','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"MultiplierPercent":200},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Cell"],"logic":"All","conditions":[],"scope":"Zone","mascot":"Satsuki","announcement":"Case exceptionnelle !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('GRAND_QUIZ','Event','GRAND_QUIZ','Grand Quiz','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"QuestionCount":3,"DurationSeconds":30},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Cell","Manual"],"logic":"All","conditions":[],"scope":"Board","mascot":"Satsuki","announcement":"Grand Quiz !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('GRANDE_ENCHERE','Event','GRANDE_ENCHERE','Grande enchère','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"MultiplierPercent":200,"DurationSeconds":30},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Cell","Manual"],"logic":"All","conditions":[],"scope":"Board","mascot":"Reika","announcement":"Grande enchère !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('DUEL_CHAMPIONS','Event','DUEL_CHAMPIONS','Duel des champions','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"MinPlayers":2,"QuestionCount":3,"MultiplierPercent":200},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Cell","Manual"],"logic":"All","conditions":[],"scope":"Group","mascot":"Reika","announcement":"Duel des champions !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('DEFI_OUTSIDERS','Event','DEFI_OUTSIDERS','Défi des outsiders','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"MinPlayers":2,"QuestionCount":3,"MultiplierPercent":200},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Cell","Manual"],"logic":"All","conditions":[],"scope":"Group","mascot":"Momo","announcement":"Défi des outsiders !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('DEFI_REIKA','Event','DEFI_REIKA','Défi de Reika','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"DifficultyMin":7,"DifficultyMax":10,"DurationSeconds":30,"MultiplierPercent":200,"PenaltyPoints":10,"DurationTurns":0},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Cell","Manual"],"logic":"All","conditions":[],"scope":"Board","mascot":"Reika","announcement":"Défi de Reika !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('CHOIX_SATSUKI','Event','CHOIX_SATSUKI','Choix de Satsuki','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{"DurationTurns":2},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Cell","Manual"],"logic":"All","conditions":[],"scope":"Board","mascot":"Satsuki","announcement":"Choix de Satsuki !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('SURPRISE_MOMO','Event','SURPRISE_MOMO','Surprise de Momo','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Cell","Manual"],"logic":"All","conditions":[],"scope":"Board","mascot":"Momo","announcement":"Surprise de Momo !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('ROULETTE_EVENEMENTIELLE','Event','ROULETTE_EVENEMENTIELLE','Roulette événementielle','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Cell","Manual"],"logic":"All","conditions":[],"scope":"Board","mascot":"Satsuki","announcement":"Roulette événementielle !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO BoardMechanics VALUES('INTERVENTION_GM','Event','INTERVENTION_GM','Intervention du GM','',1,0,1,'{"modeTags":["AKIBA_RUSH","AKIBA_QUEST"],"numbers":{},"challengeIds":[],"categoryIds":[],"trigger":{"sources":["Manual"],"logic":"All","conditions":[],"scope":"Board","mascot":"Satsuki","announcement":"Intervention du GM !","cooldownTurns":2,"maxOccurrences":null,"randomChancePercent":null}}',strftime('%Y-%m-%dT%H:%M:%fZ','now'));

INSERT INTO BoardMechanicRevisions(Code,Revision,AtUtc,ActorType,ActorId,SnapshotJson)
SELECT Code,Revision,UpdatedAtUtc,'System','MVP-G-001',
 json_object('code',Code,'kind',Kind,'type',Type,'name',Name,'description',Description,
 'revision',Revision,'isArchived',json('false'),'configuration',json(ConfigurationJson),'updatedAtUtc',UpdatedAtUtc)
FROM BoardMechanics;
INSERT INTO SchemaMigrations(Id,AppliedAtUtc)
VALUES('MVP-G-001',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO MvpGGuard SELECT CASE WHEN
 (SELECT count(*) FROM BoardMechanics WHERE Kind='Object')=9
 AND (SELECT count(*) FROM BoardMechanics WHERE Kind='Bonus')=2
 AND (SELECT count(*) FROM BoardMechanics WHERE Kind='Malus')=4
 AND (SELECT count(*) FROM BoardMechanics WHERE Kind='Event')=14
 AND (SELECT count(*) FROM BoardMechanicRevisions)=29
 AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check) THEN 1 ELSE 0 END;
DROP TABLE MvpGGuard;
COMMIT;
