---
id: V-08
title: E-Rechnung schreiben
phase: V
lane: server
repo: MatBiz
size: M
depends: [V-07]
status: fertig
---

# V-08 · E-Rechnung schreiben

## Ziel

Aus demselben Belegmodell, aus dem das PDF entsteht, entsteht die E-Rechnung nach EN 16931: als ZUGFeRD (PDF/A-3 mit eingebettetem XML,
Profil EN 16931) oder als XRechnung (reines XML, mit Leitweg-ID). Das XML wird beim Festschreiben unveränderlich am Beleg abgelegt,
denn es ist der Datensatz, der aufzubewahren ist. Die CI prüft jede geschriebene XRechnung mit dem Validator der KoSIT.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 5.2, 5.3 und 9; `docs/rebuild/README.md`, Entscheidung 2; in `docs/rebuild/research/`
  `09-erp-markt-und-recht.md`, Abschnitt 2 („E-Rechnung", „GoBD"), und `06-matbill-und-rechnungscode.md`, Abschnitt 2.
- Paket V-07 und der Code, den es auf `next` hinterlassen hat: `src/MatBiz.Rendering` (`DocumentPdf.Render(…, pdfA)`), `PdfIssueStep`,
  `IDocumentIssueStep`, `kernel.DocumentArtifact` (Spalten `Kind`, `Profile`), `IDocumentOutput`, `DocumentOutputApi`.
- Paket V-03 und sein Code: Steuerfall mit Kategorie-Code (S, Z, E, AE, K, G, O), Satz und Pflichthinweis.
- MatBill, Stand `origin/dev` (d545767), nur lesen:
  - `src/MatBill/Services/EInvoice.cs` (307 Zeilen): `Xml` (baut einen `InvoiceDescriptor`, speichert mit `ZUGFeRDVersion.Version23`,
    `Profile.Comfort` oder `Profile.XRechnung`, `ZUGFeRDFormats.CII`), `Embed` (hängt `factur-x.xml` über `DocumentOperation` von QuestPDF
    an ein PDF/A-3b, Beziehung `Alternative`, mit der Konstanten `XmpMetadata`), `Category`, `Country`, `Unit` (Einheit als Code nach
    UN/ECE Empfehlung 20, Vorgabe `C62`), `StripRole`.
  - `tests/MatBill.Tests/Integration/FinanceTests.cs`: `An_issued_invoice_is_a_zugferd_e_invoice_and_its_xml_reads_back`.
  - `src/MatBill/MatBill.csproj`: `ZUGFeRD-csharp` 18.0.1, `PdfPig` 0.1.* (PdfPig hier nur in den Tests).
- InvoiceMesh, Stand `origin/main`, nur lesen: `.github/workflows/build.yml`, Schritt „XRechnung (KoSIT validator)" (Java 21,
  `validator-1.6.3-standalone.jar`, Konfiguration `xrechnung-3.0.2-validator-configuration-2026-08-31.zip`, Prüfung auf `Rejected:  0`).

## Umfang

1. `MatBiz.Rendering` bekommt den Ordner `EInvoicing` und die Abhängigkeit `ZUGFeRD-csharp` in fester Version 18.0.1 (prüfen: Schreibt
   eine neuere Version ZUGFeRD 2.4 oder 2.5, und bleiben alle Tests und der Validator grün, wird sie genommen). Das Paket bleibt rein:
   kein MatBiz-Projekt, kein EF Core, kein ASP.NET. Die Version des Pakets steigt von Hand.
