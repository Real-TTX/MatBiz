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

## Einstellungen

MatBiz läuft ohne jede dieser Variablen; sie verbinden es mit der Mat-Plattform (MatPlatform 2.7.0, Vertrag 2). In `docker-compose.yml`
stehen sie als auskommentierte Zeilen.

| Variable | Wofür |
|---|---|
| `MAT_API_KEY` | Schlüssel für `/api/state`, `/api/configure`, `/api/connections` (Kopfzeile `X-Api-Key`); ohne ihn antworten sie `401`. `/api` und `/api/health` sind offen. |
| `MAT_PUBLIC_URL` | Die öffentliche Adresse von MatBiz, z. B. `https://erp.example.com` (für Verbindungen und Links). |
| `MAT_FRAME_ANCESTORS` | Herkünfte (`https://home.example`), die MatBiz in einem Rahmen zeigen dürfen, etwa Mattiverse; sonst verbietet MatBiz jeden Rahmen. |
| `MATIDENTITY_AUTHORITY`, `MATIDENTITY_CLIENT_ID`, `MATIDENTITY_CLIENT_SECRET`, `MATIDENTITY_INTERNAL_URL` | Anmeldung über MatIdentity (wirksam ab C-02). |
| `NUGET_AUTH_TOKEN` | Nur zum Bauen: Token mit `read:packages` für GitHub Packages (`MatUi`, `MatBill.Domain`); beim Image als Geheimnis `nuget_auth_token`. |

## Generation 2

Das bisherige MatBiz liegt unverändert auf dem Branch `gen2` (Tag `gen2-final`). Es wird nicht weiterentwickelt; der Neubau übernimmt
daraus nur, was ein Paket ausdrücklich nennt.
