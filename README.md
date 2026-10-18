<div align="center">

<img src="src/MatBiz.Web/wwwroot/logo.svg" width="96" alt="MatBiz" />

# MatBiz

**Das modulare ERP der Mat-Familie – selbst gehostet, schlank, erweiterbar.**

Kunden, Vertrieb, Einkauf, Lager, Rechnungen, Buchhaltung, Projekte, Personal und Service in einer Oberfläche.
Ein Container plus PostgreSQL, deutsche Oberfläche, REST-API für alles, Plugins von Drittanbietern.

</div>

![Das Dashboard mit den Kacheln aller Module](docs/images/dashboard.png)

---

## Worum es geht

MatBiz soll ein All-in-One-ERP werden, das trotzdem schlank bleibt: Jede fachliche Funktion (CRM, Artikel, Einkauf, Lager, Rechnungen …) ist ein
**Modul** mit eigenem Datenbankschema, eigenen Seiten, eigener REST-API, eigenen Rechten und Ereignissen. Der **Plattformkern** liefert, was alle
Module brauchen: Anmeldung mit TOTP, Mandanten, Rechte, Konfiguration, Audit-Log, Ereignisse und Webhooks, die Modul- und Plugin-Verwaltung, Backup und
die Administration. **Plugins** von Drittanbietern erweitern MatBiz, ohne den Code von MatBiz anzufassen – im Prozess (geprüft) oder als
Integrations-Dienst außerhalb (echte Sandbox über die API).

Die Module reden nur über **Ereignisse** miteinander: Ein bestätigter Auftrag reserviert im Lager, eine ausgestellte Rechnung wird automatisch gebucht
und landet in den Kennzahlen – ohne dass ein Modul die Tabellen eines anderen liest.

Alle Funktionen im Detail: [docs/MODULES.md](docs/MODULES.md) · Architektur und Annahmen: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) ·
Plan und Stand: [docs/ROADMAP.md](docs/ROADMAP.md) · Plugins: [docs/PLUGINS.md](docs/PLUGINS.md) · Entwicklung: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)

## Auf einen Blick

**Plattform**
- Anmeldung mit **TOTP** und Wiederherstellungscodes, Sperre nach Fehlversuchen, Sitzungen überleben Neustarts; optional über **MatIdentity** (OIDC)
- **Mandanten** mit Wechsel im Menü, **Rechte** pro Modul mit Matrix, API-Schlüssel mit genau ihren Rechten, **Freigabelinks** ohne Konto
- Module pro Mandant ein- und ausschalten, **Einstellungen** als Formular, **Audit-Log** jeder Änderung, globale **Suche**, **Benachrichtigungen**
- **Backup** mit Zeitplänen direkt auf ein **NAS per SMB**, Aufbewahrung, Verschlüsselung, Wiederherstellung
- **Plugins** hochladen, prüfen, freigeben, aktualisieren (mit Rollback); **Webhooks** mit HMAC-Signatur
- **Eigene Felder** (Text, Zahl, Datum, Ja/Nein, Auswahl, Verweis auf Datensätze) und **Wertelisten** ohne Code, in Formular, Seite, API und Ereignissen

**Kunden & Vertrieb**
- **CRM**: Firmen und **Personen als eigene Datensätze** (eine Person für mehrere Firmen, mit Rolle), Firmengruppen, mehrere Adressen (Rechnung, Lieferung), Verlauf
- **Angebote → Aufträge** mit Positionen aus dem Artikelstamm, Rabatt, MwSt. je Satz, **Druckansicht** als PDF
- **Rechnungen** mit lückenloser Nummer beim Ausstellen, Zahlungseingängen, Storno per **Gutschrift**, Pflichtangaben im Druck

**Einkauf & Lager**
- **Artikel** mit Bildern, **Varianten** (Größe, Farbe …), **Staffel- und Kundengruppenpreisen** (vom Vertrieb automatisch angewandt), formatierter Beschreibung, Kategoriebaum, Hersteller, Maßen, Zolltarifnummer, Preisen netto/brutto, EAN-Prüfung; Einkaufspreise nur mit eigenem Recht
- **Lieferanten** mit Einkaufskonditionen je Artikel; **Bestellungen** mit Wareneingang in Teilen
- **Lager** je Lagerort: Zugang aus dem Wareneingang, Reservierung aus Aufträgen, Abgang beim Abschluss, Inventur, Umbuchung, Meldebestand
- **Produktion**: Stücklisten und Fertigungsaufträge; beim Abschluss bucht das Lager die Komponenten ab und das Fertigprodukt zu

**Finanzen & Auswertung**
- **Doppelte Buchführung** (SKR03): Rechnungen und Zahlungen werden automatisch gebucht; Storno, Festschreibung, **Umsatzsteuer**, Summen und Salden
- **Kennzahlen** je Jahr mit Vorjahresvergleich, Monatsdiagramm und besten Kunden

