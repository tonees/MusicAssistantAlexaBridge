import {
  copyText,
  flashCopyFeedback,
  formatCompactUrl,
  formatTime,
  hideAlert,
  isClipboardAvailable,
  onTabVisible,
  readDismissedBanner,
  saveDismissedBanner,
  setCopyIcon,
  setEditIcon,
  setExpandIcon,
  setFooterVersion,
  setLinkIcon,
  setTrashIcon,
  showDismissibleAlert,
  showToast
} from "./common.js";

const artworkCache = new Map();

const errorBox = document.getElementById("devices-error");
const maNotice = document.getElementById("devices-ma-notice");
const maNoticeClose = document.getElementById("devices-ma-notice-close");
const maNoticeStorageKey = "ma-bridge:dismissed-devices-ma-notice";
maNoticeClose?.addEventListener("click", () => {
  saveDismissedBanner(maNoticeStorageKey, "1");
  maNotice?.classList.add("d-none");
});
const deviceCards = document.getElementById("device-cards");
const addForm = document.getElementById("device-add-form");
const addSubmit = addForm.querySelector('button[type="submit"]');
const editDialog = document.getElementById("device-edit-dialog");
const editForm = document.getElementById("device-edit-form");
const editDeviceId = document.getElementById("edit-device-id");
const editNameField = document.getElementById("edit-name-field");
const editNameInput = document.getElementById("edit-device-name");
const editPlayerField = document.getElementById("edit-player-field");
const editPlayerInput = document.getElementById("edit-player-id");
const editTitle = document.getElementById("device-edit-title");
const editDescription = document.getElementById("device-edit-description");
const editSave = document.getElementById("device-edit-save");
const removeDialog = document.getElementById("device-remove-dialog");
const removeDescription = document.getElementById("device-remove-description");
const removeCancel = document.getElementById("device-remove-cancel");
const removeConfirm = document.getElementById("device-remove-confirm");
const clipboardAvailable = isClipboardAvailable();
const expandedKeys = new Set();
const comboboxControllers = [];
let availablePlayers = [];
let pendingRemoveDevice = null;
let isLoading = false;
let pendingReload = false;

function createElement(tag, className, text) {
  const element = document.createElement(tag);
  if (className) element.className = className;
  if (text !== undefined) element.textContent = text;
  return element;
}

function addDeviceId(parent, deviceId) {
  const key = `id:${deviceId}`;
  const compact = deviceId.length > 34
    ? `${deviceId.slice(0, 14)}…${deviceId.slice(-10)}`
    : deviceId;
  const row = createElement("div", "device-id-row align-items-start");
  const code = createElement("code", "device-id");
  code.title = deviceId;

  const expandButton = createElement("button", "btn btn-sm btn-link p-1 device-icon-button flex-shrink-0");
  expandButton.type = "button";

  function syncExpanded() {
    const expanded = expandedKeys.has(key);
    code.textContent = expanded ? deviceId : compact;
    code.classList.toggle("device-id-expanded", expanded);
    expandButton.title = expanded ? "Collapse device ID" : "Show full Alexa device ID";
    expandButton.setAttribute("aria-label", expandButton.title);
    setExpandIcon(expandButton, expanded);
  }

  expandButton.addEventListener("click", () => {
    if (expandedKeys.has(key)) expandedKeys.delete(key);
    else expandedKeys.add(key);
    syncExpanded();
  });
  syncExpanded();

  row.append(code, expandButton);

  if (clipboardAvailable) {
    const copyButton = createElement("button", "btn btn-sm btn-link p-1 device-icon-button flex-shrink-0");
    copyButton.type = "button";
    copyButton.title = "Copy full Alexa device ID";
    copyButton.setAttribute("aria-label", "Copy full Alexa device ID");
    setCopyIcon(copyButton);
    copyButton.addEventListener("click", async () => {
      const result = await copyText(deviceId);
      flashCopyFeedback(copyButton, result.ok);
      if (result.ok) showToast("Alexa device ID copied to the clipboard.", { tone: "success" });
    });
    row.append(copyButton);
  }

  parent.append(row);
}

