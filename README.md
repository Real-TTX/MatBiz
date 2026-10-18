<div align="center">

<img src="src/MatBiz.Web/wwwroot/logo.svg" width="96" alt="MatBiz" />

# MatBiz

**Das modulare ERP der Mat-Familie: ein Plattformkern, fachliche Module mit eigener Datenhoheit und Plugins von Drittanbietern.**

Selbst gehostet, ein Container plus PostgreSQL, deutsche Oberfläche im Design von [MatDesign](../MatDesign), API-first.

</div>

![Kundenliste mit Toolbar über der Tabelle](docs/images/customers.png)

---

## Worum es geht

MatBiz soll ein All-in-One-ERP werden, das trotzdem schlank bleibt: Jede fachliche Funktion (CRM, Artikel, Einkauf, Lager, Rechnungen …) ist ein
**Modul** mit eigenem Datenbankschema, eigenen Seiten, eigener REST-API, eigenen Rechten und Ereignissen. Der **Plattformkern** liefert, was alle
Module brauchen: Anmeldung mit TOTP, Mandanten, Rechte, Konfiguration, Audit-Log, Ereignisse und Webhooks, die Modul- und Plugin-Verwaltung, Backup und
die Administration. **Plugins** von Drittanbietern erweitern MatBiz, ohne den Code von MatBiz anzufassen – im Prozess (geprüft) oder als
Integrations-Dienst außerhalb (echte Sandbox über die API).

Architekturentscheidungen und Annahmen: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) · Umsetzungsplan und Modulliste: [docs/ROADMAP.md](docs/ROADMAP.md) ·
Plugins entwickeln: [docs/PLUGINS.md](docs/PLUGINS.md) · Entwicklung: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)

## Auf einen Blick

**Plattformkern (Phase 1)**
- **Anmeldung**: lokale Konten, **TOTP** (Authenticator-App, QR-Code, 10 Wiederherstellungscodes, Pflicht für Admins oder alle einstellbar), Sperre nach
  5 Fehlversuchen, **Sitzungen in der Datenbank** – ein Container-Neustart meldet niemanden ab
- **Rollen**: *Administrator*, *Benutzer*, *Anonym* (Freigabelink); dazu **Rechte**, die jedes Modul deklariert, mit Standard pro Rolle und einer Matrix
  zum Anpassen; API-Schlüssel haben genau ihre Rechte
- **Mandanten**: jeder Geschäftsdatensatz gehört einem Mandanten (automatischer Filter, Schreibschutz über Mandantengrenzen), Mitgliedschaften,
  Mandantenwechsel im Menü
- **Module**: Registry mit Prüfung (Ids, Präfixe, Abhängigkeiten, Plattform-Version), pro Mandant ein-/ausschaltbar (aus = Menü weg, Seiten und API 404),
  Einstellungen als Formular aus den Definitionen des Moduls (global und pro Mandant, mit abhängigen Feldern)
- **API & Ereignisse**: versionierte REST-API `/api/v1/…` mit **OpenAPI**, Fehler als Problem Details mit Korrelations-Id; Ereignisse in der
  **Outbox** des Moduls (gleiche Transaktion), zugestellt an Module, Plugins und **Webhooks** (HMAC-SHA256, Wiederholungen mit Backoff)
- **Plugins**: Upload, statische Prüfung, Rechtefreigabe, Aktivieren, **Update mit Rollback**, Deaktivieren, Deinstallieren (optional mit Daten),
  Neustart aus der Oberfläche
- **Audit, Logging, Monitoring**: jede Änderung mit Feldern, Person, Mandant, Adresse und Korrelations-Id; strukturierte Logs, Health-Checks,
  Systemseite mit den letzten Warnungen, optional OpenTelemetry
- **Backup** mit **Zeitplänen** (stündlich, täglich, wöchentlich, monatlich) **direkt auf ein NAS per SMB** (ohne Mount) oder in einen Ordner,
  **Retention** (letzte N, je Tag/Woche/Monat), Verschlüsselung, Wiederherstellung mit Sicherheitskopie
