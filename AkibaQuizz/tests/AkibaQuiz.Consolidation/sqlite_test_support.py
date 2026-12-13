"""
AkibaQuiz.Consolidation
sqlite_test_support.py

Version : 1.0.0

Construction de bases SQLite synthetiques.
Application des migrations SQL de reference.

Aucun acces a la base utilisateur.
"""

import sqlite3

from pathlib import Path


HERE = Path(__file__).resolve().parent


# ==========================================
# 01 - LOCALISATION DU PROJET
# ==========================================

def source_root():

    for base in (HERE, *HERE.parents):

        for candidate in (base / "patch", base):

            if (
                (candidate / "AkibaQuiz.Infrastructure").is_dir()
                and
                (candidate / "scripts" / "sql").is_dir()
            ):
                return candidate

    raise RuntimeError(
        "Racine du projet AkibaQuizz introuvable."
    )


ROOT = source_root()

SQL_DIRECTORY = ROOT / "scripts" / "sql"

BASE_SCHEMA = HERE / "schema.sql"

MEDIA_INTEGRITY_MIGRATION = (
    SQL_DIRECTORY
    / "TP_5_3_8_3_7_I3_MediaIntegrity.sql"
)

MEDIA_PHASE_MIGRATION = (
    SQL_DIRECTORY
    / "TP_5_3_8_3_7_I3_MediaPhaseIntegrity.sql"
)


# ==========================================
# 02 - EXECUTION SQL
# ==========================================

def execute_sql_file(db, path):

    path = Path(path)

    if not path.is_file():
        raise FileNotFoundError(path)

    if db.in_transaction:
        raise RuntimeError(
            "Une transaction est deja active."
        )

    try:

        db.executescript(
            path.read_text(encoding="utf-8-sig")
        )

    except Exception:

        if db.in_transaction:
            db.rollback()

        raise


def apply_media_phase_migration(db):

    execute_sql_file(
        db,
        MEDIA_PHASE_MIGRATION,
    )


# ==========================================
# 03 - CONTROLE D'INTEGRITE
# ==========================================

def check_database(db):

    integrity = db.execute(
        "PRAGMA integrity_check"
    ).fetchall()

    if integrity != [("ok",)]:

        raise AssertionError(
            f"Integrity check : {integrity}"
        )

    foreign_keys = db.execute(
        "PRAGMA foreign_key_check"
    ).fetchall()

    if foreign_keys:

        raise AssertionError(
            f"Foreign key check : {foreign_keys}"
        )

    enabled = db.execute(
        "PRAGMA foreign_keys"
    ).fetchone()[0]

    if enabled != 1:

        raise AssertionError(
            "Foreign keys desactivees."
        )


# ==========================================
# 04 - CONSTRUCTION DU SCHEMA
# ==========================================

def create_database(strict=True):

    db = sqlite3.connect(
        ":memory:",
        isolation_level=None,
    )

    try:

        db.execute(
            "PRAGMA foreign_keys = ON"
        )

        execute_sql_file(
            db,
            BASE_SCHEMA,
        )

        execute_sql_file(
            db,
            MEDIA_INTEGRITY_MIGRATION,
        )

        if strict:

            apply_media_phase_migration(db)

        check_database(db)

        return db

    except Exception:

        db.close()

        raise


# ==========================================
# 05 - FIXTURES MULTIMEDIAS SYNTHETIQUES
# ==========================================

def seed_media_fixtures(db):

    db.execute("BEGIN")

    try:

        db.execute(
            """
            INSERT INTO Categories (Id, Name)
            VALUES (1, 'Anime')
            """
        )

        db.executemany(
            """
            INSERT INTO TypeMedia (Id, Name)
            VALUES (?, ?)
            """,
            [
                (1, "Image"),
                (2, "Audio"),
                (3, "Video"),
            ],
        )

        db.executemany(
            """
            INSERT INTO Medias
            (Id, Filename, IdTypeMedia)
            VALUES (?, ?, ?)
            """,
            [
                (1, "test/image01.png", 1),
                (2, "test/image02.jpg", 1),
                (3, "test/image03.webp", 1),
                (4, "test/audio01.mp3", 2),
                (5, "test/audio02.ogg", 2),
                (6, "test/video01.mp4", 3),
                (7, "test/video02.webm", 3),
            ],
        )

        db.executemany(
            """
            INSERT INTO QuestionsAnswers
            (
                Id,
                Question,
                Answer,
                IdCategory,
                CreationDate,
                LastUpdateDate,
                Author
            )
            VALUES (?, ?, ?, ?, ?, ?, ?)
            """,
            [
                (
                    1,
                    "Question QA 1",
                    "Reponse QA 1",
                    1,
                    "2026-01-01",
                    "2026-01-01",
                    "test",
                ),
                (
                    2,
                    "Question QA 2",
                    "Reponse QA 2",
                    1,
                    "2026-01-01",
                    "2026-01-01",
                    "test",
                ),
            ],
        )

        db.executemany(
            """
            INSERT INTO QCMQuestion
            (
                Id,
                Question,
                CreationDate,
                LastUpdatedTDate,
                Author,
                IdCategory
            )
            VALUES (?, ?, ?, ?, ?, ?)
            """,
            [
                (
                    1,
                    "Question QCM 1",
                    "2026-01-01",
                    "2026-01-01",
                    "test",
                    1,
                ),
                (
                    2,
                    "Question QCM 2",
                    "2026-01-01",
                    "2026-01-01",
                    "test",
                    1,
                ),
            ],
        )

        db.commit()

    except Exception:

        db.rollback()

        raise

    check_database(db)


# ==========================================
# 06 - BASE MULTIMEDIA PRETE POUR LES TESTS
# ==========================================

def create_media_database(strict=True):

    db = create_database(strict=strict)

    try:

        seed_media_fixtures(db)

        return db

    except Exception:

        db.close()

        raise