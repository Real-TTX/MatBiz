---
id: W-04
title: Eingangsrechnungen, E-Rechnung lesen
phase: W
lane: server
repo: MatBiz
size: L
depends: [W-03, V-08]
status: fertig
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
| Ereignisse | veröffentlicht `purchasing.invoice.received`, `purchasing.invoice.approved`, `purchasing.invoice.rejected`, `purchasing.invoice.cancelled`, `purchasing.invoice.paid`, `purchasing.payment.reversed` (seit E-06) |
| Einstellungen | `purchasing.invoice.priceTolerancePercent` (1), `purchasing.invoice.quantityTolerance` (0), `purchasing.invoice.fourEyes` (aus), `purchasing.invoicemesh.url`, `purchasing.invoicemesh.key` (Geheimnis) |
| Erweiterungspunkte | `IPayablesReader`, `IPurchaseInvoiceReader`, `IInvoiceRecognizer`, Reiter „Rechnungen" an Bestellung und Lieferant (`IRecordTabs`) |

## Nicht im Umfang

- Kennzahlen der Voranmeldung aus der Vorsteuer: S-01. Buchungen und Belegbilder für DATEV: S-02. Festschreibung von Zeiträumen: S-03.
- Kontoauszüge lesen und Zahlungen zuordnen: E-06. Überweisungsdatei (SEPA) erzeugen: nicht geplant, bei Bedarf `status: vorschlag`.
- Ordner am Desktop, der Eingangsrechnungen annimmt: D-08. Ablage in MatPaper: C-07. Vorschläge durch MatAi: C-06.
- Prüfung gegen die Schematron-Regeln von EN 16931 im eigenen Code: nur über InvoiceMesh, wenn verbunden.

## Fertig, wenn

- [x] Übernommen aus MatBill: `An_issued_invoice_reads_back`, hier mit dem Schreiber aus V-08 in beiden Profilen (ZUGFeRD-PDF und
      XRechnung-XML); gelesen werden Nummer, Daten, Verkäufer, alle Positionen und die Steuer je Satz.
- [x] Test `A_pdf_without_xml_is_a_guess_and_a_broken_file_is_no_error` (`Exact` ist falsch, der Entwurf entsteht trotzdem).
- [x] Test `The_original_file_is_kept_unchanged` (Hash vor dem Hochladen gleich Hash nach `GET …/original`).
- [x] Test `The_same_invoice_twice_is_a_duplicate` (gleiche `ExternalNumber` und gleicher Datei-Hash).
- [x] Reine Tests für `InvoiceMatchRules`: Preisabweichung innerhalb und außerhalb der Toleranz, mehr berechnet als erhalten, ohne Bestellung.
- [x] Test `Approving_fixes_the_invoice_and_gives_it_a_number`, `A_deviation_needs_a_reason`, `Four_eyes_refuses_the_same_person`.
- [x] Test `Part_payments_add_up_to_paid` und `Payables_reader_returns_the_payments_of_a_period`.
- [x] Test `The_purchase_invoice_reader_returns_approved_invoices_and_credit_notes_with_tax_lines` (Gutschrift negativ, § 13b mit
      `SelfAssessedTax`); `A_supplier_credit_note_is_its_own_document_type`.
- [x] Test `Without_InvoiceMesh_nothing_is_missing` und, gegen einen nachgebauten Server im Test, `With_InvoiceMesh_the_report_is_attached`.
- [x] Ende zu Ende: XRechnung hochladen, Lieferant und Bestellung werden vorgeschlagen, Abgleich ist grün, freigeben, zahlen; die
      Belegkette zeigt Bestellung, Wareneingang, Eingangsrechnung.
- [x] Vertragstest für die neuen Endpunkte; Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Recht (research/09): Empfangen können muss jeder Betrieb seit 01.01.2025. Nach der GoBD-Änderung vom 14.07.2025 ist bei einer
  E-Rechnung das strukturierte XML der aufzubewahrende Datensatz. Die Pflichtangaben nach § 14 Abs. 4 UStG sind im Bericht nicht gegen
  eine Quelle geprüft; die Prüfung ist deshalb ein Hinweis, keine Sperre.
