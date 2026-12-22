---
id: C-03
title: MatCloud: App-IDs `matbiz` und `biz`
phase: C
lane: matcloud
repo: MatCloud
size: S
depends: []
status: fertig
---

# C-03 · MatCloud: App-IDs `matbiz` und `biz`

## Stand (22.12.2026)

- Fertig: MatCloud-Vertrag 1.42.0 mit `biz` und `matbiz`, Pull Request Real-TTX/MatCloud#19, CI grün, am 22.12.2026 mit dem Ja des
  Inhabers nach `dev` zusammengeführt (4b9667f).
- **Noch nicht live:** `main` von MatCloud braucht ein eigenes Ja des Inhabers. Bis dahin nehmen matcloud.info und die zweiten Adressen
  die beiden Ids nicht an; C-04, C-05, D-02 und D-11 prüfen gegen einen MatCloud-Stand von `dev`.
- Beim Zusammenführen von `dev` und `main` bleibt es bei 1.42.0; `main` trägt schon 1.41.0 (`talk`), die Texte beider Nummern bleiben.
- „Apps und Daten" zeigt eine App erst mit Daten im Abgleich: ein Server, der nur Sicherungen ablegt, fehlt dort.

## Ziel

MatCloud kennt MatBiz unter zwei App-IDs: `matbiz` für den Server (Mail und Sicherungen über `MatCloudConnection`, Plattform `server`) und
`biz` für die Geräte des Desktop-Clients. Ohne diese beiden Zeilen im Vertrag weist die Cloud jede Anmeldung von MatBiz ab; alle weiteren
MatCloud-Pakete (C-04, C-05, später X-01) warten darauf. Das Paket ändert nur das Repo `MatCloud`, keinen Code von MatBiz.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 2 (Namen, App-IDs) und 8; `docs/rebuild/research/04-matcloud.md`, Abschnitte 2 und 4.
- Repo `MatCloud`, Stand `origin/dev` (der Arbeitsbaum ist veraltet; für die Arbeit einen eigenen Worktree von `origin/dev` anlegen):
  `CLAUDE.md` (Abschnitte zum Vertrag, zu `AppBrands` und „Versioning, branches, CI"), `docs/CONTRACT.md` (Kopf: wie Versionen vergeben
  werden), `src/MatCloud.Contract/CloudContract.cs` (Klasse `CloudApps`), `src/MatCloud.Contract/MatCloud.Contract.csproj`
  (`MatCloudContractVersion`, heute 1.32.0), `src/MatCloud.Core/Web/AppBrands.cs`, `src/MatCloud/wwwroot/css/app.css` (Akzente je
  `data-app`), `tests/MatCloud.Tests/MatServerAppsTests.cs`, `tests/MatCloud.Tests/DriveUnitTests.cs` (`Every_new_app_has_its_brand`).
- Vorbild ist Vertrag 1.30.0 (`matbill`, `matpaper`): `git -C MatCloud log origin/dev --oneline -- src/MatCloud.Contract/CloudContract.cs`
  zeigt den Commit; sein Umfang ist die Schablone für dieses Paket.
