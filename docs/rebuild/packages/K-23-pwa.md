---
id: K-23
title: PWA: Manifest und Service Worker
phase: K
lane: server
repo: MatBiz
size: S
depends: [K-11]
status: in-arbeit
---

# K-23 · PWA: Manifest und Service Worker

## Ziel

MatBiz lässt sich wie die anderen Mat-Apps auf Telefon, Tablet und Rechner als App installieren: mit Manifest, Symbolen und einem kleinen
Service Worker. Seiten kommen immer zuerst aus dem Netz; die Dateien der Oberfläche liegen im Zwischenspeicher, eine schon geöffnete
Seite bleibt ohne Netz lesbar und ist als Kopie gekennzeichnet. Geschrieben wird ohne Netz nichts: Nummern, Bestand und Belege
entscheidet der Server (ARCHITECTURE 7).

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3 (Host: PWA) und 7 (nichts, was eine Nummer vergibt oder Bestand bucht, ohne Server);
  `docs/rebuild/research/07-vorlage-web-app.md`, Absatz „PWA".
- MatBill, Stand `origin/dev` (Vorlage, wird übernommen; lesen mit `git -C ../MatBill show origin/dev:<Pfad>`):
  `src/MatBill/wwwroot/sw.js` (statischer Speicher je Version, Seiten mit Netz zuerst und Zeitgrenze 6 s, gekennzeichnete Kopie,
  `clear-pages`, höchstens 60 Seiten), `src/MatBill/wwwroot/manifest.webmanifest`, `src/MatBill/Pages/Offline.cshtml` mit
  `Resources/Texts/Offline.json`, `src/MatBill/Pages/Shared/_Head.cshtml` (Meta-Zeilen, `rel="manifest"`, Symbole),
  `src/MatBill/wwwroot/js/app.js` (Abschnitt um `navigator.serviceWorker`: Anmelden mit `?v=`, `clearKeptPages`, Banner „Keine
  Verbindung", Formular ohne Netz wird nicht gesendet), `src/MatBill/Program.cs` (`.webmanifest` als `application/manifest+json`,
  `Cache-Control: no-cache` für `sw.js` und Manifest), `tests/e2e/flow.js` ab Zeile 447 (Prüfung von Manifest, Worker, Offline).
- MatDo, Arbeitsbaum `../MatDo-module` (Branch `feature/module-host`): `src/MatDo/wwwroot/sw.js` (kleinere Fassung: Seiten nur aus dem
  Netz, statische Dateien aus dem Speicher) und `manifest.webmanifest`. Push-Nachrichten und `share_target` von dort kommen **nicht** mit.
- `Matthix.Apps/docs/ICONS.md` (Stand `origin/main`), Abschnitt 5 „Größen und Dateien" (PWA: `icon-192.png`, `icon-512.png` aus der
  Kachel, `maskable-512.png` und `apple-touch-icon.png` aus der randlosen Fassung).
- Pakete F-05 (`_Head.cshtml`, CSP, `app.css`), K-03 (Abmelden, Anmeldeseite, Umleitung auf die Einrichtung), K-02 (`POST
  /Company/Switch`), K-11 (Rahmen der Seiten, Kontoblock).

## Umfang

1. **Symbole:** `tools/render-icons.mjs` rendert aus `branding/icon.svg` (Kachel, G23) und `branding/icon-bleed.svg` nach
   `src/MatBiz/wwwroot/img/`: `icon-192.png`, `icon-512.png` (Kachel), `icon-maskable-512.png`, `apple-touch-icon.png` (180, randlos),
   `favicon-32.png`. Gerendert wird mit Playwrights eigener Headless-Shell (`__launchTarget()` wie in den Skripten der Repos) oder resvg,
   nie mit Edge oder Chrome; die PNGs werden eingecheckt, das Skript steht im README.
2. **Manifest** `src/MatBiz/wwwroot/manifest.webmanifest` nach MatBill: `id` und `scope` `/`, `start_url` `/?source=pwa`, `name` und
   `short_name` „MatBiz", `lang` `de`, `description` „Modulares ERP: Belege, Lager, Steuer", `display` `standalone`, `display_override`
   wie MatBill, Farben aus dem Hintergrund des Looks `airy` (prüfen: MatBill nimmt `#f5f4f1`), `categories` `business`, `finance`,
   `productivity`, die Symbole aus Schritt 1 und `favicon.svg`. Keine `shortcuts`: Module hängen an der Firma und können aus sein.
3. **Service Worker** `src/MatBiz/wwwroot/sw.js` als Port von MatBills Fassung mit den Namen `mbz-static-<version>` und `mbz-pages`:
   - statisch aus dem Speicher: `/_content/MatUi/`, `/_content/MatBiz.Web/`, `/css/`, `/js/`, `/img/`, `.svg`, `.woff2`, Manifest;
   - Seiten (`mode: navigate`) mit Netz zuerst, Zeitgrenze 6 s; eine normal geladene HTML-Seite wird behalten (höchstens 60), ohne Netz
     kommt die Kopie mit `data-offline-copy` an `<html>`, sonst `/Offline`;
   - nie aus dem Speicher und nie behalten: alles außer `GET`, `/api`, `/Account`, `/Files`, `/openapi`, `/signout-backchannel`,
     `/sw.js`, Antworten, die keine HTML-Seite sind (PDF, XML, CSV), und Umleitungen.
