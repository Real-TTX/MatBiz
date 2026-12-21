---
id: F-01
title: Schnitt im Repo: Generation 2 archivieren, Branch `next`
phase: F
lane: server
repo: MatBiz
size: S
depends: []
status: fertig
---

# F-01 · Schnitt im Repo: Generation 2 archivieren, Branch `next`

## Ziel

Der heutige Stand von MatBiz (Generation 2) bleibt vollständig erhalten und unter festen Namen erreichbar: als Tag `gen2-final` und als
Branch `gen2`. Der Neubau bekommt den Branch `next`, dessen Baum nur noch die Planung (`docs/rebuild`), eine neue `CLAUDE.md` und eine
neue `README.md` enthält. Danach kann jedes weitere Paket mit einem Worktree von `next` beginnen und alte Dateien als
„Branch `gen2`: `src/…`" nachlesen.

## Vorher lesen

- `docs/rebuild/README.md`, Abschnitt „Entscheidungen", Zeile 1 (wo der Neubau entsteht) und `docs/rebuild/PLAN.md`, Abschnitt
  „So arbeitet ein Agent ein Paket ab".
- Die heutige `CLAUDE.md` im Wurzelordner (Abschnitte „Gotchas" und „Git"): Was davon weiter gilt, wandert in die neue Datei.
- Stand am 13.12.2026, vor dem Schnitt zu prüfen: `dev` und `origin/dev` stehen auf `bb05a78`, das lokale `main` auf `55e1a87` (ein
  Commit, kein Release; prüfen mit `git ls-remote origin main`, ob es `main` auch auf GitHub gibt: der lokale Stand kennt kein
  `origin/main`), es gibt kein Tag, `docs/rebuild/` ist noch nicht eingecheckt, der Standard-Branch auf GitHub ist `dev`.

## Umfang

Dieses Paket ist die eine Ausnahme von der Regel „eigener Worktree von `next`": Es arbeitet im Hauptordner des Repos, weil `next` noch
nicht existiert und `docs/rebuild/` dort als nicht eingecheckter Ordner liegt.

1. **Prüfen, nichts ändern:** `git status --short` zeigt nur `?? docs/rebuild/`; `git fetch origin` bringt nichts Neues für `dev`
   (sonst erst klären, was dazugekommen ist); `git tag` ist leer. Weicht etwas ab, das Paket auf `blockiert` setzen und den Inhaber fragen.
2. **Archivieren:** `git tag -a gen2-final -m "MatBiz generation 2, final state" dev` und `git branch gen2 gen2-final`. `dev` und `main`
   werden weder verschoben noch gelöscht.
3. **Branch `next`:** `git switch -c next gen2-final`. `next` stammt bewusst vom Tag ab und ist kein verwaister Branch: So bleibt die
   Geschichte erreichbar, und `next` lässt sich später ohne „unrelated histories" nach `dev` und `main` führen.
