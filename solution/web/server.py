from __future__ import annotations

import base64
import json
import mimetypes
import re
from dataclasses import asdict, is_dataclass
from datetime import date, datetime
from email.parser import BytesParser
from email.policy import default as email_default_policy
from enum import Enum
from http import HTTPStatus
from http.cookies import SimpleCookie
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any, Dict, List, Optional, Tuple
from urllib.parse import parse_qs, quote, urlparse

from solution.application.controllers import AuthController, OfficerController, PatentController
from solution.application.services import (
    AuthService,
    PatentApplicationService,
    PatentOfficerService,
    RegisterProfileCommand,
)
from solution.domain.entities import (
    InitiateNdflPaymentCommand,
    NewDocument,
    ReportTypoCommand,
    SubmitApplicationCommand,
    SubmitRevisionCommand,
)
from solution.domain.enums import ApplicationStatus, DocumentType, PaymentStatus, Role
from solution.infrastructure.migrations import run_migrations
from solution.infrastructure.repository import PatentRepository, PaymentGatewayClient
from solution.web.forms import PatentApplicationForm
from solution.web.templates import esc, render_page, render_template

STATIC_DIR = Path(__file__).resolve().parent / "static"

STATUS_LABELS = {
    "SUBMITTED": "Подано",
    "UNDER_REVIEW": "На проверке",
    "NEEDS_REVISION": "Требуется доработка",
    "APPROVED": "Одобрено",
    "REJECTED": "Отказано",
}

DOC_LABELS = {
    DocumentType.PASSPORT_TRANSLATION.value: "Нотариальный перевод паспорта",
    DocumentType.MIGRATION_CARD.value: "Миграционная карта",
    DocumentType.MEDICAL_CERTIFICATE.value: "Медицинская справка",
    DocumentType.LANGUAGE_CERTIFICATE.value: "Сертификат о знании русского языка",
    DocumentType.NDFL_RECEIPT.value: "Квитанция об уплате аванса НДФЛ",
}


def _to_jsonable(value: Any) -> Any:
    if isinstance(value, Enum):
        return value.value
    if isinstance(value, (date, datetime)):
        return value.isoformat()
    if is_dataclass(value):
        return {
            k: _to_jsonable(v)
            for k, v in asdict(value).items()
            if k not in ("file_content", "receipt_content")
        }
    if isinstance(value, bytes):
        return len(value)
    if isinstance(value, dict):
        return {k: _to_jsonable(v) for k, v in value.items()}
    if isinstance(value, list):
        return [_to_jsonable(v) for v in value]
    return value


def _status_from_error_code(error_code: str) -> int:
    mapping = {
        "UNAUTHORIZED": HTTPStatus.UNAUTHORIZED,
        "FORBIDDEN": HTTPStatus.FORBIDDEN,
        "NOT_FOUND": HTTPStatus.NOT_FOUND,
        "CONFLICT": HTTPStatus.CONFLICT,
        "VALIDATION": HTTPStatus.BAD_REQUEST,
        "INTERNAL": HTTPStatus.INTERNAL_SERVER_ERROR,
    }
    return int(mapping.get(error_code, HTTPStatus.BAD_REQUEST))


def _parse_multipart(content_type: str, body: bytes) -> Tuple[Dict[str, List[str]], Dict[str, List[Tuple[str, bytes]]]]:
    fields: Dict[str, List[str]] = {}
    files: Dict[str, List[Tuple[str, bytes]]] = {}
    raw = f"Content-Type: {content_type}\r\nMIME-Version: 1.0\r\n\r\n".encode("utf-8") + body
    msg = BytesParser(policy=email_default_policy).parsebytes(raw)
    if not msg.is_multipart():
        return fields, files
    for part in msg.iter_parts():
        name = part.get_param("name", header="Content-Disposition")
        if not name:
            continue
        filename = part.get_filename()
        payload = part.get_payload(decode=True) or b""
        if filename is not None:
            files.setdefault(name, []).append((filename, payload))
        else:
            charset = part.get_content_charset() or "utf-8"
            fields.setdefault(name, []).append(payload.decode(charset, errors="replace"))
    return fields, files


def _field_val(fields: Dict[str, List[str]], key: str, default: str = "") -> str:
    values = fields.get(key)
    if not values:
        return default
    return values[0]


def _flash_box(kind: str, message: str) -> str:
    if not message:
        return ""
    css = {"ok": "alert-success", "err": "alert-error", "warn": "alert-warn"}.get(kind, "alert-info")
    return f'<div class="alert {css}">{esc(message)}</div>'


class PatentAppContext:
    def __init__(self, db_path: str | Path):
        self.repo = PatentRepository(db_path)
        self.gateway = PaymentGatewayClient(self.repo)
        self.auth_service = AuthService(self.repo)
        self.app_service = PatentApplicationService(self.repo, self.gateway)
        self.officer_service = PatentOfficerService(self.repo)
        self.auth_controller = AuthController(self.auth_service)
        self.patent_controller = PatentController(self.auth_service, self.app_service, self.repo)
        self.officer_controller = OfficerController(self.auth_service, self.officer_service, self.repo)
        self.application_form = PatentApplicationForm(self.patent_controller)


