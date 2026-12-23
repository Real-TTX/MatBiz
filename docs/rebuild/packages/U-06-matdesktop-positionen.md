---
id: U-06
title: MatDesktop: Liste mit Detail
phase: U
lane: matdesktop
repo: MatDesign
size: S
depends: [U-05]
status: fertig
---

# U-06 · MatDesktop: Liste mit Detail

> **Gekürzt (Entscheidung des Inhabers, 22.12.2026).** `MatLineEditor` (Sitzungen 1 und 2) entfällt: Positionen werden auch im Client
> nicht in der Tabelle bearbeitet, jede hat ihre eigene Seite (D-06). Gebaut wird nur Sitzung 3 ohne ihre Teile zum Raster:
> `MatMasterDetail`, Bilder, Niederschrift. Alles, was unten `MatLineEditor` betrifft, gilt nicht mehr.

## Ziel

MatDesktop bekommt die beiden Bausteine, mit denen der Client mehr kann als der Browser: `MatLineEditor`, ein Raster für
Belegpositionen, das ganz mit der Tastatur bedient wird, und `MatMasterDetail`, eine Liste mit Detailspalte daneben. Beide sind frei
von Fachlogik: Spalten, Werte und Summen gibt das Programm vor. MatBizDesktop braucht sie für Belege (D-06) und für jede Liste mit
Vorschau (D-05, D-07).

## Vorher lesen

- Dieses Paket ändert das Repo **MatDesign** (`src/MatDesktop`, `tests/MatDesktop.Tests`): eigener Worktree von `origin/dev`, auf
  dem Stand **nach U-05** (dessen `MatActionBar`, `MatIconLabel`, `MatInfoBar`, `MatTone` und Texte in `MatText` werden benutzt).
- `CLAUDE.md` von MatDesign (Absatz „MatDesktop", Karte, „Git"), `docs/DESKTOP.md` 1a, 2 und 6, `src/MatDesktop/README.md`, Paket U-05.
- Regeln in `src/MatDesign.Core/RuleBook.cs`: `DESK-02`, `DESK-07` (alles mit der Tastatur, das Programm sagt wie), `DESK-08`,
  `DESK-09`, `COLOR-04`, `COLOR-08`, `TABLE-01`, `FORM-03`, `A11Y-01`, `A11Y-03`; die Regeln aus U-05 (`DESK-12`, `DESK-13`).
- Vorlage in MatBillDesktop (lokaler Ordner `Development/ThixBill`, veraltet; `git -C …/ThixBill show
  origin/dev:src/MatBill/Controls/LineEditor.cs`, Stand `99c9638`): `LineEditor` mit `LineRow` (Spalten `*,90,100,120,80,120,Auto`,
  Felder Bezeichnung, Beschreibung, Menge, Einheit, Einzelpreis, Steuersatz, Gesamt; Knöpfe hoch, runter, entfernen;
  `SetLines`, `AddLine`, `IsReadOnly`, Summenblock `TotalRow`). Sie ist an `DocumentLine` aus `MatBill.Domain` gebunden, rechnet
  selbst und kennt keine Tastenkürzel: übernommen wird der Aufbau, nicht die Bindung. Ihr Test: `tests/MatBill.UiTests/WindowTests.cs`
  (um Zeile 129, `form.LineEditor.Rows`).
- Das Gegenstück im Web ist U-02 (`mat-lines`): dieselben Tasten, dieselben Wörter. Zeichnung der Liste mit Detail:
  `docs/rebuild/mockups/08-desktop-windows.html` und `09-desktop-mac.html` (rechte Spalte: Art und Nummer, Knopf „Öffnen",
  Vorschaukarte, Fakten, Belegkette). Ein Mockup des Positionen-Rasters gibt es noch nicht.

## Umfang

**Sitzung 1: `MatLineEditor` – Aufbau, Werte, Knöpfe.**

1. `MatLineEditorModel.cs` (nur `System`): `MatLineColumn(Key, Header, Width, Kind, AlignRight, IsReadOnly)` mit
   `MatLineColumnKind` (`Text`, `Number`, `Choice`, `Picker`, `Computed`), `MatLine` (eine Position: `Id`, Zellentexte je Schlüssel,
   `Detail` als mehrzeiliger Text unter der Hauptzeile, `Tag` für das Objekt des Programms), `MatLineTotal(Label, Value, IsStrong)`.