- Repo `MatDesign`, Stand `origin/dev`: `docs/CLOUD.md`, Abschnitt 4 („Mat apps become cloud apps").
- Repo `Matthix.Apps`, Stand `origin/main`: `docs/NAMING.md`, `docs/ICONS.md` (Abschnitte 5 „Größen und Dateien" und 6 „Wer die
  Quelle hat"), `icons/MatBiz.svg`.

## Umfang

1. In `CloudApps` (`src/MatCloud.Contract/CloudContract.cs`) zwei Konstanten mit Kommentar im Stil der Nachbarn ergänzen:
   `public const string Biz = "biz";` (MatBiz für Windows und macOS, die Desktop-Schwester von MatBiz: meldet seine Geräte an, findet
   darüber seinen Server; im allgemeinen Abgleich nur die Liste seiner Verbindungen, nie ein Schlüssel oder Kennwort) und
   `public const string MatBizServer = "matbiz";` (MatBiz als Web-App auf einem Server, verbunden über `MatCloudConnection`: Mail an
   Kunden und Sicherungen seiner Datenbank; nichts im allgemeinen Abgleich; eigene Id, damit sich Sicherungen nie mit denen von `biz`
   mischen).
2. In `CloudApps.All` zwei Zeilen anfügen, `biz` nach `Do`, `matbiz` nach `MatPaperServer` (die Reihenfolge ist die Reihenfolge der Listen
   in der Oberfläche): `new(Biz, "MatBiz", "Warenwirtschaft: Verbindungen zu deinen MatBiz-Servern auf allen Geräten")` und
   `new(MatBizServer, "MatBiz (Server)", "Die MatBiz-Instanz deines Unternehmens: Belege per Mail und Sicherungen")`. Namen und Ids müssen
   eindeutig bleiben (`MatServerAppsTests.Every_id_and_name_is_there_once`).
3. `MatCloudContractVersion` in `src/MatCloud.Contract/MatCloud.Contract.csproj` auf die nächste freie Nummer heben (1.33.0, wenn bis
   dahin nichts anderes gelandet ist; die Regel steht im Kopf von `docs/CONTRACT.md`: die Nummer steigt nur, wer später auf `main` landet,
   nimmt die nächste freie). `CloudContract.ProtocolVersion` bleibt 1, die Änderung ist abwärtskompatibel.
4. `docs/CONTRACT.md`: den Satz der Versionsgeschichte um die neue Nummer mit beiden Ids ergänzen. `CLAUDE.md`: in der Karte
   (`src/MatCloud.Contract`, Liste der bekannten Ids und Vertragsnummer) und in der Aufzählung der Apps im Kopf nachziehen. `README.md`:
   prüfen, ob die Zeile „Mail for every app" oder die Liste der Server-Apps MatBiz nennen soll; nur ergänzen, wo `matbill` genannt ist.
5. Marke in `src/MatCloud.Core/Web/AppBrands.cs`: einen Eintrag für `CloudApps.Biz` mit
   `new(CloudApps.Biz, "MatBiz", "Mat", "matbiz", "/img/apps/matbiz.svg", "/img/apps/matbiz-small.svg", "/img/apps/matbiz-256.png", "/img/apps/matbiz-512.png")`.
   Für `matbiz` (Server) gibt es wie bei `matbill` und `matpaper` keinen eigenen Eintrag; `AppBrands.Of` fällt dort auf MatCloud zurück
   (prüfen: Zeigt die Geräteliste für Server-Ids inzwischen ein Logo, bekommt `MatBizServer` einen zweiten Eintrag mit dem Namen
   „MatBiz" und denselben Bilddateien; die Wortmarke verlangt, dass der Name mit dem Präfix „Mat" beginnt).
6. Logos nach `src/MatCloud/wwwroot/img/apps/`: `matbiz.svg` (Kachel), `matbiz-small.svg` (für 16 bis 32 px), `matbiz-256.png`,
   `matbiz-512.png`. Die Logos in MatCloud sind Kopien aus dem Repo des Produkts (`CLAUDE.md` von MatCloud, „Every app looks like
   itself"). Quelle ist `branding/icon.svg` auf `next` von MatBiz, das F-01 als Kopie von `Matthix.Apps/icons/MatBiz.svg` angelegt hat
   (vier Module im Raster, Farbe `#17b0a7`; daneben `branding/icon-bleed.svg`, randlos). Die PNGs werden daraus gerendert (resvg oder die Headless-Shell
   von Playwright, **nie** Edge oder Chrome), nichts wird von Hand gezeichnet. `tools/render-icons.js` von MatCloud zeichnet nur das
   Logo von MatCloud selbst und ist dafür nicht gedacht. Gibt es keine kleine Fassung, ist `matbiz-small.svg` eine Kopie der Kachel
   (prüfen: bei 16 px lesbar; sonst Vorschlag an das Icon-System, nicht selbst zeichnen).
7. Akzent in `src/MatCloud/wwwroot/css/app.css` bei den anderen `[data-app="…"]`-Zeilen:
   `[data-app="matbiz"] { --mat-app-accent: #17b0a7; --mat-app-on-accent: #0b1020; --mat-app-accent-text: #0a7570; }` mit Kommentar
   „MatBiz teal (dark text on it; white would reach 2.7:1 only)". So hält es MatUi für `matarchive` und `matsmtp` in
   `matui.apps.css`. Die Zeile ist nötig, weil das MatUi-Paket für `matbiz` noch Blau (`#1b6ec2`) mitbringt (das ändert C-09). In
   `app.css` setzt bisher jede App nur `--mat-app-accent`; prüfen, ob die Seiten von MatCloud die beiden anderen Werte von MatUi
   übernehmen (Knopf und Verweis auf einer Seite mit `data-app="matbiz"` ansehen). Der Akzent bleibt in jedem Fall `#17b0a7` mit dunklem
   Text darauf (`#0b1020`) und `#0a7570` für Text in Akzentfarbe; weißer Text auf dem Akzent besteht die Kontrastprüfung nicht. Nimmt
   eine Seite von MatCloud `--mat-app-on-accent` nicht, steht das als Befund im Pull Request, statt eine andere Füllfarbe zu wählen.
8. Tests in `tests/MatCloud.Tests`: `MatServerAppsTests.The_web_apps_have_ids_of_their_own` um
   `[InlineData("matbiz", "MatBiz (Server)")]` und die Zusicherung `Assert.NotEqual(CloudApps.Biz, CloudApps.MatBizServer)` erweitern;
   `DriveUnitTests.Every_new_app_has_its_brand` um `CloudApps.Biz` in der Liste und im Zweig der „Mat"-Namen erweitern (der Test prüft auch,
   dass die Logodatei existiert). Neuer Test `A_device_of_biz_signs_in_and_one_of_matbiz_is_a_server`: Anmeldung mit `app: "biz"` gelingt,
   eine mit `app: "matbiz"` und Plattform `server` erscheint in der Geräteliste als „Server", eine mit `app: "erp"` wird abgewiesen
   (Muster: `tests/MatCloud.Tests/ClipApiTests.cs`, die API der Geräte über HTTP; die Prüfung selbst steht in
   `src/MatCloud.Core/Business/DeviceService.cs`, `CloudApps.IsKnown`).

### Schnittstellen

| | |
|---|---|
| Vertrag | `CloudApps.Biz = "biz"`, `CloudApps.MatBizServer = "matbiz"`; `MatCloudContractVersion` 1.33.0 oder die nächste freie |
| Dienste, die damit offen sind | Anmeldung (`/api/v1/devices/link`, `/devices/login`, `/devices/handoff`), Mail (`/api/v1/mail`), Sicherungen (`/api/v1/backups`), allgemeiner Abgleich (`/api/v1/sync`); kein Code je App in MatCloud |
| Marke | `AppBrands` für `biz`, `data-app="matbiz"`, vier Bilddateien unter `wwwroot/img/apps` |

## Nicht im Umfang

- `AddMatCloudConnection(App = "matbiz")` und die Seite „Verbindungen" in MatBiz: C-04. Mail und Sicherungen über MatCloud: C-05.
- Die Vertragskopie im Desktop-Client (`node tools/contract-copy.js <Ordner von MatBiz.Core>`) und die Anmeldung mit `biz`: D-02 und
  D-10. Der Server braucht keine Vertragskopie, er nutzt `MatCloudConnection` aus MatPlatform.
- MatBiz als Modul in MatCloud (`MatBiz.CloudModule`, `InstalledModules.Install()`, Schema `matbiz`): X-01.
- Eine Freigabe des Drive für `biz` oder `matbiz` (`DriveContract.GuestApps`): nicht vorgesehen; Ablage von Belegen läuft über C-07.
- Akzent und Eintrag in MatDesign (`AppRegistry.cs`, `matui.apps.css`), Matthix.Apps und Mattiverse: C-09.

## Fertig, wenn

- [ ] `CloudApps.IsKnown("biz")` und `CloudApps.IsKnown("matbiz")` sind wahr; `CloudApps.NameOf` liefert „MatBiz" und „MatBiz (Server)".
- [ ] `MatServerAppsTests` (drei Tests, um `matbiz` erweitert) und `DriveUnitTests.Every_new_app_has_its_brand` (um `biz` erweitert) sind grün.
- [ ] Der neue Test `A_device_of_biz_signs_in_and_one_of_matbiz_is_a_server` ist grün.
- [ ] `MatCloudContractVersion` ist höher als auf `origin/main`; `docs/CONTRACT.md` und `CLAUDE.md` nennen die Nummer und beide Ids.
- [ ] `node tools/contract-copy.js <leerer Ordner>` schreibt die Kopie mit der neuen Nummer in `matcloud.version`.
- [ ] Die vier Dateien `matbiz*.{svg,png}` liegen unter `src/MatCloud/wwwroot/img/apps`; unter „Apps und Daten" zeigt MatCloud beide Apps
      mit Namen und Beschreibung, `biz` mit Logo (Bild mit der Headless-Shell, hell und dunkel, 390 px ohne Querscrollen).
- [ ] Text auf dem Akzent von `data-app="matbiz"` erreicht mindestens 4,5:1 (im Kommentar der CSS-Zeile mit Zahl belegt).
- [ ] `dotnet build` ohne Warnung, alle Tests von MatCloud grün (gegen ein eigenes PostgreSQL über `MATCLOUD_TEST_DB`, nicht gegen Docker
      Desktop auf dem Entwicklungsrechner).
- [ ] Der Stand liegt als Branch `wp/C-03-matbiz-app-ids` (abgezweigt von `dev` von MatCloud) mit Pull Request gegen `dev` vor; nichts
      ist nach `main` gegangen. Der Status im Kopf dieser Datei ändert sich in einem eigenen Commit auf `next` von MatBiz.

## Hinweise

- **Entscheidung des Inhabers:** Die Ids `matbiz` und `biz` stehen in README, Entscheidung 9; der Plan rechnet damit. Eine Id lässt
  sich nach der ersten Anmeldung nicht mehr ändern, ohne Geräte und Sicherungen zu verlieren. Außerdem wird der Vertrag mit MatCloud
  ausgeliefert: Zusammenführen nach `dev` und jede Veröffentlichung nach `main` (live auf matcloud.info) brauchen ein Ja des Inhabers.
  Bis dahin bleibt das Paket bei einem Pull Request stehen.
- Nach der Veröffentlichung müssen nur die Apps neu kopieren, die die neuen Ids selbst senden. Bestehende Kopien (1.32.0) bleiben gültig;
  kein anderes Repo wird in diesem Paket angefasst.
- Commits in MatCloud nur unter dem Namen des Inhabers, ohne Zusatzzeilen (`CLAUDE.md` von MatCloud). Textdateien mit den Editor-Werkzeugen
  schreiben, nicht mit `Set-Content` (Umlaute).
- Der Tarif Free hat 1 GB für alle Apps und Sicherungen eines Kontos. Das ändert dieses Paket nicht; C-05 zeigt die Meldung bei 507.
- Die Beschreibung von `biz` verspricht bewusst wenig. Ob der Client mehr als seine Verbindungsliste in den allgemeinen Abgleich legt,
  entscheidet D-02; die Cloud schaut nie in die Daten, eine neue Sammlung braucht keine Änderung am Vertrag.
