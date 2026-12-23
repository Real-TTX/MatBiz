---
id: U-03
title: MatUi: Liste mit Vorschau `mat-split`, Druck
phase: U
lane: matui
repo: MatDesign
size: M
depends: []
status: fertig
---

# U-03 · MatUi: Liste mit Vorschau `mat-split`, Druck

## Ziel

MatUi bekommt zwei Dinge, die ein ERP täglich braucht. Erstens das Layout `mat-split`: links die Liste, rechts eine Vorschau des
gewählten Datensatzes, nur zum Lesen; bearbeitet wird weiter auf der eigenen Seite, und auf schmalen Schirmen bleibt allein die Liste.
Zweitens die ersten Druckregeln der Toolkit-CSS (`@media print`): gedruckt wird der Inhalt einer Seite, nicht ihr Rahmen.

## Vorher lesen

- Dieses Paket ändert das Repo **MatDesign**. Der Hauptordner `Development/MatDesign` ist veraltet: in einem eigenen Worktree von
  `origin/dev` arbeiten (Stand 13.12.2026: `631576c`, MatUi 0.18.1).
- `CLAUDE.md` von MatDesign ganz; in „Conventions" besonders „The toolkit", „Layout and utilities" (Stufen `sm` 600, `md` 900,
  `lg` 1200 px; kein `!important`), „Colour schemes" und „Looks" (was am Ende von `matui.tokens.css` und `matui.dialogs.css` steht),
  „Events (`CODE-13`)", „Component properties", „Git". Dazu `docs/ADOPTING.md`, `docs/VERSIONING.md`.
- Regeln in `src/MatDesign.Core/RuleBook.cs`: `LIST-01` (Liste und eigene Seite; bleibt unverändert), `LIST-02`, `LIST-05`, `LIST-09`,
  `TABLE-02`, `TABLE-05` (Auswahl als Tönung), `COLOR-08`, `A11Y-02`, `A11Y-07` bis `A11Y-10`, `MOBILE-01`, `MOBILE-02`, `CODE-13`, `CODE-15`.
