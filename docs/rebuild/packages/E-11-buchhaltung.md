---
id: E-11
title: Buchhaltung
phase: E
lane: server
repo: MatBiz
size: L
depends: [S-02]
status: in-arbeit
---

# E-11 · Buchhaltung

## Ziel

Wer seine Bücher selbst führen will, bekommt eine doppelte Buchführung: Kontenrahmen SKR03 oder SKR04, ein Journal, in das Rechnungen,
Eingangsrechnungen und Zahlungen von selbst gebucht werden, Buchungen von Hand, Storno statt Änderung, das Festschreiben von Monaten und
vier Auswertungen. Das Modul `accounting` ist eine Erweiterung; ohne es bleibt MatBiz bei der Übergabe an DATEV (S-02).

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.2 (`OnEnabledAsync`), 4.3 (Ereignisse, Handler idempotent), 5.1, 5.3 (Steuerfälle), 5.5.
- Vorlage in Generation 2 (Branch `gen2`), seit 1.11.2026 geparkt:
  - `parked/Modules/MatBiz.Modules.Accounting/Data/AccountingDbContext.cs`: `Account`, `AccountType`, `JournalEntry`, `JournalLine`,
    der eindeutige Index auf `EventId`; `…/Services/AccountingService.cs`: der Startkontenrahmen `Chart` (18 Konten SKR03), die Regeln
    von `PostAsync` und `ReverseAsync`, `BalancesAsync`, `LedgerAsync`, `Vat`, `Profit`; `…/Services/InvoiceBooker.cs` (Buchungssätze
    für Rechnung, Gutschrift und Zahlung); `…/Api/AccountingApi.cs`; `parked/tests/AccountingTests.cs` (zwei Tests).
- Paket S-02 (DATEV-Export: Konten und Schlüssel je Steuerfall), V-09 (`InvoiceEvent` mit `Taxes` je Steuerfall und Satz,
  `IInvoiceReader`), V-10 (`payments.payment.recorded`, `IReceivablesReader`), W-04 (`purchasing.invoice.*`, `IPayablesReader`).

## Umfang

**Sitzung 1: Kontenrahmen und Journal.** Danach lässt sich von Hand buchen und stornieren.

1. Projekt `src/Modules/MatBiz.Accounting` mit `AccountingModule : IBizModule`: Id `accounting`, `Tier = Extension`, Bereich „Finanzen“,
   `Requires = [invoicing]`, `Uses = [payments, purchasing]`, Nummernkreis `accounting.entry` (fortlaufende Zahl je Firma).
2. Reine Regeln nach `MatBiz.Domain` als `Ledger`: mindestens zwei Zeilen; jede Zeile hat Soll oder Haben, nie beides, nie negativ; Soll
   gleich Haben; Saldo nach Kontoart (Aktiv und Aufwand: Soll − Haben, sonst Haben − Soll); die Stornobuchung tauscht die Seiten.
3. `Models/`, `Data/` (`internal`), Migration. Beim Einschalten legt `OnEnabledAsync` den gewählten Kontenrahmen an: SKR03 aus `Chart` der
   Vorlage, SKR04 als zweite Liste derselben 18 Konten (siehe Hinweise). Systemkonten lassen sich nicht löschen.
4. `Business/AccountService` und `Business/JournalService` mit `PostAsync` und `ReverseAsync`; die Nummer der Buchung entsteht über
   `INumbers.NextAsync` in derselben Transaktion. Eine Buchung wird nie geändert oder gelöscht.
5. Seiten `Journal`, `Entry` (ansehen, von Hand buchen, stornieren), `Accounts`, `Accounts/Edit` in `src/MatBiz.Web/Areas/accounting/Pages`;
   API in `src/MatBiz.Web/Api/accounting`; Texte in `Resources/Texts/accounting.de.json` und `accounting.en.json`; Tests.