- **Mat-Plattformvertrag**: `/api`, `/api/health`, `/api/state`, `/api/configure`, `/api/actions` (MatPlatform 1.1.0) für Mattiverse und Matmon

**Referenzmodul CRM & Kunden (Phase 2)**
- Kunden (Firmen und Personen) mit Kundennummer pro Mandant, Ansprechpartner, Verlauf (Notizen, Anrufe, Termine, E-Mails)
- Liste mit Suche, Filter und Sortierung, CSV-Export, globale Suche, Dashboard-Kachel, Freigabelink (ohne interne Bemerkungen), REST-API, 4 Ereignisse,
  6 Einstellungen

**Artikel & Produkte (Phase 2)**
- Waren und Dienstleistungen mit Artikelnummer pro Mandant (`A-00001`), Kategorien, Einheiten aus den Einstellungen, Verkaufspreis netto/brutto, MwSt. 19/7/0 %
- EAN/GTIN mit Prüfziffer und Gewicht nur bei Waren (abhängige Felder); Einkaufspreis und Marge nur mit dem eigenen Recht „Einkaufspreise sehen“ –
  auf Seiten, in der API und im CSV-Export
- Liste mit Suche, Filter (Status, Art, Kategorie), Sortierung, CSV-Export, globale Suche, Dashboard-Kachel, Produktblatt als Freigabelink, REST-API, 3 Ereignisse

**Lieferanten (Phase 2)**
- Lieferanten mit Nummer pro Mandant (`L-00001`), Ansprechpartner, Anschrift, Zahlungsziel, unserer Kundennummer beim Lieferanten; Sperre nur mit Grund
- Einkaufspreise je Artikel (Artikelnummer des Lieferanten, Mindestmenge, Lieferzeit, ein bevorzugter Lieferant je Artikel) mit eigenem Recht
  „Einkaufskonditionen“; die Artikel kennt das Modul nur aus den Events von `products` (eigenes Lesemodell, kein Zugriff auf fremde Schemas)
- Liste, CSV-Export, globale Suche, Kachel (gesperrte Lieferanten), Freigabelink ohne Preise und Bemerkungen, REST-API mit `…/products/{id}/sources`, 4 Ereignisse

**Dokumente (Phase 2)**
- Hochladen per Ziehen oder Auswählen, Titel/Art/Schlagwörter/Beschreibung; jede neue Datei wird eine **Version** (mit SHA-256, Kommentar, wer und wann),
  dieselbe Datei zweimal hintereinander wird erkannt
- Ablage unter `/data/modules/documents/files` mit selbst vergebenen Schlüsseln (nie unter dem Namen aus dem Browser), Teil der Sicherung „mit Dateien“
- Nur erlaubte Endungen (Einstellung; HTML, SVG, Skripte und Programme nie), Höchstgröße als Einstellung, der Typ kommt aus der Endung, Download immer als Anhang
- REST-API mit `multipart/form-data` (Hochladen, neue Version, Inhalt je Version), globale Suche, Kachel (Anzahl, Speicher, neu in 30 Tagen), 4 Ereignisse

**Workflow & Aufgaben (Phase 2)**
- Aufgaben mit Fälligkeit, Priorität, Zuständigkeit, Status (Abbruch nur mit Grund), Schlagwörtern, Kommentaren und einem Bezug auf einen Datensatz
  eines anderen Moduls (Kunde, Artikel, Lieferant, Dokument – verlinkt über die Seitenadresse, ohne fremde Daten zu lesen)
- Liste startet mit „nicht erledigt“, Überfälliges rot, heute Fälliges gelb; Filter „Ich“, Stand, Status, Priorität; erledigen/wieder öffnen mit einem Klick
- **Workflow-Regeln**: „Wenn `crm.customer.created`, dann Aufgabe ‚Begrüßungsanruf bei {name} ({number})‘, fällig in 3 Tagen“ – für jedes Ereignis
  jedes Moduls (aus dem neuen SDK-Vertrag `IEventCatalog`); je Ereignis und Regel genau eine Aufgabe, auch bei wiederholter Zustellung
- Kachel „Meine offenen Aufgaben“ (warnt bei Überfälligem), globale Suche, REST-API (`assignee=me`, `overdue`, Bezug), 4 Ereignisse

