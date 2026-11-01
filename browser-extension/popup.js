// Popup: task list per channel, form filling, status reports, "sold" and "offer article".
"use strict";

const F = globalThis.MatBizFormat;
const $ = (id) => document.getElementById(id);
const ALL = "all";
const GROUPS = [
  ["end", "Beenden"],
  ["publish", "Einstellen"],
  ["update", "Ändern"],
];

const state = {
  tab: null, // active tab
  tabChannel: null, // channel of the active tab, or null
  channel: ALL, // selected channel id or ALL
  channels: null, // GET /channels result
  activeListings: null, // cache for "Verkauft melden"
};

// ---------- small helpers ----------

// Creates an element. Props: class, on<event> handlers, other attributes. Children: nodes or strings.
function h(tag, props, ...children) {
  const el = document.createElement(tag);
  for (const [key, value] of Object.entries(props || {})) {
    if (value == null || value === false) continue;
    if (key === "class") el.className = value;
    else if (key.startsWith("on") && typeof value === "function") el.addEventListener(key.slice(2), value);
    else el.setAttribute(key, value === true ? "" : String(value));
  }
  for (const child of children.flat()) {
    if (child == null || child === false) continue;
    el.append(child instanceof Node ? child : String(child));
  }
  return el;
}

function showMessage(text, kind) {
  const el = $("msg");
  el.textContent = text || "";
  el.className = "msg" + (kind ? " " + kind : "");
  if (text && kind === "error") el.scrollIntoView({ block: "nearest" });
}

async function call(message) {
  let res;
  try {
    res = await chrome.runtime.sendMessage(message);
  } catch (e) {
    throw new Error("Der Hintergrunddienst der Erweiterung antwortet nicht: " + e.message);
  }
  if (!res) throw new Error("Keine Antwort vom Hintergrunddienst der Erweiterung.");
  if (res.error) throw new Error(res.error);
  return res;
}

const api = (method, path, body) => call({ type: "api", method, path, body }).then((r) => r.data);

// Runs an async action with the button disabled; every error ends up as a German message.
async function withBusy(button, action) {
  const label = button.textContent;
  button.disabled = true;
  button.textContent = label + " …";
  try {
    await action();
  } catch (e) {
    showMessage((e && e.message) || String(e), "error");
  } finally {
    button.disabled = false;
    button.textContent = label;
  }
}

function debounce(fn, ms) {
  let timer = 0;
  return (...args) => {
    clearTimeout(timer);
    timer = setTimeout(() => fn(...args), ms);
  };
}

function singleChannel() {
  return state.channel === ALL ? null : F.channelById(state.channel);
}

function channelInfo(id) {
  return Array.isArray(state.channels) ? state.channels.find((c) => c.channel === id) : null;
}

// Parses "1.234,56", "1234,56" or "1234.56"; empty -> null; invalid -> NaN.
function parsePrice(text) {
  let v = String(text || "").trim().replace(/\s|€/g, "");
  if (!v) return null;
  if (v.includes(",")) v = v.replace(/\./g, "").replace(",", ".");
  const n = Number(v);
  return isFinite(n) && n >= 0 ? Math.round(n * 100) / 100 : NaN;
}

function formatPriceInput(value) {
  return typeof value === "number" ? value.toFixed(2).replace(".", ",") : "";
}

// ---------- tasks ----------

async function loadTasks() {
  const box = $("tasks");
  box.setAttribute("aria-busy", "true");
  box.replaceChildren(h("p", { class: "empty" }, "Lade Aufgaben …"));
  const scope = singleChannel()
    ? [singleChannel()]
    : F.CHANNELS.filter((c) => {
        const info = channelInfo(c.id);
        return !info || info.enabled;
      });
  const results = await Promise.allSettled(
    scope.map((c) => api("GET", `/tasks?channel=${encodeURIComponent(c.id)}`))
  );
  const tasks = [];
  const errors = [];
  results.forEach((r, i) => {
    if (r.status === "fulfilled") tasks.push(...(Array.isArray(r.value) ? r.value : []));
    else errors.push(`${scope[i].label}: ${r.reason.message}`);
  });
  renderTasks(tasks, scope);
  if (errors.length) showMessage("Aufgaben konnten nicht geladen werden.\n" + errors.join("\n"), "error");
  box.setAttribute("aria-busy", "false");
}

