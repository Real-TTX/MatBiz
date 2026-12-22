---
id: U-02
title: MatUi: Belegpositionen `mat-lines`
phase: U
lane: matui
repo: MatDesign
size: L
depends: []
status: entfallen
---

# U-02 · MatUi: Belegpositionen `mat-lines`

> **Entfallen (Entscheidung des Inhabers, 22.12.2026).** Positionen werden nicht in der Tabelle bearbeitet, `LIST-01` bleibt ohne
> Ausnahme. **Hier wird nichts gebaut:** kein Baustein, keine Regel, kein Katalogeintrag. Wer dieses Paket in einer Kette von Branches
> als Nächstes hat, legt nur den Branch an und geht weiter. Stattdessen: Positionsseite in V-05 und D-06. Der Text darunter bleibt nur
> zum Nachlesen stehen.

## Ziel

MatUi bekommt ein Raster, in dem die Positionen eines Belegs an Ort und Stelle erfasst werden: Zeile für Zeile mit der Tastatur, mit
Auswahlzelle für den Artikel, Einfügen, Löschen, Umsortieren, einer Summenzeile und einer Kartenansicht für das Telefon. Es ist eine
**bewusste, geschriebene Ausnahme** von der Regel „kein Inline-Edit" (`LIST-01`) und gilt nur für Positionen innerhalb eines Formulars.
Angebot, Auftrag, Rechnung, Bestellung und Eingangsrechnung in MatBiz bauen darauf (V-05); MatBill kann später seine eigenen `mb-line`-Zeilen ablösen.

## Vorher lesen

- Dieses Paket ändert das Repo **MatDesign**. Der Hauptordner `Development/MatDesign` ist veraltet: in einem eigenen Worktree von
  `origin/dev` arbeiten (Stand 13.12.2026: `631576c`, MatUi 0.18.1).
- `CLAUDE.md` von MatDesign ganz, vor allem „Conventions": „The toolkit", „Touch targets" (`MOBILE-04`), „The type of a field on a
  touch screen" (`MOBILE-06`), „Events (`CODE-13`)", „Component properties", „Git". Dazu `docs/ADOPTING.md` und `docs/VERSIONING.md`.
- Regeln in `src/MatDesign.Core/RuleBook.cs`: `LIST-01` (Quelle `Owner`), `LIST-16` (ein `tbody` je Gruppe: dasselbe Muster trägt
  hier eine Position), `FORM-01`, `FORM-03`, `FORM-08`, `FORM-11`, `FORM-24`, `FORM-25`, `TABLE-01`, `TABLE-02`, `A11Y-01`, `A11Y-02`,
  `A11Y-08`, `A11Y-09`, `CODE-11` bis `CODE-13`, `CODE-15`.
- Was MatUi schon kann: Umsortieren mit Griff in `matui.js` (Abschnitt der Zeilenlisten: `.mat-item__handle`, Leertaste und
  Pfeiltasten, Ereignis `mat:reorder`; er greift nur in `[data-itemlist][data-reorder]`, ist hier also Vorbild und kein Aufruf),
  Auswahlfeld mit Suche auf dem Server (`data-picker="select"` mit `data-source-url`, `FORM-25`), `MatUi.refresh(scope)`.
- Vorlage aus der Praxis (Stand `origin/dev` von MatBill, nur lesen): `src/MatBill/Pages/Shared/_DocumentLine.cshtml` (eine Position:
  Felder mit `data-field`, Namen `Input.Lines[2].Name`, Vorlage mit Index −1) und `_DocumentEditor.cshtml`, in
  `src/MatBill/wwwroot/js/app.js` die Funktion `initEditor` (umbenennen der Felder nach Einfügen, Verschieben, Löschen).
- Zeichnung in MatBiz: `docs/rebuild/mockups/04-beleg.html` und `png/04-beleg.png`: Spalten Pos, Artikel, Menge, Einheit, Einzelpreis,
  Rabatt, USt, Gesamt, Werkzeug; eine Textzeile; unten die leere Zeile zum Tippen; die wichtigsten Tasten über dem Raster; Summen darunter.

## Umfang

**Sitzung 1: Markup, Stil, Regel – ohne Skript benutzbar.**

