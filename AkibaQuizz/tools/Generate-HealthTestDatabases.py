
"""
AkibaQuizz - SQLite Health Test Database Generator

Version: 1.0.0
TP: 5.3.8.2.1.E.4.6.H.2.2

Python standard library only.
"""

import hashlib
import json
import sqlite3
import sys

from contextlib import closing
from datetime import datetime, timezone
from pathlib import Path


VERSION = "1.0.0"

ROOT = Path(__file__).resolve().parent.parent

SOURCE = ROOT / "data" / "Quizz.db"
OUTPUT = ROOT / "healthtest-data"


REQUIRED_SCHEMA = {
    "AuditEvents": [
        "Id", "OccurredAtUtc", "EntityType",
        "EntityId", "Action", "ActorType",
        "ActorId", "CorrelationId", "DetailsJson"
    ],
    "Categories": [
        "Id", "Name"
    ],
    "GameRounds": [
        "Id", "Position", "IdGame"
    ],
    "Games": [
        "Id", "Name", "Author", "CreationDate"
    ],
    "MediaQuizz": [
        "Id", "IdQCMQuestion", "IdMedia",
        "IdQuestionAnswer", "TypeDisplay"
    ],
    "Medias": [
        "Id", "Filename", "IdTypeMedia"
    ],
    "QCMAnswer": [
        "Id", "Answer"
    ],
    "QCMQuestion": [
        "Id", "Question", "CreationDate",
        "LastUpdatedTDate", "Author", "IdCategory"
    ],
    "QCMQuizz": [
        "Id", "IdQCMQuestion",
        "IdQCMAnswer", "IsTrue"
    ],
    "QuestionsAnswers": [
        "Id", "Question", "Answer", "IdCategory",
        "CreationDate", "LastUpdateDate", "Author"
    ],
    "RoundQuestions": [
        "Id", "Position", "IdGameRound",
        "IdQuestionAnswer", "IdQCMQuestion",
        "IdListQuestionsAnswers"
    ],
    "TagQuizz": [
        "Id", "IdTag", "IdQuestionAnswer", "IdQCM"
    ],
    "Tags": [
        "Id", "Name", "Color"
    ],
    "TypeMedia": [
        "Id", "Name"
    ]
}


def section(title):
    print()
    print("=" * 60)
    print(title)
    print("=" * 60)


def sha256_file(path):
    digest = hashlib.sha256()

    with path.open("rb") as stream:
        for chunk in iter(
            lambda: stream.read(65536), b""
        ):
            digest.update(chunk)

    return digest.hexdigest()


def open_readonly(path):
    return sqlite3.connect(
        path.resolve().as_uri() + "?mode=ro",
        uri=True,
        timeout=5
    )


def backup_database(source, destination):

    if destination.exists():
        raise FileExistsError(destination)

    with closing(open_readonly(source)) as src:
        with closing(
            sqlite3.connect(destination)
        ) as dst:

            src.backup(dst)

    print(f"[OK] Backup: {destination.name}")


def execute_sql(path, sql):

    if path.resolve().parent != OUTPUT.resolve():
        raise RuntimeError(
            "SQL mutation outside test directory."
        )

    if not path.is_file():
        raise FileNotFoundError(path)

    with closing(
        sqlite3.connect(
            path.resolve().as_uri() + "?mode=rw",
            uri=True
        )
    ) as connection:

        with connection:
            connection.executescript(sql)


def read_schema(path):

    with closing(open_readonly(path)) as connection:

        rows = connection.execute("""
            SELECT
                m.name,
                p.name
            FROM sqlite_master AS m
            CROSS JOIN pragma_table_info(m.name) AS p
            WHERE m.type = 'table'
              AND m.name NOT GLOB 'sqlite_*'
        """).fetchall()

    schema = {}

    for table, column in rows:

        table = table.lower()
        column = column.lower()

        schema.setdefault(table, set()).add(column)

    return schema


def validate_schema(schema):

    anomalies = []

    for table, columns in REQUIRED_SCHEMA.items():

        if table.lower() not in schema:

            anomalies.append(
                f"Missing table: {table}"
            )

            continue

        actual_columns = schema[table.lower()]

        for column in columns:

            if column.lower() not in actual_columns:

                anomalies.append(
                    f"Missing column: {table}.{column}"
                )

    return anomalies


