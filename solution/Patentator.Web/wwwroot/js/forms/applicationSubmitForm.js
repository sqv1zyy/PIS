import { apiRequest, escapeHtml, readFileAsBase64 } from "../apiClient.js";

export async function renderApplicationSubmitForm(container, user, access, form, onSubmitted) {
  const usablePayments = access.usable_payments || [];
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

  container.innerHTML = `
    <form id="submit-app-form">
      <div class="form-grid">
        <div class="field">
          <label for="app-payment">Подтверждённый платёж НДФЛ</label>
          <select id="app-payment" required>
            ${
              usablePayments.length
                ? usablePayments
                    .map(
                      (p) =>
                        `<option value="${p.id}">Платёж #${p.id} — ${escapeHtml(p.receipt_number)} (${escapeHtml(p.amount)} ₽)</option>`
                    )
                    .join("")
                : `<option value="">Нет свободных подтверждённых платежей</option>`
            }
          </select>
        </div>
        <div class="field">
          <label for="app-entry">Дата въезда в РФ</label>
          <input id="app-entry" type="date" value="${escapeHtml(user.entry_date)}" readonly required>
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
        <button type="submit" class="btn btn-primary" ${access.can_submit_application ? "" : "disabled"}>Подать заявление</button>
      </div>
    </form>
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
      .map(
        (d) =>
          `<option value="${d.id}">${escapeHtml(d.division_type)}: ${escapeHtml(d.name)} (${escapeHtml(d.address)})</option>`
      )
      .join("");
  };

  await loadDivisions();
  document.getElementById("btn-match-divisions").addEventListener("click", loadDivisions);
  document.getElementById("app-stay").addEventListener("change", loadDivisions);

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
      await onSubmitted();
    }
  });
}
