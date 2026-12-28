import argparse
import sqlite3
from datetime import datetime, timezone
from pathlib import Path

from solution.domain.enums import DocumentType, Role


def _migration_001_initial_schema(conn: sqlite3.Connection) -> None:
    conn.executescript(
        """
        CREATE TABLE IF NOT EXISTS divisions (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            division_type TEXT NOT NULL,
            name TEXT NOT NULL,
            address TEXT NOT NULL,
            serviced_territory TEXT NOT NULL DEFAULT ''
        );

        CREATE TABLE IF NOT EXISTS users (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            phone TEXT NOT NULL UNIQUE,
            role TEXT NOT NULL,
            division_id INTEGER REFERENCES divisions(id),
            full_name TEXT NOT NULL,
            birth_date TEXT NOT NULL,
            citizenship TEXT NOT NULL,
            passport_series TEXT NOT NULL,
            passport_number TEXT NOT NULL,
            is_hqs INTEGER NOT NULL DEFAULT 0,
            is_hqs_family INTEGER NOT NULL DEFAULT 0,
            is_resettlement INTEGER NOT NULL DEFAULT 0,
            is_resettlement_family INTEGER NOT NULL DEFAULT 0,
            entry_date TEXT NOT NULL,
            stay_address TEXT NOT NULL,
            registered_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS sms_confirmations (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            user_id INTEGER REFERENCES users(id),
            phone TEXT NOT NULL,
            code TEXT NOT NULL,
            is_confirmed INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            expires_at TEXT NOT NULL,
            confirmed_at TEXT
        );

        CREATE TABLE IF NOT EXISTS sessions (
            token_hash TEXT PRIMARY KEY,
            user_id INTEGER NOT NULL REFERENCES users(id),
            role TEXT NOT NULL,
            expires_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS ndfl_payments (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            applicant_id INTEGER NOT NULL REFERENCES users(id),
            amount REAL NOT NULL,
            paid_months_count INTEGER NOT NULL,
            external_tx_id TEXT NOT NULL DEFAULT '',
            receipt_number TEXT NOT NULL DEFAULT '',
            receipt_file_url TEXT NOT NULL DEFAULT '',
            receipt_content BLOB NOT NULL DEFAULT X'',
            payment_status TEXT NOT NULL,
            payment_date TEXT,
            active_application_id INTEGER
        );

        CREATE TABLE IF NOT EXISTS gateway_payments (
            external_tx_id TEXT PRIMARY KEY,
            payment_id INTEGER NOT NULL,
            applicant_id INTEGER NOT NULL,
            amount REAL NOT NULL,
            status TEXT NOT NULL,
            receipt_number TEXT NOT NULL DEFAULT '',
            receipt_content BLOB NOT NULL DEFAULT X'',
            paid_at TEXT
        );

        CREATE TABLE IF NOT EXISTS patent_applications (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            applicant_id INTEGER NOT NULL REFERENCES users(id),
            officer_id INTEGER REFERENCES users(id),
            ndfl_payment_id INTEGER NOT NULL REFERENCES ndfl_payments(id),
            division_id INTEGER NOT NULL REFERENCES divisions(id),
            division_type TEXT NOT NULL,
            division_address TEXT NOT NULL,
            entry_date TEXT NOT NULL,
            stay_address TEXT NOT NULL,
            passport_series TEXT NOT NULL,
            passport_number TEXT NOT NULL,
            submission_deadline TEXT NOT NULL,
            current_status TEXT NOT NULL,
            is_overdue INTEGER NOT NULL DEFAULT 0,
            decision_comment TEXT NOT NULL DEFAULT '',
            submitted_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS revision_requests (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            application_id INTEGER NOT NULL REFERENCES patent_applications(id),
            officer_id INTEGER NOT NULL REFERENCES users(id),
            required_changes TEXT NOT NULL,
            is_resolved INTEGER NOT NULL DEFAULT 0,
            requested_at TEXT NOT NULL,
            resolved_at TEXT
        );

        CREATE TABLE IF NOT EXISTS application_documents (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            application_id INTEGER NOT NULL REFERENCES patent_applications(id),
            revision_request_id INTEGER REFERENCES revision_requests(id),
            doc_type TEXT NOT NULL,
            file_name TEXT NOT NULL,
            file_url TEXT NOT NULL,
            file_content BLOB NOT NULL DEFAULT X'',
            is_verified INTEGER NOT NULL DEFAULT 0,
            uploaded_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS status_history (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            application_id INTEGER NOT NULL REFERENCES patent_applications(id),
            initiator_id INTEGER NOT NULL REFERENCES users(id),
            previous_status TEXT,
            new_status TEXT NOT NULL,
            comment TEXT NOT NULL,
            changed_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS patents (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            application_id INTEGER NOT NULL UNIQUE REFERENCES patent_applications(id),
            applicant_id INTEGER NOT NULL REFERENCES users(id),
            issued_officer_id INTEGER NOT NULL REFERENCES users(id),
            series TEXT NOT NULL,
            number TEXT NOT NULL UNIQUE,
            full_name TEXT NOT NULL,
            birth_date TEXT NOT NULL,
            citizenship TEXT NOT NULL,
            passport_data TEXT NOT NULL,
            territory TEXT NOT NULL,
            issue_date TEXT NOT NULL,
            pickup_deadline TEXT NOT NULL,
            picked_up_at TEXT,
            is_verified_by_applicant INTEGER NOT NULL DEFAULT 0,
            is_data_correct INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS typo_correction_requests (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            patent_id INTEGER NOT NULL REFERENCES patents(id),
            applicant_id INTEGER NOT NULL REFERENCES users(id),
            officer_id INTEGER REFERENCES users(id),
            field_name TEXT NOT NULL,
            current_value TEXT NOT NULL,
            expected_value TEXT NOT NULL,
            typo_description TEXT NOT NULL,
            status TEXT NOT NULL,
            officer_response TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            resolved_at TEXT
        );

        CREATE TABLE IF NOT EXISTS config_rules (
            rule_key TEXT PRIMARY KEY,
            rule_value TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS config_eligible_citizenships (
            country_name TEXT PRIMARY KEY
        );

        CREATE TABLE IF NOT EXISTS config_required_documents (
            doc_type TEXT PRIMARY KEY,
            label TEXT NOT NULL,
            sort_order INTEGER NOT NULL DEFAULT 0
        );
        """
    )