def inspect_database(path):

    result = {
        "file": path.name,
        "exists": path.exists(),
        "sizeBytes": None,
        "tableCount": None,
        "columnCount": None,
        "anomalies": [],
        "schemaHealthy": False
    }

    if not path.exists():

        result["anomalies"].append(
            "Database file does not exist."
        )

        return result

    result["sizeBytes"] = path.stat().st_size

    try:

        schema = read_schema(path)

        result["tableCount"] = len(schema)

        result["columnCount"] = sum(
            len(columns)
            for columns in schema.values()
        )

        result["anomalies"] = validate_schema(schema)

        result["schemaHealthy"] = (
            len(result["anomalies"]) == 0
        )

    except sqlite3.Error as error:

        result["anomalies"].append(str(error))

    return result


def generate():

    section("01 - PRECONDITIONS")

    if not SOURCE.is_file():
        raise FileNotFoundError(SOURCE)

    if OUTPUT.exists():
        raise FileExistsError(
            f"Test directory already exists: {OUTPUT}"
        )

    if sqlite3.sqlite_version_info < (3, 35, 0):
        raise RuntimeError(
            "SQLite 3.35 or later is required."
        )

    print("Generator version:", VERSION)
    print("SQLite version   :", sqlite3.sqlite_version)
    print("Source           :", SOURCE)
    print("Output           :", OUTPUT)

    source_info = inspect_database(SOURCE)

    if not source_info["schemaHealthy"]:
        raise RuntimeError(
            "Source schema is incomplete."
        )

    with closing(open_readonly(SOURCE)) as connection:

        integrity = connection.execute(
            "PRAGMA quick_check"
        ).fetchall()

    if integrity != [("ok",)]:
        raise RuntimeError(
            f"Source quick_check failed: {integrity}"
        )

    source_hash_before = sha256_file(SOURCE)

    print("[OK] Source schema")
    print("[OK] Source quick_check")

    OUTPUT.mkdir(parents=True, exist_ok=False)

    section("02 - GENERATE DATABASES")

    valid = OUTPUT / "Quizz.Valid.db"
    empty = OUTPUT / "Quizz.Empty.db"
    missing_table = OUTPUT / "Quizz.MissingTable.db"
    missing_column = OUTPUT / "Quizz.MissingColumn.db"
    corrupted = OUTPUT / "Quizz.Corrupted.db"
    missing = OUTPUT / "Quizz.Missing.db"
    extra_table = OUTPUT / "Quizz.ExtraTable.db"
    extra_column = OUTPUT / "Quizz.ExtraColumn.db"

    # HT-01: coherent copy of the source database.

    backup_database(SOURCE, valid)

    # HT-02: valid SQLite file without user tables.

    with closing(
        sqlite3.connect(empty)
    ) as connection:

        connection.execute("VACUUM")

    print(f"[OK] Empty database: {empty.name}")

    # HT-03: required table removed.

    backup_database(valid, missing_table)

    execute_sql(
        missing_table,
        "DROP TABLE AuditEvents;"
    )

    print("[OK] AuditEvents removed")

    # HT-04: required column removed.

    backup_database(valid, missing_column)

    execute_sql(
        missing_column,
        "ALTER TABLE Tags DROP COLUMN Color;"
    )

    print("[OK] Tags.Color removed")

    # HT-05: invalid SQLite file.

    corrupted.write_bytes(
        b"AKIBAQUIZZ HEALTH TEST INVALID SQLITE FILE\n"
        * 128
    )

    print(f"[OK] Invalid file: {corrupted.name}")

    # HT-06: intentionally absent file.

    print(f"[OK] File intentionally absent: {missing.name}")

    # HT-07: additional table.

    backup_database(valid, extra_table)

    execute_sql(
        extra_table,
        """
        CREATE TABLE HealthTestExtra (
            Id INTEGER PRIMARY KEY,
            Name TEXT
        );
        """
    )

    print("[OK] Additional table created")

    # HT-08: additional column.

    backup_database(valid, extra_column)

    execute_sql(
        extra_column,
        """
        ALTER TABLE Tags
        ADD COLUMN HealthTestExtra TEXT;
        """
    )

    print("[OK] Additional column created")

    section("03 - VALIDATE GENERATED DATABASES")

    scenarios = [
        ("HT-01", valid, True, 200),
        ("HT-02", empty, False, 503),
        ("HT-03", missing_table, False, 503),
        ("HT-04", missing_column, False, 503),
        ("HT-05", corrupted, False, 503),
        ("HT-06", missing, False, None),
        ("HT-07", extra_table, True, 200),
        ("HT-08", extra_column, True, 200)
    ]

    results = []

    for test_id, path, expected, expected_http in scenarios:

        result = inspect_database(path)

        result["id"] = test_id
        result["expectedSchemaHealthy"] = expected
        result["expectedReadinessHttp"] = expected_http

        passed = result["schemaHealthy"] == expected

        if test_id == "HT-02":
            passed = passed and result["tableCount"] == 0

        if test_id == "HT-03":
            passed = passed and result["anomalies"] == [
                "Missing table: AuditEvents"
            ]

        if test_id == "HT-04":
            passed = passed and result["anomalies"] == [
                "Missing column: Tags.Color"
            ]

        if test_id == "HT-05":
            passed = (
                passed
                and result["exists"]
                and result["tableCount"] is None
            )

        if test_id == "HT-06":
            passed = passed and not result["exists"]

        if test_id == "HT-07":
            passed = (
                passed
                and result["tableCount"]
                == source_info["tableCount"] + 1
            )

        if test_id == "HT-08":
            passed = (
                passed
                and result["columnCount"]
                == source_info["columnCount"] + 1
            )

        result["passed"] = passed

        results.append(result)

        status = "OK" if passed else "FAILED"

        print(
            f"[{status}] {test_id} "
            f"{path.name}"
        )

        print(
            f"     Tables: {result['tableCount']} | "
            f"Columns: {result['columnCount']} | "
            f"Healthy: {result['schemaHealthy']}"
        )

        for anomaly in result["anomalies"][:3]:
            print("     -", anomaly)

    section("04 - SOURCE PROTECTION")

    source_hash_after = sha256_file(SOURCE)

    source_unchanged = (
        source_hash_before == source_hash_after
    )

    print("SHA256 before:", source_hash_before)
    print("SHA256 after :", source_hash_after)
    print("Source unchanged:", source_unchanged)

    section("05 - FINAL REPORT")

    passed_count = sum(
        result["passed"]
        for result in results
    )

    manifest = {
        "generatorVersion": VERSION,
        "generatedAtUtc": datetime.now(
            timezone.utc
        ).isoformat(),
        "sqliteVersion": sqlite3.sqlite_version,
        "source": str(SOURCE),
        "sourceSha256Before": source_hash_before,
        "sourceSha256After": source_hash_after,
        "sourceUnchanged": source_unchanged,
        "requiredTableCount": len(REQUIRED_SCHEMA),
        "requiredColumnCount": sum(
            len(columns)
            for columns in REQUIRED_SCHEMA.values()
        ),
        "total": len(results),
        "passed": passed_count,
        "failed": len(results) - passed_count,
        "scenarios": results
    }

    manifest_path = OUTPUT / "manifest.json"

    manifest_path.write_text(
        json.dumps(
            manifest,
            indent=4,
            ensure_ascii=False
        ),
        encoding="utf-8"
    )

    print("Total  :", len(results))
    print("Passed :", passed_count)
    print("Failed :", len(results) - passed_count)
    print("Report :", manifest_path)

    if not source_unchanged:
        raise RuntimeError(
            "Source hash changed during generation. "
            "Check for concurrent application writes."
        )

    if passed_count != len(results):
        raise RuntimeError(
            "One or more generated scenarios failed."
        )

    print()
    print("[SUCCESS] Health test databases generated.")


if __name__ == "__main__":

    try:
        generate()

    except Exception as error:

        print()
        print("[ERROR]", error, file=sys.stderr)

        sys.exit(1)