function initPlayerCombobox(container) {
  const input = container.querySelector("input");
  const toggle = container.querySelector(".player-combobox-toggle");
  const menu = container.querySelector(".player-combobox-menu");
  let suppressNextFocusOpen = false;

  function close() {
    container.classList.remove("open");
    menu.classList.add("d-none");
    toggle.setAttribute("aria-expanded", "false");
  }

  function render(filterText) {
    const query = (filterText || "").trim().toLowerCase();
    const currentId = input.value.trim().toLowerCase();
    const matches = query
      ? availablePlayers.filter(player =>
          player.name.toLowerCase().includes(query) ||
          player.playerId.toLowerCase().includes(query))
      : availablePlayers;

    menu.replaceChildren();
    if (!matches.length) {
      menu.append(createElement("div", "player-combobox-empty", "No matching players. Custom ID will be used."));
      return;
    }

    for (const player of matches) {
      const option = createElement("button", "player-combobox-option");
      option.type = "button";
      option.setAttribute("role", "option");
      const isSelected = currentId === player.playerId.toLowerCase();
      option.classList.toggle("active", isSelected);
      option.setAttribute("aria-selected", String(isSelected));

      const nameSpan = createElement("span", "player-combobox-option-name", player.name || player.playerId);
      const idCode = createElement("code", "player-combobox-option-id", player.playerId);
      option.append(nameSpan, idCode);
      option.addEventListener("click", () => {
        input.value = player.playerId;
        input.setCustomValidity("");
        close();
        suppressNextFocusOpen = true;
        input.focus();
      });
      menu.append(option);
    }
  }

  function open(showAll = false) {
    if (!availablePlayers.length) {
      close();
      return;
    }

    const current = input.value.trim().toLowerCase();
    const isExactMatch = availablePlayers.some(player => player.playerId.toLowerCase() === current);
    render(showAll || isExactMatch ? "" : input.value);
    container.classList.add("open");
    menu.classList.remove("d-none");
    toggle.setAttribute("aria-expanded", "true");
  }

  function syncAvailability() {
    const hasPlayers = availablePlayers.length > 0;
    container.classList.toggle("has-players", hasPlayers);
    toggle.classList.toggle("d-none", !hasPlayers);
    if (!hasPlayers) close();
  }

  input.addEventListener("focus", () => {
    if (suppressNextFocusOpen) {
      suppressNextFocusOpen = false;
      return;
    }
    open(false);
  });
  input.addEventListener("input", () => {
    input.setCustomValidity("");
    open(false);
  });
  input.addEventListener("keydown", event => {
    if (event.key === "Escape" && container.classList.contains("open")) {
      event.preventDefault();
      event.stopPropagation();
      close();
    }
  });
  toggle.addEventListener("click", () => {
    if (container.classList.contains("open")) close();
    else {
      open(true);
      input.focus();
    }
  });
  document.addEventListener("click", event => {
    if (!container.contains(event.target)) close();
  });

  syncAvailability();
  return { close, syncAvailability };
}

for (const container of document.querySelectorAll("[data-player-combobox]"))
  comboboxControllers.push(initPlayerCombobox(container));

function updateAvailablePlayers(players) {
  availablePlayers = players;
  for (const controller of comboboxControllers)
    controller.syncAvailability();
}

function openDeviceEditor(device, field) {
  const editingName = field === "name";
  for (const controller of comboboxControllers) controller.close();
  editForm.reset();
  editNameInput.setCustomValidity("");
  editPlayerInput.setCustomValidity("");
  editDeviceId.value = device.deviceId;
  editNameInput.value = device.friendlyName || "";
  editPlayerInput.value = device.playerId || "";
  editNameField.classList.toggle("d-none", !editingName);
  editPlayerField.classList.toggle("d-none", editingName);
  editNameInput.required = editingName;
  editPlayerInput.required = !editingName;
  editTitle.textContent = editingName
    ? "Edit device name"
    : device.playerId?.trim() ? "Edit Music Assistant player" : "Link Music Assistant player";
  editDescription.textContent = editingName
    ? "Update the display name for this Echo."
    : "Select or enter the Music Assistant player associated with this Echo.";
  editSave.textContent = editingName
    ? "Save name"
    : device.playerId?.trim() ? "Save player" : "Link player";
  editDialog.showModal();
  if (editingName) editNameInput.focus();
}

async function upsertDevice(payload) {
  const response = await fetch("api/devices", {
    method: "PUT",
    credentials: "same-origin",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(payload)
  });
  if (!response.ok) throw new Error(`Failed to save device (HTTP ${response.status}).`);
}

async function deleteDevice(deviceId) {
  const response = await fetch(`api/devices/${encodeURIComponent(deviceId)}`, {
    method: "DELETE",
    credentials: "same-origin"
  });
  if (!response.ok) throw new Error(`Failed to remove device (HTTP ${response.status}).`);
}

