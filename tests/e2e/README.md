# Ende zu Ende

Playwright gegen ein laufendes MatBiz, mit Playwrights eigener Headless-Shell und sonst keinem Browser: Unter Windows kostet jeder Start
von Edge mit frischem Profil eine fehlgeschlagene Windows-Anmeldung. `launch()` in `lib.mjs` nimmt deshalb nur
`%LOCALAPPDATA%\ms-playwright\chromium_headless_shell-*` und bricht ab, wenn sie fehlt.

```bash
cd tests/e2e && npm install                               # einmal; fehlt die Shell: npx playwright-core install chromium-headless-shell
node tests/e2e/serve.mjs                                  # alles: App starten, Demodaten, alle Flows, aufräumen (braucht MATBIZ_TEST_DB)
node tests/e2e/serve.mjs --shots docs/images              # dazu die Bilder aller Flows
MATBIZ_E2E_ONLY=94-sales-chain node tests/e2e/serve.mjs --shots docs/images   # nur dieser Flow und nur seine Bilder: die des README
MATBIZ_E2E_VIEW=phone node tests/e2e/serve.mjs            # nur eine Ansicht: desktop oder phone (die CI läuft beide nebeneinander)
node tests/e2e/run.mjs http://localhost:2501              # nur die Flows gegen eine laufende App
node tests/e2e/shots.mjs http://localhost:2501 docs/images
```

| Datei | Zweck |
| --- | --- |
| `lib.mjs` | `launch()`, `check()`, `eachView()` (1360 px hell, 390 px dunkel, `de-DE`), `watch()` (Konsolenfehler, Antworten ab 400), `guardHeader()` (misst die Kopfleiste jeder Seite, die ein Ablauf öffnet, und ob ihre Knöpfe den Titel verdecken), `noOverflow()`, `look()`, `shot()` |
| `run.mjs` | lädt `flows/*.mjs` nach Namen und ruft je Ansicht ihre Standardfunktion mit `{ page, base, view, check, shot, noOverflow, look, account }` |
| `serve.mjs` | startet die App nativ auf einem freien Port mit eigener Datenbank, `--demo`, `run.mjs`, beendet den Prozessbaum, löscht Datenbank und Datenordner |
| `shots.mjs` | nimmt `export const shots = [{ name, path, width }]` aus jedem Flow; 1360×900 oder 390×844, jeweils 2×; prüft `data-look="airy"` |
| `flows/00-smoke.mjs` | Startseite, `/sample`, `/api/health` |
| `flows/10-account.mjs` | Anmeldung (`before`), Mein Konto, Sicherheit, Benutzer, Abmelden (K-03) |

| `flows/94-sales-chain.mjs` | die ganze Verkaufskette in einer eigenen, leeren Firma, dazu Schalten, Rechte und Englisch (V-12); seine Bilder sind die des README |

## Datenbank, Beispieldaten, Bilder

- **Datenbank:** `MATBIZ_TEST_DB` zeigt auf ein PostgreSQL. Ein Wegwerf-Container auf einem anderen Rechner: `scripts/test-db.sh up`, dann
  `export "$(scripts/test-db.sh env)"`, am Ende `down`. Jeder Lauf nimmt sich darin eine eigene Datenbank und löscht sie wieder.
- **Beispieldaten:** `serve.mjs` ruft vor den Flows `MatBiz.dll --demo` auf. Beispielfirmen entstehen nur damit; ein zweiter Aufruf ändert nichts.
  Alle Daten rechnen vom heutigen Tag aus, Umsatz gibt es in jedem Monat des Vorjahres und des laufenden.
- **Bilder:** `path` eines Bildes ist eine Adresse oder eine Funktion von `{ page, base }`, die zu einem Datensatz führt und dessen Adresse liefert.
  Mit `MATBIZ_E2E_ONLY` entstehen nur die Bilder dieser Flows, mit Namen hinter dem Ordner von `shots.mjs` nur diese.
- **E-Rechnungen:** `94-sales-chain` legt seine XML nach `MATBIZ_EINVOICE_OUT`, wenn das gesetzt ist. Zeigt `MATBIZ_KOSIT` auf einen Ordner mit
  `validator.jar` und `config/` (KoSIT, braucht Java), schickt der Lauf sie hindurch; sonst meldet er, dass er das überspringt. Die CI setzt es.

Jedes Modul legt **eine eigene Datei** an, z. B. `flows/40-stock.mjs`; `run.mjs` und `shots.mjs` ändert dafür niemand. Ein Flow, der eine
Antwort ab 400 erwartet, fragt mit `page.request` (das wird nicht beobachtet). `flows/10-account.mjs` exportiert zusätzlich
`before({ page, base, account })`: Es meldet an, bevor `run.mjs` die Flows einer Ansicht und `shots.mjs` die Bilder einer Größe
beginnt; das Konto kommt aus `MATBIZ_E2E_EMAIL` und `MATBIZ_E2E_PASSWORD` (Vorgabe das Testkonto, angelegt von `AccountDemo`).

Was ein Lauf hinterlässt (Bilder der Flows, `serve.log`), liegt in `artifacts/` und wird nicht committet.
