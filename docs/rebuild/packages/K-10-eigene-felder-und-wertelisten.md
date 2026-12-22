---
id: K-10
title: Eigene Felder und Wertelisten
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-05]
status: fertig
---

# K-10 · Eigene Felder und Wertelisten

## Ziel

Eine Firma ergänzt Kontakte, Artikel und Belege um eigene Felder, ohne dass jemand Code ändert, und pflegt die Wertelisten, aus denen
Auswahlfelder schöpfen (Branche, Zahlungsart, Zustand). Der Kern hält die Definitionen je Firma, prüft die Werte für Formular und API
auf dieselbe Weise und liefert Filter für Listen. Die Werte selbst liegen als jsonb am Datensatz des Moduls. Branchen (K-06) legen über
dieselben Dienste ihre Felder und Werte an.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.5 (eine Branche bringt eigene Felder und Wertelisten), 5.1 und 10.
- Branch `gen2`: `src/MatBiz.Sdk/Contracts/Fields.cs` (`LookupDefinition`, `FieldTargetDefinition`, `LookupValue`, `CustomFieldType`,
  `CustomFieldDefinition`, `ILookups`, `ICustomFields`, `CustomFieldPost`), `src/MatBiz.Web/Platform/CustomFields.cs` (Klassen `Lookups`
  mit `EntriesAsync`, `KeyOf`, `KeyPattern` und `CustomFields` mit `ValidateAsync`, `FormAsync`, `DisplayAsync`),
  `src/MatBiz.Sdk/Ui/CustomFieldFilters.cs` (`jsonb @>` als Filter), `src/MatBiz.Web/Data/Entities/Platform.cs` (`LookupEntry`, `CustomField`).
- Branch `gen2`: `src/MatBiz.Web/Pages/Admin/Fields.cshtml.cs`, `Pages/Admin/Lookups.cshtml.cs` (Regeln der Pflege; die Zeilenbearbeitung
  in der Tabelle wird nicht übernommen), `src/MatBiz.Sdk/Pages/Shared/_CustomFields.cshtml` und `_CustomValues.cshtml`.
- Branch `gen2`, Tests: `tests/MatBiz.Tests/Integration/CustomFieldsTests.cs` (`Keys_come_from_labels`,
  `Custom_fields_are_checked_and_kept`, `Other_modules_carry_custom_fields_too`).
- Paket K-05 (Manifest, `ModuleBuilder.Add<T>`), K-13 (`IRecordLinks`), K-12 (Filter in Listen); `RecordRef` aus
  `MatBiz.Contracts/Records` (F-02).

## Umfang

1. **Erklärung im Manifest** (die Erweiterungsmethoden `CustomFields(…)` und `Lookup(…)` bringt dieses Paket in einer eigenen Datei
   über `ModuleBuilder.Add<T>` aus K-05 mit): Ein Modul nennt die Datensatzarten, die eigene Felder tragen
   (`FieldTargetDefinition(Type, LabelKey, ModuleId)`, z. B. `contacts.contact`), und seine Wertelisten
   (`LookupDefinition(Key, LabelKey, Defaults, ModuleId)`, z. B. `contacts.industry`) mit den Werten, mit denen eine Firma beginnt.
   Bezeichnungen sind Textschlüssel; beim ersten Lesen in einer Firma werden die Startwerte in der Sprache der Firma angelegt (Spalte
   `Language` der Firma aus K-02, Vorgabe `de`). Danach gehört die Liste der Firma.
2. **Wertelisten** (`LookupService`, Port von `Lookups`): Werte umbenennen, ordnen, abschalten, ergänzen. Ein Wert wird nie gelöscht,
   nur abgeschaltet; er wird dann nicht mehr angeboten, aber weiter angezeigt, wo er benutzt ist. Der Schlüssel entsteht aus der
   Bezeichnung (`KeyOf`: Kleinbuchstaben, Umlaute ausgeschrieben, sonst Bindestrich; `KeyPattern` `^[a-z0-9][a-z0-9_-]{0,59}$`) und
   ändert sich nie. Eigene Listen der Firma heißen `custom.<schlüssel>`.
