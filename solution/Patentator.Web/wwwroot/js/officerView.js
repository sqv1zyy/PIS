import { apiRequest, escapeHtml, extractApiError } from "./apiClient.js";
import {
  formatDateRu,
  formatDateTimeRu,
  translateDocType,
  translateStatus,
  translateTypoField,
} from "./labels.js";

let selectedAppId = null;

export function clearOfficerViewState() {
  selectedAppId = null;
}

export async function renderOfficerDashboard(root, user, form) {
  const [queueRes, typosRes] = await Promise.all([
    apiRequest("/api/officer/queue"),
    apiRequest("/api/officer/typos"),
  ]);

  if (!queueRes.ok) {
    form.showValidationErrors(extractApiError(queueRes, "Не удалось загрузить очередь подразделения."));
    return;
  }

  const queue = queueRes.data || [];
  const typos = typosRes.ok ? typosRes.data : [];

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
            <td><button class="btn btn-sm btn-primary js-open-app" data-id="${q.application_id}">Открыть карточку</button></td>
          </tr>`
        )
        .join("")
    : `<tr><td colspan="6" class="muted">Очередь подразделения пуста.</td></tr>`;

  const typosHtml = typos.length
    ? typos
        .map(
          (t) => `
          <div class="card">
            <h4>Обращение об опечатке #${t.id} (патент #${t.patent_id})</h4>
            <p>Поле «<strong>${escapeHtml(translateTypoField(t.field_name))}</strong>»: «${escapeHtml(t.current_value)}» → <strong>«${escapeHtml(t.expected_value)}»</strong></p>
            <p class="muted">${escapeHtml(t.typo_description)}</p>
            <div class="field">
              <label>Комментарий инспектора</label>
              <input id="typo-comment-${t.id}" placeholder="Решение по опечатке">
            </div>
            <div class="actions">
              <button class="btn btn-success btn-sm js-resolve-typo" data-id="${t.id}" data-approved="true">Одобрить и исправить</button>
              <button class="btn btn-danger btn-sm js-resolve-typo" data-id="${t.id}" data-approved="false">Отклонить</button>
            </div>
          </div>`
        )
        .join("")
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

  document.querySelectorAll(".js-open-app").forEach((btn) => {
    btn.addEventListener("click", async () => {
      selectedAppId = Number(btn.dataset.id);
      await loadAndRenderCard(document.getElementById("officer-card-box"), selectedAppId, form, () =>
        renderOfficerDashboard(root, user, form)
      );
    });
  });

  document.querySelectorAll(".js-resolve-typo").forEach((btn) => {
    btn.addEventListener("click", async () => {
      const typoId = Number(btn.dataset.id);
      const isApproved = btn.dataset.approved === "true";
      const comment = document.getElementById(`typo-comment-${typoId}`).value;
      const res = await apiRequest(`/api/typos/${typoId}/resolution`, {
        method: "POST",
        body: { is_approved: isApproved, comment },
      });
      if (res.ok) {
        form.showSubmissionResult(res.data.message);
        await renderOfficerDashboard(root, user, form);
      } else {
        form.showValidationErrors(extractApiError(res));
      }
    });
  });

  if (selectedAppId !== null) {
    await loadAndRenderCard(document.getElementById("officer-card-box"), selectedAppId, form, () =>
      renderOfficerDashboard(root, user, form)
    );
  }
}

async function loadAndRenderCard(container, appId, form, reloadDashboard) {
  const res = await apiRequest(`/api/officer/applications/${appId}`);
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
          <a href="${escapeHtml(d.file_url)}" target="_blank">${escapeHtml(translateDocType(d.doc_type))}: ${escapeHtml(d.file_name)}</a>
          <div>${d.is_verified ? '<span class="badge badge-verified">Проверен</span>' : '<span class="badge badge-pending">Не проверен</span>'}</div>
        </div>
        <div class="actions" style="margin-top:0">
          <button class="btn btn-sm btn-success js-verify-doc" data-docid="${d.id}" data-verified="true">Подтвердить</button>
          <button class="btn btn-sm btn-secondary js-verify-doc" data-docid="${d.id}" data-verified="false">Снять отметку</button>
        </div>
      </div>`
    )
    .join("");

  let actionsHtml = "";
  if (a.current_status === "SUBMITTED") {
    actionsHtml = `<button class="btn btn-primary" id="btn-start-review">Взять заявление на проверку</button>`;
  } else if (a.current_status === "UNDER_REVIEW") {
    actionsHtml = `
      <div class="field">
        <label for="officer-comment">Комментарий (обязателен для доработки / отказа)</label>
        <input id="officer-comment" placeholder="Укажите причину или требуемые исправления">
      </div>
      <div class="actions">
        <button class="btn btn-success" id="btn-approve">Одобрить и сформировать патент</button>
        <button class="btn btn-warn" id="btn-revision">Запросить доработку</button>
        <button class="btn btn-danger" id="btn-reject">Отказать</button>
      </div>`;
  } else if (a.current_status === "APPROVED" && c.patent) {
    const p = c.patent;
    actionsHtml = p.picked_up_at
      ? `<p class="alert alert-success">Патент ${escapeHtml(p.series)} ${escapeHtml(p.number)} выдан ${escapeHtml(formatDateTimeRu(p.picked_up_at))}. Данные корректны: ${p.is_data_correct ? "да" : "нет"}.</p>`
      : `<div class="checks">
           <strong>Очная выдача патента ${escapeHtml(p.series)} ${escapeHtml(p.number)} (срок до ${escapeHtml(formatDateRu(p.pickup_deadline))})</strong>
           <label class="check-item"><input type="checkbox" id="pickup-verified"> Заявитель очно сверил персональные данные</label>
           <label class="check-item"><input type="checkbox" id="pickup-correct"> Персональные данные в патенте корректны</label>
         </div>
         <div class="actions">
           <button class="btn btn-primary" id="btn-pickup" data-patentid="${p.id}">Зафиксировать выдачу</button>
         </div>`;
  }

  container.innerHTML = `
    <div class="card">
      <h3>Карточка заявления #${a.id} <span class="badge badge-${escapeHtml(a.current_status).toLowerCase()}">${escapeHtml(translateStatus(a.current_status))}</span></h3>
      <div class="kv-grid">
        <div class="kv-box"><div class="kv-label">Заявитель</div><div class="kv-value">${escapeHtml(c.applicant_profile.full_name)}</div></div>
        <div class="kv-box"><div class="kv-label">Гражданство</div><div class="kv-value">${escapeHtml(c.applicant_profile.citizenship)}</div></div>
        <div class="kv-box"><div class="kv-label">Паспорт</div><div class="kv-value">${escapeHtml(a.passport_series)} ${escapeHtml(a.passport_number)}</div></div>
        <div class="kv-box"><div class="kv-label">Адрес пребывания</div><div class="kv-value">${escapeHtml(a.stay_address)}</div></div>
        <div class="kv-box"><div class="kv-label">Платёж НДФЛ</div><div class="kv-value">${escapeHtml(c.payment.receipt_number)} (${escapeHtml(c.payment.amount)} ₽)</div></div>
      </div>
      <h4>Приложенные документы</h4>
      ${docsHtml}
      <div class="actions" style="display:block">${actionsHtml}</div>
    </div>
  `;

  container.querySelectorAll(".js-verify-doc").forEach((btn) => {
    btn.addEventListener("click", async () => {
      const res = await apiRequest(`/api/documents/${btn.dataset.docid}/verification`, {
        method: "POST",
        body: { is_verified: btn.dataset.verified === "true" },
      });
      if (res.ok) {
        form.showSubmissionResult(res.data.message);
        await reloadDashboard();
      } else {
        form.showValidationErrors(extractApiError(res));
      }
    });
  });

  document.getElementById("btn-start-review")?.addEventListener("click", async () => {
    const res = await apiRequest(`/api/applications/${a.id}/reviews`, { method: "POST" });
    if (res.ok) {
      form.showSubmissionResult(res.data.message);
      await reloadDashboard();
    } else {
      form.showValidationErrors(extractApiError(res));
    }
  });

  const sendDecision = async (decision) => {
    const comment = document.getElementById("officer-comment")?.value || "";
    const res = await apiRequest(`/api/applications/${a.id}/decisions`, {
      method: "POST",
      body: { decision, comment },
    });
    if (res.ok) {
      form.showSubmissionResult(res.data.message);
      await reloadDashboard();
    } else {
      form.showValidationErrors(extractApiError(res));
    }
  };

  document.getElementById("btn-approve")?.addEventListener("click", () => sendDecision("APPROVED"));
  document.getElementById("btn-revision")?.addEventListener("click", () => sendDecision("NEEDS_REVISION"));
  document.getElementById("btn-reject")?.addEventListener("click", () => sendDecision("REJECTED"));

  document.getElementById("btn-pickup")?.addEventListener("click", async (e) => {
    const patentId = Number(e.currentTarget.dataset.patentid);
    const res = await apiRequest(`/api/patents/${patentId}/pickup`, {
      method: "POST",
      body: {
        is_verified_by_applicant: document.getElementById("pickup-verified").checked,
        is_data_correct: document.getElementById("pickup-correct").checked,
      },
    });
    if (res.ok) {
      form.showSubmissionResult(res.data.message);
      await reloadDashboard();
    } else {
      form.showValidationErrors(extractApiError(res));
    }
  });
}
