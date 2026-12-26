CREATE TABLE "Tags" (
	"Id"	INTEGER NOT NULL,
	"Name"	TEXT NOT NULL UNIQUE,
	"Color"	TEXT,
	PRIMARY KEY("Id" AUTOINCREMENT)
);
CREATE TABLE "Categories" (
	"Id"	INTEGER NOT NULL,
	"Name"	TEXT NOT NULL,
	PRIMARY KEY("Id" AUTOINCREMENT)
);
CREATE TABLE "Games" (
	"Id"	INTEGER NOT NULL,
	"Name"	TEXT NOT NULL,
	"Author"	TEXT NOT NULL,
	"CreationDate"	TEXT, IdGameMode INTEGER REFERENCES GameModes(Id), DraftRevision INTEGER NOT NULL DEFAULT 1
    CHECK (DraftRevision >= 1), IsArchived INTEGER NOT NULL DEFAULT 0
    CHECK (IsArchived IN (0,1)),
	PRIMARY KEY("Id" AUTOINCREMENT)
);
CREATE TABLE "TypeMedia" (
	"Id"	INTEGER NOT NULL,
	"Name"	TEXT NOT NULL,
	PRIMARY KEY("Id" AUTOINCREMENT)
);
CREATE TABLE "GameRounds" (
	"Id"	INTEGER NOT NULL,
	"Position"	INTEGER NOT NULL,
	"IdGame"	INTEGER NOT NULL,
	PRIMARY KEY("Id" AUTOINCREMENT),
	FOREIGN KEY("IdGame") REFERENCES "Games"("Id")
);
CREATE TABLE "QCMAnswer" (
	"Id"	INTEGER NOT NULL,
	"Answer"	TEXT NOT NULL,
	PRIMARY KEY("Id" AUTOINCREMENT)
);
CREATE TABLE "QCMQuizz" (
	"Id"	INTEGER NOT NULL,
	"IdQCMQuestion"	INTEGER NOT NULL,
	"IdQCMAnswer"	INTEGER NOT NULL,
	"IsTrue"	TEXT NOT NULL DEFAULT 'FALSE',
	PRIMARY KEY("Id" AUTOINCREMENT),
	FOREIGN KEY("IdQCMAnswer") REFERENCES "QCMAnswer"("Id"),
	FOREIGN KEY("IdQCMQuestion") REFERENCES "QCMQuestion"("Id")
);
CREATE TABLE "RoundQuestions" (
	"Id"	INTEGER NOT NULL,
	"Position"	INTEGER NOT NULL,
	"IdGameRound"	INTEGER NOT NULL,
	"IdQuestionAnswer"	INTEGER,
	"IdQCMQuestion"	INTEGER,
	"IdListQuestionsAnswers"	INTEGER,
	PRIMARY KEY("Id" AUTOINCREMENT),
	FOREIGN KEY("IdGameRound") REFERENCES "GameRounds"("Id"),
	FOREIGN KEY("IdQCMQuestion") REFERENCES "QCMQuestion"("Id"),
	FOREIGN KEY("IdQuestionAnswer") REFERENCES "QuestionsAnswers"("Id")
);
CREATE TABLE "MediaQuizz" (
	"Id"	INTEGER NOT NULL,
	"IdQCMQuestion"	INTEGER,
	"IdMedia"	INTEGER NOT NULL,
	"IdQuestionAnswer"	INTEGER,
	"TypeDisplay"	TEXT NOT NULL,
	PRIMARY KEY("Id" AUTOINCREMENT),
	FOREIGN KEY("IdMedia") REFERENCES "Medias"("Id"),
	FOREIGN KEY("IdQCMQuestion") REFERENCES "QCMQuestion"("Id"),
	FOREIGN KEY("IdQuestionAnswer") REFERENCES "QuestionsAnswers"("Id")
);
CREATE TABLE "GameModes" (
	"Id"	INTEGER NOT NULL,
	"Name"	TEXT NOT NULL,
	"Tag"	TEXT NOT NULL,
	"DateCreation"	TEXT NOT NULL,
	"DateUpdated"	TEXT NOT NULL,
	"Author"	TEXT NOT NULL,
	PRIMARY KEY("Id" AUTOINCREMENT)
);
CREATE TABLE "Medias" (
	"Id"	INTEGER NOT NULL,
	"Filename"	TEXT NOT NULL,
	"IdTypeMedia"	INTEGER NOT NULL,
	PRIMARY KEY("Id" AUTOINCREMENT),
	FOREIGN KEY("IdTypeMedia") REFERENCES "TypeMedia"("Id")
);
CREATE TABLE "QuestionsAnswers" (
	"Id"	INTEGER NOT NULL,
	"Question"	TEXT NOT NULL,
	"Answer"	TEXT NOT NULL,
	"IdCategory"	INTEGER NOT NULL,
	"CreationDate"	TEXT NOT NULL,
	"LastUpdateDate"	TEXT NOT NULL,
	"Author"	TEXT NOT NULL,
	PRIMARY KEY("Id" AUTOINCREMENT),
	FOREIGN KEY("IdCategory") REFERENCES "Categories"("Id")
);
CREATE TABLE "TagQuizz" (
	"Id"	INTEGER NOT NULL,
	"IdTag"	INTEGER NOT NULL,
	"IdQuestionAnswer"	INTEGER,
	"IdQCM"	INTEGER,
	PRIMARY KEY("Id" AUTOINCREMENT),
	FOREIGN KEY("IdQCM") REFERENCES "QCMQuestion"("Id"),
	FOREIGN KEY("IdQuestionAnswer") REFERENCES "QuestionsAnswers"("Id"),
	FOREIGN KEY("IdTag") REFERENCES "Tags"("Id")
);
CREATE TABLE "QCMQuestion" (
	"Id"	INTEGER NOT NULL,
	"Question"	TEXT NOT NULL,
	"CreationDate"	TEXT NOT NULL,
	"LastUpdatedTDate"	TEXT NOT NULL,
	"Author"	TEXT NOT NULL,
	"IdCategory"	INTEGER NOT NULL,
	PRIMARY KEY("Id" AUTOINCREMENT),
	FOREIGN KEY("IdCategory") REFERENCES "Categories"("Id")
);
CREATE INDEX IX_QuestionsAnswers_Category
ON QuestionsAnswers(IdCategory);
CREATE INDEX IX_QCMQuestion_Category
ON QCMQuestion(IdCategory);
CREATE INDEX IX_TagQuizz_QA_Tag
ON TagQuizz(IdTag, IdQuestionAnswer)
WHERE IdQuestionAnswer IS NOT NULL;
CREATE INDEX IX_TagQuizz_QCM_Tag
ON TagQuizz(IdTag, IdQCM)
WHERE IdQCM IS NOT NULL;
CREATE INDEX IX_QCMQuizz_Question
ON QCMQuizz(IdQCMQuestion);
CREATE UNIQUE INDEX UX_TypeMedia_NormalizedName