2. Wertemodell `EInvoiceData` im Paket, nur fertig gerechnete Werte: Nummer, Art (`Invoice`, `CreditNote`, `Correction`), Rechnungs-,
   Leistungs- und Fälligkeitsdatum, Leistungszeitraum, Währung, `BuyerReference` (Leitweg-ID), Bestell- und Auftragsbezug, Bezug auf die
   korrigierte Rechnung, `EInvoiceParty` für Verkäufer und Käufer (Name, Anschrift, Land als ISO-Code, USt-IdNr., Steuernummer,
   Ansprechperson, Telefon, E-Mail, elektronische Adresse), `EInvoiceLine` (Position, Artikelnummer, Name, Beschreibung, Menge,
   Einheit, Netto-Einzelpreis, Rabatt, Netto, Kategorie-Code, Satz), `EInvoiceTax` je Kategorie und Satz (Netto, Steuer,
   Befreiungsgrund), Nachlässe auf Belegebene, Summen, Zahlungsbedingungen mit Skonto, Bankverbindungen.
3. `EInvoiceWriter.Xml(EInvoiceData, EInvoiceProfile)` aus `EInvoice.Xml` übernehmen. `EInvoiceProfile` ist `ZugferdEn16931` oder
   `XRechnung`. Über MatBill hinaus: alle Kategorie-Codes des Steuerfalls statt nur S, Z und E; der Befreiungsgrund ist der Pflichthinweis
   des Steuerfalls; Belegrabatt als Nachlass auf Belegebene je Kategorie und Satz; Positionsrabatt; Skonto in den Zahlungsbedingungen;
   Gutschrift und Stornobeleg mit Bezug auf die Ursprungsrechnung. Geschrieben wird immer netto, auch wenn der Beleg brutto erfasst ist.
4. `EInvoiceWriter.Embed(pdfA3, xml)` aus `EInvoice.Embed` übernehmen, samt `XmpMetadata` und dem Dateinamen `factur-x.xml`.
5. `EInvoiceRules.Check(EInvoiceData, EInvoiceProfile)` liefert eine Liste von `EInvoiceFinding` (`Code`, Feld, Text als Schlüssel): fehlende
   Pflichtangaben (Nummer, Datum, Name und Anschrift beider Seiten, Steuernummer oder USt-IdNr. des Verkäufers), Summenprobe (Summe der
   Positionen, Steuer je Satz, Gesamtbetrag), bei `XRechnung` zusätzlich Leitweg-ID, Ansprechperson mit Telefon und E-Mail des
   Verkäufers, elektronische Adresse beider Seiten und eine Bankverbindung (prüfen: Regeln BR-DE-… der XRechnung 3.0.2; der Validator in
   der CI entscheidet). Kategorie K verlangt die USt-IdNr. beider Seiten.
6. Belegkopf im Kern: Felder `EInvoiceFormat` (`None`, `Zugferd`, `XRechnung`) und `BuyerReference`. V-04 führt die Leitweg-ID nur
   in der Momentaufnahme des Kontakts (`Contact.BuyerReference`, aus V-01); die neue Spalte übernimmt sie als Vorgabe und lässt sie am
   Beleg überschreiben. Die Anmeldung einer Belegart bekommt den Schalter `SupportsEInvoice`; nur Rechnung und Gutschrift setzen ihn (V-09).
7. `EInvoiceDataBuilder` (internal, `MatBiz.Kernel`) baut `EInvoiceData` aus Beleg, Momentaufnahme des Kontakts (Geschäftskunde,
   Leitweg-ID, Rechnungs-E-Mail als elektronische Adresse des Käufers; V-01), Stammdaten der Firma (K-02, mit Ansprechperson, Telefon
   und E-Mail des Verkäufers) und Steuerfällen (V-03). Im Paket wird nichts gerechnet und keine Steuer bestimmt.
8. Festschreiben: `EInvoiceIssueStep : IDocumentIssueStep` läuft vor dem `PdfIssueStep`. Bei `Zugferd` oder `XRechnung` prüft er mit
   `EInvoiceRules`; ein Fund bricht das Ausstellen mit `BusinessException` (`einvoice_incomplete`, Funde im Feldteil) ab, es entsteht
   keine Nummer. Sonst legt er das XML als `kernel.DocumentArtifact` ab (`Kind = Xml`, `Profile = zugferd-en16931` oder `xrechnung`).
   Der `PdfIssueStep` zeichnet bei `Zugferd` mit `pdfA: true` und bettet das XML ein; bei `XRechnung` bleibt das PDF eine Lesekopie.
