import {
  copyText,
  createDownloadIcon,
  flashCopyFeedback,
  formatCompactUrl,
  formatTime,
  hideAlert,
  isClipboardAvailable,
  onTabVisible,
  readDismissedBanner,
  saveDismissedBanner,
  setCopyIcon,
  setExpandIcon,
  setFooterVersion,
  setMoreIcon,
  showDismissibleAlert,
  showToast
} from "./common.js";

const errorBox = document.getElementById("dashboard-error");
const statusBanner = document.getElementById("status-banner");
const statusBannerText = document.getElementById("status-banner-text");
const statusBannerClose = document.getElementById("status-banner-close");
const statusBannerStorageKey = "ma-bridge:dismissed-status";
let currentStatusKey = "";
const invocationsFooter = document.getElementById("invocations-footer");
const toggleInvocationsButton = document.getElementById("toggle-invocations");
const streamUrlCode = document.getElementById("stream-url");
const toggleStreamUrlButton = document.getElementById("toggle-stream-url");
const copyStreamUrlButton = document.getElementById("copy-stream-url");
const activityMenu = document.getElementById("activity-menu");
const activityMenuToggle = document.getElementById("activity-menu-toggle");
const activityMenuDropdown = document.getElementById("activity-menu-dropdown");
const exportDiagnosticsButton = document.getElementById("export-diagnostics");
const clipboardAvailable = isClipboardAvailable();
setExpandIcon(toggleStreamUrlButton, false);
setCopyIcon(copyStreamUrlButton);
if (activityMenuToggle) setMoreIcon(activityMenuToggle);
if (exportDiagnosticsButton) {
  const label = document.createElement("span");
  label.textContent = "Export diagnostics";
  exportDiagnosticsButton.replaceChildren(createDownloadIcon(), label);
}
const collapsedInvocationLimit = 3;
const defaultRefreshIntervalSeconds = 10;
let isLoading = false;
let showAllInvocations = false;
let streamUrlExpanded = false;
let latestInvocations = [];
let currentStreamUrl = "";
let refreshIntervalSeconds = defaultRefreshIntervalSeconds;
let refreshTimerId;

function setText(id, value) {
  document.getElementById(id).textContent = value ?? "—";
}

function configureRefreshInterval(seconds) {
  if (!Number.isInteger(seconds) || seconds < 1 || seconds > 3600)
    throw new Error("Dashboard returned an invalid refresh interval.");

  if (seconds === refreshIntervalSeconds) return;

  refreshIntervalSeconds = seconds;
  window.clearInterval(refreshTimerId);
  refreshTimerId = window.setInterval(loadDashboard, seconds * 1000);
}

function formatDashboardTime(value, includeDate = false) {
  return value ? formatTime(value, includeDate) : "Waiting";
}

function setBadge(id, text, tone) {
  const badge = document.getElementById(id);
  const hidden = badge.classList.contains("d-none");
  badge.textContent = text;
  badge.className = `badge rounded-pill bg-${tone}-subtle text-${tone}-emphasis`;
  if (id === "bridge-badge") badge.classList.add("px-3", "py-2");
  if (hidden) badge.classList.add("d-none");
}

const streamArtwork = document.getElementById("stream-artwork");
const streamArtworkPlaceholder = document.getElementById("stream-artwork-placeholder");

streamArtwork.addEventListener("load", () => {
  streamArtworkPlaceholder.classList.add("d-none");
});

streamArtwork.addEventListener("error", () => {
  streamArtwork.classList.add("d-none");
  streamArtworkPlaceholder.classList.remove("d-none");
});

function renderStreamArtwork(imageUrl, title) {
  if (!imageUrl) {
    streamArtwork.classList.add("d-none");
    streamArtwork.removeAttribute("src");
    streamArtworkPlaceholder.classList.remove("d-none");
    return;
  }

  streamArtwork.alt = `Artwork for ${title || "the current stream"}`;
  if (streamArtwork.getAttribute("src") === imageUrl) return;

  streamArtwork.classList.remove("d-none");
  streamArtworkPlaceholder.classList.add("d-none");
  streamArtwork.src = imageUrl;
}

