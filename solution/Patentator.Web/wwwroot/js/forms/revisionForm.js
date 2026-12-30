import { apiRequest, escapeHtml, readFileAsBase64 } from "../apiClient.js";

export async function renderRevisionForm(container, app, revReq, requiredDocs, form, onSubmitted) {
  const docTypeOptions = requiredDocs
    .map((d) => `<option value="${escapeHtml(d.doc_type)}">${escapeHtml(d.label)}</option>`)
    .join("");

  container.innerHTML = `
    <div class="card">
      <h2>Доработка заявления #${app.id}</h2>
      <p class="alert alert-warn">Замечания инспектора (#${revReq.id}): ${escapeHtml(revReq.required_changes)}</p>
      <form id="revision-submit-form">
        <div class="form-grid">
          <div class="field">
            <label for="rev-entry">Дата въезда</label>
            <input id="rev-entry" type="date" value="${escapeHtml(app.entry_date)}" required>
          </div>
          <div class="field">
            <label for="rev-stay">Адрес пребывания</label>
            <div class="actions" style="margin-top:0">
              <input id="rev-stay" value="${escapeHtml(app.stay_address)}" required style="flex:1">
              <button type="button" class="btn btn-secondary btn-sm" id="btn-rev-match-divisions">Подобрать подразделения</button>
            </div>
          </div>
          <div class="field form-full">
            <label for="rev-division">Подразделение МВД / ПВС</label>
            <select id="rev-division" required></select>
          </div>
          <div class="field">
            <label for="rev-series">Серия паспорта</label>
            <input id="rev-series" value="${escapeHtml(app.passport_series)}" required>
          </div>
          <div class="field">
            <label for="rev-number">Номер паспорта</label>
            <input id="rev-number" value="${escapeHtml(app.passport_number)}" required>
          </div>
          <div class="field form-full">
            <label for="rev-comment">Комментарий заявителя</label>
            <input id="rev-comment" placeholder="Что исправлено">
          </div>
        </div>
        <h3 style="margin-top:16px">Дополнительные / исправленные документы</h3>
        <div id="rev-docs-list"></div>
        <div class="actions">
          <button type="button" class="btn btn-secondary btn-sm" id="btn-add-rev-doc">+ Добавить документ</button>
          <button type="submit" class="btn btn-primary">Отправить доработку</button>
        </div>
      </form>
    </div>
  `;

  const loadMatchingDivisions = async () => {
    const stay = document.getElementById("rev-stay").value;
    const divRes = await apiRequest(`/api/divisions?stay_address=${encodeURIComponent(stay)}`);
    const select = document.getElementById("rev-division");
    if (!divRes.ok || !divRes.data.length) {
      select.innerHTML = `<option value="">Нет обслуживающих подразделений для этого адреса</option>`;
      return;
    }
    select.innerHTML = divRes.data
      .map(
        (d) =>
          `<option value="${d.id}" ${d.id === app.division_id ? "selected" : ""}>${escapeHtml(d.division_type)}: ${escapeHtml(d.name)} (${escapeHtml(d.address)})</option>`
      )
      .join("");
  };

  await loadMatchingDivisions();
  document.getElementById("btn-rev-match-divisions").addEventListener("click", loadMatchingDivisions);
  document.getElementById("rev-stay").addEventListener("change", loadMatchingDivisions);

  const addDocRow = () => {
    const row = document.createElement("div");
    row.className = "doc-row js-rev-doc-row";
    row.innerHTML = `
      <div class="field">
        <label>Тип документа</label>
        <select class="js-rev-type">${docTypeOptions}</select>
      </div>
      <div class="field">
        <label>Файл</label>
        <input type="file" class="js-rev-file">
      </div>
    `;
    document.getElementById("rev-docs-list").appendChild(row);
  };

  addDocRow();
  document.getElementById("btn-add-rev-doc").addEventListener("click", addDocRow);

  document.getElementById("revision-submit-form").addEventListener("submit", async (e) => {
    e.preventDefault();
    const newDocs = [];
    for (const row of document.querySelectorAll(".js-rev-doc-row")) {
      const file = row.querySelector(".js-rev-file").files?.[0];
      if (file) {
        newDocs.push({
          doc_type: row.querySelector(".js-rev-type").value,
          file_name: file.name,
          content_base64: await readFileAsBase64(file),
        });
      }
    }

    const res = await form.submitRevision(app.id, {
      revision_request_id: revReq.id,
      updated_division_id: Number(document.getElementById("rev-division").value),
      updated_entry_date: document.getElementById("rev-entry").value,
      updated_stay_address: document.getElementById("rev-stay").value,
      updated_passport_series: document.getElementById("rev-series").value,
      updated_passport_number: document.getElementById("rev-number").value,
      applicant_comment: document.getElementById("rev-comment").value,
      new_documents: newDocs,
    });
    if (res.ok) {
      container.innerHTML = "";
      await onSubmitted();
    }
  });
}
