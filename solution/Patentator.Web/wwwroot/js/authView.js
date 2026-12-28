import { apiRequest, escapeHtml, extractApiError } from "./apiClient.js";
import { translateStatus } from "./labels.js";

export function renderLoginView(root, form, onAuthenticated) {
  root.innerHTML = `
    <div class="auth-wrap">
      <div class="card">
        <h1>Вход в портал</h1>
        <p class="muted">Вход заявителя или инспектора по номеру телефона и SMS-коду (учебный код: <code>123456</code>).</p>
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

export function renderRegisterView(root, form, onAuthenticated) {
  const todayStr = new Date().toISOString().slice(0, 10);
  root.innerHTML = `
    <div class="auth-wrap">
      <div class="card">
        <h1>Регистрация заявителя</h1>
        <p class="muted">Все проверки гражданства, льгот и сроков выполняются сервером после сохранения профиля.</p>
        <form id="register-form">
          <div class="form-grid">
            <div class="field">
              <label for="reg-phone">Телефон</label>
              <input id="reg-phone" name="phone" value="+79990001122" required>
            </div>
            <div class="field">
              <label for="reg-sms">SMS-код</label>
              <input id="reg-sms" name="sms_code" value="123456" required>
            </div>
            <div class="field form-full">
              <label for="reg-fullname">ФИО</label>
              <input id="reg-fullname" name="full_name" required>
            </div>
            <div class="field">
              <label for="reg-birth">Дата рождения</label>
              <input id="reg-birth" name="birth_date" type="date" value="1995-05-10" required>
            </div>
            <div class="field">
              <label for="reg-citizenship">Гражданство</label>
              <input id="reg-citizenship" name="citizenship" value="Узбекистан" required>
            </div>
            <div class="field">
              <label for="reg-series">Серия паспорта</label>
              <input id="reg-series" name="passport_series" value="AA" required>
            </div>
            <div class="field">
              <label for="reg-number">Номер паспорта</label>
              <input id="reg-number" name="passport_number" value="1234567" required>
            </div>
            <div class="field">
              <label for="reg-entry">Дата въезда в РФ</label>
              <input id="reg-entry" name="entry_date" type="date" value="${todayStr}" required>
            </div>
            <div class="field">
              <label for="reg-stay">Адрес пребывания в РФ</label>
              <input id="reg-stay" name="stay_address" value="г. Тюмень, Центральный район, ул. Ленина, д. 1" required>
            </div>
            <div class="field form-full">
              <label>Особые статусы (п. 6.1)</label>
              <div class="checks">
                <label class="check-item"><input type="checkbox" id="reg-hqs"> Высококвалифицированный специалист (ВКС)</label>
                <label class="check-item"><input type="checkbox" id="reg-hqs-fam"> Член семьи ВКС</label>
                <label class="check-item"><input type="checkbox" id="reg-res"> Участник программы переселения соотечественников</label>
                <label class="check-item"><input type="checkbox" id="reg-res-fam"> Член семьи участника программы переселения</label>
              </div>
            </div>
          </div>
          <div class="actions">
            <button type="button" class="btn btn-secondary" id="btn-req-sms-reg">Запросить SMS-код</button>
            <button type="submit" class="btn btn-primary">Зарегистрироваться</button>
            <a class="btn btn-secondary" href="#/login">Уже есть аккаунт</a>
          </div>
        </form>
      </div>
    </div>
  `;

  document.getElementById("btn-req-sms-reg").addEventListener("click", async () => {
    const phone = document.getElementById("reg-phone").value;
    const res = await apiRequest("/api/sms-confirmations", { method: "POST", body: { phone } });
    if (res.ok) form.showSubmissionResult(res.data.message);
    else form.showValidationErrors(extractApiError(res));
  });

  document.getElementById("register-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const payload = {
      phone: document.getElementById("reg-phone").value,
      sms_code: document.getElementById("reg-sms").value,
      full_name: document.getElementById("reg-fullname").value,
      birth_date: document.getElementById("reg-birth").value,
      citizenship: document.getElementById("reg-citizenship").value,
      passport_series: document.getElementById("reg-series").value,
      passport_number: document.getElementById("reg-number").value,
      entry_date: document.getElementById("reg-entry").value,
      stay_address: document.getElementById("reg-stay").value,
      is_hqs: document.getElementById("reg-hqs").checked,
      is_hqs_family: document.getElementById("reg-hqs-fam").checked,
      is_resettlement: document.getElementById("reg-res").checked,
      is_resettlement_family: document.getElementById("reg-res-fam").checked,
    };
    const res = await apiRequest("/api/users", { method: "POST", body: payload });
    if (!res.ok) {
      form.showValidationErrors(extractApiError(res, "Ошибка регистрации."));
      return;
    }
    form.clearFlash();
    await onAuthenticated();
  });
}

export async function renderBankCheckoutView(root, form, externalTxId, onDone) {
  const res = await apiRequest(`/api/bank/sessions/${encodeURIComponent(externalTxId)}`);
  if (!res.ok) {
    root.innerHTML = `<div class="card"><h1>Учебный платёжный шлюз</h1><p class="alert alert-error">${escapeHtml(extractApiError(res))}</p></div>`;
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
          s.status === "PENDING"
            ? `<div class="actions">
                 <button class="btn btn-success" id="btn-bank-approve">Подтвердить оплату</button>
                 <button class="btn btn-danger" id="btn-bank-reject">Отклонить оплату</button>
               </div>`
            : `<p class="muted">Сессия уже завершена (${escapeHtml(translateStatus(s.status, "payment"))}).</p>`
        }
        <div class="actions">
          <a class="btn btn-secondary" href="#/applicant">Вернуться в кабинет заявителя</a>
        </div>
      </div>
    </div>
  `;

  const complete = async (approved) => {
    const comp = await apiRequest(`/api/bank/sessions/${encodeURIComponent(externalTxId)}/completion`, {
      method: "POST",
      body: { approved },
    });
    if (!comp.ok) {
      form.showValidationErrors(extractApiError(comp));
      return;
    }
    if (approved) {
      await form.confirmNdflPayment(s.payment_id);
    } else {
      await form.confirmNdflPayment(s.payment_id);
    }
    await onDone();
  };

  document.getElementById("btn-bank-approve")?.addEventListener("click", () => complete(true));
  document.getElementById("btn-bank-reject")?.addEventListener("click", () => complete(false));
}
