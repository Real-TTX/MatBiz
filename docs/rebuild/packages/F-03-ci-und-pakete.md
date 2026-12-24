---
id: F-03
title: CI: Image, Tests, NuGet-Pakete Domain und Contracts
phase: F
lane: server
repo: MatBiz
size: S
depends: [F-02]
status: fertig
---

# F-03 · CI: Image, Tests, NuGet-Pakete Domain und Contracts

## Ziel

Jeder Push auf `next` baut die Lösung ohne Warnung, lässt alle Tests gegen ein PostgreSQL laufen und legt ein Image für amd64 und arm64
in die Registry. Ein zweiter Workflow veröffentlicht `MatBiz.Domain` und `MatBiz.Contracts` als NuGet-Pakete auf GitHub Packages und
setzt je Version ein Tag. Damit hat der Desktop-Client (D-01) etwas, das er einbinden kann, und kein Paket wird mehr „grün" ohne CI.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 2 und 3; `docs/rebuild/research/03-mat-plattform-und-matui.md`, Abschnitt 6.
- Branch `gen2`: `.github/workflows/build.yml` (Dienst `postgres:17`, Versionsermittlung, QEMU, Buildx, Tags je Kanal). Er ist die Vorlage
  für `build.yml`; die Schritte zum Beispiel-Plugin entfallen.
- MatDo, Stand `origin/dev`: `.github/workflows/domain.yml` (testen, packen, Version lesen, „veröffentlicht und unverändert" gegen das
  Tag prüfen, `dotnet nuget push`, Tag setzen) und der Schritt „Log in to GHCR" in `build.yml` (`GHCR_USER`/`GHCR_TOKEN` als Ausweg).
- MatDesign, Stand `origin/dev`: `docs/DOMAIN-PACKAGES.md`, Abschnitte 2 und 5 (Feed, wer veröffentlicht, Versionen).

## Umfang

1. **`.github/workflows/build.yml`**, Auslöser: Push auf `next`, `dev`, `main`; Pull Requests gegen diese drei; `workflow_dispatch`.
   Rechte `contents: read`, `packages: write`. Ein Job auf `ubuntu-latest` mit dem Dienst `postgres:17` (`POSTGRES_PASSWORD: matbiz`,
   Port 5432, `pg_isready` als Prüfung). Schritte:
   - Kanal bestimmen: `main` → `release`, `dev` → `nightly`, `next` → `nightly` (baut wie nightly, schiebt aber nur eigene Marken, siehe
     Schritt 2), alles andere und jeder Pull Request → `local`;
     `BuildNumber` = `GITHUB_RUN_NUMBER`, `BuildDate` = heutiges Datum in UTC.
   - `dotnet restore MatBiz.slnx` mit `NUGET_AUTH_TOKEN: ${{ secrets.GITHUB_TOKEN }}` (seit F-02 kommt `MatBill.Domain`, ab F-05 auch
     MatUi von GitHub Packages).
   - `dotnet build MatBiz.slnx -c Release --no-restore` mit `-p:Channel`, `-p:BuildNumber`, `-p:BuildDate`.
   - `dotnet test MatBiz.slnx -c Release --no-build --logger GitHubActions` mit
     `MATBIZ_TEST_DB: Host=localhost;Port=5432;Username=postgres;Password=matbiz`. Das Paket `GitHubActionsTestLogger` kommt in beide
     Testprojekte.
   - Version als Text ermitteln (`dotnet msbuild src/MatBiz/MatBiz.csproj -getProperty:InformationalVersion …`) und in die
     Zusammenfassung des Laufs schreiben.
   - QEMU, Buildx, Anmeldung an `ghcr.io` (nicht bei Pull Requests) mit `secrets.GHCR_USER || github.actor` und
     `secrets.GHCR_TOKEN || secrets.GITHUB_TOKEN`.
   - `docker/build-push-action@v6`: `platforms: linux/amd64,linux/arm64`, `build-args` für Kanal, Nummer und Datum, das Geheimnis
     `nuget_auth_token` (für die Pakete von GitHub Packages), Cache `type=gha`, `push` nur bei einem Push.
