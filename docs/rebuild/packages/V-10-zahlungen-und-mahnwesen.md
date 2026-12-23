---
id: V-10
title: Modul Zahlungen & Mahnwesen
phase: V
lane: server
repo: MatBiz
size: L
depends: [V-09, K-20]
status: fertig
---

# V-10 · Modul Zahlungen & Mahnwesen

## Ziel

Das Modul `payments` führt die offenen Posten der Ausgangsrechnungen: Zahlungseingänge ganz, in Teilen und mit Skonto, Verrechnung
von Gutschriften, Fälligkeiten. Darauf sitzt das Mahnwesen mit Mahnstufen als Daten, einem Mahnlauf, den ein Mensch bestätigt, Gebühren,
Zinsen und Mahnschreiben als PDF per Mail. Die Rechnung erfährt ihren Zahlungsstand über Ereignisse.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.2, 4.3, 5.2 und 5.5; `docs/rebuild/research/06-matbill-und-rechnungscode.md`, Abschnitt 2.
- Paket V-09 und sein Code: `InvoiceEvent` (Fälligkeit, Skonto, `Taxes`), `InvoiceService.ApplyBalanceAsync`, `BalanceInput`,
  Tabelle `invoicing.InvoiceBalance`. Paket K-20: `MailService`, Vorlagen je Art und Sprache, Zustellprotokoll. Paket V-07:
  `LetterFrame` und `PrintStationery` in `MatBiz.Rendering`, `StationeryService`. Pakete K-07, K-13, K-15, K-17.
- Generation 2 (Branch `gen2`), Ordner `src/Modules/MatBiz.Modules.Invoicing`: `Services/InvoicingService.cs`, Methode
  `AddPaymentAsync` (nur ausgestellte, nicht bezahlte Rechnungen; Betrag auf Cent gerundet, größer als 0, höchstens der offene Betrag;
  Ereignisse in derselben Transaktion) und `PaymentEventPayload`; Entität `Payment` in `Data/InvoicingDbContext.cs`; der Zahlungsteil
  des ersten Tests in `tests/MatBiz.Tests/Integration/InvoicingTests.cs`.
- Mockup `docs/rebuild/mockups/03-rechnungen.html`: „Überfällig", „1. Mahnung", „Zahlung erfassen". Das Mahnwesen hat keine Vorlage.

## Umfang

**Sitzung 1: offene Posten und Zahlungen.**

1. Projekt `src/Modules/MatBiz.Payments` mit `PaymentsModule : IBizModule`: Id `payments`, `Tier.Core`, Bereich „Finanzen", `Requires`
   `invoicing`. Bereich und API in `MatBiz.Web`, Texte in `Resources/Texts/payments.de.json` und `.en.json`.
2. Offene Posten aus Ereignissen, jedes Ereignis einmal: `invoicing.invoice.issued` legt einen Posten an (Brutto, Fälligkeit, Skonto,
   Steuerbeträge), `invoicing.creditNote.issued` einen Posten mit negativem Betrag, `invoicing.invoice.cancelled` schließt den Posten
   und verrechnet ihn mit seiner Gutschrift. `OnEnabledAsync` holt über `IInvoiceReader.OpenAsync` nach, was vor dem Einschalten entstand.
3. Reine Regeln in `MatBiz.Domain/Payments`: `SettlementRules` (Betrag größer als 0, höchstens offen, Zustand nach der Zuordnung) und
   `CashDiscountRules.Split(taxes, discount)` (Skonto verteilt sich im Verhältnis der Beträge auf Steuerfall und Satz und mindert Netto
   und Steuer; Rundungsrest in die größte Gruppe). Dieselbe Regel nimmt W-04 für die Vorsteuer.
