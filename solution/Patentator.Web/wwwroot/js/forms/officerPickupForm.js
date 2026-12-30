import { apiRequest, escapeHtml, extractApiError } from "../apiClient.js";
import { formatDateRu, formatDateTimeRu } from "../labels.js";

export function renderOfficerPickupForm(container, card, form, reloadDashboard) {
  const p = card.patent;
  if (!p) {
    container.innerHTML = "";
    return;
  }

  if (card.is_patent_picked_up) {
    container.innerHTML = `<p class="alert alert-success">Патент ${escapeHtml(p.series)} ${escapeHtml(p.number)} выдан ${escapeHtml(formatDateTimeRu(p.picked_up_at))}. Данные корректны: ${p.is_data_correct ? "да" : "нет"}.</p>`;
    return;
  }

  if (!card.can_record_pickup) {
    container.innerHTML = "";
    return;
  }

  container.innerHTML = `
    <div class="checks">
      <strong>Очная выдача патента ${escapeHtml(p.series)} ${escapeHtml(p.number)} (срок до ${escapeHtml(formatDateRu(p.pickup_deadline))})</strong>
      <label class="check-item"><input type="checkbox" id="pickup-verified"> Заявитель очно сверил персональные данные</label>
      <label class="check-item"><input type="checkbox" id="pickup-correct"> Персональные данные в патенте корректны</label>
    </div>
    <div class="actions">
      <button type="button" class="btn btn-primary" id="btn-pickup" data-patentid="${p.id}">Зафиксировать выдачу</button>
    </div>
  `;

  document.getElementById("btn-pickup")?.addEventListener("click", async (e) => {
    const patentId = Number(e.currentTarget.dataset.patentid);
    const res = await apiRequest(`/api/patents/${patentId}/pickup`, {
      method: "POST",
      body: {
        is_verified_by_applicant: document.getElementById("pickup-verified").checked,
        is_data_correct: document.getElementById("pickup-correct").checked,
      },
    });
    if (await form.handleUnauthorized(res)) return;
    if (res.ok) {
      form.showSubmissionResult(res.data.message);
      await reloadDashboard();
    } else {
      form.showValidationErrors(extractApiError(res));
    }
  });
}