2. **Tags des Images** (`ghcr.io/real-ttx/matbiz`): von `next` nur `:<version>` und `:next`; von `dev` `:<version>` und `:nightly`; von
   `main` `:<version>`, `:latest` und `:release`; Pull Requests bauen, ohne zu schieben. `next` darf `:nightly` und `:latest` nicht
   anfassen (siehe Hinweise).
3. **`.github/workflows/domain.yml`** nach MatDo, für eine Liste von Paketen in fester Reihenfolge (`MatBiz.Domain`, dann
   `MatBiz.Contracts`; die Liste steht als eine Variable oben im Workflow, damit V-07 sein Paket anhängen kann). Auslöser: Push und Pull
   Request auf `next`, `dev`, `main` mit Pfadfilter `src/MatBiz.Domain/**`, `src/MatBiz.Contracts/**`, `tests/MatBiz.Domain.Tests/**`,
   `Directory.Build.props`, `global.json`, der Workflow selbst; `workflow_dispatch`. Rechte `contents: write` (Tag), `packages: write`.
   Checkout mit `fetch-depth: 0`. Je Paket:
   - `dotnet test tests/MatBiz.Domain.Tests -c Release` (einmal), `dotnet pack src/<Paket>/<Paket>.csproj -c Release -o out`.
   - Version aus `-getProperty:Version`; Tag `<Paket>/v<version>`. Gibt es das Tag und hat sich der Ordner seitdem geändert
     (`git diff --quiet <tag> HEAD -- src/<Paket>`; bei `MatBiz.Contracts` zusätzlich `src/MatBiz.Domain/MatBiz.Domain.csproj`, weil die
     Version von Domain in seiner Abhängigkeit steht), bricht der Lauf mit dem Satz „raise `<Version>` in `<Paket>.csproj`" ab.
   - Gibt es das Tag noch nicht und ist es kein Pull Request: `dotnet nuget push out/<Paket>.<version>.nupkg --source
     https://nuget.pkg.github.com/Real-TTX/index.json --api-key ${{ secrets.GITHUB_TOKEN }} --skip-duplicate`, dann Tag setzen und
     schieben. Die `.nupkg` zusätzlich als Artefakt des Laufs.
4. **Paketangaben** in `MatBiz.Domain.csproj` und `MatBiz.Contracts.csproj` vervollständigen, soweit F-02 sie offen ließ: `PackageId`,
   `Description`, `RepositoryUrl` `https://github.com/Real-TTX/MatBiz`, `RepositoryType`, `PackageReadmeFile` (je ein kurzes `README.md`
   im Projektordner: was das Paket ist, wer es nimmt, dass der Server es als Projekt bindet), `GenerateDocumentationFile`.
5. **`README.md` des Repos:** zwei Zeilen „Bauen und testen" und der Hinweis, wie ein Rechner die Pakete liest
   (`NUGET_AUTH_TOKEN` mit `read:packages`, z. B. `gh auth refresh -s read:packages`, dann `gh auth token`).
6. **Erster Lauf:** nach dem Zusammenführen `gh workflow run build.yml --ref next` und `gh workflow run domain.yml --ref next` starten,
   falls der Push keinen Lauf ausgelöst hat (siehe Hinweise), und beide Läufe bis zum Ende ansehen.

### Schnittstellen

| | |
|---|---|
| Workflows | `build` (Lösung, Tests, Image), `domain` (NuGet-Pakete) |
| Image | `ghcr.io/real-ttx/matbiz:<version>`, `:next` (später `:nightly`, `:latest`, `:release`) |
| Pakete | `MatBiz.Domain`, `MatBiz.Contracts` auf `https://nuget.pkg.github.com/Real-TTX/index.json` |
| Tags | `MatBiz.Domain/v<version>`, `MatBiz.Contracts/v<version>` |
| Geheimnisse | `GITHUB_TOKEN` (gegeben); optional `GHCR_USER`, `GHCR_TOKEN` |

