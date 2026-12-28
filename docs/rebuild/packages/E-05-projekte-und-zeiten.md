---
id: E-05
title: Projekte & Zeiten
phase: E
lane: server
repo: MatBiz
size: L
depends: [V-09]
status: fertig
---

# E-05 · Projekte & Zeiten

## Ziel

Wer nach Aufwand arbeitet (Agentur, Büro, Beratung, Handwerk im Stundenlohn), führt Projekte für Kunden mit einem Budget aus Stunden und
Geld, Meilensteinen und den Stunden, die Personen darauf buchen. Abrechenbare, noch nicht berechnete Stunden werden mit einem Klick zu
einem Rechnungsentwurf, und jede Stunde wird genau einmal berechnet. Das Modul `projects` ist eine Erweiterung; die Regeln für Projekte
und Zeiten kommen aus dem geparkten Modul von Generation 2, die Abrechnung ist neu.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3, 5.1, 5.2 und 5.5.
- Vorlage in Generation 2 (Branch `gen2`), seit 1.11.2026 geparkt und seither nicht an die Plattform angepasst, alles unter
  `parked/Modules/MatBiz.Modules.Projects/`: `Data/ProjectsDbContext.cs` (`Project`, `Milestone`, `TimeEntry`, `ProjectStatus`,
  Indizes, Spaltentypen), `Services/ProjectService.cs` (`ProgressOf`, `TakesHours`, `SaveAsync`, `AddMilestoneAsync`,
  `ToggleMilestoneAsync`, `BookAsync`, `RemoveTimeAsync`, dazu `ProjectTile`, `ProjectSearch`, `TimeExport`), `ProjectsModule.cs`
  (Rechte, Ereignisse, Menü), `Api/ProjectsApi.cs`, `Areas/projects/Pages/`. Dazu `parked/tests/ProjectsTests.cs` (ein Test kommt mit).
- Pakete V-04 (`IDocuments.CreateAsync`, `DocumentInput`), V-09 (`IInvoiceReader`, Ereignisse), V-01 (`IContactReader`), V-02
  (`IItemReader`), K-08 (`INumbers`); das fertige Paket E-09 als Muster für „Auftrag wird Rechnungsentwurf“.

## Umfang

**Sitzung 1: Modul, Regeln, Projekte, Meilensteine, Zeiten.**

1. Projekt `src/Modules/MatBiz.Projects` (`Models/`, `Data/` internal mit `ProjectsDbContext : BizDbContext` und Schema `projects`,
   `Business/`) und `ProjectsModule : IBizModule`: Id `projects`, `Tier = Extension`, Bereich „Betrieb“, `Requires = [contacts]`,
   `Uses = [invoicing, items]`, Symbol `briefcase`, Menü („Projekte“, „Meine Zeiten“), Nummernkreis `projects.project` (Muster
   `P-{NNNNN}`), Features `projects` und `projects.billing`. Die eigene Tabelle `NumberSequence` aus Generation 2 entfällt (K-08).
2. Reine Regeln nach `MatBiz.Domain/Projects/ProjectRules.cs`: Fortschritt (gebuchte und abrechenbare Stunden, Anteil am
   Stundenbudget in ganzen Prozent, erledigte Meilensteine, Wert = abrechenbare Stunden × Stundensatz auf zwei Stellen), `TakesHours`
   (nur `Planned` und `Active`), Prüfung einer Buchung (Viertelstunden, mehr als 0, höchstens 24 je Eintrag und je Person und Tag,
   höchstens sieben Tage im Voraus), Budgetwarnung (Schwelle in Prozent von Stunden oder Betrag).
3. `ProjectService`: Projekte anlegen und ändern (Name bis 200 Zeichen, Ende nicht vor Beginn, Budget und Stundensatz nicht negativ,
   Leitung muss Mitglied der Firma sein), Meilensteine anlegen, abhaken, entfernen. Der Kunde kommt als `AppId` mit dem Namen als
   Momentaufnahme über `IContactReader`.
4. `TimeService`: Stunden bucht eine Person für sich selbst (`Actor` aus `IBizHost`); ein API-Schlüssel ohne Person wird abgelehnt.
   Für andere bucht nur, wer `projects.write` hat. Eigene Einträge lassen sich ändern und entfernen, solange sie nicht berechnet
   sind. Überschreitet eine Buchung die Schwelle des Budgets, erscheint `projects.budget.reached` einmal je Projekt und Schwelle.