9. `IDocumentOutput.XmlAsync(documentAppId)` gibt die abgelegten Bytes zurück; `ArtifactsAsync` nennt Art, Profil und Hash. Ein Entwurf
   und ein Beleg ohne E-Rechnung antworten mit `BusinessException` (`no_einvoice`).
10. `DocumentOutputApi`: ein Endpunkt für das XML, einmal für alle Belegarten. `DocumentArtifactDto` trägt `Profile`.
11. Einstellung im Kern (K-09), je Firma: `doc.einvoice.defaultFormat` (`Zugferd`). Sie ist die Vorgabe für neue Belege an
    Geschäftskunden; wer sie am Beleg anwendet, entscheidet V-09.
12. CI: Die Tests schreiben ihre XRechnungen in den Ordner aus `MATBIZ_EINVOICE_OUT`; `build.yml` (F-03) bekommt den Schritt aus
    InvoiceMesh, der sie durch den Validator der KoSIT schickt und bei einer abgelehnten Datei den Build bricht (kleine Änderung an
    einer gemeinsamen Datei).

### Daten

Keine neue Tabelle. `kernel.DocumentArtifact` aus V-07 bekommt Zeilen mit `Kind = Xml`; eindeutig bleibt (`DocumentAppId`, `Kind`,
`Profile`), `Update` und `Delete` bleiben verboten. Der Belegkopf bekommt `EInvoiceFormat` (Text) und `BuyerReference` (Text, höchstens
100 Zeichen) mit einer Migration des Kerns.

### Dienste (Business)

- `IDocumentOutput` (aus V-07, erweitert): `XmlAsync(documentAppId)` → `DocumentFile` (`ContentType` `application/xml`).
- `EInvoiceWriter`, `EInvoiceRules` (statisch, im Paket `MatBiz.Rendering`): `Xml`, `Embed`, `Check`.
- DTOs in `MatBiz.Contracts/Documents`: `DocumentArtifactDto` (ergänzt um `Profile`), Namen `EInvoiceFormats`.

### Schnittstellen

| | |
|---|---|
| Seiten | keine; den Knopf „E-Rechnung" und die Zeile „E-Rechnung" in der Vorschau baut V-09 |
| API | `GET /api/apps/v1/{modul}/{belegart}/{appId}/xml`; `GET …/{appId}/pdf` liefert bei `Zugferd` das PDF/A-3 mit XML |
| Rechte | das Leserecht der Belegart aus ihrer Anmeldung |
| Ereignisse | keine |
| Einstellungen | `doc.einvoice.defaultFormat` |
| Erweiterungspunkte | `SupportsEInvoice` an der Anmeldung der Belegart; `EInvoiceIssueStep` |

## Nicht im Umfang

- E-Rechnungen lesen (`EInvoice.Read`, `FromXml`, `Guess`): W-04. Der Leser kommt dort neben diesen Schreiber.
- Vorgabe des Formats aus dem Kontakt, Knopf und Anzeige in der Rechnungsliste, Gutschrift als Belegart: V-09.
- Versand von PDF und XML per Mail: V-11. Ablage in MatPaper: C-07. Übersicht „Ausgang als E-Rechnung" auf der Steuerseite: S-01.
- XRechnung in der Syntax UBL, Peppol und das Profil EXTENDED: kein Paket dieses Plans; bei Bedarf `status: vorschlag`.
- MatBill und MatBillDesktop auf das Paket umstellen: kein Paket dieses Plans; dort nichts ändern.

## Fertig, wenn

