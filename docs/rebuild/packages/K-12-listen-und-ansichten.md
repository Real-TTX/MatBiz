---
id: K-12
title: Listen-Baukasten und gespeicherte Ansichten
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-11]
status: fertig
---

# K-12 · Listen-Baukasten und gespeicherte Ansichten

## Ziel

Jede Liste in MatBiz entsteht auf demselben Weg: Die Seite oder die API liest eine Anfrage (Suche, Filter, Sortierung, Seite), der Dienst
des Moduls wendet sie in der Datenbank an und gibt eine Seite von DTOs zurück, und die Seite zeichnet daraus Toolbar, Tabelle und Pager
mit den Helfern von MatUi. Kein `IQueryable` verlässt dabei die Geschäftsschicht. Dazu kommen gespeicherte Ansichten je Person: Filter,
Sortierung und Spaltenwahl unter einem Namen.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3 (kein `IQueryable` aus einem Dienst), 5.5 und 6 (Toolbar über jeder Liste, Pager unter der
  Tabelle, Filter und Sortierung als Dialoge, `mat-views` aus U-04).
- Branch `gen2`: `src/MatBiz.Sdk/Ui/ListBuilder.cs` (`ListSpec<T>`, `FilterSpec<T>`, `ListBuilder.RunAsync`: Reihenfolge Zählen, Suche,
  Filter, Sortierung, Seite), `src/MatBiz.Sdk/Ui/Lists.cs` (`TableModel.Of`, `TableColumn`, `RowAction`, `SqlLike.Contains`),
  `src/MatBiz.Sdk/Pages/Shared/_Table.cshtml`. Die Stelle, die abgelöst wird: `RunAsync` nimmt `IQueryable<T>` und `HttpRequest` in der Seite.
- MatDesign, Stand `origin/dev`: `docs/RAZOR.md` und `src/MatUi/Razor/ListModels.cs` (`ToolbarModel`, `FilterField`, `FilterOption`,
  `SortOption`, `PagerModel`, `EmptyStateModel`, `ListQuery`), Partials `_MatToolbar`, `_MatPager`, `_MatEmpty`, Helfer `<mat-table>`.
- Vorbild für eine dünne Seite: MatRoom, Stand `origin/dev`, `src/MatRoom/Pages/Projects/Index.cshtml.cs` (ruft nur `ProjectService.ListAsync`).
- Pakete U-04 (`mat-views`), K-10 (`ICustomFields.FiltersAsync`), K-11 (Rahmen).

## Umfang

1. **Verträge** in `src/MatBiz.Contracts/Lists/`: `ListRequest` (`Search`, `Filters` als Name → Wert, `Sort`, `Descending`, `Page`,
   `PageSize`, `Columns`) und `ListDefinitionDto` (was eine Liste anbietet: `Id`, Filter mit Optionen, Sortierungen, Vorgabe der
   Sortierung, Spalten mit Schlüssel, Titel und „von Haus aus sichtbar", Seitengröße). `PageResult<T>` (`Items`, `Total`, `Matching`,
   `Page`, `PageSize`) und `PageQuery` liegen schon dort (F-02) und werden genommen, nicht neu angelegt.
   Der Name `ListRequest` ist Absicht: `MatUi.Razor.ListQuery` gibt es schon, zwei Typen `ListQuery` in einer Seite wären mehrdeutig.
