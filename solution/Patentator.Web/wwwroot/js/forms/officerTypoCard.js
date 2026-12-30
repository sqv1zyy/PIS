import { apiRequest, escapeHtml, extractApiError } from "../apiClient.js";
import { translateTypoField } from "../labels.js";

export function renderOfficerTypoCardMarkup(t) {
  return `
    <div class="card">
      <h4>Обращение об опечатке #${t.id} (патент #${t.patent_id})</h4>
      <p>Поле «<strong>${escapeHtml(translateTypoField(t.field_name))}</strong>»: «${escapeHtml(t.current_value)}» → <strong>«${escapeHtml(t.expected_value)}»</strong></p>
      <p class="muted">${escapeHtml(t.typo_description)}</p>
      <div class="field">
        <label>Комментарий инспектора</label>
        <input id="typo-comment-${t.id}" placeholder="Решение по опечатке">
      </div>
      <div class="actions">
        <button type="button" class="btn btn-success btn-sm js-resolve-typo" data-id="${t.id}" data-approved="true">Одобрить и исправить</button>
        <button type="button" class="btn btn-danger btn-sm js-resolve-typo" data-id="${t.id}" data-approved="false">Отклонить</button>
      </div>
    </div>
  `;
}

export function bindOfficerTypoCards(root, form, reloadDashboard) {
  root.querySelectorAll(".js-resolve-typo").forEach((btn) => {
    btn.addEventListener("click", async () => {
      const typoId = Number(btn.dataset.id);
      const isApproved = btn.dataset.approved === "true";
      const comment = document.getElementById(`typo-comment-${typoId}`).value;
      const res = await apiRequest(`/api/typos/${typoId}/resolution`, {
        method: "POST",
        body: { is_approved: isApproved, comment },
      });
      if (await form.handleUnauthorized(res)) return;
      if (res.ok) {
        form.showSubmissionResult(res.data.message);
        await reloadDashboard();
      } else {
        form.showValidationErrors(extractApiError(res));
      }
    });
  });
}
