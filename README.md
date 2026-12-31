# MatBiz

Ein ERP aus Modulen für kleine Firmen: Kontakte, Artikel, Angebote, Aufträge, Rechnungen, Lager, Einkauf und Steuer, mit einem
Server samt Weboberfläche, einem Client für Windows und macOS und der Anbindung an MatCloud. Jedes Modul lässt sich je Firma ein- und
ausschalten; eine Branche stellt die passende Auswahl zusammen.

**Stand: im Aufbau.** Der Neubau entsteht auf diesem Branch (`next`) nach Plan:

- [Überblick](docs/rebuild/README.md): was anders wird, Module, Mockups, offene Entscheidungen
- [Architektur](docs/rebuild/ARCHITECTURE.md): die Entscheidungen, an die sich jedes Paket hält
- [Plan](docs/rebuild/PLAN.md): die Arbeitspakete mit Abhängigkeiten und Meilensteinen

## So sieht es aus

Alle Bilder zeigen die erfundene Beispielfirma „Klangwerk HiFi GmbH" (`--demo`) und entstehen aus der laufenden App
(`tests/e2e/README.md`).

### Heute

Die Startseite zeigt Zahlen und das, was als Nächstes zu tun ist. Jede Kachel gehört einem Modul und führt in dessen Liste. Hell und
dunkel folgen dem Gerät oder der eigenen Wahl.

