"""
AkibaQuiz.Consolidation
sqlite_media_integrity.py

Version : 1.0.0
TP I.3.6.7.6

Validation des phases multimedias et de la
capacite maximale de 30 associations.

Les bases sources sont ouvertes en lecture seule.
Toutes les modifications sont effectuees en memoire.
"""

import argparse
import sqlite3

from pathlib import Path

from sqlite_test_support import (
    create_media_database,
    MEDIA_PHASE_MIGRATION,
)


# ==========================================
# 01 - CONFIGURATION
# ==========================================

PHASES = (
    "BeforeQuestion",
    "DuringQuestion",
    "BeforeAnswer",
    "DuringAnswer",
    "AfterAnswer",
)

INVALID_PHASES = (
    ("UnknownPhase", "unsupported phase"),
    ("duringquestion", "unsupported phase"),
    ("DURINGQUESTION", "unsupported phase"),
    (" DuringQuestion", "unsupported phase"),
    ("DuringQuestion ", "unsupported phase"),
    ("", "phase required"),
    (None, "phase required"),
    ("   ", "phase required"),
)

MAX_ASSOCIATIONS = 30

OWNER_FIELDS = {
    "QA": "IdQuestionAnswer",
    "QCM": "IdQCMQuestion",
}

OWNER_TABLES = {
    "QA": "QuestionsAnswers",
    "QCM": "QCMQuestion",
}

RESULTS = []


# ==========================================
# 02 - INITIALISATION
# ==========================================

def load_memory_database(path):

    source_path = Path(path).resolve()

    if not source_path.is_file():
        raise FileNotFoundError(source_path)

    source = sqlite3.connect(
        source_path.as_uri() + "?mode=ro",
        uri=True,
    )

    memory = sqlite3.connect(
        ":memory:",
        isolation_level=None,
    )

    try:
        source.backup(memory)
    finally:
        source.close()

    memory.execute("PRAGMA foreign_keys = ON")

    assert memory.execute(
        "PRAGMA foreign_keys"
    ).fetchone()[0] == 1

    return memory


def get_fixtures(db):

    medias = [
        row[0]
        for row in db.execute(
            "SELECT Id FROM Medias ORDER BY Id"
        )
    ]

    owners = {}

    for kind, table in OWNER_TABLES.items():

        owners[kind] = [
            row[0]
            for row in db.execute(
                f"SELECT Id FROM {table} ORDER BY Id"
            )
        ]

    if len(medias) < 7:
        raise RuntimeError(
            "Sept medias minimum sont necessaires."
        )

    for kind, ids in owners.items():

        if len(ids) < 2:
            raise RuntimeError(
                f"Deux questions {kind} minimum necessaires."
            )

    return medias, owners


# ==========================================
# 03 - MOTEUR DE TESTS
# ==========================================

def record_result(test_id, description, passed, details=""):

    RESULTS.append(
        (test_id, description, passed)
    )

    status = "PASS" if passed else "FAIL"

    print(
        f"[{test_id}] {status} - {description}"
    )

    if details:
        print(f"    {details}")


def run_test(db, test_id, description, operation):

    db.execute("SAVEPOINT media_test")

    try:

        operation()

        record_result(
            test_id,
            description,
            True,
        )

    except Exception as exc:

        record_result(
            test_id,
            description,
            False,
            str(exc),
        )

    finally:

        db.execute(
            "ROLLBACK TO SAVEPOINT media_test"
        )

        db.execute(
            "RELEASE SAVEPOINT media_test"
        )


def expect_rejection(operation, expected_message):

    try:

        operation()

    except sqlite3.IntegrityError as exc:

        if expected_message not in str(exc):
            raise AssertionError(
                f"Erreur inattendue : {exc}"
            ) from exc

        return

    raise AssertionError(
        "Operation acceptee alors qu'elle devait etre refusee."
    )


# ==========================================
# 04 - OPERATIONS MULTIMEDIAS
# ==========================================

def clear_owner(db, kind, owner_id):

    field = OWNER_FIELDS[kind]

    db.execute(
        f"DELETE FROM MediaQuizz WHERE {field} = ?",
        (owner_id,),
    )


def count_owner(db, kind, owner_id):

    field = OWNER_FIELDS[kind]

    return db.execute(
        f"""
        SELECT COUNT(*)
        FROM MediaQuizz
        WHERE {field} = ?
        """,
        (owner_id,),
    ).fetchone()[0]


