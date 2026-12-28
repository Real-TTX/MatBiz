---
id: E-04
title: Abos und wiederkehrende Rechnungen
phase: E
lane: server
repo: MatBiz
size: M
depends: [V-09]
status: fertig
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

- [x] `ContractTermTests` in den Domain-Tests: Kündigung vor und nach der Frist, mit und ohne Verlängerung, am letzten Tag der Frist.
- [x] `SubscriptionsTests.A_due_series_makes_an_issued_invoice_and_moves_on_and_its_template_changes_only_what_comes_next`
      (Übernahme aus `RecurringTests`, gegen die neuen Dienste).
- [x] `SubscriptionsTests.A_series_that_cannot_make_its_invoice_records_the_problem_notifies_and_waits` (Übernahme aus `RecurringTests`).
- [x] `SubscriptionsTests.Two_runners_at_once_make_one_invoice_per_date` (zwei gleichzeitige Läufe gegen PostgreSQL).
- [x] `SubscriptionsTests.A_paused_series_skips_the_dates_of_the_pause` und `…A_series_ends_on_its_contract_end`.
- [x] `SubscriptionsTests.Without_auto_issue_the_run_leaves_a_draft` und `…Auto_send_hands_the_issued_invoice_to_the_mail_service`
      (mit einem Mail-Double aus der Testgrundlage).
- [x] Ein Abo, das am 31. Januar beginnt, läuft am 28. Februar und am 31. März (über das Paket; ein Test in `SubscriptionsTests`
      sichert, dass der Anker benutzt wird).
- [x] Modul aus: kein Lauf, Seiten und API weg (404 `module_off`), Daten bleiben; Einschalten stellt den nächsten Termin ab heute.
- [x] Durchlauf von Ende zu Ende im Rahmen aus F-06: Abo anlegen, „Jetzt ausführen", Rechnung mit Leistungszeitraum im PDF, Lauf im
      Reiter „Läufe".
- [x] Texte deutsch und englisch (`Resources/Texts/subscriptions.de.json`, `subscriptions.en.json`), Vertragstest der API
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

## Umsetzung (25.12.2026)

- **Modul** `src/Modules/MatBiz.Subscriptions`, Rechte `subscriptions.read|write|run`, Menü „Abos". Speichern und Ausführen brauchen dazu `invoicing.write`, und `invoicing.issue`, wenn das Abo
  seine Rechnungen ausstellt: Niemand automatisiert, was er selbst nicht darf. Namen von Kunden brauchen `contacts.read`, Nummern der Rechnungen `invoicing.read`.
- **Genau eine Rechnung je Abo und Termin:** Rechnung, Nummer, Lauf und der nächste Termin sind **eine** Transaktion auf der gesperrten Zeile des Abos. Dazu gibt es im Belegkern neu
  `IDocuments.TogetherAsync`: Alles, was der Belegkern darin tut, und die Zeilen des Moduls werden zusammen gespeichert oder gar nicht; auch die Nummer bleibt dann frei. Wird ein Schritt darin
  abgelehnt und jemand macht trotzdem weiter, wird nichts gespeichert. Als zweites Netz steht der eindeutige Index über Abo und Termin. Der ganze Stand liegt in der Datenbank, der Lauf merkt
  sich nichts im Speicher.
- **Fehler** stehen in einer eigenen Transaktion als Lauf `Failed` mit dem Satz, den auch ein Mensch sähe. Von selbst wird nach 15, 30, 60 und 120 Minuten wieder versucht, nach fünf Versuchen wartet
  das Abo auf „Erneut ausführen". Ein Versuch von Hand wird aufgeschrieben, zählt aber nicht. Eine Wartezeit, die länger ist als jede mögliche, stammt von einer verstellten Uhr und gilt nicht.
- **Mail:** Der Lauf merkt sich mit der Rechnung, dass sie noch zu senden ist, und übergibt sie danach dem Versanddienst (`automatic: true`). `mail_sent`, `mail_waiting` und `mail_unclear` heißen: erledigt.
  Eine inzwischen stornierte Rechnung geht an niemanden. Hat der Kunde keine Adresse, scheitert der Lauf, bevor eine Rechnung entsteht.
- **Modul aus und wieder ein:** Der nächste Termin liegt ab heute, die Termine dazwischen werden nicht nachgeholt; eine Mail von vorher bleibt einem Menschen überlassen. Das gilt aus dem
  gespeicherten Stand: `ModuleSwitchService.OnSinceAsync` sagt, seit wann das Modul (und was es voraussetzt) ohne Pause an ist, und jeder Lauf sieht davor nach. Ein abgebrochenes
  Einschalten, ein Absturz mittendrin oder ein schnellerer Zeitplaner stellt deshalb keine Rechnung der Aus-Zeit aus. Der Kern führt ein Einschalten, das begonnen hat, jetzt immer zu Ende.
- **Termine:** `AnchorDate` ist der Tag, von dem gezählt wird, `InvoicedTo` der letzte berechnete Tag. Kein Termin liegt in schon berechneter Zeit. Ein neues Intervall beginnt am ersten Tag ohne
  Rechnung (`SeriesAnchor`), ein neuer erster Termin zählt nur, solange es keine Rechnung gibt. Aus einer Rechnung zählt das Abo ab deren Datum (`SourceDate`).
  Wurden Termine übersprungen (später Start, Pause, Modul aus), gilt der frühere: der bisherige nächste Termin oder der erste des neuen Intervalls ab heute. Ein fälliger Termin bleibt.
  `AnchorDay` ist der Tag im Monat: Ein Abo vom 31. bleibt am Monatsende, auch wenn das Intervall einmal wöchentlich oder jährlich war; mit einer Wochenrechnung beginnt der Tag neu.
  `SeriesChangeTests` prüft jedes Paar von Intervallen: kein Tag doppelt, keiner ausgelassen, der noch nicht vorbei ist.
  Nach übersprungenen Terminen führt „hin und zurück" deshalb nicht immer zum alten Termin zurück, sondern zum früheren.
