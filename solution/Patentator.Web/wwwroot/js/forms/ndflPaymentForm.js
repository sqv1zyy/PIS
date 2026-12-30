import { escapeHtml } from "../apiClient.js";

export function renderNdflPaymentForm(container, rules, access, form, onNavigate) {
  container.innerHTML = `
    <form id="pay-init-form">
      <div class="form-grid">
        <div class="field">
          <label for="pay-months">Количество месяцев (1–${escapeHtml(rules.max_paid_months)})</label>
          <input id="pay-months" type="number" min="1" max="${escapeHtml(rules.max_paid_months)}" value="1" required>
        </div>
      </div>
      <div class="actions">
        <button type="submit" class="btn btn-primary" ${access.can_initiate_payment ? "" : "disabled"}>Создать платёж и перейти в банк</button>
      </div>
    </form>
  `;

  document.getElementById("pay-init-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const months = document.getElementById("pay-months").value;
    const res = await form.initiateNdflPayment(months);
    if (res.ok && res.data.payment_url) {
      await onNavigate(res.data.payment_url);
    }
  });
}
