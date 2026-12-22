# MatBiz

Ein ERP aus Modulen für kleine Firmen: Kontakte, Artikel, Angebote, Aufträge, Rechnungen, Lager, Einkauf und Steuer, mit einem
Server samt Weboberfläche, einem Client für Windows und macOS und der Anbindung an MatCloud. Jedes Modul lässt sich je Firma ein- und
ausschalten; eine Branche stellt die passende Auswahl zusammen.

**Stand: im Aufbau.** Der Neubau entsteht auf diesem Branch (`next`) nach Plan:

- [Überblick](docs/rebuild/README.md): was anders wird, Module, Mockups, offene Entscheidungen
- [Architektur](docs/rebuild/ARCHITECTURE.md): die Entscheidungen, an die sich jedes Paket hält
- [Plan](docs/rebuild/PLAN.md): die Arbeitspakete mit Abhängigkeiten und Meilensteinen

![MatBiz: Startseite „Heute" (Mockup)](docs/rebuild/mockups/png/01-heute.png)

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
| `MATAI_URL`, `MATAI_KEY`, `MATAI_MODEL` | Bindung `ai.openai`: Vorschläge des Assistenten über MatAi (ab C-06). |
| `MAT_CLOUD_ACCOUNT_URL`, `MAT_CLOUD_ACCOUNT_INTERNAL_URL`, `MAT_CLOUD_ACCOUNT_KEY` | Bindung `cloud.account` durch einen Broker; sonst verbindet sich MatBiz selbst unter „Verbindungen“ mit MatCloud (C-04). |
| `NUGET_AUTH_TOKEN` | Nur zum Bauen: Token mit `read:packages` für GitHub Packages (`MatUi`, `MatBill.Domain`); beim Image als Geheimnis `nuget_auth_token`. |

Jede Bindung lässt sich auch ohne Broker eintragen: mit den Variablen oben oder, wo MatPlatform es erlaubt, von Hand unter
„Einstellungen → Verbindungen“. `GET /api` beschreibt MatBiz für die Plattform: Seiten, Kacheln, die Einstellungen `publicUrl`,
`sessionDays` und `requireTotp`, die Aktionen „Aufräumen“ und „Jetzt sichern“, die Rollen `admin` und `user`, die Rechte aller
Module, die in mindestens einer Firma an sind, das Kontingent `companies` und die Beiträge zum Startbildschirm.

## Generation 2

Das bisherige MatBiz liegt unverändert auf dem Branch `gen2` (Tag `gen2-final`). Es wird nicht weiterentwickelt; der Neubau übernimmt
daraus nur, was ein Paket ausdrücklich nennt.