- Die Schätzung aus PDF-Text (`Guess`) kennt nur deutsche Muster und die Sätze 19 und 7 Prozent. Sie bleibt ein Vorschlag.
- Beispieldateien für Tests entstehen mit dem eigenen Schreiber und von Hand; fremde Testdateien nur nach Prüfung ihrer Lizenz.
- Skonto mindert die Vorsteuer. Prüfen: V-10 löst dasselbe für Ausgangsrechnungen; dieselbe Regel der Steuer-Engine verwenden.
- Bietet V-10 einen allgemeinen Zahlungsdienst auch für ausgehende Zahlungen, wird er statt `InvoicePayment` genutzt (prüfen).

## Umsetzung

### Anders als geplant

- **Rechnung und Gutschrift sind Belegarten des Kerns** (`purchasing.invoice`, `purchasing.creditNote`). Anlegen, Ändern, Löschen und Lesen laufen über `IDocuments` und
  `DocumentApi.MapDocumentType`; `IncomingInvoiceService` hat nur, was es sonst nirgends gibt (Import, aus Bestellung, Prüfungen, Original, Freigabe, Listen). Die Zusatzfelder heißen
  `fields.externalNumber`, `receivedDate`, `sourceFormat`, `originalFileId` und je Position `costCategory`, `supplierSku`; Lieferdatum und Fälligkeit sind die des Belegs.
- **Beträge des Lieferanten:** Ein Beleg kennt jetzt `Stated` (Beträge je Steuerfall und Satz, Rundung, Vorauszahlung) und je Position `StatedAmount`. Sie gelten, wie sie auf dem Papier
  stehen; eine Abweichung von unserer Rechnung ist ein Hinweis, ab 0,02 eine Abweichung mit Begründung. Eine Zahlbetragsrundung (5 Rappen) gibt es bei Belegen mit
  `Direction = Input` nicht. Von einer Schätzung wird nur die Summe übernommen, zum Vergleichen.
- **Tabellen:** `InvoiceLineMatch`, `InvoiceCheck` und `InvoicePayment` wie geplant, dazu `InvoiceImport` (welche Datei, ihr Hash, was gelesen wurde) und `SupplierInvoice` (eine Zeile je
  freigegebenem Beleg: was offen ist). `InvoiceCheck` wird erst mit der Freigabe geschrieben; im Entwurf rechnet MatBiz die Prüfungen bei jedem Lesen neu, sie sind also nie veraltet.
- **Doppelte Rechnung:** ein eindeutiger Index je Firma über Lieferant und Nummer der freigegebenen Rechnungen (Leerzeichen, Groß- und Kleinschreibung zählen nicht). Zwei Freigaben im
  selben Moment: Eine gewinnt, die andere bekommt `duplicate`. Im Entwurf ist dieselbe Nummer ein Hinweis. Dieselbe Datei führt zu dem Entwurf, den es schon gibt; nach Ablehnen, Löschen
  oder Storno darf sie wieder herein.
- **Zahlungen haben ihre eigene Tabelle** (`InvoicePayment`). `IPaymentBooking` aus V-10 bucht nur Geldeingänge: Es hängt an den offenen Posten und Rechten des Moduls `payments` und an
  `invoicing.*`; für ausgehendes Geld wäre jede Regel eine Ausnahme. Gemeinsam sind die Regeln in `MatBiz.Domain/Payments` (`SettlementRules`, `CashDiscountRules`).
- **Skonto** nur in der Frist und nur, wenn danach nichts offen bleibt; Tage aus Kulanz gibt es bei Lieferanten nicht. Die Vorsteuer sinkt je Steuerfall und Satz im Zeitraum der Zahlung
  (§ 17 UStG, wie in V-10). Die Rechnung und ihre Gegenbelege sind dabei eine Familie: Kommt ein Teil einer mit Skonto bezahlten Rechnung zurück, erstattet der Lieferant ihn abzüglich
  des Skontos (`TakenBack`, `DiscountBack` an `SupplierInvoice`), auch bei einer Verrechnung. Wird die Rechnung ganz storniert, endet jedes Skonto der Familie (Zeile `Cancellation`),
  und Skonto, Steuer und Offenes ergeben in jeder Reihenfolge 0 (`DiscountFamilyTests`). Skonto auf einen Teil (`BASISBETRAG` der XRechnung) wird nicht übernommen, sondern als Hinweis
  gezeigt (`discount_of_part`).