**Benachrichtigungen (Phase 2)**
- Jede Person wählt, über welche Ereignisse sie benachrichtigt werden will (nach Modul gruppiert, nur Module, die sie lesen darf); zugewiesene
  Aufgaben meldet MatBiz immer – einmal, nicht bei jeder Änderung
- Zähler am Menüeintrag, Liste „Ungelesen/Alle“, ein Klick öffnet den Datensatz und markiert gelesen; nie über die eigenen Änderungen;
  gelesene Hinweise werden nach einer einstellbaren Zahl von Tagen entfernt
- Neue SDK-Verträge für alle Module: **Datensatzseiten** (`RecordPage("crm.customer", …, "/crm/Customers/Details?id={id}")` → `IRecordLinks`),
  **Rechte anderer** (`IPermissionDirectory`), **Menü-Zähler** (`IMenuBadge`)

**Import & Export (Phase 2)**
- **Export** von Kunden, Artikeln, Lieferanten und Aufgaben als CSV (Semikolon, UTF-8, Excel-tauglich, Formeln entschärft); jede Quelle mit ihrem
  eigenen Exportrecht, Einkaufspreise nur mit dem Recht dazu
- **Import** von Kunden, Artikeln und Lieferanten in drei Schritten: Datei hochladen (Trennzeichen und Zeichensatz werden erkannt) → Spalten zuordnen
  (Überschriften wie „Firma“, „EAN“, „VK“ werden automatisch erkannt) → **Prüflauf** → Import; jede Zeile geht durch die Regeln des Moduls
  (dieselben Prüfungen wie auf der Seite und in der API), fehlerhafte Zeilen werden ausgelassen und als Liste/CSV gezeigt
- REST-API: `GET /api/v1/transfer/exports/{type}`, `POST /api/v1/transfer/imports/{type}?dryRun=true` (multipart)
- Neue SDK-Verträge: `IImportTarget`, `IExportSource`, `IModuleStatus`, Helfer `ImportValue` (Zahlen in deutscher und internationaler Schreibweise)

**Vertrieb & Aufträge (Phase 3)**
- **Angebote** (Entwurf → versendet → angenommen/abgelehnt) und **Aufträge** (offen → bestätigt → abgeschlossen, oder storniert mit Grund), Nummern
  je Art und Mandant (`AN-00001`, `AU-00001`); aus einem Angebot wird mit einem Klick ein Auftrag mit denselben Positionen
- Positionen aus Artikeln (Text, Einheit, Preis, MwSt. werden übernommen) oder frei, mit Menge und Rabatt; Summen netto, **MwSt. je Satz**, brutto
- Kunde und Artikel werden in den Beleg kopiert – ein versendetes Angebot ändert sich nicht mehr, wenn sich Kunde oder Preis ändern
- **Druckansicht** (A4, „als PDF speichern“) mit Absender, Anschrift, Positionen, Steuer und Zahlungsbedingungen
- Kunden und Artikel kennt der Vertrieb aus deren Ereignissen; was vorher angelegt wurde, liest ein Klick nach (neuer Plattform-Vertrag
  `IEventReplay`, auch im Lieferanten-Modul)
- Kachel (Wert offener Angebote), globale Suche, CSV-Export, REST-API (Kopf, Positionen, Status, Angebot → Auftrag), 8 Ereignisse

**Einkauf (Phase 3)**
- **Bestellungen** bei Lieferanten (`B-00001`): Entwurf → bestellt → teilweise geliefert → geliefert, oder storniert mit Grund; bei gesperrten
  Lieferanten wird nicht bestellt
- Positionen übernehmen **Preis, Mindestmenge und Artikelnummer des Lieferanten** (Artikel mit Preis dieses Lieferanten stehen oben in der Auswahl)
- **Wareneingang** in Teilen: vorgeschlagen ist die offene Menge, mehr als bestellt wird abgewiesen; jede Lieferung ist ein Ereignis
  `purchasing.goods.received` mit Artikeln und Mengen (für das kommende Lager-Modul)
