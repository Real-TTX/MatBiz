# MatBiz.Rendering

Das Papier der Belege von MatBiz (Paket V-07): PDF im Fensterumschlag nach DIN 5008 (Anschrift 45 bis 90 mm von oben, ab 20 mm links), drei
Designs (`classic`, `lines`, `accent`), drei Kopf-Layouts, drei Logogrößen, Fuß mit Firma, Bank und Steuernummern, Stempel „ENTWURF" hinter
dem Inhalt, dazu die Seiten als PNG für die Vorschau.

- `DocumentPdf.Render(PrintDocument, PrintStationery, pdfA)` und `RenderImages(…, dpi)` zeichnen einen Beleg.
- `LetterFrame` ist Kopf, Anschriftfeld und Fuß für jedes Schreiben (Beleg, Mahnung).
- Das Druckmodell (`PrintDocument`, `PrintStationery`) trägt nur Werte: Summen kommen fertig gerechnet an, das Paket rechnet nichts.
- `PrintLabels.For(language)`: die festen Wörter des Papiers auf Deutsch und Englisch; Zahlen und Datum in der Sprache des Belegs (`DocFmt`).
- `RenderingSetup.Configure()` setzt einmal die Lizenzangabe von QuestPDF (Community-Lizenz, Entscheidung des Inhabers).

Das Paket kennt kein MatBiz-Projekt, kein EF Core und kein ASP.NET, nur QuestPDF in fester Version. Die Version steht von Hand in
`MatBiz.Rendering.csproj`; `domain.yml` veröffentlicht sie wie `MatBiz.Domain`.

Im Container braucht der Zeichner `fontconfig`, eine Schrift mit allen deutschen Buchstaben (`fonts-dejavu-core`) und Lato als Systemschrift
(Text in einem SVG-Logo setzt er nur in Systemschriften; `DocumentPdf.SvgForPdf` schreibt serifenlose Schriftlisten auf Lato um).
