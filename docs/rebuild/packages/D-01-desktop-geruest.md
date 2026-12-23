---
id: D-01
title: Repo und Gerüst für Windows und macOS
phase: D
lane: desktop
repo: MatBizDesktop
size: L
depends: [F-03]
status: fertig
---

# D-01 · Repo und Gerüst für Windows und macOS

## Stand (22.12.2026)

- Fertig: Repo `Real-TTX/MatBizDesktop` (seit 23.12.2026 öffentlich), Stand auf `dev` (5a78059). Lauf 51172139040 von `desktop.yml` ist auf Windows und macOS
  grün; der Kanal `nightly-channel` hat Setup, zwei zip, zwei dmg und `matbiz-update.json`.
- Unabhängige Prüfung: 9 Befunde, alle behoben und gegengeprüft.
- Nicht ausprobiert: ein Start auf einem echten Mac, ein echtes Update aus dem Kanal, Abmelden und Neustart mit offenem Fenster.
- Wird das Repo je öffentlich, muss vorher die Freigabe für Forks gesetzt werden (`all_external_contributors`), denn der Runner ist der
  Mac mini. Bei einem privaten Repo lässt GitHub die Einstellung nicht zu.

## Ziel

Das neue Repo `MatBizDesktop` enthält ein Programm, das unter Windows und macOS startet, sich selbst installiert und aktualisiert, sich
selbst prüft und seine Fenster als Bilder zeichnen kann. Es zeigt noch keine Daten: ein leeres Fenster mit Titelleiste, „Einstellungen"
und „Über". Alles Fachliche (D-02 bis D-09) baut auf diesem Gerüst auf, das aus MatBillDesktop stammt und nicht neu erfunden wird.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md` (Repo MatBiz), Abschnitte 2, 3 und 7; `docs/rebuild/research/05-desktop-clients.md`, Abschnitte 1, 5, 7.
- Vorlage MatBillDesktop, Stand `origin/dev` 99c9638. Der Ordner `Development/ThixBill` ist veraltet, deshalb nur lesend über git:
  `git -C ../ThixBill show origin/dev:<Pfad>`. Zuerst `CLAUDE.md`, `Directory.Build.props`, `nuget.config`, `global.json`,
  `.github/workflows/desktop.yml`, `scripts/package-macos.sh`, `src/MatBill/MatBill.csproj`, `src/MatBill.Core/MatBill.Core.csproj`.
