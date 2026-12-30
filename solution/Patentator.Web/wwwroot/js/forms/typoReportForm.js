import { apiRequest, extractApiError } from "../apiClient.js";

export function renderTypoReportFormMarkup(patentId) {
  return `
    <form class="js-typo-form" data-patentid="${patentId}">
      <h4>Сообщить об опечатке (п. 6.3)</h4>
      <div class="form-grid">
        <div class="field">
          <label>Поле с опечаткой</label>
          <select name="field_name">
            <option value="full_name">ФИО</option>
            <option value="birth_date">Дата рождения (ГГГГ-ММ-ДД)</option>
            <option value="citizenship">Гражданство</option>
            <option value="passport_data">Паспортные данные</option>
            <option value="territory">Территория действия</option>
          </select>
        </div>
        <div class="field">
          <label>Правильное значение</label>
          <input name="expected_value" required>
        </div>
        <div class="field form-full">
          <label>Описание</label>
          <input name="typo_description" placeholder="Что именно указано неверно">
        </div>
      </div>
      <div class="actions">
        <button type="submit" class="btn btn-secondary btn-sm">Отправить обращение</button>
      </div>
    </form>
  `;
}

export function bindTypoReportForms(root, form, onSubmitted) {
  root.querySelectorAll(".js-typo-form").forEach((typoForm) => {
    typoForm.addEventListener("submit", async (e) => {
      e.preventDefault();
      const fd = new FormData(typoForm);
      const res = await apiRequest("/api/applicant/typos", {
        method: "POST",
        body: {
          patent_id: Number(typoForm.dataset.patentid),
          field_name: fd.get("field_name"),
          expected_value: fd.get("expected_value"),
          typo_description: fd.get("typo_description"),
        },
      });
      if (await form.handleUnauthorized(res)) {
        return;
      }
      if (res.ok) {
        form.showSubmissionResult(res.data.message);
        await onSubmitted();
      } else {
        form.showValidationErrors(extractApiError(res));
      }
    });
  });
}
