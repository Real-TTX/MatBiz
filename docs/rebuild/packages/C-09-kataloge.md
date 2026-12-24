---
id: C-09
title: Kataloge: Matthix.Apps, Mattiverse, MatDesign
phase: C
lane: katalog
repo: Matthix.Apps
size: S
depends: [F-05]
status: fertig
---

# C-09 · Kataloge: Matthix.Apps, Mattiverse, MatDesign

## Ziel

Die drei Stellen, an denen die Familie ihre Apps führt, beschreiben das neue MatBiz und nicht mehr Generation 2: der App-Katalog
Matthix.Apps (Inventar und Familie), der Store-Eintrag in Mattiverse und die Registry von MatDesign samt der Farbe in MatUi. Danach
stimmen Akzent (`#17b0a7`), Port (2501), Plattform-Vertrag (MatPlatform 2.7.0), MatUi als Paket und die Anbindungen überall überein.
Das Paket ändert drei fremde Repos und keinen Code von MatBiz.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 2 und 8; `docs/rebuild/README.md`, Entscheidung 9;
  `docs/rebuild/research/08-nachbar-apps.md`, Abschnitt 4; `docs/rebuild/research/03-mat-plattform-und-matui.md`, Abschnitt 2.
- Der Stand von MatBiz auf `next` nach F-05: `GET /api` (was die App über sich sagt), `_Layout` (`data-app`, `data-look`),
  `Directory.Build.props` (`MatUiVersion`), `MatPlatform/matplatform.version`. Die Kataloge beschreiben, was dort gebaut **ist**.
- Repo `Matthix.Apps`, Stand `origin/main`: `docs/UPDATING.md` (Pflicht bei jeder Änderung, Feld `overview`), `docs/NAMING.md`,
  `docs/CONNECTIONS.md`, `docs/ICONS.md`, `data/inventory/MatBiz.json` (heutiger Stand: Generation 2), `data/inventory/MatBill.json`
  (Muster für eine Web-App mit MatCloud), `catalog/families.json` (Muster: Familie `bill`), `tools/build.mjs`.
