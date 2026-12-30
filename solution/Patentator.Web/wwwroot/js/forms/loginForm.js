import { apiRequest, extractApiError } from "../apiClient.js";

export function renderLoginView(root, form, onAuthenticated) {
  root.innerHTML = `
    <div class="auth-wrap">
      <div class="card">
        <h1>Вход в портал</h1>
        <p class="muted">Сначала нажмите «Запросить SMS-код», затем войдите по номеру телефона и коду (учебный код: <code>123456</code>).</p>
        <form id="login-form">
          <div class="form-grid">
            <div class="field form-full">
              <label for="login-phone">Телефон</label>
              <input id="login-phone" name="phone" value="+79001110001" required>
            </div>
            <div class="field form-full">
              <label for="login-sms">SMS-код</label>
              <input id="login-sms" name="sms_code" value="123456" required>
            </div>
          </div>
          <div class="actions">
            <button type="button" class="btn btn-secondary" id="btn-req-sms-login">Запросить SMS-код</button>
            <button type="submit" class="btn btn-primary">Войти</button>
            <a class="btn btn-secondary" href="#/register">Регистрация заявителя</a>
          </div>
        </form>
        <div class="alert alert-info" style="margin-top:16px">
          Демо-инспекторы из миграции БД: <code>+79001110001</code> (ОВМ УМВД по г. Тюмени) и <code>+79001110002</code> (ФГУП ПВС МВД России).
        </div>
      </div>
    </div>
  `;

  document.getElementById("btn-req-sms-login").addEventListener("click", async () => {
    const phone = document.getElementById("login-phone").value;
    const res = await apiRequest("/api/sms-confirmations", { method: "POST", body: { phone } });
    if (res.ok) form.showSubmissionResult(res.data.message);
    else form.showValidationErrors(extractApiError(res));
  });

  document.getElementById("login-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const phone = document.getElementById("login-phone").value;
    const sms_code = document.getElementById("login-sms").value;
    const res = await apiRequest("/api/sessions", { method: "POST", body: { phone, sms_code } });
    if (!res.ok) {
      form.showValidationErrors(extractApiError(res, "Не удалось войти."));
      return;
    }
    form.clearFlash();
    await onAuthenticated();
  });
}