ON TypeMedia (
    lower(trim(Name))
);
CREATE UNIQUE INDEX UX_Medias_Filename

ON Medias (
    Filename COLLATE BINARY
);
CREATE INDEX IX_Medias_IdTypeMedia

ON Medias (
    IdTypeMedia
);
CREATE UNIQUE INDEX UX_MediaQuizz_QA_Media_Phase

ON MediaQuizz (
    IdQuestionAnswer,
    IdMedia,
    TypeDisplay
)

WHERE IdQuestionAnswer IS NOT NULL;
CREATE UNIQUE INDEX UX_MediaQuizz_QCM_Media_Phase

ON MediaQuizz (
    IdQCMQuestion,
    IdMedia,
    TypeDisplay
)

WHERE IdQCMQuestion IS NOT NULL;
CREATE INDEX IX_MediaQuizz_IdMedia

ON MediaQuizz (
    IdMedia
);
CREATE TRIGGER TR_MediaQuizz_Validate_Insert

BEFORE INSERT ON MediaQuizz

FOR EACH ROW

BEGIN

    -- ========================================
    -- 3.1 Proprietaire exclusif QA / QCM
    -- ========================================

    SELECT CASE

        WHEN
            (
                NEW.IdQuestionAnswer IS NULL
                AND NEW.IdQCMQuestion IS NULL
            )
            OR
            (
                NEW.IdQuestionAnswer IS NOT NULL
                AND NEW.IdQCMQuestion IS NOT NULL
            )

        THEN RAISE(
            ABORT,
            'MediaQuizz: exactly one question required'
        )

    END;


    -- ========================================
    -- 3.2 Phase obligatoire
    -- ========================================

    SELECT CASE

        WHEN NEW.TypeDisplay IS NULL

          OR trim(
              NEW.TypeDisplay,
              char(9,10,11,12,13,32)
          ) = ''

        THEN RAISE(
            ABORT,
            'MediaQuizz: phase required'
        )

    END;


    -- ========================================
    -- 3.3 Domaine strict des phases
    -- ========================================

    SELECT CASE

        WHEN NEW.TypeDisplay COLLATE BINARY NOT IN
        (
            'BeforeQuestion',
            'DuringQuestion',
            'BeforeAnswer',
            'DuringAnswer',
            'AfterAnswer'
        )

        THEN RAISE(
            ABORT,
            'MediaQuizz: unsupported phase'
        )

    END;


    -- ========================================
    -- 3.4 Capacite maximale QA
    -- ========================================

    SELECT CASE

        WHEN NEW.IdQuestionAnswer IS NOT NULL

         AND
         (
             SELECT COUNT(*)
             FROM MediaQuizz
             WHERE IdQuestionAnswer =
                   NEW.IdQuestionAnswer
         ) >= 30

        THEN RAISE(
            ABORT,
            'MediaQuizz: maximum 30 associations per question'
        )

    END;


    -- ========================================
    -- 3.5 Capacite maximale QCM
    -- ========================================

    SELECT CASE

        WHEN NEW.IdQCMQuestion IS NOT NULL

         AND
         (
             SELECT COUNT(*)
             FROM MediaQuizz
             WHERE IdQCMQuestion =
                   NEW.IdQCMQuestion
         ) >= 30

        THEN RAISE(
            ABORT,
            'MediaQuizz: maximum 30 associations per question'
        )

    END;

