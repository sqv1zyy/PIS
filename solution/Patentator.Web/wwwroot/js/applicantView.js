import { apiRequest, escapeHtml, extractApiError, readFileAsBase64 } from "./apiClient.js";
import {
  formatDateRu,
  formatDateTimeRu,
  translateDocType,
  translateStatus,
  translateTypoField,
} from "./labels.js";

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

  if (!accessRes.ok || !rulesRes.ok) {
    form.showValidationErrors("Не удалось загрузить данные кабинета заявителя.");
    return;
  }

  const access = accessRes.data;
  const rules = rulesRes.data;
  const payments = paymentsRes.ok ? paymentsRes.data : [];
  const apps = appsRes.ok ? appsRes.data : [];
  const patents = patentsRes.ok ? patentsRes.data : [];

  const usablePayments = payments.filter((p) => p.payment_status === "CONFIRMED" && !p.active_application_id);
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
              ${p.payment_status === "PENDING" && p.external_tx_id ? `<a class="btn btn-sm btn-primary" href="/bank/pay/${encodeURIComponent(p.external_tx_id)}">Оплатить в банке</a>` : ""}
              ${p.payment_status === "PENDING" ? `<button class="btn btn-sm btn-secondary js-confirm-pay" data-id="${p.id}">Проверить статус</button>` : ""}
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
          const revs = item.revision_requests || [];
          const openRev = revs.find((r) => !r.is_resolved);
          const docs = (item.documents || [])
            .map(
              (d) =>
                `<li><a href="${escapeHtml(d.file_url)}" target="_blank">${escapeHtml(translateDocType(d.doc_type))}: ${escapeHtml(d.file_name)}</a>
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
                openRev
                  ? `<div class="alert alert-warn">
                       Требуется доработка (#${openRev.id}): ${escapeHtml(openRev.required_changes)}
                       <div class="actions">
                         <button class="btn btn-warn btn-sm js-open-revision" data-appid="${a.id}">Перейти к доработке</button>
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
                <div class="kv-box"><div class="kv-label">Выдача</div><div class="kv-value">${p.picked_up_at ? `Выдан ${escapeHtml(formatDateTimeRu(p.picked_up_at))}` : "Ожидает получения"}</div></div>
              </div>
              ${typos ? `<h4>Обращения об опечатках</h4><ul>${typos}</ul>` : ""}
              <form class="js-typo-form" data-patentid="${p.id}">
                <h4>Сообщить об опечатке (п. 6.3)</h4>
                <div class="form-grid">
                  <div class="field">
                    <label>Поле с опечаткой</label>
                    <select name="field_name">
                      <option value="full_name">ФИО</option>
                      <option value="birth_date">Дата рождения (ГГГГ-ММ-ДД)</option>
                      <option value="citizenship">Гражданство</option>
                      <option value="passport_data">Паспортные данные</option>
                      <option value="territory">Территория действия</option>
                    </select>
                  </div>
                  <div class="field">
                    <label>Правильное значение</label>
                    <input name="expected_value" required>
                  </div>
                  <div class="field form-full">
                    <label>Описание</label>
                    <input name="typo_description" placeholder="Что именно указано неверно">
                  </div>
                </div>
                <div class="actions">
                  <button type="submit" class="btn btn-secondary btn-sm">Отправить обращение</button>
                </div>
              </form>
            </div>`;
        })
        .join("")
    : "";

  const docInputsHtml = (access.required_documents || [])
    .map(
      (d) => `
      <div class="doc-row">
        <div>
          <strong>${escapeHtml(d.label)}</strong>
        </div>
        <div class="field">
          <input type="file" class="js-app-doc" data-doctype="${escapeHtml(d.doc_type)}" required>
        </div>
      </div>`
    )
    .join("");

  root.innerHTML = `
    <div class="card">
      <h1>Кабинет заявителя: ${escapeHtml(user.full_name)}</h1>
      ${accessBanner}
      <div class="actions">
        <a class="btn btn-secondary btn-sm" href="#/applicant">Обновить</a>
      </div>
    </div>

    <div class="card">
      <h2>1. Авансовый платёж НДФЛ (п. 6.1)</h2>
      <p class="muted">Тариф из конфигурации БД: <strong>${escapeHtml(rules.ndfl_monthly_rate)} ₽/мес.</strong> Итоговая сумма рассчитывается сервером.</p>
      <form id="pay-init-form">
        <div class="form-grid">
          <div class="field">
            <label for="pay-months">Количество месяцев (1–${escapeHtml(rules.max_paid_months)})</label>
            <input id="pay-months" type="number" min="1" max="${escapeHtml(rules.max_paid_months)}" value="1" required>
          </div>
        </div>
        <div class="actions">
          <button type="submit" class="btn btn-primary" ${access.is_applicable ? "" : "disabled"}>Создать платёж и перейти в банк</button>
        </div>
      </form>
      <div class="table-wrap" style="margin-top:16px">
        <table>
          <thead><tr><th>ID</th><th>Сумма</th><th>Статус</th><th>Квитанция</th><th>Блокировка</th><th>Действия</th></tr></thead>
          <tbody>${paymentsRows}</tbody>
        </table>
      </div>
    </div>

    <div class="card">
      <h2>2. Подача заявления на патент (п. 6.2)</h2>
      <form id="submit-app-form">
        <div class="form-grid">
          <div class="field">
            <label for="app-payment">Подтверждённый платёж НДФЛ</label>
            <select id="app-payment" required>
              ${
                usablePayments.length
                  ? usablePayments.map((p) => `<option value="${p.id}">Платёж #${p.id} — ${escapeHtml(p.receipt_number)} (${escapeHtml(p.amount)} ₽)</option>`).join("")
                  : `<option value="">Нет свободных подтверждённых платежей</option>`
              }
            </select>
          </div>
          <div class="field">
            <label for="app-entry">Дата въезда в РФ</label>
            <input id="app-entry" type="date" value="${escapeHtml(user.entry_date)}" required>
          </div>
          <div class="field form-full">
            <label for="app-stay">Адрес пребывания в РФ</label>
            <div class="actions" style="margin-top:0">
              <input id="app-stay" value="${escapeHtml(user.stay_address)}" required style="flex:1">
              <button type="button" class="btn btn-secondary btn-sm" id="btn-match-divisions">Подобрать подразделения по адресу</button>
            </div>
          </div>
          <div class="field form-full">
            <label for="app-division">Подразделение МВД / ПВС</label>
            <select id="app-division" required></select>
          </div>
          <div class="field">
            <label for="app-series">Серия паспорта</label>
            <input id="app-series" value="${escapeHtml(user.passport_series)}" required>
          </div>
          <div class="field">
            <label for="app-number">Номер паспорта</label>
            <input id="app-number" value="${escapeHtml(user.passport_number)}" required>
          </div>
        </div>
        <h3 style="margin-top:18px">Обязательные документы (перечень с сервера)</h3>
        ${docInputsHtml}
        <div class="actions">
          <button type="submit" class="btn btn-primary" ${usablePayments.length && access.is_applicable ? "" : "disabled"}>Подать заявление</button>
        </div>
      </form>
    </div>

    <div id="revision-container"></div>
    <h2>3. Мои заявления</h2>
    ${appsHtml}
    ${patentsHtml ? `<h2>4. Патенты и сверка данных (п. 6.3)</h2>${patentsHtml}` : ""}
  `;

  const loadDivisions = async () => {
    const stay = document.getElementById("app-stay").value;
    const divRes = await apiRequest(`/api/divisions?stay_address=${encodeURIComponent(stay)}`);
    const select = document.getElementById("app-division");
    if (!divRes.ok || !divRes.data.length) {
      select.innerHTML = `<option value="">Нет обслуживающих подразделений для этого адреса</option>`;
      return;
    }
    select.innerHTML = divRes.data
      .map((d) => `<option value="${d.id}">${escapeHtml(d.division_type)}: ${escapeHtml(d.name)} (${escapeHtml(d.address)})</option>`)
      .join("");
  };

  await loadDivisions();
  document.getElementById("btn-match-divisions").addEventListener("click", loadDivisions);

  document.getElementById("pay-init-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const months = document.getElementById("pay-months").value;
    const res = await form.initiateNdflPayment(months);
    if (res.ok && res.data.payment_url) {
      await onNavigate(res.data.payment_url);
    }
  });

  document.querySelectorAll(".js-confirm-pay").forEach((btn) => {
    btn.addEventListener("click", async () => {
      await form.confirmNdflPayment(Number(btn.dataset.id));
      await renderApplicantDashboard(root, user, form, onNavigate);
    });
  });

  document.getElementById("submit-app-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const docInputs = Array.from(document.querySelectorAll(".js-app-doc"));
    const documents = [];
    for (const input of docInputs) {
      const file = input.files && input.files[0];
      if (file) {
        documents.push({
          doc_type: input.dataset.doctype,
          file_name: file.name,
          content_base64: await readFileAsBase64(file),
        });
      }
    }

    const res = await form.submitApplication({
      payment_id: Number(document.getElementById("app-payment").value),
      division_id: Number(document.getElementById("app-division").value),
      entry_date: document.getElementById("app-entry").value,
      stay_address: document.getElementById("app-stay").value,
      passport_series: document.getElementById("app-series").value,
      passport_number: document.getElementById("app-number").value,
      documents,
    });
    if (res.ok) {
      await renderApplicantDashboard(root, user, form, onNavigate);
    }
  });

  document.querySelectorAll(".js-open-revision").forEach((btn) => {
    btn.addEventListener("click", async () => {
      const appId = Number(btn.dataset.appid);
      const item = apps.find((x) => x.application.id === appId);
      const revRes = await form.loadRevisionRequest(appId);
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

  document.querySelectorAll(".js-typo-form").forEach((typoForm) => {
    typoForm.addEventListener("submit", async (e) => {
      e.preventDefault();
      const fd = new FormData(typoForm);
      const res = await apiRequest("/api/applicant/typos", {
        method: "POST",
        body: {
          patent_id: Number(typoForm.dataset.patentid),
          field_name: fd.get("field_name"),
          expected_value: fd.get("expected_value"),
          typo_description: fd.get("typo_description"),
        },
      });
      if (res.ok) {
        form.showSubmissionResult(res.data.message);
        await renderApplicantDashboard(root, user, form, onNavigate);
      } else {
        form.showValidationErrors(extractApiError(res));
      }
    });
  });
}

async function renderRevisionForm(container, app, revReq, requiredDocs, form, onSubmitted) {
  const allDivsRes = await apiRequest("/api/divisions");
  const divisions = allDivsRes.ok ? allDivsRes.data : [];
  const docTypeOptions = requiredDocs
    .map((d) => `<option value="${escapeHtml(d.doc_type)}">${escapeHtml(d.label)}</option>`)
    .join("");

  container.innerHTML = `
    <div class="card">
      <h2>Доработка заявления #${app.id}</h2>
      <p class="alert alert-warn">Замечания инспектора (#${revReq.id}): ${escapeHtml(revReq.required_changes)}</p>
      <form id="revision-submit-form">
        <div class="form-grid">
          <div class="field form-full">
            <label for="rev-division">Подразделение</label>
            <select id="rev-division">
              ${divisions
                .map(
                  (d) =>
                    `<option value="${d.id}" ${d.id === app.division_id ? "selected" : ""}>${escapeHtml(d.division_type)}: ${escapeHtml(d.name)} (${escapeHtml(d.address)})</option>`
                )
                .join("")}
            </select>
          </div>
          <div class="field">
            <label for="rev-entry">Дата въезда</label>
            <input id="rev-entry" type="date" value="${escapeHtml(app.entry_date)}" required>
          </div>
          <div class="field">
            <label for="rev-stay">Адрес пребывания</label>
            <input id="rev-stay" value="${escapeHtml(app.stay_address)}" required>
          </div>
          <div class="field">
            <label for="rev-series">Серия паспорта</label>
            <input id="rev-series" value="${escapeHtml(app.passport_series)}" required>
          </div>
          <div class="field">
            <label for="rev-number">Номер паспорта</label>
            <input id="rev-number" value="${escapeHtml(app.passport_number)}" required>
          </div>
          <div class="field form-full">
            <label for="rev-comment">Комментарий заявителя</label>
            <input id="rev-comment" placeholder="Что исправлено">
          </div>
        </div>
        <h3 style="margin-top:16px">Дополнительные / исправленные документы</h3>
        <div id="rev-docs-list"></div>
        <div class="actions">
          <button type="button" class="btn btn-secondary btn-sm" id="btn-add-rev-doc">+ Добавить документ</button>
          <button type="submit" class="btn btn-primary">Отправить доработку</button>
        </div>
      </form>
    </div>
  `;

  const addDocRow = () => {
    const row = document.createElement("div");
    row.className = "doc-row js-rev-doc-row";
    row.innerHTML = `
      <div class="field">
        <label>Тип документа</label>
        <select class="js-rev-type">${docTypeOptions}</select>
      </div>
      <div class="field">
        <label>Файл</label>
        <input type="file" class="js-rev-file">
      </div>
    `;
    document.getElementById("rev-docs-list").appendChild(row);
  };

  addDocRow();
  document.getElementById("btn-add-rev-doc").addEventListener("click", addDocRow);

  document.getElementById("revision-submit-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const newDocs = [];
    for (const row of document.querySelectorAll(".js-rev-doc-row")) {
      const file = row.querySelector(".js-rev-file").files?.[0];
      if (file) {
        newDocs.push({
          doc_type: row.querySelector(".js-rev-type").value,
          file_name: file.name,
          content_base64: await readFileAsBase64(file),
        });
      }
    }

    const res = await form.submitRevision(app.id, {
      revision_request_id: revReq.id,
      updated_division_id: Number(document.getElementById("rev-division").value),
      updated_entry_date: document.getElementById("rev-entry").value,
      updated_stay_address: document.getElementById("rev-stay").value,
      updated_passport_series: document.getElementById("rev-series").value,
      updated_passport_number: document.getElementById("rev-number").value,
      applicant_comment: document.getElementById("rev-comment").value,
      new_documents: newDocs,
    });
    if (res.ok) {
      container.innerHTML = "";
      await onSubmitted();
    }
  });
}
