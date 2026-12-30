import { apiRequest, escapeHtml, extractApiError } from "../apiClient.js";
import { translateStatus } from "../labels.js";

export async function renderBankCheckoutView(root, form, externalTxId, onDone) {
  const res = await apiRequest(`/api/bank/sessions/${encodeURIComponent(externalTxId)}`);
  if (await form.handleUnauthorized(res)) {
    return;
  }
  if (!res.ok) {
    root.innerHTML = `
      <div class="auth-wrap">
        <div class="card">
          <h1>Учебный платёжный шлюз</h1>
          <p class="alert alert-error">${escapeHtml(extractApiError(res))}</p>
          <div class="actions">
            <a class="btn btn-secondary" href="/#/applicant">Вернуться в кабинет заявителя</a>
          </div>
        </div>
      </div>
    `;
    return;
  }

  const s = res.data;
  root.innerHTML = `
    <div class="auth-wrap">
      <div class="card">
        <h1>Учебный банк — оплата НДФЛ</h1>
        <div class="kv-grid">
          <div class="kv-box"><div class="kv-label">Операция</div><div class="kv-value">${escapeHtml(s.external_tx_id)}</div></div>
          <div class="kv-box"><div class="kv-label">Сумма к оплате</div><div class="kv-value">${escapeHtml(s.amount)} ₽</div></div>
          <div class="kv-box"><div class="kv-label">Статус в банке</div><div class="kv-value">${escapeHtml(translateStatus(s.status, "payment"))}</div></div>
        </div>
        ${
          s.can_complete
            ? `<div class="actions">
                 <button type="button" class="btn btn-success" id="btn-bank-pay">Провести оплату в банке</button>
               </div>
               <p class="muted">Решение о проведении платежа и формирование квитанции выполняются сервером банка.</p>`
            : `<p class="muted">Сессия уже завершена (${escapeHtml(translateStatus(s.status, "payment"))}).</p>`
        }
        <div class="actions">
          <a class="btn btn-secondary" href="/#/applicant">Вернуться в кабинет заявителя</a>
        </div>
      </div>
    </div>
  `;

  document.getElementById("btn-bank-pay")?.addEventListener("click", async () => {
    const comp = await apiRequest(`/api/bank/sessions/${encodeURIComponent(externalTxId)}/completion`, {
      method: "POST",
    });
    if (await form.handleUnauthorized(comp)) {
      return;
    }
    if (!comp.ok) {
      form.showValidationErrors(extractApiError(comp));
      return;
    }
    const conf = await form.confirmNdflPayment(s.payment_id);
    if (conf.status === 401) {
      return;
    }
    await onDone();
  });
}
