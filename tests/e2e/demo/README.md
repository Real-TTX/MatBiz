# Demo-Daten und README-Screenshots

Die Bilder in `docs/images` entstehen mit diesen Skripten: eine frische Datenbank, die erfundene Firma **Nordwind Handel GmbH**
(Hi-Fi und Lagertechnik, alle Namen, Adressen und Nummern erfunden), dann Playwright mit seiner eigenen Headless-Shell
(nie Edge/Chrome starten: auf dem Entwickler-PC kostet jeder Start eine fehlgeschlagene Windows-Anmeldung).

| Skript | Zweck |
| --- | --- |
| `cycle.sh` | alles in einem: App stoppen, Datenbank verwerfen, starten, einrichten, Plugin, Neustart, Daten, Berichtshistorie |
| `setup.js` | Ersteinrichtung (Mandant, Administrator `admin@example.com` / `Start12345`) und ein API-Schlüssel mit allen Rechten |
| `seed-ui.js` | was nur die Admin-Seiten anlegen: zweiter Mandant, eigene Felder am Kunden, Auswahlliste „Zertifikate“ |
| `plugin.js` | Beispiel-Plugin installieren und einschalten (danach Neustart) |
| `seed-api.js` | Kunden, Personen, Artikel mit Bildern, Angebote, Aufträge, Rechnungen, Aufgaben über die REST-API |
| `history.js` | SQL für die Berichtshistorie 2025/2026 (Fakten, wie sie die Ereignisse hinterlassen würden) |
| `screens.js` | die Screenshots: 1360×900 bei 2×, Handy 390×844 bei 2×, Look `airy` wird geprüft |
| `sheet.js` | Kontaktbogen zum Durchsehen: `node sheet.js <ordner> <bild.png> <start> <anzahl>` |
| `forms.js`, `links.js`, `schemas.js` | Hilfen beim Schreiben der Skripte: Formulare/Links einer Seite, Eingaben der API laut Vertrag |

Ablauf (Git Bash, aus `tests/e2e`): `npm install`, `dotnet build` im Repo, `scripts/package-plugin.ps1`, dann

```bash
MB_PG_HOST=<docker-host> MB_PG_PASSWORD=<pw> ./demo/cycle.sh
node demo/screens.js ../../docs/images
```

Die Datenbank ist ein Wegwerf-Container auf einem Docker-Host (Anlegen und Entfernen stehen oben in `cycle.sh`).
Was ein Lauf hinterlässt (API-Schlüssel, IDs, Bilder, Log, Datenordner), liegt in `demo/.state/` und wird nicht committet.
