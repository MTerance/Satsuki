PRAGMA foreign_keys=ON;
BEGIN IMMEDIATE;

CREATE TEMP TABLE MvpEGuard (Valid INTEGER NOT NULL CHECK(Valid=1));
INSERT INTO MvpEGuard
SELECT CASE WHEN
    (SELECT COUNT(*) FROM SchemaMigrations WHERE Id IN ('MVP-A-001','MVP-B-001'))=2
    AND NOT EXISTS(SELECT 1 FROM SchemaMigrations WHERE Id='MVP-E-001')
    AND (SELECT COUNT(*) FROM GameModes WHERE Tag IN ('ARCADE','AKIBA_RUSH','AKIBA_QUEST'))=3
    AND NOT EXISTS(SELECT 1 FROM sqlite_master WHERE name IN
        ('ChallengeTypes','ChallengeTypeModes','Challenges','ChallengeModes','AuditEvents_MvpE_Previous'))
    AND (SELECT COUNT(*) FROM pragma_table_info('AuditEvents'))=9
    AND (SELECT COUNT(*) FROM pragma_table_info('AuditEvents') WHERE name IN
        ('Id','OccurredAtUtc','EntityType','EntityId','Action','ActorType','ActorId','CorrelationId','DetailsJson'))=9
    AND (SELECT COUNT(*) FROM sqlite_master WHERE tbl_name='AuditEvents' AND type='index')=3
    AND (SELECT COUNT(*) FROM sqlite_master WHERE tbl_name='AuditEvents' AND type='index'
        AND name IN ('IX_AuditEvents_Date','IX_AuditEvents_Entity','IX_AuditEvents_Actor'))=3
    AND NOT EXISTS(SELECT 1 FROM sqlite_master WHERE tbl_name='AuditEvents' AND type='trigger')
    AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
    THEN 1 ELSE 0 END;

CREATE TABLE ChallengeTypes (
    Code TEXT PRIMARY KEY NOT NULL COLLATE BINARY,
    Name TEXT NOT NULL,
    Family TEXT NOT NULL CHECK(Family IN ('Response','Media','Mechanic'))
);
INSERT INTO ChallengeTypes(Code,Name,Family) VALUES
    ('QUESTION_ANSWER','Question à réponse ouverte','Response'),
    ('QCM_SINGLE','QCM classique','Response'),
    ('TRUE_FALSE','Vrai/Faux','Response'),
    ('QCM_MULTIPLE','QCM à réponses multiples','Response'),
    ('ESTIMATION','Estimation','Response'),
    ('VIDEO_EXTRACT','Extrait vidéo','Media'),
    ('RISK','Prise de risque','Mechanic'),
    ('ALL_OR_NOTHING','Tout ou rien','Mechanic');

CREATE TABLE ChallengeTypeModes (
    TypeCode TEXT NOT NULL REFERENCES ChallengeTypes(Code),
    IdGameMode INTEGER NOT NULL REFERENCES GameModes(Id),
    PRIMARY KEY(TypeCode,IdGameMode)
);
INSERT INTO ChallengeTypeModes(TypeCode,IdGameMode)
SELECT t.Code,m.Id FROM ChallengeTypes t CROSS JOIN GameModes m
WHERE m.Tag IN ('ARCADE','AKIBA_RUSH','AKIBA_QUEST');