def insert_media(db, kind, owner_id, media_id, phase):

    qa_id = owner_id if kind == "QA" else None
    qcm_id = owner_id if kind == "QCM" else None

    cursor = db.execute(
        """
        INSERT INTO MediaQuizz
        (
            IdQuestionAnswer,
            IdQCMQuestion,
            IdMedia,
            TypeDisplay
        )
        VALUES (?, ?, ?, ?)
        """,
        (qa_id, qcm_id, media_id, phase),
    )

    return cursor.lastrowid


def update_phase(db, association_id, phase):

    db.execute(
        """
        UPDATE MediaQuizz
        SET TypeDisplay = ?
        WHERE Id = ?
        """,
        (phase, association_id),
    )


def read_association(db, association_id):

    return db.execute(
        """
        SELECT
            Id,
            IdQuestionAnswer,
            IdQCMQuestion,
            IdMedia,
            TypeDisplay
        FROM MediaQuizz
        WHERE Id = ?
        """,
        (association_id,),
    ).fetchone()


def read_phase(db, association_id):

    return db.execute(
        """
        SELECT TypeDisplay
        FROM MediaQuizz
        WHERE Id = ?
        """,
        (association_id,),
    ).fetchone()[0]


def transfer_owner(db, association_id, kind, owner_id):

    qa_id = owner_id if kind == "QA" else None
    qcm_id = owner_id if kind == "QCM" else None

    db.execute(
        """
        UPDATE MediaQuizz
        SET
            IdQuestionAnswer = ?,
            IdQCMQuestion = ?
        WHERE Id = ?
        """,
        (qa_id, qcm_id, association_id),
    )


def delete_association(db, association_id):

    db.execute(
        "DELETE FROM MediaQuizz WHERE Id = ?",
        (association_id,),
    )


# ==========================================
# 05 - FIXTURES DE CAPACITE
# ==========================================

def build_combinations(medias):

    return [
        (media_id, phase)
        for media_id in medias
        for phase in PHASES
    ]


def fill_owner(db, kind, owner_id, combinations, count):

    clear_owner(db, kind, owner_id)

    ids = []

    for media_id, phase in combinations[:count]:

        association_id = insert_media(
            db,
            kind,
            owner_id,
            media_id,
            phase,
        )

        ids.append(association_id)

    assert count_owner(
        db, kind, owner_id
    ) == count

    return ids


# ==========================================
# 06 - TESTS DES PHASES P01-P26
# ==========================================

def test_phases(db, kind, owner_id, media_id):

    # P01-P05 : INSERT des phases officielles.

    for index, phase in enumerate(PHASES, 1):

        def operation():

            clear_owner(db, kind, owner_id)

            association_id = insert_media(
                db,
                kind,
                owner_id,
                media_id,
                phase,
            )

            assert read_phase(
                db, association_id
            ) == phase

        run_test(
            db,
            f"{kind}/P{index:02}",
            f"INSERT phase {phase}",
            operation,
        )

    # P06-P13 : INSERT des phases invalides.

    for index, item in enumerate(INVALID_PHASES, 6):

        phase, expected = item

        def operation():

            clear_owner(db, kind, owner_id)

            expect_rejection(
                lambda: insert_media(
                    db,
                    kind,
                    owner_id,
                    media_id,
                    phase,
                ),
                expected,
            )

            assert count_owner(
                db, kind, owner_id
            ) == 0

        run_test(
            db,
            f"{kind}/P{index:02}",
            f"INSERT invalide {phase!r}",
            operation,
        )

    # P14-P18 : UPDATE vers les phases officielles.

    for index, phase in enumerate(PHASES, 14):

        def operation():

            clear_owner(db, kind, owner_id)

            initial_phase = next(
                p for p in PHASES if p != phase
            )

            association_id = insert_media(
                db,
                kind,
                owner_id,
                media_id,
                initial_phase,
            )

            update_phase(
                db,
                association_id,
                phase,
            )

            assert read_phase(
                db, association_id
            ) == phase

        run_test(
            db,
            f"{kind}/P{index:02}",
            f"UPDATE phase {phase}",
            operation,
        )

    # P19-P26 : UPDATE vers les phases invalides.

    for index, item in enumerate(INVALID_PHASES, 19):

        phase, expected = item

        def operation():

            clear_owner(db, kind, owner_id)

            association_id = insert_media(
                db,
                kind,
                owner_id,
                media_id,
                "DuringQuestion",
            )

            before = read_association(
                db, association_id
            )

            expect_rejection(
                lambda: update_phase(
                    db,
                    association_id,
                    phase,
                ),
                expected,
            )

            assert read_association(
                db, association_id
            ) == before

        run_test(
            db,
            f"{kind}/P{index:02}",
            f"UPDATE invalide {phase!r}",
            operation,
        )


