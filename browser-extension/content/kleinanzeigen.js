// Kleinanzeigen: fills the ad form (p-anzeige-aufgeben-schritt2.html, p-anzeige-bearbeiten.html).
// Known selectors as of 2026; anything missing falls back to the heuristic finder. Never submits.
(function () {
  "use strict";
  const C = globalThis.MatBizContent;
  if (!C) return;

  const TITLE_MAX = 65;
  const DESCRIPTION_MAX = 4000;

  C.register(async ({ action, ad, images }) => {
    const result = C.createResult();

    C.fillField(result, "Beschreibung", "#ad-description", "description", (ad.text || "").slice(0, DESCRIPTION_MAX));

    // Kleinanzeigen takes whole euros only.
    if (typeof ad.price === "number") {
      C.fillField(result, "Preis", "#ad-price-amount", "price", String(Math.round(ad.price)));
      const priceType = document.querySelector("#ad-price-type");
      const fixed = C.setSelect(
        priceType,
        (o) => o.value === "FIXED" || /festpreis/i.test(o.textContent || "")
      );
      if (fixed) result.filled.push("Preisart Festpreis");
      else result.missing.push("Preisart");
    } else {
      result.missing.push("Preis");
    }

    // New ads only: on the edit page the pictures are already there.
    if (action === "publish") C.fillImages(result, images, 'input[type="file"][accept*="image"]');

    // Title last: the form re-renders while the other fields change.
    await C.sleep(400);
    C.fillField(result, "Titel", "#ad-title", "title", (ad.title || "").slice(0, TITLE_MAX));

    if (ad.channelCategory) result.missing.push(`Kategorie (${ad.channelCategory})`);
    else result.missing.push("Kategorie");
    return result;
  });
})();
