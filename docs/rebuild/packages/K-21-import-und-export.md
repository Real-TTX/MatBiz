---
id: K-21
title: Import und Export
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-12]
status: in-arbeit
---

# K-21 · Import und Export

## Ziel

Jedes Modul kann seine Datensätze als CSV hergeben und aus CSV annehmen, ohne selbst Dateien zu lesen: Es meldet ein Importziel und eine
Exportquelle an, der Kern liefert Hochladen, Spaltenzuordnung, Probelauf, Import, Fehlerliste und den Export aus jeder Liste. Ein Import
geht Zeile für Zeile durch die Regeln des Moduls (dieselben Dienste wie Seite und API), ein Export zeigt nur, was die Person sehen darf.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3 (Schichten), 4.2 (ausgeschaltete Module) und 10 (wird übernommen: CSV-Import und -Export).
- Branch `gen2`: `src/MatBiz.Sdk/Contracts/Transfer.cs` (`ImportField`, `ImportRowResult`, `IImportTarget`, `IExportSource`, `ImportValue` mit
  `TryDecimal`, `TryInt`, `TryEnum`, `TryBool`: Zahlen in deutscher und internationaler Schreibweise, Ja/Nein wie in einer Tabelle).
- Branch `gen2`: `src/Modules/MatBiz.Modules.Transfer/Services/Csv.cs` (Trennzeichen `;`, `,` oder Tabulator aus der ersten Zeile, Anführungszeichen,
  Zeilenumbruch in der Zelle, UTF-8 mit oder ohne BOM, sonst Windows-1252; geschrieben wird mit Semikolon und BOM, Zellen werden gegen
  Formeln entschärft) und `Services/TransferService.cs` (`UploadAsync`, `AutoMap`, `CheckAsync`, `RunAsync`, `ImportFileAsync`,
  `ErrorReportAsync`, `ExportAsync`, `TransferStore`, Grenzen `MaxRows` 10 000 und `MaxBytes` 10 MB).
- Branch `gen2`: `Data/TransferDbContext.cs` (`ImportJob`, `ImportJobError`), die Seiten `Areas/transfer/Pages/Index`, `Import`, `Job`,
  `Api/TransferApi.cs` und die Tests `tests/MatBiz.Tests/Platform/CsvTests.cs` und `tests/MatBiz.Tests/Integration/TransferTests.cs`.
- K-12: `ListRequest` und die Toolbar der Listen; der Export einer Liste nimmt genau die Abfrage, die die Liste zeigt.

## Umfang

1. **Reine Teile** nach `src/MatBiz.Domain/Transfer/`: `Csv` (`Read`, `Write`, `Cell`), `CsvTable`, `ImportValue`, `ColumnMatch.AutoMap(fields,
   headers)` (Kopfzeile gleich Name, Bezeichnung oder Alias, ohne Rücksicht auf Groß- und Kleinschreibung, Leerzeichen und Striche).
2. **Verträge für Module** in `src/MatBiz.Kernel/Transfer/` (unten). Ein Modul meldet Ziele und Quellen in seiner Dienstregistrierung an
   (prüfen: Weg dafür aus K-05); Ziele und Quellen eines ausgeschalteten Moduls gibt es nicht.
3. **Daten und Dienst** `ITransfers` im Kern mit Migration; die hochgeladene Datei liegt bis zum Import unter `{data}/tmp/import` mit einem
   Schlüssel, den der Server erfindet (Port von `TransferStore`), und wird danach oder nach sieben Tagen gelöscht.
4. **Import in drei Schritten** als Seiten: `/transfer/import?type=` (Ziel wählen, Datei hochladen; die Seite nennt die Felder des Ziels
   und bietet eine leere Vorlage zum Herunterladen), `/transfer/job?id=` (Zuordnung je Feld als Auswahl der Spalte, vorbelegt durch
   `AutoMap`; „Prüfen" fährt jede Zeile durch `ValidateAsync` und speichert nichts; die Seite zeigt gültige und ungültige Zeilen und die
   ersten 100 Fehler mit Zeile, Feld und Meldung; „Importieren" legt an, was besteht, und listet den Rest; „Fehler als CSV" lädt die
   Fehlerliste) und `/transfer` (Übersicht: Ziele und Quellen je Modul, letzte Importe mit Zustand).
5. **Export:** `/transfer/export?type=` liefert die Quelle als CSV; aus einer Liste kommt die Abfrage der Liste mit (Filter, Suche,
   Sortierung, ohne Seitengrenze). Dafür bekommt die Toolbar aus K-12 eine Aktion „Exportieren", die erscheint, wenn die Seite den Typ
   ihrer Quelle nennt und die Person beide Rechte hat (prüfen: Erweiterungsstelle der Toolbar in K-12).