**Sitzung 2: Automatische Buchungen.** Danach bucht jede Rechnung und jede Zahlung von selbst.

6. Tabelle `PostingRule`: Welche Konten eine Belegart mit einem Steuerfall und einem Satz anspricht. Die Startwerte kommen aus dem
   gewählten Kontenrahmen und aus den Konten, die S-02 für DATEV führt (Lese-Vertrag `IDatevAccounts` in `MatBiz.Contracts/Tax`:
   `ChartAsync`, `RevenueAsync`, `ExpenseAsync`, `MoneyAsync`, `PartyAsync`), damit Journal und DATEV-Export dieselben Konten nennen.
   Seite `Rules` zum Ändern.
7. Ereignis-Handler `DocumentBooker` für `invoicing.invoice.issued`, `invoicing.creditNote.issued`, `payments.payment.recorded`,
   `payments.payment.reversed`, `purchasing.invoice.approved` und `purchasing.invoice.paid` (beide aus W-04; die Freigabe meldet die
   Eingangsrechnung als gebucht). Buchungssätze wie in `InvoiceBooker.cs`: Forderung an Erlös und Umsatzsteuer je Satz, Bank an
   Forderung; eine Gutschrift bucht die Gegenseite mit positivem Betrag. Jedes Ereignis wird einmal gebucht (eindeutiger Index auf
   `EventId`, zusätzlich zu `EventReceipt` aus K-07).
8. Was sich nicht buchen lässt (kein Konto für Steuerfall und Satz, Konto gelöscht), landet in `Unposted` mit dem Grund und erscheint auf
   der Seite „Nicht gebucht“ mit „Erneut versuchen“. Die Vorlage bucht einen unbekannten Satz still auf 8400 und 1776: nicht übernehmen.
9. Einstellung `autoPost` und Startdatum `bookFrom`. Ereignisse werden nicht nachgeliefert (K-07): `OnEnabledAsync` bucht die Belege ab
   `bookFrom` über `IInvoiceReader.IssuedAsync`, `IReceivablesReader.PaymentsAsync` und `IPayablesReader.PaymentsAsync` nach, je Beleg einmal.

**Sitzung 3: Abschluss und Auswertungen.**

10. Festschreiben: Tabelle `Period` (Jahr, Monat), der Reihe nach, ohne Zurücknehmen. In einen festgeschriebenen Monat bucht niemand mehr;
    eine automatische Buchung weicht auf den ersten offenen Tag aus und nennt das Belegdatum im Text (Regel der Vorlage).
11. Auswertungen als Dienst und Seite `Reports`: Summen- und Saldenliste, Kontoblatt mit laufendem Saldo, Umsatzsteuer eines Zeitraums
    (Umsatzsteuer je Satz mit Bemessungsgrundlage, Vorsteuer, Zahllast) und Ergebnis (Erlöse − Aufwand), jede als CSV (`IExportSource`,
    K-21). Dazu Kachel „Ergebnis des Jahres, Umsatzsteuer des Monats“ (`ITile`), Ereignis `accounting.period.closed`, Vertragsdateien.

### Daten

Schema `accounting`, Standardspalten aus `BizDbContext`.

- `Account`: `Number` (bis 10 Zeichen, eindeutig je Firma), `Name`, `Type` (Asset, Liability, Equity, Revenue, Expense), `TaxRate`
  (numeric(5,2), null = keiner), `IsSystem`, `IsActive`.
- `JournalEntry`: `Number`, `EntryDate`, `Text`, `Source` (Manual, Automatic), `ReferenceType`, `ReferenceId` (uuid), `ReferenceLabel`,
  `EventId` (eindeutig, wo nicht null), `ReversesId`, `IsReversed`. Kein Soft-Delete: Die Zeile bleibt für immer.
