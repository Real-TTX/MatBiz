# Third-party notices

Files of others that MatBiz carries in this repository and ships inside its packages and images. NuGet and npm dependencies are not listed
here; their licences come with their packages.

## Liberation Sans 2.1.5

- Files: `src/MatBiz.Rendering/Resources/Fonts/LiberationSans-Regular.ttf`, `LiberationSans-Bold.ttf` (unchanged, embedded in
  `MatBiz.Rendering.dll`; used only for the receipt and the payment part of the Swiss QR-bill)
- Source: https://github.com/liberationfonts/liberation-fonts, release 2.1.5, `liberation-fonts-ttf-2.1.5.tar.gz`
- Copyright:
  - Digitized data copyright (c) 2010 Google Corporation with Reserved Font Arimo, Tinos and Cousine.
  - Copyright (c) 2012 Red Hat, Inc. with Reserved Font Name Liberation.
- Licence: SIL Open Font License, Version 1.1. The full text: `src/MatBiz.Rendering/Resources/Fonts/LiberationSans-LICENSE.txt`; it is
  copied to `licenses/LiberationSans-LICENSE.txt` in every build and publish folder (so into the container image) and in the NuGet package
  `MatBiz.Rendering`.