**Sitzung 2: Abrechnung nach Aufwand.**

5. Reine Regel `MatBiz.Domain/Projects/TimeBilling.cs`: macht aus Einträgen Rechnungspositionen in einer von drei Gruppierungen:
   `Total` (eine Position mit der Summe), `PerPerson` (eine je Person), `PerEntry` (eine je Eintrag mit Datum und Tätigkeit). Menge
   in Stunden, Einzelpreis = Stundensatz des Projekts, sonst die Einstellung `hourlyRate`.
6. `ProjectBillingService`: `PreviewAsync` zeigt, was abgerechnet würde. `BillAsync` legt einen Abrechnungslauf (`BillingRun`) an,
   hängt die Einträge an ihn und erzeugt über `IDocuments.CreateAsync("invoicing.invoice", …)` einen Rechnungsentwurf mit dem Kunden
   des Projekts, dem Leistungszeitraum vom ersten bis zum letzten Eintrag und der Projektnummer in `Reference`. Projekt-Schema und
   Belegkern schreiben nicht in einer Transaktion: Ein wiederholter Aufruf findet den offenen Lauf und liefert denselben Entwurf.
7. Rückweg: Mit `invoicing.invoice.issued` steht der Lauf auf `Issued`, und seine Einträge ändern sich nie mehr; mit
   `invoicing.invoice.cancelled` werden sie wieder frei, ebenso mit `kernel.document.deleted` (gelöschter Entwurf, V-04). Handler
   idempotent; `OnEnabledAsync` gleicht über `IInvoiceReader.GetAsync` ab, was während der Pause geschah.
8. Ist `invoicing` aus, sind Abrechnung, Feature `projects.billing` und Recht `projects.bill` ausgeblendet; Zeiten laufen weiter.

**Sitzung 3: Seiten, API, Beiträge, Ende zu Ende.**

9. Seiten in `src/MatBiz.Web/Areas/projects/Pages` mit dem Listen-Baukasten (K-12): `Index` (Status, Kunde, Budget als `mat-meter`),
   `Details` (Reiter Übersicht, Meilensteine, Zeiten, Abrechnung), `Edit`, `Times` („Meine Zeiten“: Woche, schnelle Buchung, Summe
   je Tag), `Times/All` (Filter nach Projekt, Person, Zeitraum, abrechenbar, berechnet), `Bill` (Vorschau, „Rechnungsentwurf anlegen“).
10. API in `src/MatBiz.Web/Api/projects`; Seiten und API rufen dieselben Dienste. Nach außen gilt immer die `AppId`.
11. Beiträge: Reiter „Projekte“ am Kontakt (`IRecordTabs`), Kachel „Offene Stunden / Projekte über Budget“ (`ITile`), Suche, eigene
    Felder für `projects.project` (K-10), CSV-Quelle „Projektzeiten“ nach `TimeExport` (`IExportSource`, K-21).
12. Texte in `Resources/Texts/projects.de.json` und `projects.en.json`, Vertragsdateien, Demodaten „Klangwerk“ (ein Projekt mit Zeiten).

### Daten

Schema `projects`, Pflichtspalten aus ARCHITECTURE 5.1; Kontakt, Artikel und Beleg als `AppId`, Person als `PersonId` wie in K-03, ohne Fremdschlüssel.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `Project` | `Number`, `Name`, `Status` (Planned, Active, OnHold, Completed, Cancelled), `ContactId`, `ContactName`, `ManagerId`, `StartDate`, `EndDate`, `BudgetHours` numeric(10,2), `BudgetAmount` numeric(18,2), `HourlyRate` numeric(10,2), `ItemId` (Leistung für die Stundenposition, optional), `WarnedAtPercent`, `Description`, `CustomValues` jsonb | `Number` eindeutig je Firma unter den nicht gelöschten Zeilen |
| `Milestone` | `ProjectId`, `Name`, `DueDate`, `DoneDate` | Fremdschlüssel im eigenen Schema, löscht mit dem Projekt |
| `TimeEntry` | `ProjectId`, `PersonId`, `WorkDate`, `Hours` numeric(6,2), `Description` (bis 500), `Billable`, `BillingRunId` | Index (`CompanyId`, `PersonId`, `WorkDate`); mit `BillingRunId` gesperrt |
| `BillingRun` | `ProjectId`, `FromDate`, `ToDate`, `Grouping`, `Hours`, `Amount`, `DocumentId`, `DocumentNumber`, `Status` (Open, Drafted, Issued, Discarded) | höchstens ein Lauf im Status `Open` oder `Drafted` je Projekt (eindeutiger Teilindex) |

