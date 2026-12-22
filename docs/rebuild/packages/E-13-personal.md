---
id: E-13
title: Personal
phase: E
lane: server
repo: MatBiz
size: M
depends: [K-04]
status: fertig
---

# E-13 · Personal

## Ziel

Der Betrieb führt seine Beschäftigten mit Wochenstunden und Urlaubsanspruch. Jede Person stempelt Kommen und Gehen oder trägt ihre
Arbeitszeit nach, beantragt Urlaub und meldet sich krank; wer das Recht dazu hat, genehmigt. Daraus entstehen je Person und Jahr
Resturlaub, Krankheitstage und das Stundenkonto. Das Modul `staff` ist eine Erweiterung; die Regeln kommen mit ihren Tests aus dem
geparkten Modul „Personal & Zeiterfassung“ von Generation 2 (dort Id `hr`).

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3, 5.1, 5.4 und 5.5.
- Vorlage in Generation 2 (Branch `gen2`), seit 1.11.2026 geparkt und seither nicht an die Plattform angepasst:
  - `parked/Modules/MatBiz.Modules.Hr/Data/HrDbContext.cs`: `Employee`, `WorkSession`, `Absence`, `AbsenceKind`, `AbsenceStatus`.
  - `parked/Modules/MatBiz.Modules.Hr/Services/HrService.cs`: die reinen Regeln `Hours`, `LegalBreak`, `WorkingDays`, `EmployeeYear`
    (`VacationLeft`, `Balance`) und die Abläufe `SaveAsync`, `ClockInAsync`, `ClockOutAsync`, `AddSessionAsync`,
    `RequestAbsenceAsync`, `DecideAsync`, `YearAsync`; dazu `HrTile` und `ApprovalBadge` (Zahl offener Anträge am Menüpunkt).
  - `parked/Modules/MatBiz.Modules.Hr/HrModule.cs` (Rechte `hr.self`, `hr.read`, `hr.manage`, `hr.approve`, Ereignisse, Menü),
    `Api/HrApi.cs`, `Areas/hr/Pages/` (`Index` = „Meine Zeit“, `Employees`, `Absences`).
  - `parked/tests/HrTests.cs`: zwei Tests, die mitkommen.
- Die Pakete K-03 und K-04 (Personen, Mitglieder einer Firma, Rechte und Rollen), K-08 (`INumbers`), K-10 (eigene Felder), K-12
  (Listen), K-16 (API), K-17 (Benachrichtigungen, „Zu erledigen“), jeweils der Abschnitt „Dienste“.

## Umfang

1. Projekt `src/Modules/MatBiz.Staff` mit `Models/`, `Data/` (internal: `StaffDbContext : BizDbContext`, Schema `staff`, erste
   Migration), `Business/` und `StaffModule : IBizModule`: Id `staff`, `Tier = Extension`, Bereich „Betrieb“, `Requires = []`,
   `Uses = [projects]`, Symbol `users`. Nummernkreis `staff.employee` (Muster `M-{NNNN}`), Menü („Meine Zeit“, „Beschäftigte“,
   „Abwesenheiten“ mit der Zahl offener Anträge), Rechte, Ereignisse, Einstellungen, Kachel, Features `staff` und `staff.clock`.
2. Reine Regeln nach `MatBiz.Domain/Staff/StaffRules.cs`: `Hours` (Ende minus Beginn minus Pause, nie negativ, zwei Stellen),
   `DefaultBreak` (aus `LegalBreak`: 30 Minuten bei mehr als sechs, 45 bei mehr als neun Stunden), `WorkingDays` (Arbeitstage zwischen
   zwei Daten nach dem Wochenmuster der Person, ohne die Feiertage der Firma) und `YearSummary` (Anspruch, genommen, beantragt,
   Krankheitstage, geleistete und Soll-Stunden ab Eintritt bis heute, Saldo).
