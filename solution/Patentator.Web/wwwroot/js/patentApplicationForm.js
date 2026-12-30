import { apiRequest, escapeHtml, extractApiError } from "./apiClient.js";
import { formatDateRu, translateStatus } from "./labels.js";

/**
 * Экранный компонент формы заявления (PatentApplicationForm из classes.md и class_sequence.md).
 * Никакой бизнес-валидации или расчётов на клиенте — только формирование команд и отправка на API.
 */
export class PatentApplicationForm {
  constructor(flashContainer, onUnauthorized = null) {
    this.flashContainer = flashContainer;
    this.onUnauthorized = onUnauthorized;
    this.command = null;
  }

  async handleUnauthorized(res) {
    if (res && res.status === 401) {
      this.showValidationErrors(extractApiError(res, "Сеанс истек. Войдите снова."));
      if (typeof this.onUnauthorized === "function") {
        await this.onUnauthorized();
      }
      return true;
    }
    return false;
  }

  async initiateNdflPayment(paidMonthsCount) {
    const res = await apiRequest("/api/applicant/payments", {
      method: "POST",
      body: { paid_months_count: Number(paidMonthsCount) },
    });
    if (await this.handleUnauthorized(res)) return res;
    if (!res.ok) {
      this.showValidationErrors(extractApiError(res, "Не удалось создать платёжную сессию."));
    }
    return res;
  }

  async confirmNdflPayment(paymentId) {
    const res = await apiRequest(`/api/applicant/payments/${paymentId}/confirmation`, {
      method: "POST",
    });
    if (await this.handleUnauthorized(res)) return res;
    if (!res.ok) {
      this.showValidationErrors(extractApiError(res, "Платёж ещё не подтверждён банком."));
    } else {
      this.showSubmissionResult(`Платёж #${res.data.payment_id} подтверждён. Квитанция: ${res.data.receipt_number}`);
    }
    return res;
  }

  async loadRevisionRequest(appId) {
    const res = await apiRequest(`/api/applicant/applications/${appId}/revision-request`);
    await this.handleUnauthorized(res);
    return res;
  }

  async submitApplication(command) {
    this.command = command;
    const res = await apiRequest("/api/applicant/applications", {
      method: "POST",
      body: command,
    });
    if (await this.handleUnauthorized(res)) return res;
    if (res.ok) {
      const overdueNote = res.data.is_overdue ? " (зафиксировано нарушение срока подачи)" : "";
      this.showSubmissionResult(`Заявление #${res.data.application_id} подано. Срок: ${formatDateRu(res.data.due_date)}${overdueNote}.`);
    } else {
      this.showValidationErrors(extractApiError(res, "Не удалось подать заявление."));
    }
    return res;
  }

  async submitRevision(appId, command) {
    this.command = command;
    const res = await apiRequest(`/api/applications/${appId}/revisions`, {
      method: "POST",
      body: command,
    });
    if (await this.handleUnauthorized(res)) return res;
    if (res.ok) {
      this.showSubmissionResult(`Доработка по заявлению #${appId} отправлена. Новый статус: ${translateStatus(res.data.status)}.`);
    } else {
      this.showValidationErrors(extractApiError(res, "Не удалось отправить доработку."));
    }
    return res;
  }

  showSubmissionResult(message) {
    if (!this.flashContainer) return;
    this.flashContainer.innerHTML = `<div class="alert alert-success">${escapeHtml(message)}</div>`;
  }

  showValidationErrors(message) {
    if (!this.flashContainer) return;
    this.flashContainer.innerHTML = `<div class="alert alert-error">${escapeHtml(message)}</div>`;
  }

  clearFlash() {
    if (this.flashContainer) this.flashContainer.innerHTML = "";
  }
}