def _migration_002_seed_initial_data(conn: sqlite3.Connection) -> None:
    if conn.execute("SELECT COUNT(*) FROM divisions").fetchone()[0] == 0:
        conn.executemany(
            "INSERT INTO divisions (id, division_type, name, address, serviced_territory) VALUES (?, ?, ?, ?, ?)",
            [
                (
                    1,
                    "Подразделение МВД",
                    "ОВМ УМВД по г. Тюмени",
                    "г. Тюмень, ул. Республики, д. 55",
                    "Тюмень, Центральный, Калининский, Ленинский, Восточный",
                ),
                (
                    2,
                    "ФГУП ПВС МВД России",
                    "Филиал ФГУП ПВС МВД России по Тюменской области",
                    "г. Тюмень, ул. 50 лет Октября, д. 63",
                    "Тюмень, Тюменская область, Тобольск, Ишим, Ялуторовск",
                ),
            ],
        )

    now_iso = datetime.now(timezone.utc).isoformat()
    officers = [
        (
            "+79001110001",
            Role.OFFICER.value,
            1,
            "Сергеев Виктор Николаевич",
            "1985-04-12",
            "Россия",
            "7105",
            "112233",
            "2020-01-01",
            "г. Тюмень, ул. Республики, д. 55",
            now_iso,
        ),
        (
            "+79001110002",
            Role.OFFICER.value,
            2,
            "Ковалева Анна Петровна",
            "1990-09-23",
            "Россия",
            "7110",
            "445566",
            "2020-01-01",
            "г. Тюмень, ул. 50 лет Октября, д. 63",
            now_iso,
        ),
    ]
    conn.executemany(
        """
        INSERT OR IGNORE INTO users (
            phone, role, division_id, full_name, birth_date, citizenship,
            passport_series, passport_number, is_hqs, is_hqs_family,
            is_resettlement, is_resettlement_family, entry_date, stay_address, registered_at
        ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, 0, 0, 0, 0, ?, ?, ?)
        """,
        officers,
    )

    conn.executemany(
        "INSERT OR IGNORE INTO config_rules (rule_key, rule_value) VALUES (?, ?)",
        [
            ("submission_deadline_days", "30"),
            ("pickup_deadline_days", "45"),
        ],
    )

    conn.executemany(
        "INSERT OR IGNORE INTO config_eligible_citizenships (country_name) VALUES (?)",
        [
            ("Азербайджан",),
            ("Таджикистан",),
            ("Узбекистан",),
            ("Молдова",),
            ("Украина",),
        ],
    )

    conn.executemany(
        "INSERT OR IGNORE INTO config_required_documents (doc_type, label, sort_order) VALUES (?, ?, ?)",
        [
            (DocumentType.PASSPORT_TRANSLATION.value, "Нотариальный перевод паспорта", 1),
            (DocumentType.MIGRATION_CARD.value, "Миграционная карта", 2),
            (DocumentType.MEDICAL_CERTIFICATE.value, "Медицинская справка", 3),
            (DocumentType.LANGUAGE_CERTIFICATE.value, "Сертификат о знании русского языка", 4),
            (DocumentType.NDFL_RECEIPT.value, "Квитанция об уплате аванса НДФЛ", 5),
        ],
    )


