export function formatTime(value, includeDate = true) {
  if (!value) return "—";
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "—";
  return new Intl.DateTimeFormat("en-GB", includeDate
    ? { dateStyle: "short", timeStyle: "medium" }
    : { hour: "2-digit", minute: "2-digit", second: "2-digit" }).format(date);
}

export function isClipboardAvailable() {
  return Boolean(navigator.clipboard);
}

export async function copyText(text) {
  if (!navigator.clipboard)
    return { ok: false, reason: "unavailable" };

  try {
    await navigator.clipboard.writeText(text);
    return { ok: true, reason: null };
  } catch (error) {
    if (error instanceof DOMException &&
        ["NotAllowedError", "SecurityError"].includes(error.name))
      return { ok: false, reason: "denied" };
    throw error;
  }
}

function createSvgIcon(pathData, className = "device-action-icon", fillPathData = null) {
  const namespace = "http://www.w3.org/2000/svg";
  const icon = document.createElementNS(namespace, "svg");
  icon.setAttribute("viewBox", "0 0 16 16");
  icon.setAttribute("aria-hidden", "true");
  icon.classList.add(className);

  const path = document.createElementNS(namespace, "path");
  path.setAttribute("d", pathData);
  path.setAttribute("fill", "none");
  path.setAttribute("stroke", "currentColor");
  path.setAttribute("stroke-width", "1.5");
  path.setAttribute("stroke-linecap", "round");
  path.setAttribute("stroke-linejoin", "round");
  icon.append(path);

  if (fillPathData) {
    const fillPath = document.createElementNS(namespace, "path");
    fillPath.setAttribute("d", fillPathData);
    fillPath.setAttribute("fill", "currentColor");
    fillPath.setAttribute("stroke", "none");
    icon.append(fillPath);
  }

  return icon;
}

const COPY_ICON_PATH =
  "M5.5 3.5h6a1 1 0 0 1 1 1v7a1 1 0 0 1-1 1h-6a1 1 0 0 1-1-1v-7a1 1 0 0 1 1-1zM3.5 6h-1a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h6a1 1 0 0 0 1-1v-1";
const CHECK_ICON_PATH = "M3.5 8.5 6.5 11.5 12.5 4.5";
const EXPAND_ICON_PATH = "M9.5 2.5h4v4M6.5 13.5h-4v-4M13.5 2.5l-4 4M2.5 13.5l4-4";
const COLLAPSE_ICON_PATH = "M13.5 6.5h-4v-4M2.5 9.5h4v4M9.5 6.5l4-4M6.5 9.5l-4 4";
const EDIT_ICON_PATH = "M11.5 2.5a1.4 1.4 0 0 1 2 2L5.5 12.5 2.5 13.5l1-3z";
const TRASH_ICON_PATH =
  "M2.5 4h11M6 4V2.5a.5.5 0 0 1 .5-.5h3a.5.5 0 0 1 .5.5V4M12.5 4l-.6 9a1 1 0 0 1-1 .9H5.1a1 1 0 0 1-1-.9L3.5 4M6.5 7v4M9.5 7v4";
const LINK_ICON_PATH =
  "M6.5 9.5 9.5 6.5M5.3 7.6 3.9 9a2.3 2.3 0 0 0 3.2 3.2l1.4-1.4M10.7 8.4l1.4-1.4a2.3 2.3 0 0 0-3.2-3.2L7.5 5.2";
const DOWNLOAD_ICON_PATH = "M8 2.5v7.5M5 7.5 8 10.5l3-3M2.5 12.5h11";
const CLOSE_ICON_PATH = "M4 4l8 8M12 4l-8 8";
const AUTO_THEME_STROKE_PATH = "M8 2a6 6 0 1 0 0 12A6 6 0 0 0 8 2z";
const AUTO_THEME_FILL_PATH = "M8 2a6 6 0 0 0 0 12V2z";
const SUN_ICON_PATH =
  "M8 5a3 3 0 1 0 0 6 3 3 0 0 0 0-6zM8 1.5v1.3M8 13.2v1.3M1.5 8h1.3M13.2 8h1.3M3.4 3.4l.9.9M11.7 11.7l.9.9M12.6 3.4l-.9.9M4.3 11.7l-.9.9";
const MOON_ICON_PATH = "M13.2 9.9A5.5 5.5 0 0 1 6.1 2.8a5.5 5.5 0 1 0 7.1 7.1z";
const SIDEBAR_COLLAPSE_ICON_PATH =
  "M2.5 3h11a1 1 0 0 1 1 1v8a1 1 0 0 1-1 1h-11a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1zM6 3v10M10.5 6.5 8.5 8l2 1.5";
const SIDEBAR_EXPAND_ICON_PATH =
  "M2.5 3h11a1 1 0 0 1 1 1v8a1 1 0 0 1-1 1h-11a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1zM6 3v10M9 6.5 11 8 9 9.5";