![Startseite „Heute"](docs/images/heute.png)
![Startseite „Heute", dunkel](docs/images/heute-dunkel.png)

### Kontakt und Artikel

Kunden und Lieferanten stehen in einer Liste mit Suche, Filtern und gespeicherten Ansichten. Die Seite eines Kontakts sammelt Anschriften,
Ansprechpartner, Notizen und Belege. Artikel und Leistungen bringen Preis, Einheit und Steuersatz in jeden Beleg mit.

![Liste der Kunden](docs/images/kontakte.png)
![Seite eines Kontakts](docs/images/kontakt.png)
![Seite eines Artikels](docs/images/artikel.png)

### Angebot und Auftrag

Ein Angebot entsteht aus Kontakt und Positionen, jede Position auf ihrer eigenen Seite. Summen je Steuersatz, Rabatte und Skonto rechnet der
Server. Nimmt der Kunde an, wird daraus mit einem Klick ein Auftrag, und die Belegkette zeigt beide.

![Angebot bearbeiten](docs/images/angebot-bearbeiten.png)
![Auftrag mit Belegkette](docs/images/auftrag.png)

### Rechnung

Ein Auftrag wird ganz oder in Teilen berechnet, nie über mehr als offen ist. Beim Ausstellen entstehen Nummer, PDF und geprüfte E-Rechnung
(ZUGFeRD oder XRechnung), danach ändert sich nichts mehr. Die Rechnung geht per Mail hinaus oder über einen Link, den der Kunde ohne
Anmeldung öffnet.

![Liste der Rechnungen](docs/images/rechnungen.png)
![Rechnung mit Vorschau](docs/images/rechnung.png)
![Seite eines Freigabelinks](docs/images/freigabeseite.png)

### Zahlung und Mahnung

Eine Zahlung schlägt Betrag und Skonto vor und verteilt sich auf die offenen Posten. Was falsch gebucht ist, wird storniert und neu erfasst.
Der Mahnlauf schlägt vor, wer erinnert wird, und legt die Schreiben als PDF an.

![Zahlung erfassen](docs/images/zahlung-erfassen.png)
![Offene Posten](docs/images/offene-posten.png)
![Mahnlauf](docs/images/mahnlauf.png)
![Mahnschreiben](docs/images/mahnschreiben.png)

### Module

Jede Firma schaltet ein, was sie braucht. Eine Branche stellt die passende Auswahl zusammen. Was aus ist, verschwindet aus Menü, Seiten und
API; die Daten bleiben.

![Module einer Firma](docs/images/module.png)

### Am Handy

Alle Seiten passen auf das Handy. Aus Tabellen werden Karten. MatBiz lässt sich dort als App installieren.

<img src="docs/images/heute-handy.png" width="260" alt="Heute am Handy"> <img src="docs/images/rechnungen-handy.png" width="260" alt="Rechnungen am Handy, dunkel"> <img src="docs/images/rechnung-handy.png" width="260" alt="Rechnung am Handy">

## Bauen und testen

`dotnet build MatBiz.slnx`, dann `dotnet test MatBiz.slnx` mit `MATBIZ_TEST_DB` auf ein PostgreSQL (ohne werden die Tests mit Datenbank
übersprungen). Die CI (`.github/workflows/build.yml`) macht dasselbe und legt das Image `ghcr.io/real-ttx/matbiz` ab.

Einige Pakete (`MatBill.Domain`, `MatUi`, auch die eigenen `MatBiz.Domain` und `MatBiz.Contracts` für andere Repos) kommen von GitHub
Packages, das auch zum Lesen ein Token will: einmal `gh auth refresh -h github.com -s read:packages`, dann `gh auth token` als
Umgebungsvariable `NUGET_AUTH_TOKEN` setzen.

## Als App installieren

MatBiz lässt sich im Browser als App installieren (Manifest `manifest.webmanifest`, Service Worker `sw.js`). Seiten kommen immer zuerst
aus dem Netz; eine schon geöffnete Seite bleibt ohne Netz lesbar und ist als Kopie gekennzeichnet, sonst erscheint „Keine Verbindung“.
Ohne Netz wird nichts gespeichert. Beim Abmelden, auf der Anmeldeseite und beim Wechsel der Firma werden die behaltenen Seiten gelöscht.

Die Symbole unter `src/MatBiz/wwwroot/img/` werden aus `branding/icon.svg` und `branding/icon-bleed.svg` (Icon-System von
Matthix.Apps) gerendert und eingecheckt: `node tools/render-icons.mjs`, einmalig vorher `cd tests/e2e && npm install && npx
playwright-core install chromium-headless-shell` (gerendert wird mit Playwrights eigener Headless-Shell, nie mit Edge oder Chrome).

## Einstellungen

MatBiz läuft ohne jede dieser Variablen; sie verbinden es mit der Mat-Plattform (MatPlatform 2.7.0, Vertrag 2). In `docker-compose.yml`
stehen sie als auskommentierte Zeilen.

| Variable | Wofür |
|---|---|
| `MAT_API_KEY` | Schlüssel für `/api/state`, `/api/configure`, `/api/actions`, `/api/connections`, `/api/bindings`, `/api/widgets`, `/api/quotas` (Kopfzeile `X-Api-Key`, oder ein Token von MatIdentity); ohne ihn antworten sie `401`. `/api` und `/api/health` (der `HEALTHCHECK` des Containers) sind offen. |
| `MAT_PUBLIC_URL` | Die öffentliche Adresse von MatBiz, z. B. `https://erp.example.com` (Links in Mails, Verbindungen, Geräte-Anmeldung). Gesetzt ist die Einstellung „Öffentliche Adresse“ fest, auf der Seite und in `/api/configure`. |
| `MAT_INTERNAL_URL` | Die Adresse, unter der andere Apps MatBiz im selben Netz erreichen (`http://matbiz:2501`); sonst die öffentliche. |
| `MAT_FRAME_ANCESTORS` | Herkünfte (`https://home.example`), die MatBiz in einem Rahmen zeigen dürfen, etwa Mattiverse; sonst verbietet MatBiz jeden Rahmen. |
| `MATIDENTITY_AUTHORITY` | Adresse von MatIdentity: schaltet die Anmeldung über MatIdentity ein (neben der eigenen, die immer bleibt). |
| `MATIDENTITY_CLIENT_ID`, `MATIDENTITY_CLIENT_SECRET` | Client von MatBiz bei MatIdentity (Vorgabe der Id: `matbiz`). |
| `MATIDENTITY_INTERNAL_URL` | Adresse von MatIdentity im selben Netz, wenn sie von der öffentlichen abweicht. |
| `MATSMTP_HOST`, `MATSMTP_PORT`, `MATSMTP_USERNAME`, `MATSMTP_PASSWORD`, `MATSMTP_FROM`, `MATSMTP_TLS` | Bindung `mail.smtp`: alle Mails über MatSMTP; die eigenen SMTP-Einstellungen sind dann fest. |
| `MATAI_URL`, `MATAI_KEY`, `MATAI_MODEL` | Bindung `ai.openai`: Vorschläge des Assistenten über MatAi (ab C-06). `MATAI_URL` allein genügt für einen Dienst ohne Schlüssel. |
| `NUGET_AUTH_TOKEN` | Nur zum Bauen: Token mit `read:packages` für GitHub Packages (`MatUi`, `MatBill.Domain`); beim Image als Geheimnis `nuget_auth_token`. |

Jede Bindung lässt sich auch ohne Broker eintragen: mit den Variablen oben oder, wo MatPlatform es erlaubt, von Hand unter
„Einstellungen → Verbindungen“. `GET /api` beschreibt MatBiz für die Plattform: Seiten, Kacheln, die Einstellungen `publicUrl`,
`sessionDays` und `requireTotp`, die Aktionen „Aufräumen“ und „Jetzt sichern“, die Rollen `admin` und `user`, die Rechte aller
Module, die in mindestens einer Firma an sind, das Kontingent `companies` und die Beiträge zum Startbildschirm.

## Generation 2

Das bisherige MatBiz liegt unverändert auf dem Branch `gen2` (Tag `gen2-final`). Es wird nicht weiterentwickelt; der Neubau übernimmt
daraus nur, was ein Paket ausdrücklich nennt.