- Druckansicht der Bestellung (mit unserer Kundennummer beim Lieferanten), Kachel „Bestellt, nicht geliefert“ (warnt bei überschrittenem
  Liefertermin), Suche, CSV-Export, REST-API, eigenes Recht „Wareneingang buchen“

**Lager & Warenwirtschaft (Phase 3)**
- Bestand je Artikel und **Lagerort** (das Standardlager „HL Hauptlager“ entsteht von selbst), **Reserviert** und **Verfügbar**, Meldebestand
- Läuft über die Ereignisse der anderen Module: **Wareneingang** des Einkaufs bucht zu, **bestätigter Auftrag** reserviert, **abgeschlossener
  Auftrag** bucht ab (auch ins Minus – der Fehlbestand wird gezeigt), stornierter gibt frei; Dienstleistungen werden nie gelagert; jedes Ereignis
  wird genau einmal gebucht, auch beim Nachlesen der Vergangenheit
- Von Hand: Zugang, Abgang (nie unter null), **Inventur** (die Differenz wird gebucht), **Umbuchung** zwischen Lagern
- **Lagerjournal** jeder Bewegung mit Anlass (verlinkt auf Bestellung/Auftrag); unter Meldebestand erscheint das Ereignis `stock.level.low`
  (abonnierbar in den Benachrichtigungen, nutzbar in Workflow-Regeln), Kachel „Unter Meldebestand“, CSV-Export, REST-API

**Rechnungen (Phase 3)**
- **Rechnung aus Auftrag** (bestätigt oder abgeschlossen, alle Positionen mit Preis, Rabatt und MwSt.) oder leer für einen Kunden; je Auftrag eine Rechnung
- **Entwurf** ohne Nummer → **Ausstellen**: die nächste Nummer (`RE-00001`) in der Reihenfolge der Ausstellung, lückenlos; danach ist die Rechnung
  festgeschrieben – korrigiert wird nur per **Gutschrift** (`GS-00001`, Storno mit negativen Mengen)
- Leistungsdatum, Fälligkeit nach Zahlungsziel, **Zahlungseingänge** (auch in Teilen, nie mehr als offen), Status offen/teilweise/bezahlt/storniert,
  **überfällige** Rechnungen markiert, Kachel „Offene Forderungen“
- Druckansicht mit den Pflichtangaben (Absender, USt-IdNr./Steuernummer, Leistungsdatum, MwSt. je Satz, Bankverbindung aus den Einstellungen)
- Ereignisse `invoicing.invoice.issued/paid/cancelled` und `invoicing.payment.received` mit Beträgen je Steuersatz – die Grundlage der Buchhaltung

**Finanzen & Buchhaltung (Phase 3)**
- **Doppelte Buchführung** auf einem Kontenrahmen (die SKR03-Konten, die ein Handelsunternehmen zuerst braucht; eigene Konten ergänzbar)
- Rechnungen, Gutschriften und Zahlungen werden **automatisch gebucht** (Forderungen an Erlöse je Steuersatz und Umsatzsteuer, Bank an Forderungen),
  jede genau einmal; was vor dem Einschalten geschah, bucht ein Klick nach
- Buchungen von Hand (Soll = Haben, Konten aus dem Rahmen), **lückenlos nummeriert**, nie geändert – ein Fehler wird **storniert** (Gegenbuchung);
  ein Zeitraum lässt sich **festschreiben**
- **Auswertungen** je Monat, Quartal oder Jahr: Ergebnis (Erträge − Aufwendungen), **Umsatzsteuer** (USt je Satz, Vorsteuer, Zahllast),
  Summen und Salden; **Kontoblatt** jedes Kontos mit laufendem Saldo; Kachel „Ergebnis“, Journal als CSV

**Reporting & Business Intelligence (Phase 3)**
- **Kennzahlen eines Jahres**: Umsatz (netto, Gutschriften mindern), Auftragseingang, Zahlungseingang, Zahl und Durchschnitt der Rechnungen,
  Veränderung zum Vorjahr; **Diagramm je Monat** (SVG, ohne Skript) für jede der drei Reihen; **beste Kunden** mit Anteil