## Nicht im Umfang

- Der Schritt „Ende zu Ende" (Playwright gegen die gestartete App) im Workflow: F-06 hängt ihn an `build.yml` an.
- `nuget.config` mit der Quelle `matthix`, die Zuordnung für `MatBill.Domain` und das Geheimnis im `Dockerfile`: F-02; die Zuordnung
  für `MatUi`: F-05.
- Paket `MatBiz.Rendering` (PDF): V-07 ergänzt die Liste in `domain.yml`. KoSIT-Prüfung der E-Rechnung in CI: V-08.
- Workflow des Desktop-Clients (`desktop.yml`): D-01. Modul für MatCloud (`module.yml`): X-01.
- Veröffentlichen eines Release auf `main`: braucht ein Ja des Inhabers und ist kein Teil dieses Pakets.

## Fertig, wenn

- [ ] Ein Push auf `next` (oder der von Hand gestartete Lauf) endet grün: Build ohne Warnung, alle Tests gelaufen und keiner wegen
      fehlender Datenbank übersprungen (die Zusammenfassung des Laufs nennt 0 übersprungene `DatabaseFact`).
- [ ] In der Registry liegt `ghcr.io/real-ttx/matbiz:next` mit den Plattformen `linux/amd64` und `linux/arm64`
      (`docker buildx imagetools inspect`), und die Marke `:latest` zeigt unverändert auf das alte Image.
- [ ] Ein Pull Request von einem Branch `wp/…` gegen `next` baut und testet, schiebt aber nichts.
- [ ] `MatBiz.Domain` 0.1.0 und `MatBiz.Contracts` 0.1.0 stehen auf GitHub Packages; die Tags `MatBiz.Domain/v0.1.0` und
      `MatBiz.Contracts/v0.1.0` zeigen auf den Commit des Laufs.
- [ ] Probe auf einem Wegwerf-Branch: eine Änderung in `src/MatBiz.Domain` ohne neue Version lässt `domain` mit der Meldung
      „raise `<Version>`" scheitern; mit neuer Version läuft er durch. Der Branch wird danach gelöscht, nichts davon landet auf `next`.
- [ ] Ein zweiter Lauf von `domain` ohne Änderung meldet „published and unchanged" und schiebt nichts.
- [ ] `MatBiz.Contracts.0.1.0.nupkg` nennt `MatBiz.Domain` 0.1.0 als Abhängigkeit (in der `.nuspec` des Artefakts nachgesehen).
- [ ] Die Workflows enthalten keinen Schlüssel im Klartext und keine Schritte aus Generation 2 (Plugin-Paket).

## Hinweise

- **Handgriff des Inhabers, ohne den der Lauf rot bleibt:** Das Container-Paket `matbiz` gehört noch zum früheren Repo. Der letzte Lauf
  auf `dev` (12.12.2026) scheiterte mit `denied: permission_denied: write_package`. Abhilfe: in den Einstellungen des Pakets unter
  „Manage Actions access" das Repo `MatBiz` mit der Rolle „Write" eintragen, oder die Geheimnisse `GHCR_USER` und `GHCR_TOKEN`
  (Token mit `write:packages`) setzen. Dieser Schreibzugriff auf GHCR ist eine Vorbedingung des Inhabers für M0; bis dahin bekommt das
  Paket `status: blockiert` mit genau diesem Satz.
- **Actions in neuen oder lange stillen Repos:** Ein Push startet manchmal keinen Lauf, obwohl der Workflow als aktiv gilt. Dann unter
  „Settings → Actions → General" einschalten (Inhaber) und den Lauf mit `gh workflow run` von Hand starten; das geht sofort.
- **Warum `next` eigene Marken hat:** `:latest` ist laut Katalog von Mattiverse (`src/MatOS.Core/Catalog/apps/matbiz.yml`, Stand
  `origin/dev`) noch das alte Matbiz vom Juni 2026 auf Port 8080. Der Neubau überschreibt es erst mit einem Release auf `main`.
  **Entscheidung des Inhabers:** Sobald `next` nach `dev` geführt ist, gelten wieder nur `dev` → `:nightly` und `main` → `:latest`;
  der Plan rechnet bis dahin mit `:next`.
