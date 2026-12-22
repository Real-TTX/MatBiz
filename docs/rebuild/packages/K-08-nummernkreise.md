---
id: K-08
title: Nummernkreise
phase: K
lane: server
repo: MatBiz
size: S
depends: [K-05]
status: fertig
---

# K-08 · Nummernkreise

## Ziel

Ein Dienst im Kern vergibt alle Nummern: Rechnungen, Angebote, Aufträge, Kunden, Artikel, Bestellungen. Jede Firma hat je Nummernkreis ein
Muster wie `RE-{YYYY}-{NNNN}`; die Nummer entsteht in der Transaktion des Aufrufers, lückenlos und nie doppelt, auch wenn zwei Belege im
selben Augenblick ausgestellt werden. Das ersetzt die vier Kopien von `NumberSequence` aus Generation 2 und ist Voraussetzung für den
Belegkern (V-04).

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 (Nummernkreise im Manifest), 5.1 und 5.2 (Festschreiben: Nummer in derselben Transaktion).
- MatBill, Stand `origin/dev`: `src/MatBill/Services/NumberService.cs` (`TakeAsync` mit `INSERT … ON CONFLICT … DO UPDATE … RETURNING`,
  `NextAsync` mit Überspringen belegter Nummern, `PeekAsync`, `SetNextCounterAsync`, `CanContinueAtAsync`) und
  `src/MatBill.Domain/Billing/NumberPattern.cs` (`Problem`, `PeriodKey`, `Format`, `Texts`).
- Branch `gen2`: `src/Modules/MatBiz.Modules.Invoicing/Services/InvoicingService.cs`, Methode `NextNumberAsync` (das, was abgelöst wird:
  Zähler je Modul-Schema, Präfix und Stellen als Einstellung); dieselbe Kopie liegt in `Crm`, `Products` und `Purchasing`.
- Paket K-01 (`BizDbContext`, Transaktionen), K-02 (Firma) und K-05 (`NumberRangeDefinition`, `IEditionStep`, `AddEditionStep<T>`).

## Umfang

1. **Muster:** `NumberPattern` kommt aus dem NuGet-Paket `MatBill.Domain` (Version 1.0.0, GitHub Packages), das `MatBiz.Domain` seit
   F-02 als einziges Paket bindet (siehe Hinweise). Platzhalter `{YYYY}`, `{YY}`, `{MM}` und genau ein Zähler
   `{N…}` mit so vielen Stellen wie N; höchstens 40 Zeichen. Der Zähler beginnt neu, wenn das Muster Jahr oder Monat enthält
   (`PeriodKey`: `2026`, `2026-10` oder leer).
2. **Erklärung eines Nummernkreises:** `NumberRangeDefinition(Key, LabelKey, DefaultPattern, ModuleId)` in `src/MatBiz.Kernel/Numbers/`
   (als Typ von K-05 angelegt, samt `NumberRange(…)` am `ModuleBuilder`), Schlüssel mit Modul-Präfix, z. B. `invoicing.invoice`,
   `sales.quote`, `contacts.contact` (Muster `K-{NNNNN}`), `items.goods` (`A-{NNNNN}`), `items.service` (`L-{NNNNN}`). Dieses Paket liest
   die Kreise der eingeschalteten Module aus dem Register; der Kern meldet eigene über `services.AddNumberRange(…)` an.
3. **Vergabe:** `INumbers.NextAsync(BizDbContext db, string range, DateOnly date, ct)` führt auf der Verbindung und in der Transaktion des
   übergebenen Kontexts genau eine Anweisung aus:
   `INSERT INTO kernel."NumberSequence" ("CompanyId","RangeKey","Period","LastValue",…) VALUES (…, 1, …) ON CONFLICT ("CompanyId","RangeKey","Period") DO UPDATE SET "LastValue" = "NumberSequence"."LastValue" + 1 … RETURNING "LastValue"`.
   Hat der Kontext keine offene Transaktion, lehnt der Dienst ab (`InvalidOperationException`): ohne Transaktion gäbe ein gescheitertes
   Speichern die Nummer nicht zurück. Die Zeile bleibt bis zum Ende der Transaktion gesperrt; ein zweiter Aufrufer wartet.