- [x] Übernommen aus MatBill: `An_issued_document_is_a_zugferd_e_invoice_and_its_xml_reads_back` (das PDF enthält `factur-x.xml` mit
      `CrossIndustryInvoice`, das XML nennt `urn:cen.eu:en16931:2017`, die XRechnung nennt `xrechnung`).
- [x] Reine Tests im Paket: `Every_tax_category_is_written_with_its_exemption_reason` (S, Z, E, AE, K, G, O als Tabelle),
      `A_document_discount_is_an_allowance_per_rate`, `A_gross_document_is_written_net_and_the_totals_agree`,
      `A_cancellation_names_the_invoice_it_corrects`, `Units_become_codes_and_unknown_ones_are_C62`.
- [x] `EInvoiceRulesTests`: `An_XRechnung_without_buyer_reference_is_refused`, `Intra_community_supply_needs_both_vat_ids`,
      `Totals_that_do_not_add_up_are_found`.
- [x] `EInvoiceIssueTests.Issuing_stores_the_xml_with_the_number_or_nothing_at_all`: Ein Fund ergibt weder Nummer noch Ablage.
- [x] `EInvoiceIssueTests.The_stored_xml_never_changes`: zweimal gelesen dieselben Bytes und derselbe Hash, auch nachdem Stammdaten
      der Firma geändert wurden.
- [x] API-Test mit einer Testbelegart: `xml` antwortet mit dem abgelegten XML; Entwurf ergibt `no_einvoice`; Modul aus ergibt 404
      `module_off`; ohne Leserecht 403; der Vertragstest in `tests/contracts` ist aktualisiert.
- [x] Die CI schickt mindestens vier XRechnungen aus den Tests (Regelsatz, zwei Sätze mit Belegrabatt, § 13b, Stornobeleg) durch den
      Validator der KoSIT; das Ergebnis enthält `Rejected:  0`.
- [x] Architekturtest: `MatBiz.Rendering` referenziert weiterhin kein MatBiz-Projekt; nur `MatBiz.Kernel` ruft `EInvoiceWriter`.
- [x] Texte der Funde deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Recht, im Bericht research/09 an einer Quelle geprüft: Empfangen muss jeder Betrieb seit 01.01.2025 können. Ausstellen ist ab
  01.01.2027 Pflicht, wenn der Gesamtumsatz 2026 über 800.000 € lag (es zählt das Datum der Leistung), ab 01.01.2028 für alle. Ausnahmen:
  Rechnungen bis 250 € brutto, Kleinunternehmer als Aussteller, Fahrausweise, bestimmte steuerfreie Leistungen, Privatkunden. Nach
  der GoBD-Änderung vom 14.07.2025 ist das XML der aufzubewahrende Datensatz. Nur aus dem Wissen des Berichts, nicht nachgeprüft:
  zulässig sind XRechnung (UBL oder CII) und ZUGFeRD ab 2.0.1 ohne die Profile MINIMUM und BASIC-WL.
- MatBill schreibt ZUGFeRD 2.3; der Bericht nennt 2.4 (seit 15.01.2026) und 2.5 (10.06.2026) als aktuell. Siehe Schritt 1.
- Entscheidung des Inhabers (README, Entscheidung 2): ein gemeinsames Paket für PDF und E-Rechnung. Der Plan rechnet damit, dass der
  Schreiber in `MatBiz.Rendering` liegt, weil `Embed` QuestPDF braucht und MatBill das Paket später ohne MatBiz nehmen können soll.
- Die Konfiguration der KoSIT prüft XRechnung. Prüfen: Gibt es für ZUGFeRD im Profil EN 16931 eine frei nutzbare Prüfung für die CI
  (Schematron der EN 16931, veraPDF für PDF/A-3)? Wenn nicht, bleiben dafür die eigenen Tests und das Zurücklesen.
