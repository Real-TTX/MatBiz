// Shared helpers for popup and content scripts (classic script, no modules).
// Exposes globalThis.MatBizFormat.
(function (root) {
  "use strict";
  if (root.MatBizFormat) return;

  // Channels served by this extension. `host` is matched against the tab's hostname.
  const CHANNELS = [
    {
      id: "Kleinanzeigen",
      label: "Kleinanzeigen",
      host: "kleinanzeigen.de",
      script: "content/kleinanzeigen.js",
      startUrl: "https://www.kleinanzeigen.de/p-anzeige-aufgeben-schritt2.html",
    },
    {
      id: "AudioMarkt",
      label: "Audio-Markt",
      host: "audio-markt.de",
      script: "content/audiomarkt.js",
      startUrl: "https://www.audio-markt.de/",
    },
    {
      id: "HifiForum",
      label: "HiFi-Forum",
      host: "hifi-forum.de",
      script: "content/hififorum.js",
      startUrl: "https://www.hifi-forum.de/",
    },
  ];

  function channelById(id) {
    return CHANNELS.find((c) => c.id === id) || null;
  }

  function channelForUrl(url) {
    if (!url) return null;
    try {
      const host = new URL(url).hostname;
      return CHANNELS.find((c) => host === c.host || host.endsWith("." + c.host)) || null;
    } catch {
      return null;
    }
  }

  const euroFormat = new Intl.NumberFormat("de-DE", { style: "currency", currency: "EUR" });

  function euro(value) {
    return typeof value === "number" && isFinite(value) ? euroFormat.format(value) : "–";
  }

  // Title + text for the clipboard (universal fallback).
  function plainText(ad) {
    return [ad.title || "", "", ad.text || ""].join("\n").trim();
  }

  // Converts the plain ad text to forum BBCode: runs of "- item" / "• item" lines become [list].
  function toBbCode(ad, options) {
    const withTitle = !options || options.withTitle !== false;
    const out = [];
    if (withTitle && ad.title) out.push("[b]" + ad.title + "[/b]", "");
    let list = null;
    for (const line of String(ad.text || "").split(/\r?\n/)) {
      const m = /^\s*[-•*–]\s+(.*)$/.exec(line);
      if (m) {
        if (!list) list = [];
        list.push("[*]" + m[1]);
        continue;
      }
      if (list) {
        out.push("[list]", ...list, "[/list]");
        list = null;
      }
      out.push(line);
    }
    if (list) out.push("[list]", ...list, "[/list]");
    const facts = [];
    if (ad.conditionLabel) facts.push("[b]Zustand:[/b] " + ad.conditionLabel);
    if (typeof ad.price === "number") facts.push("[b]Preis:[/b] " + euro(ad.price));
    if (facts.length) out.push("", ...facts);
    return out.join("\n").replace(/\n{3,}/g, "\n\n").trim();
  }

  // Extracts the site's ad id from a URL, or null.
  function extractAdId(channelId, url) {
    let u;
    try {
      u = new URL(url);
    } catch {
      return null;
    }
    const param = u.searchParams.get("adId");
    if (param && /^\d+$/.test(param)) return param;
    if (channelId === "Kleinanzeigen") {
      const m = /\/s-anzeige\/(?:[^/]+\/)?(\d+)(?:-|\/|$)/.exec(u.pathname);
      if (m) return m[1];
    }
    return null;
  }

  function isHttpUrl(value) {
    try {
      const u = new URL(value);
      return u.protocol === "https:" || u.protocol === "http:";
    } catch {
      return false;
    }
  }

  root.MatBizFormat = Object.freeze({
    CHANNELS,
    channelById,
    channelForUrl,
    euro,
    plainText,
    toBbCode,
    extractAdId,
    isHttpUrl,
  });
})(globalThis);
