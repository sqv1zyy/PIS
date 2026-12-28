from __future__ import annotations

import secrets
import sqlite3
import threading
from datetime import date, datetime, timezone
from pathlib import Path
from typing import Dict, List, Optional, Tuple

from solution.domain.entities import (
    ApplicationDocument,
    ChangeBundle,
    Division,
    GatewayReceiptResult,
    NdflPayment,
    Patent,
    PatentApplication,
    PatentRulesConfig,
    PaymentSessionInfo,
    RevisionRequest,
    SaveResult,
    Session,
    SmsConfirmation,
    StatusHistory,
    TypoCorrectionRequest,
    User,
)
from solution.domain.enums import (
    ApplicationStatus,
    DocumentType,
    PaymentStatus,
    Role,
    TypoRequestStatus,
)


class PaymentGatewayClient:
    def __init__(self, repo: "PatentRepository"):
        self.repo = repo

    def create_payment_session(self, payment_id: int, amount: float, applicant_id: int) -> PaymentSessionInfo:
        external_tx_id = f"TX-{payment_id}-{secrets.token_hex(4).upper()}"
        conn = self.repo.get_connection()
        conn.execute("BEGIN IMMEDIATE;")
        try:
            conn.execute(
                """
                INSERT INTO gateway_payments (external_tx_id, payment_id, applicant_id, amount, status)
                VALUES (?, ?, ?, ?, ?)
                """,
                (external_tx_id, payment_id, applicant_id, amount, PaymentStatus.PENDING.value),
            )
            conn.execute("COMMIT;")
        except Exception:
            conn.execute("ROLLBACK;")
            raise
        return PaymentSessionInfo(
            external_tx_id=external_tx_id,
            payment_url=f"/bank/pay/{external_tx_id}",
        )

    def complete_session(self, external_tx_id: str, approved: bool) -> bool:
        conn = self.repo.get_connection()
        row = conn.execute(
            "SELECT * FROM gateway_payments WHERE external_tx_id = ?",
            (external_tx_id,),
        ).fetchone()
        if row is None or row["status"] != PaymentStatus.PENDING.value:
            return False

        now = datetime.now(timezone.utc)
        conn.execute("BEGIN IMMEDIATE;")
        try:
            if approved:
                receipt_number = f"NDFL-{now.strftime('%Y%m%d')}-{row['payment_id']:05d}"
                receipt_text = (
                    f"КВИТАНЦИЯ ОБ ОПЛАТЕ АВАНСОВОГО ПЛАТЕЖА НДФЛ\n"
                    f"Номер квитанции: {receipt_number}\n"
                    f"ID операции банка: {external_tx_id}\n"
                    f"ID платежа: {row['payment_id']}\n"
                    f"Сумма: {row['amount']:.2f} RUB\n"
                    f"Статус: CONFIRMED\n"
                    f"Дата оплаты: {now.isoformat()}\n"
                ).encode("utf-8")
                conn.execute(
                    """
                    UPDATE gateway_payments
                    SET status = ?, receipt_number = ?, receipt_content = ?, paid_at = ?
                    WHERE external_tx_id = ?
                    """,
                    (
                        PaymentStatus.CONFIRMED.value,
                        receipt_number,
                        sqlite3.Binary(receipt_text),
                        now.isoformat(),
                        external_tx_id,
                    ),
                )
            else:
                conn.execute(
                    "UPDATE gateway_payments SET status = ?, paid_at = ? WHERE external_tx_id = ?",
                    (PaymentStatus.FAILED.value, now.isoformat(), external_tx_id),
                )
            conn.execute("COMMIT;")
            return True
        except Exception:
            conn.execute("ROLLBACK;")
            raise

    def get_session_info(self, external_tx_id: str) -> Optional[Dict[str, object]]:
        row = self.repo.get_connection().execute(
            "SELECT external_tx_id, payment_id, applicant_id, amount, status, receipt_number, paid_at "
            "FROM gateway_payments WHERE external_tx_id = ?",
            (external_tx_id,),
        ).fetchone()
        if row is None:
            return None
        return dict(row)

    def fetch_receipt(self, external_tx_id: str) -> GatewayReceiptResult:
        row = self.repo.get_connection().execute(
            "SELECT * FROM gateway_payments WHERE external_tx_id = ?",
            (external_tx_id,),
        ).fetchone()
        if row is None:
            return GatewayReceiptResult(is_paid=False, error_message="Операция не найдена в платежном шлюзе.")
        if row["status"] == PaymentStatus.CONFIRMED.value:
            return GatewayReceiptResult(
                is_paid=True,
                receipt_number=row["receipt_number"],
                receipt_file_url=f"/api/payments/{row['payment_id']}/receipt",
                receipt_content=bytes(row["receipt_content"]),
                paid_at=datetime.fromisoformat(row["paid_at"]) if row["paid_at"] else datetime.now(timezone.utc),
            )
        if row["status"] == PaymentStatus.FAILED.value:
            return GatewayReceiptResult(is_paid=False, error_message="Банк отклонил операцию оплаты.")
        return GatewayReceiptResult(is_paid=False, error_message="Оплата еще не подтверждена в банке.")