const THEME_STORAGE_KEY = "ma-bridge:theme";
const SIDEBAR_STORAGE_KEY = "ma-bridge:sidebar-collapsed";
const THEME_CYCLE = ["auto", "light", "dark"];
const THEME_META = {
  auto: {
    icon: AUTO_THEME_STROKE_PATH,
    fill: AUTO_THEME_FILL_PATH,
    label: "Theme: Auto (system). Switch to light theme"
  },
  light: { icon: SUN_ICON_PATH, fill: null, label: "Theme: Light. Switch to dark theme" },
  dark: { icon: MOON_ICON_PATH, fill: null, label: "Theme: Dark. Switch to auto theme" }
};

function initThemeToggle() {
  const button = document.getElementById("theme-toggle");
  if (!button) return;

  const mediaQuery = window.matchMedia("(prefers-color-scheme: dark)");

  const getCurrentMode = () => {
    const mode = document.documentElement.dataset.themeMode;
    return THEME_CYCLE.includes(mode) ? mode : "auto";
  };

  const syncButton = () => {
    const mode = getCurrentMode();
    const meta = THEME_META[mode];
    button.replaceChildren(createSvgIcon(meta.icon, "theme-toggle-icon", meta.fill));
    button.title = meta.label;
    button.setAttribute("aria-label", meta.label);
  };

  const applyMode = mode => {
    const resolved = mode === "auto"
      ? (mediaQuery.matches ? "dark" : "light")
      : mode;
    document.documentElement.dataset.themeMode = mode;
    document.documentElement.dataset.bsTheme = resolved;
    try {
      if (mode === "auto") window.localStorage.removeItem(THEME_STORAGE_KEY);
      else window.localStorage.setItem(THEME_STORAGE_KEY, mode);
    } catch {
      // Ignore storage errors in restricted browsing contexts.
    }
    syncButton();
  };

  button.addEventListener("click", () => {
    const currentIndex = THEME_CYCLE.indexOf(getCurrentMode());
    const nextMode = THEME_CYCLE[(currentIndex + 1) % THEME_CYCLE.length];
    applyMode(nextMode);
  });

  mediaQuery.addEventListener("change", () => {
    if (getCurrentMode() === "auto") syncButton();
  });
  syncButton();
}

function initSidebarToggle() {
  const button = document.getElementById("sidebar-toggle");
  if (!button) return;

  const links = document.querySelectorAll(".sidebar-link[data-label]");

  const syncSidebar = () => {
    const collapsed = document.documentElement.classList.contains("sidebar-collapsed");
    const label = collapsed ? "Expand sidebar" : "Collapse sidebar";
    button.replaceChildren(createSvgIcon(
      collapsed ? SIDEBAR_EXPAND_ICON_PATH : SIDEBAR_COLLAPSE_ICON_PATH,
      "theme-toggle-icon"));
    button.title = label;
    button.setAttribute("aria-label", label);
    button.setAttribute("aria-expanded", String(!collapsed));

    for (const link of links) {
      if (collapsed) link.title = link.dataset.label;
      else link.removeAttribute("title");
    }
  };

  button.addEventListener("click", () => {
    const collapsed = document.documentElement.classList.toggle("sidebar-collapsed");
    try {
      window.localStorage.setItem(SIDEBAR_STORAGE_KEY, collapsed ? "1" : "0");
    } catch {
      // Ignore storage errors in restricted browsing contexts.
    }
    syncSidebar();
  });

  syncSidebar();
}

initThemeToggle();
initSidebarToggle();

const MAX_TOASTS = 3;
const TOAST_EXIT_MS = 180;

function dismissToast(toast) {
  if (!toast || toast.dataset.closing === "1") return;
  toast.dataset.closing = "1";
  toast.classList.add("app-toast-leaving");
  window.setTimeout(() => toast.remove(), TOAST_EXIT_MS);
}

export function showToast(message, options = {}) {
  const container = document.getElementById("toast-container");
  if (!container) return;

  const tone = options.tone === "success" || options.tone === "warning"
    ? options.tone
    : "info";
  const duration = Number.isFinite(options.duration) && options.duration > 0
    ? options.duration
    : 4500;

  while (container.children.length >= MAX_TOASTS) {
    const oldest = container.firstElementChild;
    if (!oldest) break;
    oldest.remove();
  }

  const toast = document.createElement("div");
  toast.className = "app-toast";
  toast.setAttribute("role", "status");

  const indicator = document.createElement("span");
  indicator.className = `app-toast-indicator tone-${tone}`;
  indicator.setAttribute("aria-hidden", "true");

  const text = document.createElement("span");
  text.className = "app-toast-message";
  text.textContent = message;

  const closeButton = document.createElement("button");
  closeButton.type = "button";
  closeButton.className = "banner-close";
  closeButton.title = "Dismiss";
  closeButton.setAttribute("aria-label", "Dismiss notification");
  closeButton.append(createSvgIcon(CLOSE_ICON_PATH, "banner-close-icon"));

  toast.append(indicator, text, closeButton);
  container.append(toast);

  let remaining = duration;
  let startedAt = Date.now();
  let timerId = null;
  let paused = false;

  const clearTimer = () => {
    if (timerId !== null) {
      window.clearTimeout(timerId);
      timerId = null;
    }
  };

  const startTimer = () => {
    if (paused || toast.dataset.closing === "1") return;
    clearTimer();
    startedAt = Date.now();
    timerId = window.setTimeout(() => dismissToast(toast), Math.max(0, remaining));
  };

  const pauseTimer = () => {
    if (paused || toast.dataset.closing === "1") return;
    paused = true;
    remaining -= Date.now() - startedAt;
    clearTimer();
  };

  const resumeTimer = () => {
    if (!paused || toast.dataset.closing === "1") return;
    paused = false;
    startTimer();
  };

  closeButton.addEventListener("click", () => {
    clearTimer();
    dismissToast(toast);
  });
  toast.addEventListener("mouseenter", pauseTimer);
  toast.addEventListener("mouseleave", resumeTimer);
  toast.addEventListener("focusin", pauseTimer);
  toast.addEventListener("focusout", event => {
    if (!toast.contains(event.relatedTarget)) resumeTimer();
  });

  startTimer();
}