function renderInvocations(invocations) {
  latestInvocations = invocations;
  const rows = document.getElementById("invocation-rows");
  rows.replaceChildren();

  if (!invocations.length) {
    invocationsFooter.classList.add("d-none");
    const row = document.createElement("tr");
    const cell = document.createElement("td");
    cell.colSpan = 4;
    cell.className = "text-center text-secondary py-4";
    cell.textContent = "No Alexa requests have been recorded.";
    row.append(cell);
    rows.append(row);
    return;
  }

  const visible = showAllInvocations
    ? invocations
    : invocations.slice(0, collapsedInvocationLimit);

  for (const invocation of visible) {
    const row = document.createElement("tr");
    const time = document.createElement("td");
    time.className = "invocation-time text-nowrap ps-4";
    time.textContent = formatDashboardTime(invocation.timestampUtc, true);

    const type = document.createElement("td");
    type.className = "invocation-type";
    const typeBadge = document.createElement("span");
    typeBadge.className = "badge rounded-pill text-bg-secondary";
    typeBadge.textContent = invocation.requestType || "—";
    type.append(typeBadge);

    const intent = document.createElement("td");
    intent.className = "invocation-intent";
    intent.textContent = invocation.intentName || "—";

    const result = document.createElement("td");
    result.className = "invocation-result pe-4";
    const resultBadge = document.createElement("span");
    const failed = /failed|blocked/i.test(invocation.result || "");
    resultBadge.className = `badge ${failed
      ? "bg-danger-subtle text-danger-emphasis"
      : "bg-success-subtle text-success-emphasis"}`;
    resultBadge.textContent = invocation.result || "—";
    result.append(resultBadge);

    row.append(time, type, intent, result);
    rows.append(row);
  }

  if (invocations.length > collapsedInvocationLimit) {
    invocationsFooter.classList.remove("d-none");
    toggleInvocationsButton.setAttribute("aria-expanded", String(showAllInvocations));
    toggleInvocationsButton.textContent = showAllInvocations
      ? "Show less"
      : `Show all (${invocations.length})`;
  } else {
    invocationsFooter.classList.add("d-none");
  }
}

function renderStreamUrl(url) {
  currentStreamUrl = url || "";
  if (!currentStreamUrl) {
    streamUrlExpanded = false;
    streamUrlCode.textContent = "—";
    streamUrlCode.removeAttribute("title");
    streamUrlCode.classList.add("text-truncate");
    streamUrlCode.classList.remove("text-break");
    toggleStreamUrlButton.classList.add("d-none");
    copyStreamUrlButton.classList.add("d-none");
    return;
  }

  streamUrlCode.title = currentStreamUrl;
  streamUrlCode.textContent = streamUrlExpanded ? currentStreamUrl : formatCompactUrl(currentStreamUrl);
  streamUrlCode.classList.toggle("text-truncate", !streamUrlExpanded);
  streamUrlCode.classList.toggle("text-break", streamUrlExpanded);

  toggleStreamUrlButton.classList.remove("d-none");
  toggleStreamUrlButton.title = streamUrlExpanded ? "Collapse stream URL" : "Show full stream URL";
  setExpandIcon(toggleStreamUrlButton, streamUrlExpanded);

  copyStreamUrlButton.classList.toggle("d-none", !clipboardAvailable);
}

toggleStreamUrlButton.addEventListener("click", () => {
  if (!currentStreamUrl) return;
  streamUrlExpanded = !streamUrlExpanded;
  renderStreamUrl(currentStreamUrl);
});

copyStreamUrlButton.addEventListener("click", async () => {
  if (!currentStreamUrl) return;
  const result = await copyText(currentStreamUrl);
  flashCopyFeedback(copyStreamUrlButton, result.ok);
});

toggleInvocationsButton.addEventListener("click", () => {
  showAllInvocations = !showAllInvocations;
  renderInvocations(latestInvocations);
});

statusBannerClose?.addEventListener("click", () => {
  if (currentStatusKey) saveDismissedBanner(statusBannerStorageKey, currentStatusKey);
  statusBanner?.classList.add("d-none");
});

function closeActivityMenu() {
  activityMenuDropdown?.classList.add("d-none");
  activityMenuToggle?.setAttribute("aria-expanded", "false");
}

activityMenuToggle?.addEventListener("click", () => {
  const isOpen = !activityMenuDropdown?.classList.contains("d-none");
  if (isOpen) {
    closeActivityMenu();
  } else {
    activityMenuDropdown?.classList.remove("d-none");
    activityMenuToggle.setAttribute("aria-expanded", "true");
  }
});

document.addEventListener("click", event => {
  if (activityMenu && !activityMenu.contains(event.target))
    closeActivityMenu();
});

document.addEventListener("keydown", event => {
  if (event.key === "Escape" && !activityMenuDropdown?.classList.contains("d-none")) {
    closeActivityMenu();
    activityMenuToggle?.focus();
  }
});

function formatDiagnosticsTimestamp(value) {
  const date = new Date(value || Date.now());
  if (Number.isNaN(date.getTime())) return "";
  return date.toISOString().replace(/[-:]/g, "").replace(/\.\d+Z$/, "Z").replace("T", "-");
}