3. **Felddefinitionen** (`CustomFieldService`): Arten `Text`, `LongText`, `Number`, `Date`, `Bool`, `Select`, `MultiSelect`, `Reference`;
   dazu Abschnitt, Reihenfolge, Pflichtfeld, Werteliste (für die Auswahlarten), Datensatzart des Verweises, Hinweis, aktiv. Die Art
   eines Feldes lässt sich nach dem Anlegen nicht ändern; ein abgeschaltetes Feld behält seine Werte.
4. **Prüfen und Zusammenführen** als reine Klasse `CustomFieldRules` in `src/MatBiz.Kernel/Fields/` (Port von `ValidateAsync`): Eingabe
   Schlüssel → Texte, heraus das JSON zum Speichern oder Fehler je Feld. Regeln: Pflichtfeld; Text höchstens 500, langer Text
   höchstens 4000 Zeichen; Zahl; Datum (`yyyy-MM-dd`, auch `d.M.yyyy`); Auswahl nur aus der Liste; ein nicht gesendetes Feld behält
   seinen Wert. Ablage: Text und Datum als Zeichenkette, Zahl als Zahl, Ja/Nein als Boolean, Auswahl als Schlüssel, Mehrfachauswahl als
   Feld von Schlüsseln, Verweis als `{"id": "<AppId>", "label": "…"}` (neu: die `AppId` statt der bigint-Id). Fehler sind Textschlüssel.
5. **Für Module** (`ICustomFields` in `MatBiz.Kernel/Fields`): `FieldsAsync`, `ValidateAsync`, `FormAsync`, `DisplayAsync`,
   `FiltersAsync`. Das Modul hält die Werte in einer jsonb-Spalte `CustomValues` seiner Entität (`IHasCustomValues`), gibt sie in
   seinen DTOs und Ereignissen als `customFields` (`JsonElement?`) heraus und nimmt sie in der API genauso an.