addForm.addEventListener("submit", async event => {
  event.preventDefault();
  const data = new FormData(addForm);
  const payload = {
    deviceId: String(data.get("deviceId") || "").trim(),
    friendlyName: String(data.get("friendlyName") || "").trim(),
    playerId: String(data.get("playerId") || "").trim()
  };
  addSubmit.disabled = true;
  try {
    await upsertDevice(payload);
    hideAlert(errorBox);
    addForm.reset();
    showToast("Device mapping saved.", { tone: "success" });
    await loadDevices();
  } catch (error) {
    showDismissibleAlert(errorBox, error instanceof Error ? error.message : "Unable to save device.");
  } finally {
    addSubmit.disabled = false;
  }
});

editForm.addEventListener("submit", async event => {
  event.preventDefault();
  const editingPlayer = editNameField.classList.contains("d-none");
  const input = editingPlayer ? editPlayerInput : editNameInput;
  if (!input.value.trim()) {
    input.setCustomValidity(editingPlayer
      ? "Select or enter a Music Assistant player."
      : "Enter a device name.");
    input.reportValidity();
    return;
  }
  input.value = input.value.trim();

  editSave.disabled = true;
  try {
    await upsertDevice({
      deviceId: editDeviceId.value.trim(),
      friendlyName: editNameInput.value.trim(),
      playerId: editPlayerInput.value.trim()
    });
    hideAlert(errorBox);
    showToast("Device updated.", { tone: "success" });
    editDialog.close();
  } catch (error) {
    showDismissibleAlert(errorBox, error instanceof Error ? error.message : "Unable to save device.");
  } finally {
    editSave.disabled = false;
  }
});
editNameInput.addEventListener("input", () => editNameInput.setCustomValidity(""));
editPlayerInput.addEventListener("input", () => editPlayerInput.setCustomValidity(""));
document.getElementById("device-edit-cancel").addEventListener("click", () => editDialog.close());
editDialog.addEventListener("click", event => {
  if (event.target === editDialog) editDialog.close();
});

function resolveLinkStatus(device) {
  if (device.playerVerified === true)
    return { label: "Verified in MA", badgeClass: "bg-success-subtle text-success-emphasis" };
  if (device.playerVerified === false)
    return { label: "Not found in MA", badgeClass: "bg-danger-subtle text-danger-emphasis" };
  if (!device.playerId?.trim())
    return { label: "Needs player", badgeClass: "bg-warning-subtle text-warning-emphasis" };
  return { label: "Linked", badgeClass: "bg-primary-subtle text-primary-emphasis" };
}

function resolveDeviceArtwork(deviceId, imageUrl, title) {
  if (!imageUrl) {
    artworkCache.delete(deviceId);
    return createElement("div", "device-artwork-placeholder", "♫");
  }

  const alt = `Artwork for ${title || "the current stream"}`;
  const cached = artworkCache.get(deviceId);
  if (cached && cached.url === imageUrl) {
    if (cached.failed)
      return createElement("div", "device-artwork-placeholder", "♫");
    cached.node.alt = alt;
    return cached.node;
  }

  const artwork = createElement("img", "device-artwork");
  const entry = { url: imageUrl, node: artwork, failed: false };
  artworkCache.set(deviceId, entry);
  artwork.alt = alt;
  artwork.decoding = "async";
  artwork.referrerPolicy = "no-referrer";
  artwork.addEventListener("error", () => {
    entry.failed = true;
    if (artwork.isConnected)
      artwork.replaceWith(createElement("div", "device-artwork-placeholder", "♫"));
  }, { once: true });
  artwork.src = imageUrl;
  return artwork;
}

