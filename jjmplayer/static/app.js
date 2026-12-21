const state = { busy: false };

const $ = (id) => document.getElementById(id);

async function api(path, options) {
  const response = await fetch(path, options);
  const data = await response.json();
  if (!response.ok) throw new Error(data.error || "Request failed");
  return data;
}

function setError(message) {
  $("error").textContent = message || "";
}

function renderStatus(status) {
  const pill = $("linkState");
  if (status.simulating) {
    pill.textContent = "Practice mode";
    pill.className = "pill practice";
  } else if (status.connected) {
    pill.textContent = status.sending ? "Sending to card" : "Card link open";
    pill.className = "pill live";
  } else {
    pill.textContent = "Not connected";
    pill.className = "pill";
  }
  $("sourceLabel").textContent = status.source;
  $("frameMeta").textContent = `${status.width} × ${status.height} · ${status.frames_sent} frames sent · ${status.fps} fps`;
  $("hint").textContent = "";
  if (status.last_error) setError(status.last_error);
  const list = $("cards");
  list.innerHTML = "";
  if (status.connected && status.cards.length === 0) {
    const item = document.createElement("li");
    item.textContent = "No receiving card answered on this port.";
    list.appendChild(item);
  }
  for (const card of status.cards) {
    const item = document.createElement("li");
    item.textContent = card.label;
    list.appendChild(item);
  }
  if (document.activeElement !== $("width")) $("width").value = status.width;
  if (document.activeElement !== $("height")) $("height").value = status.height;
  $("brightness").value = status.brightness;
  $("brightnessValue").textContent = status.brightness;
  $("colorOrder").value = status.color_order;
  $("fps").value = String(status.fps);
  $("duplicate").checked = status.duplicate;
}

async function refreshPreview() {
  $("preview").src = `/api/preview.png?t=${Date.now()}`;
}

async function refresh() {
  try {
    const status = await api("/api/status");
    renderStatus(status);
    await refreshPreview();
  } catch (error) {
    setError(error.message);
  }
}

async function loadInterfaces() {
  const data = await api("/api/interfaces");
  const select = $("iface");
  select.innerHTML = "";
  if (!data.interfaces.length) {
    const option = document.createElement("option");
    option.value = "";
    option.textContent = "No Ethernet port found";
    select.appendChild(option);
    return;
  }
  for (const iface of data.interfaces) {
    const option = document.createElement("option");
    option.value = iface.name;
    option.textContent = iface.label;
    select.appendChild(option);
  }
}

async function withBusy(work) {
  if (state.busy) return;
  state.busy = true;
  setError("");
  try {
    await work();
    await refresh();
  } catch (error) {
    setError(error.message);
  } finally {
    state.busy = false;
  }
}

async function applySettings() {
  await api("/api/configure", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({
      width: Number($("width").value),
      height: Number($("height").value),
      color_order: $("colorOrder").value,
      fps: Number($("fps").value),
      duplicate: $("duplicate").checked,
      brightness: Number($("brightness").value),
    }),
  });
}

$("discoverBtn").addEventListener("click", () => withBusy(async () => {
  await applySettings();
  await api("/api/discover", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ iface: $("iface").value, simulate: false }),
  });
}));

$("practiceBtn").addEventListener("click", () => withBusy(async () => {
  await applySettings();
  await api("/api/discover", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ simulate: true }),
  });
}));

$("patterns").addEventListener("click", (event) => {
  const button = event.target.closest("button");
  if (!button) return;
  withBusy(async () => {
    await applySettings();
    await api("/api/pattern", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ name: button.dataset.pattern }),
    });
  });
});

$("brightness").addEventListener("input", () => {
  $("brightnessValue").textContent = $("brightness").value;
});

$("brightness").addEventListener("change", () => withBusy(async () => {
  await api("/api/brightness", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ value: Number($("brightness").value) }),
  });
}));

for (const id of ["width", "height", "colorOrder", "fps", "duplicate"]) {
  $(id).addEventListener("change", () => withBusy(applySettings));
}

async function upload(kind, file) {
  await applySettings();
  const headers = {
    "X-Filename": file.name,
    "X-Fit": $("fit").value,
    "Content-Type": "application/octet-stream",
  };
  if (kind === "video") headers["X-Loop"] = $("loopVideo").checked ? "1" : "0";
  await api(`/api/${kind}`, { method: "POST", headers, body: file });
}

$("imageFile").addEventListener("change", () => {
  const file = $("imageFile").files[0];
  if (file) withBusy(() => upload("image", file));
});

$("videoFile").addEventListener("change", () => {
  const file = $("videoFile").files[0];
  if (file) withBusy(() => upload("video", file));
});

$("blankBtn").addEventListener("click", () => withBusy(() => api("/api/blank", { method: "POST" })));
$("stopBtn").addEventListener("click", () => withBusy(() => api("/api/stop", { method: "POST" })));

loadInterfaces().then(refresh);
setInterval(refresh, 700);