# ==========================================
# 07 - TESTS DE CAPACITE C01-C14
# ==========================================

def test_capacity(db, medias, owners):

    combinations = build_combinations(medias)

    qa = owners["QA"][0]
    qa_source = owners["QA"][1]

    qcm = owners["QCM"][0]
    qcm_source = owners["QCM"][1]

    media31, phase31 = combinations[30]

    capacity_error = (
        "maximum 30 associations per question"
    )

    def c01():

        for kind, owner in (
            ("QA", qa),
            ("QCM", qcm),
        ):

            fill_owner(
                db, kind, owner,
                combinations, 29
            )

            assert count_owner(
                db, kind, owner
            ) == 29

    def c02():

        for kind, owner in (
            ("QA", qa),
            ("QCM", qcm),
        ):

            fill_owner(
                db, kind, owner,
                combinations, 29
            )

            media, phase = combinations[29]

            insert_media(
                db, kind, owner, media, phase
            )

            assert count_owner(
                db, kind, owner
            ) == 30

    def c03():

        for kind, owner in (
            ("QA", qa),
            ("QCM", qcm),
        ):

            fill_owner(
                db, kind, owner,
                combinations, 30
            )

            expect_rejection(
                lambda: insert_media(
                    db, kind, owner,
                    media31, phase31
                ),
                capacity_error,
            )

            assert count_owner(
                db, kind, owner
            ) == 30

    def c04():

        for kind, owner in (
            ("QA", qa),
            ("QCM", qcm),
        ):

            ids = fill_owner(
                db, kind, owner,
                combinations, 30
            )

            db.execute(
                """
                UPDATE MediaQuizz
                SET IdMedia = ?, TypeDisplay = ?
                WHERE Id = ?
                """,
                (media31, phase31, ids[0]),
            )

            current = read_association(
                db, ids[0]
            )

            assert current[3:] == (
                media31, phase31
            )

            assert count_owner(
                db, kind, owner
            ) == 30

    def c05():

        for kind, owner in (
            ("QA", qa),
            ("QCM", qcm),
        ):

            ids = fill_owner(
                db, kind, owner,
                combinations, 30
            )

            delete_association(db, ids[0])

            assert count_owner(
                db, kind, owner
            ) == 29

    def c06():

        for kind, owner in (
            ("QA", qa),
            ("QCM", qcm),
        ):

            ids = fill_owner(
                db, kind, owner,
                combinations, 30
            )

            delete_association(db, ids[0])

            insert_media(
                db, kind, owner,
                media31, phase31
            )

            assert count_owner(
                db, kind, owner
            ) == 30

    def check_transfer(
        source_kind,
        source_id,
        target_kind,
        target_id,
        target_count,
    ):

        clear_owner(
            db, source_kind, source_id
        )

        fill_owner(
            db,
            target_kind,
            target_id,
            combinations,
            target_count,
        )

        association_id = insert_media(
            db,
            source_kind,
            source_id,
            media31,
            phase31,
        )

        before = read_association(
            db, association_id
        )

        if target_count == 30:

            expect_rejection(
                lambda: transfer_owner(
                    db,
                    association_id,
                    target_kind,
                    target_id,
                ),
                capacity_error,
            )

            assert read_association(
                db, association_id
            ) == before

            assert count_owner(
                db, source_kind, source_id
            ) == 1

            assert count_owner(
                db, target_kind, target_id
            ) == 30

        else:

            transfer_owner(
                db,
                association_id,
                target_kind,
                target_id,
            )

            assert count_owner(
                db, source_kind, source_id
            ) == 0

            assert count_owner(
                db, target_kind, target_id
            ) == 30

            after = read_association(
                db, association_id
            )

            expected_qa = (
                target_id
                if target_kind == "QA"
                else None
            )

            expected_qcm = (
                target_id
                if target_kind == "QCM"
                else None
            )

            assert after == (
                association_id,
                expected_qa,
                expected_qcm,
                media31,
                phase31,
            )

    def c07():

        check_transfer(
            "QA", qa_source, "QA", qa, 29
        )

        check_transfer(
            "QCM", qcm_source, "QCM", qcm, 29
        )

    def c08():

        check_transfer(
            "QA", qa_source, "QA", qa, 30
        )

        check_transfer(
            "QCM", qcm_source, "QCM", qcm, 30
        )

    def c09():

        check_transfer(
            "QA", qa, "QCM", qcm, 29
        )

    def c10():

        check_transfer(
            "QA", qa, "QCM", qcm, 30
        )

    def c11():

        check_transfer(
            "QCM", qcm, "QA", qa, 29
        )

    def c12():

        check_transfer(
            "QCM", qcm, "QA", qa, 30
        )

    def c13():

        for kind, owner in (
            ("QA", qa),
            ("QCM", qcm),
        ):

            fill_owner(
                db, kind, owner,
                combinations, 29
            )

            field = OWNER_FIELDS[kind]

            media30, phase30 = combinations[29]

            expect_rejection(
                lambda: db.execute(
                    f"""
                    INSERT INTO MediaQuizz
                    ({field}, IdMedia, TypeDisplay)
                    VALUES
                        (?, ?, ?),
                        (?, ?, ?)
                    """,
                    (
                        owner, media30, phase30,
                        owner, media31, phase31,
                    ),
                ),
                capacity_error,
            )

            # RAISE(ABORT) annule les deux
            # insertions du meme statement SQL.

            assert count_owner(
                db, kind, owner
            ) == 29

    def c14():

        fill_owner(
            db, "QA", qa,
            combinations, 30
        )

        fill_owner(
            db, "QCM", qcm,
            combinations, 30
        )

        assert count_owner(db, "QA", qa) == 30
        assert count_owner(db, "QCM", qcm) == 30

    scenarios = (
        ("C01", "29 associations", c01),
        ("C02", "30e association", c02),
        ("C03", "31e association refusee", c03),
        ("C04", "UPDATE a capacite maximale", c04),
        ("C05", "DELETE a capacite maximale", c05),
        ("C06", "Insertion apres suppression", c06),
        ("C07", "Transfert meme type vers 29", c07),
        ("C08", "Transfert meme type vers 30", c08),
        ("C09", "Transfert QA vers QCM a 29", c09),
        ("C10", "Transfert QA vers QCM a 30", c10),
        ("C11", "Transfert QCM vers QA a 29", c11),
        ("C12", "Transfert QCM vers QA a 30", c12),
        ("C13", "Atomicite INSERT multiple", c13),
        ("C14", "Independance capacite QA/QCM", c14),
    )

    for test_id, description, operation in scenarios:

        run_test(
            db,
            test_id,
            description,
            operation,
        )


