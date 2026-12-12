# Entwicklung

## Dev-Stack

```powershell
./scripts/redeploy.ps1          # baut das Image neu und deployt den Stack (immer so testen, kein Watcher)
./scripts/redeploy.ps1 -Fresh   # mit leeren Volumes: die Einrichtung erscheint wieder
```

| Dienst | Adresse | Zugang |
|---|---|---|
| MatBiz | http://localhost:2501 | der erste Aufruf legt Mandant und Admin an |
| pgAdmin | http://localhost:2502 | `admin@matbiz.example.com` / `matbiz`; Server `postgres`, Benutzer `postgres`, Passwort `matbiz` |
| PostgreSQL | `localhost:12501` | `postgres` / `matbiz` (für Tests und Werkzeuge) |

**Test-Zugang des Dev-Stacks** (nur lokal, von `tests/e2e/flow.js` und den Screenshot-Skripten benutzt): `admin@example.com` / `Start12345` (das Testkonto aller Mat-Apps).
Überschreibbar mit `MB_USER` / `MB_PASS`.

## Tests

```powershell
dotnet build MatBiz.slnx
$env:MATBIZ_TEST_DB = "Host=localhost;Port=12501;Username=postgres;Password=matbiz"
dotnet test MatBiz.slnx                       # ohne MATBIZ_TEST_DB werden die Integrationstests übersprungen
$env:MATBIZ_UPDATE_CONTRACTS = "1"; dotnet test MatBiz.slnx   # nach einer bewusst kompatiblen API-/Event-Änderung: Verträge neu schreiben
cd tests/e2e; npm install; node flow.js http://localhost:2501
```

- `tests/MatBiz.Tests/Core|Platform`: Unit-Tests ohne Datenbank.
- `tests/MatBiz.Tests/Integration`: die Anwendung im Speicher gegen eine eigene, temporäre Datenbank (`AppFixture`).
- `tests/MatBiz.Tests/Contracts`: OpenAPI und Ereigniskatalog gegen `tests/contracts`, MatPlatform-Definition, Icons im Sprite.
- `tests/e2e/flow.js`: der laufende Stack im Browser (Playwright, unter Windows mit seiner eigenen Headless-Shell, nie Edge/Chrome) inkl. Webhook-Empfänger auf Port 2599,
  TOTP-Anmeldung und Plugin-Update mit Neustart.
- `tests/e2e/demo`: Demo-Daten (Nordwind Handel GmbH, erfunden) und die Screenshots in `docs/images`, siehe `tests/e2e/demo/README.md`.

## Konventionen

- **Datenbank**: PostgreSQL, ein Schema pro Modul, Tabellen PascalCase (= Entitätsname), `Id` BIGINT, `CreateDate/CreateUserId/UpdateDate/UpdateUserId`
  auf jedem Datensatz, `UpdateState` (0 gelöscht, 1 angelegt, 2 geändert) für Soft Delete, `Token` (uuid) für alles, was als Schlüssel nach außen geht.
  Das erledigt `ModuleDbContext`. Enums als Text (außer `UpdateState`).
- **Migrationen**: `dotnet ef migrations add <Name> -p <Projekt> -s src/MatBiz.Web -c <Context> -o Data/Migrations` (Plattform: `PlatformDbContext`,
  CRM: `CrmDbContext`). Sie laufen beim Start automatisch, je Modul in Abhängigkeitsreihenfolge.
- **Konfiguration** in JSON (`/data/config`), **Logik** in Postgres.
- **UI** (MatDesign/MatUi): Listen = Toolbar oben (Suche, Filter, Sortierung als Dialoge), Tabelle, Pager direkt darunter, Aktionen darunter links;
  Anlegen/Bearbeiten auf eigener Seite; Buttons in einer Zeile positiv → negativ, Löschen mit Abstand (`mb-buttons`); abhängige Felder mit `show-if`;
  keine Inline-Skripte/-Styles (CSP). Controls aus dem SDK: `_Table`, `_Toolbar`, `_Pager`, `_LinkTabs`, `mb-tabs`, `mb-input`, `mb-select`,
  `mb-textarea`, `mb-switch`, `mb-radios`, `mb-picker`, `mb-checks`, `mb-card`, `mb-summary`, `mb-buttons` – mehrere gleiche Controls je Seite
  funktionieren (Ids werden aus der Id des Controls abgeleitet).
- **MatUi** (`src/MatBiz.Web/wwwroot/ui`) ist eine Kopie aus MatDesign: nie von Hand ändern, sondern `scripts/sync-matui.ps1`
  (`scripts/check-matui.ps1` zeigt Neuigkeiten). Eigene Icons in `mb-icons.svg`.
- **MatPlatform** (`src/MatBiz.Web/MatPlatform`) ist eine Kopie aus MatDesign (`node ../MatDesign/tools/matplatform-copy.js src/MatBiz.Web`).
- **Code**: wenig Verschachtelung, frühe Returns, mehrere zusammengehörige Funktionen in einer Klasse sind in Ordnung; Microsoft-C#-Richtlinien;
  Oberflächentexte Deutsch, Code und Kommentare Englisch.
- **Git**: `main` (Release), `dev` (Entwicklung); Commits und Pushes nur unter dem Namen des Projektinhabers, ohne Co-Author-Zeilen.
