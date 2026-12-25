---
id: E-04
title: Abos und wiederkehrende Rechnungen
phase: E
lane: server
repo: MatBiz
size: M
depends: [V-09]
status: in-arbeit
---

# E-04 · Abos und wiederkehrende Rechnungen

## Ziel

Wer monatlich, vierteljährlich oder jährlich dasselbe berechnet (Wartung, Miete, Hosting, Betreuung), legt einmal ein Abo an: Kunde,
Positionen, Rhythmus, auf Wunsch ein Vertrag mit Laufzeit. MatBiz macht zu jedem Termin die Rechnung, stellt sie aus und verschickt
sie, wenn das Abo das so will. Die Regeln und der Ablauf kommen aus MatBill, wo sie im Betrieb sind.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.3, 5.2, 9; `research/06-matbill-und-rechnungscode.md`, Abschnitte 2 und 4
- `docs/rebuild/packages/`: V-04 (Belegkern), V-05 (Beleg-Editor), V-09 (Rechnungen), V-11 (Versand), K-17 (Benachrichtigungen),
  K-05 (Hintergrundarbeit eines Moduls)
- Repo MatBill, Stand `origin/dev` (nur lesen: `git -C ../MatBill show origin/dev:<Pfad>`):
  - `src/MatBill.Domain/Billing/Recurrence.cs`: `RecurrenceInterval` (`Weekly`, `Monthly`, `Quarterly`, `HalfYearly`, `Yearly`),
    `Recurrence.Occurrence`, `OnOrAfter`, `After`, `Period`, `Upcoming`. Jeder Termin zählt vom Startdatum, nie vom Vortermin.
    Das kommt als NuGet-Paket `MatBill.Domain`, nicht als Kopie.
  - `src/MatBill/Services/RecurringService.cs`: `FromInvoice`, `ApplyAsync`, `NextFrom`, `RescheduleAsync`, `PauseAsync`,
    `ResumeAsync`, `EndAsync`, `RunDueAsync`, `RunAsync` (Rechnung, Nummer und Schritt der Serie in einer Transaktion),
    `NotifyUpcomingAsync`, `MaxAutomaticAttempts = 5`; am Ende der Datei `BillingScheduler` (Takt eine Minute, läuft als „System").
  - `src/MatBill/Data/Entities/Billing.cs`: `RecurringInvoice`, `RecurringInvoiceLine`, `RecurringRun`, `RecurringStatus`,
    `RecurringRunStatus`
  - `src/MatBill/Pages/Recurring/Index.cshtml`, `Edit.cshtml` (Aufbau der Seiten), `tests/MatBill.Tests/Integration/RecurringTests.cs`

## Umfang

1. Projekt `src/Modules/MatBiz.Subscriptions`, Klasse `SubscriptionsModule : IBizModule`: Id `subscriptions`, Tier `Extension`,
   Bereich „Verkauf", `Requires` = `invoicing`; `Uses` = `items`, `payments`.
2. Abo als Vorlage: Kunde, Rhythmus, Start, Ende, Positionen (derselbe Editor wie im Beleg, V-05), Texte, Zahlungsziel, Schalter
   „Leistungszeitraum nennen", „Automatisch ausstellen", „Automatisch versenden". Eine Vorlage ändern ändert nur, was danach entsteht.
3. Abo aus einer Rechnung: Aktion „Als Abo fortführen" auf der Rechnung (`IRecordActions`), übernimmt Kunde, Positionen und Texte
   (`FromInvoice`).
4. Lauf: `RunAsync` macht aus der Vorlage zum fälligen Termin einen Rechnungsentwurf über den Belegkern, mit der **aktuellen**
   Anschrift des Kunden, dem Termin als Belegdatum und dem Leistungszeitraum aus `Recurrence.Period`. Mit „Automatisch ausstellen"
   wird der Entwurf in derselben Transaktion ausgestellt (Nummer, Festschreibung), sonst bleibt er als Entwurf zur Durchsicht.
   Eintrag in `SubscriptionRun` und Weiterstellen von `NextRunDate` gehören zur selben Transaktion; je Abo und Termin gibt es
   höchstens eine Rechnung.
5. Fehler: Ein Lauf, der scheitert, schreibt `LastError`, benachrichtigt (K-17), wartet mit wachsendem Abstand und versucht es
   höchstens fünfmal von selbst; danach wartet das Abo auf einen Menschen („Erneut ausführen").
6. Zeitplan: Hintergrunddienst `SubscriptionScheduler`, einmal je Minute, je Firma als System-Akteur über `IBizHost`. Ein
   ausgeschaltetes Modul läuft nicht; nach dem Einschalten holt `OnEnabledAsync` **nichts** nach, was während der Pause fällig war,
   sondern stellt `NextRunDate` auf den nächsten Termin ab heute (wie `ResumeAsync`).
7. Vertrag mit Laufzeit (neu gegenüber MatBill): Vertragsnummer, Mindestlaufzeit, Verlängerung um n Monate, Kündigungsfrist in Tagen.
   „Kündigen zum …" rechnet das früheste Ende aus und setzt `EndDate`. Die Rechnung ist eine reine Regel in `MatBiz.Domain`:
   `ContractTerm.EarliestEnd(start, minimumMonths, renewalMonths, noticeDays, cancelledOn)`.
8. Anhalten, fortsetzen, beenden; Vorschau der nächsten sechs Termine (`Recurrence.Upcoming`); Hinweis „Abo läuft in n Tagen" und
   „Vertrag endet in n Tagen" als Benachrichtigung, je Abo und Termin einmal.
9. Seiten: Liste der Abos (Status, nächster Termin, Betrag je Lauf), Abo (eigene Seite mit Reitern Vorlage, Vertrag, Läufe), Reiter
   „Abos" am Kontakt (`IRecordTabs`), Kachel „Wiederkehrender Umsatz je Monat" (`ITile`).

### Daten

Schema `subscriptions`, Pflichtspalten aus ARCHITECTURE 5.1; Kunde und Artikel nur über `…AppId`.

- `Subscription`: `Name`, `ContactAppId`, `Interval`, `StartDate` (Anker), `EndDate`, `NextRunDate`, `Status` (`Active`, `Paused`,
  `Ended`), `AutoIssue`, `AutoSend`, `StatePeriod`, `PaymentTermDays`, `Title`, `IntroText`, `ClosingText`, `SourceDocumentAppId`,
  `ContractNumber`, `MinimumTermMonths`, `RenewalMonths`, `NoticeDays`, `CancelledOn`, `CreatedCount`, `LastRunDate`, `LastError`,
  `FailedAttempts`, `RetryAfterDate`.
- `SubscriptionLine`: `SubscriptionId`, `Position`, `ItemAppId`, `Description`, `Quantity`, `Unit`, `UnitPrice`, `DiscountPercent`,
  `TaxCase`, `RateClass` (dieselbe Form wie `DocumentLine` in V-04).
- `SubscriptionRun`: `SubscriptionId`, `ScheduledDate`, `RunDate`, `Status` (`Created`, `Failed`), `DocumentAppId`,
  `DocumentNumber`, `Message`, `IsManual`; eindeutiger Teilindex über (`SubscriptionId`, `ScheduledDate`) für `Status = Created`.

### Dienste (Business)

- `SubscriptionService`: `ListAsync(SubscriptionQuery)`, `GetAsync(appId)`, `SaveAsync(SubscriptionInput, revision)`,
  `FromInvoiceAsync(documentAppId, FromInvoiceInput)`, `PauseAsync`, `ResumeAsync`, `EndAsync`, `CancelContractAsync(appId, cancelledOn)`,
  `UpcomingAsync(appId, count)`, `DeleteAsync(appId, revision)`.
- `SubscriptionRunner`: `RunDueAsync()`, `RunAsync(appId, manual)` → `RunResultDto`, `RunsAsync(appId)`, `NotifyUpcomingAsync()`.
- DTOs in `MatBiz.Contracts`: `SubscriptionDto`, `SubscriptionInput`, `SubscriptionLineDto`, `SubscriptionRunDto`, `RunResultDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/subscriptions`, `/subscriptions/Edit`, `/subscriptions/Details`; Reiter am Kontakt; Aktion an der Rechnung |
| API | `GET/POST /api/apps/v1/subscriptions/subscriptions`, `GET/PUT/DELETE …/subscriptions/{appId}`, `POST …/{appId}/pause`, `…/resume`, `…/end`, `…/cancel`, `…/run`, `GET …/{appId}/runs`, `GET …/{appId}/upcoming` |
| Rechte | `subscriptions.read`, `subscriptions.write`, `subscriptions.run` (von Hand ausführen) |
| Ereignisse | `subscriptions.subscription.created`, `…updated`, `…ended`, `subscriptions.run.created`, `subscriptions.run.failed` (veröffentlicht) |
| Einstellungen | `subscriptions.noticeDays` (Vorgabe 3), `subscriptions.contractNoticeDays` (Vorgabe 30), `subscriptions.autoIssueDefault` (Vorgabe an), `subscriptions.autoSendDefault` (Vorgabe aus) |
| Erweiterungspunkte | `IRecordActions` an der Rechnung, `IRecordTabs` am Kontakt, `ITile` |

## Nicht im Umfang

- Ausstellen, PDF, E-Rechnung und Storno der Rechnung selbst: V-09, V-07, V-08. Dieses Paket ruft sie über den Belegkern.
- Mailversand, Vorlagen und Zustellprotokoll: V-11 und K-20. „Automatisch versenden" ruft nur den Versanddienst aus V-11.
- Lastschrift und SEPA-Mandate, Preisanpassung nach Index, anteilige Berechnung bei Beginn in der Periode: je ein Vorschlag-Paket.
- Wartungsverträge mit Geräten und Terminen: E-09. Miete mit Verfügbarkeit: E-12. Branche Dienstleistung: B-02.
- Änderungen an `MatBill.Domain`: keine. Das Paket wird in Version 1.0.0 unverändert genutzt; niemand ändert das Repo MatBill. Neue
  Regeln wie `ContractTerm` liegen in `MatBiz.Domain`.

## Fertig, wenn

- [ ] `ContractTermTests` in den Domain-Tests: Kündigung vor und nach der Frist, mit und ohne Verlängerung, am letzten Tag der Frist.
- [ ] `SubscriptionsTests.A_due_series_makes_an_issued_invoice_and_moves_on_and_its_template_changes_only_what_comes_next`
      (Übernahme aus `RecurringTests`, gegen die neuen Dienste).
- [ ] `SubscriptionsTests.A_series_that_cannot_make_its_invoice_records_the_problem_notifies_and_waits` (Übernahme aus `RecurringTests`).
- [ ] `SubscriptionsTests.Two_runners_at_once_make_one_invoice_per_date` (zwei gleichzeitige Läufe gegen PostgreSQL).
- [ ] `SubscriptionsTests.A_paused_series_skips_the_dates_of_the_pause` und `…A_series_ends_on_its_contract_end`.
- [ ] `SubscriptionsTests.Without_auto_issue_the_run_leaves_a_draft` und `…Auto_send_hands_the_issued_invoice_to_the_mail_service`
      (mit einem Mail-Double aus der Testgrundlage).
- [ ] Ein Abo, das am 31. Januar beginnt, läuft am 28. Februar und am 31. März (über das Paket; ein Test in `SubscriptionsTests`
      sichert, dass der Anker benutzt wird).
- [ ] Modul aus: kein Lauf, Seiten und API weg (404 `module_off`), Daten bleiben; Einschalten stellt den nächsten Termin ab heute.
- [ ] Durchlauf von Ende zu Ende im Rahmen aus F-06: Abo anlegen, „Jetzt ausführen", Rechnung mit Leistungszeitraum im PDF, Lauf im
      Reiter „Läufe".
- [ ] Texte deutsch und englisch (`Resources/Texts/subscriptions.de.json`, `subscriptions.en.json`), Vertragstest der API
      aktualisiert, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Entscheidung des Inhabers: Der Plan nimmt an, dass ein Abo seine Rechnungen von selbst ausstellt (Vorgabe an, wie in MatBill) und
  nur auf Wunsch von selbst versendet (Vorgabe aus). Beides ist je Abo schaltbar. Wer jede Rechnung vorher sehen will, stellt
  `subscriptions.autoIssueDefault` aus.
- Der Lauf legt den Rechnungsentwurf über `IDocuments.CreateAsync("invoicing.invoice", …)` an und stellt ihn mit
  `IDocuments.TransitionAsync(appId, "issue", …)` aus (V-04, Belegart aus V-09), ohne `MatBiz.Invoicing` zu referenzieren; die Regeln
  der Rechnung greifen über deren Validator.
- V-11 ist keine Voraussetzung dieses Pakets. Ist der Versanddienst noch nicht da, bleibt „Automatisch versenden" im Formular
  ausgeblendet, der Test dazu wird übersprungen markiert, und unter „Hinweise" steht ein Satz dazu.
- Zeit: „Heute" kommt aus der Uhr des `Actor` (`IBizHost`), nicht aus `DateTime.Now`; die Tests stellen die Uhr.
- Rechtliches: Bei Dauerleistungen zählt für die Pflicht zur E-Rechnung der Zeitpunkt der Leistung, nicht das Rechnungsdatum
  (Bericht 09). Das Abo setzt deshalb den Leistungszeitraum immer am Beleg, auch wenn er nicht gedruckt wird.
