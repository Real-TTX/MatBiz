---
id: E-11
title: Buchhaltung
phase: E
lane: server
repo: MatBiz
size: L
depends: [S-02]
status: fertig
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

- [x] `LedgerTests`: Regeln aus Schritt 2 einzeln, dazu Saldo je Kontoart und Seitentausch beim Storno.
- [x] `AccountingTests.An_entry_by_hand_must_balance_and_is_undone_by_a_reversal` ist aus `parked/tests/AccountingTests.cs` übernommen:
      ungleiche Seiten, unbekanntes Konto und fehlender Text werden abgelehnt; ein Storno lässt sich nicht noch einmal stornieren.
- [x] `AccountingTests.Invoices_and_payments_are_booked_and_the_report_shows_profit_and_vat` ist übernommen und auf die neuen Ereignisse
      umgestellt; ein zweimal zugestelltes Ereignis ergibt eine Buchung.
- [x] `AccountingChartTests`: Einschalten mit SKR03 und mit SKR04 legt je 18 Konten und die Startregeln an; ein zweites Einschalten
      verdoppelt nichts; ausgeschaltet laufen die Handler nicht, die Daten bleiben. (Mehr als 18 Konten, siehe „Umsetzung“.)
- [x] `AccountingUnpostedTests`: Ein Steuerfall ohne Regel landet in „Nicht gebucht“, nach dem Anlegen der Regel bucht „Erneut versuchen“;
      `AccountingCatchUpTests`: Einschalten mit `bookFrom` bucht ältere Belege genau einmal nach.
- [x] `AccountingPeriodTests`: Buchung von Hand in einen festgeschriebenen Monat wird abgelehnt; die automatische Buchung weicht auf den
      ersten offenen Tag aus; Monate lassen sich nur der Reihe nach festschreiben.
- [x] `AccountingVatTests`: Die Umsatzsteuer eines Monats aus dem Journal stimmt mit der Summe der Steuer der Belege dieses Monats überein.
- [x] `AccountingApiTests`: Rechte je Endpunkt, `404 module_off`, Vertragstest und Ereigniskatalog in `tests/contracts` grün.
- [x] Durchlauf von Ende zu Ende mit Playwright: Modul einschalten, Rechnung ausstellen, Zahlung erfassen, Journal zeigt zwei Buchungen,
      Buchung von Hand, Storno, Monat festschreiben, Summen- und Saldenliste öffnen; geprüft bei 390 px.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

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


## Umsetzung

Modul `accounting` (Contracts 0.85.0, Domain 0.50.0), Seiten unter `/accounting`, API unter `/api/apps/v1/accounting` (`docs/API.md`, Abschnitt `accounting`), Ablauf `tests/e2e/flows/91-accounting.mjs`.

### Wie gebucht wird

- **Das Ereignis weckt nur.** `DocumentBooker` liest den Beleg über den Lese-Vertrag seines Moduls (`LedgerSources`) und bucht, was dort jetzt steht. Darum ist es gleich, ob ein Ereignis doppelt, zu spät oder in
  falscher Reihenfolge kommt: Je Beleg gibt es einen Schlüssel (`SourceKey`), eindeutig je Firma und Lauf, dazu den eindeutigen Index auf `EventId`. Geschrieben wird unter einer Sperre je Firma; zwei Worker
  buchen nicht doppelt. Eine Zahlung bucht ihre Rechnungen mit, wenn deren Ereignis noch unterwegs ist.
- **Nachbuchen**: `OnEnabledAsync`, das Einrichten und einmal am Tag `LedgerSweep` gehen die offenen Monate durch (und ein Jahr davor, denn eine Eingangsrechnung kommt oft spät). Das deckt eine Pause des Moduls,
  einen Abbruch zwischen Ereignis und Buchung und ein verlorenes Ereignis ab.
- **Konten kommen nur aus `IDatevAccounts`** (neu dort: `SetAsync` liest alle auf einmal, `AssignPartyAsync` vergibt die Nummer eines Kontakts wie der Export, `TakeTemplateAsync`). Journal und Export nennen für denselben
  Beleg dieselben Konten (`AccountingVatTests.Journal_and_datev_export_name_the_same_accounts_for_the_same_document`). Der Export bucht mit Steuerschlüssel, das Journal mit eigener Zeile: Dafür braucht es die
  Steuerkonten. Sie stehen mit den übrigen Kontonamen in `DatevCharts` (Quelle und `ToCheck`), die Tabelle `PostingRule` hält sie je Firma.
