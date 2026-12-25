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

function createSvgIcon(pathData, className = "device-action-icon") {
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
  return icon;
}

const COPY_ICON_PATH =
  "M5.5 3.5h6a1 1 0 0 1 1 1v7a1 1 0 0 1-1 1h-6a1 1 0 0 1-1-1v-7a1 1 0 0 1 1-1zM3.5 6h-1a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h6a1 1 0 0 0 1-1v-1";
const CHECK_ICON_PATH = "M3.5 8.5 6.5 11.5 12.5 4.5";
const EXPAND_ICON_PATH = "M9.5 2.5h4v4M6.5 13.5h-4v-4M13.5 2.5l-4 4M2.5 13.5l4-4";
const COLLAPSE_ICON_PATH = "M13.5 6.5h-4v-4M2.5 9.5h4v4M9.5 6.5l4-4M6.5 9.5l-4 4";
const EDIT_ICON_PATH = "M11.5 2.5a1.4 1.4 0 0 1 2 2L5.5 12.5 2.5 13.5l1-3z";
const CLOSE_ICON_PATH = "M4 4l8 8M12 4l-8 8";
const SUN_ICON_PATH =
  "M8 5a3 3 0 1 0 0 6 3 3 0 0 0 0-6zM8 1.5v1.3M8 13.2v1.3M1.5 8h1.3M13.2 8h1.3M3.4 3.4l.9.9M11.7 11.7l.9.9M12.6 3.4l-.9.9M4.3 11.7l-.9.9";
const MOON_ICON_PATH = "M13.2 9.9A5.5 5.5 0 0 1 6.1 2.8a5.5 5.5 0 1 0 7.1 7.1z";

const THEME_STORAGE_KEY = "ma-bridge:theme";

function initThemeToggle() {
  const button = document.getElementById("theme-toggle");
  if (!button) return;

  const syncIcon = () => {
    const isDark = document.documentElement.dataset.bsTheme === "dark";
    const label = isDark ? "Switch to light theme" : "Switch to dark theme";
    button.replaceChildren(createSvgIcon(isDark ? SUN_ICON_PATH : MOON_ICON_PATH, "theme-toggle-icon"));
    button.title = label;
    button.setAttribute("aria-label", label);
  };

  button.addEventListener("click", () => {
    const next = document.documentElement.dataset.bsTheme === "dark" ? "light" : "dark";
    document.documentElement.dataset.bsTheme = next;
    try {
      window.localStorage.setItem(THEME_STORAGE_KEY, next);
    } catch {
      // Ignore storage errors in restricted browsing contexts.
    }
    syncIcon();
  });

  window.matchMedia("(prefers-color-scheme: dark)").addEventListener("change", syncIcon);
  syncIcon();
}

initThemeToggle();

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

export function onTabVisible(callback) {
  document.addEventListener("visibilitychange", () => {
    if (!document.hidden) callback();
  });
}
