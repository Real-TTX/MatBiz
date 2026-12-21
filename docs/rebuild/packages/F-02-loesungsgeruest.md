---
id: F-02
title: Lösungsgerüst, Container, Port 2501
phase: F
lane: server
repo: MatBiz
size: M
depends: [F-01]
status: in-arbeit
---

# F-02 · Lösungsgerüst, Container, Port 2501

## Ziel

Auf `next` steht die leere Lösung mit allen Schichten aus ARCHITECTURE Abschnitt 3, ein Beispielmodul zeigt den Weg von der Seite über den
Dienst zum DTO, und die App läuft als ein Container auf Port 2501 neben PostgreSQL 17 und antwortet auf `/api/health`. Jedes spätere Paket
legt nur noch Dateien in dieses Gerüst; ein neues Modul braucht genau einen Ordner und eine Zeile in `MatBiz.slnx`.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 2, 3, 4.1 und 11; `docs/rebuild/research/07-vorlage-web-app.md`, Abschnitt 2.
- MatDo, Stand `origin/dev` (lesen mit `git -C ../MatDo show origin/dev:<Pfad>`): `Directory.Build.props`, `global.json`, `MatDo.slnx`,
  `Dockerfile`, die drei `docker-compose*.yml`, `src/MatDo.Domain/MatDo.Domain.csproj` (rein, `IsAotCompatible`, eigene Version),
  `src/MatDo.Web/MatDo.Web.csproj` (Razor-Klassenbibliothek), `src/MatDo.Web/Hosting/IDoHost.cs` und `MatDoWeb.cs`,
  `src/MatDo/Program.cs` (`--healthcheck`, Data Protection in `/data/keys`), `src/MatDo.Web/Localization/Texts.cs` (`TextCatalog`).
- Branch `gen2`: `Directory.Build.props` (Versionsschema), `Dockerfile` (Port, `MATBIZ_PORT`, `MATBIZ_DATA`), `docker-compose.dev.yml`
  (Ports 2501, 2502, 12501, Subnetz `10.253.25.0/24`), `src/MatBiz.Web/Program.cs` (Klasse `HealthCheck`, `DatabaseInitializer`),
  `tests/MatBiz.Tests/Integration/AppFixture.cs` (`DatabaseFactAttribute`).

## Umfang

1. **Wurzel:** `global.json` (SDK 10.0.100, `rollForward: latestMinor`) und `Directory.Build.props` aus `gen2` übernehmen (`MatBizMajor`,
   `MatBizMinor`, `Channel`, `BuildNumber`, `BuildDate`; Version `local-<Datum>`, `nightly-<Build>-<Datum>`, `<major>.<minor>.<build>-<Datum>`),
   ergänzt um `TreatWarningsAsErrors=true`; `MatBiz.slnx`; `.dockerignore`; `dotnet-tools.json` mit `dotnet-ef` 10; `nuget.config` mit
   `nuget.org` und der Quelle `matthix` (GitHub Packages, `https://nuget.pkg.github.com/Real-TTX/index.json`, Token aus
   `NUGET_AUTH_TOKEN`) und einer Paketquellen-Zuordnung (`packageSourceMapping`), die `MatBill.Domain` von `matthix` holt; F-05 ergänzt
   dort `MatUi*`. Das `Dockerfile` reicht das Token als Build-Geheimnis `nuget_auth_token` durch.