- Prüfen im Validator, nicht raten: Vorzeichen und Typcode von Gutschrift (381) und Korrektur (384), das Format der Skontoangabe in
  der XRechnung, die Methode für Nachlässe auf Belegebene in ZUGFeRD-csharp 18.0.1.
- `Embed` schreibt in einen Ordner unter dem Temp-Pfad und räumt ihn auf; im Container muss der Pfad beschreibbar sein.
- Ansprechperson, Telefon und E-Mail des Verkäufers führt K-02 in den Stammdaten der Firma; fehlen sie bei einer Firma, meldet
  `EInvoiceRules` den Fund bei `XRechnung`.

## Umsetzung (22.12.2026)

- **Paket `MatBiz.Rendering` 0.2.0**, Ordner `EInvoicing`, `ZUGFeRD-csharp` 18.0.1 fest. 18.0.1 ist die neueste Version auf nuget.org
  (geprüft 22.12.2026); ihr `ZUGFeRDVersion` kennt nur `Version1`, `Version20`, `Version23`, also bleibt es bei ZUGFeRD 2.3 (CII D16B,
  Kennung `urn:cen.eu:en16931:2017`; XRechnung `…#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0`). Wertemodell `EInvoiceData` mit
  `EInvoiceParty`/`EInvoiceAddress`, `EInvoiceLine` (Preis vor dem Positionsrabatt, `DiscountAmount`, Netto), `EInvoiceAllowance`,
  `EInvoiceTax`, `EInvoiceTotals`, `EInvoicePaymentTerms`, `EInvoiceBankAccount`; eigene Enums `EInvoiceKind` (380/381/384),
  `EInvoiceCategory` (S, Z, E, AE, K, G, O), `EInvoiceProfile`. `EInvoiceWriter.Xml`, `Embed` (aus MatBill, samt `XmpMetadata`),
  `Unit` (Wörter und Codes der Empfehlung 20, sonst `C62`), `EInvoiceRules.Check` → `EInvoiceFinding(Code, Field, TextKey, Args)` mit
  `Text(language)`; Texte in `Resources/einvoice.de.json`/`.en.json` (`EInvoiceTexts`), weil das Paket keinen Textkatalog kennt.
- **Im Validator geklärt** (KoSIT 1.6.3 mit `xrechnung-3.0.2-validator-configuration-2026-08-31`): XRechnung braucht BT-23
  (`urn:fdc:peppol.eu:2017:poacc:billing:01:1.0`, PEPPOL-EN16931-R001); kein leeres Element (R008: ZUGFeRD-csharp schreibt immer eine
  `Description`; ohne Text steht dort „Zahlbar bis …“, ohne offenen Betrag, etwa im Storno, entfallen die Zahlungsbedingungen); Kategorie O nennt keine USt-IdNr. (BR-O-02), dafür die Steuernummer als Verkäuferkennung BT-29
  (BR-CO-26). Der Satz steht nur bei S (AE, K, G, E, Z, O mit 0 %). Skonto als Zeile `#SKONTO#TAGE=7#PROZENT=2.00#` in BT-20 (BR-DE-18),
  ZUGFeRD im Profil EN 16931 liest sie genauso. Nachlass auf Belegebene: `InvoiceDescriptor.AddTradeAllowance` je Kategorie und Satz (mit
  Basis und Prozent nur bei Netto-Belegen), Positionsrabatt: `TradeLineItem.AddSpecifiedTradeAllowance`. Stornobeleg = 384 mit negativen
  Mengen und Beträgen (auch negativer Nachlass) und `InvoiceReferencedDocument`: angenommen. Ein negativer Preis wird zu negativer Menge (BR-27).
  Die Steuerprobe BR-CO-17 hat ±1,00 Toleranz; `EInvoiceRules` erlaubt 0,01. Eine Gutschrift (381) als eigene Belegart kann das Paket
  schreiben (`EInvoiceKind.CreditNote`), der Kern setzt sie noch nicht (siehe unten).