4. **Behaltene Seiten löschen** (sie tragen Daten einer Person und einer Firma): beim Abmelden (`POST /Account/Logout`), auf der
   Anmeldeseite (`data-clear-kept` an `<html>`) und beim Wechsel der Firma (`POST /Company/Switch`). Dazu `src/MatBiz/wwwroot/js/pwa.js`:
   Worker mit `?v=<Version>-<Hash des Sprites>` anmelden (Attribut `data-sw` am `<html>` aus dem Layout), `clear-pages` senden, Banner
   „Keine Verbindung" zeigen, Seite nach Rückkehr der Verbindung neu laden, ein `POST` ohne Netz anhalten und als Meldung sagen, dass
   nichts gespeichert wurde. Kein Inline-Skript (CSP aus F-05).
5. **Host:** `_Head.cshtml` bekommt `rel="manifest"`, die Symbole, `theme-color` hell und dunkel, `apple-mobile-web-app-*`;
   `Program.cs` liefert `.webmanifest` als `application/manifest+json` und `sw.js` und Manifest mit `Cache-Control: no-cache`. Die
   Umleitung auf `/Account/Setup` (K-03) und die Anmeldepflicht lassen `/Offline`, `/sw.js`, das Manifest und die statischen Dateien durch.
6. **Seite `/Offline`** im Host (`src/MatBiz/Pages/Offline.cshtml`, `_LayoutAuth`, anonym, ohne Daten): Logo, „Keine Verbindung", Satz,
   Knopf „Erneut versuchen". Texte `host.de.json`/`host.en.json` (`host.Offline.*`, `host.Shell.Offline.*`).

### Schnittstellen

| | |
|---|---|
| Seiten | `/Offline` (anonym); Banner „Keine Verbindung" im Rahmen aus K-11 |
| Dateien | `/manifest.webmanifest`, `/sw.js`, `/img/icon-*.png`, `/img/apple-touch-icon.png`, `/js/pwa.js` |
| Rechte, Ereignisse, API | keine |

## Nicht im Umfang

- Schreiben ohne Netz, Entwürfe in einer Warteschlange: nicht im Web. Der Desktop-Client hat dafür D-09.
- Push-Nachrichten, Zähler am App-Symbol, `share_target`: kein Paket (Vorschlag, wenn gebraucht; K-17 liefert die Benachrichtigungen).
- Das Manifest von MatBiz als Modul in MatCloud: X-01 (dort trägt MatCloud die Marke).

## Fertig, wenn

- [ ] `PwaTests.The_manifest_is_valid_json_with_its_icons_and_the_right_type`: Typ `application/manifest+json`, jede genannte
      Symboldatei antwortet 200 mit der genannten Größe.
- [ ] `PwaTests.Worker_and_manifest_are_never_cached_by_the_browser` (`Cache-Control: no-cache`) und `…Both_answer_without_sign_in_and_before_the_setup`.
- [ ] `PwaTests.The_offline_page_is_anonymous_and_holds_no_data` und `Every_page_of_the_layout_links_the_manifest_and_names_data_sw`.
- [ ] `PwaTests.The_worker_never_keeps_api_account_files_or_non_html` (Textprüfung von `sw.js` gegen eine Liste der Pfade, wie in MatBill).
- [ ] Ende zu Ende `tests/e2e/flows/<nn>-pwa.mjs` nach MatBill `flow.js`: Manifest und Worker laden, eine Liste öffnen, Netz aus, die
      Liste kommt als gekennzeichnete Kopie, eine nie geöffnete Seite zeigt `/Offline`, ein Formular wird ohne Netz nicht gesendet; nach
      dem Abmelden und nach dem Wechsel der Firma ist keine behaltene Seite mehr da.
- [ ] Bild der Seite `/Offline` und der gekennzeichneten Kopie bei 390 px, hell und dunkel, mit der eigenen Headless-Shell; keine
      Meldung der CSP in der Konsole.
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Die CSP aus F-05 erlaubt Worker und Manifest schon über `default-src 'self'` und `script-src 'self'`; MatBill nennt `manifest-src`
  und `worker-src` ausdrücklich. Ergänzt wird nur, wenn ein Browser im Test etwas meldet.
- Der Wechsel der Firma ist der Unterschied zu MatBill: Dieselbe Adresse (`/invoicing`) zeigt je Firma andere Daten. Ohne Löschen
  zeigte eine Kopie die Daten der vorigen Firma.
- **Entscheidung des Inhabers:** Der Plan behält gelesene Seiten wie MatBill. Soll ohne Netz gar nichts lesbar sein (Fassung von MatDo),
  entfällt nur der Speicher `mbz-pages`; der Rest bleibt.
- Ein neuer Build ist ein neuer Worker (Version in der Adresse); er löscht die statischen Speicher der alten Fassung beim Aktivieren.