CREATE TABLE Challenges (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    TypeCode TEXT NOT NULL REFERENCES ChallengeTypes(Code),
    Name TEXT NOT NULL CHECK(length(trim(Name)) BETWEEN 2 AND 200),
    Revision INTEGER NOT NULL DEFAULT 1 CHECK(Revision>=1),
    IsArchived INTEGER NOT NULL DEFAULT 0 CHECK(IsArchived IN(0,1)),
    IdQuestionAnswer INTEGER REFERENCES QuestionsAnswers(Id) ON DELETE RESTRICT,
    IdQCMQuestion INTEGER REFERENCES QCMQuestion(Id) ON DELETE RESTRICT,
    IdMedia INTEGER REFERENCES Medias(Id) ON DELETE RESTRICT,
    BaseChallengeId INTEGER REFERENCES Challenges(Id) ON DELETE RESTRICT,
    SchemaVersion INTEGER NOT NULL DEFAULT 1 CHECK(SchemaVersion=1),
    ConfigurationJson TEXT NOT NULL CHECK(json_valid(ConfigurationJson) AND json_type(ConfigurationJson)='object'),
    Author TEXT NOT NULL CHECK(length(Author) BETWEEN 1 AND 128),
    CreatedAtUtc TEXT NOT NULL,
    UpdatedAtUtc TEXT NOT NULL,
    UNIQUE(Id,TypeCode),
    CHECK(BaseChallengeId IS NULL OR BaseChallengeId<>Id),
    CHECK(
        CASE TypeCode
        WHEN 'QUESTION_ANSWER' THEN IdQuestionAnswer IS NOT NULL AND IdQCMQuestion IS NULL
            AND IdMedia IS NULL AND BaseChallengeId IS NULL
        WHEN 'QCM_SINGLE' THEN IdQCMQuestion IS NOT NULL AND IdQuestionAnswer IS NULL
            AND IdMedia IS NULL AND BaseChallengeId IS NULL
        WHEN 'TRUE_FALSE' THEN IdQCMQuestion IS NOT NULL AND IdQuestionAnswer IS NULL
            AND IdMedia IS NULL AND BaseChallengeId IS NULL
        WHEN 'QCM_MULTIPLE' THEN IdQCMQuestion IS NOT NULL AND IdQuestionAnswer IS NULL
            AND IdMedia IS NULL AND BaseChallengeId IS NULL
        WHEN 'ESTIMATION' THEN IdQuestionAnswer IS NULL AND IdQCMQuestion IS NULL
            AND IdMedia IS NULL AND BaseChallengeId IS NULL
        WHEN 'VIDEO_EXTRACT' THEN (IdQuestionAnswer IS NULL)<>(IdQCMQuestion IS NULL)
            AND IdMedia IS NOT NULL AND BaseChallengeId IS NULL
        WHEN 'RISK' THEN IdQuestionAnswer IS NULL AND IdQCMQuestion IS NULL
            AND IdMedia IS NULL AND BaseChallengeId IS NOT NULL
        WHEN 'ALL_OR_NOTHING' THEN IdQuestionAnswer IS NULL AND IdQCMQuestion IS NULL
            AND IdMedia IS NULL AND BaseChallengeId IS NOT NULL
        ELSE 0 END
    )
);
CREATE INDEX IX_Challenges_Type_Status ON Challenges(TypeCode,IsArchived,Name COLLATE NOCASE);
CREATE INDEX IX_Challenges_QA ON Challenges(IdQuestionAnswer) WHERE IdQuestionAnswer IS NOT NULL;
CREATE INDEX IX_Challenges_QCM ON Challenges(IdQCMQuestion) WHERE IdQCMQuestion IS NOT NULL;
CREATE INDEX IX_Challenges_Media ON Challenges(IdMedia) WHERE IdMedia IS NOT NULL;
CREATE INDEX IX_Challenges_Base ON Challenges(BaseChallengeId) WHERE BaseChallengeId IS NOT NULL;
CREATE TABLE ChallengeModes (
    IdChallenge INTEGER NOT NULL,
    TypeCode TEXT NOT NULL,
    IdGameMode INTEGER NOT NULL,
    PRIMARY KEY(IdChallenge,IdGameMode),
    FOREIGN KEY(IdChallenge,TypeCode) REFERENCES Challenges(Id,TypeCode) ON DELETE CASCADE,
    FOREIGN KEY(TypeCode,IdGameMode) REFERENCES ChallengeTypeModes(TypeCode,IdGameMode)
);
CREATE INDEX IX_ChallengeModes_Mode ON ChallengeModes(IdGameMode,IdChallenge);

CREATE TRIGGER TR_Challenges_Type_Immutable
BEFORE UPDATE OF TypeCode ON Challenges
WHEN NEW.TypeCode IS NOT OLD.TypeCode
BEGIN
    SELECT RAISE(ABORT,'Challenges: type cannot be changed');
END;
CREATE TRIGGER TR_Challenges_Base_Insert
BEFORE INSERT ON Challenges
WHEN NEW.BaseChallengeId IS NOT NULL AND NOT EXISTS(
    SELECT 1 FROM Challenges b WHERE b.Id=NEW.BaseChallengeId
    AND b.TypeCode NOT IN ('RISK','ALL_OR_NOTHING')
    AND (NEW.IsArchived=1 OR b.IsArchived=0))
