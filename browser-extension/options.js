// Options page: MatBiz address + API key, host permission request and connection test.
"use strict";

const $ = (id) => document.getElementById(id);
const LOCAL_HOSTS = new Set(["localhost", "127.0.0.1"]);

/** A host in the own network (MatBiz in the shop, without a certificate): localhost, private IPv4 ranges, *.local, *.lan, *.home.arpa or a name without dot. */
function isLocalNetwork(host) {
  if (LOCAL_HOSTS.has(host)) return true;
  if (/^10\./.test(host) || /^192\.168\./.test(host) || /^172\.(1[6-9]|2\d|3[01])\./.test(host)) return true;
  if (/\.(local|lan|home\.arpa)$/i.test(host)) return true;
  return !host.includes(".") && !host.includes(":");
}

function showMessage(text, kind) {
  const el = $("msg");
  el.textContent = text || "";
  el.className = "msg" + (kind ? " " + kind : "");
}

// Returns { baseUrl, apiKey, pattern } or throws an Error with a German message.
function readForm() {
  const raw = $("baseUrl").value.trim();
  const apiKey = $("apiKey").value.trim();
  if (!raw) throw new Error("Bitte die MatBiz-Adresse eintragen.");
  if (!/^https?:\/\//i.test(raw)) throw new Error("Die Adresse muss mit https:// (oder http:// im eigenen Netz) beginnen.");
  let url;
  try {
    url = new URL(raw);
  } catch {
    throw new Error("Die Adresse ist keine gültige URL.");
  }
  if (url.protocol === "http:" && !isLocalNetwork(url.hostname)) {
    throw new Error("Unverschlüsseltes http ist nur im eigenen Netz erlaubt (localhost, 192.168.…, 10.…, *.local). Im Internet bitte https verwenden.");
  }
  if (url.username || url.password) throw new Error("Die Adresse darf keinen Benutzernamen und kein Passwort enthalten.");
  if (!apiKey) throw new Error("Bitte den API-Schlüssel eintragen.");
  if (/\s/.test(apiKey)) throw new Error("Der API-Schlüssel darf keine Leerzeichen enthalten.");
  const baseUrl = url.origin + url.pathname.replace(/\/+$/, "");
  return { baseUrl, apiKey, pattern: `${url.protocol}//${url.hostname}/*` };
}

function renderChannels(channels) {
  const list = $("channels");
  list.replaceChildren();
  for (const c of channels || []) {
    const li = document.createElement("li");
    const how = c.automated ? "vom Server" : "über diese Erweiterung";
    li.textContent = `${c.enabled ? "✓" : "–"} ${c.name || c.channel}: ${c.enabled ? "eingeschaltet" : "ausgeschaltet"} (${how})`;
    list.append(li);
  }
}

// Must run synchronously inside the click handler: chrome.permissions.request needs the user gesture.
function saveAndConnect(test) {
  let values;
  try {
    values = readForm();
  } catch (e) {
    showMessage(e.message, "error");
    return;
  }
  $("baseUrl").value = values.baseUrl;
  $("save").disabled = $("test").disabled = true;
  renderChannels([]);

  chrome.permissions
    .request({ origins: [values.pattern] })
    .then(async (granted) => {
      await chrome.storage.local.set({ baseUrl: values.baseUrl, apiKey: values.apiKey });
      if (!granted) {
        showMessage(
          `Gespeichert, aber der Zugriff auf ${values.baseUrl} wurde nicht erlaubt. Ohne diese Erlaubnis kann die Erweiterung MatBiz nicht erreichen.`,
          "error"
        );
        return;
      }
      if (!test) {
        showMessage("Gespeichert.", "ok");
        return;
      }
      showMessage("Verbindung wird geprüft …");
      const res = await chrome.runtime.sendMessage({ type: "api", method: "GET", path: "/channels" });
      if (!res || res.error) {
        showMessage("Verbindung fehlgeschlagen: " + ((res && res.error) || "keine Antwort"), "error");
        return;
      }
      const enabled = (res.data || []).filter((c) => c.enabled);
      showMessage(
        enabled.length
          ? `Verbindung in Ordnung. ${enabled.length} Kanal/Kanäle eingeschaltet.`
          : "Verbindung in Ordnung, aber in MatBiz ist noch kein Vertriebskanal eingeschaltet.",
        "ok"
      );
      renderChannels(res.data);
    })
    .catch((e) => showMessage("Fehler: " + ((e && e.message) || e), "error"))
    .finally(() => {
      $("save").disabled = $("test").disabled = false;
    });
}

$("settings").addEventListener("submit", (event) => {
  event.preventDefault();
  saveAndConnect(false);
});

$("test").addEventListener("click", () => saveAndConnect(true));

$("toggleKey").addEventListener("click", () => {
  const input = $("apiKey");
  const show = input.type === "password";
  input.type = show ? "text" : "password";
  $("toggleKey").textContent = show ? "Verbergen" : "Anzeigen";
  $("toggleKey").setAttribute("aria-pressed", String(show));
});

chrome.storage.local
  .get(["baseUrl", "apiKey"])
  .then(({ baseUrl, apiKey }) => {
    $("baseUrl").value = baseUrl || "";
    $("apiKey").value = apiKey || "";
  })
  .catch((e) => showMessage("Einstellungen konnten nicht geladen werden: " + e.message, "error"));