2. **Projekte** (Namensraum = Projektname, außer beim Host):

   | Projekt | SDK, Verweise | Inhalt in diesem Paket |
   |---|---|---|
   | `src/MatBiz.Domain` | `Microsoft.NET.Sdk`, als einziger Verweis das reine Domain-Paket `MatBill.Domain` 1.0.0 (NuGet, unverändert genutzt), `IsAotCompatible`, `IsTrimmable`, `IsPackable`, Version `0.1.0` von Hand | `README.md`, ein erster Typ `Rounding` (kaufmännisches Runden auf n Stellen) als Platzhalter mit Test |
   | `src/MatBiz.Contracts` | `Microsoft.NET.Sdk` → Domain; `IsPackable`, Version `0.1.0` | `BizException` (`Code`, `TextKey`, `Args`, `Field`), `Sample/SampleNoteDto`, die geteilten Typen `Records/RecordRef.cs`, `Lists/PageQuery.cs`, `Lists/PageResult.cs` |
   | `src/MatBiz.Kernel` | `Microsoft.NET.Sdk` → Contracts; EF Core 10.\*, `Npgsql.EntityFrameworkCore.PostgreSQL` 10.\*, `Microsoft.Extensions.*.Abstractions`, `Microsoft.Extensions.Hosting.Abstractions`, `Microsoft.Extensions.Http`, `Microsoft.AspNetCore.DataProtection.Abstractions` (die Dienste dazu meldet der Host an); **kein** `FrameworkReference` auf ASP.NET Core | `Hosting/IBizHost.cs`, `Texts/TextCatalog.cs`, `KernelServices.AddMatBizKernel` |
   | `src/Modules/MatBiz.Sample` | `Microsoft.NET.Sdk` → Kernel | Ordner `Models/`, `Data/`, `Business/SampleService.cs` |
   | `src/MatBiz.Web` | `Microsoft.NET.Sdk.Razor`, `FrameworkReference Microsoft.AspNetCore.App` → Kernel und `..\Modules\**\*.csproj` (Muster, keine Zeile je Modul) | `Hosting/MatBizWeb.cs`, `Areas/sample/Pages/Index.cshtml(.cs)`, `Api/sample/SampleApi.cs`, `Resources/Texts/*.json` |
   | `src/MatBiz` (Host, Assembly `MatBiz`, Namensraum `MatBiz.Host`) | `Microsoft.NET.Sdk.Web` → MatBiz.Web | `Program.cs`, `Platform/StandaloneBizHost.cs`, `HealthCheck.cs`, `Pages/Index.cshtml`, `appsettings.json` |
   | `tests/MatBiz.Domain.Tests` | xunit 2.9.3 → Domain | `RoundingTests` |
   | `tests/MatBiz.Tests` | xunit, `Microsoft.AspNetCore.Mvc.Testing` 10.\* → Host | `Support/TestDb.cs`, `Support/DatabaseFactAttribute.cs`, `Smoke/HealthTests.cs` |

3. **`src/Modules/Directory.Build.props`** bindet die Datei der Wurzel ein und gibt jedem Modul dasselbe mit: Projektverweis auf
   `MatBiz.Kernel`, die EF-Core-Pakete, `InternalsVisibleTo` für `MatBiz.Tests`. Die `.csproj` eines Moduls bleibt damit fast leer.
   In Kernel und Modulen stehen die EF-Core-Pakete mit `PrivateAssets="compile"`, damit `MatBiz.Web` sie nicht einmal sieht (prüfen: baut
   das nicht sauber, bleibt es bei normalen Verweisen, und allein der Architekturtest aus F-04 wacht).
4. **`IBizHost`** (in `MatBiz.Kernel.Hosting`, nach `IDoHost`): `BizActor Actor { get; }`, `TimeProvider Clock`, `string ConnectionString`,
   `string DataDirectory`, `string BasePath` (`/`), `string Layout`, `IDisposable RunAs(BizActor actor)` für Hintergrundarbeit und Tests.
   `BizActor` ist ein Record: `long? PersonId`, `string DisplayName`, `long? CompanyId`, `IReadOnlySet<string> Rights`, `bool IsAdmin`,
   `string Language` (`de`, `en`), `string TimeZone` (IANA), `BizChannel Channel` (`Browser`, `Device`, `Key`, `System`), `string
   CorrelationId`; dazu `Has(string right)` (wahr für Verwalter und für jedes Recht in `Rights`), `BizActor.Nobody` und
   `BizActor.System(companyId)`. `StandaloneBizHost` im Host liefert bis K-03 immer `Nobody` in der Sprache der Anfrage.
5. **Textkatalog** `TextCatalog` (Port aus MatDo, aber ohne ASP.NET): liest eingebettete Dateien `Resources/Texts/<name>.<sprache>.json`
   (flaches Objekt Schlüssel → Text, Platzhalter `{0}`) aus jedem mit `AddSource(assembly)` angemeldeten Assembly; `Text.T(key, args)` nimmt
   die Sprache aus `CultureInfo.CurrentUICulture`, `Text.In(language, key, args)` eine genannte. Ein Schlüssel beginnt mit dem Namen seiner
   Datei (`sample.Title` steht in `sample.de.json` und `sample.en.json`). Modultexte liegen in `src/MatBiz.Web/Resources/Texts/<modul>.*.json`,
   Texte des Hosts in `src/MatBiz/Resources/Texts/host.*.json`. In `MatBiz.Web` ein dünner `IStringLocalizer` darüber (`L["…"]` in Seiten).
5a. **Geteilte Vertragstypen** in `MatBiz.Contracts`, gehören diesem Paket, spätere Pakete nehmen sie nur: `Records/RecordRef.cs`
   (`RecordRef(Type, Id)`), `Lists/PageQuery.cs` (`PageQuery(Page, PageSize)`), `Lists/PageResult.cs`
   (`PageResult<T>(Items, Total, Matching, Page, PageSize)`). Die Listenanfrage von K-12 heißt `ListRequest` (nicht `ListQuery`, das gibt
   es schon in MatUi.Razor).