function renderTasks(tasks, scope) {
  const nodes = [];
  for (const c of scope) {
    const info = channelInfo(c.id);
    if (info && !info.enabled) {
      nodes.push(h("p", { class: "msg warn" }, `${c.label} ist in MatBiz ausgeschaltet.`));
    }
  }
  if (!tasks.length) {
    const where = singleChannel() ? singleChannel().label : "die Kanäle";
    nodes.push(h("p", { class: "empty" }, `Nichts zu tun für ${where}.`));
  }
  for (const [action, label] of GROUPS) {
    const items = tasks.filter((t) => t.action === action && t.listing);
    if (!items.length) continue;
    nodes.push(h("h2", {}, label, " ", h("span", { class: "count" }, `(${items.length})`)));
    nodes.push(...items.map(taskCard));
  }
  $("tasks").replaceChildren(...nodes);
}

function listingHeader(l) {
  const ch = F.channelById(l.channel);
  const meta = [`Nr. ${l.productNumber || "–"}`, F.euro(l.price)];
  if (state.channel === ALL && ch) meta.push(ch.label);
  return [
    h("div", { class: "name" }, l.productName || `Artikel ${l.productId}`),
    h("div", { class: "meta" }, meta.join(" · ")),
    l.title ? h("div", { class: "title" }, `„${l.title}“`) : null,
  ];
}

function taskCard(task) {
  const l = task.listing;
  const actions = h("div", { class: "actions" });
  const extra = h("div");
  const card = h(
    "article",
    { class: "card", "aria-label": l.productName || `Artikel ${l.productId}` },
    listingHeader(l),
    task.action === "end" && l.endReason ? h("div", { class: "meta" }, `Grund: ${l.endReason}`) : null,
    l.lastError ? h("div", { class: "error-text" }, `Letzter Fehler: ${l.lastError}`) : null,
    actions,
    extra
  );

  const button = (text, onClick, cls) =>
    h("button", { type: "button", class: cls, onclick: (e) => onClick(e.currentTarget) }, text);

  if (task.action === "publish" || task.action === "update") {
    actions.append(button("Formular ausfüllen", (b) => withBusy(b, () => fillForm(task)), "primary"));
    if (task.action === "publish") {
      actions.append(button("Ist online", () => togglePublishedForm(task, extra)));
    } else {
      actions.append(
        button("Ist geändert", (b) =>
          withBusy(b, () => report(`/listings/${l.id}/updated`, undefined, "Als geändert gemeldet."))
        )
      );
    }
    actions.append(button("Text kopieren", (b) => withBusy(b, () => copyAd(task, "plain"))));
    if (l.channel === "HifiForum") {
      actions.append(button("BBCode kopieren", (b) => withBusy(b, () => copyAd(task, "bbcode"))));
    }
  } else if (task.action === "end") {
    if (l.externalUrl && F.isHttpUrl(l.externalUrl)) {
      actions.append(button("Anzeige öffnen", () => chrome.tabs.create({ url: l.externalUrl })));
    } else {
      actions.append(h("span", { class: "hint" }, "Keine Adresse der Anzeige bekannt."));
    }
    actions.append(
      button(
        "Ist gelöscht",
        (b) => withBusy(b, () => report(`/listings/${l.id}/ended`, undefined, "Als gelöscht gemeldet.")),
        "danger"
      )
    );
  }
  return card;
}

async function report(path, body, okText) {
  await api("POST", path, body);
  showMessage(okText, "ok");
  state.activeListings = null;
  await loadTasks();
  if ($("soldBox").open) await renderSold();
}

// Ad data with the channel-specific title/price of the listing.
async function fetchAd(task) {
  const l = task.listing;
  const data = await api("GET", `/listings/${l.id}/ad`);
  if (!data || !data.ad) throw new Error("MatBiz hat keine Anzeigendaten geliefert.");
  const ad = Object.assign({}, data.ad);
  if (l.title) ad.title = l.title;
  if (typeof l.price === "number") ad.price = l.price;
  ad.channelCategory = data.channelCategory || l.channelCategory || null;
  return ad;
}