- **Ende im Zeitraum:** Der Zeitraum endet mit dem Vertrag. Die verkürzte letzte Rechnung stellt niemand von selbst aus: Sie bleibt ein Entwurf, der Lauf sagt es, und unter „Zu erledigen" steht
  ein Punkt, bis sie ausgestellt oder gelöscht ist. „Vertrag kündigen" sagt es vorher.
- **Steuer:** Steuerfall und Grund der Befreiung stehen im Formular. Der Grund gilt unabhängig vom Steuerfall des Kopfes, kommt aber nur auf Rechnungen, die ihn brauchen. Fehlt er, startet ein Abo
  nicht, das selbst ausstellt, und ein laufendes wird so nicht gespeichert. Braucht ihn nur eine Position, bleibt der Weg zu ihr offen. Ohne Steuerfall am Kunden wird der einer Dienstleistung vorgeschlagen, nicht der einer Lieferung.
  Ware hat dann ihren eigenen Fall an der Position. Bekommt das Abo einen anderen Kunden, gehen vorgeschlagene Fälle mit, von Hand gewählte bleiben (28.12.2026).
- **Preise:** Ein neues Abo aus dem Formular hat netto oder brutto wie neue Rechnungen (`InvoicingDefaults`); die Seiten nennen es am Einzelpreis.
- **Kunde weg oder gesperrt:** Ohne Kunden öffnet sich das Formular trotzdem, damit jemand einen anderen wählt. Ein gesperrter Kunde bekommt keine Rechnung mehr: Der Lauf scheitert mit eigenem Satz.
- **Abweichung Zeitplaner:** Er ist ein `IModuleJob` (K-05, jede Minute), kein eigener Hintergrunddienst: So läuft er je Firma und nur, wo das Modul an ist.
- **Abweichung Liste:** `ListAsync(ListRequest)` wie in allen Listen (K-12) statt einer eigenen `SubscriptionQuery`.
- **Abweichung Start:** Ein Abo aus dem Formular ist erst „Noch nicht gestartet" (`Paused` ohne `Started`), weil es seine Positionen danach bekommt; „Abo starten" setzt es in Gang. Die API startet mit
  `start: true` sofort. Beendet ist endgültig; löschen geht nur ohne Rechnung.
- **Leistungszeitraum:** Er steht immer am Beleg und damit auf dem Papier. `StatePeriod` schreibt ihn zusätzlich in den Betreff.
- **Mehr Spalten** als oben: Steuerfall, Preise netto oder brutto, Währung, Rabatt und Skonto der ganzen Rechnung (sonst verlöre „Als Abo fortführen" sie), die Beträge für Liste und Kachel, der Stand
  der Mail am Lauf, für welchen Termin schon Bescheid gesagt wurde.
- **Zwei Ereignisse mehr**, `subscriptions.subscription.upcoming` und `….expiring`: K-17 benachrichtigt nur aus Ereignissen. Je Termin und je Vertragsende einmal.
- **Seiten:** Positionen stehen auf einer eigenen Seite. `DocumentLinePage` (V-05) hat dafür überschreibbare Stellen für Laden, Speichern und die Wege zurück; an den Seiten der Belege ändert sich nichts.
- **API:** zusätzlich `POST subscriptions/from-invoice/{documentId}`; `run` nimmt den Termin, den der Aufrufer sah (`date`).
- **Domäne:** `ContractTerm` (frühestes Ende aus Laufzeit, Verlängerung und Frist) und `RecurringRevenue` (Betrag je Monat) in `MatBiz.Domain`; die Termine rechnet `MatBill.Domain` 1.0.0.
- **Demodaten:** drei Abos, eines mit Vertrag, eines pausiert; Rechnungen macht daraus erst die laufende App an ihrem Termin.

### Für die nächsten Pakete

- **E-09, E-12:** `IDocuments.TogetherAsync` nimmt jeder, der aus einem Zeitplan Belege macht: im Rückruf den eigenen DbContext mit `JoinAsync(work.Connection, work.Transaction)` beitreten lassen,
  erst die eigene Zeile sperren, dann prüfen, dann den Beleg erstellen.
- **Jedes Modul mit Zeitplan:** Was in der Aus-Zeit fällig war, erkennt man mit `ModuleSwitchService.OnSinceAsync(id)`, nicht an `OnEnabledAsync` allein: Der Zeitplaner kann schneller sein.
- **Lager und Leistung (E-09):** Der Belegkern schlägt Steuerfälle weiter für Lieferungen vor; wer Leistungen berechnet, fragt `SituationAsync` mit `SupplyKind.Service` wie die Abos.
- **B-02:** Die Vorgaben der Branche sind die Einstellungen `subscriptions.autoIssueDefault`, `.autoSendDefault`, `.noticeDays`, `.contractNoticeDays`.
- **Automatisierung (K-09) und Webhooks:** `subscriptions.run.created` nennt Rechnung und Termin, `subscriptions.run.failed` den Grund und ob es von selbst weitergeht (`Retries`).