2. `Controls/MatLineEditor.cs`: `Columns` (vom Programm gesetzt), `SetLines(lines)`, `Lines`, `AddLine(line, index?)`,
   `RemoveLine(line)`, `MoveLine(line, to)`, `SetCell(line, key, text)`, `SetError(line, key, message)` und `ClearErrors()`,
   `SetTotals(totals)`, `IsReadOnly`, `ShowDetail` (zweite Zeile an oder aus), `Focus(line, key)`. Eine leere Liste zeigt genau eine
   leere Zeile (wie die Vorlage); `AddLine` in eine einzige leere Zeile ersetzt sie.
3. Ereignisse: `CellChanged(line, key)` nach jeder Eingabe, `CellCommitted(line, key)` beim Verlassen der Zelle,
   `LinesChanged(reason)` mit `Added`, `Removed`, `Moved`, `Edited`. Das Programm rechnet in seiner Geschäftslogik und schreibt
   errechnete Zellen (`Computed`) und die Summen zurück; das Raster rechnet nichts und liest keine Zahlen.
4. Zeichnung: Kopfzeile in 12 px halbfett gedämpft, Zeilen mit Haarlinie, Zahlen rechtsbündig, Felder 34 px hoch; am Zeilenende die
   Symbol-Knöpfe hoch, runter, entfernen (mit Namen und Tooltip samt Kürzel, `DESK-07`); darunter „Position hinzufügen" und ein Platz
   für weitere Knöpfe des Programms (`Actions`, z. B. „Aus Artikeln …"), rechts der Summenblock. Ein Fehler tönt die Zelle und steht
   unter der Zeile. Farben nur über `Mat.<Token>`, Control-Themes in `Themes/Controls.axaml`.

**Sitzung 2: Tastatur, Auswahlzelle, Rückgängig.**

5. Tasten, in jeder Zelle gleich: Tab und Umschalt+Tab von Zelle zu Zelle (auch über Zeilen); Eingabe in dieselbe Spalte der
   nächsten Zeile, in der letzten Zeile entsteht eine neue; Pfeil hoch und runter wechseln die Zeile (nicht im mehrzeiligen Text);
   Strg+Eingabe fügt darunter ein; Strg+Entf entfernt die Zeile; Alt+Pfeil hoch oder runter verschiebt sie; Escape stellt den Wert
   der Zelle wieder her; F4 öffnet die Auswahl. Auf macOS ⌘ statt Strg. Eine Fußzeile unter dem Raster nennt die Tasten
   (`DESK-07`); sie lässt sich mit `ShowKeys` abschalten.
6. Auswahlzelle (`Picker`): `SuggestAsync` am Raster (Zeile, Spaltenschlüssel, Text, `CancellationToken` → Liste von
   `MatLineSuggestion(Key, Title, Sub, Tag)`), Vorschläge unter der Zelle nach 200 ms Ruhe, Pfeiltasten und Eingabe wählen, Escape
   schließt; überholte Anfragen werden abgebrochen. Die Wahl meldet `SuggestionChosen(line, key, suggestion)`: das Programm setzt
   Text, Einheit, Preis und Steuerfall mit `SetCell`. Freitext bleibt erlaubt. `Choice` ist ein Auswahlfeld mit fester Liste je Spalte.
7. Entfernen fragt nicht, sondern zeigt eine Zeile „Position 3 entfernt · Rückgängig" (`MatInfoBar` aus U-05) und merkt sich die
   letzte entfernte Position; Strg+Z stellt sie an ihrer Stelle wieder her. Der Fokus geht auf die Zeile darüber.
8. Schreibgeschützt (`IsReadOnly`, festgeschriebener Beleg): keine Felder, keine Knöpfe, keine Tasten außer Pfeilen und Kopieren.

**Sitzung 3: `MatMasterDetail`, Bilder, Niederschrift.**

9. `Controls/MatMasterDetail.cs`: `Master` und `Detail` (je ein `Control`), `DetailWidth` (Vorgabe 420, mindestens 320),
   `IsDetailOpen`, `MinWidthForDetail` (Vorgabe 1100: ist der Platz schmaler, wird die Detailspalte nicht gezeichnet und
   `IsDetailAvailable` ist falsch – das Programm öffnet dann die eigene Seite). F6 wechselt den Fokus zwischen Liste und Detail,
   Escape schließt die Detailspalte; `DetailOpenChanged` für das Merken der Wahl. Die Detailspalte liegt auf `Mat.Surface2` mit
   einer Linie zur Liste, keine ziehbare Trennlinie.
10. `Controls/MatDetailPane.cs`: Kopf mit Art (gedämpft, 12 px), Titel (20 px), einem Hauptknopf rechts („Öffnen") und Schließen;
    darunter ein rollender Inhalt aus Abschnitten (`AddSection(title?, content)`). Für Fakten nimmt das Programm `MatFacts`.
    Die Detailspalte zeigt nur; bearbeitet wird auf der Seite, die „Öffnen" zeigt.
11. Texte in `MatText` (en, de): „Position hinzufügen" / „Add line", „Position {0}", „Position {0} entfernt", „Rückgängig", „Nach
    oben", „Nach unten", „Position entfernen", die Tastenzeile, „Details schließen", „Öffnen". Spaltenköpfe sind Sache des Programms.
12. Bilder: `GalleryTests` zeichnet `matdesktop-lines`, `-lines-error`, `-lines-readonly`, `-master-detail`, `-master-detail-narrow`
    je `-light` und `-dark` aus Beispieldaten; ansehen, die brauchbaren nach `wwwroot/img/desktop` mit Zeilen in `DesktopFigures.cs`.
13. Regeln: zwei neue im Bereich DESK (nächste freie Nummern, nach U-05 `DESK-14` und `DESK-15`, Quelle `Design`): „Positionen
    eines Belegs werden in einem Raster erfasst, das jede Taste aus dieser Liste kennt und sie nennt; es rechnet nicht" (mit der
    Tastenliste) und „Eine Liste darf eine Detailspalte neben sich haben: nur lesen, ab 1100 px, „Öffnen" führt zur Seite". Zeilen
    in `RuleChangeEntries.cs`, `docs/DESKTOP.md` (1a, 2), `src/MatDesktop/README.md` (Tabelle, Beispiel, Version), Karte in `CLAUDE.md`.
14. Version: `MatDesktopVersion` und `MatDesktopInfo.Version` auf die nächste Minor-Nummer (nach U-05 voraussichtlich 0.7.0).

### Schnittstellen

| | |
|---|---|
| Neue Dateien | `MatLineEditorModel.cs` (nur `System`; in `PLAIN` des Kopierwerkzeugs und in `SourceTests.AvaloniaFree`), `Controls/MatLineEditor.cs`, `Controls/MatMasterDetail.cs`, `Controls/MatDetailPane.cs` |
| Geändert | `MatText.cs`, `Themes/Controls.axaml`, `MatDesktop.csproj`, `MatDesktopInfo.cs`, `README.md`, `tools/matdesktop-copy.js` (nur die Liste `PLAIN`) |
| Tasten | Tab, Umschalt+Tab, Eingabe, Pfeil hoch/runter, Strg+Eingabe, Strg+Entf, Alt+Pfeil hoch/runter, Escape, F4, Strg+Z; F6 und Escape in der Liste mit Detail |
| Regeln | `DESK-14`, `DESK-15` (neu) |

## Nicht im Umfang

- Belegseiten in MatBizDesktop (Kontaktwahl, Steuerfall, Summen je Satz aus `MatBiz.Domain`, Speichern mit `revision`): D-06.
- Zahlen lesen und formatieren, Rundung, Steuer: Geschäftslogik des Programms (`MatBiz.Domain`, in MatBillDesktop `BillCells`).
- `LineEditor` in MatBillDesktop durch `MatLineEditor` ersetzen: eigener Schritt in dessen Repo (als Vorschlag anlegen).
- Belegkette als Zeitleiste, Vorschaubild des PDF, Drucken: D-06 und D-08. Navigation, Seitenrahmen, Tabelle: U-05.
  Spalten ausblenden, Zeilen per Maus ziehen, Einfügen als Block aus der Zwischenablage, Virtualisierung: nicht in dieser Version.

## Fertig, wenn

- [ ] Neuer Test `LineEditorModelTests` (ohne Fenster) und `LineEditorTests` (headless, `[AvaloniaFact]`): `SetLines` mit drei
      Positionen zeichnet drei Zeilen in der Spaltenfolge; eine leere Liste hat eine leere Zeile; `AddLine` ersetzt sie; `MoveLine`
      und `RemoveLine` melden `LinesChanged` mit dem richtigen Grund; `SetError` steht an der Zelle und verschwindet mit `ClearErrors`.
- [ ] Tastentest: fünf Positionen nur über Tasten erfassen (Text tippen, Tab, Eingabe); Eingabe in der letzten Zeile legt eine an;
      Alt+Pfeil verschiebt; Strg+Entf entfernt, Strg+Z stellt die Zeile mit allen Werten an ihrer Stelle wieder her; Escape stellt den Zellwert her.
- [ ] Auswahlzelle: ein langsames `SuggestAsync` (zwei Anfragen, die erste antwortet zuletzt) zeigt nur die Antwort der zweiten;
      Eingabe wählt und meldet `SuggestionChosen`; der Test hängt nicht (Zeitlimit, kein Warten auf dem UI-Kontext).
- [ ] Der Test aus MatBillDesktop ist sinngemäß übernommen: eine Zeile mit Menge 2 und Preis 100 meldet nach Eingabe `CellChanged`,
      und das Testprogramm schreibt „200,00" in die errechnete Zelle und „238,00" in die Summe (gerechnet wird im Test, nicht im Raster).
- [ ] `IsReadOnly`: keine Eingabefelder, keine Knöpfe, Strg+Entf tut nichts.
- [ ] Neuer Test `MasterDetailTests`: bei 1320 px ist die Detailspalte 420 breit, bei 1000 px nicht gezeichnet und
      `IsDetailAvailable` falsch; F6 wechselt den Fokus, Escape schließt und meldet `DetailOpenChanged`.
- [ ] `SourceTests` (keine wörtliche Farbe, beide Sprachen, kein Programmname, `PLAIN`-Liste, Version), `ThemeTests` (Ressourcen
      hell und dunkel, Themes ohne Warnung) und `CopyToolTests` sind grün.
- [ ] Die neuen Bilder aus `GalleryTests` sind angesehen (hell und dunkel); `DesktopPagesTests` und `RuleChangesTests` sind grün;
      `dotnet build MatDesign.slnx` ohne Warnung, `dotnet test` grün; README und `docs/DESKTOP.md` zeigen je ein Codebeispiel.

## Hinweise

- **Web und Desktop haben dieselben Tasten.** Ändert U-02 seine Liste, zieht dieses Paket nach (und umgekehrt); die Wörter
  („Position hinzufügen", „Rückgängig") sind dieselben wie in `LN_TEXT` von MatUi.
- Das Raster kennt keine Zahl. Die Vorlage markiert unlesbare Beträge selbst (`BillCells.Parse`); hier prüft das Programm bei
  `CellCommitted` und ruft `SetError`. So bleibt die Rechenregel an einer Stelle (ARCHITECTURE 5.2).
- Avalonia: ein Control hat nie zwei Eltern (beim Verschieben erst entfernen, dann einfügen); Vorschläge als `Popup` am Feld.
  Headless-Tests hängen bei einem toten Dispatcher-Kontext oder einer statischen `SemaphoreSlim` über dem UI-Kontext
  (research/05, Abschnitt 7): asynchrone Quellen im Test mit `TaskCompletionSource` steuern.
- Strg+Z gilt für die zuletzt entfernte Position; im Textfeld behält es seine übliche Bedeutung, solange dort etwas rückgängig
  zu machen ist. Tasten, die das Fenster selbst belegt (Strg+B faltet das Menü), bleiben beim Fenster.
- Branch `wp/U-06-matdesktop-positionen` von `origin/dev` nach U-05; nach jeder Sitzung grün nach `dev`, die Versionsnummer steigt
  einmal mit Sitzung 3. Den `status` im Kopf führt das Repo MatBiz (Branch `next`). Commits unter dem Namen des Inhabers, ohne Zusatzzeilen.