6. **Filter in Listen** (Port von `CustomFieldFilters`): `FiltersAsync(recordType)` liefert je Auswahl- und Ja/Nein-Feld einen Filter
   (`cf-<schlüssel>`, Bezeichnung, Optionen). `CustomFieldQuery.Apply(query, column, chosen)` wendet ihn in der Datenbank an
   (`EF.Functions.JsonContains`; „Nein" findet auch Datensätze ohne Wert). Die Funktion liegt im Kern und wird nur in `Business/`
   eines Moduls aufgerufen; die Toolbar dazu baut K-12.
7. **Oberfläche:** Partials `_CustomFields.cshtml` (Felder eines Formulars in ihren Abschnitten, Namen `cf.<schlüssel>`, mit den Helfern
   aus `MatUi.Razor`; Verweis als `mat-picker` mit `suggest-url`) und `_CustomValues.cshtml` (Anzeige, Verweis als Link über
   `IRecordLinks`) in `src/MatBiz.Web`; dazu `CustomFieldForm.Read(IFormCollection)` in `MatBiz.Web`, weil unterhalb der Seiten kein
   Typ aus `Microsoft.AspNetCore.Http` stehen darf. Verwaltung als Liste und eigene Seite: `/Settings/Fields` (je Datensatzart),
   `/Settings/Fields/Edit`, `/Settings/Lookups` (Listen), `/Settings/Lookups/List` (Werte, Reihenfolge per `data-reorder`),
   `/Settings/Lookups/Edit` (ein Wert).
8. **Anlegen ohne Doppel** für K-06: `LookupService.EnsureAsync(list, values)` und `CustomFieldService.EnsureAsync(recordType, field)`
   legen an, was fehlt, und ändern nichts, was es gibt.
9. API wie unten; Texte `fields.de.json` und `fields.en.json`.

### Daten

Schema `kernel`, Entitäten `internal`, Spalten aus ARCHITECTURE 5.1 (beide Tabellen stehen im Änderungsprotokoll, damit der Client sie abgleicht).

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `LookupEntry` | `ListKey`, `Key`, `Label` (höchstens 200), `SortOrder`, `Active`, `Color` | eindeutig (`CompanyId`, `ListKey`, `Key`) |
| `LookupList` | `Key` (`custom.…`), `Label` | nur eigene Listen der Firma; eindeutig (`CompanyId`, `Key`) |
| `CustomField` | `RecordType`, `Key`, `Label`, `Type`, `Section`, `SortOrder`, `Required`, `LookupKey`, `ReferenceType`, `Hint`, `Active` | eindeutig (`CompanyId`, `RecordType`, `Key`) |

Module legen auf ihre Spalte `CustomValues` einen GIN-Index (`jsonb_path_ops`), wenn sie danach filtern lassen.

### Dienste (Business)

- `ILookups`: `ValuesAsync(list, includeInactive)`, `LabelAsync(list, key)`.
- `LookupService`: `ListsAsync()`, `GetListAsync(key)`, `SaveListAsync(LookupListInput)` (nur `custom.*`), `SaveValueAsync(list, LookupValueInput)`,
  `ReorderAsync(list, keys)`, `SetActiveAsync(list, key, active)`, `EnsureAsync(list, values)`.
- `ICustomFields`: `FieldsAsync(recordType, includeInactive)`, `ValidateAsync(recordType, input, previousJson)` → `CustomFieldResult`,
  `FormAsync(recordType, json, posted, errors)` → `CustomFieldFormDto`, `DisplayAsync(recordType, json)`, `FiltersAsync(recordType)`.
- `CustomFieldService`: `TargetsAsync()`, `ListAsync(recordType)`, `GetAsync(id)`, `SaveAsync(CustomFieldInput)`, `SetActiveAsync(id, active)`,
  `EnsureAsync(recordType, field)`.
- DTOs in `src/MatBiz.Contracts/Fields/`: `LookupValueDto`, `LookupListDto`, `CustomFieldDto`, `CustomFieldFormDto`, `CustomFieldDisplayDto`,
  `CustomFieldFilterDto`; dazu `CustomFieldJson.Read(JsonElement?)` (Port von `CustomFieldPost.Read` für die API).

### Schnittstellen

| | |
|---|---|
| Seiten | `/Settings/Fields`, `/Settings/Fields/Edit`, `/Settings/Lookups`, `/Settings/Lookups/List`, `/Settings/Lookups/Edit` |
| API | unter `/api/apps/v1`: `GET lookups`, `GET lookups/{list}`, `POST lookups/{list}`, `PUT lookups/{list}/{key}`, `GET fields`, `GET fields/{recordType}`, `POST fields/{recordType}`, `PUT fields/{recordType}/{key}` (als `FieldsApi.Map(RouteGroupBuilder)` in `src/MatBiz.Web/Api/Kernel/FieldsApi.cs`). Lesen darf jeder Angemeldete der Firma: der Client braucht Definitionen und Werte für seine Formulare |
| Rechte | `kernel.fields.manage`, `kernel.lookups.manage` (Konstante in `src/MatBiz.Contracts/Rights/KernelRights.cs` wie in K-02, geprüft mit `Actor.Has(…)`; die Zuteilung an Rollen folgt mit K-04) |
| Ereignisse | keine eigenen; die Werte reisen in den Ereignissen der Module mit |
| Erweiterungspunkte | `CustomFields(…)` und `Lookup(…)` im Manifest, `ICustomFields`, `ILookups`, `IHasCustomValues` |

## Nicht im Umfang

- Die Spalte `CustomValues`, der Einbau der Partials in die Formulare und die Filter in den Listen der Module: V-01, V-02 und folgende.
- Toolbar und Filterdialog: K-12. Auflösen eines Verweises zu einer Adresse und die Suche für den Picker: K-13.
- Felder und Werte, die eine Branche vorschlägt: K-06 (ruft `EnsureAsync`). Spalten für eigene Felder im Import und Export: K-21.
- Eigene Felder an Belegpositionen: `ILineExtension` (K-13, V-05). Formeln, berechnete Felder und Sichtbarkeit je Rolle: kein Paket.

## Fertig, wenn

- [x] `Keys_come_from_labels` ist übernommen (`gross-und-aussenhandel`).
- [x] `CustomFieldRulesTests` (ohne Datenbank): je Art ein gültiger und ein ungültiger Wert; `A_field_that_is_not_sent_keeps_its_value`,
      `A_new_required_field_must_be_filled`, `A_choice_outside_the_list_is_refused`, `A_reference_is_stored_with_its_app_id_and_label`.
- [x] `Custom_fields_are_checked_and_kept` und `Other_modules_carry_custom_fields_too` sind übernommen, gegen das Beispielmodul aus F-02
      oder eine Testentität mit `CustomValues` (die Module Kontakte und Lieferanten gibt es hier noch nicht).
- [x] `A_list_starts_with_the_values_of_its_module_once` (zwei gleichzeitige erste Zugriffe legen die Werte einmal an) und
      `A_value_in_use_is_switched_off_not_deleted`.
- [x] `A_filter_on_a_choice_and_on_yes_no_works_in_the_database` (auch „Nein" ohne Wert) über `CustomFieldQuery.Apply`.
- [x] `EnsureAsync` zweimal aufgerufen legt nichts doppelt an und überschreibt keine Änderung der Firma.
- [x] `Another_company_sees_neither_fields_nor_values`; die Art eines Feldes lässt sich über Seite und API nicht ändern (`409` oder Fehler am Feld).
- [x] Ende zu Ende (Rahmen aus F-06): eigene Liste anlegen, Werte ordnen, Auswahlfeld für die Testdatensatzart anlegen; bei 390 px bedienbar.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- jsonb-Spalten lassen sich in LINQ nicht mit `Contains` durchsuchen; gefiltert wird nur über `JsonContains`, gesucht wird in
  eigenen Feldern nicht (die Suche eines Moduls nimmt höchstens die Bezeichnung eines Verweises mit, wie in Generation 2).
- Die Anzeige von Zahl und Datum folgt der Sprache des Handelnden (`IBizHost.Actor`), nicht fest `de-DE` wie in Generation 2.
- In Generation 2 stand in `ICustomFields` kein Typ der Oberfläche, wohl aber in `CustomFieldPost` (`IFormCollection`). Diese Hälfte
  wandert nach `MatBiz.Web`; der Kern bleibt frei von `HttpContext`.
- Ein Verweis zeigt auf eine Datensatzart eines anderen Moduls. Ist dieses Modul aus, bleibt die Bezeichnung sichtbar, der Link entfällt.
- Der Schlüssel eines Feldes ist Teil der API (`customFields.<schlüssel>`) und der Ereignisse. Deshalb ist er nach dem Anlegen fest.

### Umsetzung (22.12.2026)

- **Manifest:** `FieldManifest.CustomFields(type, labelKey)` und `FieldManifest.Lookup(key, labelKey, params LookupSeed[])` in
  `src/MatBiz.Kernel/Fields/FieldDefinitions.cs` über `ModuleBuilder.Add<T>`; sie prüfen das Präfix des Moduls und die Schlüssel der
  Startwerte selbst (Ausnahme beim Beschreiben). `LookupSeed(Key, LabelKey, Color)`: die Bezeichnung ist ein Textschlüssel und wird beim
  ersten Lesen in der Sprache der Firma (`Company.Language`, ohne Firmenzeile `de`) angelegt. Das Beispielmodul erklärt `sample.note` und
  die Liste `sample.mood`, damit der Durchlauf von Ende zu Ende eine Datensatzart hat (die Spalte `CustomValues` hat es nicht).
- **Daten:** eine Kernmigration `CustomFields` (Tabellen `LookupEntry`, `LookupList`, `CustomField`, `Type` als Text), nach K-07/K-08/K-09 neu
  erzeugt. Alle drei stehen im Änderungsprotokoll und im Audit (Feldnamen ohne eigene Texte).
- **Dienste:** `LookupService : ILookups` (dazu `KeyOf`, `KeyPattern`, `ExistsAsync`), `CustomFieldService` (dazu `FindAsync(recordType, key)`
  für die API) und `ICustomFields` (intern `CustomFields`). Abweichungen von der Liste oben: `SaveValueAsync(list, LookupValueInput)` legt
  an, wenn `Key` null ist (Schlüssel aus der Bezeichnung, `key_taken` bei Gleichstand), sonst ändert es; `SaveAsync(CustomFieldInput,
  revision)` nimmt die Revision optional (`conflict`); `EnsureAsync(list, values, listLabel)` legt eine fehlende eigene Liste mit
  `listLabel` an. Ein abgeschalteter Wert ist für einen Datensatz, der ihn schon hat, weiter gültig, als neue Wahl nicht.
- **Regeln:** `CustomFieldRules.Validate(fields, input, previousJson, lists)` ist rein; Fehler sind `CustomFieldError(TextKey, Args)` in
  `CustomFieldResult.Errors`. Zahlen nehmen `1234.5`, `1234,5`, `1.234,5` und `1,234.5`. Ein Verweis speichert `{"id": "<AppId>", "label"}`;
  ohne mitgeschickte Bezeichnung bleibt die alte, wenn die Id gleich ist (ein Formular schickt nur die Id).
- **Modul-Seite:** `IHasCustomValues` und `CustomValuesModel.HasCustomValues()` (jsonb, GIN `jsonb_path_ops`) sowie
  `CustomFieldQuery.Apply(query, column, filter, chosen)` und die Variante mit allen Filtern und `chosen` je Name. Beide Klassen stehen mit
  Begründung in den Ausnahmen von `Services_return_no_queryable_and_no_entities`. Wie ein Modul es benutzt, zeigt
  `tests/MatBiz.Tests/Fields/FieldsFactory.cs` (`ThingService`): prüfen, `Json` speichern, `CustomFieldJson.Element` herausgeben,
  `CustomFieldJson.Read` annehmen, Fehler als `cf.<schlüssel>`.
- **Verweise:** Die Adresse eines Verweises kommt bis K-13 aus `RecordTypeDefinition.HrefTemplate` der eingeschalteten Module (ist das Modul
  aus, fehlt der Link, die Bezeichnung bleibt); K-13 ersetzt das in `CustomFields.Href` durch `IRecordLinks`. Der Picker im Partial fragt
  `/api/apps/v1/records?type=…` (K-13 liefert die Antwort).
- **Web:** Partials `_CustomFields` (Modell `CustomFieldFormDto`, ein Kasten je Abschnitt, ohne Abschnitt zuletzt unter „Weitere Angaben“,
  Namen `cf.<schlüssel>`) und `_CustomValues` (Modell `IReadOnlyList<CustomFieldDisplayDto>`), `CustomFieldForm.Read(IFormCollection)` und
  `CustomFieldForm.AddErrors(ModelState, errors, text)`. Seiten `/Settings/Fields` (Datensatzarten, mit `?type=` die Felder mit Suche),
  `/Settings/Fields/Edit`, `/Settings/Lookups` (mit Suche), `/Settings/Lookups/List` (ohne `list`: neue eigene Liste; eigene Listen
  umbenennen; Werte als `mat-itemlist` mit `data-reorder`, jede Zeile trägt ihren Schlüssel als verstecktes Feld, „Reihenfolge speichern“
  schickt die Reihenfolge, so braucht es kein eigenes Skript) und `/Settings/Lookups/Edit`. Basis `SettingsPageModel` (404 ohne Firma,
  403 ohne Recht). Die Einträge in `/Settings` (K-09) nutzen jetzt `KernelRights.FieldsManage`/`LookupsManage`.
- **API:** `FieldsApi.Map` (nicht eingehängt, K-16; die Tests hängen sie über einen `IStartupFilter` ein). `type_fixed` und `key_taken`
  antworten `409`. `CustomFieldType` geht als Name über JSON (`"Select"`).
- `MatBiz.Contracts` 0.11.0 (`Fields/`, `KernelRights.FieldsManage`, `KernelRights.LookupsManage`).
- **Tests:** `tests/MatBiz.Tests/Fields/` (`CustomFieldRulesTests` ohne Datenbank, `FieldsTests`, `FieldPagesTests` mit den Partials über
  die View-Engine); zwei Testmodule `fieldstest`/`fieldsother` mit Tabellen per `CreateTablesAsync`. Ende zu Ende: `tests/e2e/flows/30-fields.mjs`
  (Liste anlegen, drei Werte, „Defekt“ per Tastatur nach oben, Auswahlfeld für `sample.note`), 1360 px hell und 390 px dunkel grün.