**Projekte, Personal & Service**
- **Projekte** mit Budget, Meilensteinen und Projektzeiten je Person
- **Zeiterfassung** mit Kommen/Gehen, gesetzlicher Pause und Stundensaldo; **Urlaub** mit Genehmigung, Krankmeldungen
- **Service & Wartung**: Anlagen beim Kunden mit Wartungsintervall, fällige Wartungen mit einem Klick als Auftrag, Stunden und Material

**Daneben**: Dokumente mit Versionen, Aufgaben mit Workflow-Regeln („wenn Ereignis, dann Aufgabe“), Import und Export als CSV, helles und dunkles
Design, vollständig bedienbar auf dem Handy.

## Screenshots

### Vom Angebot zur Rechnung

![Ein Auftrag mit Positionen, Summen und Status](docs/images/sales-order.png)

Ein Angebot wird mit einem Klick zum Auftrag; Kunde, Artikel und Preise werden in den Beleg kopiert, damit er sich später nicht mehr verändert.
Aus dem bestätigten Auftrag entsteht die Rechnung – mit Nummer erst beim Ausstellen.

| Rechnungen | Eine Rechnung | Druckansicht |
|---|---|---|
| ![Liste der Rechnungen mit offenen Beträgen](docs/images/invoices.png) | ![Rechnung mit Zahlungseingängen](docs/images/invoice.png) | ![Druckansicht der Rechnung](docs/images/invoice-print.png) |

### Kunden

| Kundenliste | Ein Kunde | Der Verlauf |
|---|---|---|
| ![Kundenliste mit Toolbar](docs/images/customers.png) | ![Kundendetails mit Tabs](docs/images/customer.png) | ![Verlauf eines Kunden](docs/images/customer-history.png) |

Suche, Filter als Dialog, Sortierung und CSV-Export haben alle Listen gemeinsam – dieselben Bausteine nutzt jedes Modul und jedes Plugin.

### Personen, eigene Felder und Wertelisten

| Eine Person, mehrere Firmen | Ansprechpartner beim Kunden | Eigene Felder | Wertelisten |
|---|---|---|---|
| ![Person mit ihren Firmen](docs/images/person.png) | ![Ansprechpartner eines Kunden](docs/images/customer-contacts.png) | ![Eigene Felder für Kunden](docs/images/admin-fields.png) | ![Werteliste Branche](docs/images/admin-lookups.png) |

Personen sind eigene Datensätze und können für mehrere Firmen arbeiten. Eigene Felder (Text, Zahl, Datum, Auswahl, Verweis auf einen Datensatz)
und Wertelisten pflegt die Administration ohne Code – für Kunden, Personen, Artikel, Lieferanten, Projekte, Service und Personal.

### Artikel in der Tiefe

| Bilder, Beschreibung, Anhänge | Varianten |
|---|---|
| ![Artikel mit Galerie und Datenblatt](docs/images/product-gallery.png) | ![Varianten eines Artikels](docs/images/product-variants.png) |

Bilder mit Hauptbild, formatierte Beschreibung, Datenblätter, Zubehör und Alternativen, Staffel- und Kundengruppenpreise – und Varianten, die
vollwertige Artikel mit eigener Nummer, EAN, Preis und Bestand sind.

### Einkauf, Artikel und Lager

| Bestellungen | Artikel | Lagerbestand |
|---|---|---|
| ![Bestellungen bei Lieferanten](docs/images/purchasing.png) | ![Artikelliste](docs/images/products.png) | ![Bestand je Artikel mit Reserviert und Verfügbar](docs/images/stock.png) |

Der Wareneingang bucht zu, ein bestätigter Auftrag reserviert, ein abgeschlossener bucht ab – das Lager folgt den Ereignissen der anderen Module.

### Buchhaltung und Kennzahlen

![Kennzahlen eines Jahres mit Monatsdiagramm](docs/images/reporting.png)

| Journal | Auswertungen |
|---|---|
| ![Buchungsjournal](docs/images/accounting.png) | ![Ergebnis und Umsatzsteuer](docs/images/accounting-reports.png) |

Rechnungen, Gutschriften und Zahlungen werden automatisch doppelt gebucht. Die Kennzahlen bauen eine eigene Faktentabelle aus den Ereignissen auf und
lesen nie die Daten anderer Module.

### Projekte, Zeiten und Personal

| Ein Projekt | Meine Zeit | Abwesenheiten |
|---|---|---|
| ![Projekt mit Budget, Meilensteinen und Zeiten](docs/images/project.png) | ![Kommen und Gehen mit Wochenübersicht](docs/images/hr.png) | ![Offene Urlaubsanträge](docs/images/hr-absences.png) |

### Service & Wartung

| Serviceaufträge | Ein Auftrag | Anlagen und fällige Wartungen |
|---|---|---|
| ![Liste der Serviceaufträge](docs/images/service.png) | ![Serviceauftrag mit Stunden und Material](docs/images/service-ticket.png) | ![Anlagen mit fälligen Wartungen](docs/images/service-equipment.png) |