async function copyAd(task, kind) {
  const ad = await fetchAd(task);
  const text = kind === "bbcode" ? F.toBbCode(ad) : F.plainText(ad);
  await navigator.clipboard.writeText(text);
  showMessage(
    kind === "bbcode"
      ? "BBCode kopiert. Bilder bitte im Forum von Hand hochladen."
      : "Titel und Text in die Zwischenablage kopiert.",
    "ok"
  );
}

async function sendToTab(tab, channel, message) {
  try {
    return await chrome.tabs.sendMessage(tab.id, message);
  } catch {
    // No content script yet (tab was open before the extension was installed/updated): inject and retry.
    try {
      await chrome.scripting.executeScript({
        target: { tabId: tab.id },
        files: ["shared/format.js", "content/common.js", channel.script],
      });
    } catch (e) {
      throw new Error(`Die Seite lässt sich nicht ausfüllen (${e.message}). Bitte die Seite neu laden.`);
    }
    return await chrome.tabs.sendMessage(tab.id, message);
  }
}

async function fillForm(task) {
  const l = task.listing;
  const ch = F.channelById(l.channel);
  if (!ch) throw new Error(`Der Kanal ${l.channel} wird von der Erweiterung nicht unterstützt.`);
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  const tabChannel = F.channelForUrl(tab && tab.url);
  if (!tab || !tabChannel || tabChannel.id !== ch.id) {
    const page = task.action === "publish" ? "die Seite „Anzeige aufgeben“" : "die Bearbeiten-Seite der Anzeige";
    throw new Error(`Bitte im aktiven Tab zuerst ${page} auf ${ch.label} öffnen und dann erneut klicken.`);
  }

  showMessage(task.action === "publish" ? "Lade Anzeige und Bilder aus MatBiz …" : "Lade Anzeige aus MatBiz …");
  const ad = await fetchAd(task);
  let images = [];
  let skipped = 0;
  if (task.action === "publish" && ch.id !== "HifiForum") {
    const r = await call({ type: "images", listingId: l.id });
    images = Array.isArray(r.data) ? r.data : [];
    skipped = r.skipped || 0;
  }

  const res = await sendToTab(tab, ch, { type: "fill", action: task.action, ad, images });
  if (!res || !res.ok) {
    throw new Error("Formular konnte nicht ausgefüllt werden: " + ((res && res.error) || "keine Antwort von der Seite."));
  }
  const lines = [];
  lines.push(res.filled.length ? `Ausgefüllt: ${res.filled.join(", ")}.` : "Keine passenden Felder gefunden.");
  if (res.missing.length) lines.push(`Bitte von Hand: ${res.missing.join(", ")}.`);
  if (skipped) lines.push(`${skipped} Bild(er) konnten nicht geladen werden.`);
  if (ad.channelCategory) lines.push(`Kategorie: ${ad.channelCategory}`);
  if (task.action === "update") lines.push("Bilder bei Änderungen bitte von Hand prüfen.");
  lines.push("Bitte alles prüfen und selbst absenden.");
  showMessage(lines.join("\n"), res.filled.length ? "ok" : "warn");
}