- `JournalLine`: `EntryId`, `AccountId` (Löschen des Kontos verboten, solange Zeilen bestehen), `Debit`, `Credit` (numeric(18,2)).
- `PostingRule`: `DocumentKind` (Invoice, CreditNote, IncomingInvoice, PaymentIn, PaymentOut), `TaxCase`, `TaxRate`, `MainAccount`,
  `TaxAccount`, `CounterAccount`. `Period`: `Year`, `Month`, `ClosedAt`, `ClosedById`; eindeutig je Firma.
- `Unposted`: `EventId`, `EventType`, `ReferenceType`, `ReferenceId`, `Reason`, `ResolvedAt`.

### Dienste (Business)

- `AccountService`: `ListAsync()`, `SaveAsync(AccountInput)`, `DeleteAsync(id, revision)`, `EnsureChartAsync(chart)`.
- `JournalService`: `ListAsync(JournalQuery)`, `FindAsync(id)`, `PostAsync(PostingInput)`, `ReverseAsync(id)`.
- `PostingRuleService`: `ListAsync()`, `SaveAsync(PostingRuleInput)`; `UnpostedService`: `ListAsync()`, `RetryAsync(id)`;
  `PeriodService`: `ListAsync(year)`, `CloseAsync(year, month)`.
- `LedgerReportService`: `BalancesAsync(from, to)`, `LedgerAsync(accountId, from, to)`, `VatAsync(from, to)`, `ResultAsync(from, to)`.
- DTOs in `MatBiz.Contracts` (Namensraum `Accounting`): `AccountDto`, `AccountInput`, `JournalEntryDto`, `JournalLineDto`, `PostingInput`,
  `PostingLineInput`, `PostingRuleDto`, `PeriodDto`, `UnpostedDto`, `AccountBalanceDto`, `LedgerLineDto`, `VatReportDto`, `ResultDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/accounting/Journal`, `/accounting/Entry`, `/accounting/Accounts`, `/accounting/Accounts/Edit`, `/accounting/Rules`, `/accounting/Unposted`, `/accounting/Periods`, `/accounting/Reports` |
| API | `GET/PUT/DELETE /api/apps/v1/accounting/accounts[/{id}]`, `GET/POST …/entries`, `GET …/entries/{id}`, `POST …/entries/{id}/reverse`, `GET/PUT …/rules[/{id}]`, `GET …/unposted`, `POST …/unposted/{id}/retry`, `GET …/periods`, `POST …/periods/{year}/{month}/close`, `GET …/reports/balances`, `…/reports/ledger`, `…/reports/vat`, `…/reports/result` |
| Rechte | `accounting.read`, `accounting.book`, `accounting.manage` (Konten, Regeln), `accounting.close`, `accounting.export` |
| Ereignisse | veröffentlicht `accounting.entry.posted`, `accounting.period.closed`; behandelt die sechs Ereignisse aus Schritt 7 |
| Einstellungen | `chart` (SKR03 oder SKR04, nach der ersten Buchung fest), `autoPost` (Standard an), `bookFrom` (Datum) |
| Erweiterungspunkte | `ITile`, `IRecordTabs` „Buchungen“ an Rechnung und Eingangsrechnung; Features `accounting` |

## Nicht im Umfang

- Der DATEV-Export selbst und seine Einstellungen: S-02. Die Zahlen der Voranmeldung und ihre Kennzahlen: S-01; senden: X-03.
- Bankumsätze lesen und zuordnen: E-06. Kassenbuch und Tagesabschluss: E-10. Festschreibung der Belege und Prüfer-Export: S-03.
- Jahresabschluss, Bilanz, Einnahmenüberschussrechnung als Formular, Anlagenbuchhaltung, Kostenstellen: kein Paket; was davon
  gebraucht wird, kommt als Vorschlag. Offene Posten und Mahnwesen: V-10.

## Fertig, wenn

