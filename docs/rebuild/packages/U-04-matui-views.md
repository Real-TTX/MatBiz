---
id: U-04
title: MatUi: gespeicherte Ansichten `mat-views`
phase: U
lane: matui
repo: MatDesign
size: M
depends: []
status: fertig
---

# U-04 · MatUi: gespeicherte Ansichten `mat-views`

## Ziel

Über einer Liste steht eine Reihe gespeicherter Ansichten („Alle", „Offen", „Überfällig", eigene), jede ein Link mit ihrem Zähler;
die aktuelle lässt sich speichern, neue lassen sich anlegen, ordnen und löschen, und ein Dialog „Spalten" wählt und ordnet die
Spalten der Tabelle. MatUi liefert Markup, Stil, die Dialoge und Razor-Helfer; **gespeichert wird in der App** (in MatBiz: K-12).
Ohne den Baustein bleibt MatBiz bei Filter-Chips unter der Toolbar.

## Vorher lesen

- Dieses Paket ändert das Repo **MatDesign**. Der Hauptordner `Development/MatDesign` ist veraltet: in einem eigenen Worktree von
  `origin/dev` arbeiten (Stand 13.12.2026: `631576c`, MatUi 0.18.1).
- `CLAUDE.md` von MatDesign ganz (Karte: `src/MatUi` mit `Razor/` und `Pages/Shared/_Mat*.cshtml`; „Conventions": „The toolkit",
  „Touch targets", „Component properties", „Git"). `docs/RAZOR.md` ganz (Regeln der Helfer, Sprachen, `UiTexts`), `docs/VERSIONING.md`.
- Regeln in `src/MatDesign.Core/RuleBook.cs`: `LIST-01` bis `LIST-05`, `LIST-10`, `LIST-12`, `LIST-15`, `DIALOG-01` bis `DIALOG-06`,
  `TABLE-02`, `COLOR-08`, `A11Y-02`, `A11Y-07`, `MOBILE-02`, `MOBILE-04`, `FORM-11`, `CODE-15`.
- Nachbarn im Code: `src/MatUi/wwwroot/css/matui.lists.css` (Block `.mat-list` mit der festen Reihenfolge über `order`, `.mat-toolbar`,
  `.mat-tabs` samt `--pills`, die Zeilenlisten `.mat-itemlist` mit `data-reorder`), `src/MatUi/Pages/Shared/_MatToolbar.cshtml`,
  `src/MatUi/Razor/ListModels.cs` (`ToolbarModel`, `FilterField`, `ViewOption`), `src/MatUi/Razor/UiTexts.cs`,
  `tests/MatDesign.Tests/RazorKitGoldenTests.cs` und `RazorKitTests.cs`, `src/MatDesign.Web/Services/ListComponents.cs`.
- Zeichnung in MatBiz: `docs/rebuild/mockups/03-rechnungen.html` und `png/03-rechnungen.png` (Reihe „Alle 433 · Offen 13 ·
  Überfällig 3 · Entwürfe 2 · Bezahlt 418 · + Ansicht", rechts „Ansicht speichern" und „Ansichten"; in der Toolbar der Knopf
  „Spalten"). Die Klassen `mk-…` sind Zeichnung.

## Umfang

1. **Die Reihe.** `nav.mat-views[aria-label]` als erstes Kind von `div.mat-list`, über der Toolbar (`order: -1` im Block `.mat-list`).
   Darin `div.mat-views__list` mit einem Link `a.mat-views__item` je Ansicht (Name, optional `span.mat-badge` als Zähler in den Tönen
   `--soft`, `--warn`, `--error`); die aktuelle trägt `is-active` und `aria-current="page"` und ist wie ein Reiter unterstrichen.
   Am Ende der Reihe `mat-views__tools`: „Ansicht speichern" (nur, wenn der Stand von der gespeicherten Ansicht abweicht), „Neue
   Ansicht" und „Ansichten" (verwalten). Jede Ansicht ist eine gewöhnliche Adresse der Listenseite: verlinkbar, übersteht ein Neuladen.
2. **Geändert.** Weicht Suche, Filter, Sortierung oder Spaltenwahl von der aktiven Ansicht ab, bekommt ihr Reiter `is-changed`
   (ein Punkt und für Screenreader das Wort „geändert"); „Ansicht speichern" ist dann ein Formular mit einem Knopf, das den Stand
   der Adresse an die App sendet. Ob etwas abweicht, entscheidet die App, nicht das Skript.
3. **Dialog „Neue Ansicht".** `dialog.mat-dialog` mit einem Formular: Name (Pflicht, höchstens 40 Zeichen), Schalter „Für alle
   sichtbar" (nur, wenn die App das anbietet), Schalter „Als Standard öffnen"; Knöpfe unter den Feldern: Speichern, Abbrechen
   (`DIALOG-04`). Der Stand der Liste reist als versteckte Felder mit (`Keep`, wie in `_MatToolbar`).
4. **Dialog „Ansichten".** Eine Zeilenliste (`mat-itemlist` mit `data-reorder`): je Ansicht Griff, Name, Vermerk („Standard",
   „für alle"), am Ende die Aktionen Umbenennen und Löschen (Löschen fragt mit `data-confirm` nach, `FORM-11`). Die Reihenfolge wird
   als versteckte Felder in der Reihenfolge des Dokuments gesendet (`name="order"`), eine fest vorgegebene Ansicht der App („Alle")
   hat keinen Griff und kein Löschen. Knöpfe: Übernehmen, Abbrechen.
5. **Dialog „Spalten".** Knopf `mat-toolbar__btn` „Spalten" in der Toolbar (bei den Dialog-Knöpfen, `LIST-03`), der einen Dialog mit
   einer Zeilenliste öffnet: je Spalte Griff, Kästchen (`name="cols"`, Wert = Schlüssel der Spalte) und Name. Die Hauptspalte ist
   fest (Kästchen aus, `disabled` mit einem versteckten Feld gleichen Werts). Die Reihenfolge der Kästchen im Dokument ist die
   Reihenfolge der Spalten; das Formular (GET) trägt sie in die Adresse (`cols=number,customer,total`). Knöpfe: Übernehmen,
   Abbrechen, Abstand, Zurücksetzen (`DIALOG-02`). Auf dem Telefon bestimmt die Wahl, welche Werte die Karte zeigt (`TABLE-02`).
6. **Schmal.** Die Reihe rollt in sich seitlich wie `.mat-tabs` und holt die aktuelle Ansicht ins Bild; unter 600 px zeigen die
   Werkzeuge nur ihr Symbol mit Namen für Screenreader. Trefferflächen 44 px auf Touch (`MOBILE-04`).
7. **Skript** (kleiner Abschnitt `views` in `matui.js` vor `init`): aktuelle Ansicht ins Bild rollen; nach `mat:reorder` in den
   beiden Dialogen nichts weiter (die Reihenfolge steckt im Dokument); beim Öffnen von „Neue Ansicht" den Namen fokussieren.
   Kein eigener Zustand, kein Speichern im Browser.
8. **Razor-Helfer** (`src/MatUi`, Namensraum `MatUi.Razor`): Partials `_MatViews` (Modell `SavedViewsModel`: `Id`, `Label`,
   `Items` als `SavedView(Key, Label, Url, Count, Tone, Active, Changed, Fixed, Shared, IsDefault)`, `SaveAction`, `CreateAction`,
   `ManageAction`, `CanShare`, `Keep`) und `_MatColumns` (Modell `ColumnsModel`: `Id`, `Action`, `Columns` als
   `ColumnChoice(Key, Label, Visible, Fixed)`, `ResetUrl`, `Keep`); `ToolbarModel` bekommt `ColumnsDialogId` (ist es gesetzt,
   zeichnet `_MatToolbar` den Knopf „Spalten"; sonst bleibt sein Markup Byte für Byte gleich). `ListQuery.Columns(request, allowed,
   defaults)` liest `cols` und lässt nur bekannte Schlüssel durch. Alle Wörter kommen aus `UiTexts` (de, en), Schlüssel `Views.*`
   und `Columns.*`.
9. **Katalog und Niederschrift.** Einträge `views` und `columns` in `ListComponents.cs` (Gruppe „Lists and data") mit Beispielen
   (Reihe mit Zählern, geänderte Ansicht, die drei Dialoge), Marke in `ContextPages.cs` und die Reihe in der Liste der Beispiel-App
   (`/Preview?view=list&views=1`), Absatz im Muster `list` von `PatternCatalog.cs`. Neue Regel im Bereich LIST (nächste freie
   Nummer, heute `LIST-19`, Stufe May, Quelle `Design`): gespeicherte Ansichten stehen als Reihe über der Toolbar, jede ist ein
   Link, Spalten wählt ein Dialog; `LIST-05` nennt die Reihe als erstes Glied der Reihenfolge. Zeilen in `RuleChangeEntries.cs`
   (`Add` für die neue, `Chg` für `LIST-05`), Kopf von `matui.js`, `docs/RAZOR.md` (Tabelle „What is in it"), `docs/ADOPTING.md`,
   `CHANGELOG.md` unter „Unreleased", Karte in `CLAUDE.md`.

### Schnittstellen

| | |
|---|---|
| Klassen | `mat-views`, `mat-views__list`, `__item`, `__tools`, `__save`, `__add`, `__manage`; Zustände `is-active`, `is-changed`; im Dialog die vorhandenen `mat-dialog`, `mat-itemlist`, `mat-item`, `mat-item__handle`, `mat-check` |
| Attribute | `data-views` (an `nav`), `data-reorder` und `data-item-key` (vorhanden), `data-dialog-open` (vorhanden) |
| Was die App empfängt | „Ansicht speichern": POST an `SaveAction` mit `view=<Key>` und dem Stand der Adresse; „Neue Ansicht": POST an `CreateAction` mit `name`, `shared`, `default` und dem Stand; „Ansichten": POST an `ManageAction` mit `order` (mehrfach), `rename[<Key>]`, `delete` (mehrfach); „Spalten": GET mit `cols` |
| Skript-API | `MatUi.views.init(root)`; keine Ereignisse außer dem vorhandenen `mat:reorder` |
| Texte | `UiTexts`: `Views.Label` „Ansichten", `Views.Save` „Ansicht speichern", `Views.New` „Neue Ansicht", `Views.Manage`, `Views.Name`, `Views.Shared` „Für alle sichtbar", `Views.Default` „Als Standard öffnen", `Views.Changed` „geändert", `Columns.Title` „Spalten", `Columns.Fixed`, `Columns.Reset` (jeweils de und en) |
| Eigenschaften | `--mat-views-gap`; eine `@prop`-Zeile, Gruppe `views` in `ComponentProperties.Components` |

## Nicht im Umfang

- Ablage der Ansichten je Person (Tabelle, Dienste, Rechte) und die Listenseiten in MatBiz: K-12 (nutzt diesen Baustein, wenn er da ist).
- Filter und Sortierung selbst: bleiben die Dialoge der Toolbar (`_MatToolbar`). Gruppieren, Summenzeilen, Spaltenbreiten ziehen,
  Spalten per Ziehen im Tabellenkopf ordnen: nicht in dieser Version.
- Der Schalter Liste/Galerie (`ViewOption`, `mat-toolbar__views`, `LIST-10`): bleibt, wie er ist.
- Ansichten im Desktop-Client: D-04 und D-05 mit den Bausteinen aus U-05.

## Fertig, wenn

- [ ] Neuer Test `ViewsTests`: Katalogeinträge und Regel; die Reihe ist ein `nav` mit Namen, jede Ansicht ein Link, genau eine
      trägt `aria-current`; die Dialoge haben ihre Knöpfe in der Reihenfolge von `DIALOG-02`/`DIALOG-04`; das Löschen hat `data-confirm`.
- [ ] `RazorKitGoldenTests` hat die neuen Szenen `views`, `views-changed`, `columns` (je `.de.html` und `.en.html`, mit
      `MATUI_GOLDEN_WRITE=1` geschrieben und angesehen); **alle bisherigen Golden-Dateien sind unverändert**, auch `toolbar-full` und `toolbar-plain`.
- [ ] `RazorKitTests` (jede Klasse der Helfer ist eine Klasse des Toolkits) und `RazorKitTextsTests` (jeder Schlüssel in beiden Sprachen) sind grün.
- [ ] Test für `ListQuery.Columns`: unbekannte Schlüssel fallen weg, die feste Spalte bleibt, leer ergibt die Vorgabe, Reihenfolge bleibt.
- [ ] `RuleChangesTests`, `MarkupContractTests`, `ScriptTests`, `TouchTargetTests`, `ComponentPropertiesTests`, `ToolkitCssTests`,
      `ScheduleTests` und `BlankNeutralityTests` sind grün.
- [ ] Browser-Prüfung, neuer Block „Views" in `tests/e2e/run.js`: ein Klick auf eine Ansicht lädt ihre Adresse; „Spalten": eine
      Spalte abwählen und zwei tauschen (Griff mit Leertaste und Pfeiltasten) ergibt `cols` in der neuen Reihenfolge; bei 390 px
      rollt die Reihe in sich, die Seite nicht; `touch-audit.js` meldet nichts außerhalb der Erlaubnisliste.
- [ ] Hell, dunkel und Look `airy` angesehen; `dotnet build MatDesign.slnx` ohne Warnung, `dotnet test` grün; Zeile in `CHANGELOG.md`.

## Hinweise

- **Zwei Dinge heißen „View".** `ToolbarModel.Views`, `ViewOption` und `mat-toolbar__views` sind der Schalter Liste/Galerie. Die
  neuen Typen heißen darum `SavedView…`, der Block `mat-views`. Nichts Vorhandenes umbenennen: das wäre ein „Breaking" mit „Migration".
- Die deutschen Golden-Dateien halten fest, was MatCloud und seine Module heute zeichnen. Ein neues, nicht gesetztes Feld im
  `ToolbarModel` darf an ihnen kein Byte ändern; `Choice` hat in 0.18.1 gezeigt, dass auch eine geänderte Signatur (Konstruktor,
  `Deconstruct`) Bibliotheken bricht, die gegen eine ältere Version gebaut sind: neue Eigenschaften mit `init`, keine neuen Pflichtparameter.
- Der Stil gehört in `matui.lists.css` hinter den Abschnitt „Tabs", auf jeden Fall vor `/* ---- Lists of rows (LIST-15)`
  (`ItemListTests`, `TreeViewTests` und `ScheduleTests` schneiden die Abschnitte dahinter an ihren Überschriften aus); nichts davon
  nach `matui-razor.css`, denn auch Apps ohne .NET sollen die Reihe zeichnen können.
- Der Platz „vor `init`" in `matui.js` liegt in Ausschnitten, die `FileUploadTests`, `SearchControlTests`, `WizardTests` und
  `AppMenuTests` lesen: dort kein `/*`, `.style.`, `innerHTML`, `insertAdjacentHTML`, `outerHTML`, `'*'`.
- U-03 und U-04 legen beide eine Regel im Bereich LIST an: wer zuerst nach `dev` kommt, nimmt `LIST-19`, das andere Paket die
  nächste freie Nummer (`RuleValidator.NextId`). Beide ändern `matui.lists.css`, den Kopf von `matui.js` und `CHANGELOG.md`: vor dem
  Zusammenführen auf den Stand von `dev` setzen.
- Entscheidung des Inhabers (README des Neubaus, Entscheidung 5): neue Bausteine in MatUi; der Plan rechnet mit Ja.
- Browser-Prüfungen gegen eine nativ gestartete Seite (`MATDESIGN_DATA=<leerer Ordner> dotnet run --project src/MatDesign.Web
  --no-build --urls http://localhost:8189`), nicht gegen Docker Desktop; Playwright nur mit der eigenen Headless-Shell.
- Version: Branch `wp/U-04-matui-views` von `origin/dev`, zusammenführen nach `dev`. Nur „Unreleased" schreiben; `node tools/bump.js
  minor` und der Push der neuen Nummer (er veröffentlicht das NuGet-Paket) brauchen ein Ja des Inhabers. Den `status` im Kopf führt
  das Repo MatBiz (Branch `next`). Commits unter dem Namen des Inhabers, ohne Zusatzzeilen.

## Umsetzung

- Fertig am 23.12.2026 mit MatUi 0.20.0 (MatDesign `dev`, 17e94ee).