1. Markup festlegen: `div.mat-lines[data-lines]` um `table.mat-lines__table` mit Kopfzeile (`th scope="col"` je Spalte), je Position ein
   `tbody.mat-lines__line[data-line]` mit der Hauptzeile `tr.mat-lines__row` und einer optionalen Detailzeile `tr.mat-lines__detail`
   (Beschreibung, Rabatt, Felder aus Modulen), dazu `tfoot.mat-lines__totals` und eine `<template data-lines-template>` für neue Zeilen.
   Die Spalten bestimmt die App; MatUi kennt Zelltypen, keine Fachfelder.
2. Zelltypen: `mat-lines__cell` mit `--text`, `--num` (rechtsbündig, Tabellenziffern, `type="text"` mit `inputmode="decimal"`, weil
   Pfeiltasten in `type="number"` zählen), `--select` (natives `select`), `--pick` (Auswahlfeld mit Serversuche), `--out` (errechneter
   Wert als `output`), `--tools`. Jedes Feld ist ein echtes Formularfeld mit `id`, `name` und einem Namen für Screenreader („Menge,
   Position 3": `aria-label` aus Spaltenkopf und Zeilennummer). Vom Server gezeichnete Zeilen tragen ihre Namen und lassen sich ohne Skript senden.
3. Stil in `matui.forms.css` (eigener Abschnitt, Ort siehe Hinweise): Felder im Raster ohne eigenen Rahmen, Rahmen und Tönung erst bei Fokus;
   Zeilenhöhe `--mat-control-h`; die Zeile mit dem Fokus ist getönt (`is-current`), nie mit Balken an der Seite. Fehler: `aria-invalid`
   an der Zelle, Meldung in `p.mat-error` unter der Zeile (`FORM-03`), Platz dafür nur, wenn es eine gibt.
4. Regeln: `LIST-01` bekommt den Halbsatz, dass die Positionen eines Belegs die eine Ausnahme sind (Verweis auf die neue Regel); neue
   Regel im Bereich FORM (nächste freie Nummer, heute `FORM-27`, Stufe Must, Quelle `Owner` nach dessen Ja): Positionen werden im Raster
   `mat-lines` bearbeitet, nur innerhalb einer Bearbeiten-Seite, gespeichert wird mit dem Formular, jede Zelle ist mit der Tastatur
   erreichbar, auf dem Telefon ist jede Position eine Karte. Zwei Zeilen in `RuleChangeEntries.cs` (`Chg` für `LIST-01`, `Add` für die neue).
5. Katalogeintrag `lines` (Gruppe „Forms"; neue Datei `src/MatDesign.Web/Services/LinesComponents.cs`, in `ComponentCatalog.All`
   eingehängt) mit dem ersten Beispiel: drei Positionen, Summenzeile, ohne Skript-Haken.

**Sitzung 2: Skript.**

6. Abschnitt `lines` in `matui.js` vor `init`, gestartet mit der Seite und von `MatUi.refresh` gefunden. Einfügen (aus der Vorlage,
   unter der aktuellen Zeile oder am Ende; wer in die leere Zeile `mat-lines__add` tippt, legt eine Position an), Löschen, Verschieben;
   danach zählt das Skript `name`, `id`, `for`, `aria-label` neu ab 0: `data-lines-name="Input.Lines"`, `data-field="Quantity"` → `Input.Lines[2].Quantity`.
7. Tastatur, in jeder Zelle gleich: Tab und Umschalt+Tab wandern durch die Zellen (Reihenfolge des Dokuments); Eingabe springt in
   dieselbe Spalte der nächsten Zeile und legt in der letzten Zeile eine neue an; Pfeil hoch und runter wechseln die Zeile (nicht in
   `textarea`, `select` und geöffnetem Auswahlfeld); Strg+Eingabe fügt darunter ein; Strg+Entf löscht die Zeile; Alt+Pfeil hoch oder
   runter verschiebt sie; Escape verwirft die Eingabe der Zelle. Auf macOS gilt ⌘ statt Strg. Die drei wichtigsten Tasten stehen
   sichtbar über dem Raster (`mat-lines__keys`, wie im Mockup), alle in einem Hilfe-Knopf daneben (`mat-popover`).
8. Löschen fragt nicht nach, sondern zeigt unter dem Raster die Zeile `mat-lines__undo`: „Position 3 entfernt" und „Rückgängig"
   (`MatUi.toast(message, options)` kennt nur `tone` und `timeout`, keine Aktion). Der Fokus geht auf die Zeile darüber (`A11Y-09`),
   die Änderung wird in einer Live-Region gesagt (`A11Y-08`).
9. Ereignisse und API (siehe Tabelle). Rechnen ist nicht Sache von MatUi: nach jeder Änderung sendet das Raster `mat:lines-change`
   (gebündelt, 150 ms), die App rechnet und schreibt in die `output`-Zellen und in die Summenzeile.

**Sitzung 3: Auswahlzelle, Telefon, Prüfungen.**

10. Auswahlzelle: das vorhandene Auswahlfeld (`data-picker="select"`, `data-source-url`) in schmaler Form in der Zelle; tippen öffnet
    die Liste, die Wahl sendet `mat:lines-pick` mit der Antwort des Servers, damit die App Text, Einheit, Preis und Steuerfall setzt.
    Freitext ohne Wahl bleibt erlaubt (`data-lines-free`).
11. Telefon (unter 720 px, wie die Karten von `TABLE-02`): jede Position ist eine Karte: Bezeichnung über die Breite, Menge, Einheit
    und Preis in einer Reihe mit sichtbaren Beschriftungen aus `data-label`, Gesamt rechts, Werkzeuge in einem Menü. Felder haben auf
    Touch 16 px Schrift (`MOBILE-06`), Griff, Menü und Knöpfe eine Trefferfläche von 44 px (`MOBILE-04`).
12. Weitere Katalog-Beispiele (mit Skript, mit Auswahlzelle, mit Fehler vom Server, Textzeile `mat-lines__line--note`), Marke in
    `ContextPages.cs` (Gruppe „Forms", Ansicht `form`) samt Raster in der Ansicht `form` von `Pages/Preview.cshtml`, Kopf von
    `matui.js`, Abschnitt und Ereignistabelle 3b in `docs/ADOPTING.md`, `CHANGELOG.md`, Karte in `CLAUDE.md`.

### Schnittstellen

| | |
|---|---|
| Klassen | `mat-lines`, `mat-lines__table`, `__line`, `__line--note`, `__row`, `__detail`, `__cell` (`--text`, `--num`, `--select`, `--pick`, `--out`, `--tools`), `__handle`, `__add`, `__totals`, `__total`, `__keys`, `__help`, `__undo`; Zustände `is-ready`, `is-current`, `is-open`, `is-moving` |
| Attribute | `data-lines`, `data-lines-name`, `data-lines-template`, `data-lines-min` (Vorgabe 1), `data-lines-max`, `data-lines-free`, `data-line`, `data-field`, `data-line-add`, `data-line-remove`, `data-line-detail` (Knopf mit `aria-expanded`), `data-line-key` |
| Skript-API | `MatUi.lines.init(root)`, `.add(lines, values, index)`, `.remove(line)`, `.move(line, to)`, `.values(lines)` (Feldwerte je Zeile), `.set(line, values)`, `.focus(line, field)` |
| Ereignisse | `mat:lines-change` (`detail`: `lines`, `line`, `field`, `reason`: input, add, remove, move, pick), `mat:lines-add` und `mat:lines-remove` (abbrechbar), `mat:lines-pick` (`detail`: `line`, `item`) |
| Texte | Tabelle `LN_TEXT` (en, de): „Position hinzufügen", „Position {0}", „{0}, Position {1}", „Position {0} entfernt", „Rückgängig", „Position verschieben", „Tastenkürzel" und die Kürzel-Zeilen; überschreibbar mit `data-ln-<name>` an `<html>` |
| Eigenschaften | `--mat-lines-row-height` (Untergrenze, Vorgabe `--mat-control-h`), `--mat-lines-gap`; je eine `@prop`-Zeile, Gruppe `lines` in `ComponentProperties.Components` |

## Nicht im Umfang

- Beleg-Editor in MatBiz (Kontaktwahl, Steuerfall, Summen je Satz, `ILineExtension`): V-05. Er schreibt das Markup und rechnet.
- Rechnen, Runden, Steuer, Formatieren von Geld im Skript von MatUi: gehört in `MatBiz.Domain` (ARCHITECTURE 5.2 und 5.3).
- Raster für anderes als Positionen (Stammdaten-Listen, Preislisten als Tabelle zum Tippen): nicht erlaubt, `LIST-01` bleibt.
- Spalten ein- und ausblenden, Spaltenbreite ziehen, virtuelles Scrollen, Kopieren ganzer Blöcke aus einer Tabellenkalkulation.
- Razor-Helfer für das Raster (`src/MatUi/Razor`): eigenes Folgepaket als Vorschlag, wenn V-05 und MatBill dasselbe Markup schreiben.
- Positionen-Raster im Desktop-Client: U-06.

## Fertig, wenn

- [ ] Neuer Test `LinesTests`: Katalogeintrag und Regel; jedes Beispiel hat je Feld `id`, `name`, Namen für Screenreader und
      `data-label`; die Vorlage trägt keine Namen; `LN_TEXT` in beiden Sprachen; Kopf des Skripts nennt jedes Attribut; kein Name aus Teilen.
- [ ] `RuleBookTests`, `RuleChangesTests` (Hash von `LIST-01` neu, Zeile für die neue Regel), `MarkupContractTests`, `ScriptTests`,
      `ScriptEventsTests`, `TouchTargetTests`, `ComponentPropertiesTests`, `ToolkitCssTests` und `BlankNeutralityTests` sind grün.
- [ ] Browser-Prüfung, neuer Block „Lines" in `tests/e2e/run.js`: fünf Positionen nur mit der Tastatur erfassen; Eingabe in der
      letzten Zeile legt eine neue an; nach Einfügen, Löschen und Verschieben sind die Namen lückenlos `[0]` bis `[n]`; der gesendete
      Formularinhalt stimmt mit dem Sichtbaren überein; „Rückgängig" stellt die Zeile mit ihren Werten wieder her.
- [ ] Ohne JavaScript: die vom Server gezeichneten Zeilen lassen sich ändern und senden.
- [ ] Bei 390 px ist jede Position eine Karte, nichts läuft seitlich heraus; `touch-audit.js` meldet nichts außerhalb der Erlaubnisliste.
- [ ] Ein Fehler vom Server an `Input.Lines[1].Quantity` steht an der Zelle und in der Zusammenfassung; der Link dort führt in die Zelle.
- [ ] Hell, dunkel und Look `airy` angesehen (`/Preview?view=form&look=airy`); `dotnet build MatDesign.slnx` ohne Warnung, `dotnet test` grün.
- [ ] `CHANGELOG.md` hat die Zeile unter „Unreleased"; `docs/ADOPTING.md` beschreibt Markup, Namensregel und Ereignisse.

## Hinweise

- **Entscheidung des Inhabers** (README des Neubaus, Entscheidung 5): `LIST-01` stammt vom Inhaber und wird nicht ohne sein Ja
  geändert. Der Plan rechnet mit Ja, begrenzt auf Belegpositionen. Liegt das Ja nicht vor, bleibt das Paket nach Sitzung 1 stehen
  (`status: blockiert`), und V-05 nimmt einfache Zeilen.
- Kein `role="grid"`: Die Tabelle bleibt eine Tabelle mit Formularfeldern, damit Tab, Screenreader und Passwort-Manager sich wie in
  jedem Formular verhalten. Pfeiltasten sind Zusatz, nie der einzige Weg.
- Keine Namen aus Teilen im Skript (White-Label, `CODE-09`); der Feldname aus `data-lines-name` und `data-field` ist Daten der App.
  Der Platz „vor `init`" liegt in Ausschnitten, die `FileUploadTests`, `SearchControlTests`, `WizardTests` und `AppMenuTests` lesen:
  dort kein `/*`, `.style.`, `innerHTML`, `insertAdjacentHTML`, `outerHTML`, `'*'` (neue Zeilen aus der `<template>` klonen).
- Der Stil ist ein eigener Abschnitt in `matui.forms.css` vor `/* ---- Rating (FORM-22)` (`RatingTests` liest von dort bis zum Ende
  der Datei, `FileUploadTests` von „File upload" bis „Layouts: columns"); wer eine Basisklasse überschreibt, ist genauer als sie.
- Browser-Prüfungen gegen eine nativ gestartete Seite (`MATDESIGN_DATA=<leerer Ordner> dotnet run --project src/MatDesign.Web
  --no-build --urls http://localhost:8189`), nicht gegen Docker Desktop; Playwright nur mit der eigenen Headless-Shell.
- Version: Branch `wp/U-02-matui-lines` von `origin/dev`, nach jeder Sitzung grün nach `dev`. Nur die Zeile unter „Unreleased"
  schreiben; `node tools/bump.js minor` und der Push der neuen Nummer (er veröffentlicht das NuGet-Paket) brauchen ein Ja des Inhabers.
  Den `status` im Kopf führt das Repo MatBiz (Branch `next`). Commits unter dem Namen des Inhabers, ohne Zusatzzeilen.
