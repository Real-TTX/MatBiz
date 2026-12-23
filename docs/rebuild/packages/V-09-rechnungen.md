---
id: V-09
title: Modul Rechnungen
phase: V
lane: server
repo: MatBiz
size: L
depends: [V-06, V-08]
status: fertig
---

# V-09 · Modul Rechnungen

## Ziel

Das Modul `invoicing` macht aus dem Belegkern Rechnungen: Entwurf, Ausstellen mit lückenloser Nummer, PDF und E-Rechnung, Storno und
Gutschrift als Gegenbeleg, Rechnung aus einem Auftrag, auch in Teilen. Die Liste zeigt die gewählte Rechnung daneben als Papier mit
Status, Betrag und Belegkette. Alles, was die Seiten können, kann die API; Ereignisse tragen die Beträge je Steuerfall und Satz.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4, 5.2, 5.3, 5.5 und 6; in `docs/rebuild/research/` die Berichte
  `01-matbiz-generation-2.md` (Abschnitte 6 und 8) und `06-matbill-und-rechnungscode.md` (Abschnitt 2).
- Mockup `docs/rebuild/mockups/03-rechnungen.html`: Ansichten, Liste, Vorschau mit Knöpfen, Papier, Status, Betrag, Belegkette.
- Pakete und ihr Code auf `next`: V-04 (Belegart anmelden, Ausstellen, Gegenbeleg, Belegkette), V-05 (Editor-Bausteine), V-06 (Modul
  `sales` als Muster für ein Belegmodul, Auftrag), V-07 (`IDocumentOutput`), V-08 (`EInvoiceFormat`, `SupportsEInvoice`), K-08, K-12, K-13.
- Generation 2 (Branch `gen2`), Ordner `src/Modules/MatBiz.Modules.Invoicing`: `Services/InvoicingService.cs` mit den Regeln in
  `UpdateAsync`, `DeleteDraftAsync`, `IssueAsync` (ohne Positionen kein Ausstellen), `Fix` (Leistungsdatum und Fälligkeit aus dem
  Rechnungsdatum), `CancelAsync` (Gegenbeleg mit negativen Mengen, sofort ausgestellt), `CreateFromOrderAsync`, `IsOverdue` und
  `InvoiceEventPayload` mit `VatAmount`; `InvoicingModule.cs` (Rechte, Ereignisse); `Services/InvoicingCatalog.cs` (`InvoicingTile`,
  `InvoicingSearch`, `InvoicingExport`); `Api/InvoicingApi.cs` (sieben Endpunkte). Tests: `tests/MatBiz.Tests/Integration/InvoicingTests.cs`.
- MatBill, Stand `origin/dev`: `tests/MatBill.Tests/Integration/FinanceTests.cs`, Test
  `Cancelling_writes_a_cancellation_invoice_with_its_own_number_and_negative_amounts`.

## Umfang

**Sitzung 1: Modul, Entwurf, Ausstellen.**

1. Projekt `src/Modules/MatBiz.Invoicing` mit `InvoicingModule : IBizModule`: Id `invoicing`, `Tier.Core`, Bereich „Verkauf", `Requires`
   `contacts`, `Uses` `items`, `sales`, `payments`. Bereich und API in `MatBiz.Web`, Texte in `Resources/Texts/invoicing.de.json`, `.en.json`.
2. Belegarten beim Belegkern anmelden (`AddDocumentType`): `invoicing.invoice` (Segment `invoices`, `SupportsEInvoice`, Fakten für das
   PDF: Rechnungsnummer, Rechnungsdatum, Leistungsdatum, Kundennummer, Auftrag; Vorgänger `sales.order`) und `invoicing.creditNote`
   (Segment `credit-notes`) als ihr `CounterTypeId`. Zustände: `Draft` → `Issued` → `PartiallyPaid` → `Paid`, dazu `Cancelled`.
   Nummernkreise (K-08): `RE-{YYYY}-{NNNN}` und `GS-{YYYY}-{NNNN}`. Liste und API zeigen beide zusammen, mit `kind`.