# ==========================================
# 08 - TESTS HISTORIQUES R01-R06
# ==========================================

def test_legacy(original_path, migration_path):

    if original_path is None:

        db = create_media_database(
            strict=False
        )

    else:

        db = load_memory_database(
            original_path
        )

    try:

        medias, owners = get_fixtures(db)

        legacy_ids = []

        # Creation des anciennes associations
        # avant activation des nouveaux triggers.

        for kind in ("QA", "QCM"):

            owner_id = owners[kind][0]

            clear_owner(db, kind, owner_id)

            legacy_ids.append(
                insert_media(
                    db,
                    kind,
                    owner_id,
                    medias[0],
                    "LegacyPhase",
                )
            )

        before = [
            read_association(db, association_id)
            for association_id in legacy_ids
        ]

        migration = Path(
            migration_path
        ).read_text(encoding="utf-8-sig")

        db.executescript(migration)

        def r01():

            after = [
                read_association(db, association_id)
                for association_id in legacy_ids
            ]

            assert after == before

        def r02():

            for association_id in legacy_ids:

                assert read_phase(
                    db, association_id
                ) == "LegacyPhase"

        def r03():

            for association_id in legacy_ids:

                expect_rejection(
                    lambda: update_phase(
                        db,
                        association_id,
                        "LegacyPhase",
                    ),
                    "unsupported phase",
                )

                assert read_phase(
                    db, association_id
                ) == "LegacyPhase"

        def r04():

            for association_id in legacy_ids:

                update_phase(
                    db,
                    association_id,
                    "BeforeAnswer",
                )

                assert read_phase(
                    db, association_id
                ) == "BeforeAnswer"

        def r05():

            for association_id in legacy_ids:

                expect_rejection(
                    lambda: update_phase(
                        db,
                        association_id,
                        "OtherLegacyPhase",
                    ),
                    "unsupported phase",
                )

                assert read_phase(
                    db, association_id
                ) == "LegacyPhase"

        def r06():

            for association_id in legacy_ids:

                delete_association(
                    db, association_id
                )

                assert read_association(
                    db, association_id
                ) is None

        scenarios = (
            ("R01", "Conservation pendant migration", r01),
            ("R02", "Lecture historique", r02),
            ("R03", "Conservation par UPDATE refusee", r03),
            ("R04", "Correction phase historique", r04),
            ("R05", "Autre phase invalide refusee", r05),
            ("R06", "Suppression historique", r06),
        )

        for test_id, description, operation in scenarios:

            run_test(
                db,
                test_id,
                description,
                operation,
            )

        check_integrity(db)

    finally:

        db.close()