4. **Belegte Nummern überspringen:** Das Modul, dem der Kreis gehört, kann `INumberUsage` anmelden (`string Range`,
   `Task<bool> AnyInUseAsync(IReadOnlyList<string> numbers, ct)`, auch gelöschte Datensätze zählen). Ist eine Nummer schon vergeben (von
   Hand eingetragene Kundennummer, früheres Muster), nimmt `NextAsync` die nächste, höchstens 1000-mal. Das ist keine Lücke: die
   übersprungene Nummer existiert.
5. **Vorschau und Fortsetzen:** `PeekAsync` zeigt die Nummer, die als nächste käme, ohne sie zu nehmen (Entwurf eines Belegs).
   `SetNextAsync` lässt einen Kreis bei einem Zähler weiterlaufen (Übernahme aus einem anderen Programm): vorwärts immer, rückwärts nur,
   wenn `INumberUsage` für keine der Nummern dazwischen (höchstens 5000) einen Datensatz meldet; ohne `INumberUsage` nie rückwärts.
6. **Muster je Firma:** `NumberRange` hält das Muster, das eine Firma gewählt hat; fehlt die Zeile, gilt `DefaultPattern`. Speichern prüft
   mit `NumberPattern.Problem`. Die vier Fehlerschlüssel (`NumberPattern.Empty`, `.Counter`, `.TooLong`, `.Unknown`) werden auf eigene
   Schlüssel abgebildet (`numbers.pattern.empty`, `.counter`, `.tooLong`, `.unknown`), weil ein Schlüssel mit dem Namen seiner Datei
   beginnen muss (F-04); der Wortlaut ist der aus `NumberPattern.Texts`, ein Test hält beide gleich.
