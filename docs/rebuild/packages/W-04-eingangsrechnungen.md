---
id: W-04
title: Eingangsrechnungen, E-Rechnung lesen
phase: W
lane: server
repo: MatBiz
size: L
depends: [W-03, V-08]
status: in-arbeit
---

# W-04 · Eingangsrechnungen, E-Rechnung lesen

## Ziel

Rechnungen von Lieferanten kommen als Datei oder von Hand ins Modul `purchasing`, E-Rechnungen (XRechnung, ZUGFeRD) werden gelesen
statt abgetippt. Jede Rechnung wird gegen Bestellung und Wareneingang geprüft, freigegeben und bezahlt. Mit der Freigabe ist sie
festgeschrieben und liefert die Vorsteuer für die Voranmeldung (S-01) und die Buchungen für DATEV (S-02).

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 4.3, 5.2, 5.3 und 9; `docs/rebuild/research/09-erp-markt-und-recht.md`, Abschnitt 2
  (E-Rechnung, GoBD, Pflichtangaben nach § 14 UStG); `docs/rebuild/research/06-matbill-und-rechnungscode.md`, Abschnitt 2.
- MatBill (Stand `origin/dev`): `src/MatBill/Services/EInvoice.cs`, Methoden `Read`, `FromXml`, `Guess`, `LooksLikeXml` und der Typ
  `ReceiptData`; Aufrufer `src/MatBill/Services/ExpenseService.cs`; Test `tests/MatBill.Tests/Integration/FinanceTests.cs`
  (`An_issued_invoice_is_a_zugferd_e_invoice_and_its_xml_reads_back`). Pakete dort: `ZUGFeRD-csharp` 18.0.1, `PdfPig` 0.1.*.
- InvoiceMesh (Stand `origin/main`): `src/InvoiceMesh/Api/InvoiceApi.cs` (`POST /api/v1/invoices`, `GET /api/v1/invoices/{id}/normalized`,
  `GET /api/v1/invoices/{id}/report`).
- Pakete V-03 (Steuerfälle), V-04 (Belegart, Festschreiben), V-08 (Ort des E-Rechnungs-Codes), W-03 (Bestellung, Wareneingang), K-15
  (Dateien), K-09 (Einstellungen, Geheimnisse).