4. `PaymentService.RecordAsync(PaymentInput)`: Datum, Betrag, Zahlungsart (Werteliste `payments.method`, K-10), Verwendungszweck und
   Zuordnungen auf einen oder mehrere Posten eines Kontakts. Innerhalb der Skontofrist schlägt der Dienst den Skontobetrag vor; ein
   Rest ohne Zuordnung bleibt an der Zahlung „nicht zugeordnet" und lässt sich später zuordnen (`AllocateAsync`). Liegt das
   Zahlungsdatum in einem festgeschriebenen Monat, lehnt der Dienst mit `period_locked` ab (`IPeriodLocks.IsLockedAsync(date)` in
   `MatBiz.Contracts/Tax`; umgesetzt von S-03; ist `tax` aus, ist nichts gesperrt). Ist S-03 noch nicht zusammengeführt, legt dieses
   Paket den Vertrag mit der Signatur aus S-03 und die leere Umsetzung im Kern („nichts gesperrt") an.
4a. Schreib-Vertrag `IPaymentBooking` in `MatBiz.Contracts/Payments` für andere Module (Bank E-06, Kasse E-10):
   `RecordAsync(source, key, PaymentInput)` und `ReverseAsync(source, key, paymentId, reason)`. `source` und `key` bilden den
   Idempotenzschlüssel: Ein zweiter Aufruf mit demselben Schlüssel bucht nichts und liefert die erste Zahlung. Umgesetzt über
   `PaymentService`, mit denselben Regeln und Rechten; ist `payments` aus, liefert der Kern eine leere Umsetzung mit `Available` falsch.
5. Nach jeder Änderung eines Postens geht `payments.item.changed` (Beleg, bezahlt, offen, Mahnstufe, `Sequence`) in die Outbox. Dazu
   eine kleine Ergänzung im Modul `invoicing`: `BalanceHandler` behandelt dieses Ereignis und ruft `InvoiceService.ApplyBalanceAsync`.
6. Seiten und Endpunkte für Posten und Zahlungen; Aktion „Zahlung erfassen" und Reiter „Zahlungen" an der Rechnung (`IRecordActions`).

**Sitzung 2: Korrekturen, Verrechnung, Beiträge.**

7. Eine Zahlung wird nie geändert oder gelöscht: `ReverseAsync(id, reason)` schreibt die Gegenzeile und öffnet die Posten wieder.
8. `OffsetAsync(creditItemId, itemId, amount)` verrechnet eine Gutschrift mit einer Rechnung desselben Kontakts; `RefundAsync` erfasst
   die Auszahlung einer Gutschrift; `WriteOffAsync(itemId, amount, reason)` bucht einen Rest aus (eigenes Recht, mit Grund, im Audit).
9. `IReceivablesReader` in `MatBiz.Contracts/Payments` für DATEV und Auswertungen (unten). Kachel „Überfällig" (`ITile`), Einträge in
   „Zu erledigen" („Mahnlauf fällig", K-17), Suche nach Verwendungszweck, CSV-Export der offenen Posten (K-21), Demodaten „Klangwerk".

**Sitzung 3: Mahnwesen.**

10. Mahnstufen je Firma als Daten, Vorgabe drei Stufen: „Zahlungserinnerung" (7 Tage nach Fälligkeit), „1. Mahnung" und „2. Mahnung"
    (je 14 Tage nach der vorigen), je Stufe Name, Abstand, Gebühr (Vorgabe 0), Zinsen ja oder nein, neue Frist in Tagen, Mailvorlage.
11. Reine Regeln `MatBiz.Domain/Payments/DunningRules`: nächste Stufe eines Postens zu einem Stichtag (überfällig, Abstand erreicht,
    keine Sperre, über der Bagatellgrenze, Gutschriften des Kontakts abgezogen) und Zinsen (`offen × Satz × Tage / 365`, auf Cent).
12. Mahnlauf in zwei Schritten: `DunningService.ProposeAsync(asOf)` liefert den Vorschlag je Kontakt; ein Mensch wählt ab oder bestätigt;
    `RunAsync(selection)` schreibt je Kontakt eine `DunningNotice` mit allen fälligen Posten, Gebühr und Zinsen, hebt die Stufen und
    veröffentlicht `payments.dunningNotice.sent`. Nichts wird ohne Bestätigung gemahnt.
