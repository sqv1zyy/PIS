import { apiRequest, extractApiError } from "../apiClient.js";

export function renderOfficerDecisionForm(container, card, form, reloadDashboard) {
  const appId = card.application.id;
  if (card.can_start_review) {
    container.innerHTML = `<button type="button" class="btn btn-primary" id="btn-start-review">Взять заявление на проверку</button>`;
    document.getElementById("btn-start-review")?.addEventListener("click", async () => {
      const res = await apiRequest(`/api/applications/${appId}/reviews`, { method: "POST" });
      if (await form.handleUnauthorized(res)) return;
      if (res.ok) {
        form.showSubmissionResult(res.data.message);
        await reloadDashboard();
      } else {
        form.showValidationErrors(extractApiError(res));
      }
    });
    return;
  }

  if (card.can_make_decision) {
    container.innerHTML = `
      <div class="field">
        <label for="officer-comment">Комментарий (обязателен для доработки / отказа)</label>
        <input id="officer-comment" placeholder="Укажите причину или требуемые исправления">
      </div>
      <div class="actions">
        <button type="button" class="btn btn-success" id="btn-approve">Одобрить и сформировать патент</button>
        <button type="button" class="btn btn-warn" id="btn-revision">Запросить доработку</button>
        <button type="button" class="btn btn-danger" id="btn-reject">Отказать</button>
      </div>
    `;

    const sendDecision = async (decision) => {
      const comment = document.getElementById("officer-comment")?.value || "";
      const res = await apiRequest(`/api/applications/${appId}/decisions`, {
        method: "POST",
        body: { decision, comment },
      });
      if (await form.handleUnauthorized(res)) return;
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
    return;
  }

  container.innerHTML = "";
}