function createDeviceCard(device) {
  const column = createElement("div", "col-12 col-md-6");
  const card = createElement("article", "card surface device-card h-100");
  const body = createElement("div", "card-body d-flex flex-column");
  const playback = device.playback;
  const name = device.friendlyName || "Unnamed Echo";

  const heading = createElement("div", "d-flex flex-wrap justify-content-between align-items-start gap-2");
  const nameRow = createElement("div", "d-flex align-items-center gap-1 min-w-0");
  const nameHeading = createElement("h3", "h5 device-card-name mb-0", name);
  nameHeading.title = name;
  const editName = createElement("button", "btn btn-sm btn-link p-1 device-icon-button flex-shrink-0");
  editName.type = "button";
  editName.title = "Edit device name";
  editName.setAttribute("aria-label", `Edit name for ${name}`);
  setEditIcon(editName);
  editName.addEventListener("click", () => openDeviceEditor(device, "name"));
  nameRow.append(nameHeading, editName);
  heading.append(nameRow);

  const headerActions = createElement("div", "d-flex align-items-center gap-1 flex-shrink-0");
  const statusClass = playback?.status === "Playing"
    ? "text-bg-success"
    : playback?.status === "Starting"
      ? "text-bg-primary"
      : playback?.status === "Paused"
        ? "text-bg-warning"
        : "text-bg-secondary";
  const status = createElement(
    "span",
    `badge rounded-pill ${statusClass} text-nowrap`,
    playback?.status || "No playback recorded");
  const remove = createElement("button", "btn btn-sm btn-link p-1 device-icon-button device-icon-danger flex-shrink-0");
  remove.type = "button";
  remove.title = "Remove device";
  remove.setAttribute("aria-label", `Remove ${name}`);
  setTrashIcon(remove);
  remove.addEventListener("click", () => {
    pendingRemoveDevice = { deviceId: device.deviceId, name };
    removeDescription.textContent = `Remove "${name}" from saved device mappings? This does not affect Alexa or Music Assistant.`;
    removeDialog.showModal();
    removeCancel.focus();
  });
  headerActions.append(status, remove);
  heading.append(headerActions);
  body.append(heading);

  addDeviceId(body, device.deviceId);

  const track = createElement("div", "device-track d-flex gap-3 align-items-center mt-3");
  track.append(resolveDeviceArtwork(device.deviceId, playback?.imageUrl, playback?.title));

  const trackDetails = createElement("div", "min-w-0");
  trackDetails.append(createElement(
    "div",
    "device-track-title",
    playback?.title || "No stream recorded for this Echo"));
  const artist = [playback?.artist, playback?.album].filter(Boolean).join(" · ");
  trackDetails.append(createElement(
    "div",
    "small text-secondary device-track-artist",
    artist || (playback
      ? "Artist information unavailable"
      : "Playback details appear after Alexa receives a Play directive.")));
  track.append(trackDetails);
  body.append(track);

  const details = createElement("div", "device-card-details mt-3");
  const player = createElement("div");
  const playerHeader = createElement("div", "d-flex flex-wrap align-items-center gap-2");
  playerHeader.append(createElement("span", "metric-label", "MA player"));
  const linkStatus = resolveLinkStatus(device);
  playerHeader.append(createElement(
    "span",
    `badge rounded-pill ${linkStatus.badgeClass}`,
    linkStatus.label));
  player.append(playerHeader);
  const hasPlayer = Boolean(device.playerId?.trim());
  const playerRow = createElement("div", "device-player-row d-flex align-items-center gap-1 mt-1 min-w-0");
  playerRow.append(createElement("code", "text-break min-w-0", device.playerId || "Not linked"));
  const editPlayer = createElement(
    "button",
    `btn btn-sm btn-link p-1 device-icon-button flex-shrink-0${hasPlayer ? "" : " device-icon-primary"}`);
  editPlayer.type = "button";
  editPlayer.title = hasPlayer ? "Edit Music Assistant player" : "Link Music Assistant player";
  editPlayer.setAttribute("aria-label", `${editPlayer.title} for ${name}`);
  if (hasPlayer) setEditIcon(editPlayer);
  else setLinkIcon(editPlayer);
  editPlayer.addEventListener("click", () => openDeviceEditor(device, "player"));
  playerRow.append(editPlayer);
  player.append(playerRow);
  details.append(player);

  const seen = createElement("div");
  seen.append(createElement("span", "metric-label", "Last seen"));
  seen.append(createElement("span", "d-block small mt-1", formatTime(device.lastSeenUtc)));
  details.append(seen);
  if (playback?.streamUrl) {
    const key = `url:${device.deviceId}`;
    const streamWrap = createElement("div", "device-playback-updated");
    streamWrap.append(createElement("span", "metric-label d-block", "Stream URL"));
    const urlRow = createElement("div", "d-flex align-items-start gap-1 mt-1 min-w-0");
    const urlCode = createElement("code", "d-inline-block min-w-0 mw-100");
    urlCode.title = playback.streamUrl;

    const expandUrlButton = createElement("button", "btn btn-sm btn-link p-1 device-icon-button flex-shrink-0");
    expandUrlButton.type = "button";

    function syncUrlExpanded() {
      const expanded = expandedKeys.has(key);
      urlCode.textContent = expanded ? playback.streamUrl : formatCompactUrl(playback.streamUrl);
      urlCode.classList.toggle("text-truncate", !expanded);
      urlCode.classList.toggle("text-break", expanded);
      expandUrlButton.title = expanded ? "Collapse stream URL" : "Show full stream URL";
      expandUrlButton.setAttribute("aria-label", expandUrlButton.title);
      setExpandIcon(expandUrlButton, expanded);
    }

    expandUrlButton.addEventListener("click", () => {
      if (expandedKeys.has(key)) expandedKeys.delete(key);
      else expandedKeys.add(key);
      syncUrlExpanded();
    });
    syncUrlExpanded();

    urlRow.append(urlCode, expandUrlButton);

    if (clipboardAvailable) {
      const copyUrlButton = createElement("button", "btn btn-sm btn-link p-1 device-icon-button flex-shrink-0");
      copyUrlButton.type = "button";
      copyUrlButton.title = "Copy full stream URL";
      copyUrlButton.setAttribute("aria-label", "Copy full stream URL");
      setCopyIcon(copyUrlButton);
      copyUrlButton.addEventListener("click", async () => {
        const result = await copyText(playback.streamUrl);
        flashCopyFeedback(copyUrlButton, result.ok);
        if (result.ok) showToast("Stream URL copied to the clipboard.", { tone: "success" });
      });
      urlRow.append(copyUrlButton);
    }

    streamWrap.append(urlRow);
    details.append(streamWrap);
  }
  if (playback?.updatedAtUtc) {
    const updated = createElement("div", "device-playback-updated text-secondary");
    updated.textContent = `Playback updated ${formatTime(playback.updatedAtUtc)}`;
    details.append(updated);
  }
  body.append(details);

  card.append(body);
  column.append(card);
  return column;
}