13. Mahnschreiben: `LetterPdf.Render(PrintLetter, PrintStationery)` in `MatBiz.Rendering` (Anschrift, Titel, Text, Tabelle, Summen,
    Schluss; nutzt `LetterFrame`) und `ILetterOutput.RenderAsync(LetterInput)` im Kern, damit das Modul das Paket nicht referenziert.
    Das PDF liegt im Dateidienst (K-15) an der Mahnung. Nummernkreis `payments.dunning` mit `MA-{YYYY}-{NNNN}`.
14. Versand über `MailService` (K-20) mit den Vorlagen `payments.dunning.1` bis `.3`, deutsch und englisch; Zustellstatus an der
    Mahnung; ohne Mailweg bleibt das PDF zum Drucken. Dazu Mahnsperre je Posten und je Kontakt (Grund, Ablauf) und die Seiten.

### Daten

| Tabelle (Schema `payments`) | Wichtige Spalten | Regel |
|---|---|---|
| `OpenItem` | `DocumentAppId` (eindeutig), `DocumentNumber`, `Kind`, `ContactAppId`, `ContactName`, `DocumentDate`, `DueDate`, `Gross`, `Paid`, `Discount`, `Open`, `State`, `DunningLevel`, `LastDunningDate`, `DiscountPercent`, `DiscountUntil`, `Taxes` (jsonb), `Sequence` | `Open` = `Gross` − `Paid` − `Discount`; Änderung nur mit Zeilensperre |
| `Payment` | `PaymentDate`, `Amount`, `Method`, `Reference`, `ContactAppId`, `Unallocated`, `ReversesId`, `Source`, `SourceKey` | nie geändert; Storno ist eine Gegenzeile; (`Source`, `SourceKey`) eindeutig je Firma, wo gesetzt |
| `Allocation` | `PaymentId`, `OpenItemId`, `Kind` (`Payment`, `CashDiscount`, `Offset`, `WriteOff`, `Fee`), `Amount`, `DiscountTaxes` (jsonb) | Summe je Zahlung höchstens ihr Betrag |
| `DunningLevel` | `Level`, `Name`, `DaysAfter`, `Fee`, `ChargeInterest`, `PaymentDays`, `MailTemplate` | `Level` eindeutig je Firma |
| `DunningNotice`, `DunningNoticeItem` | `Number`, `ContactAppId`, `NoticeDate`, `Level`, `Fee`, `Interest`, `Total`, `PayUntil`, `FileId`, `SentState`; je Zeile `OpenItemId`, `Level`, `Open`, `Interest` | festgeschrieben mit der Nummer |
| `DunningBlock` | `ContactAppId` oder `OpenItemId`, `Until`, `Reason` | |
| `HandledEvent` | `EventId` (eindeutig) | ein zweimal zugestelltes Ereignis zählt einmal (prüfen: Bietet K-07 das schon, entfällt die Tabelle) |

### Dienste (Business)

- `OpenItemService`: `ListAsync(ListRequest)`, `SummaryAsync()`, `GetAsync(id)`, `ForDocumentAsync(documentAppId)`, `SetBlockAsync(…)`.
- `PaymentService`: `ListAsync(ListRequest)`, `GetAsync(id)`, `ProposeAsync(contactId, amount, date)`, `RecordAsync(PaymentInput)`,
  `AllocateAsync(id, allocations)`, `ReverseAsync(id, reason)`, `OffsetAsync(…)`, `RefundAsync(…)`, `WriteOffAsync(…)`.
- `DunningService`: `LevelsAsync()`, `SaveLevelsAsync(levels, revision)`, `ProposeAsync(asOf)`, `RunAsync(selection)`,
  `NoticesAsync(ListRequest)`, `NoticeAsync(id)`, `NoticePdfAsync(id)`, `SendAsync(id, MailInput)`.
- `IPaymentBooking` (Schreib-Vertrag, Schritt 4a): `Available`, `RecordAsync(source, key, PaymentInput)`, `ReverseAsync(source, key,
  paymentId, reason)`.