- [ ] `LedgerTests`: Regeln aus Schritt 2 einzeln, dazu Saldo je Kontoart und Seitentausch beim Storno.
- [ ] `AccountingTests.An_entry_by_hand_must_balance_and_is_undone_by_a_reversal` ist aus `parked/tests/AccountingTests.cs` übernommen:
      ungleiche Seiten, unbekanntes Konto und fehlender Text werden abgelehnt; ein Storno lässt sich nicht noch einmal stornieren.
- [ ] `AccountingTests.Invoices_and_payments_are_booked_and_the_report_shows_profit_and_vat` ist übernommen und auf die neuen Ereignisse
      umgestellt; ein zweimal zugestelltes Ereignis ergibt eine Buchung.
- [ ] `AccountingChartTests`: Einschalten mit SKR03 und mit SKR04 legt je 18 Konten und die Startregeln an; ein zweites Einschalten
      verdoppelt nichts; ausgeschaltet laufen die Handler nicht, die Daten bleiben.
- [ ] `AccountingUnpostedTests`: Ein Steuerfall ohne Regel landet in „Nicht gebucht“, nach dem Anlegen der Regel bucht „Erneut versuchen“;
      `AccountingCatchUpTests`: Einschalten mit `bookFrom` bucht ältere Belege genau einmal nach.
- [ ] `AccountingPeriodTests`: Buchung von Hand in einen festgeschriebenen Monat wird abgelehnt; die automatische Buchung weicht auf den
      ersten offenen Tag aus; Monate lassen sich nur der Reihe nach festschreiben.
- [ ] `AccountingVatTests`: Die Umsatzsteuer eines Monats aus dem Journal stimmt mit der Summe der Steuer der Belege dieses Monats überein.
- [ ] `AccountingApiTests`: Rechte je Endpunkt, `404 module_off`, Vertragstest und Ereigniskatalog in `tests/contracts` grün.
- [ ] Durchlauf von Ende zu Ende mit Playwright: Modul einschalten, Rechnung ausstellen, Zahlung erfassen, Journal zeigt zwei Buchungen,
      Buchung von Hand, Storno, Monat festschreiben, Summen- und Saldenliste öffnen; geprüft bei 390 px.
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Entscheidung des Inhabers: eigene doppelte Buchführung oder nur Vorkontierung mit Übergabe an DATEV. Der Plan rechnet mit der
  Buchhaltung als Erweiterung, die aus bleibt, bis eine Firma sie einschaltet; der Kern setzt sie nirgends voraus.
- Kontonummern: SKR03 steht in der Vorlage (`AccountingService.Chart`, 18 Konten von 0800 bis 8400). Für SKR04 gibt es keine Vorlage:
  jede Nummer kommt aus dem veröffentlichten DATEV-Kontenrahmen, nichts aus dem Gedächtnis; die Quelle steht als Kommentar an der Liste,
  und die Liste ist als „zu prüfen“ markiert. Ein Steuerberater prüft beide Listen im Paket S-04, vor M3.
- Die Vorlage hält „festgeschrieben bis“ als Text in den Einstellungen, liest Ereignisse als rohes JSON (dort noch
  `invoicing.payment.received`) und benutzt `MatBiz.Sdk.Ui.Fmt` im Dienst. Neu: Tabelle `Period`, typisierte Ereignisse, Format erst auf der Seite.
- Steuerfälle ohne Steuer (§ 13b, innergemeinschaftliche Lieferung, § 19, Ausfuhr) und Skonto brauchen eigene Konten je Kontenrahmen. Die
  Startregeln decken nur Regelsatz, ermäßigt und steuerfrei; alles andere erscheint in „Nicht gebucht“, bis die Firma ein Konto zuordnet.
- Unveränderbarkeit der Buchungen folgt den GoBD; der Recherchebericht 09 führt diese Anforderung als nicht nachgeprüftes Wissen.
- S-02 ist die einzige Voraussetzung im Kopf; gebraucht werden auch K-07, K-08 und K-21 (alle M1) sowie V-09, V-10 und W-04 (über S-02).