- Mockups `docs/rebuild/mockups/01-heute.html` („2 E-Rechnungen im Eingang") und `06-steuer.html` (Karte „E-Rechnung", Zeile „Eingang").

## Umfang

**Sitzung 1: Leser und Erfassung.**

1. `EInvoiceReader` neben dem Schreiber aus V-08 im gemeinsamen Paket `MatBiz.Rendering`, Ordner `EInvoicing` (README,
   Entscheidung 2); das Paket bekommt dafür `PdfPig` als Abhängigkeit und bleibt sonst rein. Übernommen wird `EInvoice.Read`: XML direkt, XML als Anhang einer PDF (PdfPig,
   `TryGetEmbeddedFiles`), sonst der Text der ersten drei Seiten als Schätzung (`Guess`). Eine unlesbare Datei ist kein Fehler: Der
   Leser liefert `null`, der Mensch füllt die Felder.
2. Das Ergebnis wird gegenüber `ReceiptData` erweitert zu `ReadInvoiceDto` (in `MatBiz.Contracts/Purchasing`): Format und Profil,
   Verkäufer (Name, Anschrift, USt-IdNr., Steuernummer, IBAN), Rechnungsnummer, Rechnungsart (Rechnung oder Gutschrift), Rechnungs-,
   Leistungs- und Fälligkeitsdatum, Bestellbezug, Währung, Positionen (Artikelnummer des Verkäufers, Text, Menge, Einheit, Einzelpreis,
   Netto, Steuerkategorie, Satz), Steuer je Kategorie und Satz, Summen, Zahlungsbedingungen, `Exact` (aus XML) oder geschätzt. Prüfen:
   Namen der Eigenschaften von `InvoiceDescriptor` in ZUGFeRD-csharp 18.0.1 und ob `InvoiceDescriptor.Load` auch UBL liest.
3. Belegarten beim Belegkern anmelden: `purchasing.invoice` (Rechnung des Lieferanten) und `purchasing.creditNote` (Gutschrift des
   Lieferanten) als eigene Belegart, zugleich `CounterTypeId` der Rechnung; keine Unterscheidung über `Kind`. Zustände `Draft` →
   `Approved` → `PartiallyPaid` → `Paid`, dazu `Rejected` (aus `Draft`, mit Grund) und `Cancelled` (nach Freigabe, nur über
   Gegenbeleg). Nummernkreise `purchasing.invoice` (Muster `ER-{YYYY}-{NNNN}`) und `purchasing.creditNote` (`EG-{YYYY}-{NNNN}`); die
   eigene Nummer entsteht bei der Freigabe, die Nummer des Lieferanten steht daneben als `ExternalNumber`. Eine gelesene Gutschrift
   wird ein Entwurf der Belegart `purchasing.creditNote`.
4. Erfassen auf drei Wegen: von Hand; Datei hochladen (Seite und API), der Leser füllt den Entwurf; aus einer Bestellung („Rechnung
   erfassen" übernimmt erhaltene, noch nicht berechnete Mengen). Die Originaldatei wird unverändert mit Hash abgelegt (K-15) und nie
   ersetzt. Der Lieferant wird über USt-IdNr., dann IBAN, dann Namen vorgeschlagen (`IContactReader`); angelegt wird niemand von selbst.
5. Der Steuerfall je Position kommt aus der Steuer-Engine: Kategorie und Satz der E-Rechnung werden auf einen Steuerfall der
   Eingangsseite abgebildet (V-03: `input`, `input-reverse-charge` nach § 13b, `input-intra-eu`, `input-none`).

**Sitzung 2: Prüfen, abgleichen, freigeben.**

6. Prüfungen als Liste von Hinweisen am Entwurf (`InvoiceCheckDto` mit `code`): Dublette (gleicher Lieferant und gleiche
   `ExternalNumber`, oder gleicher Datei-Hash), fehlende Pflichtangaben nach § 14 Abs. 4 UStG (Liste aus research/09), Rechenprobe
   (Summe der Positionen, Steuer je Satz über die Steuer-Engine, Toleranz 0,02).
7. Abgleich: reine Regel `MatBiz.Domain/Purchasing/InvoiceMatchRules.cs`. Je Rechnungsposition, die einer Bestellposition zugeordnet
   ist: berechnete Menge (über alle Rechnungen) höchstens die erhaltene, Preis gegen den bestellten innerhalb der Toleranz. Ergebnis je
   Position `Ok`, `PriceDeviation`, `QuantityDeviation`, `NotReceived` oder `NoOrder`. Die Zuordnung schlägt der Dienst vor
   (Bestellbezug der Rechnung, Artikelnummer des Lieferanten aus der Kondition, Menge) und der Mensch korrigiert sie.
8. Freigeben (`ApproveAsync`): nur ohne offene Abweichung oder mit Begründung; schreibt fest, vergibt die Nummer und veröffentlicht
   `purchasing.invoice.approved`. Mit `purchasing.invoice.fourEyes` darf nicht freigeben, wer erfasst hat. Ablehnen behält Daten und
   Datei. Stornieren erzeugt den Gegenbeleg über den Belegkern.

**Sitzung 3: Zahlen, Anbindung, API, Ende zu Ende.**

9. Zahlen: `PayAsync` bucht eine Zahlung (Datum, Betrag, Art, Skonto, Verwendungszweck), auch in Teilen; die Seite „Offene Posten"
   zeigt, was wann fällig ist. `IPayablesReader` in `MatBiz.Contracts` gibt Zahlungen eines Zeitraums für S-02 heraus.
9a. Lese-Vertrag `IPurchaseInvoiceReader` in `MatBiz.Contracts/Purchasing` (leere Umsetzung im Kern, wenn das Modul aus ist):
   `ApprovedAsync(from, to)` → freigegebene Eingangsrechnungen und Gutschriften des Zeitraums (Gutschriften mit negativem Vorzeichen)
   mit Nummer, `ExternalNumber`, Lieferant, Rechnungs- und Leistungsdatum, Netto, Steuer, Brutto und den Steuerzeilen je Steuerfall
   und Satz (`TaxLine` aus V-03, mit `SelfAssessedTax`), dazu dieselben Beträge je Aufwandsart (`CostCategory`) und `OriginalFileId`.
   S-01 (Vorsteuer) und S-02 (DATEV) lesen darüber.
10. Optional InvoiceMesh: Schnittstelle `IInvoiceRecognizer` mit zwei Umsetzungen, der eingebauten und einer für InvoiceMesh (Adresse
    und Schlüssel `im_…` als Einstellungen, von Hand eintragbar). Ist sie eingetragen, gehen PDF ohne XML dorthin und der Prüfbericht
    hängt am Entwurf. Ohne Eintrag fehlt nichts in der Oberfläche. Prüfen: Form der Antwort von `/normalized`.
11. Seiten, API, Einträge in „Zu erledigen" („E-Rechnungen im Eingang", „Rechnung fällig"; `ITodoSource` aus K-17), Texte in
    `Resources/Texts/purchasing.de.json` und `.en.json`.

### Daten

Schema `purchasing`; die Rechnung selbst liegt im Belegkern. Zusatzfelder der Belegart: `ExternalNumber`, `ReceivedDate`, `SupplyDate`,
`DueDate`, `SourceFormat`, `OriginalFileId`, `OriginalHash`, je Position `CostCategory` (Werteliste „Aufwandsart", K-10).

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `InvoiceLineMatch` | `InvoiceId`, `InvoiceLineId`, `OrderId`, `OrderLineId`, `Quantity`, `Result`, `OverrideReason` | Summe je `OrderLineId` ist „berechnet" |
| `InvoicePayment` | `InvoiceId`, `PaymentDate`, `Amount`, `CashDiscount`, `Method`, `Reference` | nie geändert; Korrektur durch Gegenzeile |
| `InvoiceCheck` | `InvoiceId`, `Code`, `Severity`, `Detail` | wird bei jeder Änderung des Entwurfs neu geschrieben |

Eindeutig je Firma: (`SupplierId`, `ExternalNumber`) über alle nicht abgelehnten Eingangsrechnungen (prüfen: als Regel im Dienst mit
Test, wenn der Belegkern keinen eigenen Index je Belegart erlaubt).

### Dienste (Business)

- `IncomingInvoiceService`: `ListAsync(query)`, `GetAsync(id)`, `CreateAsync(input)`, `ImportAsync(fileName, content)`,
  `CreateFromOrderAsync(orderId)`, `UpdateAsync(id, input, revision)`, `DeleteDraftAsync(id)`, `ChecksAsync(id)`, `OriginalAsync(id)`,
  `ApproveAsync(id, reason?)`, `RejectAsync(id, reason)`, `CancelAsync(id, reason)`.
- `InvoiceMatchService`: `ProposeAsync(id)`, `GetAsync(id)`, `SetAsync(id, matches)`.
- `PayablesService`: `OpenAsync(query)`, `PaymentsAsync(invoiceId)`, `PayAsync(invoiceId, PaymentInput)`.
- `IPayablesReader` (für andere Module): `PaymentsAsync(from, to)`.
- `IPurchaseInvoiceReader` (für S-01, S-02): `Available`, `ApprovedAsync(from, to)` → `ApprovedPurchaseInvoiceDto` mit `TaxLines`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/purchasing/Invoices`, `/purchasing/Invoices/Details`, `/purchasing/Invoices/Edit`, `/purchasing/Invoices/Import`, `/purchasing/Payables` |
| API | unter `/api/apps/v1/purchasing`: `GET/POST invoices`, `POST invoices/import`, `POST orders/{id}/invoices`, `GET/PUT/DELETE invoices/{id}`, `GET invoices/{id}/original`, `GET/PUT invoices/{id}/match`, `POST invoices/{id}/actions/{action}` (`approve`, `reject`; erlaubte Aktionen in `DocumentDto.Actions`), `POST invoices/{id}/counter` (Gegenbeleg `purchasing.creditNote`), `GET/POST credit-notes`, `GET/PUT/DELETE credit-notes/{id}`, `POST credit-notes/{id}/actions/{action}`, `GET/POST invoices/{id}/payments`, `GET payables` |
| Rechte | `purchasing.invoices.read`, `purchasing.invoices.write`, `purchasing.invoices.approve`, `purchasing.invoices.pay` |
| Ereignisse | veröffentlicht `purchasing.invoice.received`, `purchasing.invoice.approved`, `purchasing.invoice.rejected`, `purchasing.invoice.cancelled`, `purchasing.invoice.paid` |
| Einstellungen | `purchasing.invoice.priceTolerancePercent` (1), `purchasing.invoice.quantityTolerance` (0), `purchasing.invoice.fourEyes` (aus), `purchasing.invoicemesh.url`, `purchasing.invoicemesh.key` (Geheimnis) |
| Erweiterungspunkte | `IPayablesReader`, `IPurchaseInvoiceReader`, `IInvoiceRecognizer`, Reiter „Rechnungen" an Bestellung und Lieferant (`IRecordTabs`) |

## Nicht im Umfang

- Kennzahlen der Voranmeldung aus der Vorsteuer: S-01. Buchungen und Belegbilder für DATEV: S-02. Festschreibung von Zeiträumen: S-03.
- Kontoauszüge lesen und Zahlungen zuordnen: E-06. Überweisungsdatei (SEPA) erzeugen: nicht geplant, bei Bedarf `status: vorschlag`.
- Ordner am Desktop, der Eingangsrechnungen annimmt: D-08. Ablage in MatPaper: C-07. Vorschläge durch MatAi: C-06.
- Prüfung gegen die Schematron-Regeln von EN 16931 im eigenen Code: nur über InvoiceMesh, wenn verbunden.

## Fertig, wenn

- [ ] Übernommen aus MatBill: `An_issued_invoice_reads_back`, hier mit dem Schreiber aus V-08 in beiden Profilen (ZUGFeRD-PDF und
      XRechnung-XML); gelesen werden Nummer, Daten, Verkäufer, alle Positionen und die Steuer je Satz.
- [ ] Test `A_pdf_without_xml_is_a_guess_and_a_broken_file_is_no_error` (`Exact` ist falsch, der Entwurf entsteht trotzdem).
- [ ] Test `The_original_file_is_kept_unchanged` (Hash vor dem Hochladen gleich Hash nach `GET …/original`).
- [ ] Test `The_same_invoice_twice_is_a_duplicate` (gleiche `ExternalNumber` und gleicher Datei-Hash).
- [ ] Reine Tests für `InvoiceMatchRules`: Preisabweichung innerhalb und außerhalb der Toleranz, mehr berechnet als erhalten, ohne Bestellung.
- [ ] Test `Approving_fixes_the_invoice_and_gives_it_a_number`, `A_deviation_needs_a_reason`, `Four_eyes_refuses_the_same_person`.
- [ ] Test `Part_payments_add_up_to_paid` und `Payables_reader_returns_the_payments_of_a_period`.
- [ ] Test `The_purchase_invoice_reader_returns_approved_invoices_and_credit_notes_with_tax_lines` (Gutschrift negativ, § 13b mit
      `SelfAssessedTax`); `A_supplier_credit_note_is_its_own_document_type`.
- [ ] Test `Without_InvoiceMesh_nothing_is_missing` und, gegen einen nachgebauten Server im Test, `With_InvoiceMesh_the_report_is_attached`.
- [ ] Ende zu Ende: XRechnung hochladen, Lieferant und Bestellung werden vorgeschlagen, Abgleich ist grün, freigeben, zahlen; die
      Belegkette zeigt Bestellung, Wareneingang, Eingangsrechnung.
- [ ] Vertragstest für die neuen Endpunkte; Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Recht (research/09): Empfangen können muss jeder Betrieb seit 01.01.2025. Nach der GoBD-Änderung vom 14.07.2025 ist bei einer
  E-Rechnung das strukturierte XML der aufzubewahrende Datensatz. Die Pflichtangaben nach § 14 Abs. 4 UStG sind im Bericht nicht gegen
  eine Quelle geprüft; die Prüfung ist deshalb ein Hinweis, keine Sperre.
- Die Schätzung aus PDF-Text (`Guess`) kennt nur deutsche Muster und die Sätze 19 und 7 Prozent. Sie bleibt ein Vorschlag.
- Beispieldateien für Tests entstehen mit dem eigenen Schreiber und von Hand; fremde Testdateien nur nach Prüfung ihrer Lizenz.
- Skonto mindert die Vorsteuer. Prüfen: V-10 löst dasselbe für Ausgangsrechnungen; dieselbe Regel der Steuer-Engine verwenden.
- Bietet V-10 einen allgemeinen Zahlungsdienst auch für ausgehende Zahlungen, wird er statt `InvoicePayment` genutzt (prüfen).