def _migration_003_structured_divisions_and_rules(conn: sqlite3.Connection) -> None:
    cols = {row[1] for row in conn.execute("PRAGMA table_info(divisions)").fetchall()}
    if "serviced_cities" not in cols:
        conn.execute("ALTER TABLE divisions ADD COLUMN serviced_cities TEXT NOT NULL DEFAULT ''")
    if "serviced_districts" not in cols:
        conn.execute("ALTER TABLE divisions ADD COLUMN serviced_districts TEXT NOT NULL DEFAULT ''")
    if "patent_series" not in cols:
        conn.execute("ALTER TABLE divisions ADD COLUMN patent_series TEXT NOT NULL DEFAULT ''")
    if "patent_territory" not in cols:
        conn.execute("ALTER TABLE divisions ADD COLUMN patent_territory TEXT NOT NULL DEFAULT ''")

    conn.execute(
        """
        UPDATE divisions
        SET serviced_cities = ?, serviced_districts = ?, patent_series = ?, patent_territory = ?
        WHERE id = 1
        """,
        (
            "Тюмень",
            "Центральный, Калининский, Ленинский, Восточный",
            "72",
            "Тюменская область",
        ),
    )
    conn.execute(
        """
        UPDATE divisions
        SET serviced_cities = ?, serviced_districts = ?, patent_series = ?, patent_territory = ?
        WHERE id = 2
        """,
        (
            "Тюмень, Тобольск, Ишим, Ялуторовск",
            "Центральный, Калининский, Ленинский, Восточный",
            "72",
            "Тюменская область",
        ),
    )

    conn.executemany(
        "INSERT OR IGNORE INTO config_rules (rule_key, rule_value) VALUES (?, ?)",
        [
            ("ndfl_monthly_rate", "6500"),
            ("max_paid_months", "12"),
        ],
    )

    conn.execute(
        """
        CREATE UNIQUE INDEX IF NOT EXISTS idx_ndfl_payments_receipt_unique
        ON ndfl_payments(receipt_number) WHERE receipt_number != ''
        """
    )
    conn.execute(
        """
        CREATE UNIQUE INDEX IF NOT EXISTS idx_ndfl_payments_tx_unique
        ON ndfl_payments(external_tx_id) WHERE external_tx_id != ''
        """
    )


MIGRATIONS = [
    ("001_initial_schema", _migration_001_initial_schema),
    ("002_seed_initial_data", _migration_002_seed_initial_data),
    ("003_structured_divisions_and_rules", _migration_003_structured_divisions_and_rules),
]


def run_migrations(db_path: str | Path) -> None:
    target = Path(db_path)
    target.parent.mkdir(parents=True, exist_ok=True)
    conn = sqlite3.connect(str(target), timeout=10.0)
    try:
        conn.execute("PRAGMA foreign_keys = ON;")
        conn.execute("PRAGMA journal_mode = WAL;")
        conn.execute(
            """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                version TEXT PRIMARY KEY,
                applied_at TEXT NOT NULL
            );
            """
        )
        applied = {row[0] for row in conn.execute("SELECT version FROM schema_migrations").fetchall()}
        for version, fn in MIGRATIONS:
            if version in applied:
                continue
            fn(conn)
            conn.execute(
                "INSERT INTO schema_migrations (version, applied_at) VALUES (?, ?)",
                (version, datetime.now(timezone.utc).isoformat()),
            )
            conn.commit()
    finally:
        conn.close()


def main() -> None:
    parser = argparse.ArgumentParser(description="Миграции БД SQLite")
    parser.add_argument(
        "--db",
        default=str(Path(__file__).resolve().parent.parent / "data" / "patentator.db"),
    )
    args = parser.parse_args()
    run_migrations(args.db)
    print(f"Миграции применены: {Path(args.db).resolve()}")


if __name__ == "__main__":
    main()