3. Beschäftigte: Personalnummer, Name, E-Mail, Stelle, Abteilung, Eintritt, Austritt (nicht vor dem Eintritt), Wochenstunden (0 bis 60),
   Arbeitstage der Woche (Vorgabe Montag bis Freitag), Urlaubstage im Jahr (0 bis 60), eigene Felder (`staff.employee`). Optional das
   Konto, mit dem die Person stempelt: Es muss Mitglied der Firma sein und gehört höchstens einem Beschäftigten.
4. Arbeitszeit: `ClockInAsync` und `ClockOutAsync` für die eigene Person (höchstens eine offene Zeit; ein vergessenes Gehen vom
   Vortag endet um 23:59; ohne Angabe gilt `DefaultBreak`), Nachtragen eigener Zeiten (Ende nach Beginn, nicht in der Zukunft) und
   Korrigieren fremder Zeiten nur mit `staff.manage`. Jede Korrektur steht mit altem und neuem Wert im Verlauf (K-14).
5. Abwesenheiten über ganze Tage: Urlaub, Krankheit, Sonstiges. Ein Antrag braucht mindestens einen Arbeitstag, überschneidet sich
   mit keiner anderen nicht abgelehnten Abwesenheit und passt beim Urlaub in den freien Anspruch des Jahres (Anspruch minus genommen
   minus beantragt). Krankheit gilt sofort als genehmigt. Über Urlaub und Sonstiges entscheidet jemand mit `staff.approve`, nie die
   Person selbst. Ein genehmigter Urlaub lässt sich zurückziehen, solange er nicht begonnen hat.
6. Feiertage: Liste je Firma (Datum, Name), von Hand gepflegt oder für ein Jahr kopiert; keine eingebaute Berechnung je Bundesland.
7. Jahresübersicht je Person (`YearAsync`) und für alle (Tabelle: Anspruch, genommen, beantragt, Rest, Krankheitstage, Saldo).
8. Hinweise: Ein neuer Antrag erscheint bei allen mit `staff.approve` unter „Zu erledigen“ (`ITodoSink.RaiseAsync`, nach der
   Entscheidung `ResolveAsync`; K-17), die Entscheidung als Benachrichtigung bei der Person (prüfen: Weg zum Benachrichtigen in K-17).
9. Seiten in `src/MatBiz.Web/Areas/staff/Pages`: `Index` („Meine Zeit“: Kommen/Gehen, Woche, Resturlaub, Antrag stellen),
   `Employees`, `Employees/Edit`, `Employees/Details` (Reiter Zeiten, Abwesenheiten, Jahr), `Absences` (Anträge mit Filter, „Genehmigen“,
   „Ablehnen“), `Absences/Edit`, `Holidays`. Kalender der Abwesenheiten als Tabelle Person × Tag des Monats; kein neuer MatUi-Baustein.
10. API in `src/MatBiz.Web/Api/staff`; Texte in `Resources/Texts/staff.de.json` und `staff.en.json`; Vertragsdateien; Demodaten
    (vier Beschäftigte bei „Klangwerk“).

### Daten

Schema `staff`, Pflichtspalten aus ARCHITECTURE 5.1; das Konto ist die `PersonId` wie in K-03 (Id des Kontos), ohne Fremdschlüssel.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `Employee` | `PersonnelNumber`, `FirstName`, `LastName`, `PersonId`, `Email`, `Position`, `Department`, `EntryDate`, `ExitDate`, `WeeklyHours` numeric(5,2), `Workdays` (Text, z. B. `Mon,Tue,Wed,Thu,Fri`), `VacationDays`, `CustomValues` jsonb | `PersonnelNumber` und `PersonId` je Firma eindeutig unter den nicht gelöschten Zeilen |
| `WorkSession` | `EmployeeId`, `WorkDate`, `Start`, `End` (null = noch da), `BreakMinutes`, `Note` | höchstens eine offene Zeit je Person (eindeutiger Teilindex auf `EmployeeId`, wo `End` null ist) |
| `Absence` | `EmployeeId`, `Kind` (Vacation, Sick, Other), `FromDate`, `ToDate`, `Days` numeric(5,1), `Status` (Requested, Approved, Rejected, Withdrawn), `Note`, `DecidedById`, `DecidedDate` | Index (`CompanyId`, `EmployeeId`, `FromDate`) |
| `Holiday` | `Date`, `Name` | `Date` eindeutig je Firma |