class PatentRepository:
    def __init__(self, db_path: str | Path):
        self.db_path = Path(db_path)
        self.db_path.parent.mkdir(parents=True, exist_ok=True)
        self._local = threading.local()
        self._connections: List[sqlite3.Connection] = []
        self._conn_lock = threading.Lock()

    def get_connection(self) -> sqlite3.Connection:
        conn = getattr(self._local, "conn", None)
        if conn is None:
            conn = sqlite3.connect(str(self.db_path), timeout=10.0, isolation_level=None)
            conn.row_factory = sqlite3.Row
            conn.execute("PRAGMA foreign_keys = ON;")
            conn.execute("PRAGMA busy_timeout = 5000;")
            self._local.conn = conn
            with self._conn_lock:
                self._connections.append(conn)
        return conn

    def close_current_thread_connection(self) -> None:
        conn = getattr(self._local, "conn", None)
        if conn is None:
            return
        try:
            conn.close()
        except Exception:
            pass
        self._local.conn = None
        with self._conn_lock:
            if conn in self._connections:
                self._connections.remove(conn)

    def close(self) -> None:
        with self._conn_lock:
            for conn in self._connections:
                try:
                    conn.close()
                except Exception:
                    pass
            self._connections.clear()
        self._local = threading.local()

    def _begin(self, conn: sqlite3.Connection) -> None:
        conn.execute("BEGIN IMMEDIATE;")

    def _commit(self, conn: sqlite3.Connection) -> None:
        conn.execute("COMMIT;")

    def _rollback(self, conn: sqlite3.Connection) -> None:
        try:
            conn.execute("ROLLBACK;")
        except sqlite3.Error:
            pass

    def get_rules_config(self) -> PatentRulesConfig:
        conn = self.get_connection()
        rule_rows = conn.execute("SELECT rule_key, rule_value FROM config_rules").fetchall()
        rules = {r["rule_key"]: r["rule_value"] for r in rule_rows}
        required_keys = (
            "submission_deadline_days",
            "pickup_deadline_days",
            "ndfl_monthly_rate",
            "max_paid_months",
        )
        missing = [k for k in required_keys if k not in rules]
        if missing:
            raise RuntimeError("Отсутствуют обязательные правила в БД: " + ", ".join(missing))
        country_rows = conn.execute("SELECT country_name FROM config_eligible_citizenships").fetchall()
        countries = frozenset(r["country_name"] for r in country_rows)
        doc_rows = conn.execute("SELECT doc_type FROM config_required_documents ORDER BY sort_order").fetchall()
        doc_types = frozenset(DocumentType(r["doc_type"]) for r in doc_rows)
        return PatentRulesConfig(
            eligible_citizenships=countries,
            submission_deadline_days=int(rules["submission_deadline_days"]),
            pickup_deadline_days=int(rules["pickup_deadline_days"]),
            ndfl_monthly_rate=float(rules["ndfl_monthly_rate"]),
            max_paid_months=int(rules["max_paid_months"]),
            required_doc_types=doc_types,
        )

    def list_required_documents(self) -> List[Tuple[DocumentType, str]]:
        rows = self.get_connection().execute(
            "SELECT doc_type, label FROM config_required_documents ORDER BY sort_order ASC"
        ).fetchall()
        return [(DocumentType(r["doc_type"]), r["label"]) for r in rows]

    def list_divisions(self) -> List[Division]:
        rows = self.get_connection().execute("SELECT * FROM divisions ORDER BY id").fetchall()
        return [self._row_to_division(r) for r in rows]

    def find_divisions_by_territory(self, stay_address: str) -> List[Division]:
        divisions = self.list_divisions()
        return [d for d in divisions if d.serves_address(stay_address)]

    def find_division_by_id(self, division_id: int) -> Optional[Division]:
        row = self.get_connection().execute("SELECT * FROM divisions WHERE id = ?", (division_id,)).fetchone()
        return self._row_to_division(row) if row else None

    def find_user_by_phone(self, phone: str) -> Optional[User]:
        row = self.get_connection().execute("SELECT * FROM users WHERE phone = ?", (phone,)).fetchone()
        return self._row_to_user(row) if row else None

    def find_applicant_by_id(self, applicant_id: int) -> Optional[User]:
        row = self.get_connection().execute(
            "SELECT * FROM users WHERE id = ? AND role = ?",
            (applicant_id, Role.APPLICANT.value),
        ).fetchone()
        return self._row_to_user(row) if row else None

    def find_officer_by_id(self, officer_id: int) -> Optional[User]:
        row = self.get_connection().execute(
            "SELECT * FROM users WHERE id = ? AND role = ?",
            (officer_id, Role.OFFICER.value),
        ).fetchone()
        return self._row_to_user(row) if row else None

    def save_user(self, user: User) -> User:
        conn = self.get_connection()
        self._begin(conn)
        try:
            cur = conn.execute(
                """
                INSERT INTO users (
                    phone, role, division_id, full_name, birth_date, citizenship,
                    passport_series, passport_number, is_hqs, is_hqs_family,
                    is_resettlement, is_resettlement_family, entry_date, stay_address, registered_at
                ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                """,
                (
                    user.phone,
                    user.role.value,
                    user.division_id,
                    user.full_name,
                    user.birth_date.isoformat(),
                    user.citizenship,
                    user.passport_series,
                    user.passport_number,
                    int(user.is_hqs),
                    int(user.is_hqs_family),
                    int(user.is_resettlement),
                    int(user.is_resettlement_family),
                    user.entry_date.isoformat(),
                    user.stay_address,
                    user.registered_at.isoformat(),
                ),
            )
            user.id = cur.lastrowid
            self._commit(conn)
            return user
        except Exception:
            self._rollback(conn)
            raise

    def save_sms_confirmation(self, sms: SmsConfirmation) -> SmsConfirmation:
        conn = self.get_connection()
        self._begin(conn)
        try:
            if sms.id is None:
                cur = conn.execute(
                    """
                    INSERT INTO sms_confirmations (
                        user_id, phone, code, is_confirmed, created_at, expires_at, confirmed_at
                    ) VALUES (?, ?, ?, ?, ?, ?, ?)
                    """,
                    (
                        sms.user_id,
                        sms.phone,
                        sms.code,
                        int(sms.is_confirmed),
                        sms.created_at.isoformat(),
                        sms.expires_at.isoformat(),
                        sms.confirmed_at.isoformat() if sms.confirmed_at else None,
                    ),
                )
                sms.id = cur.lastrowid
            else:
                conn.execute(
                    """
                    UPDATE sms_confirmations
                    SET user_id = ?, is_confirmed = ?, confirmed_at = ?
                    WHERE id = ?
                    """,
                    (
                        sms.user_id,
                        int(sms.is_confirmed),
                        sms.confirmed_at.isoformat() if sms.confirmed_at else None,
                        sms.id,
                    ),
                )
            self._commit(conn)
            return sms
        except Exception:
            self._rollback(conn)
            raise

    def get_latest_sms_for_phone(self, phone: str) -> Optional[SmsConfirmation]:
        row = self.get_connection().execute(
            "SELECT * FROM sms_confirmations WHERE phone = ? ORDER BY id DESC LIMIT 1",
            (phone,),
        ).fetchone()
        return self._row_to_sms(row) if row else None

    def save_session(self, session: Session) -> None:
        conn = self.get_connection()
        self._begin(conn)
        try:
            conn.execute(
                "INSERT OR REPLACE INTO sessions (token_hash, user_id, role, expires_at) VALUES (?, ?, ?, ?)",
                (session.token_hash, session.user_id, session.role.value, session.expires_at.isoformat()),
            )
            self._commit(conn)
        except Exception:
            self._rollback(conn)
            raise

    def get_session(self, token_hash: str) -> Optional[Session]:
        row = self.get_connection().execute(
            "SELECT * FROM sessions WHERE token_hash = ?",
            (token_hash,),
        ).fetchone()
        if not row:
            return None
        return Session(
            token_hash=row["token_hash"],
            user_id=row["user_id"],
            role=Role(row["role"]),
            expires_at=datetime.fromisoformat(row["expires_at"]),
        )

    def delete_session(self, token_hash: str) -> None:
        conn = self.get_connection()
        self._begin(conn)
        try:
            conn.execute("DELETE FROM sessions WHERE token_hash = ?", (token_hash,))
            self._commit(conn)
        except Exception:
            self._rollback(conn)
            raise

    def save_ndfl_payment(self, payment: NdflPayment) -> NdflPayment:
        conn = self.get_connection()
        self._begin(conn)
        try:
            if payment.id is None:
                cur = conn.execute(
                    """
                    INSERT INTO ndfl_payments (
                        applicant_id, amount, paid_months_count, external_tx_id,
                        receipt_number, receipt_file_url, receipt_content,
                        payment_status, payment_date, active_application_id
                    ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                    """,
                    (
                        payment.applicant_id,
                        payment.amount,
                        payment.paid_months_count,
                        payment.external_tx_id,
                        payment.receipt_number,
                        payment.receipt_file_url,
                        sqlite3.Binary(payment.receipt_content),
                        payment.payment_status.value,
                        payment.payment_date.isoformat() if payment.payment_date else None,
                        payment.active_application_id,
                    ),
                )
                payment.id = cur.lastrowid
            else:
                conn.execute(
                    """
                    UPDATE ndfl_payments
                    SET external_tx_id = ?, receipt_number = ?, receipt_file_url = ?,
                        receipt_content = ?, payment_status = ?, payment_date = ?, active_application_id = ?
                    WHERE id = ?
                    """,
                    (
                        payment.external_tx_id,
                        payment.receipt_number,
                        payment.receipt_file_url,
                        sqlite3.Binary(payment.receipt_content),
                        payment.payment_status.value,
                        payment.payment_date.isoformat() if payment.payment_date else None,
                        payment.active_application_id,
                        payment.id,
                    ),
                )
            self._commit(conn)
            return payment
        except Exception:
            self._rollback(conn)
            raise

    def find_payment_by_id(self, payment_id: int, include_receipt_content: bool = False) -> Optional[NdflPayment]:
        if include_receipt_content:
            row = self.get_connection().execute(
                "SELECT * FROM ndfl_payments WHERE id = ?",
                (payment_id,),
            ).fetchone()
        else:
            row = self.get_connection().execute(
                """
                SELECT id, applicant_id, amount, paid_months_count, external_tx_id,
                       receipt_number, receipt_file_url, payment_status, payment_date, active_application_id
                FROM ndfl_payments WHERE id = ?
                """,
                (payment_id,),
            ).fetchone()
        return self._row_to_payment(row, include_content=include_receipt_content) if row else None

    def find_payment_by_receipt_number(self, receipt_number: str) -> Optional[NdflPayment]:
        cleaned = receipt_number.strip()
        if not cleaned:
            return None
        row = self.get_connection().execute(
            """
            SELECT id, applicant_id, amount, paid_months_count, external_tx_id,
                   receipt_number, receipt_file_url, payment_status, payment_date, active_application_id
            FROM ndfl_payments WHERE receipt_number = ?
            """,
            (cleaned,),
        ).fetchone()
        return self._row_to_payment(row) if row else None

    def find_payment_by_external_tx_id(self, external_tx_id: str) -> Optional[NdflPayment]:
        cleaned = external_tx_id.strip()
        if not cleaned:
            return None
        row = self.get_connection().execute(
            """
            SELECT id, applicant_id, amount, paid_months_count, external_tx_id,
                   receipt_number, receipt_file_url, payment_status, payment_date, active_application_id
            FROM ndfl_payments WHERE external_tx_id = ?
            """,
            (cleaned,),
        ).fetchone()
        return self._row_to_payment(row) if row else None

    def find_usable_ndfl_payment(self, payment_id: int, applicant_id: int) -> Optional[NdflPayment]:
        payment = self.find_payment_by_id(payment_id)
        if payment and payment.is_available_for_application(applicant_id):
            return payment
        return None

    def get_payments_by_applicant_id(self, applicant_id: int) -> List[NdflPayment]:
        rows = self.get_connection().execute(
            """
            SELECT id, applicant_id, amount, paid_months_count, external_tx_id,
                   receipt_number, receipt_file_url, payment_status, payment_date, active_application_id
            FROM ndfl_payments WHERE applicant_id = ? ORDER BY id DESC
            """,
            (applicant_id,),
        ).fetchall()
        return [self._row_to_payment(r) for r in rows]

    def get_by_id(self, app_id: int) -> Optional[PatentApplication]:
        row = self.get_connection().execute(
            "SELECT * FROM patent_applications WHERE id = ?",
            (app_id,),
        ).fetchone()
        return self._row_to_application(row) if row else None

    def get_applications_by_applicant_id(self, applicant_id: int) -> List[PatentApplication]:
        rows = self.get_connection().execute(
            "SELECT * FROM patent_applications WHERE applicant_id = ? ORDER BY id DESC",
            (applicant_id,),
        ).fetchall()
        return [self._row_to_application(r) for r in rows]

    def get_pending_queue_by_division(self, division_id: int) -> List[PatentApplication]:
        rows = self.get_connection().execute(
            """
            SELECT * FROM patent_applications
            WHERE division_id = ?
            ORDER BY id DESC
            """,
            (division_id,),
        ).fetchall()
        return [self._row_to_application(r) for r in rows]

    def get_documents_by_app_id(self, app_id: int) -> List[ApplicationDocument]:
        rows = self.get_connection().execute(
            """
            SELECT id, application_id, revision_request_id, doc_type, file_name, file_url, is_verified, uploaded_at
            FROM application_documents
            WHERE application_id = ?
            ORDER BY id ASC
            """,
            (app_id,),
        ).fetchall()
        return [self._row_to_doc(r) for r in rows]

    def get_document_by_id(self, doc_id: int) -> Optional[ApplicationDocument]:
        row = self.get_connection().execute(
            "SELECT * FROM application_documents WHERE id = ?",
            (doc_id,),
        ).fetchone()
        return self._row_to_doc(row, include_content=True) if row else None

    def update_document_verification(self, doc: ApplicationDocument) -> bool:
        conn = self.get_connection()
        self._begin(conn)
        try:
            cur = conn.execute(
                "UPDATE application_documents SET is_verified = ? WHERE id = ?",
                (int(doc.is_verified), doc.id),
            )
            self._commit(conn)
            return cur.rowcount == 1
        except Exception:
            self._rollback(conn)
            raise

    def get_history_by_app_id(self, app_id: int) -> List[StatusHistory]:
        rows = self.get_connection().execute(
            "SELECT * FROM status_history WHERE application_id = ? ORDER BY id ASC",
            (app_id,),
        ).fetchall()
        return [self._row_to_history(r) for r in rows]

    def get_revision_requests_by_app_id(self, app_id: int) -> List[RevisionRequest]:
        rows = self.get_connection().execute(
            "SELECT * FROM revision_requests WHERE application_id = ? ORDER BY id DESC",
            (app_id,),
        ).fetchall()
        return [self._row_to_revision(r) for r in rows]

    def get_open_revision_request(self, app_id: int) -> Optional[RevisionRequest]:
        row = self.get_connection().execute(
            "SELECT * FROM revision_requests WHERE application_id = ? AND is_resolved = 0 ORDER BY id DESC LIMIT 1",
            (app_id,),
        ).fetchone()
        return self._row_to_revision(row) if row else None

    def save_bundle(self, bundle: ChangeBundle) -> SaveResult:
        conn = self.get_connection()
        app = bundle.application
        patent_id: Optional[int] = None
        self._begin(conn)
        try:
            if app.id is None:
                cur = conn.execute(
                    """
                    INSERT INTO patent_applications (
                        applicant_id, officer_id, ndfl_payment_id, division_id,
                        division_type, division_address, entry_date, stay_address,
                        passport_series, passport_number, submission_deadline,
                        current_status, is_overdue, decision_comment, submitted_at, updated_at
                    ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                    """,
                    (
                        app.applicant_id,
                        app.officer_id,
                        app.ndfl_payment_id,
                        app.division_id,
                        app.division_type,
                        app.division_address,
                        app.entry_date.isoformat(),
                        app.stay_address,
                        app.passport_series,
                        app.passport_number,
                        app.submission_deadline.isoformat(),
                        app.current_status.value,
                        int(app.is_overdue),
                        app.decision_comment,
                        app.submitted_at.isoformat(),
                        app.updated_at.isoformat(),
                    ),
                )
                app.id = cur.lastrowid
            else:
                where_parts = ["id = ?"]
                params: list = [
                    app.officer_id,
                    app.division_id,
                    app.division_type,
                    app.division_address,
                    app.entry_date.isoformat(),
                    app.stay_address,
                    app.passport_series,
                    app.passport_number,
                    app.submission_deadline.isoformat(),
                    app.current_status.value,
                    int(app.is_overdue),
                    app.decision_comment,
                    app.updated_at.isoformat(),
                    app.id,
                ]
                if bundle.expected_status is not None:
                    where_parts.append("current_status = ?")
                    params.append(bundle.expected_status.value)
                if bundle.expected_officer_id is not None:
                    where_parts.append("officer_id = ?")
                    params.append(bundle.expected_officer_id)
                where_sql = " AND ".join(where_parts)
                cur = conn.execute(
                    f"""
                    UPDATE patent_applications
                    SET officer_id = ?, division_id = ?, division_type = ?, division_address = ?,
                        entry_date = ?, stay_address = ?, passport_series = ?, passport_number = ?,
                        submission_deadline = ?, current_status = ?, is_overdue = ?,
                        decision_comment = ?, updated_at = ?
                    WHERE {where_sql}
                    """,
                    tuple(params),
                )
                if cur.rowcount != 1:
                    raise ValueError("Конфликт обновления: статус или назначение заявления уже изменились.")

            if bundle.updated_payment is not None:
                payment = bundle.updated_payment
                if app.current_status == ApplicationStatus.SUBMITTED and payment.active_application_id is None:
                    payment.bind_to_application(app.id)
                    cur = conn.execute(
                        """
                        UPDATE ndfl_payments
                        SET active_application_id = ?
                        WHERE id = ? AND payment_status = 'CONFIRMED' AND active_application_id IS NULL
                        """,
                        (payment.active_application_id, payment.id),
                    )
                    if cur.rowcount != 1:
                        raise ValueError("Платеж НДФЛ уже используется другим активным заявлением.")
                else:
                    conn.execute(
                        "UPDATE ndfl_payments SET active_application_id = ? WHERE id = ?",
                        (payment.active_application_id, payment.id),
                    )

            if bundle.revision_request is not None:
                rev = bundle.revision_request
                rev.application_id = app.id
                if rev.id is None:
                    cur = conn.execute(
                        """
                        INSERT INTO revision_requests (
                            application_id, officer_id, required_changes, is_resolved, requested_at, resolved_at
                        ) VALUES (?, ?, ?, ?, ?, ?)
                        """,
                        (
                            rev.application_id,
                            rev.officer_id,
                            rev.required_changes,
                            int(rev.is_resolved),
                            rev.requested_at.isoformat(),
                            rev.resolved_at.isoformat() if rev.resolved_at else None,
                        ),
                    )
                    rev.id = cur.lastrowid
                else:
                    cur = conn.execute(
                        """
                        UPDATE revision_requests
                        SET is_resolved = ?, resolved_at = ?
                        WHERE id = ? AND application_id = ? AND is_resolved = 0
                        """,
                        (
                            int(rev.is_resolved),
                            rev.resolved_at.isoformat() if rev.resolved_at else None,
                            rev.id,
                            app.id,
                        ),
                    )
                    if cur.rowcount != 1:
                        raise ValueError("Запрос на доработку уже закрыт или не принадлежит заявлению.")

            for doc in bundle.documents:
                doc.application_id = app.id
                cur = conn.execute(
                    """
                    INSERT INTO application_documents (
                        application_id, revision_request_id, doc_type, file_name,
                        file_url, file_content, is_verified, uploaded_at
                    ) VALUES (?, ?, ?, ?, ?, ?, ?, ?)
                    """,
                    (
                        doc.application_id,
                        doc.revision_request_id,
                        doc.doc_type.value,
                        doc.file_name,
                        doc.file_url,
                        sqlite3.Binary(doc.file_content),
                        int(doc.is_verified),
                        doc.uploaded_at.isoformat(),
                    ),
                )
                doc.id = cur.lastrowid
                doc.file_url = f"/api/documents/{doc.id}"
                conn.execute(
                    "UPDATE application_documents SET file_url = ? WHERE id = ?",
                    (doc.file_url, doc.id),
                )

            if bundle.history_record is not None:
                h = bundle.history_record
                h.application_id = app.id
                cur = conn.execute(
                    """
                    INSERT INTO status_history (
                        application_id, initiator_id, previous_status, new_status, comment, changed_at
                    ) VALUES (?, ?, ?, ?, ?, ?)
                    """,
                    (
                        h.application_id,
                        h.initiator_id,
                        h.previous_status.value if h.previous_status else None,
                        h.new_status.value,
                        h.comment,
                        h.changed_at.isoformat(),
                    ),
                )
                h.id = cur.lastrowid

            if bundle.generated_patent is not None:
                p = bundle.generated_patent
                p.application_id = app.id
                cur = conn.execute(
                    """
                    INSERT INTO patents (
                        application_id, applicant_id, issued_officer_id, series, number,
                        full_name, birth_date, citizenship, passport_data, territory,
                        issue_date, pickup_deadline, picked_up_at, is_verified_by_applicant, is_data_correct
                    ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                    """,
                    (
                        p.application_id,
                        p.applicant_id,
                        p.issued_officer_id,
                        p.series,
                        p.number,
                        p.full_name,
                        p.birth_date.isoformat(),
                        p.citizenship,
                        p.passport_data,
                        p.territory,
                        p.issue_date.isoformat(),
                        p.pickup_deadline.isoformat(),
                        p.picked_up_at.isoformat() if p.picked_up_at else None,
                        int(p.is_verified_by_applicant),
                        int(p.is_data_correct),
                    ),
                )
                p.id = cur.lastrowid
                patent_id = p.id

            self._commit(conn)
            return SaveResult(is_success=True, application_id=app.id, patent_id=patent_id)
        except Exception as exc:
            self._rollback(conn)
            return SaveResult(is_success=False, error_message=str(exc))

    def get_patent_by_id(self, patent_id: int) -> Optional[Patent]:
        row = self.get_connection().execute("SELECT * FROM patents WHERE id = ?", (patent_id,)).fetchone()
        return self._row_to_patent(row) if row else None

    def get_patent_by_application_id(self, app_id: int) -> Optional[Patent]:
        row = self.get_connection().execute(
            "SELECT * FROM patents WHERE application_id = ?",
            (app_id,),
        ).fetchone()
        return self._row_to_patent(row) if row else None

    def get_patents_by_applicant_id(self, applicant_id: int) -> List[Patent]:
        rows = self.get_connection().execute(
            "SELECT * FROM patents WHERE applicant_id = ? ORDER BY id DESC",
            (applicant_id,),
        ).fetchall()
        return [self._row_to_patent(r) for r in rows]

    def record_patent_pickup_atomically(self, patent: Patent, history: StatusHistory) -> SaveResult:
        conn = self.get_connection()
        self._begin(conn)
        try:
            cur = conn.execute(
                """
                UPDATE patents
                SET issued_officer_id = ?, picked_up_at = ?, is_verified_by_applicant = ?, is_data_correct = ?
                WHERE id = ? AND picked_up_at IS NULL
                """,
                (
                    patent.issued_officer_id,
                    patent.picked_up_at.isoformat() if patent.picked_up_at else None,
                    int(patent.is_verified_by_applicant),
                    int(patent.is_data_correct),
                    patent.id,
                ),
            )
            if cur.rowcount != 1:
                raise ValueError("Патент уже был выдан ранее.")
            conn.execute(
                """
                INSERT INTO status_history (
                    application_id, initiator_id, previous_status, new_status, comment, changed_at
                ) VALUES (?, ?, ?, ?, ?, ?)
                """,
                (
                    history.application_id,
                    history.initiator_id,
                    history.previous_status.value if history.previous_status else None,
                    history.new_status.value,
                    history.comment,
                    history.changed_at.isoformat(),
                ),
            )
            self._commit(conn)
            return SaveResult(is_success=True, application_id=history.application_id, patent_id=patent.id)
        except Exception as exc:
            self._rollback(conn)
            return SaveResult(is_success=False, error_message=str(exc))

    def save_typo_request(self, request: TypoCorrectionRequest) -> TypoCorrectionRequest:
        conn = self.get_connection()
        self._begin(conn)
        try:
            if request.id is None:
                cur = conn.execute(
                    """
                    INSERT INTO typo_correction_requests (
                        patent_id, applicant_id, officer_id, field_name, current_value,
                        expected_value, typo_description, status, officer_response, created_at, resolved_at
                    ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                    """,
                    (
                        request.patent_id,
                        request.applicant_id,
                        request.officer_id,
                        request.field_name,
                        request.current_value,
                        request.expected_value,
                        request.typo_description,
                        request.status.value,
                        request.officer_response,
                        request.created_at.isoformat(),
                        request.resolved_at.isoformat() if request.resolved_at else None,
                    ),
                )
                request.id = cur.lastrowid
            else:
                conn.execute(
                    """
                    UPDATE typo_correction_requests
                    SET officer_id = ?, status = ?, officer_response = ?, resolved_at = ?
                    WHERE id = ?
                    """,
                    (
                        request.officer_id,
                        request.status.value,
                        request.officer_response,
                        request.resolved_at.isoformat() if request.resolved_at else None,
                        request.id,
                    ),
                )
            self._commit(conn)
            return request
        except Exception:
            self._rollback(conn)
            raise

    def resolve_typo_atomically(self, patent: Optional[Patent], typo: TypoCorrectionRequest) -> SaveResult:
        conn = self.get_connection()
        self._begin(conn)
        try:
            if patent is not None:
                conn.execute(
                    """
                    UPDATE patents
                    SET full_name = ?, birth_date = ?, citizenship = ?, passport_data = ?, territory = ?
                    WHERE id = ?
                    """,
                    (
                        patent.full_name,
                        patent.birth_date.isoformat(),
                        patent.citizenship,
                        patent.passport_data,
                        patent.territory,
                        patent.id,
                    ),
                )
            cur = conn.execute(
                """
                UPDATE typo_correction_requests
                SET officer_id = ?, status = ?, officer_response = ?, resolved_at = ?
                WHERE id = ? AND status = ?
                """,
                (
                    typo.officer_id,
                    typo.status.value,
                    typo.officer_response,
                    typo.resolved_at.isoformat() if typo.resolved_at else None,
                    typo.id,
                    TypoRequestStatus.NEW.value,
                ),
            )
            if cur.rowcount != 1:
                raise ValueError("Обращение об опечатке уже рассмотрено.")
            self._commit(conn)
            return SaveResult(is_success=True, patent_id=typo.patent_id)
        except Exception as exc:
            self._rollback(conn)
            return SaveResult(is_success=False, error_message=str(exc))

    def get_typo_by_id(self, typo_id: int) -> Optional[TypoCorrectionRequest]:
        row = self.get_connection().execute(
            "SELECT * FROM typo_correction_requests WHERE id = ?",
            (typo_id,),
        ).fetchone()
        return self._row_to_typo(row) if row else None

    def get_typos_by_patent_id(self, patent_id: int) -> List[TypoCorrectionRequest]:
        rows = self.get_connection().execute(
            "SELECT * FROM typo_correction_requests WHERE patent_id = ? ORDER BY id DESC",
            (patent_id,),
        ).fetchall()
        return [self._row_to_typo(r) for r in rows]

    def get_open_typos_by_division(self, division_id: int) -> List[TypoCorrectionRequest]:
        rows = self.get_connection().execute(
            """
            SELECT t.* FROM typo_correction_requests t
            JOIN patents p ON t.patent_id = p.id
            JOIN patent_applications a ON p.application_id = a.id
            WHERE a.division_id = ? AND t.status = ?
            ORDER BY t.id DESC
            """,
            (division_id, TypoRequestStatus.NEW.value),
        ).fetchall()
        return [self._row_to_typo(r) for r in rows]

    @staticmethod
    def _row_to_division(r: sqlite3.Row) -> Division:
        keys = set(r.keys())
        return Division(
            id=r["id"],
            division_type=r["division_type"],
            name=r["name"],
            address=r["address"],
            serviced_territory=r["serviced_territory"],
            serviced_cities=r["serviced_cities"] if "serviced_cities" in keys else "",
            serviced_districts=r["serviced_districts"] if "serviced_districts" in keys else "",
            patent_series=r["patent_series"] if "patent_series" in keys else "72",
            patent_territory=r["patent_territory"] if "patent_territory" in keys else "",
        )

    @staticmethod
    def _row_to_user(r: sqlite3.Row) -> User:
        return User(
            id=r["id"],
            phone=r["phone"],
            role=Role(r["role"]),
            division_id=r["division_id"],
            full_name=r["full_name"],
            birth_date=date.fromisoformat(r["birth_date"]),
            citizenship=r["citizenship"],
            passport_series=r["passport_series"],
            passport_number=r["passport_number"],
            is_hqs=bool(r["is_hqs"]),
            is_hqs_family=bool(r["is_hqs_family"]),
            is_resettlement=bool(r["is_resettlement"]),
            is_resettlement_family=bool(r["is_resettlement_family"]),
            entry_date=date.fromisoformat(r["entry_date"]),
            stay_address=r["stay_address"],
            registered_at=datetime.fromisoformat(r["registered_at"]),
        )

    @staticmethod
    def _row_to_sms(r: sqlite3.Row) -> SmsConfirmation:
        return SmsConfirmation(
            id=r["id"],
            user_id=r["user_id"],
            phone=r["phone"],
            code=r["code"],
            is_confirmed=bool(r["is_confirmed"]),
            created_at=datetime.fromisoformat(r["created_at"]),
            expires_at=datetime.fromisoformat(r["expires_at"]),
            confirmed_at=datetime.fromisoformat(r["confirmed_at"]) if r["confirmed_at"] else None,
        )

    @staticmethod
    def _row_to_payment(r: sqlite3.Row, include_content: bool = False) -> NdflPayment:
        return NdflPayment(
            id=r["id"],
            applicant_id=r["applicant_id"],
            amount=float(r["amount"]),
            paid_months_count=r["paid_months_count"],
            external_tx_id=r["external_tx_id"],
            receipt_number=r["receipt_number"],
            receipt_file_url=r["receipt_file_url"],
            payment_status=PaymentStatus(r["payment_status"]),
            payment_date=datetime.fromisoformat(r["payment_date"]) if r["payment_date"] else None,
            active_application_id=r["active_application_id"],
            receipt_content=bytes(r["receipt_content"]) if include_content else b"",
        )

    @staticmethod
    def _row_to_application(r: sqlite3.Row) -> PatentApplication:
        return PatentApplication(
            id=r["id"],
            applicant_id=r["applicant_id"],
            officer_id=r["officer_id"],
            ndfl_payment_id=r["ndfl_payment_id"],
            division_id=r["division_id"],
            division_type=r["division_type"],
            division_address=r["division_address"],
            entry_date=date.fromisoformat(r["entry_date"]),
            stay_address=r["stay_address"],
            passport_series=r["passport_series"],
            passport_number=r["passport_number"],
            submission_deadline=date.fromisoformat(r["submission_deadline"]),
            current_status=ApplicationStatus(r["current_status"]),
            is_overdue=bool(r["is_overdue"]),
            decision_comment=r["decision_comment"],
            submitted_at=datetime.fromisoformat(r["submitted_at"]),
            updated_at=datetime.fromisoformat(r["updated_at"]),
        )

    @staticmethod
    def _row_to_doc(r: sqlite3.Row, include_content: bool = False) -> ApplicationDocument:
        return ApplicationDocument(
            id=r["id"],
            application_id=r["application_id"],
            revision_request_id=r["revision_request_id"],
            doc_type=DocumentType(r["doc_type"]),
            file_name=r["file_name"],
            file_url=r["file_url"],
            is_verified=bool(r["is_verified"]),
            uploaded_at=datetime.fromisoformat(r["uploaded_at"]),
            file_content=bytes(r["file_content"]) if include_content else b"",
        )

    @staticmethod
    def _row_to_history(r: sqlite3.Row) -> StatusHistory:
        return StatusHistory(
            id=r["id"],
            application_id=r["application_id"],
            initiator_id=r["initiator_id"],
            previous_status=ApplicationStatus(r["previous_status"]) if r["previous_status"] else None,
            new_status=ApplicationStatus(r["new_status"]),
            comment=r["comment"],
            changed_at=datetime.fromisoformat(r["changed_at"]),
        )

    @staticmethod
    def _row_to_revision(r: sqlite3.Row) -> RevisionRequest:
        return RevisionRequest(
            id=r["id"],
            application_id=r["application_id"],
            officer_id=r["officer_id"],
            required_changes=r["required_changes"],
            is_resolved=bool(r["is_resolved"]),
            requested_at=datetime.fromisoformat(r["requested_at"]),
            resolved_at=datetime.fromisoformat(r["resolved_at"]) if r["resolved_at"] else None,
        )

    @staticmethod
    def _row_to_patent(r: sqlite3.Row) -> Patent:
        return Patent(
            id=r["id"],
            application_id=r["application_id"],
            applicant_id=r["applicant_id"],
            issued_officer_id=r["issued_officer_id"],
            series=r["series"],
            number=r["number"],
            full_name=r["full_name"],
            birth_date=date.fromisoformat(r["birth_date"]),
            citizenship=r["citizenship"],
            passport_data=r["passport_data"],
            territory=r["territory"],
            issue_date=date.fromisoformat(r["issue_date"]),
            pickup_deadline=date.fromisoformat(r["pickup_deadline"]),
            picked_up_at=datetime.fromisoformat(r["picked_up_at"]) if r["picked_up_at"] else None,
            is_verified_by_applicant=bool(r["is_verified_by_applicant"]),
            is_data_correct=bool(r["is_data_correct"]),
        )

    @staticmethod
    def _row_to_typo(r: sqlite3.Row) -> TypoCorrectionRequest:
        return TypoCorrectionRequest(
            id=r["id"],
            patent_id=r["patent_id"],
            applicant_id=r["applicant_id"],
            officer_id=r["officer_id"],
            field_name=r["field_name"],
            current_value=r["current_value"],
            expected_value=r["expected_value"],
            typo_description=r["typo_description"],
            status=TypoRequestStatus(r["status"]),
            officer_response=r["officer_response"],
            created_at=datetime.fromisoformat(r["created_at"]),
            resolved_at=datetime.fromisoformat(r["resolved_at"]) if r["resolved_at"] else None,
        )