- MatDesign (`origin/dev`, 631576c): `docs/DESKTOP.md` (Abschnitte 1a, 2 DESK, 3 TRAY, 4 SETUP), `docs/DOMAIN-PACKAGES.md` (Abschnitt 2,
  „Consumers"), `tools/matdesktop-copy.js` (der Kopf der Datei erklärt den Aufruf).
- Matthix.Apps (`origin/main`): `docs/NAMING.md` (Abschnitte 3 bis 5), `docs/ICONS.md` (Abschnitte 5 und 6). Paket F-03 (Version von
  `MatBiz.Domain` und `MatBiz.Contracts` auf GitHub Packages; der Plan rechnet mit 0.1.0).

## Umfang

**Sitzung 1: Repo, Lösung, leeres Fenster.**

1. Der Inhaber legt `Real-TTX/MatBizDesktop` an (siehe Hinweise). Lokal liegt es in `Development/MatBizDesktop`, Branches `main` und
   `dev`; gearbeitet wird auf `wp/D-01-geruest` ab `dev`.
2. Aus der Vorlage übernehmen und umbenennen (`MatBill` → `MatBiz`): `.editorconfig`, `.gitattributes`, `.gitignore`, `global.json`
   (SDK 10.0.100), `nuget.config`, `Directory.Build.props`, `MatBiz.slnx`. In `Directory.Build.props`: `MatBizMajor` 0, `MatBizMinor` 1,
   `Product` MatBiz, die Metadaten `MatBizChannel`, `MatBizBuildNumber`, `MatBizRepository` (`Real-TTX/MatBizDesktop`) und statt
   `MatBillDomainVersion` die zwei Eigenschaften `MatBizDomainVersion` und `MatBizContractsVersion`. In `nuget.config` bekommt die Quelle
   `matthix` die Muster `MatBiz.*` und `MatBill.Domain` (`MatBiz.Domain` hängt laut Paket V-04 an `MatBill.Domain` 1.0.0; ohne das
   Muster scheitert die Wiederherstellung, sobald diese Abhängigkeit besteht).
3. Projekt `src/MatBiz.Core` (ohne Oberfläche, `TargetFramework` `$(DesktopTargetFramework)`) mit `PackageReference` auf `MatBiz.Domain`,
   `MatBiz.Contracts`, `Microsoft.Data.Sqlite` und `System.Security.Cryptography.ProtectedData`. Aus `src/MatBill.Core` übernehmen:
   - `Infrastructure/`: `AppInfo` (`ProductName` „MatBiz", `AboutName` „MatBiz Desktop"), `AppPaths` (`MATBIZ_DATA_DIR`, Ordner `MatBiz`,
     `matbiz.db`), `AppClock`, `Log`, `ProblemReports`, `SettingsStore`, `TokenStore` (Schlüsselbund-Dienst
     `info.schmoldt.matbiz.desktop.server`; die Zweige für alte ThixBill-Namen entfallen).
   - `Business/`: `SettingsService`, `UpdateService`, `InstallService`, `InstallerOptions`, `MacAppBundle`, `AutostartService`,
     `AccessPolicy` (nur die Richtlinie „Updates aus"), `Database` (schließt nur noch die Ablage dieses Computers).
   - `Models/`: `AppSettings`, `BusinessException`, `InstallerConfig`. `Platform/`: `FileSystemActions`, `StorageException`,
     `WindowActivation`, `Windows/EnvironmentChange`, `Windows/ShellLink`, `Mac/ObjC`, `Mac/MacTrash`. Dazu `installer.json` als
     eingebettete Ressource (Verknüpfung an, Autostart aus, Updates an, Tray aus).
   - Nicht übernehmen: `Files/`, `Sources/`, `Documents/`, `MatCloud/`, `Platform/NetworkShares.cs`, alle Bibliotheks-, Beleg- und
     Cloud-Dienste. QuestPDF, ZUGFeRD-csharp und PdfPig braucht der Client nicht: PDF und E-Rechnung macht der Server.
4. Projekt `src/MatBiz` (Avalonia 11.3.22, `AssemblyName` `MatBiz`, Einstellungen wie in `MatBill.csproj`: einzelne Datei unter Windows,
   `TrimMode` partial, ReadyToRun, `AvaloniaUseCompiledBindingsByDefault` false). MatDesktop kopieren:
   `node <MatDesign>/tools/matdesktop-copy.js src/MatBiz` aus einem Arbeitsbaum von `origin/dev` (ab 0.5.3); die Kopie wird nie hier geändert.
5. Aus `src/MatBill` übernehmen: `Program.cs`, `App.axaml(.cs)` (`MatTheme.Install(this, new MatThemeOptions("#17b0a7") { Icon = … })`,
   `MatAppMenu.Install` mit „Über MatBiz", „Einstellungen …", „MatBiz beenden", `MatSingleInstance`), `MainWindow.axaml(.cs)`
   (`UseOwnTitleBar()`, Fenster 1320 × 860, mindestens 960 × 600), `app.manifest`, `Ui.cs`, `UiWatchdog.cs`, `TrayBehavior.cs`,
   `Tray/TrayIcon.cs`, `Pages/AboutPage.axaml(.cs)`, `Pages/SettingsPage.axaml(.cs)` mit den Reitern Allgemein, Updates, Erweitert,
   `Dialogs/ConfirmDialog.cs`, `Dialogs/ProblemReportDialog.cs` und von `Controls/` nur, was diese Seiten brauchen: `PageFrame`, `InfoBar`,
   `ActionBar`, `FormFields`, `FormErrors`, `IconLabel`, `Spinner`. Enthält die MatDesktop-Kopie den Baustein schon (U-05 fertig:
   `MatPage`, `MatInfoBar`, `MatActionBar`, `MatFormFields`, `MatIconLabel`), kommt er von dort und die Datei der Vorlage entfällt.
6. Das Fenster zeigt: Titelleiste mit Logo und Wortmarke („Mat" in Textfarbe, „Biz" im Akzent), eine Seitenleiste mit „Einstellungen"
   und dem Fuß „Version 0.1.0 · nightly" (öffnet „Über"), dazu eine Startseite mit einem Satz („Noch kein Server verbunden."). Den Knopf
   „Server verbinden" bringt D-02, die Navigation aus Modulen D-04.

**Sitzung 2: Setup, Updates, Selbsttest, Bilder.**

7. `Setup/MatBizSetup.cs` nach `Setup/MatBillSetup.cs`: Die Exe ist ihr eigenes Setup (je Benutzer unter `%LocalAppData%\Programs`,
   `--update`, `--uninstall`, Optionen aus `installer.json`). `LegacyInstallation.cs` entfällt, MatBiz hat keinen Vorgänger.
8. `UpdateService` mit `ManifestFileName = "matbiz-update.json"` und `FreshManifestAsync`, `UpdateCoordinator.cs`, Reiter „Updates".
9. `SelfTest.cs` (`--self-test <Bericht>`): Einstellungen (JSON), Update-Manifest (JSON), SQLite öffnen, ein DTO aus `MatBiz.Contracts`
   hin und zurück (beweist, dass das Paket das Trimmen übersteht), Installationsoptionen, Schlüsselablage, Verknüpfung (COM), jedes Fenster.
10. `Snapshot.cs` (`--snapshot docs/images`): Uhr fest auf 14.12.2026 09:47, Version 0.1.0, Rechner „ANNA-PC"; Bilder `main-start`,
    `settings-general`, `settings-updates`, `settings-advanced`, `about`, die Schritte des Setups, je hell und dunkel.
11. Tests: `tests/MatBiz.Tests` mit `PlatformTests` und `UpdateChannelTests` aus der Vorlage; `tests/MatBiz.UiTests` mit `TestData.cs`
    (`TestApp` samt `SetSynchronizationContext(null)` und `LateErrors`), `TitleBarTests` und aus `WindowTests` die Fälle: erster Start,
    `Every_page_opens_in_light_and_dark`, `The_version_at_the_foot_of_the_menu_opens_about`, `No_window_writes_a_colour_of_its_own`,
    die Tray-Option aus und wieder an, `The_setup_assistant_asks_what_installer_json_offers_with_its_defaults`.

**Sitzung 3: Symbol, Pakete, CI.**

12. Symbol: Quelle ist nach ICONS.md `branding/icon.svg` im Haupt-Repo MatBiz; F-01 legt es auf `next` ab (aus Matthix.Apps,
    `icons/MatBiz.svg`). `tools/logo.js`,
    `tools/render-icons.js`, `tools/package.json` übernehmen; sie rendern nach `branding/png` und `src/MatBiz/Assets` (`matbiz.ico`,
    `logo-256.png`, `logo-64.png`, `tray-windows.ico`, `tray-macos.png`). Der Client zeichnet kein eigenes Symbol.
13. `scripts/package-macos.sh`: `MatBiz.app` (`info.schmoldt.matbiz.desktop`, macOS ab 13.0, Signatur ad hoc), dazu zip und dmg je Architektur.
14. `.github/workflows/desktop.yml` nach der Vorlage: Jobs `version` (ubuntu-latest), `windows` (windows-latest), `macos` (macos-15-intel,
    baut osx-arm64 und osx-x64), `publish`; `packages: read`, `NUGET_AUTH_TOKEN`, `timeout-minutes: 25` an den Tests und 8 am Selbsttest,
    `--blame-hang-timeout 10m`. Das Manifest heißt `matbiz-update.json`; die Zeilen zu `thixbill-update.json` entfallen.
15. `CLAUDE.md` (englisch, Aufbau wie in der Vorlage: was es ist, bauen und testen, Karte, Regeln) und `README.md` (deutsch, mit Verweis
    zurück auf das Haupt-Repo MatBiz, NAMING.md Abschnitt 4).

### Schnittstellen

| | |
|---|---|
| Aufrufe | `MatBiz.exe`, `--self-test <Datei>`, `--snapshot <Ordner>`, `--update`, `--uninstall`, `--minimize-to-tray=yes\|no` |
| Datenordner | `%LOCALAPPDATA%\MatBiz`, `~/Library/Application Support/MatBiz`; `MATBIZ_DATA_DIR` für eine zweite Instanz |
| Pakete | `MatBizSetup.exe`, `MatBiz-macOS-arm64.zip/.dmg`, `MatBiz-macOS-x64.zip/.dmg`, `matbiz-update.json` |
| Versionen | `main` → `<major>.<minor>.<lauf>-<datum>`, `dev` → `nightly-<lauf>-<datum>`, sonst `local-<datum>` |

## Nicht im Umfang

- Verbindung zum Server, Anmeldung, `FakeMatBiz`, die Seite „Verbindungen": D-02. Cache und Abgleich: D-03.
- Seitenleiste aus Modulen, „Heute", Suche: D-04. Listen-Bausteine (`DataTable`, `ListToolbar`, `Pager`, `EntryList`): D-05.
- Erstes Release auf `main`, Prüfung des Update-Wegs auf einem echten Rechner, MatLauncher, Katalog Matthix.Apps: D-10.
- Bausteine nach MatDesktop heben: U-05 bis U-07 (Repo MatDesign). Veröffentlichen der NuGet-Pakete: F-03 (Repo MatBiz). Kopie des
  MatCloud-Vertrags und Anmeldung des Clients an MatCloud: D-11 (siehe Hinweise).

## Fertig, wenn

- [ ] `dotnet build MatBiz.slnx` läuft unter Windows ohne Warnung und ohne Fehler; die Lösung enthält vier Projekte.
- [ ] `dotnet test MatBiz.slnx` ist grün, darunter die übernommenen `PlatformTests` (etwa
      `The_embedded_installer_json_is_what_the_manifest_publishes`) und beide `UpdateChannelTests`.
- [ ] Neuer Test `The_matdesktop_copy_is_unchanged`: jede Datei unter `src/MatBiz/MatDesktop` hat die Prüfsumme aus `matdesktop.version`.
- [ ] Neuer UI-Test `The_window_says_MatBiz_and_Desktop_only_under_About`: Titel, Wortmarke und Menü sagen „MatBiz"; „Über" zeigt
      „MatBiz Desktop 0.1.0 · Windows" (bzw. macOS) und „für Windows und macOS".
- [ ] `No_window_writes_a_colour_of_its_own` ist übernommen und grün; der Akzent `#17b0a7` steht nur im Aufruf von `MatTheme.Install`.
- [ ] `dotnet publish src/MatBiz -c Release -r win-x64` und danach `MatBiz.exe --self-test` enden mit 0.
- [ ] `--snapshot docs/images` schreibt alle Bilder hell und dunkel; sie liegen im Repo.
- [ ] Ein Lauf von `desktop.yml` auf `dev` ist auf beiden Systemen grün: Setup, zwei zip, zwei dmg, gültiges `matbiz-update.json`.
- [ ] In `src`, `tests`, `scripts` und `.github` kommt weder „MatBill" noch „ThixBill" noch „Bibliothek" vor.
- [ ] `CLAUDE.md` und `README.md` beschreiben den Stand; Oberfläche deutsch, Code und Kommentare englisch.

## Hinweise

- **Entscheidung des Inhabers:** Das Repo `Real-TTX/MatBizDesktop` legt der Inhaber an und schaltet dort Actions ein (ein Push baut sonst
  nicht; `gh workflow run desktop.yml --ref dev` geht sofort). Der Plan rechnet mit einem neuen, nie benutzten Repo-Namen.
- Das `GITHUB_TOKEN` eines anderen Repos liest ein Paket nur, wenn es öffentlich ist oder dem Repo Zugriff gibt (prüfen: Sichtbarkeit nach
  F-03; sonst trägt der Inhaber `MatBizDesktop` am Paket ein). Lokal braucht `NUGET_AUTH_TOKEN` ein Token mit `read:packages`.
- Der Zustand dieses Pakets (`status` im Kopf dieser Datei) wird im Repo MatBiz auf `next` gepflegt, als eigener Commit; der Code
  liegt in MatBizDesktop auf einem Branch ab dessen `dev`.
- macOS-Läufe finden manchmal keinen Runner: neu auslösen mit `gh workflow run`, nicht mit `gh run rerun`. Signiert wird nicht
  (Windows) bzw. nur ad hoc (macOS); Gatekeeper und SmartScreen fragen beim ersten Start nach.
- Nichts aus dieser Sitzung heraus für den Benutzer installieren (die Shell des Agenten ist virtualisiert); geprüft wird über Tests,
  `--self-test` und CI. Symbole nie mit Edge oder Chrome rendern (`render-icons.js` nimmt die Headless-Shell von Playwright).
- ARCHITECTURE Abschnitt 8, Stufe 2 (Anmeldung des Clients an MatCloud mit der App-ID `biz`, stille Übergabe aus MatLauncher) baut
  D-11; die Vertragskopie (`contract-copy.js`) legt D-11 an, nicht dieses Paket.