- Jede automatische Buchung prüft vor dem Schreiben Netto + Steuer + Rundung = Betrag des Belegs und Soll = Haben. Die Steuer wird nie neu gerechnet, sie kommt je Steuerfall und Satz vom Beleg. Gegenbelege buchen
  dieselben Konten auf der anderen Seite mit positivem Betrag.
- `EntryDate` ist der Tag des Belegs, `TaxDay` der Tag der Steuer (`TaxDay` aus S-01). Die Auswertung „Umsatzsteuer“ zählt nach `TaxDay` und stimmt mit der Berechnung der Voranmeldung überein.
- Eine Buchung wird nie geändert oder gelöscht: `JournalEntry` und `JournalLine` sind `IWrittenOnce`, der DbContext lehnt jede Änderung ab. Nummern kommen lückenlos aus `INumbers` in derselben Transaktion.

### „Nicht gebucht“

- Wer es in den Einstellungen lösen kann, bekommt den Knopf dorthin und „Erneut versuchen“: Konto fehlt, Steuerkonto fehlt, Konto geschlossen, Kontenrahmen bei DATEV geändert, storniert.
- Nur von Hand oder mit Begründung zu erledigen, weil MatBiz den Buchungssatz nicht sicher kennt: fremde Währung, vor der Rechnung an einen Lieferanten gezahlt, Ausbuchung mit Steuer, Differenzsteuer eines Monats
  (§ 25a UStG), Einlagen, Entnahmen und Kassendifferenz, Gutscheine an der Kasse, Übungsschichten, Beträge, die nicht aufgehen.
- **Automatisch buchen ist aus**: Dann bucht MatBiz nichts von selbst. Beim Abschließen eines Monats kommt jeder Beleg, der weder gebucht noch erledigt ist, mit eigenem Grund (`AutoPostOff`) hierher. Drei Wege führen hinaus:
  MatBiz bucht ihn auf Knopfdruck, eine Buchung von Hand erledigt ihn, oder jemand nennt den Grund, warum er nicht gebucht wird. So kann auch eine Firma, die von Hand bucht, ihre Monate abschließen.
  „Alle erneut versuchen“ lässt diese Vorgänge aus: Eine Buchung von Hand nennt ihren Beleg nicht, darum kann alles schon im Journal stehen. Steht nichts offen, sagt die Seite dort „Nichts offen“ und nicht „Alles gebucht“.
- Ist das Modul eines Belegs aus, sagt „Erneut versuchen“ genau das und nicht, der Beleg sei weg.
- Wird eine automatische Buchung storniert, steht ihr Beleg wieder hier; er bucht sich nicht von selbst neu.

### Entscheidungen

- **Monate (S-03)**: Es gibt eine Sperre für Belege (`tax`) und eine für das Journal (`accounting`), in dieser Folge. `PeriodService.CloseAsync` schließt nur, was in „Festschreibung“ schon fest ist, der Reihe nach, wenn der Monat vorbei,
  alles nachgebucht und nichts mehr offen ist. Buchungen von Hand gehen auch in einen Monat, dessen Belege fest sind, solange das Journal offen ist: Abschlussbuchungen kommen immer danach. Zurück geht es nie.
- **`Requires` ist `invoicing` und `tax`** (geplant: nur `invoicing`). Konten, Steuertag und Festschreibung kommen aus `tax`; ohne dieses Modul gäbe es eine zweite Kontenliste und eine zweite Sperre. `tax` lässt sich nicht
  ausschalten, solange `accounting` an ist.
- **Einrichten auf einer eigenen Seite** (`Setup`, Tabelle `Books`) statt in den allgemeinen Einstellungen: Kontenrahmen, erster Tag, automatisch buchen. Der Kontenrahmen steht ab dem Einrichten fest (geplant: ab der ersten Buchung),
  denn die Konten sind dann angelegt. Führt DATEV schon einen, gibt es nur diesen oder eigene Konten. Der erste Tag lässt sich nur auf einen früheren Tag verlegen und nicht mehr, wenn ein Monat abgeschlossen ist.