Eine fällige Wartung wird mit einem Klick zum Auftrag; ist er erledigt, rückt der nächste Termin um das Intervall weiter.

### Administration

| Module pro Mandant | Rechte | Ereigniskatalog |
|---|---|---|
| ![Module der Installation](docs/images/admin-modules.png) | ![Rechte-Matrix](docs/images/admin-permissions.png) | ![Ereigniskatalog](docs/images/admin-events.png) |

| Ein Plugin | Einstellungen eines Moduls | Backup-Pläne |
|---|---|---|
| ![Details eines Plugins](docs/images/admin-plugin.png) | ![Einstellungen des Service-Moduls](docs/images/admin-settings.png) | ![Backup-Pläne](docs/images/admin-backup.png) |

### Dunkel, auf dem Handy, ohne Konto

| Dunkel | Ein Auftrag dunkel | Mandant und Menü wechseln |
|---|---|---|
| ![Dashboard im dunklen Design](docs/images/dashboard-dark.png) | ![Auftrag im dunklen Design](docs/images/sales-order-dark.png) | ![Umschalter für Mandant und Menü](docs/images/switcher.png) |

| Handy | Das Menü | Ein Serviceauftrag | Freigabelink |
|---|---|---|---|
| ![Dashboard auf dem Handy](docs/images/phone-dashboard.png) | ![Menü auf dem Handy](docs/images/phone-menu.png) | ![Serviceauftrag auf dem Handy](docs/images/phone-ticket.png) | ![Freigegebene Kundenkarte](docs/images/share.png) |

## Schnellstart

Fertige Images liegen in der GitHub Container Registry (amd64 und arm64):

| Tag | gebaut aus | wofür |
|---|---|---|
| `ghcr.io/real-ttx/matbiz:latest` | `main` | Releases (`<major>.<minor>.<build>-<datum>`) |
| `ghcr.io/real-ttx/matbiz:nightly` | `dev` | neueste Entwicklung (`nightly-<build>-<datum>`) |

### 1. Einfach starten

Das hier als `docker-compose.yml` speichern und starten – mehr braucht es nicht:

```yaml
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
      TZ: Europe/Berlin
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
      timeout: 5s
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
Schemas werden beim Start angelegt und migriert (Health-Check: `/api/health`). Ein Update ist `docker compose pull && docker compose up -d`.

![Die Anmeldung](docs/images/login.png)

### 2. Im Betrieb: eigenes Passwort, HTTPS, Backups auf das NAS

Für den echten Einsatz gehört das Datenbankpasswort in eine `.env` neben der `docker-compose.yml`, und vor MatBiz steht ein Reverse Proxy mit TLS
(Caddy, Traefik, nginx, der Proxy des NAS …):

```bash
# .env
MATBIZ_DB_PASSWORD=ein-langes-zufälliges-passwort
```

```yaml
name: matbiz

services:
  matbiz:
    image: ghcr.io/real-ttx/matbiz:latest
    restart: unless-stopped              # bringt MatBiz auch nach „Neu starten“ für Plugins zurück
    depends_on:
      postgres:
        condition: service_healthy
    ports:
      - "127.0.0.1:2501:2501"            # nur für den Reverse Proxy auf demselben Host
    environment:
      MATBIZ__Database__Host: postgres
      MATBIZ__Database__Password: ${MATBIZ_DB_PASSWORD}
      MATBIZ__Server__PublicUrl: https://erp.example.de   # Adresse für Freigabelinks
      MATBIZ__Server__ForceSecureCookie: "true"           # Cookie nur über HTTPS
      TZ: Europe/Berlin
    volumes:
      - matbiz-data:/data
      # Backups gehen per SMB direkt aus MatBiz auf das NAS (Administration › Backup › Ziele);
      # ein eingebundener Ordner geht genauso:
      # - /mnt/nas/matbiz-backups:/backups

  postgres:
    image: postgres:17
    restart: unless-stopped
    environment:
      POSTGRES_PASSWORD: ${MATBIZ_DB_PASSWORD}
      POSTGRES_DB: matbiz
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U postgres -d matbiz"]
      interval: 5s
      timeout: 5s
      retries: 20
    volumes:
      - matbiz-db:/var/lib/postgresql/data

volumes:
  matbiz-data:
  matbiz-db:
```

Ein passender Caddy-Eintrag ist eine Zeile: `erp.example.de { reverse_proxy 127.0.0.1:2501 }`.

Danach in der Administration: **Sicherheit** (TOTP für alle Pflicht?), **Backup** (Ziel, Plan, Aufbewahrung, optional Verschlüsselung),
**Module** (was ein Mandant braucht) und **Benutzer**.

### 3. Aus dem Quellcode

```bash
docker compose -f docker-compose.dev.yml up -d --build   # Web 2501, pgAdmin 2502, Postgres 12501
```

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
src/Modules/MatBiz.Modules.Production Produktion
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