- Eigene Faktentabelle aus den Ereignissen von Rechnungen, Zahlungen und Aufträgen (jedes Ereignis einmal, Vergangenheit per Klick) – die
  Auswertungen lesen nie die Daten anderer Module; Kachel „Umsatz“, Einzelwerte als CSV, REST-API `/api/v1/reporting/years/{year}`

**Projekte (Phase 4)**
- Projekte (`P-00001`) mit Kunde, Projektleitung, Zeitraum, **Budget** in Stunden und Betrag, Stundensatz; Status geplant/läuft/pausiert/abgeschlossen
- **Meilensteine** mit Termin (erreicht/offen, überfällige markiert); **Projektzeiten**: jede Person bucht ihre Stunden (Viertelstunden, höchstens
  24 am Tag, abrechenbar oder intern), auf abgeschlossene Projekte nicht mehr
- **Stand**: gebucht gegen Budget (ab 80 % gelb, über 100 % rot), Wert der abrechenbaren Stunden; Seite „Meine Zeiten“ je Woche; Kachel, Suche,
  Zeiten als CSV, REST-API, Ereignis `projects.time.booked` (für Zeiterfassung und Rechnungen)

**Personal & Zeiterfassung (Phase 4)**
- Mitarbeiter (`M-0001`) mit Wochenstunden, Urlaubstagen, Ein-/Austritt und dem Benutzerkonto, mit dem sie stempeln
- **Kommen/Gehen** mit einem Klick; ohne Angabe gilt die gesetzliche Pause (über 6 h 30, über 9 h 45 Minuten); Wochenübersicht und
  **Stundensaldo** gegen das Soll (Arbeitstage × Wochenstunden / 5, genehmigte Abwesenheiten abgezogen)
- **Urlaub** (nie über das Verbleibende), **Krankmeldung** (sofort eingetragen), Sonstiges – nur ganze Arbeitstage, nie überlappend; Genehmigung
  durch das Recht „Abwesenheiten genehmigen“, nie der eigene Antrag; Zähler am Menüeintrag, Kachel „Heute abwesend“, Ereignisse für Benachrichtigungen

**Service & Wartung (Phase 4)**
- **Anlagen** beim Kunden (`A-00001`) mit Seriennummer, Standort, Inbetriebnahme und **Wartungsintervall**; die nächste Wartung folgt aus Intervall und letzter Wartung
- **Fällige Wartungen** (einstellbarer Vorlauf) mit einem Klick als Wartungsauftrag – höchstens ein offener je Anlage; erledigt rückt der nächste Termin um das Intervall weiter
- **Serviceaufträge** (`S-00001`): Reparatur, Wartung, Installation; Priorität, Techniker, Termin; Neu → Geplant → In Arbeit → Erledigt (nur mit Beschreibung der Lösung) → Abgerechnet oder Storniert
- **Stunden und Material** nur auf offene Aufträge (Stunden in Viertelstunden, Stundensatz als Vorschlag aus den Einstellungen); Zähler neuer Aufträge am Menü, Kachel, Suche, CSV-Export, REST-API, Ereignisse `service.ticket.created` und `service.ticket.completed` (mit allen Positionen, für Rechnungen)

## Screenshots

| Dashboard und Mandantenwechsel | Ein Kunde | Der Verlauf |
|---|---|---|
| ![Dashboard mit den Kacheln der Module und dem Umschalter](docs/images/switcher.png) | ![Kundendetails mit Tabs](docs/images/customer.png) | ![Verlauf eines Kunden](docs/images/customer-history.png) |

| Filter als Dialog | Bearbeiten (abhängige Felder) | Dunkel |
|---|---|---|
| ![Filterdialog der Kundenliste](docs/images/customers-filter.png) | ![Neuer Kunde](docs/images/customer-edit.png) | ![Kunde im dunklen Design](docs/images/customer-dark.png) |

| Module pro Mandant | Ein Plugin | Rechte |
|---|---|---|
| ![Module der Installation](docs/images/admin-modules.png) | ![Details eines Plugins](docs/images/admin-plugin.png) | ![Rechte-Matrix](docs/images/admin-permissions.png) |