exportDiagnosticsButton?.addEventListener("click", async () => {
  closeActivityMenu();
  exportDiagnosticsButton.disabled = true;
  try {
    const response = await fetch("api/diagnostics", { credentials: "same-origin" });
    if (!response.ok) throw new Error(`Diagnostics export failed (HTTP ${response.status}).`);
    setFooterVersion(response.headers.get("X-Bridge-Version"));
    const payload = await response.json();
    const blob = new Blob([JSON.stringify(payload, null, 2)], { type: "application/json" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    const timestamp = formatDiagnosticsTimestamp(payload?.generatedAtUtc);
    link.href = url;
    link.download = timestamp ? `bridge-diagnostics-${timestamp}.json` : "bridge-diagnostics.json";
    document.body.append(link);
    link.click();
    link.remove();
    URL.revokeObjectURL(url);
    showToast("Diagnostics exported", { tone: "success" });
  } catch (error) {
    showDismissibleAlert(
      errorBox,
      error instanceof Error ? error.message : "Unable to export diagnostics.");
  } finally {
    exportDiagnosticsButton.disabled = false;
  }
});

function resolveStatusBanner(data) {
  if (!data.skill.configured) {
    return {
      key: "missing-skill",
      warning: true,
      text: "Alexa Skill ID is not configured yet. Open Alexa Setup in the sidebar to finish."
    };
  }
  if (!data.musicAssistantApi.streamHostnameConfigured) {
    return {
      key: "missing-stream-host",
      warning: true,
      text: "Stream hostname is not configured. Music Assistant LAN stream URLs will be rejected unless stream_hostname is set."
    };
  }
  if (data.musicAssistantApi.configured && !data.musicAssistantApi.reachable) {
    return {
      key: "ma-unreachable",
      warning: true,
      text: "Music Assistant API is configured but currently unreachable. Check your API URL and network."
    };
  }
  return {
    key: "online",
    warning: false,
    text: "Bridge is online and ready to receive Alexa requests."
  };
}

function renderDashboard(data) {
  setBadge("bridge-badge", "Online", "success");
  if (statusBanner && statusBannerText) {
    const banner = resolveStatusBanner(data);
    currentStatusKey = banner.key;
    statusBanner.classList.toggle("status-banner-warning", banner.warning);
    statusBannerText.textContent = banner.text;
    const dismissed = readDismissedBanner(statusBannerStorageKey) === currentStatusKey;
    statusBanner.classList.toggle("d-none", dismissed);
  }
  setText("service-status", "Online");
  setText("skill-status", data.skill.configured ? "Configured" : "Needs setup");
  const skillDetail = document.getElementById("skill-detail");
  if (data.skill.configured) {
    skillDetail.textContent = "Skill ID is set";
  } else {
    const setupLink = document.createElement("a");
    setupLink.href = "setup";
    setupLink.dataset.nav = "setup";
    setupLink.textContent = "Complete Alexa setup →";
    skillDetail.replaceChildren(setupLink);
  }
  setText("signature-status", data.signatureVerified ? "Verified" : "Disabled");
  setText("skill-endpoint", data.skill.endpoint || "Not configured");

  const stream = data.stream;
  setText("stream-status", stream ? "Received" : "Waiting");
  setText("stream-updated", stream ? formatDashboardTime(stream.updatedAtUtc, true) : "Waiting");
  setText("track-title", stream?.title || "Waiting for Music Assistant");
  setText("track-subtitle", stream?.artist || stream?.album || "When a track starts playing, it will appear here.");
  renderStreamArtwork(stream?.imageUrl, stream?.title);
  renderStreamUrl(stream?.streamUrl);
  setText("stream-time", stream ? formatDashboardTime(stream.updatedAtUtc, true) : "Waiting");
  setBadge("stream-badge", stream ? "Stream ready" : "No stream", stream ? "primary" : "secondary");

  setText("ma-api-status", !data.musicAssistantApi.configured
    ? "Not used"
    : data.musicAssistantApi.reachable ? "Reachable" : "Unreachable");
  setText("ha-status", data.homeAssistant.configured ? "Configured" : "Not used");
  renderInvocations(data.invocations || []);
}

const dashboardView = document.getElementById("view-dashboard");

async function loadDashboard() {
  if (isLoading || document.hidden || dashboardView?.classList.contains("d-none")) return;
  isLoading = true;
  try {
    const response = await fetch("api/dashboard", { credentials: "same-origin" });
    if (!response.ok) throw new Error(`Dashboard request failed (HTTP ${response.status}).`);
    setFooterVersion(response.headers.get("X-Bridge-Version"));
    const data = await response.json();

    configureRefreshInterval(data.refreshIntervalSeconds);
    hideAlert(errorBox);
    renderDashboard(data);
  } catch (error) {
    showDismissibleAlert(errorBox, error instanceof Error ? error.message : "Unable to load the dashboard.");
    setBadge("bridge-badge", "Update failed", "danger");
    setText("service-status", "Unreachable");
  } finally {
    isLoading = false;
  }
}

export function activateDashboard() {
  loadDashboard();
}

onTabVisible(loadDashboard);
refreshTimerId = window.setInterval(
  loadDashboard,
  defaultRefreshIntervalSeconds * 1000);
