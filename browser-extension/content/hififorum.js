// HiFi-Forum: a forum. Fills the thread title and the post text as BBCode.
// Pictures need the forum's own upload and are added by hand.
(function () {
  "use strict";
  const C = globalThis.MatBizContent;
  if (!C) return;

  C.register(async ({ ad }) => {
    const result = await C.heuristicFill(ad, [], {
      format: "bbcode",
      titleMax: 100,
      images: false,
      priceOptional: true, // the price is part of the BBCode text
    });
    result.missing.push("Bilder (im Forum von Hand hochladen)");
    return result;
  });
})();