2. **Ausführen in der Geschäftsschicht** (`src/MatBiz.Kernel/Lists/`, Port von `ListBuilder.RunAsync` ohne `HttpRequest` und ohne
   Toolbar): `ListSpec<T>` beschreibt Suche, Filter (`FilterSpec<T>` mit `Apply`), Sortierungen und Spalten; `ListRunner.RunAsync(all,
   request, spec, select, ct)` zählt, wendet Suche und bekannte Filter an, sortiert, begrenzt die Seite (eine Seite hinter dem Ende wird
   die letzte; `PageSize` höchstens 200) und bildet mit `select` auf DTOs ab. `spec.Describe(texts)` liefert das `ListDefinitionDto`.
   `ListSpec<T>` und `IQueryable` bleiben im Dienst; die öffentliche Methode eines Moduls heißt `ListAsync(ListRequest)` →
   `PageResult<…Dto>` und `ListDefinitionAsync()` → `ListDefinitionDto`. Dazu `SqlLike.Contains` (Port: `%`, `_` und `\` maskiert).
3. **Lesen der Anfrage im Web** (`src/MatBiz.Web/Lists/`): `ListRequests.Read(HttpRequest, ListDefinitionDto)` liest `q`, `sort`, `dir`,
   `page`, `view` und je Filter seinen Namen; ein Wert, den die Liste nicht anbietet, wird verworfen. Für die API dieselbe Regel über
   `ListRequests.Read(HttpRequest, …)` in den Endpunkten; dort zusätzlich `pageSize`.
4. **Zeichnen:** `ListViews.Toolbar(definition, request, result, action)` → `ToolbarModel`, `ListViews.Pager(…)` → `PagerModel`,
   `ListViews.Empty(…)` → `EmptyStateModel` (erste Anlage oder „Filter zurücksetzen"), `BizTable.Of(…)` → Modell für die Partial
   `_BizTable.cshtml` (Port von `TableModel.Of` und `_Table.cshtml`: nur die gewählten Spalten, `td[data-label]` für die Kartenansicht
   am Telefon, Zeilenaktionen als Symbolknöpfe, `mat-num` für Zahlen). Eine Listenseite besteht danach aus vier Zeilen im Seitenmodell.
5. **Gespeicherte Ansichten:** Daten und Dienst wie unten. Über der Toolbar stehen die Ansichten der Person für diese Liste; der Verweis
   einer Ansicht trägt `?view=<AppId>`. Öffnet jemand eine Liste ohne jede Angabe, gilt seine Standardansicht. Angaben in der Adresse
   gehen einer Ansicht vor. „Ansicht speichern" führt auf die eigene Seite `/Views/Edit` (Name, Standard, Spalten mit Reihenfolge per
   `data-reorder`), `/Views` zeigt alle Ansichten der Person. Ist `mat-views` aus U-04 im eingebundenen MatUi vorhanden, zeichnet die
   Seite damit (prüfen: Markup und Version in U-04); sonst als Reihe `mat-chips` über der Toolbar.
6. **Eigene Felder als Filter:** Ist K-10 zusammengeführt, hängt `ListSpec<T>.WithCustomFields(recordType, column, fields)` die Filter
   aus `ICustomFields.FiltersAsync` an (über `CustomFieldQuery.Apply`).
7. **Vorführung:** Das Beispielmodul `sample` aus F-02 bekommt seine Liste auf diesem Weg: `SampleService.ListAsync(ListRequest)`, die
   Seite `/sample` und der Endpunkt `GET /api/apps/v1/sample/notes`; an ihnen hängen die Tests. API der Ansichten wie unten; Texte `lists.de.json` und `lists.en.json`.

### Daten

Schema `kernel`, Entität `internal`, Spalten aus ARCHITECTURE 5.1.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `SavedView` | `OwnerId` (Person), `ListId` (z. B. `contacts.contacts`, höchstens 80), `Name` (höchstens 80), `Query` (jsonb: `q`, Filter, `sort`, `dir`), `Columns` (text[], Reihenfolge = Anzeige), `IsDefault`, `SortOrder` | eindeutig (`CompanyId`, `OwnerId`, `ListId`, `Name`); höchstens eine Standardansicht je Person und Liste (Teilindex) |

### Dienste (Business)

- `ListRunner.RunAsync<T, TDto>(IQueryable<T> all, ListRequest request, ListSpec<T> spec, Expression<Func<T, TDto>> select, ct)` →
  `PageResult<TDto>`; nur innerhalb von `Business/` aufzurufen.
- `ListSpec<T>`: `Id`, `Search`, `Filters`, `Sorts`, `DefaultSort`, `DefaultDescending`, `PageSize` (Vorgabe 20), `Columns`; `Describe(…)`.
- `SavedViewService`: `ListAsync(listId)`, `AllAsync()`, `GetAsync(id)`, `SaveAsync(SavedViewInput)`, `DeleteAsync(id)`,
  `SetDefaultAsync(id)`, `ResolveAsync(listId, viewId)` → die Ansicht oder die Standardansicht oder nichts.
- DTOs: `ListRequest`, `ListDefinitionDto` (dazu `PageResult<T>` aus F-02), `FilterDefinitionDto`, `SortDefinitionDto`, `ColumnDefinitionDto`,
  `SavedViewDto`, `SavedViewInput`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Views`, `/Views/Edit`; Partial `_BizTable`; Listenseite `/sample` des Beispielmoduls |
| API | Regel für jede Liste: `GET /api/apps/v1/<modul>/<dinge>?q=&sort=&dir=&page=&pageSize=&<filter>=` antwortet mit `PageResult<T>`. Ansichten: `GET /api/apps/v1/views?list=`, `POST /api/apps/v1/views`, `PUT/DELETE /api/apps/v1/views/{id}` (als `ViewsApi.Map(RouteGroupBuilder)` in `src/MatBiz.Web/Api/Kernel/ViewsApi.cs`) |
| Rechte | keine eigenen: eine Ansicht gehört der Person; die Liste selbst prüft das Leserecht ihres Moduls |
| Ereignisse | keine |
| Erweiterungspunkte | `ListSpec<T>`, `ListRunner`, `ListRequests`, `ListViews`, `_BizTable` |

## Nicht im Umfang

- Der Baustein `mat-views` selbst: U-04. Liste mit Vorschau `mat-split`: U-03. Diagramme über Listen: U-01.
- Listen der Module: jedes Modulpaket (V-01 und folgende). Export einer Liste als CSV: K-21.
- Ansichten, die eine Firma für alle teilt, und Ansichten, die eine Branche mitbringt: kein Paket (als Vorschlag anlegen, wenn gebraucht).
- Mehrfachauswahl mit Sammelaktionen (`mat-bulk`): baut das Modul, das sie braucht.
- Abgleich für den Client (`GET changes`): K-16. Die Liste im Desktop-Client: U-05, D-05.

## Fertig, wenn

- [x] `ListRunnerTests` (Testentität, gegen PostgreSQL): `Search_filters_and_sort_combine`, `A_filter_value_the_list_does_not_offer_is_ignored`,
      `A_page_behind_the_end_becomes_the_last_page`, `The_page_size_is_capped_at_200`, `Total_counts_all_and_matching_counts_the_filtered`.
- [x] `SqlLikeTests.Percent_and_underscore_are_searched_as_text`.
- [x] `ListRequestsTests`: Lesen von `q`, `sort`, `dir`, `page` und Filtern; unbekannte Sortierung fällt auf die Vorgabe zurück.
- [x] `SavedViewTests`: `A_view_belongs_to_one_person_in_one_company`, `Only_one_view_per_list_is_the_default`,
      `The_default_view_applies_when_the_address_says_nothing`, `What_the_address_says_wins_over_the_view`,
      `A_column_the_list_no_longer_has_is_dropped`.
- [x] Die Listenseite des Beispielmoduls hat kein `using Microsoft.EntityFrameworkCore` und ruft nur `ListAsync` und
      `ListDefinitionAsync`; die Architekturtests aus F-04 bleiben grün.
- [x] Der Listen-Endpunkt des Beispielmoduls steht in `tests/contracts` und antwortet mit `items`, `total`, `matching`, `page`, `pageSize`.
- [x] Ende zu Ende (Rahmen aus F-06): suchen, im Dialog filtern, sortieren, blättern, Ansicht speichern, als Standard setzen, Spalte
      abwählen; bei 390 px erscheinen die Zeilen als Karten, Toolbar und Pager bleiben bedienbar.
- [x] Texte deutsch und englisch, Build ohne Warnung.

## Hinweise

- Generische Methoden des Kerns dürfen mit einer `internal` Entität aufgerufen werden, solange der Aufruf im Modul steht. In keiner
  öffentlichen Signatur eines Moduls erscheint `ListSpec<T>` oder `IQueryable<T>`; F-04 prüft das.
- Suche und Sortierung baut der Dienst, nicht die Seite. Kennzahlen über einer Liste (Summen, Zähler) sind eine eigene Methode des
  Dienstes; das Feld `Filtered` aus Generation 2, das die gefilterte Abfrage herausgab, gibt es nicht mehr.
- Filter und Sortierung sind Dialoge der Toolbar, die Suche ist ein Feld; alles gehört zu einem GET-Formular (MatUi `LIST-02` bis `LIST-04`).
  Die Adresse einer Liste ist damit immer teilbar und die Grundlage der gespeicherten Ansicht.
- Die Namen in `Query` einer Ansicht sind die Namen der Adresse. Ändert ein Modul den Namen eines Filters, verliert die Ansicht nur
  diesen Filter; sie wird nicht ungültig.
- jsonb-Spalten lassen sich in LINQ nicht mit `Contains` durchsuchen; Filter darauf gehen über `EF.Functions.JsonContains` (K-10).

### Stand nach K-12 (22.12.2026)

- **Ansichten ohne `mat-views`:** MatUi 0.18.1 hat den Baustein nicht (U-04 offen). Die Reihe ist `_BizViews`: Link-Reiter
  (`nav.mat-tabs`, aktive Ansicht `is-active` mit `aria-current`, Standard mit Stern) als erstes Kind von `.mat-list`, am Ende
  „Ansicht speichern“ und „Ansichten“. Nicht `mat-chips`, wie der Umfang sagt: `.mat-chip` kennt in 0.18.1 keinen Zustand aktiv/inaktiv
  (jeder Chip ist getönt), und `.mat-list > .mat-chips` steht per `order` unter der Toolbar. Kommt U-04, ersetzt `_MatViews` die Partial.
- **Adresse und Ansicht:** Jede Adresse, die Toolbar und Pager bauen, trägt `view=all` (`Keep`); so wirkt eine Ansicht nur über ihren
  Reiter (`?view=<id>`) oder als Standard bei einer Adresse ohne jede Angabe, und „Filter entfernen“ oder „Zurücksetzen“ holt sie nicht
  zurück. Mit `view=<id>` füllt die Ansicht Name für Name, was die Adresse offen lässt. Welche Ansicht aktiv ist, entscheidet der Vergleich
  von Suche, Filtern, Sortierung und Spalten (`ListViewState.Active`). Spalten wählt nur die Seite `/Views/Edit` (`cols` in der Adresse
  wird gelesen, aber die Toolbar hat keinen Knopf „Spalten“; das bringt U-04).
- **Für Module:** `ListSpec<T>` mit `SortSpec<T>.By(…)`, `FilterSpec<T>`, `ColumnSpec`; Suche mit
  `EF.Functions.ILike(x, SqlLike.Contains(text), SqlLike.Escape)` (ohne das dritte Argument schreibt Npgsql `ESCAPE ''` und `%` bleibt
  ein Platzhalter; der Port aus Generation 2 hatte das übersehen). `services.AddList(id, href, …)` macht die Liste für `/Views` bekannt.
  Vorlage: `SampleService` und `Areas/sample/Pages/Index`. Kennzahlen über einer Liste sind eine eigene Methode des Dienstes.
- **API:** `GET /api/apps/v1/sample/notes` antwortet jetzt mit `PageResult` statt einer Reihe (alle Tests angepasst). Vertrag der Listen:
  `tests/contracts/lists.json` (der OpenAPI-Vertrag von K-16 lässt `sample` aus). `views` steht in `openapi-v1.json`;
  `name_taken` ist in `ApiProblems` ein Konflikt (409).
- **Kopfzeile:** Die Liste der Notizen hat keinen eigenen Knopf in `TopActions` mehr (SHELL-17: dort steht „Neu“ als Symbolknopf);
  „Neue Notiz“ steht unter dem Pager in `.mat-actions` (LIST-07) und fällt bei leerer Liste weg, weil der Leerzustand sie anbietet (LIST-11).
- Contracts 0.20.0; Kern-Migration `SavedViews` (auf `CompanyEditions` von K-06).

