---
id: K-22
title: Branche bei der Einrichtung wählen
phase: K
lane: server
repo: MatBiz
size: S
depends: [K-03, K-06]
status: fertig
---

# K-22 · Branche bei der Einrichtung wählen

## Ziel

Wer MatBiz zum ersten Mal einrichtet oder eine weitere Firma anlegt, wählt dabei die Branche. Die gewählte Branche schaltet ihre Module
ein; vorher hat eine neue Firma kein einziges Modul an. „Eigene Auswahl" heißt: alle Kernmodule. So beginnt jede Firma mit genau dem
Menü, das zu ihr passt, statt mit allen Kernmodulen und einem Umweg über die Seite „Module".

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 4.2 (Schalten), 4.4 (Katalog: zehn Kernmodule) und 4.5 (Branchen).
- K-02: `CompanyService.CreateAsync`, `ICompanySetupStep` (K-04 `RoleDefaults`, K-05 `ModuleDefaults`), `CompanyInput`, `CompanyDemo`,
  die Seite zum Anlegen einer Firma (nach G6 unter `/Settings/Companies/Edit`; in älteren Fassungen von K-02 `/Admin/Companies/Edit`).
- K-03: `SetupService.RunAsync(SetupInput)`, Seite `/Account/Setup`, `SeedAdministratorAsync` (Start ohne Bildschirm).
- K-05: `ModuleDefaults : ICompanySetupStep`, `ModuleSwitchService.EnableAsync(id, withRequirements)`, Regel „ohne Zeile ist ein
  Kernmodul an", Test `DefaultsTests.A_new_company_gets_its_core_modules_and_their_OnEnabledAsync`.
- K-06: `EditionCatalog.All()`, `EditionService.PreviewAsync`, `ApplyAsync`, Tabelle `kernel.CompanyEdition`, Karten der Seite
  „Module" (Symbol, Name, Kurztext), Texte `editions.*.json`.
- F-06: `BizFactory.CreateCompanyAsync(name)`, `IDemoData`, `--demo`.

## Umfang

1. **Keine Module vor der Branche.** `ModuleDefaults` (K-05) schreibt für eine **neue** Firma je installiertem Modul eine Zeile
   `ModuleState` mit `IsEnabled = false` und ruft kein `OnEnabledAsync`. Damit greift die Regel „ohne Zeile ist ein Kernmodul an" für
   neue Firmen nicht mehr. Der Durchgang beim Start (Modul, das mit einem Update kommt, in bestehenden Firmen) bleibt, wie K-05 ihn baut.