# ==========================================
# 09 - INTEGRITE ET ETAT INITIAL
# ==========================================

def check_integrity(db):

    integrity = db.execute(
        "PRAGMA integrity_check"
    ).fetchall()

    foreign_keys = db.execute(
        "PRAGMA foreign_key_check"
    ).fetchall()

    assert integrity == [("ok",)]
    assert foreign_keys == []


def snapshot(db):

    tables = [
        "QuestionsAnswers",
        "QCMQuestion",
        "Medias",
        "MediaQuizz",
        "TypeMedia",
    ]

    audit_exists = db.execute(
        """
        SELECT COUNT(*)
        FROM sqlite_master
        WHERE type = 'table'
          AND name = 'AuditEvents'
        """
    ).fetchone()[0]

    if audit_exists:

        tables.append("AuditEvents")

    return {

        table: db.execute(
            f"SELECT * FROM {table} ORDER BY Id"
        ).fetchall()

        for table in tables
    }


# ==========================================
# 10 - EXECUTION PRINCIPALE
# ==========================================

def main():

    parser = argparse.ArgumentParser()

    parser.add_argument(
        "--database",
        help="Copie SQLite apres migration",
    )

    parser.add_argument(
        "--original-database",
        help="Base SQLite avant migration",
    )

    parser.add_argument(
        "--migration",
        default=str(MEDIA_PHASE_MIGRATION),
        help="Script SQL de migration",
    )

    args = parser.parse_args()

    if bool(args.database) != bool(args.original_database):

        parser.error(
            "--database et --original-database "
            "doivent etre fournis ensemble."
        )

    synthetic_mode = args.database is None

    print("=" * 60)
    print("AKIBAQUIZZ - SQLITE MEDIA INTEGRITY 1.0.0")
    print("=" * 60)

    print(
        f"SQLite Python : {sqlite3.sqlite_version}"
    )

    if synthetic_mode:

        print("Mode : fixtures synthetiques")

        db = create_media_database(
            strict=True
        )

    else:

        print("Mode : bases sources en lecture seule")

        db = load_memory_database(
            args.database
        )

    try:

        medias, owners = get_fixtures(db)

        before = snapshot(db)

        print("\n=== TESTS DES PHASES ===")

        for kind in ("QA", "QCM"):

            test_phases(
                db,
                kind,
                owners[kind][0],
                medias[0],
            )

        print("\n=== TESTS DE CAPACITE ===")

        test_capacity(db, medias, owners)

        assert snapshot(db) == before

        check_integrity(db)

        print("\nROLLBACK DES SCENARIOS : PASS")
        print("INTEGRITE SQLITE : PASS")

    finally:

        db.close()

    print("\n=== TESTS HISTORIQUES ===")

    test_legacy(
        args.original_database,
        args.migration,
    )

    passed = sum(
        1 for _, _, success in RESULTS
        if success
    )

    failed = len(RESULTS) - passed

    print("\n=== BILAN ===")
    print(f"PASS  : {passed}")
    print(f"FAIL  : {failed}")
    print(f"TOTAL : {len(RESULTS)}")

    if failed or len(RESULTS) != 72:

        print("VALIDATION GLOBALE : FAIL")

        return 1

    print("VALIDATION GLOBALE : PASS")

    return 0


if __name__ == "__main__":

    raise SystemExit(main())