- GitHub Packages verlangt auch für öffentliche Pakete ein Token. In CI reicht `GITHUB_TOKEN`; ein Paket, das einem anderen Repo gehört
  (`MatBill.Domain` aus MatBill, MatUi aus MatDesign), muss diesem Repo Lesezugriff geben oder öffentlich sein (im ersten Lauf prüfen).
- **Von F-05:** `MatBiz.Web` nimmt seit F-05 das Paket `MatUi` (0.18.1) aus derselben Quelle `matthix`; jeder `dotnet restore` in CI
  (Build, Tests, Packen) und der Image-Bau (Geheimnis `nuget_auth_token`) brauchen deshalb `NUGET_AUTH_TOKEN`, nicht nur der Domain-Teil.
  F-05 hat an den Workflows nichts geändert.
- Eine veröffentlichte Version ändert sich nie. Wer `MatBiz.Domain` anhebt, hebt `MatBiz.Contracts` im selben Commit mit an.
- Der Server und seine Tests nehmen beide Pakete immer als Projektverweis; nur fremde Repos (MatBizDesktop, später MatCloud) nehmen
  sie als Paket mit fester Version in ihrer `Directory.Build.props`.

## Stand (22.12.2026)

- **Erster Lauf auf `next` (Run 50933527650 / 50933527796):** `domain` grün, `MatBiz.Domain` und `MatBiz.Contracts` 0.1.0 sind
  veröffentlicht (Tags `MatBiz.Domain/v0.1.0`, `MatBiz.Contracts/v0.1.0`). `build`: Restore, Build, Test, Zählung und End to end grün;
  nur „Build and push image" scheitert mit `denied: permission_denied: write_package`. Es fehlt allein noch der GHCR-Schreibzugriff.

- **Offen beim Inhaber (22.12. auf seinen Wunsch ohne Image weiter, daher `fertig`):** Schreibzugriff auf GHCR fehlt: in den Einstellungen des Pakets `matbiz` unter „Manage Actions access" das Repo `MatBiz`
  mit der Rolle „Write" eintragen, oder die Geheimnisse `GHCR_USER` und `GHCR_TOKEN` (Token mit `write:packages`) setzen.
- Workflows, Paketangaben und README sind fertig. Lokal geprüft: beide Workflows als YAML (YamlDotNet) und ihre Skripte mit `bash -n`;
  Build ohne Warnung; die Zählung übersprungener `DatabaseFact` an einer echten `.trx` (ohne Datenbank: 2 gezählt, Lauf scheitert);
  die Versionsprüfung von `domain` mit gestelltem `dotnet` in einem Wegwerf-Klon (neu, „published and unchanged", „raise" bei
  Domain, „raise" bei Contracts, wenn nur Domain angehoben wurde); die `.nuspec` von `MatBiz.Contracts` 0.1.0 nennt `MatBiz.Domain`
  0.1.0.
- Abweichung: Image und Pakete werden nur von `next`, `dev` und `main` geschoben, auch bei `workflow_dispatch` (nie von einem
  `wp/…`-Branch). Die Probe „raise `<Version>`" deshalb als Pull Request eines Wegwerf-Branches gegen `next` fahren: er prüft, schiebt
  aber nichts.
- Ein `[DatabaseFact]`, der in CI mangels Datenbank übersprungen wird, lässt `build` scheitern (Schritt „Count skipped tests", liest
  die `.trx`). Pakete, die eigene Skip-Gründe einführen, zählen in der Zusammenfassung mit, brechen den Lauf aber nicht.
- **Seit 24.12.2026** lädt die CI von `next` das Image als eigenes Paket `ghcr.io/real-ttx/matbiz-next` hoch (`:<version>`, `:next`). Das alte Paket
  `matbiz` braucht weiter den Schreibzugriff des Inhabers, aber erst für `dev` und `main`.
