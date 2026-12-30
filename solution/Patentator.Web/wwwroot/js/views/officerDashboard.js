import { apiRequest, escapeHtml, extractApiError } from "../apiClient.js";
import { buildDocTypeLabels, formatDateRu, translateDocType, translateStatus } from "../labels.js";
import { renderOfficerDecisionForm } from "../forms/officerDecisionForm.js";
import { renderOfficerPickupForm } from "../forms/officerPickupForm.js";
import { bindOfficerTypoCards, renderOfficerTypoCardMarkup } from "../forms/officerTypoCard.js";

let selectedAppId = null;

export function clearOfficerViewState() {
  selectedAppId = null;
}

export async function renderOfficerDashboard(root, user, form) {
  const [queueRes, typosRes, reqDocsRes] = await Promise.all([
    apiRequest("/api/officer/queue"),
    apiRequest("/api/officer/typos"),
    apiRequest("/api/required-documents"),
  ]);

  if (await form.handleUnauthorized(queueRes) || await form.handleUnauthorized(typosRes)) {
    return;
  }

  if (!queueRes.ok) {
    form.showValidationErrors(extractApiError(queueRes, "Не удалось загрузить очередь подразделения."));
    return;
  }

  const queue = queueRes.data || [];
  const typos = typosRes.ok ? typosRes.data : [];
  const docTypeLabels = buildDocTypeLabels(reqDocsRes.ok ? reqDocsRes.data : []);
  const loadErrors = [];
  if (!typosRes.ok) loadErrors.push("обращения об опечатках");
  if (!reqDocsRes.ok) loadErrors.push("перечень типов документов");
  if (loadErrors.length) {
    form.showValidationErrors(`Не удалось загрузить: ${loadErrors.join(", ")}.`);
  }

  const queueRows = queue.length
    ? queue
        .map(
          (q) => `
          <tr>
            <td>#${q.application_id}</td>
            <td>${escapeHtml(q.applicant_full_name)}</td>
            <td>${escapeHtml(q.citizenship)}</td>
            <td>${escapeHtml(formatDateRu(q.submission_deadline))} ${q.is_overdue ? '<span class="badge badge-overdue">Просрочка</span>' : ""}</td>
            <td><span class="badge badge-${escapeHtml(q.status).toLowerCase()}">${escapeHtml(translateStatus(q.status))}</span></td>
            <td><button type="button" class="btn btn-sm btn-primary js-open-app" data-id="${q.application_id}">Открыть карточку</button></td>
          </tr>`
        )
        .join("")
    : `<tr><td colspan="6" class="muted">Очередь подразделения пуста.</td></tr>`;

  const typosHtml = typos.length
    ? typos.map((t) => renderOfficerTypoCardMarkup(t)).join("")
    : `<div class="card"><p class="muted">Открытых обращений об опечатках нет.</p></div>`;

  root.innerHTML = `
    <div class="card">
      <h1>Кабинет инспектора: ${escapeHtml(user.full_name)}</h1>
      <p class="muted">Подразделение #${escapeHtml(user.division_id)} — отображаются только заявки и опечатки вашего подразделения.</p>
    </div>

    <div class="card">
      <h2>Очередь заявлений</h2>
      <div class="table-wrap">
        <table>
          <thead><tr><th>ID</th><th>Заявитель</th><th>Гражданство</th><th>Крайний срок</th><th>Статус</th><th></th></tr></thead>
          <tbody>${queueRows}</tbody>
        </table>
      </div>
    </div>

    <div id="officer-card-box"></div>

    <h2>Открытые обращения об опечатках</h2>
    ${typosHtml}
  `;

  const reload = () => renderOfficerDashboard(root, user, form);

  document.querySelectorAll(".js-open-app").forEach((btn) => {
    btn.addEventListener("click", async () => {
      selectedAppId = Number(btn.dataset.id);
      await loadAndRenderCard(document.getElementById("officer-card-box"), selectedAppId, docTypeLabels, form, reload);
    });
  });

  bindOfficerTypoCards(root, form, reload);

  if (selectedAppId !== null) {
    await loadAndRenderCard(document.getElementById("officer-card-box"), selectedAppId, docTypeLabels, form, reload);
  }
}