3. `InvoiceService`: Entwurf anlegen (Kontakt über `IContactReader`), ändern mit `revision`, löschen nur als Entwurf. Vorgaben am
   neuen Entwurf: Zahlungsziel aus der Einstellung, Steuerfall aus Kontakt und Firma (Steuer-Engine), `EInvoiceFormat` aus
   `doc.einvoice.defaultFormat` für Geschäftskunden, `XRechnung` bei Leitweg-ID, `None` für Privatkunden (Felder `IsBusiness`,
   `BuyerReference` und `InvoiceEmail` der Momentaufnahme aus V-01).
4. Ausstellen (`IssueAsync`): nur mit mindestens einer Position; Leistungsdatum und Fälligkeit werden gefüllt, wenn sie fehlen; der
   Belegkern vergibt die Nummer, schreibt fest und legt PDF und XML ab; in derselben Transaktion geht `invoicing.invoice.issued` in die
   Outbox. Danach lehnt jeder ändernde Aufruf mit `BusinessException` (`document_issued`) ab.
5. Seiten Liste, Details (nur lesen), Bearbeiten (Bausteine aus V-05) und die Endpunkte lesen, anlegen, ändern, löschen und
   `POST {appId}/actions/{action}` (Aktion `issue`; erlaubte Aktionen in `DocumentDto.Actions`).

**Sitzung 2: Gegenbelege, Rechnung aus Auftrag, Zahlungsstand.**

6. Stornieren (`CancelAsync(id, reason)`): Gegenbeleg über den Belegkern mit allen Positionen negativ, sofort ausgestellt, eigene
   Nummer, Bezug auf die Rechnung; die Rechnung wird `Cancelled`. Ereignisse `invoicing.creditNote.issued` und `invoicing.invoice.cancelled`.
7. Gutschrift über einen Teil (`CreateCreditNoteAsync(id, lines)`): Entwurf mit gewählten Positionen und Mengen; je Position höchstens
   die berechnete Menge abzüglich schon gutgeschriebener. Die Rechnung bleibt in ihrem Zustand; die Kette zeigt die Gutschrift. Eine
   ausgestellte Gutschrift ist endgültig (V-04): `cancel` gibt es nur an der Rechnung, einen Irrtum berichtigt eine neue Rechnung.
8. Rechnung aus Auftrag (`CreateFromOrderAsync(orderId, lines?)`): liest den Auftrag über den Belegkern, nicht über das Modul `sales`.
   Ohne `lines` kommt alles, was noch nicht berechnet ist; mit `lines` ein Teil. Je Auftragsposition gilt: berechnet (über alle nicht
   stornierten Rechnungen) höchstens bestellt. Die Kette verbindet Position mit Position. Ist `sales` aus, fehlt die Funktion.
9. Zahlungsstand an der Rechnung: Tabelle `invoicing.InvoiceBalance` und `InvoiceService.ApplyBalanceAsync(invoiceId, BalanceInput)`
   setzen bezahlten und offenen Betrag, Mahnstufe und den Zustand `PartiallyPaid` oder `Paid`; bei `Paid` entsteht
   `invoicing.invoice.paid`. Gerufen wird die Methode von einem Handler in `invoicing` auf `payments.item.changed`; diesen Handler
   ergänzt V-10. Dazu `IInvoiceReader` in `MatBiz.Contracts/Invoicing` (unten).

**Sitzung 3: Liste mit Vorschau, Beiträge, Ende zu Ende.**

10. Liste wie im Mockup: feste Ansichten „Alle, Offen, Überfällig, Entwürfe, Bezahlt" mit Anzahl (`SummaryAsync`), Filter als Dialog
    (K-12), Kopfzeile „13 offen über … · davon 3 überfällig über …". Vorschau rechts mit Seitenbildern aus `PreviewAsync`, Status,
    Profil der E-Rechnung, Betrag, Belegkette, Festschreibung. Mit `mat-split` (U-03), wenn es da ist; sonst die Detailseite.