BEGIN
    SELECT RAISE(ABORT,'Challenges: invalid base challenge');
END;
CREATE TRIGGER TR_Challenges_Base_Update
BEFORE UPDATE ON Challenges
WHEN NEW.BaseChallengeId IS NOT NULL AND NOT EXISTS(
    SELECT 1 FROM Challenges b WHERE b.Id=NEW.BaseChallengeId
    AND b.TypeCode NOT IN ('RISK','ALL_OR_NOTHING')
    AND (NEW.IsArchived=1 OR b.IsArchived=0))
BEGIN
    SELECT RAISE(ABORT,'Challenges: invalid base challenge');
END;
CREATE TRIGGER TR_Challenges_Base_Archive
BEFORE UPDATE OF IsArchived ON Challenges
WHEN NEW.IsArchived=1 AND EXISTS(
    SELECT 1 FROM Challenges x WHERE x.BaseChallengeId=OLD.Id AND x.IsArchived=0)
BEGIN
    SELECT RAISE(ABORT,'Challenges: active dependent challenge');
END;

-- Extend the existing audit entity CHECK, without discarding history or
-- recycling the AUTOINCREMENT high-water mark. No table references AuditEvents.
CREATE TEMP TABLE MvpEAuditSequence AS
    SELECT COALESCE((SELECT seq FROM sqlite_sequence WHERE name='AuditEvents'),0) AS Seq;
ALTER TABLE AuditEvents RENAME TO AuditEvents_MvpE_Previous;
CREATE TABLE AuditEvents (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    OccurredAtUtc TEXT NOT NULL,
    EntityType TEXT NOT NULL CHECK(EntityType IN ('QuestionAnswer','QCM','Game','Category','Tag','Challenge')),
    EntityId INTEGER NOT NULL CHECK(EntityId>0),
    Action TEXT NOT NULL CHECK(Action IN ('Create','Update','Delete')),
    ActorType TEXT NOT NULL CHECK(ActorType IN ('OrchardUser','AdminApi','System')),
    ActorId TEXT NOT NULL CHECK(length(ActorId) BETWEEN 1 AND 128),
    CorrelationId TEXT NULL,
    DetailsJson TEXT NULL
);
INSERT INTO AuditEvents(Id,OccurredAtUtc,EntityType,EntityId,Action,ActorType,ActorId,CorrelationId,DetailsJson)
SELECT Id,OccurredAtUtc,EntityType,EntityId,Action,ActorType,ActorId,CorrelationId,DetailsJson
FROM AuditEvents_MvpE_Previous;
INSERT INTO MvpEGuard
SELECT CASE WHEN (SELECT count(*) FROM AuditEvents)=(SELECT count(*) FROM AuditEvents_MvpE_Previous)
    AND NOT EXISTS(SELECT * FROM AuditEvents_MvpE_Previous EXCEPT SELECT * FROM AuditEvents)
    THEN 1 ELSE 0 END;
DROP TABLE AuditEvents_MvpE_Previous;
CREATE INDEX IX_AuditEvents_Date ON AuditEvents(OccurredAtUtc DESC,Id DESC);
CREATE INDEX IX_AuditEvents_Entity ON AuditEvents(EntityType,EntityId,OccurredAtUtc DESC,Id DESC);
CREATE INDEX IX_AuditEvents_Actor ON AuditEvents(ActorType,ActorId,OccurredAtUtc DESC);
UPDATE sqlite_sequence SET seq=max(seq,(SELECT Seq FROM MvpEAuditSequence)) WHERE name='AuditEvents';
INSERT INTO sqlite_sequence(name,seq) SELECT 'AuditEvents',Seq FROM MvpEAuditSequence
WHERE NOT EXISTS(SELECT 1 FROM sqlite_sequence WHERE name='AuditEvents');

INSERT INTO SchemaMigrations(Id,AppliedAtUtc)
VALUES('MVP-E-001',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
INSERT INTO MvpEGuard SELECT CASE WHEN
    (SELECT count(*) FROM ChallengeTypes)=8
    AND (SELECT count(*) FROM ChallengeTypeModes)=24
    AND NOT EXISTS(SELECT 1 FROM pragma_foreign_key_check)
    THEN 1 ELSE 0 END;
DROP TABLE MvpEAuditSequence;
DROP TABLE MvpEGuard;
COMMIT;