| Ereigniskatalog | Einstellungen eines Moduls | System |
|---|---|---|
| ![Ereigniskatalog](docs/images/admin-events.png) | ![Einstellungen des CRM](docs/images/admin-settings.png) | ![Systemseite](docs/images/admin-system.png) |

| Auf dem Handy | Das Menü | Ein Freigabelink (ohne Konto) |
|---|---|---|
| ![Kundenliste auf dem Handy](docs/images/phone-customers.png) | ![Menü auf dem Handy](docs/images/phone-menu.png) | ![Freigegebene Kundenkarte](docs/images/share.png) |

## Schnellstart

```yaml
# docker-compose.yml
name: matbiz
services:
  matbiz:
    image: ghcr.io/real-ttx/matbiz:latest
    restart: unless-stopped
    depends_on:
      postgres:
        condition: service_healthy
    ports:
      - "2501:2501"
    environment:
      MATBIZ__Database__Host: postgres
      MATBIZ__Database__Password: matbiz
    volumes:
      - matbiz-data:/data
  postgres:
    image: postgres:17
    restart: unless-stopped
    environment:
      POSTGRES_PASSWORD: matbiz
      POSTGRES_DB: matbiz
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U postgres -d matbiz"]
      interval: 5s
      retries: 20
    volumes:
      - matbiz-db:/var/lib/postgresql/data
volumes:
  matbiz-data:
  matbiz-db:
```

```bash
docker compose up -d
```

Dann **http://localhost:2501** öffnen: Der erste Aufruf legt das Unternehmen (den ersten Mandanten) und das Administrator-Konto an. Datenbank und
Schemas werden beim Start angelegt und migriert; ein Update ist `docker compose pull && docker compose up -d`.

| Tag | gebaut aus | wofür |
|---|---|---|
| `ghcr.io/real-ttx/matbiz:latest` | `main` | Releases (`<major>.<minor>.<build>-<datum>`) |
| `ghcr.io/real-ttx/matbiz:nightly` | `dev` | neueste Entwicklung (`nightly-<build>-<datum>`) |

### Einstellungen

Keine ist nötig, außer der Datenbank. Alles Weitere stellt die Administration ein (gespeichert als JSON im Volume).

| Variable | Standard | Bedeutung |
|---|---|---|
| `MATBIZ__Database__Host`, `__Port`, `__Database`, `__Username`, `__Password` | `postgres`, `5432`, `matbiz`, `postgres`, `matbiz` | PostgreSQL |
| `MATBIZ__Server__PublicUrl` | – | Adresse für Freigabelinks (`https://erp.example.de`); sonst aus der Anfrage |
| `MATBIZ__Server__TimeZone` | `Europe/Berlin` | Zeitzone für Datumsangaben und Backup-Zeitpläne |
| `MATBIZ__Server__ForceSecureCookie` | `false` | Cookie nur über HTTPS (hinter einem Reverse Proxy mit TLS) |
| `MATBIZ_DATA` | `/data` | Datenverzeichnis (Konfiguration, Schlüssel, Plugins, Backups-Zwischenablage) |
| `MATBIZ_PORT` | `2501` | Port im Container |
| `MAT_API_KEY` | – | Schlüssel für `/api/state`, `/api/configure`, `/api/actions` (Mat-Plattformvertrag; Mattiverse setzt ihn) |
| `MATIDENTITY_AUTHORITY` | – | Adresse von MatIdentity (`https://id.example.de`); gesetzt: Anmeldung über MatIdentity (OIDC), das lokale Formular bleibt unter `/Account/Login?local=1` |
| `MATIDENTITY_CLIENT_ID` | `matbiz` | Client von MatBiz in MatIdentity |
| `MATIDENTITY_CLIENT_SECRET` | – | sein Geheimnis |
| `MATIDENTITY_INTERNAL_URL` | – | optional: Adresse, unter der MatBiz MatIdentity im Docker-Netz erreicht (Discovery, Schlüssel, Token); der Browser bleibt bei `MATIDENTITY_AUTHORITY` |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | – | gesetzt: Traces und Metriken per OTLP |

### Das Volume `/data`