11. Knöpfe der Vorschau: „PDF" und „E-Rechnung" laden die abgelegten Dateien; „Gutschrift" und „Stornieren" rufen Schritt 6 und 7.
    „Senden" und „Zahlung erfassen" sind Aktionen anderer Pakete und erscheinen über `IRecordActions` (V-11, V-10).
12. Beiträge: Kachel „Offene Rechnungen" (`ITile`), Suche nach Nummer und Kunde, Datensatz-Verweis `invoicing.invoice`, Aktion
    „Rechnung erstellen" am Auftrag und Reiter „Rechnungen" am Kontakt (`IRecordActions`, `IRecordTabs`), eigene Felder (K-10); dazu
    CSV-Export der Liste (K-21) und Einträge in „Zu erledigen" für überfällige Rechnungen (K-17), siehe Hinweise. Demodaten
    „Klangwerk" (Rahmen aus F-06): zwölf Rechnungen in allen Zuständen, eine Gutschrift, eine Teilrechnung.

### Daten

Die Rechnung liegt im Belegkern. Zusatzfelder der Belegart: `ServiceDate`, `ServiceTo`, `DueDate`, `PaymentTermDays`, `OrderNumber`.

| Tabelle (Schema `invoicing`) | Wichtige Spalten | Regel |
|---|---|---|
| `InvoiceBalance` | `InvoiceAppId` (eindeutig), `GrossTotal`, `PaidAmount`, `OpenAmount`, `PaidDate`, `DunningLevel`, `Sequence` | ein älterer Stand (`Sequence`) überschreibt keinen neueren |
| `CreditedLine` | `InvoiceAppId`, `InvoiceLineId`, `CreditNoteAppId`, `Quantity` | Summe je Position höchstens die berechnete Menge |

### Dienste (Business)

- `InvoiceService`: `ListAsync(ListRequest)`, `SummaryAsync()`, `GetAsync(id)`, `CreateAsync(InvoiceInput)`, `CreateFromOrderAsync(orderId,
  lines?)`, `UpdateAsync(id, InvoiceInput, revision)`, `DeleteDraftAsync(id)`, `IssueAsync(id)`, `CancelAsync(id, reason)`,
  `CreateCreditNoteAsync(id, lines)`, `ApplyBalanceAsync(id, BalanceInput)`.
- `IInvoiceReader`: `GetAsync(id)`, `IssuedAsync(from, to, InvoiceDateKind)` → `IssuedInvoiceDto` mit `TaxAmountDto` je Steuerfall und
  Satz (Netto, Steuer), `OpenAsync(asOf)`.
