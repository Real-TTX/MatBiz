---
id: D-10
title: Auslieferung: Kanäle, MatLauncher, Katalog
phase: D
lane: katalog
repo: MatBizDesktop
size: S
depends: [D-04, D-11]
status: offen
---

# D-10 · Auslieferung: Kanäle, MatLauncher, Katalog

## Ziel

MatBiz für Windows und macOS lässt sich von außen installieren und hält sich selbst aktuell: Die Kanäle `nightly` und `release` liefern
Setup, Pakete und `matbiz-update.json`, MatLauncher bietet die App an, und der Katalog Matthix.Apps kennt die neue Variante. Das Paket
baut nichts Neues am Programm; es prüft den Weg vom Push bis zum aktualisierten Rechner und trägt MatBiz dort ein, wo die Familie nachsieht.

## Vorher lesen

- Im eigenen Repo: `.github/workflows/desktop.yml`, `src/MatBiz.Core/Business/UpdateService.cs` (`ManifestUrl`, `FreshManifestAsync`,
  `PackageFor`), `src/MatBiz.Core/installer.json`, `scripts/package-macos.sh`, `tests/MatBiz.Tests/UpdateChannelTests.cs` (alles aus D-01).
- `docs/rebuild/research/05-desktop-clients.md` (Repo MatBiz), Abschnitte 5 und 7 (Kanäle, fehlende Signatur, Fallen bei macOS-Läufen).
- MatLauncher (`origin/dev`; der lokale Ordner heißt noch `ThixLauncher`, lesen mit `git -C ../ThixLauncher show origin/dev:<Pfad>`):
  `CLAUDE.md` (Abschnitt zum Katalog und „Versioning, branches, CI"), `src/MatLauncher.Core/Business/AppCatalog.cs` (Eintrag `matbill`
  als Vorlage), `src/MatLauncher.Core/Business/WebCatalog.cs`, `docs/catalog.json`, `tests/MatLauncher.Tests/WebCatalogTests.cs`.
- Matthix.Apps (`origin/main`): `docs/UPDATING.md` (Pflicht bei jeder Änderung, Feld `overview`), `docs/NAMING.md` (Abschnitte 3 und 4),
  `catalog/families.json` (Familie `bill` als Vorlage), `data/inventory/ThixBill.json` (Vorlage für eine Desktop-Variante).

## Umfang

1. **Kanal `nightly` prüfen** (Repo MatBizDesktop, Branch `dev`): Ein Push baut, testet und veröffentlicht in das fortlaufende Release
   `nightly-channel` (Vorabversion): `MatBizSetup.exe`, `MatBiz-macOS-arm64.zip/.dmg`, `MatBiz-macOS-x64.zip/.dmg`, zuletzt
   `matbiz-update.json` (Version, `buildNumber`, `sha256`, `packages` für `win-x64`, `osx-arm64`, `osx-x64`, `installer`). Stimmt etwas
   nicht, wird `desktop.yml` hier berichtigt.
2. **Update von Build zu Build:** Build N installieren, Build N+1 veröffentlichen, im Programm unter Einstellungen › Updates suchen und
   installieren; danach zeigt „Über" N+1. Unter Windows auf einem echten Benutzerkonto (siehe Hinweise), unter macOS auf dem Mac mini:
   dmg laden, `MatBiz.app/Contents/MacOS/MatBiz --self-test <Datei>` über SSH, dann das Update über das zip.
3. **Kanal `release`:** Der erste Stand auf `main` erzeugt `release-channel` und das Release `v<version>` (`0.1.<lauf>-<datum>`). Das
   braucht das Ja des Inhabers (siehe Hinweise). Ohne dieses Ja endet das Paket nach den Schritten 1, 2 und 5 bis 7 mit dem Vermerk,
   dass Schritt 3 und 4 warten.