- Nachbarn im Code: `src/MatUi/wwwroot/css/matui.lists.css` (`.mat-list`, `.mat-toolbar`, `.mat-table`, `.mat-pager`),
  `matui.layout.css`, `matui.shell.css`, `matui.js` (Abschnitt „selectable items": `data-selectable`, `is-selected`),
  `src/MatDesign.Web/Services/ListComponents.cs`, `SearchEndpoints.cs` (`/api/demo/search`), `ContextPages.cs`, `PatternCatalog.cs` (Muster `list`).
- Zeichnung in MatBiz: `docs/rebuild/mockups/03-rechnungen.html` und `png/03-rechnungen.png` (Liste links, rechts Kopf mit Nummer,
  „Auf eigener Seite öffnen" und Schließen, Aktionsreihe, Vorschaubild des Belegs, Spalte mit Status und Belegkette),
  `mockups/05-lager.html` (Liste mit schmaler Seitenkarte). Die Klassen `mk-…` sind Zeichnung.

## Umfang

**Teil A: `mat-split`.**

1. Markup: `div.mat-split[data-split]` mit `div.mat-split__list` (darin Toolbar, Tabelle oder Zeilenliste, Pager in der Reihenfolge
   von `LIST-05`) und `aside.mat-split__pane` (`aria-label`, z. B. „Vorschau"). Die Vorschau hat `header.mat-split__head` (Titel,
   Link `mat-split__open` zur eigenen Seite, Knopf `data-split-close`), optional `div.mat-split__actions` (eine Reihe Knöpfe),
   `div.mat-split__body` (rollt für sich) und optional `div.mat-split__side` (Fakten rechts, unter 1500 px unter dem Inhalt).
2. Jede Zeile bleibt ein gewöhnlicher Link auf die eigene Seite des Datensatzes (`mat-table__primary`, `LIST-09`). Zusätzlich trägt
   sie `data-split-url` (Adresse eines HTML-Bruchstücks derselben Herkunft). Ab `lg` (1200 px Fensterbreite) fängt das Skript den Klick
   ab, lädt das Bruchstück in die Vorschau, markiert die Zeile (`is-selected`, `aria-current="true"`) und schreibt die Wahl mit
   `history.replaceState` als `?sel=<data-split-key>` in die Adresse. Darunter passiert nichts davon: der Link öffnet die Seite.
3. Ohne Skript und nach einem Neuladen zeichnet der Server die Vorschau selbst, wenn `sel` in der Adresse steht; das Skript übernimmt
   dann nur die Markierung. Ohne Wahl zeigt die Vorschau einen leeren Zustand (`mat-empty`: „Wähle eine Zeile, um sie hier zu sehen").
4. Tastatur: mit dem Fokus in der Liste wählen Pfeil hoch und runter die vorige oder nächste Zeile (die Vorschau folgt nach 120 ms
   Ruhe, eine überholte Anfrage wird verworfen), Eingabe öffnet die eigene Seite, Escape schließt die Vorschau und gibt der Liste die
   ganze Breite. Der Fokus bleibt in der Liste; die Vorschau meldet „lädt" und „geladen" in einer Live-Region (`A11Y-08`, `A11Y-10`),
   ein Fehler steht als `mat-alert` in der Vorschau mit dem Link zur eigenen Seite.
5. Nur lesen: Die Vorschau enthält keine Felder zum Bearbeiten. Erlaubt sind Links, Knöpfe, die auf Seiten führen, und Formulare
   mit genau einer Aktion (PDF, Senden, „Zahlung erfassen" als Link auf dessen Seite). Das Skript liest das Bruchstück mit
   `DOMParser`, setzt es mit `replaceChildren` ein, ruft `MatUi.refresh(pane)` und verweigert Adressen fremder Herkunft.
6. Stil in `matui.lists.css` (eigener Abschnitt, Ort siehe Hinweise): zwei Spalten als Raster, Liste mindestens 420 px, Vorschau nach
   `--mat-split-pane` (Vorgabe 46 %), beide so hoch wie der Platz unter dem Seitenkopf, jede rollt für sich; `is-closed` gibt der Liste
   alles. Unter `lg` ist `mat-split__pane` nicht gezeichnet. Keine Trennlinie zum Ziehen in dieser Version.
7. Katalogeintrag `split` in `ListComponents.cs` (Gruppe „Lists and data") mit Beispielen (Tabelle mit Vorschau, Zeilenliste mit
   Vorschau, leere Vorschau; die Bruchstücke liefert ein Demo-Endpunkt der Seite unter `/api/demo/…`, wie die Suche es tut), Marke in
   `ContextPages.cs` und die Liste der Beispiel-App (`/Preview?view=list&split=1`), ein Absatz im Muster `list` von `PatternCatalog.cs`.

**Teil B: Druck.**

8. Ein Block `@media print` am Ende von `matui.layout.css` (letzter Teil mit Layout; prüfen: kein Test liest dort „den letzten Block
   der Datei"): nicht gedruckt werden Menü, Kopfleiste, Toolbar, Chips der Filter, Pager, Knopfreihen, Massenaktionen, Zeilenaktionen,
   Toasts, geschlossene Dialoge und alles mit `mat-no-print`; `mat-print-only` ist nur im Druck zu sehen. Die Seite nutzt die ganze
   Breite, Karten haben eine Linie statt eines Schattens, `@page` hat 15 mm Rand.
9. Tabellen drucken als Tabellen (nicht als Karten, auch auf schmalem Papier), der Kopf wiederholt sich je Seite
   (`display: table-header-group`), eine Zeile und eine Karte werden nicht zerrissen (`break-inside: avoid`), Überschriften bleiben bei
   ihrem Inhalt (`break-after: avoid`). Zustands-Pillen bekommen im Druck eine Linie, weil Hintergründe oft nicht gedruckt werden.
10. Farben im Druck: immer das helle Farbset auf Weiß, auch wenn die Seite dunkel, in einem Farbschema oder im Look `airy` gezeigt
    wird (kein Leuchten, keine Tönung der Fläche). Die Werte dafür stehen als eigener Block am Ende von `matui.tokens.css`, nicht in
    `matui.layout.css` (wörtliche Farben sind nur dort erlaubt).
11. `mat-split` im Druck: nur die Liste. Ein Knopf mit `data-print` druckt die Seite, mit `data-print="#id"` nur dieses Element
    (das Skript setzt für die Dauer des Drucks `is-print-scope` an `<html>` und `mat-print-target` am Element und nimmt beides bei
    `afterprint` zurück). So druckt die Vorschau eines Belegs sich selbst.
12. Niederschrift: zwei Regeln mit ihren Zeilen in `RuleChangeEntries.cs`: im Bereich LIST (nächste freie Nummer, heute `LIST-19`)
    „Eine Liste darf eine Vorschau neben sich zeigen: nur lesen, ab 1200 px, jede Zeile bleibt ein Link auf ihre Seite", im Bereich
    SHELL (heute `SHELL-21`) „Gedruckt wird der Inhalt, nicht der Rahmen; immer hell". Kopf von `matui.js`, `docs/ADOPTING.md`
    (Abschnitt „Printing" und Ereignistabelle 3b), `CHANGELOG.md` unter „Unreleased", Karte in `CLAUDE.md`, Eintrag `print` in der
    Gruppe „Utilities" des Katalogs.

### Schnittstellen

| | |
|---|---|
| Klassen | `mat-split`, `mat-split__list`, `__pane`, `__head`, `__title`, `__open`, `__actions`, `__body`, `__side`; Zustände `is-closed`, `is-loading`, `is-selected` (an der Zeile); Hilfsklassen `mat-no-print`, `mat-print-only`, `mat-print-target` |
| Attribute | `data-split`, `data-split-url` und `data-split-key` (an der Zeile), `data-split-close`, `data-split-param` (Name des Parameters, Vorgabe `sel`), `data-print` |
| Skript-API | `MatUi.split.init(root)`, `.open(split, key)`, `.close(split)`, `.current(split)`; `MatUi.print(target)` |
| Ereignisse | `mat:split-select` an `.mat-split` (`detail`: `key`, `row`, `url`; abbrechbar: die App füllt die Vorschau selbst), `mat:split-loaded` (`detail`: `key`, `pane`), `mat:split-close` |
| Texte | Tabelle `SP_TEXT` (en, de): „Vorschau", „Vorschau schließen", „Auf eigener Seite öffnen", „Vorschau wird geladen", „Die Vorschau konnte nicht geladen werden."; überschreibbar mit `data-sp-<name>` an `<html>` |
| Eigenschaften | `--mat-split-pane` (Breite der Vorschau), `--mat-split-gap`; je eine `@prop`-Zeile, Gruppe `split` in `ComponentProperties.Components` |

## Nicht im Umfang

- Die Liste der Rechnungen mit Vorschau in MatBiz, das Bruchstück der Vorschau, das Vorschaubild des PDF: V-09 (Listen-Baukasten: K-12).
- Bearbeiten in der Vorschau, Vorschau als Dialog, ziehbare Trennlinie, mehrere Vorschauen; ein „Blatt Papier" als Baustein (die App zeigt ein Bild der PDF-Seite).
- Druck von Belegen als PDF (QuestPDF): V-07. Drucken ohne Dialog im Desktop-Client: D-08.
- Druckregeln für `mat-chart`, `mat-lines`, `mat-views`: diese Pakete (U-01, U-02, U-04) ergänzen den Block, wenn sie nach U-03 landen;
  landet U-03 zuletzt, nimmt es sie mit (eine Zeile je Baustein: Knöpfe weg, Inhalt bleibt).

## Fertig, wenn

- [ ] Neuer Test `SplitTests`: Katalogeintrag und Regel; jede Beispielzeile ist ein Link mit `href` **und** `data-split-url`; die
      Vorschau hat einen Namen und keinen `input`, `select` oder `textarea` zum Bearbeiten; `SP_TEXT` in beiden Sprachen; das Skript
      lädt nur Adressen derselben Herkunft und baut keinen Namen aus Teilen.
- [ ] Neuer Test `PrintTests`: es gibt genau einen Druck-Block je betroffener Datei; er blendet Menü, Kopfleiste, Toolbar, Pager und
      Knopfreihen aus; er enthält keine wörtliche Farbe außerhalb von `matui.tokens.css` und kein `!important`.
- [ ] `ToolkitCssTests`, `CssTokensTests`, `SchemeTests`, `LooksTests`, `ScheduleTests`, `TableGroupsTests`, `MarkupContractTests`,
      `ScriptTests`, `ScriptEventsTests`, `RuleChangesTests`, `ComponentPropertiesTests` sind grün; `node tools/desktop.js` ändert keine Datei.
- [ ] Browser-Prüfung, neue Blöcke „Split" und „Print" in `tests/e2e/run.js`: bei 1440 px lädt ein Klick die Vorschau, die Adresse
      trägt `sel`, Neuladen zeigt dieselbe Vorschau, Pfeiltasten wechseln, Escape schließt; bei 390 px und bei 1000 px öffnet derselbe
      Klick die eigene Seite. Mit `page.emulateMedia({ media: 'print' })` sind Menü und Toolbar nicht sichtbar, die Tabelle ist eine
      Tabelle, der Hintergrund ist weiß auch bei `data-theme="dark"`; `page.pdf()` einer langen Liste wiederholt den Tabellenkopf (Bild ansehen).
- [ ] `touch-audit.js` meldet für die Knöpfe der Vorschau nichts außerhalb der Erlaubnisliste.
- [ ] `dotnet build MatDesign.slnx` ohne Warnung, `dotnet test` grün, `CHANGELOG.md` hat die Zeilen unter „Unreleased".

## Hinweise

- `LIST-01` verlangt, dass ein Datensatz verlinkbar ist und ein Neuladen übersteht. Darum ist die Vorschau eine Zugabe zum Link
  und `sel` steht in der Adresse; eine Vorschau, die nur im Speicher des Skripts lebt, verletzt die Regel.
- Der Druck-Block für Tokens steht in `matui.tokens.css` in `@media print`. `CssTokens.Tokens` und `tools/desktop.js` nehmen nur
  Blöcke ohne Medium als Quelle (`Media is null`, `only(selector, media = null)`), er stört sie also nicht; prüfen: ob `SchemeTests`
  oder `LooksTests` verlangen, dass die Farbschemata am Ende der Datei stehen (dann steht der Druck-Block davor).
- `ScriptTests.No_browser_dialog_is_ever_opened` verbietet nur `alert`, `confirm` und `prompt`; `window.print()` fällt nicht darunter.
  Der Platz „vor `init`" in `matui.js` liegt in Ausschnitten, die `FileUploadTests`, `SearchControlTests`, `WizardTests` und
  `AppMenuTests` lesen: dort kein `/*`, `.style.`, `innerHTML`, `insertAdjacentHTML`, `outerHTML`, `'*'`.
- Neue Abschnitte in `matui.lists.css` kommen vor `/* ---- Lists of rows (LIST-15)`: `ItemListTests`, `TreeViewTests` und
  `ScheduleTests` schneiden die Abschnitte dahinter an ihren Überschriften aus (der Terminplan bis zum Ende der Datei).
- U-03 und U-04 legen beide eine Regel im Bereich LIST an: wer zuerst nach `dev` kommt, nimmt `LIST-19`, das andere Paket die
  nächste freie Nummer (`RuleValidator.NextId`; eine Id wird nie zweimal vergeben).
- Entscheidung des Inhabers (README des Neubaus, Entscheidung 5): neue Bausteine in MatUi; der Plan rechnet mit Ja. `LIST-19` rührt
  an eine Regel des Inhabers (`LIST-01`), ohne sie zu ändern: im Zusammenführen ausdrücklich nennen.
- Browser-Prüfungen gegen eine nativ gestartete Seite (`MATDESIGN_DATA=<leerer Ordner> dotnet run --project src/MatDesign.Web
  --no-build --urls http://localhost:8189`), nicht gegen Docker Desktop; Playwright nur mit der eigenen Headless-Shell.
- Version: Branch `wp/U-03-matui-split` von `origin/dev`, zusammenführen nach `dev`. Nur „Unreleased" schreiben; `node tools/bump.js
  minor` und der Push der neuen Nummer (er veröffentlicht das NuGet-Paket) brauchen ein Ja des Inhabers. Den `status` im Kopf führt
  das Repo MatBiz (Branch `next`). Commits unter dem Namen des Inhabers, ohne Zusatzzeilen.

## Umsetzung

- Fertig am 23.12.2026 mit MatUi 0.20.0 (MatDesign `dev`, 17e94ee).
