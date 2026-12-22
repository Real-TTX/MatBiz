---
id: F-05
title: MatUi als Paket, Shell-Layout, MatPlatform 2.7.0
phase: F
lane: server
repo: MatBiz
size: M
depends: [F-02]
status: fertig
---

# F-05 · MatUi als Paket, Shell-Layout, MatPlatform 2.7.0

## Ziel

Die leere App sieht aus wie eine Mat-App und spricht den Plattform-Vertrag: MatUi kommt als NuGet-Paket statt als Kopie, das Layout
steht im Look `airy` mit dem Akzent von MatBiz, die Sicherheitskopfzeilen verbieten Inline-Skript und Inline-Stil, und unter `/api`
antwortet MatPlatform 2.7.0 mit einer kleinen Beschreibung. Alle späteren Seiten zeichnen sich in dieses Layout.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 2, 6 und 8; `docs/rebuild/research/03-mat-plattform-und-matui.md`, Abschnitte 1, 2 und 4.
- MatDesign, Stand `origin/dev` (der Hauptordner `../MatDesign` steht auf einem alten Branch; lesen mit
  `git -C ../MatDesign show origin/dev:<Pfad>`): `docs/RAZOR.md` (Paket `MatUi`, `UiAssets`, `_ViewImports`, Sprachen),
  `src/MatPlatform/README.md` (öffentliche API, nötige Pakete), `docs/PLATFORM.md`, Abschnitt „What an app has to do",
  `tools/matplatform-copy.js` (Kopf: Aufruf und was es schreibt), `src/MatDesign.Web/Services/ShellSkeleton.cs` (Gerüst der Shell).
- MatCloud, Stand `origin/dev`: `src/MatCloud.Core/Pages/Shared/_Head.cshtml` (Boot-Skript, `UiAssets.Stylesheets`),
  `src/MatCloud.Core/Web/Assets.cs` (Sprite aus `UiAssets.Sprite` lesen), `nuget.config` (Quelle `matthix`, Zuordnung `MatUi`),
  `Dockerfile` (Geheimnis `nuget_auth_token` beim `dotnet restore`).
- MatDo, Stand `origin/dev`: `src/MatDo/Infrastructure.cs`, Klasse `SecurityHeaders`; `src/MatDo/Pages/Shared/_Layout.cshtml`;
  `src/MatDo/Platform/MatDoPlatform.cs`; `src/MatDo/Pages/Admin/Connections.cshtml`; `tests/MatDo.Tests/Platform/PlatformDefinitionTests.cs`.
- Branch `gen2`: `src/MatBiz.Web/wwwroot/css/app.css`, Zeile 5 (Akzent), `src/MatBiz.Web/wwwroot/logo.svg`, `favicon.svg`,
  `logo-wordmark.svg`, `src/MatBiz.Web/Pages/Shared/_Layout.cshtml` (Attribute an `<html>`), `src/MatBiz.Web/Platform/MatBizPlatform.cs`.

## Umfang

1. **MatUi als Paket:** In der `nuget.config` aus F-02 (Quelle `matthix` = `https://nuget.pkg.github.com/Real-TTX/index.json`, bisher
   nur für `MatBill.Domain`, Zugang über `%NUGET_AUTH_TOKEN%`) bekommt die Paketquellen-Zuordnung auch `MatUi` (nach MatCloud).
   `MatUiVersion` `0.18.1` in `Directory.Build.props`; `<PackageReference Include="MatUi" Version="$(MatUiVersion)" />` in
   `MatBiz.Web`. Das Geheimnis `nuget_auth_token` beim `dotnet restore` im `Dockerfile` hat F-02 schon angelegt. Es gibt keinen Ordner `wwwroot/ui` oder `wwwroot/matui` und kein Skript zum Abgleichen mehr.