- **Kern**: `Document.EInvoiceFormat` (Text, Vorgabe `None`) und `BuyerReference` (100) mit der Migration `EInvoice`; beide im Hash
  (`DocumentHashContent`, `None` als null, so bleiben alte Hashes gleich). `DocumentInput`/`DocumentDto` tragen beide; `BuyerReference`
  leer übernimmt die des Kontakts; ein Format ≠ `None` an einer Art ohne `SupportsEInvoice` ist `invalid` am Feld (`doc.Error.EInvoiceNotSupported`).
  Nachfolger und Gegenbelege übernehmen beides (das Format nur in eine Art mit `SupportsEInvoice`). `DocumentTypeDto.SupportsEInvoice`.
  `EInvoiceDataBuilder` (Seller-Momentaufnahme: Ansprechperson, Telefon/E-Mail der Ansprechperson, sonst die der Firma; elektronische Adresse
  = E-Mail der Firma; Käufer: Rechnungsanschrift, `InvoiceEmail` sonst `Email`; Befreiungsgrund = Pflichthinweis des Falls in der Sprache des
  Belegs, sonst `ExemptionReason`; VATEX-Code des Falls, sonst der Standardcode der Kategorie; Leistungsdatum fehlt → Belegdatum; Bezug BT-14 =
  Nummer des Vorgängers). Brutto-Belege: Netto je Position aus dem Bruttobetrag, der Rundungsrest der Gruppe auf die größte Position, der
  Belegrabatt als Nachlass, der die Gruppe auf ihre Steuerzeile bringt. Zwei Fälle mit gleicher Kategorie und gleichem Satz teilen eine Zeile.
- **Festschreiben**: `EInvoiceIssueStep` steht im Manifest des Kerns vor dem `PdfIssueStep`; ein Fund wirft `EInvoiceIncompleteException`
  (`einvoice_incomplete`, die Codes der Funde kommagetrennt in `Field`, `Findings` mit Feld und Text), dann gibt es weder Nummer noch Ablage.
  Bei `Zugferd` zeichnet der `PdfIssueStep` PDF/A-3b und bettet das gerade abgelegte XML ein. `IDocumentOutput.XmlAsync`, Code `no_einvoice`.
  Einstellung `doc.einvoice.defaultFormat` (Kern, je Firma, Auswahl, Vorgabe `Zugferd`, Gruppe „Belege“ auf /Settings/General).
- **Versionen**: `MatBiz.Domain` 0.10.0 (Hash), `MatBiz.Contracts` 0.32.0, `MatBiz.Rendering` 0.2.0. Ein Gegenbeleg trägt die Nummer des
  Originals als `Reference`: sie geht nach BT-25, nicht als Bestellbezug BT-13.
- **API**: `GET …/{id}/xml` in `DocumentApi.MapOutput` (alle Belegarten); `tests/contracts/documents.json` um den Weg und die Felder ergänzt
  (15 Wege). `openapi-v1.json` blieb gleich (das Produkt hat noch keine Belegart).
- **CI** (`build.yml`): die Tests schreiben ihre E-Rechnungen nach `MATBIZ_EINVOICE_OUT` (14 XRechnungen und 2 ZUGFeRD-XML, PDFs in `pdf/`);
  Schritt „XRechnung (KoSIT validator)“ (wie InvoiceMesh, mindestens 4 Dateien, `Rejected:  0`; das ZUGFeRD-XML prüft das Szenario EN 16931
  CII derselben Konfiguration), Schritt „ZUGFeRD PDF/A-3 (veraPDF)“ (`verapdf/cli`, Flavour 3b, jede Zeile `PASS`).
