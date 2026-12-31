---
id: K-06
title: Branchen und die Seite „Module"
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-05, K-08, K-09, K-10, K-11]
status: fertig
---

# K-06 · Branchen und die Seite „Module"

## Ziel

Eine Branche ist eine Datei: Sie nennt Module, Begriffe, eigene Felder, Wertelisten, Nummernmuster und mehr. Dieses Paket legt das
Format fest, liest und prüft die Dateien und bietet den Dienst, der eine Branche auf eine Firma anwendet, als Vorschlag: Er schaltet
ein und legt an, er schaltet nie aus und löscht nie. Gewählt wird die Branche beim Anlegen einer Firma (K-22 ruft diesen Dienst); eine
neue Firma hat vorher keine Module. Dazu entsteht die Seite „Module", auf der eine Firma später eine Branche anwendet und jedes Modul
einzeln schaltet. Die Inhalte der einzelnen Branchen kommen mit B-01 bis B-04.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 1, 4.1 (`Tier`, `Area`, `Requires`), 4.2, 4.4 (Katalog der Module) und 4.5; Mockups
  `docs/rebuild/mockups/02-module.html` (die Seite) und `11-branche-handwerk.html` (Begriffe und Menü einer Branche).
- Branch `gen2`: `src/MatBiz.Web/Pages/Admin/Modules/Index.cshtml` und `.cshtml.cs` (Liste mit Schalter, „wird gebraucht von"),
  `src/MatBiz.Web/Platform/ModuleRegistry.cs`, Methode `SetEnabledAsync` (Prüfung in beide Richtungen; sie gehört jetzt K-05).
- Pakete K-05 (Register, Schalten, `Requires`), K-09 (`SettingsService.SaveAsync`), K-10 (`LookupService.EnsureAsync`,
  `CustomFieldService.EnsureAsync`), K-11 (`MenuService`, `IMenuAreas`), K-08 (`NumberRangeService`), K-18 (`IHomeLayout`), F-02
  (`TextCatalog`, `Text.T`); B-01 und B-02 (die ersten Dateien in diesem Format, damit die Abschnitte zu ihrem Inhalt passen).

## Umfang

1. **Format** `src/MatBiz.Kernel/Editions/<id>.json`, eingebettet in das Assembly. Kopf: `id` (Kleinbuchstaben, deutsch wie in B-01 bis
   B-04: `handel`, `dienstleistung`, `handwerk`), `version` (Zahl, steigt mit jeder Änderung der Datei), `icon`, `order`, `sample`
   (Schlüssel der Beispielfirma; Beispieldaten entstehen nur mit `--demo`, als eigene Demo-Firma der Branche). Name und Kurztext stehen im Textkatalog (`editions.<id>.Name`, `.Text`). Abschnitte, alle freiwillig:

   | Abschnitt | Inhalt | wendet an |
   |---|---|---|
   | `modules` | `on` (werden eingeschaltet), `recommended` (auf der Seite als empfohlen markiert) | dieses Paket über K-05 |
   | `terms` | je Sprache Textschlüssel → Begriff (`"contacts.Title": "Gäste"`) | dieses Paket |
   | `menu` | `areaOrder` (Reihenfolge der vier Bereiche); seit B-02 auch `without` (Modul → Einträge, die das Menü weglässt, solange es aus ist), seit B-03 `first` (Einträge, die in ihrem Bereich zuerst stehen) | dieses Paket über `IMenuAreas` |
   | `lookups` | Liste, Werte mit Schlüssel und Bezeichnung je Sprache | dieses Paket über K-10 |
   | `fields` | Datensatzart, Schlüssel, Bezeichnung je Sprache, Art, Werteliste | dieses Paket über K-10 |
   | `settings` | `<modul>.<schlüssel>` → Wert | dieses Paket über K-09 |
   | `numbers` | Nummernkreis → Muster | `IEditionStep` aus K-08 |
   | `home` | Kacheln der Startseite in ihrer Reihenfolge | `IEditionStep` aus K-18 (`IHomeLayout`) |
   | `tax` | Steuerprofil | über Einstellungen (`items.priceMode`, `items.defaultRateClass`) und den `IEditionStep` aus S-01 |
   | `templates` | Belegvorlagen | `IEditionStep` aus V-07 |
   | `sample` (Kopf) | Beispielfirma | nur `--demo` (Seeder-Rahmen aus F-06), nie beim Anwenden |

2. **Lesen und Prüfen:** `EditionCatalog` lädt alle Dateien beim Start und prüft sie mit `EditionRules.Problems(edition, known)`:
   Kennung, Version und beide Texte in beiden Sprachen, jeder Abschnitt bekannt, jeder Textschlüssel in `terms` steht im Textkatalog,
   `areaOrder` nennt genau die vier Bereiche. Eine Datei mit Fehlern wird nicht angeboten und bricht den Test. Ein Modul, eine
   Datensatzart, ein Nummernkreis oder eine Kachel, die es (noch) nicht gibt, ist kein Fehler: Die Vorschau nennt den Eintrag „noch
   nicht verfügbar" und Anwenden überspringt ihn. So können Branchen vor ihren Erweiterungen entstehen.
3. **Schritte:** Jeder Abschnitt hat einen `IEditionStep` (`string Section`, `PreviewAsync(section, ct)` → Liste von
   `EditionChangeDto`, `ApplyAsync(section, ct)`; `section` ist das `JsonElement` des Abschnitts). Den Typ und
   `services.AddEditionStep<T>()` legt K-05 mit den übrigen Manifest-Typen an, damit Pakete vor diesem ihren Schritt anmelden können.
   Dieses Paket führt die Schritte aus und liefert selbst die für `modules`, `terms`, `menu`, `lookups`, `fields`, `settings` und den
   Abschnitt `sample` (ruft bei `--demo` den Seeder-Rahmen aus F-06). Ihre eigenen Schritte melden K-08 (`numbers`), K-18 (`home`),
   V-07 (`templates`) und S-01 (`tax`) an; ein Abschnitt ohne Schritt erscheint in der Vorschau als „wird noch nicht angewendet".
4. **Anwenden** (`EditionService.ApplyAsync(id)`), in dieser Reihenfolge und nur hinzufügend: Module aus `on` einschalten, zuerst
   die, die andere brauchen (`Requires`); nie eines ausschalten. Wertelisten und Felder über `EnsureAsync` (legt an, was fehlt, ändert
   nichts Bestehendes). Einstellungen, Nummernmuster und Anordnung der Startseite nur setzen, wo die Firma noch keinen eigenen Wert
   hat. Danach die Zeile `CompanyEdition` schreiben und einen Audit-Eintrag `edition.applied` (prüfen: `IAuditLog` aus K-14).
   Zweimal anwenden ändert nichts. Scheitert ein Schritt, bleiben die vorigen gültig; die Seite nennt, was nicht ging.
   `ApplyAsync` läuft auch als Systemakteur (`IBizHost.RunAs(BizActor.System(companyId))`, F-02) ohne `kernel.modules.manage`:
   So wendet K-22 die Branche bei der Ersteinrichtung an, bevor jemand Rechte in der neuen Firma hat. Seite und API prüfen das Recht
   weiter; der Audit-Eintrag nennt dann den Systemakteur.
5. **Kernmodule, die die Branche nicht nennt,** bleiben, wie sie sind: Bei einer neuen Firma (K-22) bleiben sie aus, weil die Branche
   nur einschaltet, was sie unter `on` nennt; bei einer bestehenden Firma bleiben sie an oder aus. „Eigene Auswahl" schaltet alle
   Kernmodule ein. Die Vorschau führt nicht genannte Kernmodule unter „Von dieser Branche nicht gebraucht" mit einem Verweis auf ihren
   Schalter; ausschalten kann sie nur ein Mensch.
6. **Begriffe und Bereichsfolge** sind keine angelegten Daten, sondern gelten, solange die Branche gewählt ist: `IEditionTerms`
   liefert je Firma und Sprache den Begriff zu einem Textschlüssel und liegt vor dem Textkatalog (prüfen: Haken in `TextCatalog` aus
   F-02; sonst dort eine Naht `ITextOverlay` ergänzen, die `Text.T`, `Text.In` und der Localizer `L` zuerst fragen). `EditionMenuAreas`
   ersetzt die Umsetzung von `IMenuAreas` aus K-11. Eine neue Branche bringt ihre Begriffe und ihre Reihenfolge mit, „Eigene Auswahl"
   nimmt beides zurück. Module, Felder, Werte und Einstellungen bleiben in jedem Fall.
7. **Seite „Module"** (`/Settings/Modules`, in `src/MatBiz.Web/Pages/Settings/`, `Layout = "_BizLayout"`) nach dem Mockup: der Satz
   „Die Branche schlägt vor, du entscheidest …" und der Knopf „Vorschau des Menüs" (Dialog, der das Menü aus `MenuService` nur
   zeigt); die Branchen als Karten (Symbol, Name, Kurztext; die gewählte trägt „Aktiv"), zuletzt „Eigene Auswahl". Eine Karte führt
   auf `/Settings/Modules/Edition?id=…`: die Vorschau als Liste dessen, was Anwenden tun würde, mit „Anwenden" und „Zurück" darunter.
   Dann „Kernmodule" (Zeilen mit Symbol, Name, Beschreibung, Schalter, Zähler „9 von 10 an") und „Erweiterungen" (Kacheln mit
   „braucht …" aus `Requires`; Filter Alle, Empfohlen, Eingeschaltet; empfohlene zuerst unter eigener Überschrift).
8. **Schalten auf der Seite:** je Modul ein Formular mit einem `mat-switch`, das sendet (prüfen: Markup eines Schalters als Sendeknopf
   in MatUi; kein Inline-Skript). Ein Modul, das ein eingeschaltetes anderes braucht, ist gesperrt und nennt den Grund („wird von
   Rechnungen gebraucht"). Fehlen einem Modul Voraussetzungen, fragt die Seite nach („Kasse braucht Zahlungen. Beide einschalten?")
   und ruft `ModuleCatalogService.EnableAsync(id, withRequirements: true)`. Einstellungen eines Moduls: `/Settings/Module?id=…` (K-09).
9. **Shell, API, Texte:** Die zweite Zeile unter dem Namen der Firma („Branche: Handel") kommt aus `EditionService.CurrentAsync()`.
   API wie unten; Texte `modules.*.json` (Seite) und `editions.*.json` (Namen der Branchen) in `src/MatBiz.Web/Resources/Texts/`.

### Daten

Schema `kernel`, Entität `internal` als `IEntityTypeConfiguration` in `src/MatBiz.Kernel/Editions/`, Migration von `KernelDbContext`.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `CompanyEdition` | `EditionId` (höchstens 40, leer = eigene Auswahl), `EditionVersion`, `AppliedDate`, `AppliedById` | eine Zeile je Firma |

### Dienste (Business)

- `EditionCatalog`: `All()`, `Find(id)`; `EditionRules.Problems(…)` als reine Prüfung.
- `EditionService`: `ListAsync()` → `EditionDto` (mit `IsCurrent`), `CurrentAsync()`, `PreviewAsync(id)` → `EditionPreviewDto` (Änderungen
  je Abschnitt mit Art `SwitchOn`, `Create`, `Set`, `Skip`, `Unavailable`, `Unused`, seit B-04 `Keep`: die Firma hat einen anderen eigenen Wert), `ApplyAsync(id)` → `EditionResultDto`, `ClearAsync()`.
- `ModuleCatalogService`: `ListAsync()` → `ModuleCardDto` (Id, Name, Beschreibung, Symbol, `Tier`, `Area`, an, gesperrt durch, braucht,
  empfohlen, hat Einstellungen), `EnableAsync(id, withRequirements)`, `DisableAsync(id)`; beide rufen das Schalten aus K-05.
- `IEditionTerms`: `Find(key, language)`. DTOs in `src/MatBiz.Contracts/Editions/`; die Firma kommt immer aus `IBizHost.Actor`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Settings/Modules`, `/Settings/Modules/Edition` |
| API | unter `/api/apps/v1`: `GET editions`, `GET editions/{id}/preview`, `POST editions/{id}/apply`, `DELETE editions/current`, als `EditionsApi.Map(RouteGroupBuilder)` in `src/MatBiz.Web/Api/Kernel/EditionsApi.cs`; `GET modules`, `POST modules/{id}/enable`, `POST modules/{id}/disable` liefert K-05 |
| Rechte | `kernel.modules.manage` (aus K-05) für Schalten und Anwenden; lesen darf jeder Angemeldete der Firma |
| Erweiterungspunkte | `IEditionStep`, `AddEditionStep<T>`, Dateien unter `Editions/`; eigene Ereignisse gibt es nicht (das Schalten meldet K-05) |

## Nicht im Umfang

- Die Dateien der Branchen selbst: B-01 (Handel), B-02 (Dienstleistung), B-03 (Handwerk), B-04 (Produktion, Gastronomie, Großhandel).
- Register, Zustand je Firma, Sperre der Seiten und der API, `OnEnabledAsync`: K-05.
- Schritte für Belegvorlagen (V-07) und Steuerprofil (V-03, S-01); Beispieldaten legt nur `--demo` an (F-06, Seeder der Branchen).
- Die Wahl der Branche beim Anlegen einer Firma und bei der Ersteinrichtung: K-22 (ruft `EditionService.ApplyAsync`, auch als
  Systemakteur). Begriffe, die eine Firma selbst umbenennt:
  kein Paket im Plan.

## Fertig, wenn

- [x] `EditionFileTests.Every_edition_file_is_valid` prüft jede Datei unter `Editions/` und zwei Testdateien (eine gültige; eine mit unbekanntem Abschnitt, fehlendem Text und fremdem Textschlüssel).
- [x] `EditionTests.Applying_switches_modules_on_and_never_off` und `Modules_that_others_need_are_switched_on_first`.
- [x] `Applying_twice_changes_nothing` und `What_the_company_changed_is_not_overwritten` (umbenannter Wert einer Liste, eigene Einstellung).
- [x] `Something_that_does_not_exist_yet_is_skipped_and_reported`, `The_preview_lists_exactly_what_applying_does` und
      `A_core_module_the_edition_does_not_name_stays_as_it_is_and_is_listed_as_unused`, `Own_choice_switches_on_every_core_module`.
- [x] `Terms_and_the_order_of_areas_hold_for_this_company_only_and_go_with_the_edition` (zwei Firmen, zwei Sprachen, Menü über
      `MenuService`) und `Choosing_no_edition_keeps_modules_fields_and_values`.
- [x] `A_module_another_one_needs_cannot_be_switched_off_and_says_why`; ohne `kernel.modules.manage` antworten Schalten und Anwenden 403.
- [x] Ende zu Ende (Rahmen aus F-06) mit einer Testbranche: Vorschau öffnen, anwenden, das Menü zeigt den Begriff, ein Modul aus- und
      wieder einschalten; die Seite ist bei 390 px bedienbar (Karten und Kacheln untereinander).
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- **Entscheidung des Inhabers** (README, Entscheidung 7): zuerst Handel, Dienstleistung, Handwerk. Der Plan rechnet damit; dieses
  Paket ist davon unabhängig, weil es keine Branche mitliefert. Bis B-01 zeigt die Seite nur „Eigene Auswahl" und die Module.
- ARCHITECTURE 4.5 nennt „Kacheln der Startseite", „Steuerprofil" und „Beispieldaten"; in den Dateien heißen sie `home`, `tax` und
  `sample`, wie B-01 und B-02 sie schon schreiben. `sample` ist nur ein Vermerk im Kopf: Anwenden legt nie Beispieldaten an.
- Die Klassen des Mockups (`mk-…`, `branch`, `extc`) sind Zeichnung. Gebaut wird mit `mat-card`, `mat-gallery`/`mat-tile`,
  `mat-itemlist`, `mat-chips`, `mat-switch`, `mat-pill`; fehlt etwas, kommt es als Vorschlag für MatUi, nicht in `app.css`.
- Eine Branche ist nie ein `if` im Code. Braucht sie ein Verhalten, das sich nicht als Modul, Einstellung, Feld oder Begriff
  ausdrücken lässt, fehlt ein Modul oder eine Einstellung; das wird ein Vorschlag, kein Sonderfall hier. Begriffe ersetzen nur Texte
  der Oberfläche: Schlüssel der API, Namen von Rechten und Ereignissen bleiben in jeder Branche gleich.

## Stand nach K-06

- **Format:** Kopf `id`, `version`, `icon` (Vorgabe `layers`), `order` (Vorgabe 100), `sample`; die Abschnitte wie oben. `menu.areaOrder`
  nennt die Bereiche mit ihren englischen Namen `sales`, `goods`, `finance`, `operations`. `lookups`: Liste →
  `{ "label": {de, en}, "values": [ { "key", "label": {de, en} } ] }` (`label` der Liste nur für `custom.*`). `fields`: Liste von
  `{ "record", "key", "type" (Name aus CustomFieldType, keine Reference), "label", "lookup", "section", "required" }`. `settings`:
  `"<modul>.<schlüssel>": Text | Zahl | true/false`, nur Einstellungen der Ebene Firma, keine Geheimnisse. Werte und Felder entstehen in der
  Sprache der Firma (`Company.Language`). Ein Name der Datei ist ihre Id; die Prüfung steht in `EditionRules.Problems`.
- **Entwicklung:** `src/MatBiz.Kernel/Editions/Development/muster.json` („Musterbranche“) gibt es nur mit `Modules:Sample` (wie das
  Beispielmodul); E2E `tests/e2e/flows/13-modules.mjs` wendet sie auf Klangwerk an und nimmt sie am Ende mit „Eigene Auswahl“ zurück.
- **Begriffe:** `TextCatalog.UseOverlay(ITextOverlay)` (neu, F-02-Naht) legt die Begriffe der Firma über den Katalog; `Text.T`, `Text.In`
  und `L` fragen zuerst dort (`TextCatalog.FindInCatalog`/`Has` fragen ohne). Gesetzt wird das je Anfrage (`app.UseEditionTerms()` nach
  `RequestCompanyMiddleware`) und bei jedem `IBizHost.RunAs` über die neue Naht `IActorScopeListener` in `ActorScope`. Ein Host ohne
  `ActorScope` (MatCloud später) muss beides selbst tun. Ein Begriff kann auch einen Bereich umbenennen (`kernel.Area.Operations`).
- **Branche je Firma:** `EditionState` (Singleton, `IDatabaseCache`) hält Firma → Branche im Speicher, wie `ModuleRegistry`.
  `IMenuAreas` ist jetzt `EditionMenuAreas` (scoped, `services.Replace`).
- **Anwenden:** Wer anwenden darf (`kernel.modules.manage`), bekommt für die Dauer des Anwendens auch die Rechte für Wertelisten,
  Felder, Einstellungen und Nummern (die Schritte rufen deren Dienste). Ein Schritt, der scheitert, landet als `EditionProblemDto` im
  Ergebnis; Module scheitern einzeln. Zeile `CompanyEdition` und Audit `edition.applied` (Zusammenfassung `<id> <version>`, als der
  Handelnde, beim Systemakteur „System“); zweimal anwenden schreibt die Zeile nicht neu. „Eigene Auswahl“ ist `ClearAsync` (auch
  `ApplyAsync(null)`), Zeile mit leerer `EditionId`.
- **Für spätere Pakete:** K-22 ruft `EditionService.ApplyAsync(id)` bzw. `ClearAsync()` als `BizActor.System(companyId)` und nimmt den
  Code `edition_unknown` (Feld `edition`); `EditionCatalog.All` liefert die Karten. K-18 (`home`), V-07 (`templates`), S-01 (`tax`)
  melden ihren Schritt mit `AddEditionStep<T>` an; bis dahin zeigt die Vorschau „wird noch nicht angewendet“. Für `sample` gibt es keinen
  Schritt: Die Seeder der Branchen (B-01 bis B-04) wenden ihre Branche selbst an. Die Tests bringen eigene Branchen über die interne
  `EditionSource` und ihre Namen über `tests/MatBiz.Tests/Resources/Texts` (`EditionsFactory`).
- **Seite:** Schalter = Formular mit `mat-switch`, `wwwroot/js/modules.js` sendet es bei Änderung, ohne Skript ein Knopf unter
  `noscript` (Vorschlag für MatUi: ein Schalter als Sendeknopf). Fehlen Voraussetzungen, fragt die Seite über `?ask=<id>` nach. Filter
  der Erweiterungen als `mat-seg` mit Links (`?filter=recommended|on`). Die zweite Zeile unter der Firma („Branche: …“) setzt
  `ShellFactory` für eine angemeldete Sitzung; bei „Eigene Auswahl“ bleibt sie leer.
- **Rahmen:** `_Layout.cshtml` des Hosts fängt die Sektion `TopActions` jetzt in einem Puffer (`PushWriter`); vorher landeten die
  Knöpfe einer Seite oberhalb des Rahmens (`RenderSectionAsync` schreibt an der Stelle des Aufrufs).
- **API:** `EditionsApi` hat zusätzlich `GET editions/current` (204 ohne Wahl); unbekannte Branche 404 `edition_unknown`.