6. **API** `TransferApi.Map(RouteGroupBuilder api)` in `src/MatBiz.Web/Api/Kernel/TransferApi.cs`; Texte in `transfer.de.json`, `transfer.en.json`.

### Daten

Schema `kernel`, `internal`, Spalten aus ARCHITECTURE 5.1.

- `ImportJob`: `Target` (z. B. `contacts.contacts`), `FileName` (bereinigt, höchstens 255), `StorageKey?`, `Status` (`Uploaded`, `Checked`,
  `Running`, `Completed`, `Failed`), `Headers` und `Mapping` (jsonb), `Rows`, `Valid`, `Invalid`, `Imported`, `Failed`, `CompletedAt?`.
- `ImportJobError`: `ImportJobId`, `Line`, `Field?`, `Message` (höchstens 500); kein Audit; die Fehler eines Probelaufs ersetzen die des
  vorigen. Je Lauf werden höchstens 1000 Fehler gespeichert, gezählt wird weiter.

### Dienste (Business)

DTOs in `src/MatBiz.Contracts/Transfer/`.

- `IImportTarget` (Naht): `Type` (`<modul>.<plural>`), `LabelKey`, `Module`, `Permission` (das Schreibrecht des Moduls), `Fields` als
  `ImportField(Name, LabelKey, Required, HintKey?, Aliases)`, `ValidateAsync(row, ct)` und `ImportAsync(row, ct)` → `ImportRowResult(Guid? Id,
  Errors)`. `row` ist `IReadOnlyDictionary<string, string?>` nach Feldnamen. Die Umsetzung ruft den Dienst des Moduls, nie dessen Daten.
- `IExportSource` (Naht): `Type`, `LabelKey`, `Module`, `Permission` (ein eigenes Exportrecht des Moduls, z. B. `contacts.export`),
  `Columns`, `RowsAsync(ListRequest? query, ct)` → `IAsyncEnumerable<IReadOnlyList<string?>>`; die Quelle lässt weg, was die Person nicht
  sehen darf (in Generation 2: der Einkaufspreis).
- `ITransfers`: `TargetsAsync(ct)`, `SourcesAsync(ct)` (nur erlaubte, nur eingeschaltete Module); `UploadAsync(string type, FileUpload file, ct)`
  → `ImportJobDto` oder Fehler (`too_large`, `too_many_rows`, `empty`, `not_csv`); `CheckAsync(Guid jobId, IReadOnlyDictionary<string, int>
  mapping, ct)`; `RunAsync(Guid jobId, ct)`; `ImportFileAsync(string type, Stream content, bool dryRun, ct)` → `ImportSummaryDto(Rows, Valid,
  Invalid, Imported, Failed, Errors)`; `ErrorReportAsync(Guid jobId, ct)`; `JobsAsync(ListRequest, ct)`; `FindAsync(Guid jobId, ct)`;
  `ExportAsync(string type, ListRequest? query, ct)` → `FileContent`; `TemplateAsync(string type, ct)` → leere Datei mit den Kopfzeilen.

### Schnittstellen

| | |
|---|---|
| Seiten | `/transfer`, `/transfer/import`, `/transfer/job`, `/transfer/export` (Download) |
| API | `GET /api/apps/v1/transfer/targets`, `POST /api/apps/v1/transfer/imports/{type}?dryRun=true` (multipart, Feld `file`) → `ImportSummaryDto`, `GET /api/apps/v1/transfer/sources`, `GET /api/apps/v1/transfer/exports/{type}` (CSV, nimmt die Parameter von `ListRequest`) |
| Rechte | „Importieren" und „Exportieren" als Kernrechte `kernel.transfer.import` und `kernel.transfer.export` (Konstanten in `KernelRights`; in Generation 2 `transfer.import`, `transfer.export`), dazu immer das Recht des Ziels oder der Quelle |
| Ereignisse | `kernel.import.completed` (veröffentlicht; Nutzlast: Auftrag, Ziel, Dateiname, Zeilen, importiert, gescheitert). Jeder angelegte Datensatz löst die Ereignisse seines Moduls aus |
| Einstellungen | `Transfer:MaxRows` (10 000), `Transfer:MaxSizeMb` (10) als Konfiguration |
| Erweiterungspunkte | `IImportTarget`, `IExportSource` (Module) |