2. **Anlegen mit Branche.** Neuer Dienst `CompanyCreationService` in `src/MatBiz.Kernel/Editions/`:
   `CreateAsync(CompanyInput company, string? editionId, ct)` → `CompanyCreatedDto(CompanyId, EditionResultDto)`. Ablauf: Branche
   prüfen (unbekannt: `BizException` mit Code `edition_unknown` am Feld `edition`), dann `CompanyService.CreateAsync` (eigene
   Transaktion), danach mit `IBizHost.RunAs(BizActor.System(companyId))` die Wahl anwenden:
   - eine Branche: `EditionService.ApplyAsync(editionId)` (K-06, schaltet `modules.on` mit ihren Voraussetzungen ein);
   - `null` oder leer („Eigene Auswahl"): jedes Modul mit `Tier.Core` über `ModuleSwitchService.EnableAsync(id, true)` einschalten und
     `CompanyEdition` mit leerer `EditionId` schreiben.
   Scheitert ein Schritt, bleibt die Firma bestehen; das Ergebnis nennt, was nicht ging, und die Seite führt auf `/Settings/Modules`.
3. **Ersteinrichtung** (K-03): `SetupInput` bekommt `EditionId`; `/Account/Setup` zeigt unter den Feldern der Firma die Wahl der
   Branche als Karten (Symbol, Name, Kurztext aus `editions.<id>.Name`/`.Text`, zuletzt „Eigene Auswahl: alle Kernmodule"), als
   Radiogruppe in `mat-gallery`/`mat-tile` (kein Skript nötig). `SetupService.RunAsync` ruft statt `CompanyService.CreateAsync` jetzt
   `CompanyCreationService.CreateAsync`. Vorauswahl: „Eigene Auswahl"; ohne Branchendatei (vor B-01) steht nur sie da.
4. **Firma anlegen** (K-02, Seite zum Anlegen unter `/Settings/Companies/Edit`): beim Anlegen dieselbe Wahl; beim Bearbeiten einer
   bestehenden Firma erscheint sie nicht (die Branche wechselt man auf `/Settings/Modules`, K-06). Ein Verwalter ohne Firma (Start
   ohne Bildschirm, K-03) landet auf dieser Seite und wählt dort.
5. **Vorschau in einem Satz:** unter der Wahl steht, was eingeschaltet wird („Handel schaltet 12 Module ein: …"), aus
   `EditionService.PreviewAsync` (für „Eigene Auswahl" die Kernmodule aus `IModules.All`). Kein Dialog, keine zweite Seite.
6. **Demodaten und Tests:** `CompanyDemo` (K-02) legt Klangwerk über `CompanyCreationService` mit „Eigene Auswahl" an; die Seeder
   der Branchen (B-01 bis B-04) wenden danach ihre Branche an wie bisher. `BizFactory.CreateCompanyAsync(name, edition = "")`
   bekommt den Parameter; ohne ihn entsteht die Firma mit allen Kernmodulen, so bleiben bestehende Tests gültig.
7. Texte in `editions.de.json`/`.en.json` (Überschrift „Branche", Satz der Vorschau, „Eigene Auswahl") und `account.*.json`.

### Daten

Keine neue Tabelle. `kernel.ModuleState` (K-05) bekommt für neue Firmen ausgeschaltete Zeilen; `kernel.CompanyEdition` (K-06) entsteht
beim Anlegen, auch für „Eigene Auswahl".

### Dienste (Business)

- `CompanyCreationService`: `CreateAsync(CompanyInput, editionId, ct)`, `ChoicesAsync(ct)` → Liste von `EditionChoiceDto(Id, Name, Text,
  Icon, ModuleCount)`, zuletzt die Wahl „Eigene Auswahl" mit leerer `Id`. DTOs in `src/MatBiz.Contracts/Editions/`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Account/Setup` (Feld „Branche"), `/Settings/Companies/Edit` (nur beim Anlegen) |
| API | keine neue; Firmen legt nur ein Verwalter im Web an (K-02) |
| Rechte | wie K-02: Firmen anlegen nur Verwalter der Installation; die Ersteinrichtung braucht keines |
| Ereignisse | keine eigenen; `kernel.company.created` (K-02) und `kernel.module.enabled` (K-05) entstehen wie bisher |

## Nicht im Umfang

- Format, Anwenden, Seite „Module" und das spätere Wechseln der Branche: K-06. Inhalt der Branchen: B-01 bis B-04.
- Beispieldaten in einer echten Firma: nie; Beispieldaten nur mit `--demo` als eigene Firma (F-06, B-01 bis B-04).
- Rollen einer neuen Firma (K-04) und Mitgliedschaft (K-02) bleiben unverändert.

## Fertig, wenn

- [x] `CreationTests.A_new_company_has_no_module_before_its_edition_is_applied` (Firma direkt über `CompanyService` angelegt: alle Module aus).
- [x] `CreationTests.An_edition_switches_on_its_modules_with_their_requirements` mit einer Testbranche aus dem Testprojekt.
- [x] `CreationTests.Own_choice_switches_on_every_core_module_and_no_extension` und schreibt `CompanyEdition` mit leerer Id.
- [x] `CreationTests.An_unknown_edition_is_refused_at_its_field_and_no_company_is_made`.
- [x] `CreationTests.A_failing_OnEnabledAsync_keeps_the_company_and_names_the_module`.
- [x] Der Test aus K-05 heißt jetzt `A_new_company_gets_the_modules_of_its_edition_and_none_before`; `…A_module_that_arrives_with_an_update_is_prepared_at_start` bleibt grün.
- [x] `SetupTests.The_setup_asks_for_the_edition_and_applies_it` (Port des Tests aus K-03 um die Branche erweitert).
- [x] Ende zu Ende (Rahmen aus F-06): Ersteinrichtung mit „Eigene Auswahl", danach als Verwalter eine zweite Firma mit einer Testbranche
      anlegen; das Menü der zweiten Firma zeigt genau deren Module. Beide Seiten sind bei 390 px bedienbar.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- **Entscheidung des Inhabers** (G16, Konsolidierung 14.12.2026): Die Branche wird beim Anlegen gewählt, vorher hat eine Firma keine
  Module, „Eigene Auswahl" sind alle Kernmodule. Damit zeigt auch Handel neun von zehn Kernmodulen, wenn `documents` (V-13) nicht in
  `modules.on` steht.
- K-05 beschreibt `ModuleDefaults` noch mit „schreibt die Zeilen der Kernmodule"; dieses Paket ändert genau diese Stelle und ihren Test.
  `IsOn` selbst bleibt unverändert.
- Anwenden läuft als System-Akteur der neuen Firma, weil der Verwalter dort (noch) kein Mitglied sein muss. Das Recht prüft die Seite
  vorher (`Actor.IsAdmin`); `EditionService` darf für den System-Akteur `kernel.modules.manage` nicht verlangen (K-06 sagt das zu).
- Firma anlegen und Branche anwenden sind zwei Transaktionen, weil `OnEnabledAsync` der Module eigene Kontexte nutzt. Ein halber Stand
  ist kein Fehler der Daten: Die Seite „Module" zeigt ihn, und Anwenden lässt sich wiederholen (K-06: zweimal anwenden ändert nichts).

## Stand nach K-22

- **Neue Firma:** `ModuleDefaults.RunAsync` (der Schritt beim Anlegen) schreibt je installiertem Modul eine Zeile `IsEnabled = false` und
  ruft kein `OnEnabledAsync`; `PrepareAsync` (Durchgang beim Start, Modul mit einem Update) ist unverändert. Eine Firma, die nur
  `CompanyService.CreateAsync` anlegt, hat also kein Modul an.
- **Anlegen mit Branche:** `CompanyCreationService` (`src/MatBiz.Kernel/Editions/`): `Check(editionId)` (wirft `edition_unknown` am Feld
  `edition`), `CreateAsync(CompanyInput, editionId, ct)` → `CompanyCreatedDto(CompanyId, Edition)`, `ChoicesAsync(ct)` →
  `EditionChoiceDto(Id, Name, Text, Icon, ModuleCount, Modules)` (zusätzlich `Modules`: die Namen für den Satz der Vorschau; zuletzt
  „Eigene Auswahl“ mit leerer Id). Anwenden läuft in einem eigenen Scope als `BizActor.System(firma)` mit der Sprache des Aufrufers über
  `EditionService.ApplyAsync` (leer = `ClearAsync`); eine Ausnahme dort wird zu einem `EditionProblemDto`, die Firma bleibt.
- **Vorschau:** rechnet `ChoicesAsync` ohne Firma aus Datei und Register (`modules.on` mit Voraussetzungen, nur installierte; „Eigene
  Auswahl“: die Kernmodule), weil `EditionService.PreviewAsync` eine Firma braucht. Für eine neue Firma ist das dasselbe.
- **Seiten:** Teilansicht `Pages/Shared/_EditionChoice.cshtml` mit `EditionChoiceView` (MatBiz.Web), von `/Account/Setup` (Host) und
  `/Settings/Companies/Edit` (nur beim Anlegen) benutzt; Feld `Edition`. Karten als `mat-choices`/`mat-choice` (MatUis Radiokarte, wählt
  ohne Skript und zeigt die Wahl per `:has(input:checked)`), nicht `mat-gallery`/`mat-tile`, das keine Radiowahl kennt. Den Satz unter der
  Wahl zeichnet der Server für die gewählte Karte; `wwwroot/js/edition-choice.js` zeigt nach einem Klick den der neuen Wahl.
- **Halber Stand:** Setup meldet an und führt auf `/Settings/Modules` (Flash „account.Setup.EditionProblems“); „Firma anlegen“ setzt das
  Firmen-Cookie auf die neue Firma (`SwitchModel.Remember`, neu herausgezogen) und führt ebenso dorthin (Flash
  „editions.Choice.Problems“). Ohne Problem bleibt „Firma anlegen“ wie bisher (zurück zur Liste, kein Wechsel).
- **Demo und Tests:** `CompanyDemo` legt Klangwerk mit „Eigene Auswahl“ an (Klangwerk hat damit eine Zeile `CompanyEdition` mit leerer Id).
  `BizFactory.CreateCompanyAsync(name, edition, params members)` als Überladung neben `CreateCompanyAsync(name, params members)` (= „Eigene
  Auswahl“), weil ein Standardwert vor `params long[]` die bestehenden Aufrufe mit Mitgliedern bräche. Testbranche `werkstatt` in
  `CreationFactory` (`tests/MatBiz.Tests/Editions/CreationTests.cs`).
- **E2E:** `tests/e2e/flows/14-edition-setup.mjs`. Die Ersteinrichtung braucht eine leere Installation: Mit `MATBIZ_TEST_DB` (unter
  `serve.mjs`) startet der Flow einen zweiten MatBiz aus demselben Build auf einer eigenen Datenbank (Log `artifacts/setup.log`), schaut
  die Seite bei 1360 px an, richtet bei 390 px mit „Eigene Auswahl“ ein und räumt danach auf; ohne die Variable lässt er diesen Teil aus.
  Danach legt er als Testkonto eine Firma mit der Musterbranche an, wechselt hinein, prüft das Menü und wechselt zurück zu Klangwerk.
- **Contracts 0.22.0** (neu `EditionChoiceDto`, `CompanyCreatedDto`; auf K-12 mit 0.21.0). Angepasste Tests anderer Pakete: `EditionTests`
  (Audit hat zusätzlich „own choice“ vom Anlegen), `EditionPageTests` (eine neue Firma hat „Eigene Auswahl“ statt 204; 204 prüft jetzt
  `CreationTests`), `ChangesTests` (eine Seite liest 2000 Zeilen, ein zweimal geänderter Datensatz ist ein Eintrag).