async function loadAndRenderCard(container, appId, docTypeLabels, form, reloadDashboard) {
  const res = await apiRequest(`/api/officer/applications/${appId}`);
  if (await form.handleUnauthorized(res)) {
    return;
  }
  if (!res.ok) {
    selectedAppId = null;
    container.innerHTML = "";
    form.showValidationErrors(extractApiError(res, "Заявление недоступно."));
    return;
  }

  const c = res.data;
  const a = c.application;
  const docsHtml = (c.documents || [])
    .map(
      (d) => `
      <div class="doc-row">
        <div>
          <a href="${escapeHtml(d.file_url)}" target="_blank">${escapeHtml(translateDocType(d.doc_type, docTypeLabels))}: ${escapeHtml(d.file_name)}</a>
          <div>${d.is_verified ? '<span class="badge badge-verified">Проверен</span>' : '<span class="badge badge-pending">Не проверен</span>'}</div>
        </div>
        ${
          c.can_verify_documents
            ? `<div class="actions" style="margin-top:0">
                 <button type="button" class="btn btn-sm btn-success js-verify-doc" data-docid="${d.id}" data-verified="true">Подтвердить</button>
                 <button type="button" class="btn btn-sm btn-secondary js-verify-doc" data-docid="${d.id}" data-verified="false">Снять отметку</button>
               </div>`
            : ""
        }
      </div>`
    )
    .join("");

  container.innerHTML = `
    <div class="card">
      <h3>Карточка заявления #${a.id} <span class="badge badge-${escapeHtml(a.current_status).toLowerCase()}">${escapeHtml(translateStatus(a.current_status))}</span> ${a.is_overdue ? '<span class="badge badge-overdue">Просрочка</span>' : ""}</h3>
      <div class="kv-grid">
        <div class="kv-box"><div class="kv-label">Заявитель</div><div class="kv-value">${escapeHtml(c.applicant_profile.full_name)}</div></div>
        <div class="kv-box"><div class="kv-label">Гражданство</div><div class="kv-value">${escapeHtml(c.applicant_profile.citizenship)}</div></div>
        <div class="kv-box"><div class="kv-label">Паспорт</div><div class="kv-value">${escapeHtml(a.passport_series)} ${escapeHtml(a.passport_number)}</div></div>
        <div class="kv-box"><div class="kv-label">Адрес пребывания</div><div class="kv-value">${escapeHtml(a.stay_address)}</div></div>
        <div class="kv-box"><div class="kv-label">Дата въезда</div><div class="kv-value">${escapeHtml(formatDateRu(a.entry_date))}</div></div>
        <div class="kv-box"><div class="kv-label">Крайний срок подачи</div><div class="kv-value">${escapeHtml(formatDateRu(a.submission_deadline))}</div></div>
        <div class="kv-box"><div class="kv-label">Платёж НДФЛ</div><div class="kv-value">${escapeHtml(c.payment.receipt_number)} (${escapeHtml(c.payment.amount)} ₽)</div></div>
      </div>
      <h4>Приложенные документы</h4>
      ${docsHtml}
      <div id="officer-decision-host" class="actions" style="display:block"></div>
      <div id="officer-pickup-host" class="actions" style="display:block"></div>
    </div>
  `;

  container.querySelectorAll(".js-verify-doc").forEach((btn) => {
    btn.addEventListener("click", async () => {
      const verifyRes = await apiRequest(`/api/documents/${btn.dataset.docid}/verification`, {
        method: "PUT",
        body: { is_verified: btn.dataset.verified === "true" },
      });
      if (await form.handleUnauthorized(verifyRes)) return;
      if (verifyRes.ok) {
        form.showSubmissionResult(verifyRes.data.message);
        await reloadDashboard();
      } else {
        form.showValidationErrors(extractApiError(verifyRes));
      }
    });
  });

  renderOfficerDecisionForm(document.getElementById("officer-decision-host"), c, form, reloadDashboard);
  renderOfficerPickupForm(document.getElementById("officer-pickup-host"), c, form, reloadDashboard);
}