removeCancel.addEventListener("click", () => removeDialog.close());
removeDialog.addEventListener("click", event => {
  if (event.target === removeDialog) removeDialog.close();
});
removeDialog.addEventListener("close", () => {
  pendingRemoveDevice = null;
  loadDevices();
});
removeConfirm.addEventListener("click", async () => {
  if (!pendingRemoveDevice) return;
  const { deviceId, name } = pendingRemoveDevice;
  removeConfirm.disabled = true;
  try {
    await deleteDevice(deviceId);
    hideAlert(errorBox);
    showToast(`Removed "${name}"`, { tone: "success" });
    removeDialog.close();
  } catch (error) {
    showDismissibleAlert(errorBox, error instanceof Error ? error.message : "Unable to remove device.");
    removeDialog.close();
  } finally {
    removeConfirm.disabled = false;
  }
});

function renderDevicesView(devices, maConfigured) {
  const noticeDismissed = readDismissedBanner(maNoticeStorageKey) === "1";
  maNotice?.classList.toggle("d-none", maConfigured || noticeDismissed);

  const activeIds = new Set(devices.map(item => item.deviceId));
  for (const cachedId of artworkCache.keys()) {
    if (!activeIds.has(cachedId)) artworkCache.delete(cachedId);
  }

  deviceCards.replaceChildren();
  document.getElementById("device-count").textContent =
    `${devices.length} ${devices.length === 1 ? "device" : "devices"}`;

  if (!devices.length) {
    deviceCards.append(createElement(
      "div",
      "col-12 text-center text-secondary py-4",
      "No Alexa devices have been detected yet. Start a request from an Echo, or add its ID below."));
    return;
  }

  for (const device of devices)
    deviceCards.append(createDeviceCard(device));
}

const devicesView = document.getElementById("view-devices");

async function loadDevices() {
  if (editDialog.open || removeDialog.open || document.hidden || devicesView?.classList.contains("d-none")) return;
  if (isLoading) {
    pendingReload = true;
    return;
  }

  isLoading = true;
  try {
    const [response, playersResponse] = await Promise.all([
      fetch("api/devices", { credentials: "same-origin" }),
      fetch("api/devices/players", { credentials: "same-origin" }).catch(() => null)
    ]);
    if (!response.ok) throw new Error(`Failed to load devices (HTTP ${response.status}).`);
    setFooterVersion(response.headers.get("X-Bridge-Version"));
    if (playersResponse?.ok) {
      const players = await playersResponse.json();
      updateAvailablePlayers(Array.isArray(players) ? players : []);
    }
    const maConfigured = response.headers.get("X-MusicAssistant-Api-Configured") === "true";
    const devices = await response.json();
    hideAlert(errorBox);
    renderDevicesView(devices, maConfigured);
  } catch (error) {
    showDismissibleAlert(errorBox, error instanceof Error ? error.message : "Unable to load devices.");
  } finally {
    isLoading = false;
    if (pendingReload) {
      pendingReload = false;
      loadDevices();
    }
  }
}

export function activateDevices() {
  loadDevices();
}

onTabVisible(loadDevices);
window.setInterval(loadDevices, 10_000);
editDialog.addEventListener("close", loadDevices);
