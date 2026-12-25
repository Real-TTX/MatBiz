# MatBiz.Rendering

Das Papier der Belege von MatBiz (Paket V-07): PDF im Fensterumschlag nach DIN 5008 (Anschrift 45 bis 90 mm von oben, ab 20 mm links), drei
Designs (`classic`, `lines`, `accent`), drei Kopf-Layouts, drei Logogrößen, Fuß mit Firma, Bank und Steuernummern, Stempel „ENTWURF" hinter
dem Inhalt, dazu die Seiten als PNG für die Vorschau.

- `DocumentPdf.Render(PrintDocument, PrintStationery, pdfA)` und `RenderImages(…, dpi)` zeichnen einen Beleg, `RenderPage(…, page)` nur eine Seite davon,
  `RenderPages(…, most)` die ersten Seiten in einem Zug (0.8.0); beide sagen, wie viele es sind.
- `LetterPdf.Render(PrintLetter, PrintStationery)` und `RenderImages(…, dpi)` zeichnen einen Brief, der kein Beleg ist (V-10: das Mahnschreiben):
  Titel und Angaben, Text, Tabelle, Summen, Schluss, alles schon als Text in der Sprache des Briefs.
- `LetterFrame` ist Kopf, Anschriftfeld und Fuß für jedes Schreiben (Beleg, Mahnung).
- Das Druckmodell (`PrintDocument`, `PrintStationery`) trägt nur Werte: Summen kommen fertig gerechnet an, das Paket rechnet nichts.
- `PrintDocument.Receipt` (`PrintReceipt`, E-10): derselbe Beleg als Kassenbon auf einer endlosen Seite für die 80-mm-Rolle, mit Zahlungen, Hinweis oben und unten und den Zeilen der Sicherheitseinrichtung.
- `PrintDocument.LinesTitle` und `ShowItemNumbers` (W-02): die Überschrift der Positionen und die Artikelnummer hinter dem Namen, für Papier, das mit der Ware geht.
- Das Anschriftfeld hält sieben Zeilen in voller Größe; sind es mehr, werden sie kleiner, damit alles im Fenster steht (`LetterFrame.AddressHeight`).
- `PrintLabels.For(language)`: die festen Wörter des Papiers auf Deutsch und Englisch; Zahlen und Datum in der Sprache des Belegs (`DocFmt`).
- E-Rechnung nach EN 16931 (Paket V-08, Ordner `EInvoicing`, ZUGFeRD-csharp 18.0.1 fest): `EInvoiceWriter.Xml(EInvoiceData, EInvoiceProfile)`
  schreibt CII als ZUGFeRD 2.3 im Profil EN 16931 oder als XRechnung 3.0, `EInvoiceWriter.Embed(pdfA3, xml)` legt das XML als `factur-x.xml`
  in ein PDF/A-3 (`DocumentPdf.Render(…, pdfA: true)`), `EInvoiceRules.Check` nennt vorher fehlende Pflichtangaben und Summen, die nicht
  aufgehen (`EInvoiceFinding`, Texte deutsch und englisch in `Resources/einvoice.*.json`). Das Wertemodell `EInvoiceData` trägt nur fertig
  gerechnete Nettowerte; `Embed` arbeitet in einem Ordner unter dem Temp-Pfad (im Container beschreibbar).
- E-Rechnung lesen (Paket W-04, `EInvoiceReader.Read(bytes, options, ct)` → `ReadInvoice` oder `null`): XML in CII (auch ZUGFeRD 1) und UBL, das XML in
  einer PDF, sonst Nummer, Datum, Summe und Steuer aus dem Text der ersten drei Seiten als Vermutung (`IsExact` false). Gelesen werden Dateien von
  Fremden: keine DTD, keine externen Entitäten, Grenzen für Größe, Tiefe, Elemente, Zeilen, Seiten, Anhänge und entpackte Menge (`EInvoiceReadOptions`);
  Bilder werden nie entpackt. Eine kaputte Datei ist `null`, kein Fehler; nur ein Abbruch wirft. Beträge einer Gutschrift sind immer negativ.
  Eine fremde PDF kann trotzdem den ganzen Prozess beenden (PdfPig läuft in eine endlose Verschachtelung): Wer PDFs von Fremden liest, tut es in einem
  eigenen Prozess mit begrenztem Speicher, wie MatBiz (`InvoiceReaderProcess`). XML braucht das nicht. Skonto auf einen Teil steht in `CashDiscountBase`.
- `RenderingSetup.Configure()` setzt einmal die Lizenzangabe von QuestPDF (Community-Lizenz, Entscheidung des Inhabers).

Das Paket kennt kein MatBiz-Projekt, kein EF Core und kein ASP.NET, nur QuestPDF, ZUGFeRD-csharp und PdfPig in fester Version. Die Version steht von Hand in
`MatBiz.Rendering.csproj`; `domain.yml` veröffentlicht sie wie `MatBiz.Domain`.

Im Container braucht der Zeichner `fontconfig`, eine Schrift mit allen deutschen Buchstaben (`fonts-dejavu-core`) und Lato als Systemschrift
(Text in einem SVG-Logo setzt er nur in Systemschriften; `DocumentPdf.SvgForPdf` schreibt serifenlose Schriftlisten auf Lato um).

Schweizer QR-Rechnung (X-04): `PrintDocument.SwissQrBill` (`PrintSwissQrBill`, Anschriften `QrBillAddress` immer strukturiert, Typ S) druckt
Empfangsschein und Zahlteil (210 × 105 mm) am Fuß einer eigenen letzten Seite. Text des QR-Codes, Referenzen (`SwissQrBills.QrReference`,
`CreditorReference`) und die Prüfung nach den Swiss Implementation Guidelines (`SwissQrBills.Check`) kommen aus `Codecrete.SwissQRBill.Core`
(fest 3.5.1, MIT, ohne SkiaSharp); gezeichnet wird mit QuestPDF in Liberation Sans 2.1.5 (SIL OFL 1.1, als Ressource eingebettet und unter
eigenem Namen registriert, nie aus dem System; Lizenz in `licenses/`, THIRD-PARTY-NOTICES.md). `PrintTotals.Rounding` druckt „Rundung“ und „Zahlbetrag“ (CHF auf 0,05).
