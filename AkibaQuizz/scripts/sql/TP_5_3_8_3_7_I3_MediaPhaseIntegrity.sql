-- ============================================
-- AKIBAQUIZZ
-- TP 5.3.8.3.7.I.3.6.7.5.4
-- Media Phase Integrity
-- Version : 1.0.0
--
-- Renforcement :
--   - Domaine strict des phases
--   - Maximum 30 associations par question
--
-- Prerequis :
--   TP_5_3_8_3_7_I3_MediaIntegrity.sql
-- ============================================

PRAGMA foreign_keys = ON;

BEGIN IMMEDIATE;


-- ============================================
-- 1. CONTROLES PREALABLES
-- ============================================

CREATE TEMP TABLE AkibaMediaPhaseIntegrityGuard
(
    ErrorCount INTEGER NOT NULL
        CHECK (ErrorCount = 0)
);

-- Verification de l'integrite referentielle.

INSERT INTO AkibaMediaPhaseIntegrityGuard
SELECT COUNT(*)
FROM pragma_foreign_key_check;


-- Verification des proprietaires.

INSERT INTO AkibaMediaPhaseIntegrityGuard
SELECT COUNT(*)
FROM MediaQuizz
WHERE
    (
        IdQuestionAnswer IS NULL
        AND IdQCMQuestion IS NULL
    )
    OR
    (
        IdQuestionAnswer IS NOT NULL
        AND IdQCMQuestion IS NOT NULL
    );


-- Verification de la capacite QA existante.

INSERT INTO AkibaMediaPhaseIntegrityGuard
SELECT COUNT(*)
FROM
(
    SELECT IdQuestionAnswer
    FROM MediaQuizz
    WHERE IdQuestionAnswer IS NOT NULL
    GROUP BY IdQuestionAnswer
    HAVING COUNT(*) > 30
);


-- Verification de la capacite QCM existante.

INSERT INTO AkibaMediaPhaseIntegrityGuard
SELECT COUNT(*)
FROM
(
    SELECT IdQCMQuestion
    FROM MediaQuizz
    WHERE IdQCMQuestion IS NOT NULL
    GROUP BY IdQCMQuestion
    HAVING COUNT(*) > 30
);


-- Verification des index indispensables.

INSERT INTO AkibaMediaPhaseIntegrityGuard
SELECT CASE
    WHEN COUNT(*) = 3 THEN 0
    ELSE 1
END
FROM sqlite_master
WHERE type = 'index'
  AND tbl_name = 'MediaQuizz'
  AND name IN
  (
      'UX_MediaQuizz_QA_Media_Phase',
      'UX_MediaQuizz_QCM_Media_Phase',
      'IX_MediaQuizz_IdMedia'
  );


DROP TABLE AkibaMediaPhaseIntegrityGuard;


-- ============================================
-- 2. SUPPRESSION DES ANCIENS TRIGGERS
-- ============================================

DROP TRIGGER IF EXISTS
    TR_MediaQuizz_Validate_Insert;

DROP TRIGGER IF EXISTS
    TR_MediaQuizz_Validate_Update;


-- ============================================
-- 3. VALIDATION DES INSERTIONS
-- ============================================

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


-- ============================================
-- 4. VALIDATION DES MODIFICATIONS
-- ============================================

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


-- ============================================
-- 5. VALIDATION AVANT COMMIT
-- ============================================

CREATE TEMP TABLE AkibaMediaPhaseValidationGuard
(
    ErrorCount INTEGER NOT NULL
        CHECK (ErrorCount = 0)
);

INSERT INTO AkibaMediaPhaseValidationGuard
SELECT CASE
    WHEN COUNT(*) = 2 THEN 0
    ELSE 1
END
FROM sqlite_master
WHERE type = 'trigger'
  AND tbl_name = 'MediaQuizz'
  AND name IN
  (
      'TR_MediaQuizz_Validate_Insert',
      'TR_MediaQuizz_Validate_Update'
  );

INSERT INTO AkibaMediaPhaseValidationGuard
SELECT COUNT(*)
FROM pragma_foreign_key_check;

DROP TABLE AkibaMediaPhaseValidationGuard;


-- ============================================
-- 6. VALIDATION DE LA MIGRATION
-- ============================================

COMMIT;

PRAGMA integrity_check;

PRAGMA foreign_key_check;