### Dienste (Business)

- `EmployeeService`: `ListAsync(EmployeeQuery)`, `FindAsync(id)`, `MeAsync()`, `SaveAsync(EmployeeInput)`, `DeleteAsync(id, revision)`,
  `YearAsync(id, year)` → `YearSummaryDto`, `YearsAsync(year)`.
- `WorkTimeService`: `ClockInAsync()`, `ClockOutAsync(breakMinutes?)`, `StateAsync()` (eingestempelt seit), `SessionsAsync(employeeId,
  from, to)`, `AddSessionAsync(WorkSessionInput)`, `UpdateSessionAsync(id, WorkSessionInput, revision)`, `RemoveSessionAsync(id, revision)`.
- `AbsenceService`: `ListAsync(AbsenceQuery)`, `RequestAsync(employeeId, AbsenceInput)`, `DecideAsync(id, approve, note)`,
  `WithdrawAsync(id)`, `CalendarAsync(month)`.
- `HolidayService`: `ListAsync(year)`, `SaveAsync(HolidayInput)`, `RemoveAsync(id)`, `CopyYearAsync(from, to)`.
- DTOs in `MatBiz.Contracts/Staff`: `EmployeeDto`, `EmployeeInput`, `EmployeeQuery`, `WorkSessionDto`, `WorkSessionInput`,
  `ClockStateDto`, `AbsenceDto`, `AbsenceInput`, `AbsenceQuery`, `YearSummaryDto`, `HolidayDto`, `AbsenceEvent`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/staff`, `/staff/Employees`, `/staff/Employees/Details`, `/staff/Employees/Edit`, `/staff/Absences`, `/staff/Absences/Edit`, `/staff/Holidays` |
| API | unter `/api/apps/v1/staff`: `GET me`, `POST clock/in`, `POST clock/out`, `GET/POST employees`, `GET/PUT/DELETE employees/{id}`, `GET employees/{id}/years/{year}`, `GET/POST employees/{id}/sessions`, `PUT/DELETE sessions/{id}`, `GET/POST absences`, `POST absences/{id}/decide`, `POST absences/{id}/withdraw`, `GET/POST holidays`, `DELETE holidays/{id}` |
| Rechte | `staff.self` (stempeln, eigene Zeiten und Anträge), `staff.read` (alle sehen), `staff.manage` (Beschäftigte, Korrekturen, Feiertage), `staff.approve` |
| Ereignisse | `staff.absence.requested`, `staff.absence.decided`, `staff.employee.created`, `staff.employee.left` (veröffentlicht) |
| Einstellungen | `defaultWeeklyHours` (Vorgabe 40), `defaultVacationDays` (Vorgabe 30), `autoBreak` (Vorgabe an) |
| Erweiterungspunkte | `ITile` „Heute abwesend / offene Anträge“; Features `staff`, `staff.clock` |

## Nicht im Umfang

- Lohn- und Gehaltsabrechnung, Meldungen an Sozialversicherung und Finanzamt, Lohnexport: nicht geplant.
- Stunden auf Projekte und ihre Abrechnung: E-05. Ist `projects` an, verlinkt „Meine Zeit“ nur dorthin.
- Einsatz- und Schichtplanung, Überstundenregeln, halbe Urlaubstage, Übertrag und Verfall von Resturlaub, Feiertage je Bundesland,
  Abgleich von Arbeitszeit und Projektzeit: je ein Vorschlagspaket.
- Konten, Rollen und Einladungen: K-03 und K-04. Ein Beschäftigter braucht kein Konto, und ein Konto ist kein Beschäftigter.
- Stempeln am Telefon und im Desktop-Client: X-02 und ein späteres D-Paket; die API reicht dafür. Regeln aus Abwesenheiten: E-14.

## Fertig, wenn

- [ ] `StaffRulesTests.Working_days_and_the_default_break` ist aus `parked/tests/HrTests.cs` (`Working_days_and_the_legal_break`)
      übernommen und grün: fünf Arbeitstage vom 12. bis 18.10.2026, keiner am Wochenende, Pause 0/30/45, 7,5 Stunden von 8 bis 16 Uhr
      mit 30 Minuten Pause; neu dazu: ein Feiertag und ein Wochenmuster mit vier Tagen.
- [ ] `StaffTests.Clocking_and_absences_follow_the_rules` ist übernommen, läuft gegen die neuen Dienste und ist grün: `M-0001`, ein
      Konto gehört nur einem Beschäftigten, zweimal Einstempeln wird abgelehnt, drei Urlaubstage passen und zwei weitere nicht,
      Überschneidung wird abgelehnt, Krankheit ist sofort genehmigt, den eigenen Antrag genehmigt jemand anderes, Rest 0, zwei
      Krankheitstage.
- [ ] `StaffTests.Two_clock_ins_at_once_leave_one_open_session` (zwei gleichzeitige Aufrufe gegen PostgreSQL).
- [ ] `StaffAccessTests`: Mit `staff.self` sieht eine Person nur sich; fremde Zeiten und Abwesenheiten liefern `403`; die Art
      „Krankheit“ und Notizen stehen nur in Antworten für `staff.read` oder die Person selbst.
- [ ] `StaffEventTests.Events_carry_no_reason`: `staff.absence.requested` und `…decided` enthalten Person, Zeitraum, Tage und Status,
      aber weder Art noch Notiz.
- [ ] `StaffApiTests`: `409` mit aktuellem Stand bei alter `revision`, `404 module_off`; ein API-Schlüssel ohne Person kann nicht stempeln.
- [ ] Ende zu Ende im Rahmen aus F-06: Beschäftigten mit Konto anlegen, als diese Person einstempeln, ausstempeln, Urlaub beantragen;
      als Vorgesetzte genehmigen; die Jahresübersicht stimmt; „Meine Zeit“ ist bei 390 px bedienbar.
- [ ] Modul aus: Menü, Seiten, API, Kachel und Features weg, die Daten bleiben.
- [ ] Texte deutsch und englisch, Vertragstest und Ereigniskatalog aktualisiert, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Der Kopf nennt nur K-04. Gebraucht werden außerdem K-08, K-10, K-12, K-14, K-16 und K-17; alle gehören zu M1, und `plan.mjs` gibt
  ein E-Paket erst frei, wenn M1 erreicht ist.
- Die geparkte Vorlage ist eine Quelle für Regeln, nicht für den Aufbau: `Employees()` und `Absences()` geben `IQueryable` heraus,
  der Dienst benutzt `MatBiz.Sdk.Ui.Fmt`, und die Seiten heißen noch `hr`. Die Id des Moduls ist jetzt `staff` (ARCHITECTURE 4.4).
- prüfen: welchen Lese-Vertrag K-03 und K-04 für die Mitglieder einer Firma anbieten (Generation 2: `IUserDirectory.MembersAsync`),
  und ob K-02 eine Zeitzone der Firma führt: Der Container läuft in UTC, „jetzt“ kommt aus `IBizHost.Clock`, nie aus `DateTime.Now`.
- Rechtliches: Die Pausenregel (30 und 45 Minuten) stammt aus dem Code von Generation 2; der Recherchebericht 09 belegt sie nicht
  und sagt nichts zu Arbeitszeit- oder Urlaubsrecht. Sie ist nur ein Vorschlag beim Ausstempeln (`autoBreak`), keine Prüfung.
- Datenschutz (Bericht 09, dort nicht nachgeprüft: Zugriff nach Rollen, sperren statt löschen): Krankheit ist ein Gesundheitsdatum.
  Ereignisse, Webhooks, Benachrichtigungen und die Kachel tragen nur „abwesend“, nie Art oder Notiz.
- Entscheidung des Inhabers: Der Plan nimmt an, dass MatBiz Personal nur als leichte Zeit- und Urlaubsführung anbietet, ohne Lohn.

## Umsetzung (22.12.2026)

- **Modul** `src/Modules/MatBiz.Staff` (`StaffModule`, Extension, Bereich Betrieb, Order 700, `Uses = [projects]`, Symbol `users`): Rechte
  `staff.self` (Staff), `staff.read`, `staff.manage`, `staff.approve` (Manager); Menü „Meine Zeit“, „Beschäftigte“, „Abwesenheiten“ (Zahl offener
  Anträge für `staff.approve`, `StaffApprovalBadge`), „Feiertage“; „Neu“: Beschäftigte(n) anlegen, Abwesenheit beantragen; Nummernkreis
  `staff.employee` (`M-{NNNN}`); Einstellungen `staff.defaultWeeklyHours`, `staff.defaultVacationDays`, `staff.autoBreak`; vier Ereignisse
  (`AbsenceEvent`, `EmployeeEvent`); eigene Felder `staff.employee`; Datensatzarten `staff.employee` (Suche nach Name/Nummer, nur
  `staff.read`) und `staff.absence` (Recht `staff.read`, damit nur Leser die Ereignisse der Abwesenheiten abonnieren können; die Suche
  listet keine Abwesenheiten); Kachel `staff.absent`; Demodaten `StaffDemo` (Order 700). Migration `Staff` (Schema `staff`).
- **Abweichung Feature:** `staff.personnel` statt `staff` – der Kern verlangt das Präfix des Moduls mit Punkt (wie `documents.filing`).
- **Regeln** in `MatBiz.Domain/Staff/StaffRules.cs` (Domain 0.9.0): `Hours`, `DefaultBreak`, `WorkingDays` (Muster + Feiertage),
  `YearSummary` → `StaffYear`; `AbsenceKind`/`AbsenceStatus` liegen in der Domain (Contracts 0.31.0 nutzt sie). „Frei“ ist Anspruch minus
  genommen minus beantragt; eine Abwesenheit über den Jahreswechsel zählt mit ihren Tagen im jeweiligen Jahr, auch bei der Prüfung des Anspruchs.
- **Dienste:** `EmployeeService` (`CreateAsync(input)` statt `SaveAsync(input)` für neue, `SaveAsync(id, input, revision)` zum Ändern;
  dazu `TodayAsync`, `FreePersonsAsync`, `DepartmentsAsync`), `WorkTimeService` (+ `GetAsync`), `AbsenceService` (`RequestAsync(employeeId?,
  input)`, `DecideAsync(id, approve, note)`, `WithdrawAsync`, `CalendarAsync(year, month)`, `ListAsync(ListRequest)` und
  `ListAsync(AbsenceQuery)`, `OpenCountAsync`), `HolidayService` (+ `GetAsync`). „Heute“ und „jetzt“ kommen aus `IBizHost.Clock` in der
  Zeitzone der Firma (`ICompanyReader.CurrentAsync().TimeZone`, K-02).
- **Daten:** zusätzlich `Absence.DecisionNote` (Wort der Entscheidung; `Note` und `DecisionNote` sind `[NoAudit]`). `WorkSession` ist
  `IAuditChild` des Beschäftigten: jede Korrektur steht mit altem und neuem Wert in dessen Verlauf. Höchstens eine offene Zeit: eindeutiger
  Teilindex `IX_WorkSession_EmployeeId_Open` (`"End" IS NULL AND "UpdateState" <> 0`); ein gleichzeitiges zweites Kommen wird `already_in`.
  Ein vergessenes Gehen vom Vortag endet beim nächsten Kommen oder Gehen um 23:59.
- **Sichtbarkeit:** eigene Daten mit `staff.self`, alle mit `staff.read`; Abwesenheiten (Liste, einzelne) auch mit `staff.approve`. Art und
  Notizen nur für die Person und `staff.read`; wer nur genehmigt, sieht die Art offener Anträge (nie Krankheit, die sofort genehmigt ist).
  Den eigenen Antrag entscheidet niemand, auch kein Verwalter (`own_request`).
- **Hinweise (K-17):** Ein Handler des Moduls (`StaffAbsenceHandler` auf die eigenen Ereignisse) legt zu jedem Antrag einen Punkt
  `staff.absence.request:<id>` mit `Permission = staff.approve` an und löst ihn bei der Entscheidung. K-17 kennt keinen Weg, eine Person direkt
  zu benachrichtigen: Die Entscheidung erreicht die Person als Punkt `staff.absence.decided:<id>`, der ihr zugewiesen (`assigned`-Benachrichtigung)
  und sofort gelöst wird. Titel nennen Name und Zeitraum, nie die Art.
- **Seiten:** `/staff`, `/staff/Employees`, `/staff/Employees/Edit`, `/staff/Employees/Details?tab=times|absences|year` (Korrektur über
  `&session=`), `/staff/Absences?view=requests|calendar|year` (Jahresübersicht aller dort), `/staff/Absences/Edit` (neu oder ansehen mit
  Genehmigen/Ablehnen/Zurückziehen), `/staff/Holidays`. Der Kalender ist eine `mat-table` mit `data-table-scroll`; am Telefon zeigt jede Karte
  nur die Tage der Abwesenheit.
- **API:** wie in der Tabelle, dazu `GET clock`, `POST sessions` (eigene), `GET sessions/{id}`, `GET absences/{id}`, `GET years/{year}`,
  `GET calendar/{year}/{month}`, `POST holidays/copy`; siehe docs/API.md. Endpunkte, die zwischen eigenen und fremden Daten unterscheiden,
  prüfen das Recht im Dienst und stehen in `RightTests.OpenModuleEndpoints`.
- **Nicht gemacht:** keine `IChangeRecords` (der Strom `GET changes` nennt Art und Id der Datensätze ohne Inhalt, Personaldaten bleiben so aus
  dem allgemeinen Strom); kein Import/Export.
- **Tests der anderen:** `staff` ist die erste Erweiterung des Produkts: `ProductModules.Extensions` (neu) zählt sie; `EditionPageTests`
  erwartet „0 von 3 + Erweiterungen an“. Die Demo schaltet `staff` bei Klangwerk ein (`StaffDemo`, Order 700): Jonas Petersen
  (Geschäftsführung) gehört dem Testkonto `admin@example.com`, Mia Schröder (Mo–Do, genehmigter Urlaub), Tim Krause (offener Antrag),
  Aylin Demir (Krankheit letzte Woche), Feiertage mit festem Datum des Jahres. Lena Brandt (RoleDemo) bleibt ohne Beschäftigten: der Ablauf
  `tests/e2e/flows/70-staff.mjs` legt sie an.
- **Nachbesserung (R-03), Regeln:** Eine Abwesenheit dauert höchstens 366 Kalendertage, Krankheit 550 (`span_too_long`, Feld `ToDate`).
  Eine begonnene Abwesenheit zieht nur noch `staff.manage` zurück. Genehmigen prüft den Anspruch noch einmal, Ablehnen geht immer. Wer gelöscht
  wird, dessen offene Anträge gelten als zurückgezogen.
- **Nachbesserung (R-03), Zahlen:** Das Soll zählt die Tage einer Abwesenheit mit den Feiertagen und dem Wochenmuster von heute, wie jeden anderen
  Tag. `WorkSession.ClockShiftMinutes` (Migration `ClockShift`) hält die Zeitumstellung: Es zählen die Stunden, die wirklich vergangen sind.
- **Nachbesserung (R-03), Sichtbarkeit:** Im Protokoll fehlen Art der Abwesenheit und Notiz der Arbeitszeit ganz, Status und Zeitpunkt der
  Entscheidung stehen dort nur mit `staff.read`; wer nur genehmigt, sieht auch `decidedBy` und `decidedDate` nicht und
  `revision` als `0` (sie verrieten die Krankheit).