- **Geprüft** in Containern ( `eclipse-temurin:21-jre` und `verapdf/cli` 1.30.4): alle 16 XML der Tests `ACCEPTABLE`
  (Kategorien S, Z, E, AE, K, G, O, Regelsatz, Belegrabatt mit zwei Sätzen und Skonto, § 13b, Storno im Paket; aus dem Kern ZUGFeRD,
  XRechnung, Brutto mit Positions- und Belegrabatt und zwei Sätzen, dessen Storno), die ZUGFeRD-PDFs `PASS` für PDF/A-3b.
- **Nach dem Review (22.12.2026)**:
  - Hash: `eInvoiceFormat` und `buyerReference` stehen in der Textform, nur mit Wert; ein Beleg ohne beide behält Textform und Hash
    (festgehaltener Wert, gerechnet mit der Domain von `next` vor V-08).
  - Länder und Währung: nie ein stiller Ersatz. `EL` → `GR`, `UK` → `GB`, `XK` → `1A` (`EInvoiceCountries`); jedes andere Land und
    jede Währung, die die E-Rechnung nicht kennt, ist ein Fund mit Feld und Wert, der Schreiber wirft.
  - Anschriften: Verkäufer vollständig; Käufer Name, Ort, Land, die PLZ bei XRechnung immer und bei ZUGFeRD in Ländern mit PLZ (EU, EWR, CH, GB),
    nie die Straße. Lieferanschrift einer XRechnung mit PLZ und Ort. Kein leeres Element im XML (jede Testdatei wird darauf geprüft).
  - Rabatte: Basis und Prozent nur, wenn sie den Betrag auf 0,02 genau ergeben (PEPPOL-EN16931-R040), sonst nur der Betrag; dieselbe Probe in
    `EInvoiceRules` für Positionen und Beleg. Kategorie O: kein Satz im Nachlass (BR-O-06; das XML wird dafür nach dem Schreiben angepasst).
  - Texte: zweite Namenszeile in den Namen von Verkäufer, Käufer und Lieferort; Betreff, Einleitung, Textzeilen und Schlusstext als Notizen
    (`EInvoiceData.Notes`), was Erweiterungen unter eine Position drucken, in deren Beschreibung. Zeichen, die XML verbietet, bereinigt
    `EInvoiceText` an einer Stelle (Vertikaltab und Seitenvorschub → Zeilenumbruch, Rest weg, Surrogatpaare bleiben).
  - Positionsnummern wie im PDF; ein VATEX-Code nur, wenn alle Fälle der Gruppe denselben haben; Einheiten aus Ziffern sind `C62`.
  - Verkäufer ohne USt-IdNr.: die Steuernummer ist BT-29 (BR-CO-26); Ausfuhr ohne USt-IdNr. der Firma und nicht steuerbar ohne Steuernummer sind
    eigene Funde. Eine Leitweg-ID, die nur die des vorigen Kontakts war, folgt dem neuen Kontakt; eine von Hand eingetragene bleibt.
  - Texte der Funde: ein kurzer Satz, was wo zu tun ist.
  - Zweite Prüfung: Rabatte werden ungerundet mit Basis × Prozent verglichen (wie R040); eine Position ohne Namen, eine Lieferanschrift ohne Land
    sind Funde; ein getippter Befreiungsgrund, den keine Steuerzeile trägt, ist eine Notiz; Straße in LineOne, Zusatz in LineTwo (die Bibliothek
    schreibt sonst umgekehrt); Irland ohne Eircode; Quellen mit verschiedenen Leitweg-IDs geben dem Nachfolger keine.
- **Für spätere Pakete**: V-09 meldet Rechnung und Gutschrift mit `SupportsEInvoice = true` an, wendet `doc.einvoice.defaultFormat` bei
  Geschäftskunden an und baut Knopf/Anzeige; soll eine Gutschrift als eigene Art mit Typcode 381 geschrieben werden, braucht der Builder ein
  Merkmal der Art (heute: regulär = 380, Gegenbeleg = 384). V-11 versendet PDF und `XmlAsync`. W-04 legt den Leser neben den Schreiber.