- `IReceivablesReader`: `PaymentsAsync(from, to)` → `ReceivedPaymentDto` mit Zuordnungen und Skonto je Steuerfall und Satz,
  `OpenAsync(asOf)` → `OpenItemDto`. DTOs und Nutzlasten der Ereignisse in `MatBiz.Contracts/Payments`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/payments/OpenItems`, `/payments/Payments`, `/payments/Payments/New`, `/payments/Payments/Details`, `/payments/Dunning`, `/payments/Dunning/Notices`, `/payments/Dunning/Levels` |
| API | unter `/api/apps/v1/payments`: `GET open-items`, `GET open-items/summary`, `GET open-items/{id}`, `PUT open-items/{id}/block`, `POST open-items/{id}/write-off`, `POST open-items/offset`, `GET/POST payments`, `GET payments/proposal`, `GET payments/{id}`, `POST payments/{id}/allocate`, `POST payments/{id}/reverse`, `GET/PUT dunning/levels`, `GET dunning/proposal`, `POST dunning/runs`, `GET dunning/notices`, `GET dunning/notices/{id}`, `GET dunning/notices/{id}/pdf`, `POST dunning/notices/{id}/send` |
| Rechte | `payments.read`, `payments.record` (erfassen, zuordnen, stornieren), `payments.dunning` (Mahnlauf, senden), `payments.manage` (Stufen, Sperren, ausbuchen) |
| Ereignisse | veröffentlicht `payments.payment.recorded`, `payments.payment.reversed`, `payments.item.changed`, `payments.dunningNotice.sent`; behandelt `invoicing.invoice.issued`, `invoicing.creditNote.issued`, `invoicing.invoice.cancelled` |
| Einstellungen | `payments.dunning.interestPercent` (0), `payments.dunning.minimumOpen` (0), `payments.discount.graceDays` (0) |
| Erweiterungspunkte | `IReceivablesReader`, `IPaymentBooking`, `ILetterOutput` (Kern); Aktion und Reiter an der Rechnung, Reiter „Offene Posten" am Kontakt |

## Nicht im Umfang

- Kontoauszüge lesen und Zahlungen vorschlagen (`MatBill.Core/Banking`, `PaymentMatcher`): E-06. Barzahlung an der Kasse: E-10.
- Zahlungen an Lieferanten und offene Posten des Einkaufs: W-04 (`PayablesService`). Lastschriften und SEPA-Dateien: nicht geplant.
- Buchungen von Zahlung und Skonto: S-02 und E-11. Umsatzsteuer nach Skonto in der Voranmeldung: S-01 (aus `payments.payment.recorded`).
- Mahnungen automatisch ohne Bestätigung: E-14, wenn überhaupt. Rechnungen per Mail senden: V-11. Zahlungen im Client: D-06.

## Fertig, wenn

- [x] Übernommen aus Generation 2: `An_invoice_is_paid_in_parts_and_never_more_than_is_open` (200,00 auf 497,40 ergibt `PartiallyPaid`
      und offen 297,40; 300,00 wird abgelehnt; der Rest ergibt `Paid`; ein Entwurf nimmt keine Zahlung).
- [x] Reine Tests: `CashDiscountRulesTests` (zwei Sätze, Rundungsrest, Summe der Teile gleich dem Skonto), `SettlementRulesTests`,
      `DunningRulesTests` (Abstand, Sperre, Bagatellgrenze, Gutschrift abgezogen, Zinsen).
- [x] Tests `A_payment_within_the_discount_period_settles_the_item_with_discount`, `One_payment_settles_several_invoices`,
      `A_reversed_payment_opens_the_item_again_and_the_invoice_follows` (über `payments.item.changed` und `BalanceHandler`);
      `IPaymentBooking_with_the_same_key_books_once`; `A_payment_in_a_locked_month_is_refused` (`IPeriodLocks` als Testdouble).
- [x] Tests `An_event_delivered_twice_opens_one_item`, `Switching_the_module_on_catches_up_with_issued_invoices`,
      `A_cancelled_invoice_leaves_no_open_item`, `A_credit_note_is_offset_against_an_invoice`.
- [x] Test `The_dunning_run_proposes_and_dunns_only_what_was_confirmed`, `A_blocked_item_is_never_proposed`,
      `A_notice_raises_the_level_and_carries_fee_and_interest`, `A_notice_is_sent_with_the_template_of_its_level` (Mail-Fake aus F-06).
- [x] API-Tests: `POST payments` mit gleichem `Idempotency-Key` bucht einmal; Modul aus ergibt 404 `module_off`; ohne
      `payments.record` 403; Vertragstest und Ereigniskatalog in `tests/contracts` aktualisiert.
- [x] Ende zu Ende (Playwright): Teilzahlung an einer Rechnung, Rest mit Skonto; eine überfällige Rechnung im Mahnlauf bestätigen,
      das Schreiben als PDF öffnen; die Liste der Rechnungen zeigt „Zahlungserinnerung"; Seiten bei 390 px bedienbar.
- [x] Texte und Mailvorlagen deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Zinssatz, Gebühren und Pauschalen bei Verzug sind Recht, das research/09 nicht behandelt: Vorgabe 0, der Betrieb trägt sie ein, die
  Vorlagen nennen keine Paragrafen. Ob Mahnungen Gebühren und Zinsen tragen, ist eine Entscheidung des Inhabers (Plan: einstellbar).
- Der Zahlungsstand der Rechnung folgt dem Posten mit kurzer Verzögerung (Outbox); `POST payments` antwortet mit dem neuen Posten.
- `BalanceHandler` ist die einzige Änderung am Modul `invoicing`. Ist `payments` aus, bleibt jede Rechnung „Ausgestellt".
- Eine Mahnung ist kein Beleg des Belegkerns; Gebühren und Zinsen stehen nur auf dem Schreiben und im Posten (vor DATEV prüfen: S-02).
- K-07 (Zustellung der Ereignisse), K-17 und K-21 sind mit M1 fertig; die Beiträge aus Schritt 9 gehören fest zum Paket.
- Zahlungsstand der Rechnung: `payments` führt die Posten und veröffentlicht `payments.item.changed`; der `BalanceHandler` in
  `invoicing` (Schritt 5) ruft `InvoiceService.ApplyBalanceAsync` (V-09).

## Umsetzung (23.12.2026)

- **Modul** `src/Modules/MatBiz.Payments`, Rechte `payments.read|record|dunning|manage`, Menü „Offene Posten", „Zahlungen", „Mahnungen". Posten, Beträge und Mahnungen brauchen dazu
  `invoicing.read`, Namen von Kunden `contacts.read`; das prüft der Dienst (`PaymentScope`), nicht nur die Seite.
- **Abweichung Betrag:** Ein Posten hat `Amount` = `totals.Payable` seines Belegs (nicht Brutto: die Schweiz rundet auf 5 Rappen). Statt einer Spalte `Discount` für alles stehen
  `Paid`, `Discount`, `WrittenOff`, `Offset`, `Credited` und `Rounding` getrennt da. `Open` = `Amount` minus alles davon. Der Zustand wird gerechnet, nicht gespeichert.
- **Abweichung Gutschriften:** `invoicing` bucht die Gutschriften seiner Rechnung selbst (V-09). Hier bekommt jede einen negativen Posten, der sofort mit der eigenen Rechnung verrechnet
  wird, soweit die offen ist; der Rest ist ein Guthaben. An `invoicing` gehen nur `Paid` (erhalten minus zurückgezahlt) und `Settled` (Skonto, ausgebucht, was mit **anderen** Rechnungen
  verrechnet ist, mit Vorzeichen). Beweis über eine gemischte Folge: `The_invoice_always_shows_what_its_items_say_over_a_mixed_sequence`.
- **Abweichung `HandledEvent`:** entfällt. K-07 stellt jedes Ereignis mindestens einmal zu, in der Reihenfolge der Outbox, solange nichts scheitert; ein gescheitertes kommt mit wachsendem
  Abstand bis zu achtmal wieder, spätere gehen derweil weiter. Also kann ein Ereignis doppelt und nach einem späteren kommen. Der Handler liest deshalb nur, um welche Rechnung es geht, und
  holt ihren Stand über `IInvoiceReader` (`ItemLedger.FollowAsync`); das Ergebnis hängt vom Stand ab, nicht vom Ereignis. Ist das Modul aus, bekommt es keines: `OnEnabledAsync` holt alles
  nach (auch gutgeschriebene, überzahlte und stornierte Rechnungen), ohne einen Posten zweimal anzulegen.
- **Abweichung Buchungen:** `PaymentKind` kennt neben Eingang und Rückzahlung auch Zuordnung, Verrechnung, Ausbuchung, Stornierung der Rechnung und den Stand beim Einschalten: Alles, was einen
  Posten ändert, ist eine Buchung mit Tag und Grund und lässt sich stornieren.
- **Bezahlte Mahngebühr:** `PaymentKind.Fee` (statt einer Zuordnungsart) nimmt einen Teil des Rests einer Zahlung, Betrag in `Fee`, gern mit der Mahnung. Sie berührt keinen Posten und ist kein
  Guthaben, das der nächste Mahnlauf abzieht; storniert wird sie allein oder mit ihrer Zahlung. Ist der Rest genau Gebühr plus Zinsen eines Schreibens, dessen Rechnungen noch offen oder in den
  letzten 60 Tagen vor der Zahlung bezahlt sind, schlägt die Seite das vor. `IReceivablesReader` meldet sie als eigene Zeile: kein Umsatz mit Steuer.
- **Sperren:** Jede Buchung hält erst Namen (Mahnsperren), dann Zahlungen, dann alle betroffenen Posten in einer Anweisung nach aufsteigender Id, und liest danach. `Sequence` steigt je Posten
  unter dieser Sperre.
- **Skonto:** Prozent vom offenen Rest, nur innerhalb der Frist (plus `graceDays`) und nur, wenn der ganze Rest damit erledigt ist. Aufteilung auf Steuerfall und Satz an der Zuordnung.
  Vorgeschlagen wird das gedruckte Skonto (in der Schweiz auf 5 Rappen), erlaubt ist das größere von gedruckt und gerechnet.
- **Seiten:** Kein Betrag wird in einer Tabelle getippt. Mehrere Rechnungen werden angekreuzt, das Geld geht an die älteste Fälligkeit; eine andere Aufteilung geht über den Rest der Zahlung und
  eine eigene Seite je Zuordnung.
- **API:** zusätzlich `GET open-items/of/{documentId}` und `POST payments/refund`; jede Buchung nimmt eine selbst gewählte `id` (dieselbe noch einmal: `200` mit der ersten Buchung).
- **Verträge:** zusätzlich `IPaymentBooking.ProposeAsync`, `IReceivablesReader.DunningNamesAsync`, `IInvoiceReader.CreditNotesAsync`, `InvoiceListItem.DunningName`. `IPeriodLocks` steht in
  `MatBiz.Contracts/Tax` mit der leeren Umsetzung im Kern (S-03 ersetzt sie).
- **Änderungen an `invoicing`** neben `BalanceHandler`: `CreditNotesAsync`, die Mahnstufe als Status in Liste und Rechnung, der Knopf „Zahlung erfassen", und die Demo überlässt die Zahlungen
  diesem Modul, wenn es an ist (dieselben Zahlen in der Liste). Die Rechnungen erfahren davon über die Ereignisse der laufenden App: Die Demo stellt selbst keine zu, denn sie läuft
  auch neben der App, und zwei Prozesse, die dieselbe Outbox leeren, stören sich (eindeutiger Beleg je Ereignis und Handler).
- **Kern:** `Event<T>(…, right)` nennt ein eigenes Leserecht für ein Ereignis. Die vier Ereignisse des Moduls erzählen von Rechnungen, also brauchen sie `invoicing.read` (Automatisierung und
  ihr Protokoll).
- **Formulare:** Hat eine Seite mehrere Handler, nennt das Hauptformular `asp-page-handler=""`. Ohne das schickt der Browser es noch einmal an den Handler, von dem die Seite kam (hat der
  Ablauf 66 gefunden: „Buchen" prüfte nur noch einmal).

### Mahnwesen

- **Vorschlag:** Posten mit überschrittener Fälligkeit und erreichtem Abstand, ohne Sperre, mindestens `minimumOpen`. Vorher geht das Guthaben des Kunden (Gutschriften und nicht zugeordnete
  Zahlungen) an die ältesten Rechnungen, unabhängig davon, was angekreuzt ist. Ein Schreiben je Kunde und Währung, in der höchsten Stufe seiner Posten.
- **Lauf:** eine Transaktion je Schreiben. Unter der Sperre wird es neu gerechnet; was inzwischen bezahlt, gesperrt oder gemahnt ist, bleibt weg und steht in `leftOut`. Zweimal bestätigt
  schreibt einmal (dazu eindeutig: Posten und Stufe). Ein Vorschlag von gestern wird abgelehnt (`outdated`).
- **Schreiben:** `Letter` (jsonb) hält Wortlaut und Beträge fest, sobald die Nummer vergeben ist. Das PDF entsteht nach der Buchung und liegt im Dateidienst; scheitert das, entsteht es beim ersten
  Öffnen aus denselben Werten. Sprache ist die des Kunden, auch die Überschrift, solange die Stufe ihren mitgebrachten Namen hat.
- **Mail:** höchstens einmal. Der Schlüssel der Mail (`DedupKey`) kommt aus Mahnung und Versuch. Wartet sie, steht das da; ist unklar, ob sie ankam (C-05), heißt sie „Versand unklar" und wird nie
  noch einmal gesendet. Dafür sagt `kernel.mail.failed` jetzt `unclear` (`MailEvent.Unclear`, `MailTransportException.MayHaveArrived`).
- **Mahnstufen:** Liste und eine Seite je Stufe; nur die letzte lässt sich löschen. Gespeichert werden immer alle zusammen mit einer `revision`.
- **Nicht am Vorschlag:** ob ein Kunde eine Mailadresse hat. Der Lauf nennt danach, wie viele Schreiben nicht per Mail gingen.

### Nach der Prüfung (zweite Runde)

- **Familie:** Rechnung und Gutschriften sind nie in beide Richtungen offen: auch eine Gutschrift über null (sie nimmt eine Abzugszeile zurück) geht an ihre Rechnung.
- **Zinsen** je Posten nach seiner eigenen Stufe. Stehen in einem Schreiben mehrere Stufen, gelten ein neutraler Brieftext und die Vorlage `payments.dunning.mixed`: keiner behauptet eine frühere
  Erinnerung. Ein eigener Text der Stufe geht vor.
- **Nächste Stufe** nach `DaysAfter` Tagen, aber nie vor Ablauf der Frist, die im letzten Schreiben steht: Der Posten merkt sie sich (`LastDunningPayUntil`), denn in einem gemischten Schreiben
  kommt sie von der höchsten Stufe, und die Stufen lassen sich danach ändern.
- **Lauf:** jedes Schreiben geht gleich nach seiner Buchung hinaus. Scheitert eines, geht es mit dem nächsten weiter, und das gescheiterte steht in `failed`; heute schon gemahnte stehen in
  `alreadyDunned`.
- **Später senden:** nur, solange ein Schreiben von jetzt für diese Rechnungen nicht weniger verlangen würde (`notice_changed`). Gerechnet wird wie im Lauf, mit dem Guthaben, das der Kunde jetzt
  hat (`DunningLetters.Ask`): Geht das abgezogene Guthaben an die Rechnung, stimmt das Schreiben weiter; ist das Geld ohne Rechnung da, geht es nicht mehr hinaus. Nach der letzten Stufe
  verspricht der Text keinen Lauf mehr.
- **Formulare** mit `asp-page-handler=""` tragen ihren Datensatz in der Adresse (`asp-route-id` …): Wer sich beim Speichern neu anmelden muss, kommt zu ihm zurück. Ein Architekturtest prüft das.
- **Ereignis** heißt `payments.dunningNotice.sent` und zeigt auf die Mahnung (`payments.dunningNotice`), damit ihr Leserecht auch in Meldungen und Aufgaben gilt. Der Kern fragt jetzt auch bei
  Meldungen nach dem Leserecht eines Ereignisses (`NotificationRules.MayRead`).

Versionen: `MatBiz.Contracts` 0.46.0, `MatBiz.Domain` 0.21.0, `MatBiz.Rendering` 0.6.0.