### Dienste (Business)

- `ProjectService`: `ListAsync(ProjectQuery)`, `FindAsync(id)`, `SaveAsync(ProjectInput)`, `DeleteAsync(id, revision)`,
  `AddMilestoneAsync(id, MilestoneInput)`, `ToggleMilestoneAsync(id, milestoneId)`, `RemoveMilestoneAsync(id, milestoneId)`.
- `TimeService`: `ListAsync(TimeQuery)`, `WeekAsync(personId, monday)`, `BookAsync(TimeInput)`, `UpdateAsync(id, TimeInput, revision)`,
  `RemoveAsync(id, revision)`. `ProjectBillingService`: `PreviewAsync(projectId, BillingInput)`, `BillAsync(…)`, `RunsAsync(projectId)`.
- DTOs in `MatBiz.Contracts/Projects`: `ProjectDto` (mit `BookedHours`, `BillableHours`, `UnbilledHours`, `UsedPercent`, `Value`),
  `ProjectInput`, `ProjectQuery`, `MilestoneDto`, `MilestoneInput`, `TimeEntryDto`, `TimeInput`, `TimeQuery`, `BillingInput`
  (`From`, `To`, `Grouping`), `BillingPreviewDto`, `BillingRunDto`, `ProjectEvent`, `TimeEvent`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/projects`, `/projects/Details`, `/projects/Edit`, `/projects/Bill`, `/projects/Times`, `/projects/Times/All` |
| API | unter `/api/apps/v1/projects`: `GET/POST projects`, `GET/PUT/DELETE projects/{id}`, `POST projects/{id}/milestones`, `POST projects/{id}/milestones/{milestoneId}/toggle`, `DELETE projects/{id}/milestones/{milestoneId}`, `GET/POST times`, `PUT/DELETE times/{id}`, `GET projects/{id}/billing/preview`, `POST projects/{id}/bill`, `GET projects/{id}/billing/runs` |
| Rechte | `projects.read`, `projects.write`, `projects.book` (eigene Stunden), `projects.bill`, `projects.export` |
| Ereignisse | veröffentlicht `projects.project.created`, `…updated`, `…completed`, `projects.time.booked`, `projects.budget.reached`, `projects.project.billed`; behandelt `invoicing.invoice.issued`, `invoicing.invoice.cancelled`, `kernel.document.deleted` |
| Einstellungen | `hourlyRate` (Vorschlag für den Stundensatz), `budgetWarnPercent` (Vorgabe 80, 0 = aus), `billingGrouping` (Vorgabe `PerPerson`) |
| Erweiterungspunkte | `IRecordTabs` am Kontakt, `ITile`, Suche, `IExportSource`; Features `projects`, `projects.billing` |

## Nicht im Umfang

- Abschlags- und Schlussrechnungen, Einbehalte, Aufmaß: E-07. Festpreis nach Meilensteinen, Auslagen und durchgereichte Kosten,
  Auswertung „Deckungsbeitrag je Projekt“: je ein Vorschlagspaket. Wiederkehrende Pauschalen: E-04. Stunden auf Serviceaufträgen: E-09.
- Arbeitszeit, Urlaub und Abwesenheiten: E-13. Projektzeiten sind keine Arbeitszeiterfassung der Beschäftigten.
- Aufgaben im Projekt: „Zu erledigen“ im Kern (K-17) und MatDo (C-08); dieses Modul ist die kaufmännische Seite.
- Seiten im Desktop-Client und Stoppuhr am Telefon: ein späteres D-Paket und X-02. Vorauswahl der Branche Dienstleistung: B-02.

## Fertig, wenn

- [x] `ProjectsTests.Hours_are_booked_by_people_against_the_budget` ist aus `parked/tests/ProjectsTests.cs` übernommen und auf
      `/api/apps/v1/projects` umgestellt: Nummer `P-00001`, Ende vor Beginn wird abgelehnt, ein Schlüssel ohne Person bucht nicht,
      8,5 Stunden gebucht, 85 % des Budgets, Wert 540,00, ein abgeschlossenes Projekt nimmt keine Stunden.
- [x] `ProjectRulesTests` und `TimeBillingTests` (Domain): Viertelstunden, 24 Stunden je Tag, sieben Tage im Voraus, die drei
      Gruppierungen mit Rundung, Budgetschwelle; `ProjectBudgetTests.Crossing_the_threshold_is_one_event` (einmal in der Outbox).
- [x] `ProjectBillingTests.Unbilled_billable_hours_become_one_invoice_draft`: Positionen, Leistungszeitraum und `Reference`
      stimmen; ein zweiter Aufruf liefert denselben Entwurf; nicht abrechenbare Stunden fehlen.
- [x] `ProjectBillingTests.A_deleted_draft_frees_the_hours` und `…An_issued_invoice_locks_its_hours`.
- [x] `ProjectsApiTests`: `409` bei alter `revision`, `403` ohne Recht, `404 module_off`; fremde Zeiten nur mit `projects.write`.
- [x] `ProjectsModuleTests`: Modul aus, alles weg und die Daten bleiben; `invoicing` aus, die Abrechnung ist weg und Zeiten gehen weiter.
- [x] Ende zu Ende mit Playwright (eigene Headless-Shell, Rahmen aus F-06): Projekt anlegen, Meilenstein abhaken, unter „Meine
      Zeiten“ zwei Einträge buchen, abrechnen, der Rechnungsentwurf öffnet sich; „Meine Zeiten“ ist bei 390 px bedienbar.
- [x] Texte deutsch und englisch, OpenAPI und Ereigniskatalog in `tests/contracts` erweitert, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Die geparkte Vorlage ist eine Quelle für Regeln, nicht für den Aufbau: `ProjectService.Query()` gibt `IQueryable<Project>` heraus,
  die API baut EF-Abfragen, der Dienst benutzt `MatBiz.Sdk.Ui.Fmt` und liest die Währung aus den Einstellungen eines fremden Moduls.
  Im Neubau kommt die Währung aus den Stammdaten der Firma, „heute“ aus der Uhr des `Actor`.
- Personen: Die Mitglieder einer Firma kommen über den Lese-Vertrag aus K-03 und K-04 (mit M1 fertig; prüfen: sein Name; Generation 2:
  `IUserDirectory.MembersAsync`). Das Modul liest keine Kontentabellen.
- Einen Verweis vom Beleg auf einen Datensatz, der kein Beleg ist, kennt V-04 nicht; deshalb `Reference` und `BillingRun.DocumentId`.
- Der Leistungszeitraum gehört zu den Pflichtangaben einer Rechnung (§ 14 Abs. 4 UStG; im Recherchebericht 09 als nicht nachgeprüft
  markiert) und entscheidet, ab wann die Pflicht zur E-Rechnung greift. Deshalb setzt die Abrechnung ihn immer.

## Umsetzung (25.12.2026)

**Jede Stunde genau einmal.** Eintrag, Lauf (`BillingRun`) und Rechnungsentwurf entstehen in einer Transaktion (`IDocuments.TogetherAsync`), während die Zeile des
Projekts gesperrt ist. Zwei Klicks oder zwei Personen bekommen denselben Entwurf (`existing: true`), dazu lässt die Datenbank je Projekt nur einen Lauf im Stand
`Drafted` zu. Vor jeder Abrechnung sieht der Dienst nach, wie die Rechnungen der bisherigen Läufe wirklich stehen; er wartet dafür auf keine Nachricht. Auch die
Ereignisse (`invoicing.invoice.issued`, `.cancelled`, `kernel.document.deleted`) sagen nur, welche Rechnung er ansehen soll: doppelt, verspätet oder in anderer
Reihenfolge ändert nichts. War das Modul oder `invoicing` aus, wird beim Einschalten nachgeholt (`CatchUpAsync`); solange `invoicing` aus ist, wird nichts frei.

- Frei werden Stunden, wenn der Entwurf gelöscht oder die Rechnung ganz zurückgenommen ist, auch durch mehrere Gutschriften. Eine Teilgutschrift ist eine Frage des
  Preises und gibt nichts frei.
- Die Vorschau sieht genauso nach: Ist der Entwurf gelöscht, zählen seine Stunden sofort wieder mit, auch bevor die Nachricht davon ankommt.
- Ohne „Bis“ gilt der heutige Tag; im Voraus gebuchte Stunden warten. Auch ein abgeschlossenes Projekt lässt sich abrechnen.
- Der Preis steht im Projekt, sonst gilt `projects.hourlyRate`. 0 lehnt das Projekt ab: Kostenlose Stunden bucht man als nicht abrechenbar. Jede Position wird für sich gerundet, wie auf jeder Rechnung; die Vorschau rechnet genauso.
- Steuerfall wie bei E-04: der des Kunden, sonst der Vorschlag für eine Dienstleistung. Als Leistung geht nur ein Artikel der Art Dienstleistung (Ware würde das Lager bewegen).
  Von ihm kommen Name und Steuersatz; die Einheit ist immer die Stunde.
- Die Seite „Stunden abrechnen“ ist ein Formular: Abgerechnet wird, was in den Feldern steht, und nur, wenn die Seite es so gezeigt hat. Haben sich Felder oder Stunden seither
  geändert, kommt zuerst die neue Vorschau mit einem Satz.

**Stunden.** Viertelstunden von 0,25 bis 24, je Person und Tag höchstens 24; zwei Buchungen zugleich warten aufeinander. Pausierte und beendete Projekte nehmen keine an.
Dort lässt sich ein offener Eintrag noch korrigieren, aber nicht erhöhen. Jedes Formular, das etwas anlegt (Stunden, Projekt, Meilenstein), trägt die Id des neuen Datensatzes:
Zweimal gesendet entsteht einer, und das zweite Senden führt dorthin, wo das erste hinführte.

**Budget** in Stunden und in Geld. Prozente werden abgeschnitten: 100 % heißt wirklich verbraucht. Gewarnt wird je Projekt und Schwelle einmal, nach einem größeren Budget wieder.

**Wer was darf.** `projects.book` reicht allein für die eigene Woche, eigene Einträge, die Stoppuhr und die Auswahl der Projekte (Nummer und Name). `projects.write` bringt `projects.read` mit und
reicht allein für Projekte, Geld und die Stunden aller; die Stoppuhr gehört zu `projects.book`. Summen der Stunden: jeder mit `projects.read`. Geld: nur mit `projects.write` oder `projects.bill`. Einträge anderer: nur mit `projects.write`, für alle übrigen gibt es sie nicht
(`404`). Der Filter „über Budget“ zählt ein überzogenes Geldbudget nur für den, der Geld sieht.

### Entscheidungen, die vom Paket abweichen

- Funktionen: `projects.projects` und `projects.billing`, denn eine Funktion heißt nie wie ihr Modul.
- Kein Stand `Open` am Lauf: Es gibt ihn nur mit seinem Entwurf. Stände sind `Drafted`, `Issued`, `Discarded`.
- Statt `ProjectQuery` und `TimeQuery` nimmt der Dienst `ListRequest` mit Filtern, wie jede Liste (K-12).
- Das Recht `projects.bill` gibt es nur, solange `invoicing` an ist. Dafür kennt der Kern jetzt `Right(…, withModule: …)`.
- Ein Recht kann andere mitbringen: `Right(…, includes: […])`. Rollen zeigen nur, was angehakt ist; Personen und Schlüssel bekommen den Rest dazu (`RoleRules.WithIncluded`). Seiten und
  Endpunkte können eines von mehreren Rechten verlangen: `[RequireRight("a", "b")]`, `.RequireRight("a", "b")`.
- Dazugekommen ist die Stoppuhr im Web (`timer`): Sie steht auf dem Server, eine je Person und Firma, zählt die wirklich vergangene Zeit (auch bei der Zeitumstellung), rundet das
  Ganze auf die nächste Viertelstunde und verteilt es auf die Tage. Nach 16 Stunden gilt sie als vergessen und lässt sich nur verwerfen; die Seite sagt, wann sie anfing, und füllt
  Projekt, Tag und Text schon in das Buchungsformular. Die Stoppuhr am Telefon bleibt X-02.
- `GET times/week`, `times/projects` und `times/{id}` sind dazugekommen, weil Seite und Client sie brauchen.
- Projekte stehen nicht im Änderungsstrom der Clients (kein `IChangeRecords`), wie E-13: Es gibt dort noch keine Seiten.

### Bekannte Grenzen

- Ändert oder löscht jemand im Entwurf eine Position, bleiben ihre Stunden trotzdem berechnet; der Betrag im Reiter „Abrechnung“ kommt nach dem Ausstellen von der Rechnung.
- Eine Kopie der Rechnung kennt das Projekt nicht. Es findet sie am Bezug und fragt nach, bevor es dieselben Tage noch einmal abrechnet (`invoice_exists`, wie E-09). Wer die Zeilen
  ohne Bezug abtippt, wird nicht gefragt.
- `Wert` rechnet alle abrechenbaren Stunden mit dem heutigen Stundensatz, auch schon berechnete.
- „Eine Position je Eintrag“ geht bis zu so vielen Einträgen, wie ein Beleg Positionen hat.

### Für die nächsten Pakete

- X-02 (Telefon): `timer/start`, `timer/stop`, `timer/discard` und `times/week` sind fertig. `GET timer` antwortet `204`, wenn keine läuft.
- D-Paket (Desktop): für den Änderungsstrom fehlt `IChangeRecords`; dabei hängt die Sicht auf Geld und fremde Stunden an der Person.
- W-05 (Auswertungen): Stunden und ihr Wert sind noch keine `FactSource`.
- Andere Module, deren Recht nur mit einem zweiten Modul Sinn hat, nehmen `withModule`; braucht ein Recht ein zweites Recht, nennt es das in `includes`.

## Geprüft

Eine unabhängige Prüfung fand neun Fehler, keinen schweren. Behoben, jeder mit einem Test, der ohne die Änderung fehlschlägt (nachgeprüft):

| Befund | Jetzt | Test |
|---|---|---|
| Stundensatz 0 wurde zum Satz der Einstellungen | wird am Feld abgelehnt | `Hours_are_booked_by_people_against_the_budget`, `From_the_project_to_the_invoice`, `An_old_revision_is_a_conflict…` |
| Formular zweimal gesendet, zweimal gebucht | eine Id je Formular | `Hours_sent_twice_are_booked_once`, `A_refused_form_keeps_its_id…`, `A_project_and_a_milestone_sent_twice…` |
| Position in der Einheit der Leistung (Tag) | immer die Stunde | `A_line_counts_hours_whatever_the_service_is_sold_in` |
| Vergessene Stoppuhr ohne Beginn | Beginn steht da, das Formular ist vorbereitet | `A_forgotten_stopwatch_says_when_it_started…` |
| Unbekannte Person oder unbekanntes Projekt im Filter zeigte alle Stunden | findet nichts, auch in Summe, Export und API | `The_lists_find_what_they_are_asked_for` |
| Abgerechnet wurde die letzte Vorschau statt der Felder | ein Formular, Änderung zeigt zuerst die Vorschau | `The_billing_page_bills_what_stands_in_its_fields…` |
| Neues Projekt eines Administrators ohne Mitgliedschaft abgelehnt | Leitung nur vorbelegt, wenn Mitglied | `A_new_project_is_led_by_its_maker_only…` |
| `book` und `write` reichten allein nicht | reichen | `ProjectRightsTests` |
| Zahl „Über Budget“ passte nicht zur Liste | beide zählen laufende Projekte | `The_number_over_budget_is_the_length…` |

Dazu aus den Bildern: Tag und Summe in der Woche stehen getrennt, die Summe über den Stunden; Knöpfe in Karten stehen links; Listen am Ende einer Karte haben deren runde Ecken
(eine Regel in `app.css`, gilt überall); am Telefon kleben Text und Prozent des Budgets nicht mehr
zusammen; der Weg über „Stunden buchen“ führt zurück zum Projekt.