4. **MatLauncher** (Repo `Real-TTX/MatLauncher`, Branch `dev`, eigener Arbeitsbaum ab `origin/dev`):
   - Eintrag in `AppCatalog.cs` nach dem von `matbill`: `Id = "matbiz"`, `ShortName = "biz"`, `Name = "MatBiz"`, Tagline und
     Beschreibung in einem bis drei Sätzen (Client des MatBiz-Servers, kein Betrieb ohne Server), `Repository = "Real-TTX/MatBizDesktop"`,
     `Feed = FeedKind.ChannelManifest`, `ManifestFileName = "matbiz-update.json"`, `WindowsExecutable = "MatBiz.exe"`,
     `WindowsUninstallKey = "MatBiz"`, `WindowsQuietInstallArguments = "--update"`, `MacBundleName = "MatBiz.app"`,
     `MacBundleId = "info.schmoldt.matbiz.desktop"`, `Screenshots` mit den hellen Bildern aus `docs/images` (die dunklen findet der
     Launcher über `-dark`), `CloudApp = CloudApps.Biz` (der Client meldet sich seit D-11 an MatCloud an; MatLauncher legt dann die
     stille Übergabe ab).
   - Vorher die Kopie des MatCloud-Vertrags in MatLauncher auf die Version aus C-03 heben (mit `tools/contract-copy.js` von MatCloud,
     wie D-11 Schritt 1; nie von Hand), damit `CloudApps.Biz` dort bekannt ist; der Test der Vertragskopie des Launchers bleibt grün.
   - Logo `src/MatLauncher/Assets/apps/matbiz.png` aus dem Symbol des Programms (gerendert mit `tools/render-icons.js`, nie von Hand).
   - `docs/catalog.json` neu schreiben: `MATLAUNCHER_WRITE_CATALOG=1` und den Test
     `WebCatalogTests.The_catalog_file_of_the_website_is_up_to_date` laufen lassen; danach ohne die Variable alle Tests.
   - `CLAUDE.md` und `README.md` des Launchers nennen die neue App. Auf `main` des Launchers kommt es erst mit dessen nächstem Release.