- **Firma außerhalb Deutschlands**: SKR03 und SKR04 gelten nur in Deutschland. Eine Firma in Österreich oder der Schweiz führt eigene Konten, trägt sie bei den DATEV-Konten und Steuerkonten ein und liest das auf der Seite.
- Belege vor dem ersten Tag werden nicht gebucht; ihr offener Stand gehört in die Eröffnungsbilanz, die jemand von Hand bucht. Zahlungen darauf werden gebucht.
- Zeilen einer Buchung von Hand haben eigene Seiten (LIST-01); bis zum Buchen ist sie ein Entwurf. Die Id des Entwurfs wird die der Buchung: Ein Doppelklick bucht einmal.
- **Schicht über das Monatsende**: Jeder Monat bekommt seine eigene Buchung mit seinen Verkäufen, Zahlungen und Steuern, Belegtag und Steuertag ist der letzte Verkaufstag darin. Der Teil im Monat des Kassenschlusses behält den
  Schlüssel `shift:<id>`, frühere Teile heißen `shift:<id>:<Jahr-Monat>`. Einlagen, Entnahmen und die Kassendifferenz gehören zum Kassenschluss. Solange eine Schicht mit Verkäufen eines Monats offen ist, lässt sich der Monat
  nicht abschließen. Eine Schicht, die vor dieser Aufteilung als Ganzes gebucht wurde, bekommt keine Teile dazu; wer sie storniert und neu bucht, bekommt die Aufteilung.
- **One-Stop-Shop**: Die Steuer anderer EU-Länder steht in „Umsatzsteuer“ mit eigener Summe und zählt nicht zur Zahllast, auch nicht auf der Kachel, in der CSV und in der API.
- **Rest aus gerundeten Gutschriften**: Nehmen Gutschriften eine Rechnung ganz zurück und bleiben durch das Runden Cent offen (Schweiz: 5 Rappen), bucht MatBiz diesen Rest einmal auf das Rundungskonto. Ein größerer Rest
  kommt unter „Nicht gebucht“.
- **Skonto auf einen Verkauf mit Differenzsteuer** erinnert im Monat der Zahlung noch einmal an die Differenzsteuer; eine Ausbuchung davon wird nie ohne Steuer gebucht, sondern steht unter „Nicht gebucht“.
- **Storno einer Lieferantenzahlung** geht auf das Konto, auf dem die Zahlung steht, auch wenn sich die Art der Personenkonten seitdem geändert hat.
- **Buchung von Hand und Steuer**: Ein Konto, auf das mehrere Steuerfälle oder Sätze laufen, nennt keine Steuer; eine Buchung von Hand darauf zählt darum nicht als Steuergrundlage. Das gilt auch, wenn der zweite Satz erst später
  auf das Konto gelegt wird: Entschieden wird beim Buchen nach den Konten bei DATEV, frühere Buchungen bleiben, wie sie sind. Nennt kein Steuerfall das Konto, gilt, was jemand am Konto gewählt hat.
- **Umschalten während des Abschlusses**: Schaltet jemand „Automatisch buchen“ um, während ein Monat abgeschlossen wird, bleibt der Monat offen (`conflict`).
- **Differenzsteuer**: Die Erinnerung eines Monats kommt auch, wenn der Verkauf unter „Nicht gebucht“ steht und von Hand gebucht wird.
- **Schicht mit Übungsbons**: Sie wartet als Ganzes im ersten Monat, in dem sie verkauft hat, damit keiner ihrer Monate ohne sie abgeschlossen wird.
- Alle Rechte beginnen bei der Leitung. Die Prüferrolle (S-03) bekommt `accounting.read`, sonst nichts.

### Abweichungen vom Paket

- DTOs heißen `LedgerAccountDto`, `LedgerAccountInput`, `LedgerAccountType` (Namen in Contracts sind eindeutig). Mehr als 18 Konten je Rahmen, weil Steuerfälle, Skonto und Bestand eigene brauchen.
- `PostingRule` hält nur die Steuerkonten; Erlös-, Aufwands-, Geld- und Personenkonten stehen allein bei DATEV.
- `purchasing.invoice.paid` wird nicht gebraucht (es nennt keine Buchung). Neu: `purchasing.payment.recorded` je Zahlung. Neu: `IShiftReader` für die Schichten der Kasse (E-10).
- Zusätzliche Seiten: `Setup`, `DraftEdit`, `Draft`, `Line`, `Rule`, `UnpostedItem`, `Document` (Reiter „Buchungen“).

