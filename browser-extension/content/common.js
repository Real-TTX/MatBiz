// Shared content-script helpers (classic script). Exposes globalThis.MatBizContent.
// Content scripts never call the MatBiz API: ad data and images come from the popup.
(function () {
  "use strict";
  // An instance left over from a reloaded extension has a dead runtime: replace it.
  if (globalThis.MatBizContent && globalThis.MatBizContent.isAlive()) return;

  const runtime = chrome.runtime;
  function isAlive() {
    try {
      return Boolean(runtime && runtime.id);
    } catch {
      return false;
    }
  }
  let registered = false;

  const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

  // ---------- setting values ----------

  function nativeSetter(el) {
    const proto =
      el instanceof HTMLTextAreaElement
        ? HTMLTextAreaElement.prototype
        : el instanceof HTMLSelectElement
          ? HTMLSelectElement.prototype
          : HTMLInputElement.prototype;
    const desc = Object.getOwnPropertyDescriptor(proto, "value");
    return desc && desc.set;
  }

  function fire(el, type) {
    el.dispatchEvent(new Event(type, { bubbles: true }));
  }

  // Sets a value so that React/Vue-controlled fields notice it.
  function setValue(el, value) {
    if (!el) return false;
    const text = value == null ? "" : String(value);
    el.focus();
    if (el.isContentEditable) {
      el.replaceChildren();
      text.split("\n").forEach((line, i) => {
        if (i > 0) el.append(document.createElement("br"));
        if (line) el.append(document.createTextNode(line));
      });
      el.dispatchEvent(new InputEvent("input", { bubbles: true, inputType: "insertText", data: text }));
    } else {
      const setter = nativeSetter(el);
      if (setter) setter.call(el, text);
      else el.value = text;
      fire(el, "input");
      fire(el, "change");
    }
    el.blur();
    return true;
  }

  // Selects the first option matching the predicate in a native <select>.
  function setSelect(el, predicate) {
    if (!(el instanceof HTMLSelectElement)) return false;
    const option = Array.from(el.options).find(predicate);
    if (!option) return false;
    const setter = nativeSetter(el);
    if (setter) setter.call(el, option.value);
    else el.value = option.value;
    fire(el, "input");
    fire(el, "change");
    return true;
  }

  function dataUrlToFile(image) {
    const comma = image.dataUrl.indexOf(",");
    const binary = atob(image.dataUrl.slice(comma + 1));
    const bytes = new Uint8Array(binary.length);
    for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
    return new File([bytes], image.name, { type: image.type });
  }

  // Puts files into an <input type=file> via DataTransfer. Returns the number of files attached.
  function attachFiles(input, images) {
    if (!input || !images || !images.length) return 0;
    const files = images.map(dataUrlToFile);
    const chosen = input.multiple ? files : files.slice(0, 1);
    const dt = new DataTransfer();
    chosen.forEach((f) => dt.items.add(f));
    input.files = dt.files;
    fire(input, "input");
    fire(input, "change");
    return chosen.length;
  }

  function findFileInput() {
    return (
      document.querySelector('input[type="file"][accept*="image"]') || document.querySelector('input[type="file"]')
    );
  }

  // ---------- heuristic field finder ----------

  const KEYWORDS = {
    title: ["titel", "title", "überschrift", "ueberschrift", "betreff", "subject", "thema", "headline"],
    price: ["preis", "price", "betrag", "amount", "kosten"],
    description: ["beschreibung", "description", "nachricht", "message", "inhalt", "content", "body", "text"],
  };
  const EXCLUDE = ["such", "search", "login", "passwort", "password", "email", "e-mail", "plz", "zip", "telefon", "phone"];
  const TEXT_TYPES = new Set(["", "text", "number", "tel"]);

  function describe(el) {
    const parts = [el.id, el.name, el.getAttribute("placeholder"), el.getAttribute("aria-label"), el.title];
    if (el.labels) for (const label of el.labels) parts.push(label.textContent);
    const labelledBy = el.getAttribute("aria-labelledby");
    if (labelledBy) {
      for (const id of labelledBy.split(/\s+/)) {
        const ref = document.getElementById(id);
        if (ref) parts.push(ref.textContent);
      }
    }
    const wrap = el.closest("label");
    if (wrap) parts.push(wrap.textContent);
    return parts.filter(Boolean).join(" ").toLowerCase();
  }

  function isVisible(el) {
    const rect = el.getBoundingClientRect();
    if (rect.width === 0 || rect.height === 0) return false;
    const style = getComputedStyle(el);
    return style.visibility !== "hidden" && style.display !== "none";
  }

  function candidates() {
    const list = [];
    for (const el of document.querySelectorAll("input, textarea, [contenteditable='true'], [contenteditable='']")) {
      if (el.disabled || el.readOnly) continue;
      if (el instanceof HTMLInputElement && !TEXT_TYPES.has((el.getAttribute("type") || "").toLowerCase())) continue;
      if (el.name === "q") continue;
      list.push(el);
    }
    return list;
  }

  // Best field for kind ("title" | "price" | "description"), skipping elements in `used`.
  function findField(kind, used) {
    let best = null;
    let bestScore = 0;
    for (const el of candidates()) {
      if (used && used.has(el)) continue;
      const text = describe(el);
      if (EXCLUDE.some((w) => text.includes(w))) continue;
      let score = 0;
      KEYWORDS[kind].forEach((word, i) => {
        if (text.includes(word)) score += word === "text" ? 1 : 10 - Math.min(i, 5);
      });
      if (score === 0) continue;
      const isArea = el instanceof HTMLTextAreaElement || el.isContentEditable;
      if (kind === "description") score += isArea ? 6 : -6;
      else score += isArea ? -8 : 2;
      if (kind === "price" && el.getAttribute("type") === "number") score += 2;
      if (!isVisible(el)) score -= 4;
      if (score > bestScore) {
        best = el;
        bestScore = score;
      }
    }
    return best;
  }

  // Price as text: whole euros, or with decimals ("," for text fields, "." for number fields).
  function priceText(el, price, wholeEuros) {
    if (wholeEuros) return String(Math.round(price));
    const fixed = price.toFixed(2);
    return el.getAttribute("type") === "number" ? fixed : fixed.replace(".", ",");
  }

  // Collects what was filled / missing, in German field names.
  function createResult() {
    return { filled: [], missing: [], used: new Set() };
  }

  // Sets `value` into the element found by `selector`, falling back to the heuristic finder.
  function fillField(result, label, selector, kind, value) {
    if (value == null || value === "") {
      result.missing.push(label);
      return null;
    }
    const el = (selector && document.querySelector(selector)) || findField(kind, result.used);
    if (!el) {
      result.missing.push(label);
      return null;
    }
    result.used.add(el);
    const text = typeof value === "function" ? value(el) : value;
    setValue(el, text);
    result.filled.push(label);
    return el;
  }

  function fillImages(result, images, selector) {
    if (!images || !images.length) return;
    const input = (selector && document.querySelector(selector)) || findFileInput();
    if (!input) {
      result.missing.push("Bilder");
      return;
    }
    try {
      const n = attachFiles(input, images);
      result.filled.push(n === 1 ? "1 Bild" : `${n} Bilder`);
      if (n < images.length) result.missing.push(`weitere ${images.length - n} Bilder`);
    } catch (e) {
      console.warn("MatBiz: attaching images failed", e);
      result.missing.push("Bilder");
    }
  }

  // Generic filler for sites with unknown selectors. Title is set last (frameworks may re-render).
  async function heuristicFill(ad, images, options) {
    const opts = Object.assign({ format: "plain", titleMax: 200, descMax: 20000, wholeEuros: false, priceOptional: false }, options);
    const result = createResult();
    const F = globalThis.MatBizFormat;
    const description = opts.format === "bbcode" ? F.toBbCode(ad, { withTitle: false }) : ad.text || "";
    fillField(result, "Beschreibung", null, "description", description.slice(0, opts.descMax));
    if (typeof ad.price === "number") {
      const el = findField("price", result.used);
      if (el) {
        result.used.add(el);
        setValue(el, priceText(el, ad.price, opts.wholeEuros));
        result.filled.push("Preis");
      } else if (!opts.priceOptional) {
        result.missing.push("Preis");
      }
    }
    if (opts.images !== false) fillImages(result, images);
    await sleep(300);
    fillField(result, "Titel", null, "title", (ad.title || "").slice(0, opts.titleMax));
    return result;
  }

  // ---------- toast ----------

  function toast(text, kind) {
    const old = document.getElementById("matbiz-toast-host");
    if (old) old.remove();
    const host = document.createElement("div");
    host.id = "matbiz-toast-host";
    const root = host.attachShadow({ mode: "closed" });
    const box = document.createElement("div");
    box.setAttribute("role", "status");
    box.textContent = text;
    box.style.cssText = [
      "position:fixed",
      "right:16px",
      "bottom:16px",
      "z-index:2147483647",
      "max-width:360px",
      "padding:10px 14px",
      "border-radius:6px",
      "font:13px/1.4 system-ui,-apple-system,'Segoe UI',Roboto,sans-serif",
      "color:#fff",
      "box-shadow:0 4px 16px rgba(0,0,0,.25)",
      "background:" + (kind === "warn" ? "#b9770e" : "#0f9d8a"),
    ].join(";");
    root.append(box);
    document.documentElement.append(host);
    setTimeout(() => host.remove(), 8000);
  }

  // ---------- message handling ----------

  // Registers the site's fill function: fn({ action, ad, images }) -> { filled, missing }.
  function register(fn) {
    if (registered) return;
    registered = true;
    runtime.onMessage.addListener((message, sender, sendResponse) => {
      if (sender.id !== runtime.id || !message || message.type !== "fill" || !message.ad) return;
      Promise.resolve()
        .then(() => fn(message))
        .then((r) => {
          const filled = r.filled || [];
          const missing = r.missing || [];
          toast(
            filled.length
              ? "MatBiz: Formular ausgefüllt – bitte prüfen und selbst absenden."
              : "MatBiz: Keine passenden Felder gefunden. Ist das Anzeigenformular geöffnet?",
            filled.length ? "ok" : "warn"
          );
          sendResponse({ ok: true, filled, missing });
        })
        .catch((e) => {
          console.warn("MatBiz: fill failed", e);
          sendResponse({ ok: false, error: String((e && e.message) || e), filled: [], missing: [] });
        });
      return true; // async response
    });
  }

  globalThis.MatBizContent = Object.freeze({
    isAlive,
    sleep,
    setValue,
    setSelect,
    attachFiles,
    findFileInput,
    findField,
    priceText,
    createResult,
    fillField,
    fillImages,
    heuristicFill,
    toast,
    register,
  });
})();