```
/data
├─ config/app.json            Einstellungen der Installation (Datenbank und Server per Umgebungsvariable überschreibbar)
├─ config/modules/<id>.json   Einstellungen der Module (global und pro Mandant; Geheimnisse verschlüsselt)
├─ keys/                      DataProtection-Schlüssel (Sitzungen und Geheimnisse überleben Neustarts)
├─ plugins/<id>/<version>/    installierte Plugins; plugins/enabled.json = was beim Start geladen wird
├─ modules/<id>/              Dateien, die ein Modul selbst ablegt
└─ backups/                   lokale Sicherungen und Sicherheitskopien vor einer Wiederherstellung
```

## API

- **REST**: `/api/v1/<modul>/…`, beschrieben unter **`/openapi/v1.json`**. Anmeldung mit einem API-Schlüssel (Administration › API-Schlüssel):
  `Authorization: Bearer mbk_…` oder `X-MatBiz-Key: mbk_…`. Ein Schlüssel gehört zu **einem Mandanten** und hat **genau** die Rechte, mit denen er erstellt
  wurde. Aus dem Browser (Cookie) brauchen ändernde Aufrufe das Anti-Forgery-Token im Header `RequestVerificationToken`.
- **Fehler** sind RFC-7807-Problem-Details mit `correlationId` (steht auch im Audit-Log und in den Logs); `400` nennt die Felder.
- **Kompatibilität**: v1 wird nur erweitert. Der Vertragstest vergleicht jede Änderung mit `tests/contracts/openapi-v1.json`; Entfernen oder Umbenennen
  bricht den Build. Brüche bekommen `/api/v2`.

```bash
curl -H "Authorization: Bearer mbk_…" "http://localhost:2501/api/v1/crm/customers?q=nord&status=Active"
curl -X POST -H "Authorization: Bearer mbk_…" -H "Content-Type: application/json" \
     -d '{"name":"Beispiel GmbH","city":"Kiel"}' http://localhost:2501/api/v1/crm/customers
```

### Ereignisse und Webhooks

Jedes Ereignis kommt im selben Umschlag (Administration › Ereignisse zeigt den Katalog):

```json
{ "id": "…", "type": "crm.customer.created", "version": 1, "occurredUtc": "2026-10-17T09:30:00Z",
  "tenantId": 1, "userId": 3, "source": "crm", "correlationId": "…", "data": { "id": 42, "number": "K-00042", "name": "…" } }
```

Ein Webhook bekommt es per `POST` mit `X-MatBiz-Event`, `X-MatBiz-Delivery` (= Ereignis-Id, für Duplikate), `X-MatBiz-Timestamp` und
`X-MatBiz-Signature: sha256=HEX(HMAC-SHA256(geheimnis, timestamp + "." + body))`. Nicht-2xx-Antworten werden nach 1, 5, 30 Minuten, 2 und 12 Stunden
wiederholt. Zustellung ist *mindestens einmal*.

## Module und Plugins

| | Modul (eingebaut) | Assembly-Plugin | Integrations-Plugin |
|---|---|---|---|
| Ausgeliefert | mit dem Image | als ZIP hochgeladen | als `plugin.json` hochgeladen |
| Läuft | im Prozess | im Prozess, eigener Load-Context | außerhalb, eigener Dienst |
| Kann | alles | alles, was ein Modul kann | Webhooks empfangen, REST-API mit eigenem Schlüssel, Seiten im Sandbox-Frame |
| Isolation | Code-Review | statische Prüfung, Hash bei jedem Start, Rechtefreigabe | echte Sandbox: nur HTTP, nur freigegebene Rechte |