END;
CREATE TRIGGER TR_MediaQuizz_Validate_Update

BEFORE UPDATE ON MediaQuizz

FOR EACH ROW

BEGIN

    -- ========================================
    -- 4.1 Proprietaire exclusif QA / QCM
    -- ========================================

    SELECT CASE

        WHEN
            (
                NEW.IdQuestionAnswer IS NULL
                AND NEW.IdQCMQuestion IS NULL
            )
            OR
            (
                NEW.IdQuestionAnswer IS NOT NULL
                AND NEW.IdQCMQuestion IS NOT NULL
            )

        THEN RAISE(
            ABORT,
            'MediaQuizz: exactly one question required'
        )

    END;


    -- ========================================
    -- 4.2 Phase obligatoire
    -- ========================================

    SELECT CASE

        WHEN NEW.TypeDisplay IS NULL

          OR trim(
              NEW.TypeDisplay,
              char(9,10,11,12,13,32)
          ) = ''

        THEN RAISE(
            ABORT,
            'MediaQuizz: phase required'
        )

    END;


    -- ========================================
    -- 4.3 Domaine strict des phases
    -- ========================================

    SELECT CASE

        WHEN NEW.TypeDisplay COLLATE BINARY NOT IN
        (
            'BeforeQuestion',
            'DuringQuestion',
            'BeforeAnswer',
            'DuringAnswer',
            'AfterAnswer'
        )

        THEN RAISE(
            ABORT,
            'MediaQuizz: unsupported phase'
        )

    END;


    -- ========================================
    -- 4.4 Capacite maximale QA
    -- ========================================

    SELECT CASE

        WHEN NEW.IdQuestionAnswer IS NOT NULL

         AND
         (
             SELECT COUNT(*)
             FROM MediaQuizz
             WHERE IdQuestionAnswer =
                   NEW.IdQuestionAnswer
               AND Id <> OLD.Id
         ) >= 30

        THEN RAISE(
            ABORT,
            'MediaQuizz: maximum 30 associations per question'
        )

    END;


    -- ========================================
    -- 4.5 Capacite maximale QCM
    -- ========================================

    SELECT CASE

        WHEN NEW.IdQCMQuestion IS NOT NULL

         AND
         (
             SELECT COUNT(*)
             FROM MediaQuizz
             WHERE IdQCMQuestion =
                   NEW.IdQCMQuestion
               AND Id <> OLD.Id
         ) >= 30

        THEN RAISE(
            ABORT,
            'MediaQuizz: maximum 30 associations per question'
        )

    END;

END;
CREATE TABLE SchemaMigrations (
    Id TEXT PRIMARY KEY NOT NULL,
    AppliedAtUtc TEXT NOT NULL
);
CREATE UNIQUE INDEX UX_GameModes_Tag ON GameModes(Tag COLLATE BINARY);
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
CREATE TRIGGER TR_Games_DefaultArcadeDraft
AFTER INSERT ON Games
WHEN EXISTS(SELECT 1 FROM GameModes WHERE Id=NEW.IdGameMode AND Tag='ARCADE')
BEGIN
    INSERT INTO GameDraftConfigurations(IdGame,SchemaVersion,CommonJson,ModeJson,LegacyCompatible)
    VALUES(NEW.Id,1,'{"minimumPlayers":2,"maximumPlayers":8,"sessionTimeLimitSeconds":null}',NULL,1);
END;
CREATE TABLE ChallengeTypes (
    Code TEXT PRIMARY KEY NOT NULL COLLATE BINARY,
    Name TEXT NOT NULL,
    Family TEXT NOT NULL CHECK(Family IN ('Response','Media','Mechanic'))
);
CREATE TABLE ChallengeTypeModes (
    TypeCode TEXT NOT NULL REFERENCES ChallengeTypes(Code),
    IdGameMode INTEGER NOT NULL REFERENCES GameModes(Id),
    PRIMARY KEY(TypeCode,IdGameMode)
);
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
CREATE INDEX IX_AuditEvents_Date ON AuditEvents(OccurredAtUtc DESC,Id DESC);
CREATE INDEX IX_AuditEvents_Entity ON AuditEvents(EntityType,EntityId,OccurredAtUtc DESC,Id DESC);
CREATE INDEX IX_AuditEvents_Actor ON AuditEvents(ActorType,ActorId,OccurredAtUtc DESC);
