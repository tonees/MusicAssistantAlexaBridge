import { activateDashboard } from "./dashboard.js";
import { activateDevices } from "./devices.js";
import { activateSetup } from "./setup.js";

const VIEW_TITLES = {
  dashboard: "Dashboard · Music Assistant Alexa Bridge",
  devices: "Devices · Music Assistant Alexa Bridge",
  setup: "Alexa Setup · Music Assistant Alexa Bridge"
};

const VIEW_ACTIVATORS = {
  dashboard: activateDashboard,
  devices: activateDevices,
  setup: activateSetup
};

function detectBasePath(pathname) {
  if (pathname.endsWith("/devices")) return pathname.slice(0, -7);
  if (pathname.endsWith("/setup")) return pathname.slice(0, -5);
  return pathname.endsWith("/") ? pathname : `${pathname}/`;
}

function detectViewFromPath(pathname) {
  if (pathname.endsWith("/devices")) return "devices";
  if (pathname.endsWith("/setup")) return "setup";
  return "dashboard";
}

const basePath = detectBasePath(window.location.pathname);

function buildViewUrl(view) {
  return view === "dashboard" ? basePath : `${basePath}${view}`;
}

function applyView(view) {
  document.title = VIEW_TITLES[view] || VIEW_TITLES.dashboard;

  for (const section of document.querySelectorAll("[data-view]"))
    section.classList.toggle("d-none", section.dataset.view !== view);

  for (const badge of document.querySelectorAll("[data-topbar-badge]"))
    badge.classList.toggle("d-none", badge.dataset.topbarBadge !== view);

  for (const link of document.querySelectorAll(".sidebar-link[data-nav]")) {
    const active = link.dataset.nav === view;
    link.classList.toggle("active", active);
    if (active) link.setAttribute("aria-current", "page");
    else link.removeAttribute("aria-current");
  }

  VIEW_ACTIVATORS[view]?.();
}

export function navigateToView(view, pushHistory = true) {
  const target = VIEW_TITLES[view] ? view : "dashboard";
  if (pushHistory) {
    const targetUrl = buildViewUrl(target);
    if (window.location.pathname !== targetUrl)
      window.history.pushState({ view: target }, "", targetUrl);
  }
  applyView(target);
  window.scrollTo({ top: 0, behavior: "instant" });
}

document.addEventListener("click", event => {
  if (event.defaultPrevented ||
      event.button !== 0 ||
      event.metaKey ||
      event.ctrlKey ||
      event.shiftKey ||
      event.altKey)
    return;

  const navLink = event.target.closest("a[data-nav]");
  if (!navLink) return;

  event.preventDefault();
  navigateToView(navLink.dataset.nav, true);
});

window.addEventListener("popstate", () => {
  applyView(detectViewFromPath(window.location.pathname));
});

applyView(detectViewFromPath(window.location.pathname));