def create_handler_class(ctx: PatentAppContext):
    class RequestHandler(BaseHTTPRequestHandler):
        def log_message(self, format: str, *args: Any) -> None:
            return

        def _send_html(self, status: int, html_text: str, cookies: Optional[List[str]] = None) -> None:
            body = html_text.encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", "text/html; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            if cookies:
                for c in cookies:
                    self.send_header("Set-Cookie", c)
            self.end_headers()
            self.wfile.write(body)

        def _redirect(self, location: str, cookies: Optional[List[str]] = None) -> None:
            self.send_response(HTTPStatus.SEE_OTHER)
            self.send_header("Location", location)
            if cookies:
                for c in cookies:
                    self.send_header("Set-Cookie", c)
            self.end_headers()

        def _send_json(self, status: int, payload: Any) -> None:
            body = json.dumps(_to_jsonable(payload), ensure_ascii=False).encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def _read_body(self) -> bytes:
            length = int(self.headers.get("Content-Length", "0"))
            return self.rfile.read(length) if length > 0 else b""

        def _read_form(self) -> Tuple[Dict[str, List[str]], Dict[str, List[Tuple[str, bytes]]]]:
            content_type = self.headers.get("Content-Type", "")
            body = self._read_body()
            if "multipart/form-data" in content_type:
                return _parse_multipart(content_type, body)
            parsed = parse_qs(body.decode("utf-8"), keep_blank_values=True)
            return parsed, {}

        def _read_json_body(self) -> dict:
            raw = self._read_body()
            return json.loads(raw.decode("utf-8")) if raw else {}

        def _get_token(self, query: str = "") -> str:
            auth_header = self.headers.get("Authorization", "")
            if auth_header.startswith("Bearer "):
                return auth_header[7:].strip()
            if auth_header.strip():
                return auth_header.strip()
            cookie_header = self.headers.get("Cookie", "")
            if cookie_header:
                cookie = SimpleCookie()
                cookie.load(cookie_header)
                if "session_token" in cookie:
                    return cookie["session_token"].value.strip()
            if query:
                params = parse_qs(query)
                if "token" in params and params["token"]:
                    return params["token"][0].strip()
            return ""

        def _nav_for_user(self, role: Optional[Role]) -> str:
            if role == Role.APPLICANT:
                return (
                    '<a href="/applicant">Кабинет</a>'
                    '<a href="/payments/new">Оплата НДФЛ</a>'
                    '<a href="/applications/new">Подать заявление</a>'
                    '<form method="post" action="/logout"><button type="submit">Выйти</button></form>'
                )
            if role == Role.OFFICER:
                return (
                    '<a href="/officer">Очередь подразделения</a>'
                    '<form method="post" action="/logout"><button type="submit">Выйти</button></form>'
                )
            return '<a href="/login">Вход</a><a href="/register">Регистрация</a>'

        def _render_applicant_dashboard(self, token: str, user_id: int, flash: str = "") -> None:
            user = ctx.repo.find_applicant_by_id(user_id)
            if user is None:
                self._redirect("/login")
                return
            access = ctx.patent_controller.get_access_check(token)
            payments = ctx.patent_controller.get_applicant_payments(token)
            apps = ctx.patent_controller.get_applicant_applications(token)
            patents = ctx.patent_controller.get_applicant_patents(token)

            overdue_badge = '<span class="badge badge-overdue">Просрочено</span>' if access.is_overdue else ""
            if access.is_applicable:
                elig_banner = '<div class="alert alert-success">Услуга оформления патента доступна для вашего профиля.</div>'
            else:
                elig_banner = f'<div class="alert alert-error">{esc(access.refusal_reason)}</div>'

            if not payments:
                payments_block = '<p class="muted">Платежей пока нет. Сначала внесите авансовый платеж НДФЛ (п. 6.1).</p>'
            else:
                rows = []
                for p in payments:
                    status_cls = p.payment_status.value.lower()
                    receipt_cell = (
                        f'<a href="{esc(p.receipt_file_url)}">Скачать квитанцию</a> ({esc(p.receipt_number)})'
                        if p.payment_status == PaymentStatus.CONFIRMED and p.receipt_file_url
                        else ""
                    )
                    if p.payment_status == PaymentStatus.PENDING:
                        actions_cell = (
                            f'<a class="btn btn-secondary btn-sm" href="/bank/pay/{esc(p.external_tx_id)}">Оплатить в банке</a> '
                            f'<form style="display:inline" method="post" action="/payments/{p.id}/confirm">'
                            f'<button class="btn btn-primary btn-sm" type="submit">Проверить оплату</button></form>'
                        )
                    elif p.active_application_id is not None:
                        actions_cell = f'Привязан к заявлению #{p.active_application_id}'
                    elif p.payment_status == PaymentStatus.CONFIRMED:
                        actions_cell = '<span class="badge badge-confirmed">Свободен</span>'
                    else:
                        actions_cell = '<span class="badge badge-failed">Отклонен</span>'
                    rows.append(
                        f"<tr><td>#{p.id}</td><td>{p.amount:.2f} руб. ({p.paid_months_count} мес.)</td>"
                        f'<td><span class="badge badge-{status_cls}">{esc(p.payment_status.value)}</span></td>'
                        f"<td>{receipt_cell}</td><td>{actions_cell}</td></tr>"
                    )
                payments_block = (
                    '<div class="table-wrap"><table><thead><tr>'
                    "<th>ID</th><th>Сумма</th><th>Статус</th><th>Квитанция</th><th>Использование</th>"
                    "</tr></thead><tbody>" + "".join(rows) + "</tbody></table></div>"
                )

            if not apps:
                apps_block = '<p class="muted">Поданных заявлений пока нет.</p>'
            else:
                parts = []
                for item in apps:
                    app = item["application"]
                    st = app.current_status.value
                    st_label = STATUS_LABELS.get(st, st)
                    rev_btn = ""
                    if app.current_status == ApplicationStatus.NEEDS_REVISION:
                        rev_btn = f' <a class="btn btn-warn btn-sm" href="/applications/{app.id}/revision">Выполнить доработку</a>'
                    docs_html = "".join(
                        f'<li><a href="{esc(d.file_url)}">{esc(DOC_LABELS.get(d.doc_type.value, d.doc_type.value))}: {esc(d.file_name)}</a>'
                        + (' <span class="badge badge-verified">Проверен</span>' if d.is_verified else "")
                        + "</li>"
                        for d in item["documents"]
                    )
                    hist_html = "".join(
                        f'<li><div class="timeline-date">{esc(h.changed_at.strftime("%Y-%m-%d %H:%M"))}</div>'
                        f'<strong>{esc(STATUS_LABELS.get(h.new_status.value, h.new_status.value))}</strong>: {esc(h.comment)}</li>'
                        for h in item["history"]
                    )
                    overdue_str = ' <span class="badge badge-overdue">Просрочка</span>' if app.is_overdue else ""
                    parts.append(
                        f'<div class="card" style="box-shadow:none;">'
                        f'<h3>Заявление #{app.id} <span class="badge badge-{st.lower()}">{esc(st_label)}</span>{overdue_str}{rev_btn}</h3>'
                        f'<p class="muted">Подразделение: {esc(app.division_address)} | Адрес: {esc(app.stay_address)} | Срок: {esc(app.submission_deadline)}</p>'
                        f'<h4>Документы</h4><ul>{docs_html}</ul>'
                        f'<h4>История статусов</h4><ul class="timeline">{hist_html}</ul>'
                        f"</div>"
                    )
                apps_block = "".join(parts)

            if not patents:
                patents_block = '<p class="muted">Выданных патентов пока нет.</p>'
            else:
                p_parts = []
                for p in patents:
                    details = ctx.patent_controller.get_patent_details(token, p.id)
                    picked = (
                        f'Выдан {p.picked_up_at.strftime("%Y-%m-%d %H:%M")}'
                        if p.picked_up_at
                        else f'Ожидает очной выдачи (до {p.pickup_deadline})'
                    )
                    typos_html = "".join(
                        f'<li>{esc(t.field_name)}: {esc(t.current_value)} -&gt; {esc(t.expected_value)} '
                        f'<span class="badge badge-{t.status.value.lower()}">{esc(t.status.value)}</span> '
                        f'{esc(t.officer_response)}</li>'
                        for t in details.typo_requests
                    )
                    typo_section = f"<h4>Обращения об опечатках</h4><ul>{typos_html}</ul>" if typos_html else ""
                    p_parts.append(
                        f'<div class="card" style="box-shadow:none;">'
                        f'<h3>Патент {esc(p.series)} {esc(p.number)}</h3>'
                        f'<div class="kv-grid">'
                        f'<div class="kv-box"><div class="kv-label">ФИО</div><div class="kv-value">{esc(p.full_name)}</div></div>'
                        f'<div class="kv-box"><div class="kv-label">Дата рождения</div><div class="kv-value">{esc(p.birth_date)}</div></div>'
                        f'<div class="kv-box"><div class="kv-label">Гражданство</div><div class="kv-value">{esc(p.citizenship)}</div></div>'
                        f'<div class="kv-box"><div class="kv-label">Паспорт</div><div class="kv-value">{esc(p.passport_data)}</div></div>'
                        f'<div class="kv-box"><div class="kv-label">Территория</div><div class="kv-value">{esc(p.territory)}</div></div>'
                        f'<div class="kv-box"><div class="kv-label">Выдача</div><div class="kv-value">{esc(picked)}</div></div>'
                        f"</div>"
                        f'<div class="actions"><a class="btn btn-secondary btn-sm" href="/patents/{p.id}/typos">Сообщить об опечатке</a></div>'
                        f"{typo_section}</div>"
                    )
                patents_block = "".join(p_parts)

            body = render_template(
                "applicant_dashboard.html",
                {
                    "FULL_NAME": esc(user.full_name),
                    "CITIZENSHIP": esc(user.citizenship),
                    "ENTRY_DATE": esc(user.entry_date),
                    "DUE_DATE": esc(access.due_date),
                    "OVERDUE_BADGE": overdue_badge,
                    "ELIGIBILITY_BANNER": elig_banner,
                    "PAYMENTS_BLOCK": payments_block,
                    "APPLICATIONS_BLOCK": apps_block,
                    "PATENTS_BLOCK": patents_block,
                },
            )
            self._send_html(
                HTTPStatus.OK,
                render_page("Кабинет заявителя", body, self._nav_for_user(Role.APPLICANT), flash),
            )

        def _render_application_form(self, token: str, user_id: int, flash: str = "") -> None:
            user = ctx.repo.find_applicant_by_id(user_id)
            if user is None:
                self._redirect("/login")
                return
            access = ctx.patent_controller.get_access_check(token)
            overdue_badge = '<span class="badge badge-overdue">Просрочено</span>' if access.is_overdue else ""
            if not access.is_applicable:
                precheck = f'<div class="alert alert-error">{esc(access.refusal_reason)}</div>'
                form_block = '<a class="btn btn-secondary" href="/applicant">Назад в кабинет</a>'
            elif not access.has_usable_payment:
                precheck = '<div class="alert alert-warn">Для подачи заявления требуется свободный подтвержденный авансовый платеж НДФЛ (п. 6.1).</div>'
                form_block = (
                    '<div class="actions">'
                    '<a class="btn btn-primary" href="/payments/new">Оплатить аванс НДФЛ</a>'
                    '<a class="btn btn-secondary" href="/applicant">Назад в кабинет</a>'
                    "</div>"
                )
            else:
                precheck = '<div class="alert alert-success">Проверка пройдена: услуга применима и подтвержденный платеж найден.</div>'
                payments = [p for p in ctx.patent_controller.get_applicant_payments(token) if p.is_available_for_application(user_id)]
                pay_opts = "".join(
                    f'<option value="{p.id}">#{p.id} от {esc(p.receipt_number)} ({p.amount:.2f} руб., {p.paid_months_count} мес.)</option>'
                    for p in payments
                )
                divisions = ctx.patent_controller.list_divisions_by_stay_address(token, user.stay_address)
                all_divisions = divisions or ctx.patent_controller.list_divisions()
                div_opts = "".join(
                    f'<option value="{d.id}">{esc(d.name)} ({esc(d.address)}) [территория: {esc(d.serviced_territory)}]</option>'
                    for d in all_divisions
                )
                doc_inputs = "".join(
                    f'<div class="field">'
                    f'<label for="doc_{esc(dt.value)}">{esc(label)}</label>'
                    f'<input id="doc_{esc(dt.value)}" type="file" name="doc_{esc(dt.value)}" required>'
                    f"</div>"
                    for dt, label in access.required_documents
                )
                form_block = (
                    '<form method="post" action="/applications/new" enctype="multipart/form-data">'
                    '<div class="form-grid">'
                    f'<div class="field form-full"><label for="payment_id">Авансовый платеж НДФЛ</label><select id="payment_id" name="payment_id" required>{pay_opts}</select></div>'
                    f'<div class="field form-full"><label for="division_id">Подразделение МВД / ПВС (подобранные по адресу)</label><select id="division_id" name="division_id" required>{div_opts}</select></div>'
                    f'<div class="field"><label for="entry_date">Дата въезда</label><input id="entry_date" name="entry_date" type="date" value="{esc(user.entry_date)}" readonly required></div>'
                    f'<div class="field"><label for="stay_address">Адрес пребывания в РФ</label><input id="stay_address" name="stay_address" type="text" value="{esc(user.stay_address)}" required></div>'
                    f'<div class="field"><label for="passport_series">Серия паспорта</label><input id="passport_series" name="passport_series" type="text" value="{esc(user.passport_series)}" required></div>'
                    f'<div class="field"><label for="passport_number">Номер паспорта</label><input id="passport_number" name="passport_number" type="text" value="{esc(user.passport_number)}" required></div>'
                    f"{doc_inputs}"
                    "</div>"
                    '<div class="actions">'
                    '<button class="btn btn-primary" type="submit">Подать заявление</button>'
                    '<a class="btn btn-secondary" href="/applicant">Назад</a>'
                    "</div></form>"
                )
            body = render_template(
                "application_form.html",
                {
                    "ENTRY_DATE": esc(access.entry_date),
                    "DEADLINE_DAYS": esc(access.submission_deadline_days),
                    "DUE_DATE": esc(access.due_date),
                    "OVERDUE_BADGE": overdue_badge,
                    "PRECHECK_MESSAGE": precheck,
                    "FORM_BLOCK": form_block,
                },
            )
            self._send_html(
                HTTPStatus.OK,
                render_page("Подача заявления", body, self._nav_for_user(Role.APPLICANT), flash),
            )

        def _render_officer_dashboard(self, token: str, officer_id: int, flash: str = "") -> None:
            officer = ctx.repo.find_officer_by_id(officer_id)
            if officer is None or officer.division_id is None:
                self._redirect("/login")
                return
            division = ctx.repo.find_division_by_id(officer.division_id)
            queue = ctx.officer_controller.list_pending_applications(token)
            typos = ctx.officer_controller.list_division_typos(token)

            if not queue:
                queue_block = '<p class="muted">В очереди подразделения пока нет заявлений.</p>'
            else:
                q_rows = []
                for item in queue:
                    st_label = STATUS_LABELS.get(item.status, item.status)
                    overdue_str = ' <span class="badge badge-overdue">Просрочено</span>' if item.is_overdue else ""
                    q_rows.append(
                        f"<tr><td>#{item.application_id}</td><td>{esc(item.applicant_full_name)}</td>"
                        f"<td>{esc(item.citizenship)}</td><td>{esc(item.entry_date)}</td>"
                        f"<td>{esc(item.submission_deadline)}{overdue_str}</td>"
                        f'<td><span class="badge badge-{item.status.lower()}">{esc(st_label)}</span></td>'
                        f'<td><a class="btn btn-primary btn-sm" href="/officer/applications/{item.application_id}">Открыть</a></td></tr>'
                    )
                queue_block = (
                    '<div class="table-wrap"><table><thead><tr>'
                    "<th>ID</th><th>Заявитель</th><th>Гражданство</th><th>Въезд</th><th>Срок</th><th>Статус</th><th></th>"
                    "</tr></thead><tbody>" + "".join(q_rows) + "</tbody></table></div>"
                )

            if not typos:
                typos_block = '<p class="muted">Открытых обращений об опечатках нет.</p>'
            else:
                t_parts = []
                for t in typos:
                    t_parts.append(
                        f'<div class="card" style="box-shadow:none;">'
                        f'<h3>Обращение #{t.id} (патент #{t.patent_id}) <span class="badge badge-new">NEW</span></h3>'
                        f'<p>Поле: <strong>{esc(t.field_name)}</strong> | Было: <code>{esc(t.current_value)}</code> | Станет: <code>{esc(t.expected_value)}</code></p>'
                        f'<p class="muted">{esc(t.typo_description)}</p>'
                        f'<form method="post" action="/officer/typos/{t.id}/resolve">'
                        f'<div class="field"><label for="comment_{t.id}">Ответ инспектора</label>'
                        f'<input id="comment_{t.id}" name="comment" type="text" placeholder="Комментарий к решению"></div>'
                        f'<div class="actions">'
                        f'<button class="btn btn-success btn-sm" name="decision" value="approve" type="submit">Подтвердить и исправить</button>'
                        f'<button class="btn btn-danger btn-sm" name="decision" value="reject" type="submit">Отклонить</button>'
                        f"</div></form></div>"
                    )
                typos_block = "".join(t_parts)

            body = render_template(
                "officer_dashboard.html",
                {
                    "OFFICER_NAME": esc(officer.full_name),
                    "DIVISION_NAME": esc(division.name if division else ""),
                    "SERVICED_TERRITORY": esc(division.serviced_territory if division else ""),
                    "QUEUE_BLOCK": queue_block,
                    "TYPOS_BLOCK": typos_block,
                },
            )
            self._send_html(
                HTTPStatus.OK,
                render_page("Кабинет сотрудника", body, self._nav_for_user(Role.OFFICER), flash),
            )

        def _render_officer_application(self, token: str, app_id: int, flash: str = "") -> None:
            card = ctx.officer_controller.get_application_card(token, app_id)
            app = card.application
            prof = card.applicant_profile
            pay = card.payment

            doc_rows = []
            for d in card.documents:
                badge = (
                    '<span class="badge badge-verified">Проверен</span>'
                    if d.is_verified
                    else '<span class="badge badge-pending">Не проверен</span>'
                )
                toggle_val = "0" if d.is_verified else "1"
                toggle_label = "Снять отметку" if d.is_verified else "Отметить проверенным"
                doc_rows.append(
                    f"<tr><td>{esc(DOC_LABELS.get(d.doc_type.value, d.doc_type.value))}</td>"
                    f'<td><a href="{esc(d.file_url)}">{esc(d.file_name)}</a></td>'
                    f"<td>{badge}</td>"
                    f'<td><form method="post" action="/officer/documents/{d.id}/verification">'
                    f'<input type="hidden" name="application_id" value="{app.id}">'
                    f'<input type="hidden" name="is_verified" value="{toggle_val}">'
                    f'<button class="btn btn-secondary btn-sm" type="submit">{toggle_label}</button>'
                    f"</form></td></tr>"
                )
            docs_block = (
                '<div class="table-wrap"><table><thead><tr>'
                "<th>Тип документа</th><th>Файл</th><th>Статус проверки</th><th>Действие</th>"
                "</tr></thead><tbody>" + "".join(doc_rows) + "</tbody></table></div>"
            )

            if app.current_status == ApplicationStatus.SUBMITTED:
                decisions_block = (
                    f'<form method="post" action="/officer/applications/{app.id}/start-review">'
                    '<button class="btn btn-primary" type="submit">Взять на рассмотрение</button></form>'
                )
            elif app.current_status == ApplicationStatus.UNDER_REVIEW:
                decisions_block = (
                    '<div class="split">'
                    f'<form method="post" action="/officer/applications/{app.id}/request-revision">'
                    '<div class="field"><label for="instructions">Замечания для доработки</label>'
                    '<textarea id="instructions" name="instructions" rows="3" required></textarea></div>'
                    '<div class="actions"><button class="btn btn-warn" type="submit">Вернуть на доработку</button></div>'
                    "</form>"
                    f'<form method="post" action="/officer/applications/{app.id}/reject">'
                    '<div class="field"><label for="reason">Причина отказа</label>'
                    '<textarea id="reason" name="reason" rows="3" required></textarea></div>'
                    '<div class="actions"><button class="btn btn-danger" type="submit">Отказать</button></div>'
                    "</form>"
                    "</div>"
                    '<hr style="border:none;border-top:1px solid #d8e1ee;margin:16px 0;">'
                    f'<form method="post" action="/officer/applications/{app.id}/approve">'
                    '<button class="btn btn-success" type="submit">Одобрить и сформировать патент</button></form>'
                )
            else:
                decisions_block = f'<p class="muted">Текущий статус: {esc(STATUS_LABELS.get(app.current_status.value, app.current_status.value))}. {esc(app.decision_comment)}</p>'

            if card.patent is None:
                patent_block = '<p class="muted">Патент еще не сформирован.</p>'
            else:
                p = card.patent
                if p.picked_up_at is not None:
                    patent_block = (
                        f'<div class="alert alert-success">Патент {esc(p.series)} {esc(p.number)} выдан '
                        f'{p.picked_up_at.strftime("%Y-%m-%d %H:%M")}. '
                        f'Сверка: {"да" if p.is_verified_by_applicant else "нет"}, '
                        f'данные корректны: {"да" if p.is_data_correct else "нет"}.</div>'
                    )
                else:
                    patent_block = (
                        f'<p>Патент <strong>{esc(p.series)} {esc(p.number)}</strong>. '
                        f'Предельный срок явки: <strong>{esc(p.pickup_deadline)}</strong>.</p>'
                        f'<form method="post" action="/officer/patents/{p.id}/pickup">'
                        f'<input type="hidden" name="application_id" value="{app.id}">'
                        '<div class="checks">'
                        '<label class="check-item"><input type="checkbox" name="is_verified_by_applicant" value="1" required> Заявитель сверил персональные данные</label>'
                        '<label class="check-item"><input type="checkbox" name="is_data_correct" value="1" checked> Данные в патенте корректны</label>'
                        "</div>"
                        '<div class="actions"><button class="btn btn-primary" type="submit">Зафиксировать очную выдачу</button></div>'
                        "</form>"
                    )

            hist_html = "".join(
                f'<li><div class="timeline-date">{esc(h.changed_at.strftime("%Y-%m-%d %H:%M"))}</div>'
                f'<strong>{esc(STATUS_LABELS.get(h.new_status.value, h.new_status.value))}</strong>: {esc(h.comment)}</li>'
                for h in card.history
            )
            pay_info = f"#{pay.id} ({pay.amount:.2f} руб., {pay.payment_status.value}, {pay.receipt_number})"
            body = render_template(
                "officer_application.html",
                {
                    "APP_ID": esc(app.id),
                    "STATUS": esc(STATUS_LABELS.get(app.current_status.value, app.current_status.value)),
                    "STATUS_CLASS": app.current_status.value.lower(),
                    "OVERDUE_BADGE": '<span class="badge badge-overdue">Просрочено</span>' if app.is_overdue else "",
                    "FULL_NAME": esc(prof.full_name),
                    "CITIZENSHIP": esc(prof.citizenship),
                    "PASSPORT": esc(f"{app.passport_series} {app.passport_number}"),
                    "ENTRY_DATE": esc(app.entry_date),
                    "DUE_DATE": esc(app.submission_deadline),
                    "STAY_ADDRESS": esc(app.stay_address),
                    "PAYMENT_INFO": esc(pay_info),
                    "DIVISION_ADDRESS": esc(app.division_address),
                    "DOCUMENTS_BLOCK": docs_block,
                    "DECISIONS_BLOCK": decisions_block,
                    "PATENT_BLOCK": patent_block,
                    "HISTORY_BLOCK": f'<ul class="timeline">{hist_html}</ul>',
                },
            )
            self._send_html(
                HTTPStatus.OK,
                render_page(f"Заявление #{app.id}", body, self._nav_for_user(Role.OFFICER), flash),
            )

        def do_GET(self) -> None:
            parsed = urlparse(self.path)
            path = parsed.path
            params = parse_qs(parsed.query)
            flash_msg = params.get("msg", [""])[0]
            flash_err = params.get("err", [""])[0]
            flash = _flash_box("err", flash_err) if flash_err else _flash_box("ok", flash_msg)
            token = self._get_token(parsed.query)

            try:
                if path.startswith("/static/"):
                    rel = path[len("/static/"):]
                    target = (STATIC_DIR / rel).resolve()
                    if STATIC_DIR.resolve() not in target.parents or not target.is_file():
                        self._send_json(HTTPStatus.NOT_FOUND, {"error": "Файл не найден"})
                        return
                    mime, _ = mimetypes.guess_type(target.name)
                    content = target.read_bytes()
                    self.send_response(HTTPStatus.OK)
                    self.send_header("Content-Type", mime or "application/octet-stream")
                    self.send_header("Content-Length", str(len(content)))
                    self.end_headers()
                    self.wfile.write(content)
                    return

                if path == "/":
                    auth = ctx.auth_service.require_any_user(token)
                    if auth.is_success:
                        self._redirect("/officer" if auth.role == Role.OFFICER else "/applicant")
                    else:
                        self._redirect("/login")
                    return

                if path == "/login":
                    phone = params.get("phone", [""])[0]
                    body = render_template("login.html", {"PHONE": esc(phone)})
                    self._send_html(HTTPStatus.OK, render_page("Вход", body, self._nav_for_user(None), flash))
                    return

                if path == "/register":
                    phone = params.get("phone", [""])[0]
                    config = ctx.repo.get_rules_config()
                    countries = sorted(config.eligible_citizenships) + ["Казахстан", "Киргизия", "Армения", "Беларусь"]
                    seen = set()
                    opts = []
                    for c in countries:
                        if c in seen:
                            continue
                        seen.add(c)
                        opts.append(f'<option value="{esc(c)}">{esc(c)}</option>')
                    body = render_template(
                        "register.html",
                        {
                            "PHONE": esc(phone),
                            "CITIZENSHIP_OPTIONS": "".join(opts),
                            "DEFAULT_ENTRY_DATE": date.today().isoformat(),
                        },
                    )
                    self._send_html(HTTPStatus.OK, render_page("Регистрация", body, self._nav_for_user(None), flash))
                    return

                if path == "/applicant":
                    auth = ctx.auth_service.require_applicant(token)
                    if not auth.is_success or auth.user_id is None:
                        self._redirect("/login?err=" + quote(auth.error_message))
                        return
                    self._render_applicant_dashboard(token, auth.user_id, flash)
                    return

                if path == "/payments/new":
                    auth = ctx.auth_service.require_applicant(token)
                    if not auth.is_success:
                        self._redirect("/login?err=" + quote(auth.error_message))
                        return
                    body = render_template("payment_form.html", {})
                    self._send_html(HTTPStatus.OK, render_page("Оплата НДФЛ", body, self._nav_for_user(Role.APPLICANT), flash))
                    return

                if path.startswith("/bank/pay/"):
                    tx_id = path.rsplit("/", 1)[-1]
                    info = ctx.gateway.get_session_info(tx_id)
                    if info is None:
                        self._send_html(
                            HTTPStatus.NOT_FOUND,
                            render_page("Ошибка", '<div class="alert alert-error">Платежная сессия не найдена.</div>', self._nav_for_user(None)),
                        )
                        return
                    if info["status"] == PaymentStatus.PENDING.value:
                        actions_block = (
                            f'<form method="post" action="/bank/pay/{esc(tx_id)}">'
                            '<div class="actions">'
                            '<button class="btn btn-success" name="decision" value="approve" type="submit">Подтвердить оплату</button>'
                            '<button class="btn btn-danger" name="decision" value="reject" type="submit">Отклонить оплату</button>'
                            '<a class="btn btn-secondary" href="/applicant">Вернуться на портал</a>'
                            "</div></form>"
                        )
                    else:
                        actions_block = (
                            f'<div class="alert alert-info">Операция завершена со статусом: {esc(info["status"])}.</div>'
                            '<a class="btn btn-primary" href="/applicant">Вернуться в личный кабинет</a>'
                        )
                    body = render_template(
                        "bank_checkout.html",
                        {
                            "EXTERNAL_TX_ID": esc(info["external_tx_id"]),
                            "PAYMENT_ID": esc(info["payment_id"]),
                            "AMOUNT": f'{float(info["amount"]):.2f}',
                            "STATUS": esc(info["status"]),
                            "ACTIONS_BLOCK": actions_block,
                        },
                    )
                    self._send_html(HTTPStatus.OK, render_page("Оплата в банке", body, self._nav_for_user(None), flash))
                    return

                if path == "/applications/new":
                    auth = ctx.auth_service.require_applicant(token)
                    if not auth.is_success or auth.user_id is None:
                        self._redirect("/login?err=" + quote(auth.error_message))
                        return
                    self._render_application_form(token, auth.user_id, flash)
                    return

                rev_match = re.fullmatch(r"/applications/(\d+)/revision", path)
                if rev_match:
                    app_id = int(rev_match.group(1))
                    auth = ctx.auth_service.require_applicant(token)
                    if not auth.is_success or auth.user_id is None:
                        self._redirect("/login?err=" + quote(auth.error_message))
                        return
                    app = ctx.repo.get_by_id(app_id)
                    rev = ctx.patent_controller.get_open_revision_request(token, app_id)
                    if app is None or app.applicant_id != auth.user_id or rev is None:
                        self._redirect("/applicant?err=" + quote("Открытый запрос на доработку не найден."))
                        return
                    divisions = ctx.patent_controller.list_divisions()
                    div_opts = "".join(
                        f'<option value="{d.id}"'
                        + (" selected" if d.id == app.division_id else "")
                        + f">{esc(d.name)} ({esc(d.address)}) [{esc(d.serviced_territory)}]</option>"
                        for d in divisions
                    )
                    type_opts = "".join(
                        f'<option value="{esc(dt.value)}">{esc(DOC_LABELS[dt.value])}</option>'
                        for dt in DocumentType
                    )
                    doc_rows = "".join(
                        f'<div class="doc-row">'
                        f'<div class="field"><label>Тип документа {i}</label><select name="rev_doc_type_{i}">{type_opts}</select></div>'
                        f'<div class="field"><label>Файл {i} (необязательно)</label><input type="file" name="rev_doc_file_{i}"></div>'
                        f"</div>"
                        for i in range(1, 4)
                    )
                    body = render_template(
                        "revision_form.html",
                        {
                            "APP_ID": esc(app.id),
                            "REVISION_ID": esc(rev.id),
                            "REQUIRED_CHANGES": esc(rev.required_changes),
                            "DIVISION_OPTIONS": div_opts,
                            "ENTRY_DATE": esc(app.entry_date),
                            "STAY_ADDRESS": esc(app.stay_address),
                            "PASSPORT_SERIES": esc(app.passport_series),
                            "PASSPORT_NUMBER": esc(app.passport_number),
                            "DOC_UPLOAD_ROWS": doc_rows,
                        },
                    )
                    self._send_html(HTTPStatus.OK, render_page("Доработка заявления", body, self._nav_for_user(Role.APPLICANT), flash))
                    return

                typo_match = re.fullmatch(r"/patents/(\d+)/typos", path)
                if typo_match:
                    patent_id = int(typo_match.group(1))
                    auth = ctx.auth_service.require_applicant(token)
                    if not auth.is_success:
                        self._redirect("/login?err=" + quote(auth.error_message))
                        return
                    details = ctx.patent_controller.get_patent_details(token, patent_id)
                    p = details.patent
                    body = render_template(
                        "typo_form.html",
                        {
                            "PATENT_ID": esc(p.id),
                            "SERIES": esc(p.series),
                            "NUMBER": esc(p.number),
                            "FULL_NAME": esc(p.full_name),
                            "BIRTH_DATE": esc(p.birth_date),
                            "CITIZENSHIP": esc(p.citizenship),
                            "PASSPORT_DATA": esc(p.passport_data),
                            "TERRITORY": esc(p.territory),
                        },
                    )
                    self._send_html(HTTPStatus.OK, render_page("Опечатка в патенте", body, self._nav_for_user(Role.APPLICANT), flash))
                    return

                if path == "/officer":
                    auth = ctx.auth_service.require_officer(token)
                    if not auth.is_success or auth.user_id is None:
                        self._redirect("/login?err=" + quote(auth.error_message))
                        return
                    self._render_officer_dashboard(token, auth.user_id, flash)
                    return

                off_app_match = re.fullmatch(r"/officer/applications/(\d+)", path)
                if off_app_match:
                    auth = ctx.auth_service.require_officer(token)
                    if not auth.is_success:
                        self._redirect("/login?err=" + quote(auth.error_message))
                        return
                    self._render_officer_application(token, int(off_app_match.group(1)), flash)
                    return

                if path == "/api/divisions":
                    stay = params.get("stay_address", [""])[0]
                    if stay:
                        self._send_json(HTTPStatus.OK, ctx.repo.find_divisions_by_territory(stay))
                    else:
                        self._send_json(HTTPStatus.OK, ctx.patent_controller.list_divisions())
                    return

                if path == "/api/required-documents":
                    docs = [{"doc_type": dt.value, "label": label} for dt, label in ctx.repo.list_required_documents()]
                    self._send_json(HTTPStatus.OK, docs)
                    return

                pay_rcpt_match = re.fullmatch(r"/api/payments/(\d+)/receipt", path)
                if pay_rcpt_match:
                    payment_id = int(pay_rcpt_match.group(1))
                    payment = ctx.repo.find_payment_by_id(payment_id, include_receipt_content=True)
                    if payment is None or not payment.receipt_content:
                        self._send_json(HTTPStatus.NOT_FOUND, {"error": "Квитанция не найдена"})
                        return
                    auth = ctx.auth_service.require_any_user(token)
                    if not auth.is_success or auth.user_id is None:
                        self._send_json(HTTPStatus.UNAUTHORIZED, {"error": "Требуется авторизация"})
                        return
                    allowed = auth.role == Role.APPLICANT and auth.user_id == payment.applicant_id
                    if auth.role == Role.OFFICER:
                        officer = ctx.repo.find_officer_by_id(auth.user_id)
                        apps = ctx.repo.get_applications_by_applicant_id(payment.applicant_id)
                        allowed = bool(officer and any(a.division_id == officer.division_id and a.ndfl_payment_id == payment.id for a in apps))
                    if not allowed:
                        self._send_json(HTTPStatus.FORBIDDEN, {"error": "Доступ к квитанции запрещен"})
                        return
                    self.send_response(HTTPStatus.OK)
                    self.send_header("Content-Type", "text/plain; charset=utf-8")
                    self.send_header("Content-Disposition", f'inline; filename="receipt_{payment.id}.txt"')
                    self.send_header("Content-Length", str(len(payment.receipt_content)))
                    self.end_headers()
                    self.wfile.write(payment.receipt_content)
                    return

                if path.startswith("/api/documents/"):
                    doc_id = int(path.rsplit("/", 1)[-1])
                    doc = ctx.repo.get_document_by_id(doc_id)
                    if doc is None or doc.application_id is None:
                        self._send_json(HTTPStatus.NOT_FOUND, {"error": "Документ не найден"})
                        return
                    app = ctx.repo.get_by_id(doc.application_id)
                    if app is None:
                        self._send_json(HTTPStatus.NOT_FOUND, {"error": "Заявление документа не найдено"})
                        return
                    auth = ctx.auth_service.require_any_user(token)
                    if not auth.is_success or auth.user_id is None:
                        self._send_json(HTTPStatus.UNAUTHORIZED, {"error": "Требуется авторизация"})
                        return
                    allowed = False
                    if auth.role == Role.APPLICANT and auth.user_id == app.applicant_id:
                        allowed = True
                    elif auth.role == Role.OFFICER:
                        officer = ctx.repo.find_officer_by_id(auth.user_id)
                        allowed = bool(officer and officer.division_id == app.division_id)
                    if not allowed:
                        self._send_json(HTTPStatus.FORBIDDEN, {"error": "Доступ к документу запрещен"})
                        return
                    mime, _ = mimetypes.guess_type(doc.file_name)
                    self.send_response(HTTPStatus.OK)
                    self.send_header("Content-Type", mime or "application/octet-stream")
                    self.send_header("Content-Disposition", f"inline; filename*=UTF-8''{quote(doc.file_name)}")
                    self.send_header("Content-Length", str(len(doc.file_content)))
                    self.end_headers()
                    self.wfile.write(doc.file_content)
                    return

                if path == "/api/me":
                    auth = ctx.auth_service.require_any_user(token)
                    if not auth.is_success or auth.user_id is None:
                        self._send_json(HTTPStatus.UNAUTHORIZED, {"error": auth.error_message})
                        return
                    user = ctx.repo.find_applicant_by_id(auth.user_id) or ctx.repo.find_officer_by_id(auth.user_id)
                    self._send_json(HTTPStatus.OK, user)
                    return

                if path == "/api/applicant/access-check":
                    self._send_json(HTTPStatus.OK, ctx.patent_controller.get_access_check(token))
                    return

                if path == "/api/applicant/payments":
                    self._send_json(HTTPStatus.OK, ctx.patent_controller.get_applicant_payments(token))
                    return

                if path == "/api/applicant/applications":
                    self._send_json(HTTPStatus.OK, ctx.patent_controller.get_applicant_applications(token))
                    return

                if path == "/api/applicant/patents":
                    patents = ctx.patent_controller.get_applicant_patents(token)
                    details = [ctx.patent_controller.get_patent_details(token, p.id) for p in patents if p.id]
                    self._send_json(HTTPStatus.OK, details)
                    return

                if path == "/api/officer/queue":
                    self._send_json(HTTPStatus.OK, ctx.officer_controller.list_pending_applications(token))
                    return

                if path.startswith("/api/officer/applications/"):
                    app_id = int(path.rsplit("/", 1)[-1])
                    self._send_json(HTTPStatus.OK, ctx.officer_controller.get_application_card(token, app_id))
                    return

                if path == "/api/officer/typos":
                    self._send_json(HTTPStatus.OK, ctx.officer_controller.list_division_typos(token))
                    return

                self._send_json(HTTPStatus.NOT_FOUND, {"error": "Маршрут не найден"})
            except PermissionError as exc:
                self._send_json(HTTPStatus.FORBIDDEN, {"error": str(exc)})
            except ValueError as exc:
                self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
            except Exception as exc:
                self._send_json(HTTPStatus.INTERNAL_SERVER_ERROR, {"error": str(exc)})

        def do_POST(self) -> None:
            parsed = urlparse(self.path)
            path = parsed.path
            token = self._get_token(parsed.query)
            try:
                if not path.startswith("/api/"):
                    self._handle_html_post(path, token)
                    return
                self._handle_api_post(path, token)
            except PermissionError as exc:
                self._send_json(HTTPStatus.FORBIDDEN, {"error": str(exc)})
            except (ValueError, KeyError, json.JSONDecodeError) as exc:
                self._send_json(HTTPStatus.BAD_REQUEST, {"error": str(exc)})
            except Exception as exc:
                self._send_json(HTTPStatus.INTERNAL_SERVER_ERROR, {"error": str(exc)})

        def _handle_html_post(self, path: str, token: str) -> None:
            fields, files = self._read_form()

            if path == "/auth/request-sms":
                phone = _field_val(fields, "phone")
                res = ctx.auth_controller.request_sms_code(phone)
                if res.is_success:
                    self._redirect(f"/login?phone={quote(phone)}&msg={quote(res.message)}")
                else:
                    self._redirect(f"/login?err={quote(res.message)}")
                return

            if path == "/login":
                res = ctx.auth_controller.login(_field_val(fields, "phone"), _field_val(fields, "sms_code"))
                if not res.is_success:
                    self._redirect(f"/login?phone={quote(_field_val(fields, 'phone'))}&err={quote(res.error_message)}")
                    return
                cookie = f"session_token={res.session_token}; Path=/; HttpOnly; SameSite=Lax"
                target = "/officer" if res.role == Role.OFFICER else "/applicant"
                self._redirect(target, cookies=[cookie])
                return

            if path == "/register":
                cmd = RegisterProfileCommand(
                    phone=_field_val(fields, "phone"),
                    sms_code=_field_val(fields, "sms_code"),
                    full_name=_field_val(fields, "full_name"),
                    birth_date=date.fromisoformat(_field_val(fields, "birth_date")),
                    citizenship=_field_val(fields, "citizenship"),
                    passport_series=_field_val(fields, "passport_series"),
                    passport_number=_field_val(fields, "passport_number"),
                    is_hqs=_field_val(fields, "is_hqs") == "1",
                    is_hqs_family=_field_val(fields, "is_hqs_family") == "1",
                    is_resettlement=_field_val(fields, "is_resettlement") == "1",
                    is_resettlement_family=_field_val(fields, "is_resettlement_family") == "1",
                    entry_date=date.fromisoformat(_field_val(fields, "entry_date")),
                    stay_address=_field_val(fields, "stay_address"),
                )
                res = ctx.auth_controller.register(cmd)
                if not res.is_success:
                    self._redirect(f"/register?phone={quote(cmd.phone)}&err={quote(res.error_message)}")
                    return
                cookie = f"session_token={res.session_token}; Path=/; HttpOnly; SameSite=Lax"
                self._redirect("/applicant?msg=" + quote("Регистрация выполнена."), cookies=[cookie])
                return

            if path == "/logout":
                ctx.auth_controller.logout(token)
                cookie = "session_token=; Path=/; HttpOnly; Max-Age=0"
                self._redirect("/login?msg=" + quote("Вы вышли из системы."), cookies=[cookie])
                return

            if path == "/payments/new":
                cmd = InitiateNdflPaymentCommand(
                    amount=float(_field_val(fields, "amount", "0")),
                    paid_months_count=int(_field_val(fields, "paid_months_count", "1")),
                )
                res = ctx.application_form.initiate_ndfl_payment(token, cmd)
                if not res.is_success:
                    self._redirect("/payments/new?err=" + quote(res.error_message))
                    return
                self._redirect(res.payment_url)
                return

            bank_match = re.fullmatch(r"/bank/pay/([^/]+)", path)
            if bank_match:
                tx_id = bank_match.group(1)
                approved = _field_val(fields, "decision") == "approve"
                ctx.gateway.complete_session(tx_id, approved=approved)
                info = ctx.gateway.get_session_info(tx_id)
                if info is not None and token:
                    ctx.application_form.confirm_ndfl_payment(token, int(info["payment_id"]))
                msg = "Оплата подтверждена, квитанция сформирована." if approved else "Оплата отклонена банком."
                if token:
                    self._redirect("/applicant?msg=" + quote(msg))
                else:
                    self._redirect(f"/bank/pay/{quote(tx_id)}?msg={quote(msg)}")
                return

            pay_confirm_match = re.fullmatch(r"/payments/(\d+)/confirm", path)
            if pay_confirm_match:
                payment_id = int(pay_confirm_match.group(1))
                res = ctx.application_form.confirm_ndfl_payment(token, payment_id)
                if res.is_success:
                    self._redirect("/applicant?msg=" + quote(f"Платеж подтвержден. Квитанция: {res.receipt_number}."))
                else:
                    self._redirect("/applicant?err=" + quote(res.error_message))
                return

            if path == "/applications/new":
                required_docs = ctx.repo.list_required_documents()
                documents: List[NewDocument] = []
                for dt, _ in required_docs:
                    uploaded = files.get(f"doc_{dt.value}", [])
                    if uploaded:
                        fname, content = uploaded[0]
                        if fname and content:
                            documents.append(NewDocument(doc_type=dt, file_name=fname, content=content))
                cmd = SubmitApplicationCommand(
                    payment_id=int(_field_val(fields, "payment_id", "0")),
                    division_id=int(_field_val(fields, "division_id", "0")),
                    entry_date=date.fromisoformat(_field_val(fields, "entry_date")),
                    stay_address=_field_val(fields, "stay_address"),
                    passport_series=_field_val(fields, "passport_series"),
                    passport_number=_field_val(fields, "passport_number"),
                    documents=documents,
                )
                res = ctx.application_form.submit_application(token, cmd)
                if res.is_success:
                    self._redirect(f"/applicant?msg={quote(f'Заявление #{res.application_id} подано.')}")
                else:
                    self._redirect(f"/applications/new?err={quote(res.error_message)}")
                return

            rev_match = re.fullmatch(r"/applications/(\d+)/revision", path)
            if rev_match:
                app_id = int(rev_match.group(1))
                new_docs: List[NewDocument] = []
                for i in range(1, 4):
                    uploaded = files.get(f"rev_doc_file_{i}", [])
                    if not uploaded:
                        continue
                    fname, content = uploaded[0]
                    if fname and content:
                        dt_raw = _field_val(fields, f"rev_doc_type_{i}", DocumentType.PASSPORT_TRANSLATION.value)
                        new_docs.append(NewDocument(doc_type=DocumentType(dt_raw), file_name=fname, content=content))
                cmd = SubmitRevisionCommand(
                    application_id=app_id,
                    revision_request_id=int(_field_val(fields, "revision_request_id", "0")),
                    updated_division_id=int(_field_val(fields, "updated_division_id", "0")),
                    updated_entry_date=date.fromisoformat(_field_val(fields, "updated_entry_date")),
                    updated_stay_address=_field_val(fields, "updated_stay_address"),
                    updated_passport_series=_field_val(fields, "updated_passport_series"),
                    updated_passport_number=_field_val(fields, "updated_passport_number"),
                    applicant_comment=_field_val(fields, "applicant_comment"),
                    new_documents=new_docs,
                )
                res = ctx.application_form.submit_revision(token, cmd)
                if res.is_success:
                    self._redirect(f"/applicant?msg={quote(f'Доработка заявления #{app_id} отправлена.')}")
                else:
                    self._redirect(f"/applications/{app_id}/revision?err={quote(res.error_message)}")
                return

            typo_match = re.fullmatch(r"/patents/(\d+)/typos", path)
            if typo_match:
                patent_id = int(typo_match.group(1))
                cmd = ReportTypoCommand(
                    patent_id=patent_id,
                    field_name=_field_val(fields, "field_name"),
                    expected_value=_field_val(fields, "expected_value"),
                    typo_description=_field_val(fields, "typo_description"),
                )
                res = ctx.patent_controller.report_typo(token, cmd)
                if res.is_success:
                    self._redirect("/applicant?msg=" + quote(res.message))
                else:
                    self._redirect(f"/patents/{patent_id}/typos?err={quote(res.message)}")
                return

            start_match = re.fullmatch(r"/officer/applications/(\d+)/start-review", path)
            if start_match:
                app_id = int(start_match.group(1))
                res = ctx.officer_controller.start_review(token, app_id)
                key = "msg" if res.is_success else "err"
                self._redirect(f"/officer/applications/{app_id}?{key}={quote(res.message)}")
                return

            doc_ver_match = re.fullmatch(r"/officer/documents/(\d+)/verification", path)
            if doc_ver_match:
                doc_id = int(doc_ver_match.group(1))
                app_id = int(_field_val(fields, "application_id", "0"))
                is_ver = _field_val(fields, "is_verified") == "1"
                res = ctx.officer_controller.set_document_verification(token, doc_id, is_ver)
                key = "msg" if res.is_success else "err"
                self._redirect(f"/officer/applications/{app_id}?{key}={quote(res.message)}")
                return

            req_rev_match = re.fullmatch(r"/officer/applications/(\d+)/request-revision", path)
            if req_rev_match:
                app_id = int(req_rev_match.group(1))
                res = ctx.officer_controller.request_revision(token, app_id, _field_val(fields, "instructions"))
                key = "msg" if res.is_success else "err"
                self._redirect(f"/officer/applications/{app_id}?{key}={quote(res.message)}")
                return

            approve_match = re.fullmatch(r"/officer/applications/(\d+)/approve", path)
            if approve_match:
                app_id = int(approve_match.group(1))
                res = ctx.officer_controller.approve_application(token, app_id)
                key = "msg" if res.is_success else "err"
                self._redirect(f"/officer/applications/{app_id}?{key}={quote(res.message)}")
                return

            reject_match = re.fullmatch(r"/officer/applications/(\d+)/reject", path)
            if reject_match:
                app_id = int(reject_match.group(1))
                res = ctx.officer_controller.reject_application(token, app_id, _field_val(fields, "reason"))
                key = "msg" if res.is_success else "err"
                self._redirect(f"/officer/applications/{app_id}?{key}={quote(res.message)}")
                return

            pickup_match = re.fullmatch(r"/officer/patents/(\d+)/pickup", path)
            if pickup_match:
                patent_id = int(pickup_match.group(1))
                app_id = int(_field_val(fields, "application_id", "0"))
                verified = _field_val(fields, "is_verified_by_applicant") == "1"
                correct = _field_val(fields, "is_data_correct") == "1"
                res = ctx.officer_controller.record_patent_pickup(token, patent_id, verified, correct)
                key = "msg" if res.is_success else "err"
                self._redirect(f"/officer/applications/{app_id}?{key}={quote(res.message)}")
                return

            resolve_typo_match = re.fullmatch(r"/officer/typos/(\d+)/resolve", path)
            if resolve_typo_match:
                typo_id = int(resolve_typo_match.group(1))
                approved = _field_val(fields, "decision") == "approve"
                comment = _field_val(fields, "comment")
                res = ctx.officer_controller.resolve_typo_request(token, typo_id, approved, comment)
                key = "msg" if res.is_success else "err"
                self._redirect(f"/officer?{key}={quote(res.message)}")
                return

            self._send_html(HTTPStatus.NOT_FOUND, render_page("Не найдено", '<div class="alert alert-error">Страница не найдена.</div>'))

        def _handle_api_post(self, path: str, token: str) -> None:
            data = self._read_json_body()

            if path == "/api/auth/request-sms":
                res = ctx.auth_controller.request_sms_code(data.get("phone", ""))
                status = HTTPStatus.OK if res.is_success else _status_from_error_code(res.error_code)
                self._send_json(status, res)
                return

            if path == "/api/auth/register":
                cmd = RegisterProfileCommand(
                    phone=data["phone"],
                    sms_code=data["sms_code"],
                    full_name=data["full_name"],
                    birth_date=date.fromisoformat(data["birth_date"]),
                    citizenship=data["citizenship"],
                    passport_series=data["passport_series"],
                    passport_number=data["passport_number"],
                    is_hqs=bool(data.get("is_hqs", False)),
                    is_hqs_family=bool(data.get("is_hqs_family", False)),
                    is_resettlement=bool(data.get("is_resettlement", False)),
                    is_resettlement_family=bool(data.get("is_resettlement_family", False)),
                    entry_date=date.fromisoformat(data["entry_date"]),
                    stay_address=data["stay_address"],
                )
                res = ctx.auth_controller.register(cmd)
                status = HTTPStatus.CREATED if res.is_success else _status_from_error_code(res.error_code)
                self._send_json(status, res)
                return

            if path == "/api/auth/login":
                res = ctx.auth_controller.login(data.get("phone", ""), data.get("sms_code", ""))
                status = HTTPStatus.OK if res.is_success else _status_from_error_code(res.error_code)
                self._send_json(status, res)
                return

            if path == "/api/applicant/payments":
                cmd = InitiateNdflPaymentCommand(
                    amount=float(data["amount"]),
                    paid_months_count=int(data.get("paid_months_count", 1)),
                )
                res = ctx.application_form.initiate_ndfl_payment(token, cmd)
                status = HTTPStatus.CREATED if res.is_success else _status_from_error_code(res.error_code)
                self._send_json(status, res)
                return

            pay_conf_match = re.fullmatch(r"/api/applicant/payments/(\d+)/confirmation", path)
            if pay_conf_match:
                res = ctx.application_form.confirm_ndfl_payment(token, int(pay_conf_match.group(1)))
                status = HTTPStatus.OK if res.is_success else _status_from_error_code(res.error_code)
                self._send_json(status, res)
                return

            if path == "/api/applicant/applications":
                docs = [
                    NewDocument(
                        doc_type=DocumentType(d["doc_type"]),
                        file_name=d["file_name"],
                        content=base64.b64decode(d["content_base64"], validate=True)
                        if d.get("content_base64")
                        else b"",
                    )
                    for d in data.get("documents", [])
                ]
                cmd = SubmitApplicationCommand(
                    payment_id=int(data["payment_id"]),
                    division_id=int(data["division_id"]),
                    entry_date=date.fromisoformat(data["entry_date"]),
                    stay_address=data["stay_address"],
                    passport_series=data["passport_series"],
                    passport_number=data["passport_number"],
                    documents=docs,
                )
                res = ctx.application_form.submit_application(token, cmd)
                status = HTTPStatus.CREATED if res.is_success else _status_from_error_code(res.error_code)
                self._send_json(status, res)
                return

            app_rev_match = re.fullmatch(r"/api/applications/(\d+)/revisions", path)
            if app_rev_match:
                docs = [
                    NewDocument(
                        doc_type=DocumentType(d["doc_type"]),
                        file_name=d["file_name"],
                        content=base64.b64decode(d["content_base64"], validate=True)
                        if d.get("content_base64")
                        else b"",
                    )
                    for d in data.get("new_documents", [])
                ]
                cmd = SubmitRevisionCommand(
                    application_id=int(app_rev_match.group(1)),
                    revision_request_id=int(data["revision_request_id"]),
                    updated_division_id=int(data["updated_division_id"]),
                    updated_entry_date=date.fromisoformat(data["updated_entry_date"]),
                    updated_stay_address=data["updated_stay_address"],
                    updated_passport_series=data["updated_passport_series"],
                    updated_passport_number=data["updated_passport_number"],
                    applicant_comment=data.get("applicant_comment", ""),
                    new_documents=docs,
                )
                res = ctx.application_form.submit_revision(token, cmd)
                status = HTTPStatus.OK if res.is_success else _status_from_error_code(res.error_code)
                self._send_json(status, res)
                return

            if path == "/api/applicant/typos":
                cmd = ReportTypoCommand(
                    patent_id=int(data["patent_id"]),
                    field_name=data["field_name"],
                    expected_value=data["expected_value"],
                    typo_description=data.get("typo_description", ""),
                )
                res = ctx.patent_controller.report_typo(token, cmd)
                status = HTTPStatus.CREATED if res.is_success else _status_from_error_code(res.error_code)
                self._send_json(status, res)
                return

            review_match = re.fullmatch(r"/api/applications/(\d+)/reviews", path)
            if review_match:
                res = ctx.officer_controller.start_review(token, int(review_match.group(1)))
                status = HTTPStatus.CREATED if res.is_success else _status_from_error_code(res.error_code)
                self._send_json(status, res)
                return

            doc_ver_match = re.fullmatch(r"/api/documents/(\d+)/verification", path)
            if doc_ver_match:
                res = ctx.officer_controller.set_document_verification(
                    token,
                    int(doc_ver_match.group(1)),
                    bool(data.get("is_verified", True)),
                )
                status = HTTPStatus.OK if res.is_success else _status_from_error_code(res.error_code)
                self._send_json(status, res)
                return

            decision_match = re.fullmatch(r"/api/applications/(\d+)/decisions", path)
            if decision_match:
                app_id = int(decision_match.group(1))
                decision = data.get("decision", "")
                if decision == "NEEDS_REVISION":
                    res = ctx.officer_controller.request_revision(token, app_id, data.get("comment", ""))
                elif decision == "APPROVED":
                    res = ctx.officer_controller.approve_application(token, app_id)
                elif decision == "REJECTED":
                    res = ctx.officer_controller.reject_application(token, app_id, data.get("comment", ""))
                else:
                    self._send_json(HTTPStatus.BAD_REQUEST, {"error": "Неизвестное решение"})
                    return
                status = HTTPStatus.OK if res.is_success else _status_from_error_code(res.error_code)
                self._send_json(status, res)
                return

            pickup_match = re.fullmatch(r"/api/patents/(\d+)/pickup", path)
            if pickup_match:
                res = ctx.officer_controller.record_patent_pickup(
                    token,
                    int(pickup_match.group(1)),
                    bool(data.get("is_verified_by_applicant", False)),
                    bool(data.get("is_data_correct", False)),
                )
                status = HTTPStatus.OK if res.is_success else _status_from_error_code(res.error_code)
                self._send_json(status, res)
                return

            typo_res_match = re.fullmatch(r"/api/typos/(\d+)/resolution", path)
            if typo_res_match:
                res = ctx.officer_controller.resolve_typo_request(
                    token,
                    int(typo_res_match.group(1)),
                    bool(data.get("is_approved", True)),
                    data.get("comment", ""),
                )
                status = HTTPStatus.OK if res.is_success else _status_from_error_code(res.error_code)
                self._send_json(status, res)
                return

            self._send_json(HTTPStatus.NOT_FOUND, {"error": "Маршрут не найден"})

    return RequestHandler


def run_server(host: str = "127.0.0.1", port: int = 8000, db_path: str | Path = "solution/data/patentator.db") -> None:
    run_migrations(db_path)
    ctx = PatentAppContext(db_path)
    handler = create_handler_class(ctx)
    server = ThreadingHTTPServer((host, port), handler)
    print(f"Сервер запущен: http://{host}:{port}")
    print(f"БД SQLite: {Path(db_path).resolve()}")
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        print("Остановка сервера...")
    finally:
        server.server_close()
        ctx.repo.close()