export function readDismissedBanner(storageKey) {
  try {
    return window.localStorage.getItem(storageKey);
  } catch {
    return null;
  }
}

export function saveDismissedBanner(storageKey, value) {
  try {
    window.localStorage.setItem(storageKey, value);
  } catch {
    // Ignore storage errors in restricted browsing contexts.
  }
}

export function showDismissibleAlert(element, message) {
  if (!element) return;

  const text = document.createElement("span");
  text.className = "banner-text";
  text.textContent = message;

  const closeButton = document.createElement("button");
  closeButton.type = "button";
  closeButton.className = "banner-close";
  closeButton.title = "Dismiss";
  closeButton.setAttribute("aria-label", "Dismiss message");
  closeButton.append(createSvgIcon(CLOSE_ICON_PATH, "banner-close-icon"));
  closeButton.addEventListener("click", () => element.classList.add("d-none"));

  element.classList.add("dismissible-alert");
  element.replaceChildren(text, closeButton);
  element.classList.remove("d-none");
}

export function hideAlert(element) {
  element?.classList.add("d-none");
}

const copyTimers = new WeakMap();

export function setCopyIcon(button) {
  button.replaceChildren(createSvgIcon(COPY_ICON_PATH));
}

export function setEditIcon(button) {
  button.replaceChildren(createSvgIcon(EDIT_ICON_PATH));
}

export function setTrashIcon(button) {
  button.replaceChildren(createSvgIcon(TRASH_ICON_PATH));
}

export function setLinkIcon(button) {
  button.replaceChildren(createSvgIcon(LINK_ICON_PATH));
}

export function createDownloadIcon(className = "device-action-icon") {
  return createSvgIcon(DOWNLOAD_ICON_PATH, className);
}

export function setMoreIcon(button) {
  const namespace = "http://www.w3.org/2000/svg";
  const icon = document.createElementNS(namespace, "svg");
  icon.setAttribute("viewBox", "0 0 16 16");
  icon.setAttribute("aria-hidden", "true");
  icon.classList.add("device-action-icon");

  for (const cy of ["3.5", "8", "12.5"]) {
    const dot = document.createElementNS(namespace, "circle");
    dot.setAttribute("cx", "8");
    dot.setAttribute("cy", cy);
    dot.setAttribute("r", "1.2");
    dot.setAttribute("fill", "currentColor");
    icon.append(dot);
  }

  button.replaceChildren(icon);
}

export function setExpandIcon(button, expanded) {
  button.replaceChildren(createSvgIcon(expanded ? COLLAPSE_ICON_PATH : EXPAND_ICON_PATH));
  button.setAttribute("aria-expanded", String(expanded));
}

export function flashCopyFeedback(button, ok) {
  const previous = copyTimers.get(button);
  if (previous) window.clearTimeout(previous);

  button.classList.remove("text-success", "text-warning");
  if (ok) {
    button.replaceChildren(createSvgIcon(CHECK_ICON_PATH));
    button.classList.add("text-success");
  } else {
    button.classList.add("text-warning");
  }

  const timer = window.setTimeout(() => {
    setCopyIcon(button);
    button.classList.remove("text-success", "text-warning");
    copyTimers.delete(button);
  }, 1500);
  copyTimers.set(button, timer);
}

export function formatCompactUrl(url) {
  if (!url) return "—";
  if (url.length <= 42) return url;
  return `${url.slice(0, 24)}…${url.slice(-14)}`;
}

export function setFooterVersion(version) {
  const value = (version || "").trim();
  if (!value) return;

  const label = document.getElementById("footer-version");
  const separator = document.getElementById("footer-version-sep");
  if (!label) return;

  label.textContent = value.startsWith("v") ? value : `v${value}`;
  label.classList.remove("d-none");
  separator?.classList.remove("d-none");
}

export function onTabVisible(callback) {
  document.addEventListener("visibilitychange", () => {
    if (!document.hidden) callback();
  });
}