function togglePublishedForm(task, container) {
  if (container.firstChild) {
    container.replaceChildren();
    return;
  }
  const l = task.listing;
  const onSite = state.tab && state.tabChannel && state.tabChannel.id === l.channel;
  const tabUrl = onSite ? state.tab.url : "";
  const urlInput = h("input", { type: "url", value: tabUrl, placeholder: "https://…", spellcheck: "false" });
  const idInput = h("input", { type: "text", value: (tabUrl && F.extractAdId(l.channel, tabUrl)) || "" });
  const submit = h("button", { type: "submit", class: "primary" }, "Online melden");
  const form = h(
    "form",
    { class: "inline-form" },
    h("label", { class: "field" }, h("span", {}, "Adresse der Anzeige"), urlInput),
    h("label", { class: "field" }, h("span", {}, "Anzeigen-Nr. (optional)"), idInput),
    h("p", { class: "hint" }, "Am besten auf der Seite der fertigen Anzeige öffnen – dann sind Adresse und Nummer schon eingetragen."),
    h(
      "div",
      { class: "actions" },
      submit,
      h("button", { type: "button", onclick: () => container.replaceChildren() }, "Abbrechen")
    )
  );
  form.addEventListener("submit", (event) => {
    event.preventDefault();
    const url = urlInput.value.trim();
    const externalId = idInput.value.trim();
    if (url && !F.isHttpUrl(url)) {
      showMessage("Die Adresse der Anzeige muss mit http:// oder https:// beginnen.", "error");
      urlInput.focus();
      return;
    }
    withBusy(submit, () =>
      report(
        `/listings/${l.id}/published`,
        { externalId: externalId || null, url: url || null },
        "Als online gemeldet."
      )
    );
  });
  container.append(form);
  urlInput.focus();
}

// ---------- "Verkauft melden" ----------

let soldToken = 0;

async function renderSold() {
  const list = $("soldList");
  const ch = singleChannel();
  if (!ch) {
    list.replaceChildren(h("p", { class: "hint" }, "Bitte oben einen Kanal wählen."));
    return;
  }
  const token = ++soldToken;
  try {
    if (!state.activeListings) {
      list.replaceChildren(h("p", { class: "empty" }, "Lade aktive Anzeigen …"));
      const r = await api("GET", `/listings?channel=${encodeURIComponent(ch.id)}&status=Active&pageSize=200`);
      state.activeListings = (r && Array.isArray(r.items) && r.items) || [];
    }
  } catch (e) {
    if (token === soldToken) list.replaceChildren(h("p", { class: "msg error" }, e.message));
    return;
  }
  if (token !== soldToken) return;
  const q = $("soldSearch").value.trim().toLowerCase();
  const matches = state.activeListings
    .filter((l) => !q || [l.productName, l.productNumber, l.title].some((v) => String(v || "").toLowerCase().includes(q)))
    .slice(0, 20);
  if (!matches.length) {
    list.replaceChildren(
      h("p", { class: "empty" }, q ? "Keine passende aktive Anzeige." : `Keine aktiven Anzeigen auf ${ch.label}.`)
    );
    return;
  }
  list.replaceChildren(...matches.map(soldCard));
}

function soldCard(l) {
  const extra = h("div");
  const toggle = h("button", { type: "button", onclick: () => toggleSoldForm(l, extra) }, "Verkauft");
  return h("article", { class: "card" }, listingHeader(l), h("div", { class: "actions" }, toggle), extra);
}

function toggleSoldForm(l, container) {
  if (container.firstChild) {
    container.replaceChildren();
    return;
  }
  const priceInput = h("input", { type: "text", inputmode: "decimal", value: formatPriceInput(l.price) });
  const buyerInput = h("input", { type: "text", autocomplete: "off" });
  const submit = h("button", { type: "submit", class: "primary" }, "Verkauf melden");
  const form = h(
    "form",
    { class: "inline-form" },
    h("label", { class: "field" }, h("span", {}, "Verkaufspreis (€)"), priceInput),
    h("label", { class: "field" }, h("span", {}, "Käufer (optional)"), buyerInput),
    h(
      "div",
      { class: "actions" },
      submit,
      h("button", { type: "button", onclick: () => container.replaceChildren() }, "Abbrechen")
    )
  );
  form.addEventListener("submit", (event) => {
    event.preventDefault();
    const price = parsePrice(priceInput.value);
    if (Number.isNaN(price)) {
      showMessage("Bitte einen gültigen Preis eintragen, z. B. 249,00.", "error");
      priceInput.focus();
      return;
    }
    withBusy(submit, async () => {
      await api("POST", `/listings/${l.id}/sold`, { price, buyerName: buyerInput.value.trim() || null });
      showMessage("Verkauf gemeldet. MatBiz beendet die anderen Angebote und legt einen Auftrag an.", "ok");
      state.activeListings = null;
      await Promise.all([renderSold(), loadTasks()]);
    });
  });
  container.append(form);
  priceInput.focus();
}