- **Zusätzlich gebaut:** eine Gutschrift mit einer Rechnung desselben Lieferanten verrechnen, Erstattung buchen, Zahlung mit Grund zurücknehmen; `IPayablesBooking` für E-06.
- **Freigabe:** Jede Abweichung braucht eine Begründung, auch eine der Summe. Vier Augen heißt: Wer den Entwurf angelegt hat, gibt ihn nicht frei.
- **Berechneter Wareneingang:** Stornieren ist gesperrt (`receipt_billed`), solange eine freigegebene Rechnung ihn berechnet oder die übrigen Wareneingänge für die berechnete Menge nicht
  reichten. Zuerst wird die Rechnung storniert.
- **Abgleich:** eine Seite je Position mit einer Auswahlliste der Bestellpositionen und „Speichern und nächste"; „Neu vorschlagen" verwirft die eigene Wahl. Eine Position hat ein
  Ergebnis, das schwerste (nicht angekommen, Menge, Preis); weicht daneben auch der Preis ab, steht er als eigener Punkt in der Prüfung.
- **Artikel:** Nennt das Papier keine bekannte Nummer, gilt der Artikel der Bestellposition mit derselben Lieferantennummer oder demselben Namen. Ordnet eine Person die Position von Hand
  zu, trägt das Ereignis den Artikel der Bestellposition.
- **Schon berechnete Ware** findet der Abgleich auch, wenn das Papier keine Bestellung nennt: Er schlägt die zuletzt berechnete Bestellposition vor, und die Menge weicht ab. Was nie
  bestellt wurde (Miete), bleibt ohne Bestellung.
- **Was auf dem Papier steht, bleibt:** Einen Artikel wählen verknüpft ihn nur; Preis, Menge, Text, Einheit und Lieferantennummer kommen nur dorthin, wo nichts steht. Ein anderer
  Lieferant ändert weder Fälligkeit noch Skonto. Nur ein Zahlungsziel, das MatBiz selbst aus der Vereinbarung mit dem Lieferanten vorgeschlagen hat, geht mit ihm: Das hält das verborgene
  Belegfeld `termsFrom` fest (`paper` = steht auf dem Papier oder ist getippt, eine Zahl = so viele Tage wurden vorgeschlagen, leer = niemand hat etwas genannt; Regeln in `ReceivedTerms`).
  Auf einer neuen Position gilt nichts als genannt, was MatBiz selbst eingetragen hat (Steuersatz der leeren Zeile, Werte des zuerst gewählten Artikels): Es folgt dem Artikel. Eine Kostenposition auf einer Gutschrift behält ihr Vorzeichen; ein Rabatt als Betrag mindert auch dort.
- **Lieferant erkennen:** USt-IdNr. (auch mit oder ohne MWST/TVA/IVA, `EL` wie `GR`: `VatId.Same`), dann IBAN, dann Name. Nennt das Papier eine andere USt-IdNr. als der Kontakt, wird er nicht vorgeschlagen; passt nur die IBAN und der Name ist ein
  anderer, steht das als Hinweis in der Prüfung (`supplier_differs`).
- **PDFs liest ein eigener Prozess:** Eine fremde PDF kann ihren Leser beenden (endlose Verschachtelung, Speicher). Deshalb startet der Server dasselbe Programm noch einmal mit
  `--read-invoice` (`InvoiceReaderProgram`, `InvoiceReaderProcess`): Bytes auf stdin, gelesene Werte als JSON auf stdout, ohne Webserver, Datenbank, Datenordner und Geheimnisse, mit
  höchstens 256 MB Heap, 8 MB Antwort und 20 Sekunden, zwei zugleich. Endet er ohne gültige Antwort, entsteht der Entwurf ohne Werte. XML (auch UTF-16, Windows-1252 und ISO-8859-15)
  liest der Server selbst.
- **InvoiceMesh:** Gelesen wird `/api/v1/invoices/{id}/extracted`, nicht `/normalized`: Dessen Form legt der Benutzer von InvoiceMesh selbst fest, `/extracted` hat immer die Begriffe der
  EN 16931. Gefragt wird nur bei PDF und Bildern ohne E-Rechnungsdaten, höchstens 30 Sekunden. Antwortet es nicht, entsteht der Entwurf wie ohne, mit einem Hinweis. Der Prüfbericht
  liegt als Text am Entwurf (`GET invoices/{id}/report`). Was es liest, ist nie `Exact`.