4. **Baum leeren** in einem Commit („Remove the generation 2 tree; it lives on branch gen2"): `git rm -r` für `src`, `tests`, `parked`,
   `plugins`, `browser-extension`, `scripts`, `.github`, `docs/ARCHITECTURE.md`, `docs/DEVELOPMENT.md`, `docs/EINRICHTUNG-HANDEL.md`,
   `docs/MODULES.md`, `docs/PLUGINS.md`, `docs/ROADMAP.md`, `docs/images`, `Dockerfile`, `.dockerignore`, `docker-compose.yml`,
   `docker-compose.dev.yml`, `MatBiz.slnx`, `Directory.Build.props`, `global.json`, `dotnet-tools.json`, `CLAUDE.md`, `README.md`.
   Es bleiben: `.gitignore`, `.gitattributes`, `.editorconfig`, `branding/icon-bleed.svg`.
5. **`.gitignore` kürzen:** die Zeilen zu `tests/e2e/demo/.state/` entfernen; `artifacts/`, `**/bin/`, `**/obj/`, `/data/`, `.env`,
   `node_modules/`, `.claude/settings.local.json` und `.claude/worktrees/` bleiben.
6. **Planung einchecken:** `git add docs/rebuild` (alle Dateien: `README.md`, `ARCHITECTURE.md`, `PLAN.md`, `plan.mjs`, `packages/`,
   `mockups/` samt `png/`, `research/`). **Icon-Quelle:** `branding/icon.svg` als Kopie von `Matthix.Apps/icons/MatBiz.svg` (Stand
   `main`) anlegen und mit einchecken; sie ist die Quelle aller Icons des Neubaus.
7. **Neue `CLAUDE.md`** (englisch, wie bisher), höchstens 60 Zeilen, mit diesen Abschnitten:
   - *What this is:* MatBiz, Neubau auf `next`; verbindlich sind `docs/rebuild/ARCHITECTURE.md` und `docs/rebuild/PLAN.md`; Texte der
     Oberfläche deutsch und englisch im Textkatalog, Code und Kommentare englisch, Doku deutsch.
   - *Working a package:* `node docs/rebuild/plan.mjs`, Branch `wp/<id>-<kurzname>` in einem eigenen Worktree von `next`, nur der Umfang
     des Pakets, Status im Kopf der Paketdatei.
   - *Generation 2:* liegt auf Branch `gen2` (Tag `gen2-final`); lesen mit `git show gen2:<Pfad>` oder
     `git worktree add ../MatBiz-gen2 gen2`; nie von dort bauen oder ausliefern.
   - *Layers:* die sechs Projekte aus ARCHITECTURE Abschnitt 3 in je einer Zeile und der Satz „pages and API call services only".
   - *Commands:* ein Platzhalter „arrives with F-02 (build, container) and F-06 (tests, end to end)"; diese Pakete füllen ihn.
   - *Gotchas*, übernommen: Dateien mit den Editor-Werkzeugen schreiben, nicht mit Heredocs; ein Formular, dessen Seite `Id` mit
     `SupportsGet` bindet, braucht ein verstecktes `Id`-Feld; `<partial>` braucht `@addTagHelper` in jedem `_ViewImports`; `section` ist
     ein Razor-Schlüsselwort; `jsonb`-Spalten lassen sich in LINQ nicht mit `Contains` durchsuchen; Playwright nur mit der eigenen
     Headless-Shell, nie Edge oder Chrome; Tests nie gegen Docker Desktop auf dem Entwicklungsrechner.
   - *Git:* `next` ist der Branch des Neubaus; `main` und `dev` bleiben stehen, bis der Inhaber etwas anderes sagt; Commits und Pushes
     nur unter dem Namen des Inhabers, ohne `Co-Authored-By` und ohne „Generated with".
8. **Neue `README.md`** (deutsch, kurz): Name und ein Satz, was MatBiz wird; „Stand: im Aufbau"; Verweis auf `docs/rebuild/README.md`,
   `ARCHITECTURE.md` und `PLAN.md`; das Bild `docs/rebuild/mockups/png/01-heute.png`; ein Absatz, wo Generation 2 liegt. Keine
   Verweise auf Dateien, die es auf `next` nicht mehr gibt (das alte Logo `src/MatBiz.Web/wwwroot/logo.svg`, `docs/images`).
9. **Zweiter Commit** („Rebuild: plan, architecture, new CLAUDE.md and README") mit den Schritten 5 bis 8; im Kopf dieser Datei steht
   darin schon `status: fertig`.
10. **Veröffentlichen**, erst nach dem Ja des Inhabers: `git push origin gen2-final gen2 next`. Kein `--force`, kein Push nach `main`,
    kein Push nach `dev`.

### Schnittstellen

| | |
|---|---|
| Branches | `gen2` (eingefroren, nur lesen), `next` (Neubau), `wp/<id>-<kurzname>` (je Paket, von `next`); `dev` und `main` unverändert |
| Tag | `gen2-final` auf dem letzten Commit von Generation 2 |
| Bleibt auf `next` | `.gitignore`, `.gitattributes`, `.editorconfig`, `branding/`, `docs/rebuild/`, `CLAUDE.md`, `README.md` |

## Nicht im Umfang

- Lösung, Projekte, `Directory.Build.props`, `global.json`, Dockerfile und Compose-Dateien: F-02 (holt die Vorlagen mit
  `git show gen2:<Pfad>`).
- Workflows unter `.github/workflows`: F-03. Bis dahin baut auf `next` nichts; der alte `build.yml` lief ohnehin nur für `main` und `dev`.
- Logo, Favicon und Wortmarke in `wwwroot`: F-05 (aus `gen2:src/MatBiz.Web/wwwroot/logo.svg`, `favicon.svg`, `logo-wordmark.svg`).
- Einträge in Matthix.Apps, Mattiverse und MatDesign: C-09. Übernahme von Daten aus Generation 2: X-06.
- Löschen oder Umbenennen von `dev`, Zusammenführen von `next` nach `dev` oder `main`: eine spätere Entscheidung des Inhabers.

## Fertig, wenn

- [ ] `git rev-parse gen2-final^{commit}`, `git rev-parse gen2` und `git rev-parse dev` nennen denselben Commit; `git rev-parse main`
      ist unverändert `55e1a87…`.
- [ ] `git merge-base --is-ancestor gen2-final next` ist wahr (kein verwaister Branch).
- [ ] `git ls-tree -r --name-only next` listet nur `.editorconfig`, `.gitattributes`, `.gitignore`, `CLAUDE.md`, `README.md`,
      `branding/icon-bleed.svg`, `branding/icon.svg` und Dateien unter `docs/rebuild/`.
- [ ] `branding/icon.svg` ist byte-gleich mit `Matthix.Apps/icons/MatBiz.svg`.
- [ ] `git show gen2:src/MatBiz.Sdk/Data/ModuleDbContext.cs` und `git show gen2:tests/MatBiz.Tests/Integration/StockTests.cs` geben
      die alten Dateien aus.
- [ ] Auf `next` läuft `node docs/rebuild/plan.mjs --check` ohne Befund und `node docs/rebuild/plan.mjs` nennt F-02 unter „Bereit".
- [ ] Jeder relative Verweis in `README.md` und `CLAUDE.md` zeigt auf eine Datei, die es auf `next` gibt (von Hand oder mit einem
      kurzen Skript geprüft, das nicht eingecheckt wird).
- [ ] `CLAUDE.md` enthält die sieben Abschnitte aus Schritt 7 und keine Aussage mehr über `MatBiz.Sdk`, Plugins oder `redeploy.ps1`.
- [ ] Nach dem Ja des Inhabers: `git ls-remote origin gen2 next refs/tags/gen2-final` zeigt alle drei; `dev` und (falls vorhanden)
      `main` stehen auf GitHub, wo sie standen.

Einen Build und Architekturtests gibt es in diesem Paket noch nicht; die übliche Zeile dazu entfällt.

## Hinweise

- **Ausgeführt am 22.12.2026, mit einer Abweichung:** `docs/rebuild/` war schon auf `dev` eingecheckt (`ba7876c`). Daher zeigt
  `gen2-final` auf `bb05a78`, den letzten Commit von Generation 2, und `next` zweigt von `dev` ab. `dev` steht also einen Commit
  (nur die Planung) vor `gen2`; alles andere gilt wie beschrieben.

- **Entscheidung des Inhabers** (README, Entscheidung 1): Der Neubau entsteht im Repo `MatBiz`. Der Plan rechnet mit der Empfehlung
  „Tag `gen2-final`, Branch `gen2`, Neubau auf `next`". Ohne dieses Ja wird nichts getaggt und nichts gepusht; sagt der Inhaber „neues
  Repo", wird dieses Paket neu geschrieben.
- **Handgriffe des Inhabers auf GitHub**, die ein Agent nicht ausführt: (a) Standard-Branch von `dev` auf `next` stellen, wenn Pull
  Requests und die Startseite des Repos den Neubau zeigen sollen (das Repo ist öffentlich); (b) das Container-Paket `matbiz` mit dem
  Repo verbinden: Der letzte Lauf auf `dev` scheitert im Schritt „Build and push image" mit
  `denied: permission_denied: write_package` für `ghcr.io/real-ttx/matbiz`. Abhilfe: in den Einstellungen des Pakets unter
  „Manage Actions access" das Repo `MatBiz` mit der Rolle „Write" eintragen. F-03 braucht das, dieses Paket nicht.
- Im Hauptordner bleiben nach dem Wechsel auf `next` nicht eingecheckte Reste liegen (`bin/`, `obj/`, `artifacts/`,
  `tests/e2e/node_modules`, `tests/e2e/demo/.state`). Sie stören Git nicht, aber F-02 beginnt besser in einem frischen Worktree.
- `docs/rebuild/` kommt nur auf `next` an, nicht auf `gen2`: Das Tag soll genau den letzten Stand von Generation 2 zeigen.
- Nichts aus Generation 2 wird in diesem Paket „schon einmal mitgenommen". Jedes spätere Paket nennt die Dateien, die es übernimmt.