### Grenzen

- Ein Beleg eines abgeschlossenen Monats steht am ersten offenen Tag, zählt für die Umsatzsteuer aber an seinem Steuertag. Die Umsatzsteuer eines abgeschlossenen Monats kann sich so noch ändern; dann ist die Voranmeldung zu berichtigen.
- „Festschreibung“ kennt ohne einen ausgestellten Beleg keinen ersten Monat: Eine Firma, die nie eine Rechnung schrieb, kann ihre Bücher nicht abschließen.
- Eine Kasse ohne Signatureinrichtung läuft in Deutschland nur zur Übung (E-10). Bis es die TSE gibt (X-05), stehen ihre Schichten darum unter „Nicht gebucht“ und nicht im Journal.
- Die Auswertung „Umsatzsteuer“ zeigt kein Netto für einen Steuersatz, wenn eine Buchung von Hand nur die Steuer nennt (etwa Miete an Vorsteuer): Worauf sie entfällt, steht dort nicht.
- Lohn, Anlagen, Abgrenzungen und der Jahresabschluss sind Buchungen von Hand. Gewinnvortrag wird nicht gebucht; Bestandskonten laufen weiter, Erfolgskonten beginnen jedes Jahr bei null.
- Der Rundungsrest aus Gutschriften steht nur im Journal, nicht im DATEV-Export: Dort gibt es keinen Beleg dazu.
- **Ein Cent Rest bei SKR03 und SKR04**: Auch in Deutschland kann nach zwei Gutschriften ein Cent übrig bleiben (3 × 5,01 € netto, erst eine, dann zwei Stück zurück). `DatevCharts` nennt kein Rundungskonto, weil es dafür keine
  eindeutige Quelle gibt (Prüfliste 9.42). Der Cent steht unter „Nicht gebucht“ und hält den Monat offen, bis das Konto einmal eingetragen ist; der Knopf dort führt hin.
- Eine Zahlung über mehrere Rechnungen, die von Hand gebucht und wieder storniert wurde, zeigt Buchung und Storno danach nur im Reiter einer der Rechnungen. Die Summe stimmt überall, und die Zahlung steht bei beiden wieder als offen.
- Eine Verrechnung mit einem Lieferanten zeigt der Reiter „Buchungen“ nur bei einem der beiden Belege.
- Mehrere Zeilen unter „Nicht gebucht“ lassen sich nicht zusammen mit einem Grund erledigen, nur einzeln.
- Eine früher als Ganzes gebuchte Schicht, deren Verkäufe der früheren Monate zusammen null ergeben, lässt sich nicht von einer aufgeteilten unterscheiden. Der frühere Teil wird dann nachgebucht (Summe null).
- Hatte eine früher als Ganzes gebuchte Schicht alle Verkäufe im früheren Monat, wird dieser Teil nach Storno und neuem Versuch nicht nachgebucht. Solche Buchungen gibt es nur aus der Zeit vor der Aufteilung; heute könnte allein eine
  geänderte Zeitzone der Firma dazu führen.
- Bankumsätze bucht erst die Zuordnung (E-06) als Zahlung; ein Umsatz ohne Zuordnung kommt nicht ins Journal.

### Für den Steuerberater

- Alle Kontonummern aus `DatevCharts` samt den neuen Namen und Steuerkonten (`ToCheck`), vor allem § 13b, innergemeinschaftlicher Erwerb, Differenzbesteuerung, Skonto je Satz.
- Darf ein Beleg eines abgeschlossenen Monats am ersten offenen Tag stehen, mit dem Belegtag im Text?
- Reicht die Folge „Belege fest, dann Journal zu“ für die GoBD, und genügt das Verbot im Programm (nicht in der Datenbank)?
- Auf welches Konto gehören Rundungsreste bei SKR03 und SKR04?
- Mahngebühren ohne Umsatzsteuer auf dem Konto, das `DatevCharts` nennt.