6. **Beispielmodul `sample`:** `SampleService.ListAsync()` liefert zwei feste `SampleNoteDto` (eine Datenbank bekommt das Modul in K-01, ein
   Manifest in K-05). Seite `/sample` zeigt sie, `GET /api/apps/v1/sample/notes` gibt sie als JSON. Das Modul wird nur angemeldet, wenn die
   Konfiguration `Modules:Sample` wahr ist (in `appsettings.Development.json` und in den Tests); im Auslieferungszustand antwortet beides 404.
7. **Host:** `Program.cs` mit `--healthcheck` am Anfang, Konfiguration aus `appsettings.json` plus Umgebungsvariablen mit Präfix `MATBIZ__`,
   Abschnitt `Database` (`Host`, `Port`, `Database`, `Username`, `Password`; die Vorgaben passen zu den Compose-Dateien), Datenordner
   `MATBIZ_DATA` (Vorgabe `/data`), Port `MATBIZ_PORT` (Vorgabe 2501), Data Protection mit Schlüsseln in `{data}/keys`, weitergereichte
   Kopfzeilen des Proxys, Sprachwahl `de`/`en` (Vorgabe `de`), `AddMatBizKernel()`, `AddMatBizWeb()`, `MapMatBizWeb()`, `MapRazorPages()`.
   Beim Start: auf PostgreSQL warten, die Datenbank anlegen, falls sie fehlt (nach `DatabaseInitializer.EnsureDatabaseAsync` aus `gen2`).
8. **`GET /api/health`** (anonym): `200` mit `{ "status": "ok", "version": "…" }`, `503` mit `"down"`, wenn die Datenbank nicht antwortet.
   Bis F-05 ein eigener kleiner Endpunkt; F-05 ersetzt ihn durch den der Plattform.
9. **Container:** `Dockerfile` nach MatDo (Bau auf `$BUILDPLATFORM`, `aspnet:10.0`, `USER $APP_UID`, `VOLUME /data`, `EXPOSE 2501`,
   `HEALTHCHECK … ["dotnet", "MatBiz.dll", "--healthcheck"]`); vor `dotnet restore` wird `src` als Ganzes kopiert, damit kein Modul eine
   Zeile im Dockerfile braucht. Drei Compose-Dateien ohne `${}`-Platzhalter, Dienste `web` und `db` (`postgres:17`, Datenbank, Benutzer und
   Passwort `matbiz`), Volumes `matbiz-data` und `matbiz-db`: `docker-compose.yml` (Image `ghcr.io/real-ttx/matbiz:latest`),
   `docker-compose.dev.yml` (`:nightly`, pgAdmin auf 2502), `docker-compose.local.yml` (`build: .`, pgAdmin 2502, PostgreSQL auf 12501,
   festes Subnetz `10.253.25.0/24`). `scripts/redeploy.ps1` und `redeploy.sh` für den Stack `local`.