Ein **neues Modul** ist ein Projekt unter `src/Modules/`, das nur `MatBiz.Sdk` kennt, plus eine Zeile im `MatBiz.Web.csproj` – bestehende Module ändern sich
nicht ([docs/ROADMAP.md](docs/ROADMAP.md#ein-neues-modul-anlegen-kurzfassung)). Ein **Plugin** baut auf demselben SDK auf
([docs/PLUGINS.md](docs/PLUGINS.md)); das Beispiel `plugins/MatBiz.Plugins.Sample` bringt eine Seite, eine API, eine Kachel, einen Event-Handler und ein
eigenes Schema mit:

```powershell
./scripts/package-plugin.ps1        # -> artifacts/sample-hello-1.0.1.zip, dann Administration › Plugins
```

## Backup

Administration › Backup: **Ziele** (Ordner oder **NAS per SMB** mit Freigabe, Benutzer, Passwort – verschlüsselt gespeichert), **Pläne** (Zeitplan,
Umfang *System* oder *System und Dateien*, optional ein Passwort zum Verschlüsseln, Aufbewahrung: die letzten N plus je eine pro Tag/Woche/Monat) und
**Wiederherstellung** (von einem Ziel oder hochgeladen; vorher wird eine Sicherheitskopie angelegt). Eine Sicherung enthält alle Schemas (Plattform
und Module, binäres `COPY` in einer Transaktion), die Einstellungen ohne Datenbankpasswort und die Schlüssel; mit Dateien auch die Plugins.

## Entwicklung

```powershell
./scripts/redeploy.ps1            # Image neu bauen und Dev-Stack neu deployen: Web 2501, pgAdmin 2502, Postgres 12501
./scripts/redeploy.ps1 -Fresh     # dasselbe mit leeren Volumes
dotnet build MatBiz.slnx          # 0 Warnungen
$env:MATBIZ_TEST_DB = "Host=localhost;Port=12501;Username=postgres;Password=matbiz"; dotnet test MatBiz.slnx
cd tests/e2e; npm install; node flow.js http://localhost:2501   # End-to-End gegen den laufenden Stack
```

Details, Konventionen und Zugangsdaten des Dev-Stacks: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

```
src/MatBiz.Core                  TOTP, Passwort-Hashing, semantische Versionen (keine Web-Typen)
src/MatBiz.Sdk                   SDK für Module und Plugins: Verträge, ModuleDbContext, UI-Kit (Tabelle, Toolbar, Pager, Tabs, Felder)
src/MatBiz.Web                   Host und Plattformkern, Administration, MatUi (wwwroot/ui), MatPlatform (Kopie)
src/Modules/MatBiz.Modules.Crm   Referenzmodul CRM & Kunden
src/Modules/MatBiz.Modules.Products  Artikel & Produkte
src/Modules/MatBiz.Modules.Suppliers Lieferanten
src/Modules/MatBiz.Modules.Documents Dokumente
src/Modules/MatBiz.Modules.Tasks     Workflow & Aufgaben
src/Modules/MatBiz.Modules.Notifications Benachrichtigungen
src/Modules/MatBiz.Modules.Transfer  Import & Export
src/Modules/MatBiz.Modules.Sales     Vertrieb & Aufträge
src/Modules/MatBiz.Modules.Purchasing Einkauf
src/Modules/MatBiz.Modules.Stock     Lager & Warenwirtschaft
src/Modules/MatBiz.Modules.Invoicing Rechnungen
src/Modules/MatBiz.Modules.Accounting Buchhaltung
src/Modules/MatBiz.Modules.Reporting Reporting & BI
src/Modules/MatBiz.Modules.Projects  Projekte
src/Modules/MatBiz.Modules.Hr        Personal & Zeiterfassung
src/Modules/MatBiz.Modules.Service   Service & Wartung
plugins/                         Beispiel-Plugin (Assembly) und Integrations-Manifest
tests/MatBiz.Tests               Unit-, Integrations- und Vertragstests; tests/contracts = akzeptierte Verträge
tests/e2e                        End-to-End-Prüfung mit Playwright (installiertes Edge)
```

## Branches und Versionen

| Branch | Zweck | Version |
|---|---|---|
| `main` | Release | `<major>.<minor>.<build>-<yyyyMMdd>` |
| `dev` | Entwicklung | `nightly-<build>-<yyyyMMdd>` |
| lokal | – | `local-<yyyyMMdd>` |

`Major`/`Minor` stehen in [Directory.Build.props](Directory.Build.props), die Build-Nummer kommt aus der GitHub Action (`github.run_number`). Die Action
baut, testet (mit PostgreSQL), packt das Beispiel-Plugin und veröffentlicht das Image (amd64 und arm64) in der GitHub Container Registry.
