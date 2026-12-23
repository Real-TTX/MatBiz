---
id: U-05
title: MatDesktop: Navigation mit Gruppen, Seitenrahmen, Tabelle, Formular
phase: U
lane: matdesktop
repo: MatDesign
size: L
depends: []
status: fertig
---

# U-05 · MatDesktop: Navigation mit Gruppen, Seitenrahmen, Tabelle, Formular

## Ziel

Was jede Desktop-App der Familie heute als eigene Kopie führt, wandert nach MatDesktop: eine Navigation, die aus Daten entsteht
(Gruppen, Zähler, Schiene), der Seitenrahmen, Tabelle, Toolbar, Pager, Knopfreihe, Formularfelder mit Fehlern am Feld und die
Zustands-Pille. MatBizDesktop baut damit zehn Module, ohne eine Zeile davon zu kopieren (D-04 bis D-07); die anderen Programme
können ihre Kopien später ablösen.

## Vorher lesen

- Dieses Paket ändert das Repo **MatDesign** (`src/MatDesktop`, `tests/MatDesktop.Tests`). Der Hauptordner `Development/MatDesign`
  ist veraltet und hat `src/MatDesktop` gar nicht: in einem eigenen Worktree von `origin/dev` arbeiten (Stand 13.12.2026: `631576c`,
  MatDesktop 0.5.3, Avalonia 11.3.22).
- `CLAUDE.md` von MatDesign: Absatz „MatDesktop" unter „Build / run / test", die Karte zu `src/MatDesktop` und `tests/MatDesktop.Tests`,
  „Git". `docs/DESKTOP.md` Abschnitte 1a, 2 und 6. `src/MatDesktop/README.md` („What is in it", „The main window", „Pictures", „Versions").
- Regeln in `src/MatDesign.Core/RuleBook.cs`: `DESK-02` (Tokens), `DESK-04` (Menü; Quelle `Owner`), `DESK-07` (Tastatur), `DESK-08`
  (Deutsch und Englisch), `DESK-09` (Symbole), `COLOR-04`, `COLOR-08`, und was die Seiten vom Web erben: `LIST-02`, `LIST-05` bis
  `LIST-07`, `LIST-11`, `FORM-01`, `FORM-03`, `TABLE-01`, `TABLE-03`, `SHELL-01`.
- Vorhanden in MatDesktop: `Controls/MatNav.cs` (`MatNav`, `MatNavItem`, `OpenWidth` 248, `NarrowWidth` 210, `RailWidth` 68),
  `Controls/MatSettingRow.cs` (darin auch `MatFormField`), `MatIcon.cs`, `MatResources.cs` (`Use`, `Themed`), `MatText.cs`, `Themes/Controls.axaml`.
- Die Kopien, die befördert werden, in MatBillDesktop (lokaler Ordner `Development/ThixBill`, veraltet; lesen mit
  `git -C …/ThixBill show origin/dev:src/MatBill/Controls/<Datei>`, Stand `99c9638`): `PageFrame.cs`, `InfoBar.cs`, `ActionBar.cs`,
  `ListToolbar.cs`, `DataTable.cs`, `Pager.cs`, `EntryList.cs`, `FormFields.cs`, `FormErrors.cs`, `StatePill.cs` (darin auch `Tone`,
  `Tones`, `StatTile`, `EmptyState`), `IconLabel.cs`, `Spinner.cs`, `BillSidebar.cs` (Vorbild für Gruppen und Fuß), Helfer in `src/MatBill/Ui.cs`.
- Zeichnung in MatBiz: `docs/rebuild/mockups/08-desktop-windows.html`, `09-desktop-mac.html` und ihre Bilder unter `png/`.

## Umfang

**Sitzung 1: Navigation aus Daten.**

1. `MatNavModel.cs` (nur `System`, wie `Ribbon/MatRibbonModel.cs`): `MatNavModel` mit `Sections`; `MatNavSection(Title?, Items)`
   (ohne Titel: die Einträge über der ersten Gruppe) und `MatNavEntry(Key, Icon, Label, Shortcut?, Badge?, BadgeTone, IsPrimaryAction?)`;
   dazu `Bottom` (Einträge unter der Linie, z. B. Verbindungen und Einstellungen) und `Problems()` (doppelte Schlüssel, leere Namen).