## Nicht im Umfang

- Die Ziele und Quellen der Module: Kontakte (V-01), Artikel (V-02), Preislisten (E-15) und alle weiteren im jeweiligen Modulpaket. Dieses
  Paket liefert ein Testziel und eine Testquelle im Testprojekt.
- Vorhandene Datensätze über einen Schlüssel aktualisieren (Artikelnummer, Kundennummer): Der Import legt an, wie in Generation 2. Das
  Aktualisieren baut P-03; `ImportRowResult` und die Zuordnung lassen dafür Platz.
- DATEV-Export (S-02), Export für den Prüfer (S-03), Datenübernahme aus MatBill und Generation 2 (X-06), Sicherung (K-19).
- Excel-Dateien (`.xlsx`), Import von Belegen mit Positionen, geplante Importe aus einem Ordner.
- Gespeicherte Ansichten und Spaltenwahl der Listen (K-12, U-04): Der Export nimmt die Spalten der Quelle, nicht die der Ansicht.

## Fertig, wenn

- [ ] `CsvTests` (Port, in den Domain-Tests): `A_spreadsheet_file_with_semicolons_quotes_and_line_breaks_is_read`,
      `Commas_and_windows_1252_are_understood`, `Written_cells_cannot_become_formulas`,
      `Numbers_are_read_in_german_and_international_writing`, `Columns_are_matched_by_name_label_or_alias`; neu:
      `A_negative_number_is_written_as_a_number`.
- [ ] `TransferTests` (Port, gegen PostgreSQL, mit Testziel und Testquelle): `A_file_is_checked_then_imported_through_the_rules_of_the_module`,
      `The_pages_go_upload_mapping_check_import`, `Targets_and_sources_need_their_own_rights`.
- [ ] Neu: `The_test_run_saves_nothing`, `A_row_that_fails_does_not_stop_the_others`, `A_file_beyond_the_limits_is_refused_and_leaves_nothing_behind`,
      `Targets_of_a_module_that_is_off_are_gone`, `An_export_from_a_list_follows_its_filter_and_sorting`,
      `Another_company_never_sees_the_job_or_the_file`.
- [ ] Der Probelauf über die API (`dryRun=true`) und der über die Seite liefern dieselben Zahlen (Test).
- [ ] Die Fehlerliste als CSV nennt Zeile, Spalte und Meldung in der Sprache der Person; die Zeilennummer ist die der Datei (Kopfzeile = 1).
- [ ] Nach einem Import und nach sieben Tagen liegt keine hochgeladene Datei mehr unter `{data}/tmp/import` (Test mit gestellter Uhr).
- [ ] Ende zu Ende (`tests/e2e`): Datei hochladen, Zuordnung ändern, prüfen, importieren, aus der Liste exportieren und die Datei wieder
      einlesen. Die drei Seiten sind bei 390 px bedienbar (Zuordnung als Liste aus Feld und Auswahl, keine breite Tabelle).
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- `Csv.Cell` aus Generation 2 stellt jeder Zelle, die mit `=`, `+`, `-` oder `@` beginnt, ein Hochkomma voran. Das trifft auch negative
  Zahlen (`-238,00`), die eine Tabelle dann als Text liest. Beim Port: Eine Zelle, die ganz eine Zahl ist, bleibt, wie sie ist.
- Ein Import ist nicht eine Transaktion: Jede Zeile wird für sich angelegt, weil sie durch den Dienst des Moduls geht und dessen
  Ereignisse auslöst. Deshalb der Probelauf davor und die Fehlerliste danach. `RunAsync` darf für einen Auftrag nur einmal laufen
  (Zustand `Running` per `ExecuteUpdate` setzen), sonst entstehen Datensätze doppelt.
- Große Dateien laufen in der Anfrage (höchstens 10 000 Zeilen). Ein Hintergrundlauf mit Fortschritt ist bewusst kein Teil dieses Pakets.
- Eigene Felder (K-10) gehören in `Fields` und `Columns` des Ziels und der Quelle; das Modul fragt sie beim Kern ab (prüfen: Helfer dafür
  aus K-10), dieses Paket kennt sie nicht.
- Bezeichnungen der Felder kommen als Textschlüssel und werden in der Sprache der Person gezeigt; für das Erkennen der Kopfzeilen gelten
  die Bezeichnungen in beiden Sprachen und die Aliase.
- Liegt K-15 schon vor, darf die hochgeladene Datei über `IFiles` mit dem Zweck `import` gehen statt über einen eigenen Ordner; an den
  Diensten ändert das nichts.