10. **`CLAUDE.md`**, Abschnitt „Commands": `dotnet build MatBiz.slnx`, `dotnet test MatBiz.slnx` mit `MATBIZ_TEST_DB`, `dotnet run --project
    src/MatBiz` mit `MATBIZ__Database__Host=…`, `./scripts/redeploy.ps1`; dazu der Satz „Ein neues Modul: Ordner `src/Modules/MatBiz.<Name>`,
    eine Zeile in `MatBiz.slnx`, Seiten unter `src/MatBiz.Web/Areas/<id>/Pages`, API unter `src/MatBiz.Web/Api/<id>`".

### Schnittstellen

| | |
|---|---|
| Seiten | `/` (ein Satz und die Version, ohne Gestaltung), `/sample` |
| API | `GET /api/health`, `GET /api/apps/v1/sample/notes` |
| Einstellungen | `MATBIZ__Database__Host`, `…__Port`, `…__Database`, `…__Username`, `…__Password`, `MATBIZ_DATA`, `MATBIZ_PORT`, `Modules:Sample` |
| Erweiterungspunkte | `IBizHost`, `MatBizWeb.AddMatBizWeb`, `MapMatBizWeb`, `TextCatalog.AddSource` |

## Nicht im Umfang

- Workflows und Veröffentlichung der Pakete: F-03. Architekturtests und Tests des Textkatalogs: F-04.
- MatUi (samt seiner Zeile in der Paketquellen-Zuordnung von `nuget.config`), Layout, Sicherheitskopfzeilen (CSP), Logo, MatPlatform: F-05.
- `WebApplicationFactory`-Fixture mit Anmeldung, Fakes, `tests/e2e`, Demodaten: F-06 (baut auf `TestDb` auf, ersetzt es nicht).
- `BizDbContext`, Schemas, Migrationen: K-01. Konten und Anmeldung: K-03. `IBizModule`, Finden von `MatBiz.*.dll`, Schalten: K-05.
- Gruppe `/api/apps/v1` mit Schlüsselprüfung und Fehlerform: K-16. `MatBiz.CloudModule`: X-01.

## Fertig, wenn

- [ ] `dotnet build MatBiz.slnx -c Release` endet ohne Warnung (Warnungen sind Fehler), mit `-p:Channel=nightly -p:BuildNumber=7
      -p:BuildDate=20261213` heißt die Version `nightly-7-20261213`.
- [ ] `RoundingTests` in `MatBiz.Domain.Tests` sind grün; `MatBiz.Domain.csproj` hat keinen Projektverweis und als einzigen
      Paketverweis `MatBill.Domain` 1.0.0, das über die Zuordnung in `nuget.config` von GitHub Packages kommt.
- [ ] `RecordRef`, `PageQuery` und `PageResult<T>` liegen in `MatBiz.Contracts` unter `Records/` und `Lists/`.
- [ ] `HealthTests.The_app_starts_and_answers_health` (`[DatabaseFact]`, eigene Datenbank über `TestDb`, am Ende gelöscht) ist grün;
      `HealthTests.Health_is_down_without_a_database` erwartet `503`.
- [ ] `SampleTests`: `/sample` zeigt beide Notizen deutsch und mit `Accept-Language: en` englisch; ohne `Modules:Sample` antworten Seite
      und `GET /api/apps/v1/sample/notes` mit 404.
- [ ] `dotnet MatBiz.dll --healthcheck` endet mit 0, wenn die App läuft, sonst mit 1.
- [ ] Eine Zeile `using Microsoft.EntityFrameworkCore;` in `MatBiz.Web` oder `using Microsoft.AspNetCore.Http;` in `MatBiz.Kernel` bricht
      den Build (einmal von Hand geprüft, das Ergebnis steht im Commit-Text).
- [ ] `dotnet run --project src/MatBiz` gegen ein PostgreSQL außerhalb des Entwicklungsrechners legt die Datenbank an und antwortet auf
      `http://localhost:2501/api/health`.
- [ ] Das Image baut für `linux/amd64` auf dem Server (siehe Hinweise), der Container läuft nicht als root, `docker inspect` meldet nach
      dem Start `healthy`; `docker compose -f docker-compose.local.yml config` ist gültig.
- [ ] Texte des Beispielmoduls und des Hosts liegen deutsch und englisch vor; `CLAUDE.md` nennt die Befehle aus Schritt 10.

## Hinweise

- **Nicht gegen Docker Desktop auf dem Entwicklungsrechner bauen oder testen** (ARCHITECTURE 11). PostgreSQL für `dotnet run` und die
  Tests ist ein Wegwerf-Container auf dem Server `ve-docker-2`; das Image wird dort gebaut (`git archive` des Branches, `docker build`
  per SSH) oder von F-03 in CI. `redeploy.ps1` ist für den Inhaber gedacht.
- `IBizHost` wird hier in seiner endgültigen Form angelegt, damit K-01 bis K-05 ihn nicht nacheinander umbauen. K-02 füllt `CompanyId`,
  K-03 `PersonId`, K-04 `Rights`. Dienste nehmen `IBizHost`, nie `IHttpContextAccessor`; nur `StandaloneBizHost` kennt die Anfrage.
- `MatBiz.Domain` und `MatBiz.Contracts` tragen ihre Version von Hand (`MatDesign/docs/DOMAIN-PACKAGES.md`); der Server nimmt beide immer
  als Projekt, nie als Paket.
- `MatBill.Domain` 1.0.0 wird so genutzt, wie es ist; niemand ändert das Repo MatBill. Neue Regeln entstehen in `MatBiz.Domain`. Außer
  reinen Domain-Paketen dieser Art bekommt `MatBiz.Domain` keine Abhängigkeit.
- Die Plan-Regel schreibt je Modul und Sprache eine Textdatei vor (`<modul>.de.json`, `<modul>.en.json`); MatDo hält beide Sprachen in
  einer Datei. Der Port von `TextCatalog` liest deshalb das Format des Plans, die Idee bleibt dieselbe.
- Das Muster `..\Modules\**\*.csproj` gilt auch im Testprojekt. `MatBiz.slnx` kennt keine Muster; die eine Zeile je Modul bleibt.
- `TestDb` ist bewusst klein (Verbindung aus `MATBIZ_TEST_DB`, Datenbank `mbz_<zufall>` anlegen und mit `DROP DATABASE … WITH (FORCE)`
  entfernen): K-01 bis K-05 hängen nur an diesem Paket, nicht an F-06, und brauchen trotzdem eine Datenbank im Test.
