import {
  copyText,
  flashCopyFeedback,
  hideAlert,
  isClipboardAvailable,
  readDismissedBanner,
  saveDismissedBanner,
  setCopyIcon,
  showDismissibleAlert
} from "./common.js";

const errorBox = document.getElementById("setup-error");
const infoBanner = document.getElementById("setup-info-banner");
const infoBannerClose = document.getElementById("setup-info-close");
const infoBannerStorageKey = "ma-bridge:dismissed-setup-info";
if (readDismissedBanner(infoBannerStorageKey) === "1")
  infoBanner?.classList.add("d-none");
infoBannerClose?.addEventListener("click", () => {
  saveDismissedBanner(infoBannerStorageKey, "1");
  infoBanner?.classList.add("d-none");
});
const statusBadge = document.getElementById("setup-status-badge");
const endpointCode = document.getElementById("setup-skill-endpoint");
const modelCode = document.getElementById("interaction-model");
const localeSelect = document.getElementById("locale-select");
const feedback = document.getElementById("setup-feedback");
const copyEndpointButton = document.getElementById("copy-endpoint");
const copyModelButton = document.getElementById("copy-model");
const clipboardAvailable = isClipboardAvailable();
setCopyIcon(copyEndpointButton);
setCopyIcon(copyModelButton);
copyEndpointButton.classList.toggle("d-none", !clipboardAvailable);
copyModelButton.classList.toggle("d-none", !clipboardAvailable);

let loadedEndpoint = "";
let loadedModel = "";
let localesByCode = new Map();

function showFeedback(message) {
  feedback.textContent = message;
  feedback.classList.remove("d-none");
}

function selectLocale(localeCode) {
  const entry = localesByCode.get(localeCode);
  if (!entry) return;
  loadedModel = entry.modelJson;
  modelCode.textContent = loadedModel;
}

function detectInitialLocale(locales) {
  const browserLang = (navigator.language || "").toLowerCase();
  const exact = locales.find(item => item.locale.toLowerCase() === browserLang);
  if (exact) return exact.locale;

  const prefix = browserLang.split("-")[0];
  const byPrefix = locales.find(item => item.locale.toLowerCase().startsWith(`${prefix}-`));
  return byPrefix ? byPrefix.locale : locales[0]?.locale || "";
}

async function handleCopy(button, text, label) {
  if (!text) return;
  const result = await copyText(text);
  flashCopyFeedback(button, result.ok);
  showFeedback(result.ok
    ? `${label} copied to the clipboard.`
    : "Clipboard access requires HTTPS.");
}

localeSelect.addEventListener("change", () => {
  selectLocale(localeSelect.value);
  feedback.classList.add("d-none");
});

copyEndpointButton.addEventListener("click", () => handleCopy(copyEndpointButton, loadedEndpoint, "Endpoint URL"));
copyModelButton.addEventListener("click", () => handleCopy(copyModelButton, loadedModel, "Interaction model JSON"));

let setupLoaded = false;

export async function activateSetup() {
  if (setupLoaded) return;
  await loadSetup();
}

async function loadSetup() {
  try {
    hideAlert(errorBox);
    const response = await fetch("api/setup", { credentials: "same-origin" });
    if (!response.ok) throw new Error(`Failed to load setup details (HTTP ${response.status}).`);
    const data = await response.json();

    loadedEndpoint = data.endpointUrl;
    endpointCode.textContent = loadedEndpoint;

    statusBadge.textContent = data.skillConfigured ? "Setup completed" : "Needs Skill ID";
    statusBadge.className = data.skillConfigured
      ? "badge rounded-pill bg-success-subtle text-success-emphasis px-3 py-2"
      : "badge rounded-pill bg-warning-subtle text-warning-emphasis px-3 py-2";
    if (document.getElementById("view-setup")?.classList.contains("d-none"))
      statusBadge.classList.add("d-none");

    const locales = Array.isArray(data.locales) && data.locales.length
      ? data.locales
      : [{ locale: "en-US", label: "English (en-US)", modelJson: data.modelJson }];

    localesByCode = new Map(locales.map(item => [item.locale, item]));
    localeSelect.replaceChildren();
    for (const item of locales) {
      const option = document.createElement("option");
      option.value = item.locale;
      option.textContent = item.label;
      localeSelect.append(option);
    }

    const initialLocale = detectInitialLocale(locales);
    localeSelect.value = initialLocale;
    selectLocale(initialLocale);
    setupLoaded = true;
  } catch (error) {
    showDismissibleAlert(errorBox, error instanceof Error ? error.message : "Unable to load setup details.");
  }
}
