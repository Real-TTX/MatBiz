// Audio-Markt: selectors are unknown, so the heuristic filler finds title, price, description and the image upload.
(function () {
  "use strict";
  const C = globalThis.MatBizContent;
  if (!C) return;

  C.register(({ action, ad, images }) =>
    C.heuristicFill(ad, images, { format: "plain", titleMax: 100, images: action === "publish" })
  );
})();