// ---------- "Artikel anbieten" ----------

let offerToken = 0;

async function renderOffer() {
  const list = $("offerList");
  const ch = singleChannel();
  if (!ch) {
    list.replaceChildren(h("p", { class: "hint" }, "Bitte oben einen Kanal wählen."));
    return;
  }
  const q = $("offerSearch").value.trim();
  const token = ++offerToken;
  if (q.length < 2) {
    list.replaceChildren();
    return;
  }
  list.replaceChildren(h("p", { class: "empty" }, "Suche …"));
  let items;
  try {
    items = await api("GET", `/products?q=${encodeURIComponent(q)}`);
  } catch (e) {
    if (token === offerToken) list.replaceChildren(h("p", { class: "msg error" }, e.message));
    return;
  }
  if (token !== offerToken) return;
  items = Array.isArray(items) ? items.slice(0, 20) : [];
  if (!items.length) {
    list.replaceChildren(h("p", { class: "empty" }, "Kein Artikel gefunden."));
    return;
  }
  list.replaceChildren(...items.map((p) => productCard(p, ch)));
}

function productCard(p, ch) {
  const meta = [`Nr. ${p.number || "–"}`, p.manufacturer, p.condition, F.euro(p.finalPrice)].filter(Boolean);
  const offer = h("button", { type: "button", class: "primary" }, `Auf ${ch.label} anbieten`);
  offer.addEventListener("click", () =>
    withBusy(offer, async () => {
      const dto = await api("POST", "/listings", { productId: p.productId, channel: ch.id });
      showMessage(`Angebot angelegt: „${(dto && dto.title) || p.name}“ steht jetzt unter „Einstellen“.`, "ok");
      await loadTasks();
    })
  );
  return h(
    "article",
    { class: "card" },
    h(
      "div",
      { class: "name" },
      p.name || `Artikel ${p.productId}`,
      p.isUnique ? [" ", h("span", { class: "badge" }, "Einzelstück")] : null,
      p.marginScheme ? [" ", h("span", { class: "badge" }, "§ 25a")] : null
    ),
    h("div", { class: "meta" }, meta.join(" · ")),
    h("div", { class: "actions" }, offer)
  );
}

// ---------- setup ----------

function refreshAll() {
  state.activeListings = null;
  showMessage("");
  loadTasks();
  if ($("soldBox").open) renderSold();
  if ($("offerBox").open) renderOffer();
}

async function init() {
  const select = $("channel");
  select.append(h("option", { value: ALL }, "Alle Kanäle"), ...F.CHANNELS.map((c) => h("option", { value: c.id }, c.label)));

  $("openOptions").addEventListener("click", () => chrome.runtime.openOptionsPage());
  $("openSetup").addEventListener("click", () => chrome.runtime.openOptionsPage());

  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  state.tab = tab || null;
  state.tabChannel = F.channelForUrl(tab && tab.url);
  state.channel = state.tabChannel ? state.tabChannel.id : ALL;
  select.value = state.channel;

  const { baseUrl, apiKey } = await chrome.storage.local.get(["baseUrl", "apiKey"]);
  if (!baseUrl || !apiKey) {
    $("setup").hidden = false;
    select.disabled = true;
    $("reload").disabled = true;
    return;
  }
  $("work").hidden = false;

  select.addEventListener("change", () => {
    state.channel = select.value;
    refreshAll();
  });
  $("reload").addEventListener("click", refreshAll);
  $("soldBox").addEventListener("toggle", () => $("soldBox").open && renderSold());
  $("offerBox").addEventListener("toggle", () => $("offerBox").open && renderOffer());
  $("soldSearch").addEventListener("input", debounce(renderSold, 150));
  $("offerSearch").addEventListener("input", debounce(renderOffer, 300));

  try {
    state.channels = await api("GET", "/channels");
  } catch {
    state.channels = null; // loadTasks reports the error
  }
  await loadTasks();
}

init().catch((e) => showMessage("Fehler beim Start: " + ((e && e.message) || e), "error"));