- Weitere DTOs in `MatBiz.Contracts/Invoicing`: `InvoiceDto`, `InvoiceSummaryDto`, `InvoiceInput`, `CreditLineInput`, `InvoiceEvent`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/invoicing/Invoices`, `/invoicing/Invoices/Details`, `/invoicing/Invoices/Edit` |
| API | unter `/api/apps/v1/invoicing`: `GET/POST invoices`, `GET invoices/summary`, `POST invoices/from` (aus Auftrag), `GET/PUT/DELETE invoices/{id}`, `POST invoices/{id}/actions/{action}` (`issue`, `cancel`; erlaubte Aktionen in `DocumentDto.Actions`), `POST invoices/{id}/counter` (Gutschrift über einen Teil), `GET invoices/{id}/chain`; PDF, XML und Vorschau über die Endpunkte aus V-07 und V-08 (`invoices/{id}/pdf`, `…/xml`, `…/preview`) |
| Rechte | `invoicing.read`, `invoicing.write`, `invoicing.issue` (ausstellen, stornieren, gutschreiben), `invoicing.export` |
| Ereignisse | veröffentlicht `invoicing.invoice.issued`, `invoicing.invoice.cancelled`, `invoicing.invoice.paid`, `invoicing.creditNote.issued`; Nutzlast `InvoiceEvent`: Nummer, Art, Kontakt, Rechnungs-, Leistungs- und Fälligkeitsdatum, Skonto (Satz und Frist), Währung, Netto, Steuer, Brutto, Auftrag, stornierte Rechnung, `Taxes` je Steuerfall und Satz, `Lines` (Artikel, Menge, Netto) |
| Einstellungen | `invoicing.paymentTermDays` (14), `invoicing.introduction`, `invoicing.terms` |
| Erweiterungspunkte | `IInvoiceReader`; Aktionen und Reiter an Auftrag und Kontakt; nimmt Aktionen an der Rechnung entgegen (`IRecordActions`) |

## Nicht im Umfang

- Zahlungen erfassen, offene Posten, Mahnstufen und der Handler, der `ApplyBalanceAsync` ruft: V-10. Senden und Freigabelink: V-11.
- Belegkern, Editor, PDF, XML selbst: V-04, V-05, V-07, V-08. Lieferschein in der Kette: W-02. Eingangsrechnungen: W-04.
- Abschlags- und Schlussrechnung mit Einbehalt: E-07. Wiederkehrende Rechnungen: E-04. § 25a: E-01. Rechnungen im Client: D-06.
- Kennzahlen der Voranmeldung, DATEV, Festschreibung von Zeiträumen: S-01, S-02, S-03. Durchlauf über die ganze Kette: V-12.

## Fertig, wenn

- [x] Beide Tests aus `InvoicingTests` (Generation 2) sind übernommen und laufen gegen die neue API; der Zahlungsteil geht zu V-10.
- [x] Tests `An_order_is_invoiced_in_parts_and_never_more_than_ordered`, `A_cancelled_invoice_frees_its_order_lines_again`,
      `A_partial_credit_note_never_exceeds_what_was_invoiced`, `An_empty_draft_is_not_issued`.
- [x] Test `Issuing_publishes_the_amounts_per_tax_case_and_rate` (zwei Sätze, Summe der `Taxes` gleich Netto und Steuer des Belegs).
- [x] Tests `The_draft_takes_the_e_invoice_format_from_the_contact`, `An_issued_invoice_has_pdf_and_xml` (über `IDocumentOutput`),
      `An_older_balance_does_not_overwrite_a_newer_one`, `A_paid_balance_publishes_paid_once`.
- [x] API-Tests: `PUT` mit alter `revision` antwortet `409` mit dem aktuellen Stand; `POST` mit gleichem `Idempotency-Key` legt einmal
      an; Modul aus ergibt 404 `module_off`; ohne `invoicing.issue` 403; `GET changes` nennt die Rechnung; Vertragstest aktualisiert.
- [x] `IInvoiceReader.IssuedAsync` liefert Rechnungen und Gutschriften eines Zeitraums mit Vorzeichen; mit ausgeschaltetem Modul leer.
- [x] Ende zu Ende (Playwright, Rahmen aus F-06): Entwurf mit zwei Positionen, ausstellen, Vorschau zeigt Nummer und „gültig",
      PDF und XML laden, stornieren; die Liste ist bei 390 px bedienbar.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Die Wege kommen aus V-04: `IDocumentTypeHandler.OnTransitionAsync` mit `context.Publish` und `context.Transaction` (Ereignis und
  eigene Tabellen in der Transaktion des Kerns), `CreateCounterAsync`, `CreateSuccessorAsync`, `OpenQuantitiesAsync`. Die API hat
  keine eigenen Pfade wie `/issue` oder `/cancel`: Ausstellen und Stornieren sind Aktionen über `actions/{action}`, Gutschrift und
  Rechnung aus Auftrag laufen über `counter` und `from` aus V-04.
- Der Zustand nach dem Ausstellen gehört nicht zum festgeschriebenen Inhalt und nicht zum Hash. „Überfällig" wird nicht gespeichert:
  Fälligkeit vor heute bei offenem Betrag. „Versendet" und „1. Mahnung" aus dem Mockup kommen mit V-11 und V-10.
- K-17 und K-21 sind mit M1 fertig; die Beiträge aus Schritt 12 gehören fest zum Paket.
- Im Umsatzsteuerrecht heißt „Gutschrift" die Abrechnung durch den Leistungsempfänger (research/09, nur Wissen des Berichts). Der
  Gegenbeleg heißt deshalb auf dem Papier „Rechnungskorrektur", in der Oberfläche „Gutschrift" (Entscheidung des Inhabers; Plan: ja).
- Pflichtangaben nach § 14 Abs. 4 UStG stehen in research/09 nur aus dem Wissen des Berichts. Fehlen Steuernummer und USt-IdNr. der
  Firma, warnt die Seite; gesperrt wird nur, was V-08 für die E-Rechnung verlangt. Fremde Währungen sind nicht geplant.

## Umsetzung (23.12.2026)

- **Modul** `src/Modules/MatBiz.Invoicing`, Rechte `invoicing.read|write|issue|export`, Menü „Rechnungen" (Ordnung 16). Rechnung und Gutschrift sind
  Belegarten des Kerns; das Modul speichert nur, was offen ist (`invoicing.InvoiceBalance`).
- **Abweichung `CreditedLine`:** nicht gebaut. Was von einer Position gutgeschrieben ist, weiß die Mengenrechnung des Kerns
  (`OpenQuantitiesAsync(rechnung, invoicing.creditNote)`), auch für Entwürfe und unter seiner Sperre. Eine zweite Buchführung könnte nur abweichen.
- **Abweichung Dienste:** `InvoiceService` hat `ListAsync`, `SummaryAsync`, `BalanceAsync`, `ApplyBalanceAsync`. Anlegen, Ändern, Ausstellen, Stornieren,
  Gutschreiben und die Rechnung aus dem Auftrag ruft jeder direkt an `IDocuments`; eine Hülle darum hätte nichts getan.
- **Abweichung Namen:** Zustände und Aktionen klein (`draft`, `issued`, `partiallyPaid`, `paid`, `cancelled`; `issue`, `cancel`) wie im ganzen Kern.
- **Abweichung Einstellungen:** `invoicing.paymentTermDays` gibt es nicht. Das Zahlungsziel kommt vom Kontakt, sonst aus den Zahlungsbedingungen der
  Firma, wie bei Angebot und Auftrag. Dazu gekommen ist `invoicing.priceMode` (netto oder brutto für neue Rechnungen).
- **Abweichung eigene Felder (K-10):** Kein Beleg hat sie bisher; das gehört in den Belegkern und gilt dann für alle Arten. Offen.
- **Abweichung „Rechnung erstellen":** Am Auftrag heißt der Knopf wie bei jeder Belegart „Als Rechnung übernehmen" (Kern, `Predecessors`).
- **Papier der Rechnung:** nennt „Fällig am" bei den Angaben (im Mockup nur im Text). Am Fakt `DueDate` hängen im Kern der Satz „Bitte überweisen Sie …"
  und der Schweizer Zahlteil. Eine Gutschrift bittet nicht um Geld.
- **Ansicht eines Belegs mit Papier** (`ShowsPaper`; bisher nur Rechnung und Gutschrift): Die erste Seite steht unter dem Kopf, darunter die Positionen.
- **Vorschau der Liste:** die Detailseite. In `Areas/invoicing/Pages/Invoices/Index.cshtml` steht, wo `mat-split` (U-03) hinkommt.

### Was offen ist

- **Offen = Zahlbetrag + Gutgeschrieben (nie positiv) − Bezahlt − Ausgeglichen.** Alles in `Payable`, also mit der Schweizer Rundung. Unter null heißt
  überzahlt; das steht so an der Rechnung und wird nicht auf null gesetzt.
- **Gutschriften** trägt das Modul selbst ein, in der Transaktion, die sie ausstellt (`InvoicingHandler`). **Zahlungen** kommen nur über
  `InvoiceService.ApplyBalanceAsync`; keine Seite und keine API führt dorthin.
- **Zustand:** nichts mehr offen `paid`, etwas bezahlt oder ausgeglichen `partiallyPaid`, sonst `issued`. Er folgt dem Betrag, auch zurück (Rücklastschrift).
  `invoicing.invoice.paid` kommt bei jedem Wechsel nach `paid`, sonst nie. Eine Rechnung über 0,00 ist mit dem Ausstellen bezahlt.
- **Stornierte Rechnung:** gutgeschrieben ist der ganze Zahlbetrag, offen also nur noch, was bezahlt war und zurück muss.
- **`Sequence`:** Ein Stand mit kleinerer oder gleicher Zahl wird übergangen. Gespeichert beginnt sie bei 0, die erste Zahlung braucht also mindestens 1.

### Belegkern, für alle Belegarten

- `DocumentEffect.Counter` (Domain 0.19.0): Ein Übergang nimmt den Beleg mit einem Gegenbeleg über alles Offene zurück, beide in einer Transaktion.
  Nach Teilgutschriften nur noch den Rest. Liegt noch ein Entwurf einer Gutschrift, sagt der Kern `counter_drafts`.
- `IDocuments.FollowAsync` (der Zustand folgt einem Betrag, keine Aktion einer Person), `IssuedAsync`, `OriginsAsync`; am Übergang `MoveTo`, `Touch`, `Counter`.
- `DocumentQuery.AlsoTypes`, `States`, `Kind`, `DueBefore`, Sortierung `due`; `DocumentListItem` ist erweiterbar (Contracts 0.43.0).
- `EInvoiceByContact` (Leitweg-ID: XRechnung, Firma: Vorgabe der Firma, Privat: keine) und `SupplyDateAtIssue` an `DocumentTypeDefinition`.
- `DocumentMath.SpreadNet`: das Netto je Position nach dem Rabatt des Belegs, auf den Cent; steht so in `InvoiceEvent.Lines`.
- **Hinweise zum Rabatt als Betrag** (`DocumentService.Discount.cs`): `discount_exceeds_source` und `discount_left`, nie eine Sperre. Gezählt werden die
  ausgestellten Rechnungen des Auftrags ohne das, was Gutschriften zurücknahmen, und die Rechnung selbst; je Rechnung ein Cent Spielraum. Wer den Auftrag
  nicht lesen darf, sieht weder Beträge noch Hinweis.
- Gegenbeleg im Editor: Kopf und Positionen zeigen nur, was sich ändern lässt (Text und Menge); „2" und „-2" nehmen beide zwei Stück zurück.

### Grenze der Rechnung in Teilen

Netto und Rabatt der Teile ergeben immer den Auftrag. Die Steuer rundet jede Rechnung für sich, wie es sein muss; bei krummen Beträgen kann die Summe
der Teile deshalb je Satz um einzelne Cent von der des Auftrags abweichen. Die Tests nehmen Zahlen, bei denen alles auf den Cent aufgeht.

### Nach der Prüfung geändert (23.12.2026)

- **Gutschrift nur über einen Abzug** (`credit_note_positive`): Alle Gutschriften zusammen dürfen eine Rechnung nie erhöhen. Der Abzug geht erst nach der
  Ware zurück, oder mit ihr; das ganze Storno geht immer. Der Entwurf bleibt, keine Nummer geht verloren.
- **Gegenbeleg über null** (nach der Ware ist nur noch ein Abzug übrig): Die XML nennt als Zahlungsbedingung „Wird mit {Nummer der Rechnung} verrechnet".
  `EInvoiceRules` verlangt allgemein einen Tag oder Bedingungen, sobald etwas zu zahlen ist (`einvoice_payment_terms_missing`, Rendering 0.5.0). Auf dem
  Papier steht der Satz nicht.
- **Storno, das im Entwurf gekürzt wurde,** wird beim Ausstellen zur Korrektur: Titel, Ereignis und Liste folgen. Ein Beleg mit genannten Positionen bleibt eine
  Korrektur, auch über alles; das Storno per Knopf bleibt ein Storno, auch über den Rest.
- **Name des Kunden:** Fehlt er in der Rechnungsanschrift, nimmt das Papier Name, Zusatz und Land des Kontakts, wie die XML. Hat keiner von beiden einen Namen,
  sperrt `contact_missing`, für alle Belegarten; ein Gegenbeleg geht trotzdem durch.
- **Sperre** `invoice_without_quantity`: keine Position hat eine Menge (auch bei Gutschriften). 0,00 mit einer Menge bleibt erlaubt.
- **Hinweis** `seller_address_missing`: Der Firma fehlen Straße, PLZ oder Ort. Bei einer E-Rechnung sperrt schon V-08.
- **Gutschrift über die API:** Fehlt `supplyDate`, bleiben beide Tage der Leistung zusammen, wie sie waren. Eine Menge mit falschem Vorzeichen heißt
  `counter_quantity_sign` statt „größer als offen".
- **Menge einer Gutschrift auf der Seite:** Das Vorzeichen kommt immer von der Position der Rechnung, auch wenn vorher 0 oder ein Plus gespeichert war.
- **Grund eines Übergangs:** höchstens 1000 Zeichen (`too_long` am Feld `reason`), für alle Belegarten; vorher ein Fehler 500.
- **„Gutschrift" an der Rechnung** öffnet den Entwurf, der schon alles Offene hat, bei mehreren den neuesten. „Rechnungen" über einer Gutschrift führt zur Liste
  mit allen.

### Für die nächsten Pakete

- **V-10:** Handler auf `payments.item.changed` → `ApplyBalanceAsync(rechnung, new BalanceInput(Paid, Sequence, PaidDate, DunningLevel, Settled))`. `Paid` ist Geld,
  `Settled` Skonto, Ausbuchung und Aufrechnung mit **anderen** Belegen. Die Gutschrift derselben Rechnung zählt schon hier: nicht noch einmal melden. Offene
  Posten beim Einschalten: `IInvoiceReader.OpenAsync`. Die Demodaten setzen Zahlungsstände direkt (`Sequence` 1); echte Zahlungen ersetzen sie.
- **V-11:** Aktionen an `invoicing.invoice` und `invoicing.creditNote` erscheinen über `RecordActions` in der Ansicht. PDF und XML über `IDocumentOutput`.
- **D-06:** Liste `GET invoicing/invoices`, sonst die Wege jeder Belegart; `balance` je Rechnung. Eine Zahlung erhöht die Revision der Rechnung und
  erscheint in `GET changes` als `kernel.document`.
- **S-01, S-02, C-07, E-11, W-05:** `IInvoiceReader.IssuedAsync` nennt auch später stornierte Rechnungen; ihr Gegenbeleg steht mit Minus daneben. Der Leser
  prüft kein Recht, das tut, wer ihn ruft.
- **Kontakte:** Heißt eine Rechnungsanschrift nur „Buchhaltung", fehlt auf der Rechnung der Name des Kunden: Der Kern druckt den Namen der Anschrift, wenn
  sie einen hat. In den Demodaten steht „Buchhaltung" jetzt als Zusatz. Ein Hinweis beim Erfassen der Anschrift fehlt. Offen.
- **B-02, B-03, B-04** nennen `invoicing.paymentTermDays`: Es sind die Zahlungsbedingungen der Firma.
