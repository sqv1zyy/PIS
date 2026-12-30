import { apiRequest } from "./apiClient.js";
import { PatentApplicationForm } from "./patentApplicationForm.js";
import { renderLoginView } from "./forms/loginForm.js";
import { renderRegisterView } from "./forms/registerForm.js";
import { renderBankCheckoutView } from "./forms/bankCheckoutForm.js";
import { renderApplicantDashboard } from "./views/applicantDashboard.js";
import { clearOfficerViewState, renderOfficerDashboard } from "./views/officerDashboard.js";

const navEl = document.getElementById("main-nav");
const flashEl = document.getElementById("flash-region");
const rootEl = document.getElementById("app-root");

let currentUser = null;

async function handleUnauthorized() {
  currentUser = null;
  clearOfficerViewState();
  renderNav(null);
  if (window.location.pathname !== "/" || window.location.hash !== "#/login") {
    window.history.replaceState(null, "", "/#/login");
  }
  renderLoginView(rootEl, appForm, route);
}

const appForm = new PatentApplicationForm(flashEl, handleUnauthorized);

function renderNav(user) {
  if (!user) {
    navEl.innerHTML = `
      <a href="#/login">Вход</a>
      <a href="#/register">Регистрация</a>
    `;
    return;
  }

  const roleHome = user.role === "OFFICER" ? "/#/officer" : "/#/applicant";
  const roleLabel = user.role === "OFFICER" ? "Кабинет инспектора" : "Кабинет заявителя";
  navEl.innerHTML = `
    <a href="${roleHome}">${roleLabel}</a>
    <button type="button" id="btn-logout">Выйти</button>
  `;

  document.getElementById("btn-logout").addEventListener("click", async () => {
    await apiRequest("/api/sessions/current", { method: "DELETE" });
    currentUser = null;
    clearOfficerViewState();
    appForm.clearFlash();
    window.history.pushState(null, "", "/#/login");
    await route();
  });
}

async function fetchMe() {
  const res = await apiRequest("/api/me");
  currentUser = res.ok ? res.data : null;
  renderNav(currentUser);
  return currentUser;
}

async function navigate(target) {
  if (target.startsWith("/bank/pay/")) {
    window.history.pushState(null, "", target);
    await route();
    return;
  }
  window.location.hash = target.startsWith("#") ? target : `#${target}`;
}

async function route() {
  const path = window.location.pathname;
  const hash = window.location.hash || "";
  if (path.startsWith("/bank/pay/")) {
    if (hash && hash !== "#") {
      window.history.replaceState(null, "", `/${hash}`);
    } else {
      const user = await fetchMe();
      if (!user) {
        window.history.replaceState(null, "", "/#/login");
        renderLoginView(rootEl, appForm, route);
        return;
      }
      const txId = decodeURIComponent(path.slice("/bank/pay/".length));
      await renderBankCheckoutView(rootEl, appForm, txId, async () => {
        window.history.pushState(null, "", "/#/applicant");
        await route();
      });
      return;
    }
  }

  const user = await fetchMe();

  if (!user) {
    clearOfficerViewState();
    if (hash === "#/register") {
      renderRegisterView(rootEl, appForm, route);
    } else {
      renderLoginView(rootEl, appForm, route);
    }
    return;
  }

  if (user.role === "OFFICER") {
    await renderOfficerDashboard(rootEl, user, appForm);
  } else {
    clearOfficerViewState();
    await renderApplicantDashboard(rootEl, user, appForm, navigate);
  }
}

window.addEventListener("hashchange", route);
window.addEventListener("popstate", route);
route();