2. **`_ViewImports.cshtml`** im Wurzelordner von `MatBiz.Web` und im Host: `@using MatUi.Razor`,
   `@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers`, `@addTagHelper *, MatUi`, der Textzugriff `L` (prüfen: gilt die Datei im
   Wurzelordner auch für `Areas/<id>/Pages`; wenn nicht, je Area eine Kopie und ein Test, der sie vergleicht).
3. **Layout im Host** (`src/MatBiz/Pages/Shared/`): `_Head.cshtml` (Viewport, `color-scheme`, Titel „Seite · MatBiz", Favicon,
   `UiAssets.BootScript`, jede Datei aus `UiAssets.Stylesheets`, danach `~/css/app.css`), `_Layout.cshtml` (Gerüst `mat-app` mit
   `mat-nav`, `mat-topbar` mit Brotkrumen, `mat-page`; liest `Title`, `PageSub`, `Crumbs`, `Width` aus `ViewData`; Sprungmarke „Zum
   Inhalt springen"; Sprite einmal inline; am Ende `UiAssets.Script`) und `_LayoutAuth.cshtml` (Karte `mat-auth` ohne Menü, für K-03).
   `<html lang="…" data-app="matbiz" data-look="airy" data-density="compact">` mit den Texten der Dialoge als `data-dlg-*` und
   `data-msg-*` aus dem Textkatalog. Das Menü ist ein Partial `_Menu.cshtml` mit genau einem Eintrag „Start"; K-11 ersetzt es.
4. **Layout der Bibliothek:** `src/MatBiz.Web/Pages/Shared/_BizLayout.cshtml` setzt `Layout = Host.Layout` (`IBizHost`). `MatBiz.Web`
   hat kein `_ViewStart`; jede Seite dort nennt `Layout = "_BizLayout";` selbst. Die Beispielseite `/sample` zieht um in dieses Layout
   und zeigt ihre Liste als `<mat-table>` mit `_MatEmpty` für den leeren Fall.
5. **Akzent:** `src/MatBiz/wwwroot/css/app.css` enthält die eine Zeile `[data-app="matbiz"] { --mat-app-accent: #17b0a7;
   --mat-app-on-accent: #0b1020; --mat-app-accent-text: #0a7570; }` (aus `gen2`) und sonst keine Farbe. Logo, Favicon und Wortmarke aus
   `gen2` nach `src/MatBiz/wwwroot/`. Die Hex-Farbe steht außerdem nur noch als Konstante `AppPlatform.Accent`.
6. **Sprite:** ein Singleton `Assets` im Host liest `UiAssets.Sprite` einmal aus dem Web-Root und gibt es dem Layout; Symbole in Seiten
   nur über `UiHtml.Icon("name")`.
7. **Sicherheitskopfzeilen:** Middleware `SecurityHeaders` nach MatDo: `default-src 'self'; script-src 'self'; style-src 'self';
   img-src 'self' data: blob:; font-src 'self'; connect-src 'self'; frame-src 'none'; object-src 'none'; base-uri 'self';
   form-action 'self'; frame-ancestors 'none'`, dazu `X-Content-Type-Options: nosniff`, `Referrer-Policy: same-origin`,
   `Permissions-Policy`. `MAT_FRAME_ANCESTORS` öffnet `frame-ancestors` über `MatFrameAncestors` aus der Plattform-Kopie.
8. **MatPlatform kopieren:** einen losen Worktree von MatDesign anlegen (`git -C ../MatDesign worktree add --detach <ordner>
   origin/dev`), daraus `node <ordner>/tools/matplatform-copy.js src/MatBiz` ausführen, den Worktree wieder entfernen. Ergebnis:
   `src/MatBiz/MatPlatform/*.cs` und `matplatform.version` mit 2.7.0. Die Kopie wird nie von Hand geändert. Pakete im Host:
   `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.13, `…OpenIdConnect` 10.0.13, `Microsoft.Bcl.Cryptography` 10.0.16.
9. **`AppPlatform`** in `src/MatBiz/Platform/AppPlatform.cs`: `AppId = "matbiz"`, `Accent = "#17b0a7"`, `Describe(MatPlatformBuilder o)`
   mit `o.App("matbiz", "MatBiz", T("Modulares ERP", "Modular ERP"), Version, "/favicon.svg", Accent)`, einer Seite „Übersicht" mit den
   Kacheln `version` und `database` und der Rolle `admin`. Die Klasse setzt `IMatPlatformState` und `IMatPlatformHealth` um (Zustand
   der Datenbank über einen Dienst des Kerns, kein `DbContext` in dieser Klasse). In `Program`: `builder.AddMatPlatform<AppPlatform>(
   AppPlatform.Describe, o => { o.DataDirectory = dataDir; o.DefaultLanguage = "de"; o.ConnectionsAccess = … })` und
   `app.MapMatPlatform()`. Der eigene Endpunkt `/api/health` aus F-02 entfällt; `--healthcheck` fragt weiter `/api/health`.
10. **Seite „Verbindungen"** als Platzhalter: `/Settings/Connections` in `src/MatBiz.Web/Pages/Settings/Connections.cshtml`
    (`Layout = "_BizLayout"`) mit `<mat-connections />`. Zugang hat, wer `IBizHost.Actor.IsAdmin` ist; allen anderen antwortet die Seite
    mit 403 (bis K-03 ist das jeder). `/Admin` gibt es im Neubau nicht. Die Tests setzen einen Verwalter ein.
11. **`README.md`:** Tabelle „Einstellungen" mit `MAT_API_KEY`, `MAT_PUBLIC_URL`, `MAT_FRAME_ANCESTORS`, `MATIDENTITY_*` (wirksam ab
    C-02) und dieselben Variablen als auskommentierte Zeilen in `docker-compose.yml`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/` und `/sample` im Layout, `/Settings/Connections` |
| API | `GET /api`, `GET /api/health`, `GET /api/state`, `GET /api/connections` (alles aus MatPlatform) |
| Einstellungen | `MAT_API_KEY`, `MAT_PUBLIC_URL`, `MAT_FRAME_ANCESTORS`; `NUGET_AUTH_TOKEN` nur zum Bauen |
| Texte | `src/MatBiz/Resources/Texts/host.de.json`, `host.en.json`: Shell, Dialoge; `src/MatBiz.Web/Resources/Texts/connections.de.json`, `.en.json`: Seite „Verbindungen" |

## Nicht im Umfang

- Menü aus den Modulen, Firmenwahl, Suche in der Kopfzeile, Kontoblock im Fuß der Navigation: K-11.
- Anmeldeseiten und Zugang zur Seite „Verbindungen" für echte Konten: K-03. Anmeldung über MatIdentity: C-02.
- Vollständiges Manifest (Seiten, Kacheln, Rechte, Kontingente, `Consumes`, Launcher, Widgets, `configure`, `actions`): C-01.
- `AddMatCloudConnection` und die Seite „Verbindungen" nach `mockups/07-verbindungen.html`: C-04.
- Akzent in `matui.apps.css` und `AppRegistry.cs` von MatDesign, Katalog von Mattiverse, Matthix.Apps: C-09.
- PWA (`manifest.webmanifest`, `sw.js`): K-23 (siehe Hinweise).
- Neue Bausteine in MatUi (`mat-chart`, `mat-lines`, `mat-split`, `mat-views`): U-01 bis U-04.

## Fertig, wenn

- [ ] `LayoutTests.The_root_names_app_look_and_density`: jede Seite trägt `data-app="matbiz"`, `data-look="airy"` und
      `data-density="compact"` an `<html>` und lädt Skripte und Stile nur von `/_content/MatUi/` und aus dem eigenen Web-Root.
- [ ] `LayoutTests.No_copy_of_the_toolkit_is_in_the_repository`: keine Datei `matui*.css`, `matui*.js` oder `matui-icons.svg` unter `src`.
- [ ] `LayoutTests.The_accent_is_one_line`: Die Zeichenfolge `17b0a7` steht unter `src` nur in `app.css` und in `AppPlatform.cs`;
      `app.css` enthält keine weitere Farbe.
- [ ] `SecurityHeaderTests`: jede Antwort trägt die Kopfzeilen aus Schritt 7; mit `MAT_FRAME_ANCESTORS=https://home.example` nennt
      `frame-ancestors` diese Herkunft.
- [ ] `Every_page_of_the_library_names_its_layout_and_there_is_no_ViewStart` (nach MatDo) ist grün.
- [ ] `PlatformDefinitionTests.The_description_is_valid` für `de` und `en` mit `MatPlatformValidator`; `GET /api` antwortet anonym mit
      App-ID `matbiz`, Akzent `#17b0a7` und Vertrag 2; `GET /api/state` antwortet ohne `X-Api-Key` mit `401`, mit `MAT_API_KEY` mit `200`.
- [ ] `The_copy_of_MatPlatform_is_untouched`: Die Prüfsummen in `matplatform.version` stimmen mit den Dateien überein, Version 2.7.0.
- [ ] Die App startet ohne jede Plattform-Variable; `/Settings/Connections` antwortet einem Nicht-Verwalter mit 403 und zeigt einem
      Verwalter (Test-Akteur) den Bereich „Verbindungen".
- [ ] Bild der Startseite und von `/sample` bei 1360 px und bei 390 px, hell und dunkel, mit Playwrights eigener Headless-Shell
      aufgenommen und angesehen: Menü klappt bei 390 px ein, nichts läuft über den Rand, keine Meldung der CSP in der Konsole.
- [ ] Texte deutsch und englisch, Architekturtests grün (soweit F-04 schon da ist), Build ohne Warnung; das Image baut mit dem
      Geheimnis `nuget_auth_token`.

## Hinweise

- **Entscheidung des Inhabers** (README, Entscheidung 9): Akzent `#17b0a7`. Das Paket MatUi 0.18.1 trägt für `matbiz` noch das alte
  Blau `#1b6ec2` in `matui.apps.css`; die eine Zeile in `app.css` überstimmt es, bis C-09 die Registry in MatDesign geändert hat und
  eine neue Version von MatUi eingebunden ist. Danach kann die Zeile entfallen.
- GitHub Packages verlangt auch zum Lesen ein Token. Auf einem Rechner: `gh auth refresh -s read:packages`, dann
  `NUGET_AUTH_TOKEN` auf `gh auth token` setzen. In CI setzt F-03 die Variable; ist F-03 noch nicht zusammengeführt, ergänzt dieses
  Paket dort nichts und vermerkt es unter „Hinweise" von F-03.
- MatPlatform ist eine Kopie und kein Paket (`IsPackable=false`). Der Hauptordner `../MatDesign` steht auf `feature/matcloud` mit
  MatPlatform 2.4.0: Wer von dort kopiert, bekommt die falsche Version. Die README von MatPlatform nennt in ihrer Kopfzeile noch
  2.6.0; maßgeblich ist `MatPlatformVersion` in `src/MatPlatform/MatPlatform.csproj` (2.7.0).
- `AppPlatform.Describe` wird je Anfrage aufgerufen. Hier bleibt die Beschreibung fest; C-01 baut sie aus den eingeschalteten Modulen.
- Kein Inline-Stil und kein Inline-Skript, auch nicht „nur kurz": Die CSP blockiert beides, und F-04 prüft die `.cshtml` darauf.
- PWA: Die Architektur nennt „PWA" beim Host; `manifest.webmanifest` und `sw.js` baut K-23. Dieses Paket legt nur die Kopfzeilen im
  `_Head` so an, dass sie später dazukommen können.