- Repo `Mattiverse`, Stand `origin/dev`: `CLAUDE.md`, `docs/CATALOG.md` (Format, „App states", „The platform contract and what an app
  uses"), `src/MatOS.Core/Catalog/apps/matbiz.yml`, `src/MatOS.Web/wwwroot/img/apps/matbiz.svg`,
  `src/MatOS.Web/wwwroot/img/store/matbiz/`, `tests/MatOS.Tests/CatalogTests.cs`.
- Repo `MatDesign`, Stand `origin/dev` (Arbeitsbaum veraltet, eigenen Worktree von `origin/dev` anlegen): `CLAUDE.md`,
  `docs/VERSIONING.md`, `src/MatDesign.Core/AppRegistry.cs` (Zeile `matbiz`; Muster für helle Akzente: `matarchive`, `matsmtp`),
  `src/MatUi/wwwroot/css/matui.apps.css`, `tests/MatDesign.Tests/RegistryTests.cs`, `CHANGELOG.md`, `docs/APPS.md` (Zeile MatBiz unter
  „Apps on the platform"), `tools/audit.js` (Eintrag `matbiz`), `tools/bump.js`.

## Umfang

**Matthix.Apps** (direkt auf `main`, wie `docs/UPDATING.md` es verlangt)

1. `data/inventory/MatBiz.json` auf den Stand von `next` bringen. Mindestens: `tagline` (ERP aus Modulen, Server mit Weboberfläche,
   Client für Windows und macOS), `accent` `#17b0a7` und `otherColors` (Schrift auf dem Akzent `#0b1020`, Links `#0a7570`, Look `airy`,
   `data-density="compact"`, MatUi als Paket mit der Version aus `MatUiVersion`), `iconFiles` (Pfade im neuen Baum; Quelle ist
   `branding/icon.svg`, die Kopie von `icons/MatBiz.svg`, die F-01 nach `next` gelegt hat), `login`
   (nur was gebaut ist; Anmeldung mit E-Mail nach `docs/LOGIN.md`), `connections` und `connectionTerms` (Plugins, Mandanten und die
   JSON-Konfiguration entfallen; die festen Wörter „Verbindungen", „Server", „MatCloud", „NAS", „Trennen"), `branch` (`next` mit Commit),
   `version`, `tech`, `pwa`, `counterparts`, `notes` (Generation 2 liegt auf dem Branch `gen2`, Tag `gen2-final`).
2. Feld `overview` neu: `checkedAt` (`origin/next <commit>`), `role` `web`, `mainVariant` `true`, `platforms`, `matCloud`
   (`appId` `matbiz`, sobald C-04 fertig ist, sonst `null` mit dem Satz „geplant: matbiz"; `module` `keins`), `matOS` (`store` `matbiz`,
   `state`, `image`, `platformContract` mit MatPlatform 2.7.0), `launcher` (keiner: Web-App), `backends`, `sharedCode` (MatUi als
   `paket`, MatPlatform als `kopie` 2.7.0, `MatBill.Domain` als `paket`, sobald V-04 es einbindet), `scope`, `unverified`.
3. `catalog/families.json`: neue Familie `{ "id": "biz", "name": "MatBiz", "line": "mat", "variants": [ { "platform": "web", "repo":
   "MatBiz", "target": "MatBiz", "about": "MatBiz" } ] }`. Die Variante `desktop` trägt D-10 ein, sobald es das Repo gibt.
4. `node tools/build.mjs`; die erzeugten Dateien (`README.md`, `OVERVIEW.md`, `catalog/apps.json`, prüfen: genaue Liste aus dem Lauf)
   zusammen mit Inventar und Familie in einem Commit, dann Push.

**Mattiverse** (Branch `wp/C-09-matbiz-katalog` von `dev`, Pull Request gegen `dev`)

5. `src/MatOS.Core/Catalog/apps/matbiz.yml`: `tagline` und `description` ohne Plugins und ohne Module, die es nicht gibt; `consumes`
   so, wie `GET /api` des Stands es nennt (heute `identity.oidc`; `mail.smtp` und `ai.openai` kommen mit C-01 von selbst aus
   `/api` und brauchen keinen Eintrag; `cloud.account` nutzt MatBiz nicht, siehe C-04); `ui` (Port 2501, `signIn` prüfen gegen K-03);
   Variablen und Umgebung des Dienstes `web` gegen die Compose-Datei aus F-02 abgleichen (prüfen: `MATBIZ__Database__Host`, `MATBIZ__Database__Password`, Volume `/data`);
   `notes` („erste Firma" statt „tenant", Sicherung über „Verbindungen"). `state` bleibt `preview` mit `stateNote`, bis ein Image von
   `next` veröffentlicht ist (siehe Hinweise); der Kommentar zum alten Image wird aktualisiert.
6. Logo `src/MatOS.Web/wwwroot/img/apps/matbiz.svg` mit `Matthix.Apps/icons/MatBiz.svg` vergleichen und bei Abweichung ersetzen. Die
   drei Bilder unter `img/store/matbiz/` zeigen Generation 2: aus dem Eintrag nehmen, bis V-12 echte Bilder liefert (prüfen: ob
   `CatalogTests` Bilder verlangt; die Mockups sind keine Screenshots und kommen nicht in den Store).

**MatDesign** (Branch `wp/C-09-matbiz-registry` von `dev`, Pull Request gegen `dev`)

7. `src/MatDesign.Core/AppRegistry.cs`, Zeile `matbiz`: Name `MatBiz`, Akzent `#17b0a7`, `FoundAccent: "#17b0a7"`,
   `OnAccent: "#0b1020"`, `AccentText: "#0a7570"`, `Port: 2501`, Repo `MatBiz`, `CssPrefix` und `TokenScheme` wie bei den Apps auf MatUi
   (`"mat-"`, `"--mat-*"`), Glyphe prüfen (heute `briefcase`; muss im Sprite sein), `Notes` mit einem Satz zum Neubau und zur dunklen
   Schrift auf dem hellen Akzent.
8. `src/MatUi/wwwroot/css/matui.apps.css`:
   `[data-app="matbiz"] { --mat-app-accent: #17b0a7; --mat-app-on-accent: #0b1020; --mat-app-accent-text: #0a7570; }` (Muster
   `matarchive`). Eine Zeile unter „Unreleased" in `CHANGELOG.md` („MatBiz: Akzent Türkis mit dunkler Schrift"). Eine neue Version des
   Toolkits (`node tools/bump.js patch`) ist eine Veröffentlichung und wartet auf das Ja des Inhabers. Keine Regel des Regelbuchs
   ändert sich, also keine Zeile in `src/MatDesign.Core/RuleChangeEntries.cs`.
9. `tools/audit.js`: den Eintrag `matbiz` auf den neuen Pfad des Layouts stellen (prüfen: `MatBiz/src/MatBiz`), `node tools/audit.js`
   nur laufen lassen, wenn der Branch `next` lokal ausgecheckt vorliegt; sonst den Schritt als offen im Pull Request nennen.
10. `docs/APPS.md`, Zeile MatBiz: Identity, Mail, API (`✅ v2 2.7.0`), MatUi (Version, „package"), Store, Backup, Desktop API
    (`/api/apps/v1`, Code im Browser, sobald K-16 fertig ist), MatCloud (`matbiz`, sobald C-04 fertig ist). Was auf `next` noch nicht
    gebaut ist, steht als ⏳, nicht als ✅. Den Satz „v1 → v2: … MatBiz" unter „Open across the family" streichen.

### Schnittstellen

| | |
|---|---|
| Matthix.Apps | `data/inventory/MatBiz.json`, `catalog/families.json` (Familie `biz`), erzeugte Dateien von `tools/build.mjs` |
| Mattiverse | `src/MatOS.Core/Catalog/apps/matbiz.yml`, Logo und Bilder unter `src/MatOS.Web/wwwroot/img` |
| MatDesign | `AppRegistry.cs`, `matui.apps.css`, `CHANGELOG.md`, `docs/APPS.md`, `tools/audit.js` |

## Nicht im Umfang

- App-IDs und Marke in MatCloud: C-03. Desktop-Variante in `families.json`, `MatBizDesktop.json`, MatLauncher: D-10.
- Das Plattform-Manifest selbst (`consumes`, Kacheln, Rollen): C-01. Bilder für README und Store: V-12.
- Die Farbe im Code von MatBiz: F-05 setzt sie über `--mat-app-accent`. Sobald eine MatUi-Version mit der neuen Zeile veröffentlicht
  ist, hebt MatBiz `MatUiVersion` an und entfernt seine eigene Zeile; das ist eine Einzeiler-Änderung des nächsten Pakets, das MatUi
  ohnehin anhebt (als `status: vorschlag` notieren, wenn keines ansteht).
- Spätere Änderungen: Jedes Paket, das eine Anbindung, die Anmeldung, das Icon oder die Farbe von MatBiz ändert (C-02, C-04, C-06,
  C-07, C-08, K-16), zieht `data/inventory/MatBiz.json` selbst nach. So verlangt es `docs/UPDATING.md`; dieses Paket ist der erste
  vollständige Stand, nicht der letzte.

## Fertig, wenn

- [ ] `node tools/build.mjs` in Matthix.Apps läuft ohne Fehler; README-Matrix und `OVERVIEW.md` zeigen MatBiz mit Akzent `#17b0a7`,
      Rolle `web`, MatPlatform 2.7.0 und der Familie `biz`; der Commit ist auf `origin/main`.
- [ ] `data/inventory/MatBiz.json` nennt nichts mehr aus Generation 2 als heutigen Stand (kein `IMatBizModule`, keine Plugins, kein
      MatPlatform 1.1.0, kein kopiertes MatUi); `overview.checkedAt` nennt `origin/next` mit Commit.
- [ ] Mattiverse: `dotnet test` grün (`CatalogTests`, `AppStateTests`); `matbiz.yml` nennt Port 2501, den Zustand `preview` mit
      `stateNote` und nur Fähigkeiten, die `GET /api` des Stands bestätigt.
- [ ] MatDesign: `RegistryTests` grün, besonders `Every_app_reaches_AA_in_light_and_dark`, `Ports_do_not_collide`,
      `Every_logo_glyph_is_in_the_sprite` und `Ids_and_names_are_unique_and_written_the_same_way`; Build ohne Warnung.
- [ ] `matui.apps.css` und `AppRegistry.cs` nennen dieselben drei Werte; `CHANGELOG.md` hat die Zeile unter „Unreleased".
- [ ] `docs/APPS.md` zeigt in der Zeile MatBiz nur, was auf `next` gebaut ist.
- [ ] Die Pull Requests in Mattiverse und MatDesign liegen vor und nennen dieses Paket; nichts ist nach `main` gegangen.
- [ ] In allen drei Repos stammen die Commits nur vom Inhaber, ohne Zusatzzeilen. Die Branches in Mattiverse und MatDesign zweigen
      von deren `dev` ab, die Arbeit in Matthix.Apps geht von `main` aus; der Status im Kopf dieser Datei ändert sich in einem eigenen
      Commit auf `next` von MatBiz.

## Hinweise

- **Entscheidung des Inhabers** (README, Entscheidung 9): Akzent `#17b0a7`, Port 2501. Der Plan rechnet damit. Der Ton liegt dicht bei
  `matarchive` (`#14b8a6`); der Farbberater von MatDesign (`RegistryTests`, „advisor") wird das Paar nennen. Das Paket ändert keine
  andere App; meldet ein Test eine Kollision als Fehler, wird das Paket `blockiert` und fragt den Inhaber.
- Weißer Text auf `#17b0a7` erreicht nur etwa 2,7:1, deshalb die dunkle Schrift `#0b1020` und der dunklere Linkton `#0a7570`
  (weiß darauf 5,5:1). Die drei Werte stehen so schon im Inventar von Matthix.Apps.
- `state: preview` heißt im Store „angekündigt, wird nicht installiert". Erst wenn CI (F-03) ein Image von `next` unter einem eigenen
  Tag veröffentlicht und der Inhaber das GHCR-Paket mit dem Repo verknüpft hat, kann ein späteres Paket den Eintrag auf dieses Image und
  `alpha` stellen. `ghcr.io/real-ttx/matbiz:latest` ist bis dahin ein altes Image; der Eintrag darf es nicht als das neue ausgeben.
- Die Registry in MatDesign trägt heute Port 8040 und den Namen „Matbiz" in alter Schreibweise; beides stammt aus Generation 1.
- Mattiverse heißt im Code noch `MatOS` (Lösung `MatOS.slnx`, Ordner `src/MatOS.Core`); der Pfad des Katalogs ist deshalb
  `src/MatOS.Core/Catalog/apps`, nicht `src/Mattiverse.Core`.
- Textdateien mit den Editor-Werkzeugen schreiben (Umlaute); in Matthix.Apps nie die alten Icon-Generatoren starten, nur
  `tools/build.mjs`.

## Umsetzung (24.12.2026)

- **Matthix.Apps** (`main`, a1dbad2): `data/inventory/MatBiz.json` neu aus dem Code von `next` (c545331f), Familie `biz` nur mit der
  Web-Variante; der Client für Windows und macOS kommt mit D-10. In den erzeugten Dateien ändert sich nur MatBiz.
- **Mattiverse** (Real-TTX/MatOS, Pull Request 75, auf `dev` gemergt): Der Eintrag beschreibt den Neubau und bleibt `preview`; `stateNote` nennt das
  Vorschau-Image `matbiz-next:next` und dass `matbiz:latest` noch das alte Matbiz ist. Verbraucht `identity.oidc` und `mail.smtp`; `ai.openai`
  steht in `/api`, wird aber noch nicht benutzt (C-06). Korrigiert: Der Eintrag legte den Datenbankbenutzer `matbiz` nicht an. Die Bilder der
  Generation 2 sind weg, `CatalogTests` nimmt MatBiz bis V-12 davon aus.
- **MatDesign** (Pull Request 19, auf `dev` gemergt): Name MatBiz, Akzent `#17b0a7` mit dunkler Schrift, Port 2501, Präfixe `mat-` und `biz-`;
  `matui.apps.css`, Audit, `docs/APPS.md`, CHANGELOG (Unreleased) und die Golden-Seiten folgen. Keine neue Version.
- **Stand MatCloud:** Der Vertrag mit `biz`/`matbiz` (1.42.0) liegt dort auf `dev` und auf `main`.
- **Offen:** Store-Bilder (V-12), der Desktop-Eintrag (D-10), die MatUi-Kopie in Mattiverse (alter Akzent bis zum nächsten Update).
- **Geprüft:** `CatalogTests` und `AppStateTests` (59), `RegistryTests` und `TemplateSiteTests` (33) grün. Nicht geprüft: eine
  Installation aus dem Store.
