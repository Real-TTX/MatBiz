// MatBiz extension service worker: the only place that talks to the MatBiz API.
// RPC via chrome.runtime.onMessage:
//   { type: "api", method, path, body }  -> { data } | { error }
//   { type: "images", listingId }        -> { data: [{ name, type, dataUrl }], skipped } | { error }

const TIMEOUT_MS = 20000;
const MAX_IMAGES = 20;
const MAX_IMAGE_BYTES = 15 * 1024 * 1024;
const METHODS = new Set(["GET", "POST", "PUT", "PATCH", "DELETE"]);

class ApiError extends Error {}

// Host permission pattern for the configured MatBiz address (ports are ignored by match patterns).
function originPattern(baseUrl) {
  const u = new URL(baseUrl);
  return `${u.protocol}//${u.hostname}/*`;
}

async function loadSettings() {
  const { baseUrl, apiKey } = await chrome.storage.local.get(["baseUrl", "apiKey"]);
  if (!baseUrl || !apiKey) {
    throw new ApiError(
      "MatBiz ist noch nicht eingerichtet. Bitte in den Einstellungen Adresse und API-Schlüssel eintragen."
    );
  }
  const granted = await chrome.permissions.contains({ origins: [originPattern(baseUrl)] });
  if (!granted) {
    throw new ApiError(
      `Kein Zugriff auf ${baseUrl}. Bitte in den Einstellungen „Verbindung prüfen“ klicken und den Zugriff erlauben.`
    );
  }
  return { baseUrl, apiKey };
}

async function send(method, path, body, accept) {
  const { baseUrl, apiKey } = await loadSettings();
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), TIMEOUT_MS);
  const headers = { Authorization: `Bearer ${apiKey}`, Accept: accept };
  if (body !== undefined) headers["Content-Type"] = "application/json";
  try {
    const res = await fetch(baseUrl + path, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: controller.signal,
      credentials: "omit",
      cache: "no-store",
      redirect: "manual",
    });
    if (res.type === "opaqueredirect") {
      throw new ApiError(
        "MatBiz hat auf die Anmeldeseite umgeleitet. Stimmt die Adresse, und ist der API-Schlüssel gültig?"
      );
    }
    return res;
  } catch (e) {
    if (e instanceof ApiError) throw e;
    if (e && e.name === "AbortError") throw new ApiError("MatBiz antwortet nicht (Zeitüberschreitung).");
    throw new ApiError(`MatBiz ist nicht erreichbar (${baseUrl}). Läuft der Server, und stimmt die Adresse?`);
  } finally {
    clearTimeout(timer);
  }
}

async function describeError(res) {
  let problem = null;
  try {
    problem = JSON.parse(await res.text());
  } catch {
    // not JSON
  }
  const detail = problem && typeof problem.detail === "string" ? problem.detail : "";
  if (problem && problem.errors && typeof problem.errors === "object") {
    const messages = Object.values(problem.errors).flat().filter(Boolean);
    if (messages.length) return messages.join(" ");
  }
  switch (res.status) {
    case 400:
      return detail || (problem && problem.title) || "Die Anfrage wurde von MatBiz abgelehnt.";
    case 401:
      return "API-Schlüssel ungültig oder abgelaufen. Bitte in den Einstellungen prüfen.";
    case 403:
      return "Keine Berechtigung. Der API-Schlüssel braucht die Rechte channels.read, channels.write und products.read.";
    case 404:
      return detail || "Nicht gefunden. Ist das Modul „Vertriebskanäle“ eingeschaltet, und gibt es den Eintrag noch?";
    case 409:
      return detail || "Konflikt: Der Eintrag wurde inzwischen geändert. Bitte neu laden.";
    case 429:
      return "Zu viele Anfragen. Bitte kurz warten.";
    default:
      if (res.status >= 500) return `Fehler in MatBiz (HTTP ${res.status}).${detail ? " " + detail : ""}`;
      return detail || (problem && problem.title) || `Unerwartete Antwort von MatBiz (HTTP ${res.status}).`;
  }
}

async function api(method, path, body) {
  method = String(method || "GET").toUpperCase();
  if (!METHODS.has(method)) throw new ApiError(`Unbekannte Methode ${method}.`);
  if (typeof path !== "string" || !path.startsWith("/") || path.startsWith("//") || path.includes("://")) {
    throw new ApiError("Ungültiger API-Pfad.");
  }
  const res = await send(method, "/api/v1/channels" + path, body, "application/json");
  if (!res.ok) throw new ApiError(await describeError(res));
  const text = await res.text();
  if (!text) return null;
  try {
    return JSON.parse(text);
  } catch {
    throw new ApiError("Unerwartete Antwort von MatBiz (kein JSON). Stimmt die Adresse?");
  }
}

function toBase64(buffer) {
  const bytes = new Uint8Array(buffer);
  let binary = "";
  for (let i = 0; i < bytes.length; i += 0x8000) {
    binary += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
  }
  return btoa(binary);
}

const EXTENSIONS = { "image/jpeg": "jpg", "image/png": "png", "image/webp": "webp", "image/gif": "gif" };

async function images(listingId) {
  const id = Number(listingId);
  if (!Number.isInteger(id) || id <= 0) throw new ApiError("Ungültige Angebots-Nummer.");
  const ad = await api("GET", `/listings/${id}/ad`);
  const urls = Array.isArray(ad && ad.imageUrls) ? ad.imageUrls.slice(0, MAX_IMAGES) : [];
  const base = (ad && ad.ad && (ad.ad.number || ad.ad.productId)) || id;
  const result = [];
  let skipped = 0;
  for (let i = 0; i < urls.length; i++) {
    const url = urls[i];
    try {
      if (typeof url !== "string" || !url.startsWith("/") || url.startsWith("//")) throw new Error("bad url");
      const res = await send("GET", url, undefined, "image/*");
      const type = (res.headers.get("Content-Type") || "").split(";")[0].trim().toLowerCase();
      if (!res.ok || !type.startsWith("image/")) throw new Error(`HTTP ${res.status}`);
      const buffer = await res.arrayBuffer();
      if (buffer.byteLength === 0 || buffer.byteLength > MAX_IMAGE_BYTES) throw new Error("size");
      const name = `${String(base).replace(/[^\w.-]+/g, "_")}-${i + 1}.${EXTENSIONS[type] || "jpg"}`;
      result.push({ name, type, dataUrl: `data:${type};base64,${toBase64(buffer)}` });
    } catch (e) {
      if (e instanceof ApiError && result.length === 0 && i === 0 && /nicht erreichbar|eingerichtet|Zugriff/.test(e.message)) {
        throw e;
      }
      skipped++;
      console.warn("MatBiz: image skipped", url, e);
    }
  }
  return { data: result, skipped };
}

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  // Only the extension's own pages (popup, options) may use the API; content scripts may not.
  if (sender.id !== chrome.runtime.id || !String(sender.url || "").startsWith(chrome.runtime.getURL(""))) return;
  if (!message || (message.type !== "api" && message.type !== "images")) return;

  const work =
    message.type === "api"
      ? api(message.method, message.path, message.body).then((data) => ({ data }))
      : images(message.listingId);

  work
    .then(sendResponse)
    .catch((e) => {
      console.warn("MatBiz:", e);
      sendResponse({
        error: e instanceof ApiError ? e.message : `Unerwarteter Fehler: ${(e && e.message) || e}`,
      });
    });
  return true; // async response
});