5. **Matthix.Apps** (Branch `main`): neue Datei `data/inventory/MatBizDesktop.json` nach `ThixBill.json` (Anzeigename „MatBiz", Art
   `desktop-app`, Akzent `#17b0a7`, Symbol, Anmeldung „Anmelden im Browser" am Server, Verbindungen: Server über `/api/apps/v1`) mit dem
   Feld `overview` (`checkedAt`, `role: desktop`, `mainVariant: false`, `platforms`, `launcher` mit `id: matbiz` und den Kanälen,
   `backends` mit `kind: server`, `sharedCode`: `MatBiz.Domain` und `MatBiz.Contracts` als `paket`, MatDesktop als `kopie`, `scope`,
   `unverified`). In `catalog/families.json` die Familie `biz` (`name` MatBiz, `line` mat) mit den Varianten Web (`repo` MatBiz) und
   Desktop (`repo` MatBizDesktop, `about` „MatBiz Desktop", `launcherId` matbiz, `bundleId` info.schmoldt.matbiz.desktop); gibt es die
   Familie schon (C-09), nur die Variante ergänzen. Dann `node tools/build.mjs`, committen und pushen.
6. **Verweise:** `README.md` von MatBizDesktop bekommt die Abschnitte „Installieren" (Setup, dmg, MatLauncher), „Kanäle" und den
   Verweis auf das Haupt-Repo; das README des Repos MatBiz (Branch `next`) nennt unter „Varianten" MatBizDesktop (NAMING.md Abschnitt 4).
7. **Bilder:** `--snapshot docs/images` frisch laufen lassen und committen; das README zeigt „Heute" und „Verbindungen" hell und dunkel.
   Jedes spätere Paket, das ein Bild für den Launcher liefert, ergänzt dort eine Zeile in `Screenshots`.

### Schnittstellen

| | |
|---|---|
| Kanäle | `https://github.com/Real-TTX/MatBizDesktop/releases/download/nightly-channel/…` und `…/release-channel/…` |
| Manifest | `matbiz-update.json`: `version`, `channel`, `buildNumber`, `setup`, `sha256`, `publishedAt`, `installer`, `packages` |
| Kennungen | Launcher-Id `matbiz`, Kurzname `biz`, Bundle `info.schmoldt.matbiz.desktop`, Exe `MatBiz.exe`, Setup `MatBizSetup.exe` |

## Nicht im Umfang

- Das Gerüst selbst (Workflow, Setup, Updater): D-01. Katalog-Einträge der Web-App, Mattiverse und MatDesign: C-09.
- MatCloud-App-ID `biz`: C-03. Anmeldung des Clients an MatCloud samt Einlösen der stillen Übergabe aus MatLauncher: D-11 (Abhängigkeit
  dieses Pakets); hier nur `CloudApp` im Eintrag des Launchers und dessen Vertragskopie.
- Signatur mit Entwicklerzertifikat und Notarisierung: nicht geplant; siehe Hinweise.
- Store-Regeln auf thixapps.de (wer die App sieht): Sache des Inhabers, nicht dieses Pakets.

## Fertig, wenn

- [ ] `nightly-channel` in MatBizDesktop enthält fünf Pakete und ein `matbiz-update.json`, dessen Prüfsummen zu den Dateien passen
      (nachgerechnet mit `sha256sum`).
- [ ] Update N → N+1 ist unter Windows und macOS durchgeführt und im Paket unter „Hinweise" mit beiden Versionsnummern vermerkt; die
      Meldung „Prüfsumme stimmt nicht" tritt nicht auf.
- [ ] `UpdateChannelTests` und `PlatformTests.Updates_only_come_from_the_own_channel_and_a_higher_build` sind grün.
- [ ] MatLauncher: `WebCatalogTests` (alle vier), `PersonalCatalogValidationTests` und der Build sind grün; `docs/catalog.json` enthält
      `"id": "matbiz"` mit Manifest, Symbol und Bildern.
- [ ] Matthix.Apps: `node tools/build.mjs` läuft ohne Fehler, README und `OVERVIEW.md` zeigen MatBiz mit den Plattformen Web und Desktop.
- [ ] In keinem Text außerhalb von „Über" steht „MatBiz Desktop" (Launcher, Katalog, README-Überschrift nennen „MatBiz").
- [ ] Das README von MatBizDesktop erklärt die Rückfragen von SmartScreen und Gatekeeper mit je einem Satz.
- [ ] Commits in allen drei Repos unter dem Namen des Inhabers, ohne Zusatzzeilen.

## Hinweise

- **Entscheidung des Inhabers:** Ein Push nach `main` und damit das erste Release braucht sein Ja; ebenso, ob das Repo öffentlich ist.
  MatLauncher lädt ohne Token: Aus einem privaten Repo antworten Manifest, Pakete und Bilder mit 404 (so heute bei MatDesk). Der Plan
  rechnet mit einem öffentlichen Repo und einem Release auf `main`, sobald D-04 steht.
- Die Programme sind nicht signiert (Windows) bzw. nur ad hoc signiert (macOS). Beim ersten Start fragt SmartScreen („Weitere
  Informationen", „Trotzdem ausführen") und Gatekeeper (Rechtsklick, „Öffnen"). MatLauncher prüft jedes Paket über SHA-256.
- Fortlaufender Kanal und gemerktes Manifest ergeben „Prüfsumme stimmt nicht", wenn inzwischen ein neuer Build hochgeladen wurde;
  `FreshManifestAsync` liest deshalb vor dem Laden neu. Der Workflow lädt die Pakete vor dem Manifest hoch; diese Reihenfolge bleibt.
- Findet der macOS-Lauf keinen Runner, fehlt dem Kanal das dmg: neu auslösen mit `gh workflow run desktop.yml --ref dev`, nicht mit
  `gh run rerun` (bleibt in der Warteschlange hängen).
- Installieren für den Benutzer geht aus der Shell des Agenten nicht direkt (virtualisiert): nur über eine geplante Aufgabe, geprüft
  per WMI. Auf dem Mac mini funktioniert `screencapture` über SSH nicht; `--self-test` und `--snapshot` sind der Beweis.
- In Matthix.Apps liegen fremde, nicht eingecheckte Änderungen unter `proposals/icon-system` und `tools/icon-system`: nur die eigenen
  Dateien committen. Neue Repo-Namen nie aus alten wiederverwenden.
