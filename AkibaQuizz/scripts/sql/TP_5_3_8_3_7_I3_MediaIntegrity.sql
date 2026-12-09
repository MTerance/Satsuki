
-- ============================================
-- AKIBAQUIZZ
-- TP 5.3.8.3.7.I.3
-- Renforcement de l'intégrité multimédia
-- ============================================

PRAGMA foreign_keys = ON;

BEGIN IMMEDIATE;


-- ============================================
-- 1. CONTROLES PREALABLES
-- ============================================

CREATE TEMP TABLE AkibaMediaIntegrityGuard
(
    ErrorCount INTEGER NOT NULL
        CHECK (ErrorCount = 0)
);

INSERT INTO AkibaMediaIntegrityGuard
SELECT COUNT(*)
FROM pragma_foreign_key_check;

INSERT INTO AkibaMediaIntegrityGuard
SELECT COUNT(*)
FROM MediaQuizz
WHERE
    (IdQuestionAnswer IS NULL
     AND IdQCMQuestion IS NULL)

    OR

    (IdQuestionAnswer IS NOT NULL
     AND IdQCMQuestion IS NOT NULL);

INSERT INTO AkibaMediaIntegrityGuard
SELECT COUNT(*)
FROM MediaQuizz
WHERE TypeDisplay IS NULL
   OR trim(TypeDisplay, char(9,10,11,12,13,32)) = '';

DROP TABLE AkibaMediaIntegrityGuard;


-- ============================================
-- 2. CATALOGUE DES TYPES DE MEDIAS
-- ============================================

CREATE UNIQUE INDEX IF NOT EXISTS
    UX_TypeMedia_NormalizedName

ON TypeMedia (
    lower(trim(Name))
);


-- ============================================
-- 3. CATALOGUE DES MEDIAS
-- ============================================

CREATE UNIQUE INDEX IF NOT EXISTS
    UX_Medias_Filename

ON Medias (
    Filename COLLATE BINARY
);


CREATE INDEX IF NOT EXISTS
    IX_Medias_IdTypeMedia

ON Medias (
    IdTypeMedia
);


-- ============================================
-- 4. ASSOCIATIONS QUESTION ANSWER
-- ============================================

CREATE UNIQUE INDEX IF NOT EXISTS
    UX_MediaQuizz_QA_Media_Phase

ON MediaQuizz (
    IdQuestionAnswer,
    IdMedia,
    TypeDisplay
)

WHERE IdQuestionAnswer IS NOT NULL;


-- ============================================
-- 5. ASSOCIATIONS QCM
-- ============================================

CREATE UNIQUE INDEX IF NOT EXISTS
    UX_MediaQuizz_QCM_Media_Phase

ON MediaQuizz (
    IdQCMQuestion,
    IdMedia,
    TypeDisplay
)

WHERE IdQCMQuestion IS NOT NULL;


-- ============================================
-- 6. RECHERCHE INVERSE DES UTILISATIONS
-- ============================================

CREATE INDEX IF NOT EXISTS
    IX_MediaQuizz_IdMedia

ON MediaQuizz (
    IdMedia
);


-- ============================================
-- 7. VALIDATION DES INSERTIONS
-- ============================================

CREATE TRIGGER IF NOT EXISTS
    TR_MediaQuizz_Validate_Insert

BEFORE INSERT ON MediaQuizz

FOR EACH ROW

BEGIN

    SELECT CASE

        WHEN

            (NEW.IdQuestionAnswer IS NULL
             AND NEW.IdQCMQuestion IS NULL)

            OR

            (NEW.IdQuestionAnswer IS NOT NULL
             AND NEW.IdQCMQuestion IS NOT NULL)

        THEN RAISE(
            ABORT,
            'MediaQuizz: exactly one question required'
        )

    END;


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

END;


-- ============================================
-- 8. VALIDATION DES MODIFICATIONS
-- ============================================

CREATE TRIGGER IF NOT EXISTS
    TR_MediaQuizz_Validate_Update

BEFORE UPDATE ON MediaQuizz

FOR EACH ROW

BEGIN

    SELECT CASE

        WHEN

            (NEW.IdQuestionAnswer IS NULL
             AND NEW.IdQCMQuestion IS NULL)

            OR

            (NEW.IdQuestionAnswer IS NOT NULL
             AND NEW.IdQCMQuestion IS NOT NULL)

        THEN RAISE(
            ABORT,
            'MediaQuizz: exactly one question required'
        )

    END;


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

END;


-- ============================================
-- 9. VALIDATION DE LA MIGRATION
-- ============================================

COMMIT;

PRAGMA integrity_check;

PRAGMA foreign_key_check;