2. `MatNav` bekommt `Model` (setzen zeichnet neu, der aktuelle Eintrag bleibt über seinen Schlüssel gewählt), `CurrentKey`,
   `EntryInvoked` (Ereignis mit dem Schlüssel) und `SetBadge(key, count, tone)`. Gruppentitel sind gedämpfter Text in 12 px in
   Satzschreibung; ein Zähler steht rechts im Eintrag (`MatBadge`, bei `Tone.Danger` und `Tone.Warning` getönt). In der Schiene
   (68 px) wird ein Gruppentitel zur Linie, ein Zähler zum Punkt am Symbol, der Name zum Tooltip. Die bisherigen Mitglieder (`Items`,
   `Settings`, `ItemInvoked`, `Foot`, `UpdateVersion`, `FoldShortcut`) bleiben und verhalten sich wie zuvor.
3. Tastatur im Menü: Pfeil hoch und runter wandern durch die Einträge über Gruppen hinweg, Pos1 und Ende springen, Eingabe wählt.
   Screenreader hören Gruppe, Name und Zähler („Rechnungen, 3 überfällig" kommt als fertiger Text aus `MatNavEntry.BadgeName`).

**Sitzung 2: Seite und Liste.**

4. `MatPage` (aus `PageFrame`): Titel, Satz darunter, Meldungszeile, Knöpfe neben dem Titel, Toolbar über dem Inhalt, unten links die
   Aktionen, rechts der Pager; `ShowTools`, `SetToolbar`, `SetFooter`, `FormActions(save, back, delete, more)`, `FormBody(content, maxWidth = 760)`.
   Innenabstand 32/24/32/20, Titel im Stil `MatText.PageTitle`.
5. `MatInfoBar` (aus `InfoBar`, mit `MatInfoSeverity`), `MatActionBar` (aus `ActionBar`: Abstand 8, Trennung 32 vor „Löschen" über
   `MatActionBar.Separated`, Umbruch im schmalen Fenster), `MatIconLabel` (aus `IconLabel`), `MatSpinner` (aus `Spinner`), `MatEmptyState` (aus `EmptyState`).
6. `MatListToolbar` (aus `ListToolbar`): Suchfeld, `AddChoice`, `AddSwitch`, `AddItem`, Ereignis `Changed`, Höhe 34.
7. `MatTable<T>` (aus `DataTable<T>`): Karte mit Kopfzeile auf `Mat.Surface2`, virtualisierte Zeilen, `AddColumn(header, width, cell,
   alignRight)`, `TextCell`, neu `TwoLineCell(title, sub)` (Nummer mit Betreff wie im Mockup) und `NumberCell(text, isStrong)`
   (rechtsbündig; formatiert wird in der App); `SetItems(items, keyOf, selectFirst, preferredKey)`, `SelectedItem`, `SelectionChanged`,
   `ItemActivated` (Doppelklick, Eingabe), `EmptyText`. Gewählt ist Tönung mit Akzentlinie ringsum (`COLOR-08`).
8. `MatPager` (aus `Pager`): `Show(pageIndex, pageCount, totalCount, pageSize)`, `PageChanged`; `MatEntryList<T>` (aus `EntryList<T>`)
   fasst Toolbar, Tabelle und Pager für Listen zusammen, die ganz im Speicher liegen. Für Listen vom Server genügt Toolbar + Tabelle + Pager.
9. `MatStatePill` mit `MatTone` und `MatTones` (aus `StatePill`, `Tone`, `Tones`): Symbol und Wort auf der Tönung; nie Farbe allein.
   `MatStatTile` (aus `StatTile`) für Kennzahlen der Seite „Heute".

**Sitzung 3: Formular, Texte, Bilder, Niederschrift.**

10. `MatFormFields` (aus `FormFields` und `FormErrors`): `Add(field, label, content, hint, tab)`, `Register`, `Find`, `Clear`,
    `ShowError(field, message)` öffnet den Reiter des Felds und zeigt die Meldung am Feld; `Section`, `SwitchRow`, `Row`, `Pair`.
    Der Feldname ist ein `string`; MatDesktop kennt keine `BusinessException` und kein Programm der Familie.
11. Texte: jedes Wort, das die Bausteine selbst schreiben („Seite {0} von {1}", „{0}–{1} von {2}", „Keine Einträge", „Vorherige
    Seite", „Nächste Seite", „Suchen"), kommt aus `MatText` in Englisch und Deutsch; Zahlen in der Sprache des Programms. Die
    Vorlagen schreiben diese Sätze deutsch in den Code: das wird nicht übernommen.
12. Stile der Bausteine als Control-Themes in `Themes/Controls.axaml` (Schlüssel `MatTable`, `MatTableRow`, `MatPill`, `MatInfoBar` …),
    alle Farben über `Mat.<Token>`, Größen aus `MatTokens`. Die Helfer aus `Ui.cs`, die die Vorlagen brauchen (`Docked`, `Cell`,
    `IconTile`), werden interne Helfer von MatDesktop oder durch `MatResources` ersetzt; nichts verweist auf `MatBill`.
13. Bilder: `GalleryTests` zeichnet `matdesktop-pages-list`, `-pages-form`, `-nav-groups`, `-nav-rail` je `-light` und `-dark` aus
    festen Beispieldaten (ein Programm „Example", Rechner `ANNA-PC`); jedes ansehen, die brauchbaren nach
    `src/MatDesign.Web/wwwroot/img/desktop` mit je einer Zeile in `Services/DesktopFigures.cs`.
14. Regeln: zwei neue im Bereich DESK (nächste freie Nummern, heute `DESK-12` und `DESK-13`, Quelle `Design`): „Die Seiten eines
    Programms sind die Seiten des Webs: Rahmen, Toolbar über der Liste, Aktionen links darunter, Pager rechts, Formular mit Fehlern
    am Feld und Knöpfen darunter; Filter und Reihenfolge dürfen im Fenster Auswahlfelder der Toolbar sein" und „Ein Menü mit vielen
    Einträgen hat Gruppen und Zähler wie das Web-Menü; in der Schiene wird die Gruppe zur Linie, der Zähler zum Punkt". Zeilen in
    `RuleChangeEntries.cs` (`node tools/rule-hash.js DESK-12 "…" --kind Added`), `docs/DESKTOP.md` (Abschnitte 1a und 2),
    `src/MatDesktop/README.md` (Tabelle, Beispielcode, Abschnitt der neuen Version), Karte in `CLAUDE.md`.
15. Version: `MatDesktopVersion` in `MatDesktop.csproj` und `MatDesktopInfo.Version` auf die nächste Minor-Nummer (heute 0.6.0).

### Schnittstellen

| | |
|---|---|
| Neue Dateien | `MatNavModel.cs`, `Controls/MatPage.cs`, `MatInfoBar.cs`, `MatActionBar.cs`, `MatIconLabel.cs`, `MatSpinner.cs`, `MatEmptyState.cs`, `MatListToolbar.cs`, `MatTable.cs`, `MatPager.cs`, `MatEntryList.cs`, `MatStatePill.cs`, `MatFormFields.cs` (alle Namensraum `MatDesktop`) |
| Geändert | `Controls/MatNav.cs`, `MatText.cs`, `Themes/Controls.axaml`, `MatDesktop.csproj`, `MatDesktopInfo.cs`, `README.md` |
| Kopierwerkzeug | `tools/matdesktop-copy.js` nimmt neue Dateien von selbst mit; `MatNavModel.cs` kommt in dessen Liste `PLAIN` **und** in `SourceTests.AvaloniaFree` (der Test verlangt jede Datei ohne Avalonia in beiden) |
| Regeln | `DESK-12`, `DESK-13` (neu); `DESK-04` bleibt im Wortlaut |

## Nicht im Umfang

- Positionen-Raster und Liste mit Detail: U-06. Geräte-Anmeldung und Schlüsselablage: U-07.
- Die Kopien in MatBillDesktop, MatPaperDesktop und den anderen Programmen ablösen (auch `BillSidebar`): je Programm ein Vorschlag.
- Seitenleiste und Seiten von MatBizDesktop: D-04, D-05. `PageActions`, `Formats`, `BillCells`, `ChoiceCards` (`Pickers.cs`), `PaperView` bleiben in der App.
- Sortieren per Klick auf den Tabellenkopf, Mehrfachauswahl, Spalten ziehen, Kontextmenü, ein gemeinsamer `UpdateService`: nicht hier.

## Fertig, wenn

- [ ] Neuer Test `NavModelTests` (ohne Fenster): `Problems()` meldet doppelte Schlüssel; und headless (`[AvaloniaFact]`): ein Modell
      mit drei Gruppen zeichnet Titel und Zähler, `SetBadge` ändert den Zähler, gefaltet ist der Titel eine Linie und der Zähler ein
      Punkt, der aktuelle Eintrag bleibt nach neuem `Model` gewählt, Pfeiltasten wandern über Gruppen hinweg.
- [ ] `ThemeTests.The_menu_folds_to_a_rail_narrows_in_a_narrow_window_and_its_version_opens_about` und alle `Release…Tests` bleiben
      unverändert grün (ein Programm, das nur `Items` und `Settings` nutzt, sieht keinen Unterschied).
- [ ] Neuer Test `PageKitTests` (headless): Reihenfolge der Seite (Titel, Meldung, Toolbar, Inhalt, Aktionen links, Pager rechts);
      `MatActionBar` hält „Löschen" mit Abstand am Ende und bricht im schmalen Fenster um; `MatPager` zeigt „Seite 2 von 25" deutsch
      und „Page 2 of 25" englisch; `MatTable` wählt die bevorzugte Zeile, meldet Eingabe als `ItemActivated`, zeigt `EmptyText`.
- [ ] Neuer Test `FormFieldsTests`: `ShowError("ServerUrl", …)` öffnet den Reiter und zeigt die Meldung am Feld; `Clear` löscht sie
      (sinngemäß der Formularteil von `The_first_start_…_shows_errors_at_their_field` in `tests/MatBill.UiTests/WindowTests.cs`).
- [ ] `SourceTests` grün: keine wörtliche Farbe, jede Datei im Namensraum und ohne Namen eines Programms der Familie, beide Sprachen
      haben dieselben Texte, Version in Projekt und Code gleich, die Liste `PLAIN` stimmt.
- [ ] `ThemeTests` (jede Ressource hell und dunkel, jedes Control-Theme ohne Warnung) und `CopyToolTests` (die Kopie baut für sich) grün.
- [ ] `MATDESKTOP_SHOTS=<Ordner> dotnet test tests/MatDesktop.Tests --filter GalleryTests` schreibt die neuen Bilder; sie sind
      angesehen (hell und dunkel, gegen `mockups/png/08-desktop-windows.png` gehalten) und `DesktopPagesTests` ist grün.
- [ ] `RuleChangesTests` grün; `docs/DESKTOP.md` und das README nennen jeden neuen Baustein mit einem Beispiel;
      `dotnet build MatDesign.slnx` ohne Warnung, `dotnet test` grün; `node tools/desktop.js` ändert keine Datei.

## Hinweise

- **Namen:** Alles heißt `Mat…`, ist `public` und liegt im Namensraum `MatDesktop`; so stößt die Kopie nicht mit dem eigenen
  `Controls/PageFrame` eines Programms zusammen, das noch nicht umgestellt hat. Eigene Tests haben die Vorlagen nicht: sie entstehen hier.
- `DESK-04` stammt vom Inhaber. Gruppen und Zähler folgen seinem ersten Satz („das Menü der Web-Shell", `SHELL-01`), darum eine neue
  Regel statt einer Änderung; wer `DESK-04` umschreibt, braucht sein Ja. `LIST-03` verbietet im Web Auswahlfelder in der Toolbar, die
  Programme haben sie dort: `DESK-12` schreibt das auf.
- Headless-Tests können hängen: kein `SynchronizationContext` des Dispatchers über Tests hinweg, keine statische `SemaphoreSlim`
  über den UI-Kontext warten (research/05, Abschnitt 7). Ein Control hat nie zwei Eltern: einmal bauen, Sichtbarkeit schalten.
- Ein fehlendes Symbol kommt zuerst in den Sprite (`node tools/icons.js`, dann `node tools/desktop.js`; mit Zeile in `CHANGELOG.md`).
- Branch `wp/U-05-matdesktop-bausteine` von `origin/dev`; nach jeder Sitzung grün nach `dev`, die Versionsnummer steigt einmal, mit
  Sitzung 3. Den `status` im Kopf führt das Repo MatBiz (Branch `next`). Commits unter dem Namen des Inhabers, ohne Zusatzzeilen.

## Umsetzung

- Fertig am 23.12.2026 mit MatDesktop 0.7.0 (MatDesign `dev`, 17e94ee).