- **Steuer:** Ausländische Umsatzsteuer und jede Steuer bei Kleinunternehmern ist keine Vorsteuer, sondern Aufwand (eigene Position). § 13b und innergemeinschaftlicher Erwerb rechnen mit
  dem Regelsatz, bis jemand einen anderen wählt; das Papier nennt keinen. Die Grenze der Kleinbetragsrechnung (250 Euro, § 33 UStDV) steht im Steuerprofil von Deutschland und ist mit
  `ToCheck` markiert.
- **Eine Liste** zeigt Rechnungen und Gutschriften (wie im Rechnungsmodul); `/purchasing/CreditNotes` führt dorthin. Weitere Seiten: `Match`, `FromOrder`, `Pay`, `Offset`,
  `ReversePayment`, `OrderInvoices`, `SupplierInvoices`.
- **Demodaten:** fünf Rechnungen: bezahlt mit Skonto, bald fällig, angezahlt und überfällig, zwei E-Rechnungen im Eingang.

### Für die nächsten Pakete

- **S-01:** `IPurchaseInvoiceReader.ApprovedAsync(from, to, date)` liefert freigegebene Rechnungen, Gutschriften und Gegenbelege mit `TaxLines` (`SelfAssessedTax` bei § 13b und
  innergemeinschaftlichem Erwerb), wahlweise nach Rechnungs-, Eingangs- oder Lieferdatum. Skonto kommt aus `IPayablesReader.PaymentsAsync`: `DiscountTaxes` je Steuerfall und Satz im
  Zeitraum der Zahlung, Rücknahmen mit umgekehrtem Vorzeichen.
- **S-02:** Dieselben Beträge je Aufwandsart (`Costs`), dazu `OriginalFileId`. Verrechnungen (`Offset`) bewegen kein Geld.
- **S-03:** `IPeriodLocks` wird bei Zahlung, Verrechnung und Rücknahme gefragt, bei Freigabe und Storno noch nicht (so ist es auch bei
  Ausgangsrechnungen): Das gehört in den Belegkern, für beide Richtungen auf einmal. Zum Export gehören die Originaldateien (`OriginalFileId`), nicht nur die Belege.
- **E-06:** `IPayablesBooking.PayAsync("bank", rechnung, eingabe)` bucht mit einer eigenen `Id` genau einmal; offene Posten mit IBAN und Nummer des Lieferanten nennt
  `IPayablesReader.OpenAsync`.
- **C-06:** `IInvoiceRecognizer` (`MatBiz.Contracts/Purchasing`) mit `services.AddScoped<IInvoiceRecognizer>(…)` anmelden; `Order` größer als 10, dann wird InvoiceMesh zuerst gefragt.
  Null heißt „nicht eingerichtet", `Failed` „hat nicht geantwortet". Der Einkauf setzt `Source = recognized` und `Exact = false` selbst.
- **C-07:** `IncomingInvoiceService.ImportAsync(FileUpload)`; `AlreadyThere` sagt, dass es die Datei schon gab.
- **D-08:** `POST purchasing/invoices/import` (Feld `file`, Recht `purchasing.invoices.write`): Der Server erkennt dieselbe Datei am SHA-256 und antwortet 200 statt 201.
- **W-05, E-11:** `purchasing.invoice.approved` gibt es für Rechnungen, Gutschriften und Gegenbelege; was mindert, ist negativ. Je Position Artikel (sonst der der Bestellposition), Menge, Netto, Steuerfall, Satz und
  Aufwandsart; `IsDifference` ist die Zeile, die Rundungen des Lieferanten ausgleicht. Ein Storno ist zuerst ein `approved` des Gegenbelegs, dann `cancelled` des Originals: Wer
  Aufwand summiert, nimmt nur `approved`. Die Auswertungen tun das (`ExpenseSource`, Kennzahl `expense` mit dem Recht `purchasing.invoices.read`); `ApprovedPurchaseInvoiceDto.Lines` und
  `CounterOfDate` sagen beim Neueinlesen dasselbe wie das Ereignis.
- **Andere Programme mit dem Kern** (Prüfwerkzeuge, eigene Hosts) melden `InvoiceReaderProgram.Of(…)` an und beantworten `--read-invoice`; ohne das bleiben PDFs ungelesen.
- **Belegkern:** `DocumentTypeDefinition` mit `Direction = Input` und Papier von anderen: Seiten zeigen Lieferantennummer, Original statt PDF und `Stated`. `transition.NameSourcesAsync`
  hängt Vorgänger auch nachträglich an.