7. **Seiten** `/Settings/Numbers` (Tabelle: Name, Modul, Muster, nächste Nummer) und `/Settings/Numbers/Edit` (Muster mit Beispiel für
   heute, „Weiter bei"; Knöpfe unter dem Formular) in `src/MatBiz.Web/Pages/Settings/` mit `Layout = "_BizLayout"`, **API** wie unten,
   Texte `numbers.de.json` und `numbers.en.json` in `src/MatBiz.Web/Resources/Texts/`.
8. **Schritt einer Branche:** `NumberEditionStep : IEditionStep` (Typ aus K-05) für den Abschnitt `numbers` einer Branche (Nummernkreis →
   Muster), angemeldet mit `services.AddEditionStep<NumberEditionStep>()`. Die Vorschau nennt je Eintrag `Set`, `Skip` (die Firma hat
   schon ein eigenes Muster) oder `Unavailable` (Kreis unbekannt); Anwenden schreibt eine Zeile `NumberRange` nur, wo die Firma noch
   keine hat, und nur mit einem Muster, das `NumberPattern.Problem` annimmt. Ausgeführt wird der Schritt von K-06.

### Daten

Schema `kernel`, Entitäten `internal` als `IEntityTypeConfiguration` in `src/MatBiz.Kernel/Numbers/`, eine Migration von
`KernelDbContext` (K-01).

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `NumberRange` | `RangeKey`, `Pattern` (höchstens 40) | eindeutig (`CompanyId`, `RangeKey`); Spalten aus ARCHITECTURE 5.1; Änderungen stehen im Audit |
| `NumberSequence` | `CompanyId`, `RangeKey`, `Period` (höchstens 7), `LastValue` bigint, `UpdateDate` | eindeutig (`CompanyId`, `RangeKey`, `Period`); reiner Zähler ohne `BizEntity`: keine `AppId`, keine `Revision`, kein Audit, kein Eintrag im Änderungsprotokoll; geschrieben nur mit Roh-SQL |

### Dienste (Business)

- `INumbers` (öffentlich in `MatBiz.Kernel/Numbers`): `NextAsync(BizDbContext db, string range, DateOnly date, ct)` → `string`;
  `PeekAsync(string range, DateOnly date, ct)` → `string`.
- `NumberRangeService`: `ListAsync()` → `NumberRangeDto` (Schlüssel, Name, Modul, Muster, ist Standard, nächste Nummer),
  `GetAsync(key)`, `SaveAsync(key, NumberRangeInput)` (Muster, optional nächster Zähler), `ResetPatternAsync(key)`.
- `INumberUsage` (Naht für Module), `NumberRangeDefinition`.
- DTOs in `src/MatBiz.Contracts/Numbers/`. Eine Firma wird immer aus `IBizHost.Actor` genommen, nie als Parameter übergeben.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Settings/Numbers`, `/Settings/Numbers/Edit` |
| API | `GET /api/apps/v1/numbers`, `GET /api/apps/v1/numbers/{key}`, `PUT /api/apps/v1/numbers/{key}` (als `NumbersApi.Map(RouteGroupBuilder)` in `src/MatBiz.Web/Api/Kernel/NumbersApi.cs`). Es gibt keinen Endpunkt, der eine Nummer vergibt: das tut nur die Aktion eines Moduls |
| Rechte | `kernel.numbers.manage` (Konstante in `src/MatBiz.Contracts/Rights/KernelRights.cs` wie in K-02, geprüft mit `Actor.Has(…)`; die Zuteilung an Rollen folgt mit K-04) |
| Ereignisse | keine |
| Einstellungen | keine eigenen; das Muster ist die Einstellung |
| Erweiterungspunkte | `AddNumberRange`, `INumberUsage`; meldet den `IEditionStep` für den Abschnitt `numbers` an |

## Nicht im Umfang

- Die Nummernkreise der Module selbst (`invoicing.invoice`, `sales.quote` …) und der Aufruf beim Ausstellen: V-04 und die Modulpakete.
- Manifest und das Ausblenden der Kreise ausgeschalteter Module: K-05. Lesen und Anwenden einer Branche: K-06;
  hier nur der Schritt für `numbers` (Schritt 8).
- Eigene Zähler je Vertriebskanal oder je API-Schlüssel (in MatBill `invoice:client:<id>`): E-03, falls gebraucht.
- Ein Geschäftsjahr, das vom Kalenderjahr abweicht: kein Paket; die Periode folgt dem Datum, das der Aufrufer übergibt.

## Fertig, wenn

- [x] `NumberTests.Twenty_numbers_taken_at_once_are_twenty_different_numbers_without_a_gap` (20 gleichzeitige Transaktionen, gegen PostgreSQL).
- [x] `A_transaction_that_fails_gives_its_number_back` (Nummer nehmen, zurückrollen, die nächste Vergabe liefert dieselbe Nummer).
- [x] `Taking_a_number_outside_a_transaction_is_refused`.
- [x] `The_counter_starts_again_with_the_year_or_the_month_of_the_pattern` und `Two_companies_count_on_their_own`.
- [x] `A_number_that_is_already_in_use_is_skipped` und `A_range_goes_back_only_over_numbers_nobody_carries` (Test-Umsetzung von `INumberUsage`).
- [x] `A_pattern_without_a_counter_or_with_an_unknown_placeholder_is_refused`; die vier Fehlertexte stehen deutsch und englisch im Katalog.
- [x] `PUT /api/apps/v1/numbers/{key}` ohne `kernel.numbers.manage` antwortet 403; mit altem `revision` antwortet es `409`.
- [x] `NumberEditionStepTests.An_edition_sets_a_pattern_only_where_the_company_has_none`: ein eigenes Muster bleibt, ein unbekannter
      Kreis erscheint als `Unavailable`, ein ungültiges Muster wird nicht geschrieben, zweimal anwenden ändert nichts.
- [x] Die Seite zeigt beim Tippen des Musters ein Beispiel und ist bei 390 px bedienbar.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- **`MatBill.Domain` als Abhängigkeit:** `MatBiz.Domain` hat keine Abhängigkeit außer reinen Domain-Paketen; `MatBill.Domain` 1.0.0
  wird unverändert genutzt, niemand ändert das Repo MatBill, neue Regeln entstehen in `MatBiz.Domain`. Verweis, Zuordnung in
  `nuget.config` und die Liste erlaubter Domain-Pakete im Architekturtest bringen F-02 und F-04; so kann auch der Desktop-Client Muster
  prüfen. Die deutschen Platzhalter `{JJJJ}` und `{JJ}` bleiben gültig.
- `BizDbContext` ist die öffentliche Basisklasse; ein Modul übergibt seinen `internal` Kontext als diesen Typ. `INumbers` schreibt
  nichts über den Kontext des Kerns, sonst läge die Nummer in einer anderen Transaktion als der Beleg.
- Die Seiten brauchen das Layout aus F-05 (M0) und eine Anmeldung (K-03, nicht in `depends`). Ist K-03 noch nicht in `next`, liefert
  das Paket Dienst, API-Abbildung und Tests und vermerkt die fehlenden Seiten hier.
- Ein geändertes Muster kann die Periode wechseln (von `2026` auf leer); der Zähler der neuen Periode beginnt dann bei 1. Die Seite sagt
  das beim Speichern und bietet „Weiter bei" an.
- Lückenlosigkeit gilt je Kreis und Periode. Wer eine Nummer nimmt und den Datensatz danach verwirft, erzeugt eine Lücke: Steuerlich
  relevante Belege (Rechnung, Gutschrift/Korrektur, Lieferschein, wenn so eingestellt) nehmen die Nummer deshalb erst beim Ausstellen,
  lückenlos (im Entwurf `PeekAsync`). Angebote und Aufträge dürfen sie schon beim Anlegen nehmen (`NumberAt.Created` aus V-04, wie im
  Mockup 04: „AN-2026-0193, Entwurf"); dort ist eine Lücke unschädlich.

### Umsetzung (22.12.2026)

- **Daten** (`src/MatBiz.Kernel/Numbers/NumberRecords.cs`, eine Migration `NumberRanges` nach `ModuleState`): `NumberRange`
  (`CompanyEntity`, auditiert, eindeutig je Firma und Kreis über einen gefilterten Index `UpdateState <> 0`; „Standard wiederherstellen"
  löscht die Zeile weich, ein neues eigenes Muster legt eine neue an) und `NumberSequence` (ohne `BizEntity`, Primärschlüssel
  `CompanyId`, `RangeKey`, `Period`; das Ziel von `ON CONFLICT`). Roh-SQL nennt das Schema mit dem Präfix des Hosts
  (`BizDbContext.SchemaPrefix`).
- **Vergabe:** `INumbers` (öffentlich) setzt der interne `NumberService` um. `NextAsync` prüft die offene Transaktion des übergebenen
  Kontexts (sonst `InvalidOperationException`) und dass der Kontext in derselben Firma arbeitet; das Muster liest er über den Kontext
  des Kerns (nur lesen). Eine nach 1000 übersprungenen Nummern immer noch belegte Nummer wird nicht zurückgegeben, sondern
  `numbers_in_use` geworfen (MatBill gab sie zurück); die Transaktion des Aufrufers scheitert und gibt alle Zähler zurück.
  `SetNextAsync` sperrt erst die Zählerzeile (Upsert, der den Wert behält), prüft dann rückwärts über `INumberUsage` und setzt sie in
  derselben Transaktion: zwischen Prüfung und Setzen nimmt niemand eine Nummer.
- **Architektur-Ausnahme:** `INumbers` steht in `DataTests.LeakingServiceExceptions`, weil `NextAsync` den Kontext des Aufrufers
  (`BizDbContext`) nimmt; mehr Datentypen sind nicht öffentlich.
- **Anmeldung:** `services.AddNumberRange(key, labelKey, pattern)` (Kern, über `DescribeKernel`), `services.AddNumberUsage<T>()`
  (scoped, damit die Umsetzung den Kontext des Moduls im selben Aufruf liest). `NumberEditionStep` ist `internal` mit öffentlichem
  Konstruktor und wird wie verlangt mit `services.AddEditionStep<NumberEditionStep>()` angemeldet.
- **`NumberRangeService`:** wie im Paket; zusätzlich `SetNextAsync(key, next)` und `ExampleAsync(key, pattern, next)` (das Beispiel der
  Seite, mit Problemtext und ob das Muster in einer anderen Periode zählt). `SaveAsync` und `ResetPatternAsync` nehmen wie bei K-02
  optional die gesehene `revision`; hat die Firma kein eigenes Muster mehr, ist eine genannte Revision ein Konflikt. Ein Muster, das dem
  Standard gleicht, legt ohne eigene Zeile keine an. Lesen darf jedes Mitglied (Liste, API `GET`), ändern nur mit
  `kernel.numbers.manage`; „heute" ist das Datum in der Zeitzone der Firma (`ICompanyClock`, R-01). Die vier Problemschlüssel bildet
  `NumberRangeService.ProblemKeys` ab (`ProblemOf(pattern)`), ein Test hält die Texte gleich mit `NumberPattern.Texts`.
- **Branchen-Schritt:** Abschnitt `numbers` ist ein Objekt Kreis → Muster. Bekannt ist ein Kreis, den irgendein installiertes Modul
  erklärt (nicht nur eingeschaltete: K-06 schaltet vor den Schritten ein). Ein ungültiges Muster erscheint wie ein unbekannter Kreis als
  `Unavailable`; ein doppelt genannter Kreis wird einmal gesetzt.
- **Seiten:** `/Settings/Numbers` (Tabelle mit `data-label`) und `/Settings/Numbers/Edit?key=…` (Muster, Beispiel für heute, Hinweis
  auf die neue Periode, „Weiter bei", „Standard wiederherstellen"). Das Beispiel beim Tippen rechnet der Server (`?handler=Example`,
  JSON), `src/MatBiz.Web/wwwroot/js/numbers.js` fragt nur (erste statische Datei von MatBiz.Web, unter `/_content/MatBiz.Web/`).
  Ein Muster mit neuer Periode bleibt nach dem Speichern auf der Seite und sagt die nächste Nummer. Ohne Firma 404, ohne Recht 403.
  Einmalig mit Playwrights Headless-Shell gegen die Test-App über Kestrel geprüft (1360 px hell, 390 px dunkel): kein waagrechtes
  Scrollen, Beispiel folgt dem Tippen (auch Problemtext, Periodenhinweis, „Weiter bei"), Speichern im Bild, keine Konsolenfehler.
  Menüeintrag fehlt (K-11).
- **API:** `NumbersApi.Map` ist nicht eingehängt (K-16); die Tests hängen sie über einen `IStartupFilter` ein (`NumbersFactory`).
  Fehler über `CompanyApi.Run` (403 `forbidden`, 404 `not_found`/`no_company`, 409 `conflict` mit `currentRevision`, sonst 400).
- `MatBiz.Contracts` 0.8.0 (`Numbers/NumberRangeDtos.cs`: `NumberRangeDto`, `NumberRangeInput`, `NumberExampleDto`;
  `KernelRights.NumbersManage`). Texte `numbers.de.json`/`numbers.en.json`.
- **Tests** (`tests/MatBiz.Tests/Numbers`): Testmodul `tally` mit drei Kreisen (Jahr, Monat, ohne Periode) und `INumberUsage` für zwei,
  dazu ein Kreis des Kerns; Nummern werden mit dem Kontext des Beispielmoduls genommen. Gleichzeitigkeit: 20 Transaktionen auf eigenen
  Verbindungen starten gemeinsam (dazu 15, von denen jede dritte zurückrollt: die bestätigten sind lückenlos 1–10).
- **Für V-04 und die Module:** Nummer mit `INumbers.NextAsync(db, range, date)` im eigenen `BeginTransactionAsync` nehmen und im selben
  Commit speichern; im Entwurf `PeekAsync`. Ein Modul, dessen Nummern auch von Hand vergeben werden, meldet `INumberUsage` an.
