import { apiRequest, escapeHtml, extractApiError } from "../apiClient.js";
import {
  buildDocTypeLabels,
  formatDateRu,
  formatDateTimeRu,
  translateDocType,
  translateStatus,
  translateTypoField,
} from "../labels.js";
import { renderNdflPaymentForm } from "../forms/ndflPaymentForm.js";
import { renderApplicationSubmitForm } from "../forms/applicationSubmitForm.js";
import { renderRevisionForm } from "../forms/revisionForm.js";
import { bindTypoReportForms, renderTypoReportFormMarkup } from "../forms/typoReportForm.js";

function statusBadge(status, kind = "application") {
  const safe = escapeHtml(status);
  const label = escapeHtml(translateStatus(status, kind));
  return `<span class="badge badge-${safe.toLowerCase()}">${label}</span>`;
}

export async function renderApplicantDashboard(root, user, form, onNavigate) {
  const [accessRes, rulesRes, paymentsRes, appsRes, patentsRes] = await Promise.all([
    apiRequest("/api/applicant/access-check"),
    apiRequest("/api/rules-summary"),
    apiRequest("/api/applicant/payments"),
    apiRequest("/api/applicant/applications"),
    apiRequest("/api/applicant/patents"),
  ]);

  if (
    await form.handleUnauthorized(accessRes) ||
    await form.handleUnauthorized(paymentsRes) ||
    await form.handleUnauthorized(appsRes) ||
    await form.handleUnauthorized(patentsRes)
  ) {
    return;
  }

  if (!accessRes.ok || !rulesRes.ok) {
    form.showValidationErrors("Не удалось загрузить данные кабинета заявителя.");
    return;
  }

  const access = accessRes.data;
  const rules = rulesRes.data;
  const docTypeLabels = buildDocTypeLabels(access.required_documents);
  const payments = paymentsRes.ok ? paymentsRes.data : [];
  const apps = appsRes.ok ? appsRes.data : [];
  const patents = patentsRes.ok ? patentsRes.data : [];
  const loadErrors = [];
  if (!paymentsRes.ok) loadErrors.push("платежи НДФЛ");
  if (!appsRes.ok) loadErrors.push("заявления");
  if (!patentsRes.ok) loadErrors.push("патенты");
  if (loadErrors.length) {
    form.showValidationErrors(`Не удалось загрузить: ${loadErrors.join(", ")}.`);
  }

  const accessBanner = access.is_applicable
    ? `<div class="alert alert-success">
         Услуга оформления патента применима. Крайний срок подачи (${escapeHtml(access.submission_deadline_days)} дн. от въезда ${escapeHtml(formatDateRu(access.entry_date))}):
         <strong>${escapeHtml(formatDateRu(access.due_date))}</strong>
         ${access.is_overdue ? '<span class="badge badge-overdue">Просрочка подачи (будет зафиксирована)</span>' : ""}
       </div>`
    : `<div class="alert alert-error">${escapeHtml(access.refusal_reason)}</div>`;

  const paymentsRows = payments.length
    ? payments
        .map(
          (p) => `
          <tr>
            <td>#${p.id}</td>
            <td>${escapeHtml(p.amount)} ₽ (${escapeHtml(p.paid_months_count)} мес.)</td>
            <td>${statusBadge(p.payment_status, "payment")}</td>
            <td>${escapeHtml(p.receipt_number || "—")}</td>
            <td>${p.active_application_id ? `Заявление #${p.active_application_id}` : "Свободен"}</td>
            <td>
              ${p.can_pay_in_bank ? `<a class="btn btn-sm btn-primary" href="/bank/pay/${encodeURIComponent(p.external_tx_id)}">Оплатить в банке</a>` : ""}
              ${p.can_confirm_status ? `<button type="button" class="btn btn-sm btn-secondary js-confirm-pay" data-id="${p.id}">Проверить статус</button>` : ""}
              ${p.receipt_file_url ? `<a class="btn btn-sm btn-secondary" href="${escapeHtml(p.receipt_file_url)}" target="_blank">Квитанция</a>` : ""}
            </td>
          </tr>`
        )
        .join("")
    : `<tr><td colspan="6" class="muted">Платежей НДФЛ пока нет.</td></tr>`;

  const appsHtml = apps.length
    ? apps
        .map((item) => {
          const a = item.application;
          const openRev = item.open_revision_request;
          const docs = (item.documents || [])
            .map(
              (d) =>
                `<li><a href="${escapeHtml(d.file_url)}" target="_blank">${escapeHtml(translateDocType(d.doc_type, docTypeLabels))}: ${escapeHtml(d.file_name)}</a>
                 ${d.is_verified ? '<span class="badge badge-verified">Проверен</span>' : ""}</li>`
            )
            .join("");
          const hist = (item.history || [])
            .map(
              (h) =>
                `<li><div class="timeline-date">${escapeHtml(formatDateTimeRu(h.changed_at))}</div><strong>${escapeHtml(translateStatus(h.new_status))}</strong> — ${escapeHtml(h.comment)}</li>`
            )
            .join("");

          return `
            <div class="card">
              <h3>Заявление #${a.id} ${statusBadge(a.current_status)} ${a.is_overdue ? '<span class="badge badge-overdue">Просрочка</span>' : ""}</h3>
              <div class="kv-grid">
                <div class="kv-box"><div class="kv-label">Подразделение</div><div class="kv-value">${escapeHtml(a.division_type)} — ${escapeHtml(a.division_address)}</div></div>
                <div class="kv-box"><div class="kv-label">Адрес пребывания</div><div class="kv-value">${escapeHtml(a.stay_address)}</div></div>
                <div class="kv-box"><div class="kv-label">Паспорт</div><div class="kv-value">${escapeHtml(a.passport_series)} ${escapeHtml(a.passport_number)}</div></div>
                <div class="kv-box"><div class="kv-label">Срок подачи</div><div class="kv-value">${escapeHtml(formatDateRu(a.submission_deadline))}</div></div>
              </div>
              ${a.decision_comment ? `<p class="alert alert-info">Комментарий инспектора: ${escapeHtml(a.decision_comment)}</p>` : ""}
              ${
                item.can_open_revision && openRev
                  ? `<div class="alert alert-warn">
                       Требуется доработка (#${openRev.id}): ${escapeHtml(openRev.required_changes)}
                       <div class="actions">
                         <button type="button" class="btn btn-warn btn-sm js-open-revision" data-appid="${a.id}">Перейти к доработке</button>
                       </div>
                     </div>`
                  : ""
              }
              <h4>Документы</h4>
              <ul>${docs}</ul>
              <h4>История статусов</h4>
              <ul class="timeline">${hist}</ul>
            </div>`;
        })
        .join("")
    : `<div class="card"><p class="muted">Заявлений на патент пока нет.</p></div>`;

  const patentsHtml = patents.length
    ? patents
        .map((details) => {
          const p = details.patent;
          const typos = (details.typo_requests || [])
            .map(
              (t) =>
                `<li>${escapeHtml(translateTypoField(t.field_name))}: «${escapeHtml(t.current_value)}» → «${escapeHtml(t.expected_value)}» ${statusBadge(t.status, "typo")} ${t.officer_response ? `(${escapeHtml(t.officer_response)})` : ""}</li>`
            )
            .join("");

          return `
            <div class="card">
              <h3>Патент ${escapeHtml(p.series)} ${escapeHtml(p.number)}</h3>
              <div class="kv-grid">
                <div class="kv-box"><div class="kv-label">ФИО</div><div class="kv-value">${escapeHtml(p.full_name)}</div></div>
                <div class="kv-box"><div class="kv-label">Дата рождения</div><div class="kv-value">${escapeHtml(formatDateRu(p.birth_date))}</div></div>
                <div class="kv-box"><div class="kv-label">Гражданство</div><div class="kv-value">${escapeHtml(p.citizenship)}</div></div>
                <div class="kv-box"><div class="kv-label">Паспорт</div><div class="kv-value">${escapeHtml(p.passport_data)}</div></div>
                <div class="kv-box"><div class="kv-label">Территория действия</div><div class="kv-value">${escapeHtml(p.territory)}</div></div>
                <div class="kv-box"><div class="kv-label">Срок явки (${escapeHtml(access.pickup_deadline_days)} дн.)</div><div class="kv-value">${escapeHtml(formatDateRu(p.pickup_deadline))}</div></div>
                <div class="kv-box"><div class="kv-label">Выдача</div><div class="kv-value">${p.picked_up_at ? `Выдан ${escapeHtml(formatDateTimeRu(p.picked_up_at))} (сверка: ${p.is_verified_by_applicant ? "да" : "нет"}, данные корректны: ${p.is_data_correct ? "да" : "нет"})` : "Ожидает получения"}</div></div>
              </div>
              ${typos ? `<h4>Обращения об опечатках</h4><ul>${typos}</ul>` : ""}
              ${renderTypoReportFormMarkup(p.id)}
            </div>`;
        })
        .join("")
    : "";

  root.innerHTML = `
    <div class="card">
      <h1>Кабинет заявителя: ${escapeHtml(user.full_name)}</h1>
      ${accessBanner}
      <div class="actions">
        <button type="button" class="btn btn-secondary btn-sm" id="btn-refresh-applicant">Обновить</button>
      </div>
    </div>

    <div class="card">
      <h2>1. Авансовый платёж НДФЛ (п. 6.1)</h2>
      <p class="muted">Тариф из конфигурации БД: <strong>${escapeHtml(rules.ndfl_monthly_rate)} ₽/мес.</strong> Итоговая сумма рассчитывается сервером.</p>
      <div id="ndfl-payment-form-host"></div>
      <div class="table-wrap" style="margin-top:16px">
        <table>
          <thead><tr><th>ID</th><th>Сумма</th><th>Статус</th><th>Квитанция</th><th>Блокировка</th><th>Действия</th></tr></thead>
          <tbody>${paymentsRows}</tbody>
        </table>
      </div>
    </div>

    <div class="card">
      <h2>2. Подача заявления на патент (п. 6.2)</h2>
      <div id="submit-app-form-host"></div>
    </div>

    <div id="revision-container"></div>
    <h2>3. Мои заявления</h2>
    ${appsHtml}
    ${patentsHtml ? `<h2>4. Патенты и сверка данных (п. 6.3)</h2>${patentsHtml}` : ""}
  `;

  renderNdflPaymentForm(document.getElementById("ndfl-payment-form-host"), rules, access, form, onNavigate);
  await renderApplicationSubmitForm(
    document.getElementById("submit-app-form-host"),
    user,
    access,
    form,
    () => renderApplicantDashboard(root, user, form, onNavigate)
  );

  document.getElementById("btn-refresh-applicant").addEventListener("click", async () => {
    await renderApplicantDashboard(root, user, form, onNavigate);
  });

  document.querySelectorAll(".js-confirm-pay").forEach((btn) => {
    btn.addEventListener("click", async () => {
      const conf = await form.confirmNdflPayment(Number(btn.dataset.id));
      if (conf.status === 401) return;
      await renderApplicantDashboard(root, user, form, onNavigate);
    });
  });

  document.querySelectorAll(".js-open-revision").forEach((btn) => {
    btn.addEventListener("click", async () => {
      const appId = Number(btn.dataset.appid);
      const item = apps.find((x) => x.application.id === appId);
      const revRes = await form.loadRevisionRequest(appId);
      if (revRes.status === 401) return;
      if (!revRes.ok || !item) {
        form.showValidationErrors(extractApiError(revRes));
        return;
      }
      await renderRevisionForm(
        document.getElementById("revision-container"),
        item.application,
        revRes.data,
        access.required_documents || [],
        form,
        () => renderApplicantDashboard(root, user, form, onNavigate)
      );
      document.getElementById("revision-container").scrollIntoView({ behavior: "smooth" });
    });
  });

  bindTypoReportForms(root, form, () => renderApplicantDashboard(root, user, form, onNavigate));
}
