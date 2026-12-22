---
id: V-07
title: PDF der Belege
phase: V
lane: server
repo: MatBiz
size: M
depends: [V-04, K-02]
status: fertig
---

# V-07 · PDF der Belege

## Ziel

Jeder Beleg des Belegkerns bekommt sein PDF: Anschrift im Fenster nach DIN 5008, drei Designs, Logo, Fuß mit Firma, Bank und
Steuernummern, dazu Seitenbilder für die Vorschau. Gezeichnet wird in einem eigenen Paket `MatBiz.Rendering`, das den Code aus MatBill
übernimmt, statt eine dritte Kopie daneben zu stellen. Beim Festschreiben legt der Kern das PDF unveränderlich am Beleg ab.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 5.1, 5.2 und 9; `docs/rebuild/README.md`, Entscheidung 2;
  `docs/rebuild/research/06-matbill-und-rechnungscode.md`, Abschnitte 2 und 5.
- Pakete V-04 und K-02 mit ihrem Code auf `next`: `DocumentDto` (`Lines`, `Totals`, `Notes`), `DocumentTypeDefinition` (`TitleKey`,
  `Facts`, `ShowPrices`, `ReadPermission`), `IDocumentIssueStep`, `DocumentApi.MapDocumentType`, die Momentaufnahme `Seller`, die
  Testbelegart `test.note`; `ICompanyReader` (`CurrentAsync`, `LogoAsync`), die Seiten unter `/Company`, `kernel.company.manage`.
- MatBill, Stand `origin/dev` (d545767), nur lesen:
  - `src/MatBill/Services/InvoicePdf.cs` (387 Zeilen): `Render`, `RenderImages`, `SvgForPdf`, `HeadHeight` = 30 mm, `AddressGap` = 5 mm,
    Kopf, Anschrift mit Fakten, Positionen, Summen, Fuß, Stempel „ENTWURF" hinter dem Inhalt.
  - `src/MatBill/Services/InvoiceDocument.cs`: `InvoiceDocument`, `DocumentLine`, `DocumentFooter` (Spalten mit Platzhaltern, leere
    Zeilen fallen weg), `Texts.Expand` (Zahlungsbedingungen mit Tagen und Fälligkeit).
  - `src/MatBill/Configuration/AppConfig.cs`: `CompanyConfig` (`AccentColor`, `Layout`, `LogoSize`, `Design`, `FooterColumns`,
    `Signature`), `DocumentLayouts`, `DocumentLogoSizes` (12, 16 und 22 mm hoch), `DocumentDesigns`; `src/MatBill/Services/Fmt.cs`
    (Klasse `DocFmt`); `src/MatBill/Pages/Shared/SampleDocument.cs`; `Dockerfile` (fontconfig, `fonts-dejavu-core`, Lato).
  - Tests: `tests/MatBill.Tests/Core/DocumentTests.cs` (sieben Tests), `tests/MatBill.Tests/Core/WindowTests.cs` (einer, liest mit PdfPig).
- MatDesign, `origin/dev`: `docs/DOMAIN-PACKAGES.md` (ein Paket ist rein, hat eine Version von Hand, niemand kopiert).

## Umfang

1. Projekt `src/MatBiz.Rendering` (NuGet-Paket, `<Version>` von Hand) und `tests/MatBiz.Rendering.Tests` (xunit, PdfPig nur dort). Es
   referenziert kein MatBiz-Projekt, kein EF Core und kein ASP.NET, nur QuestPDF in fester Version (MatBill: `2025.*`, MatBillDesktop:
   2025.12.4). `MatBiz.Kernel` referenziert es; in `ArchitectureRules.Layers` (F-04) wird `Rendering` eine eigene Schicht, kein Modul.
2. Druckmodell im Paket, nur Werte: `PrintDocument` (Titel, Sprache, `Facts` als Liste aus Bezeichnung und Wert, Empfängerzeilen,
   Einleitung, `PrintLine`-Positionen mit `Notes`, `PrintTotals`, Steuerhinweise, Bedingungen, Schlusstext, `SignatureFields`, Stempel,
   `ShowPrices`) und `PrintStationery` (Firmenzeilen, Absenderzeile, Fußspalten, `LogoImage`, Akzent, Design, Layout, Logogröße, Signatur).
3. `DocumentPdf.Render(PrintDocument, PrintStationery, bool pdfA = false)` und `RenderImages(…, int dpi = 96)` aus `InvoicePdf`
   übernehmen. Kopf, Anschriftfeld und Fuß werden eine eigene Komponente `LetterFrame`, damit weitere Schreiben (Mahnung, V-10) sie
   nutzen. `DocumentFooter`, `SvgForPdf`, `DocumentDesigns`, `DocumentLayouts`, `DocumentLogoSizes` und `DocFmt` kommen mit.
4. Über MatBill hinaus, weil der Belegkern es kann: Spalte „Rabatt" nur, wenn eine Position Rabatt hat; Belegrabatt und Zwischensumme;
   Preise netto oder brutto mit passender Überschrift; eine Steuerzeile je Steuerfall und Satz; Pflichthinweise der Steuerfälle, jeder
   einmal; Skontozeile; Textpositionen; Belege ohne Preise (Lieferschein); Zeilen unter dem Positionstext (`Notes`);
   Unterschriftsfelder unter dem Schlusstext („Ware erhalten: Datum, Unterschrift", W-02).
5. Feste Wörter des Papiers („Pos.", „Menge", „Einzelpreis", „Gesamtbetrag", „Seite") als `PrintLabels.For(language)` im Paket,
   deutsch und englisch; Zahlen und Datum in der Sprache des Belegs (Vorgabe `de-DE`). `RenderingSetup.Configure()` setzt einmal die
   Lizenzangabe von QuestPDF; der Kern (`AddMatBizKernel`) und die Tests rufen es auf.
6. Kern, Briefpapier: Tabelle `kernel.Stationery` und `StationeryService` (unten). Seite `/Company/Stationery` als weiterer Reiter
   „Briefpapier" der Firmenseiten aus K-02, mit Musterbild, das `SampleAsync` aus einem Musterbeleg nach `SampleDocument` zeichnet. Das
   Logo gehört zu den Stammdaten der Firma (K-02, `ICompanyReader.LogoAsync()`); hier stehen nur Größe und Platz, keine Logo-Spalten.
   Dazu `StationeryEditionStep : IEditionStep` für den Abschnitt `templates` einer Branche (K-06; setzt nur, wo die Firma nichts
   gewählt hat).
7. Kern, Druckmodell bauen: `PrintDocumentBuilder` (internal, `src/MatBiz.Kernel/Documents/Output/`) baut aus `DocumentDto`, Firma
   (Entwurf: `ICompanyReader`; festgeschrieben: `Seller`), Briefpapier und Logo (`ICompanyReader.LogoAsync()`) das `PrintDocument`.
   Titel aus `TitleKey`, Fakten aus `Facts`, Hinweise aus `Notes`, Zeilen unter der Position aus `ILineExtensions.For(scope)` und
   `PrintTextAsync` (K-13). Naht `IPrintCustomizer` (`TypeId`, `Customize(DocumentDto, PrintDocument)`) für Belegarten.
8. `IDocumentOutput` (unten) zeichnet Entwürfe frisch mit Stempel „ENTWURF" und gibt für festgeschriebene Belege die abgelegten Bytes
   zurück. Die Seitenbilder eines festgeschriebenen Belegs entstehen aus dem abgelegten Druckmodell, nie aus dem heutigen Briefpapier.
9. Ablage beim Festschreiben: `PdfIssueStep : IDocumentIssueStep` zeichnet das PDF und schreibt in derselben Transaktion wie die
   Nummer zwei Zeilen `kernel.DocumentArtifact`: `Pdf` und `PrintModel` (Druckmodell und Briefpapier als JSON; das Logo liegt je Inhalt
   einmal in `kernel.PrintAsset`). Scheitert das Zeichnen, scheitert das Ausstellen als Ganzes.
10. Zugriff: `DocumentApi.MapDocumentType` (V-04) bekommt `pdf`, `preview` und `files`; so hat sie jede Belegart, gleich ob V-06 vor
    oder nach diesem Paket fertig wird. Für den Browser (die Client-API nimmt keinen Cookie) die Seite `/doc/File` in
    `src/MatBiz.Web/Pages/Doc/` mit `?id=&kind=pdf` und `?handler=Preview&id=&page=`; sie ruft nur `IDocumentOutput`.
11. `Dockerfile`: fontconfig, `fonts-dejavu-core` und Lato als Systemschrift wie in MatBill. `domain.yml` (F-03): `MatBiz.Rendering`
    an die Liste der Pakete hängen, Pfadfilter und Testlauf um das Paket und seine Tests ergänzen (kleine Änderung).

### Daten

- Schema `kernel`, Entitäten `internal`, Spalten aus ARCHITECTURE 5.1. `Stationery`, eine Zeile je Firma: `Design`, `Layout`,
  `LogoSize`, `AccentColor`, `Signature`, `FooterColumns` (jsonb, höchstens vier Texte). Fehlt die Zeile, gilt die Vorgabe (`classic`,
  `classic`, `medium`, Akzent `#17b0a7`, Fuß aus den Stammdaten).
- `DocumentArtifact`: `DocumentAppId`, `Kind` (`Pdf`, `PrintModel`; V-08 ergänzt `Xml`), `Profile` (leer; V-08), `FileName`,
  `ContentType`, `Content` (bytea, `[NoAudit]`), `Length`, `Sha256`. Eindeutig über (`DocumentAppId`, `Kind`, `Profile`);
  `INotInChangeLog`; der Kontext verbietet `Update` und `Delete` auf dieser Tabelle.
- `PrintAsset`: `Sha256` (eindeutig je Firma), `ContentType`, `Content` (bytea). Das Logo, wie es beim Festschreiben galt.

### Dienste (Business)

- `IDocumentOutput`: `PdfAsync(appId)` → `DocumentFile`; `PreviewAsync(appId, page, dpi = 110)` → `DocumentPreview` (PNG, `Page`,
  `PageCount`; `dpi` 72 bis 300, für den Druck im Client); `ArtifactsAsync(appId)` → Liste `DocumentArtifactDto`. Jede Methode prüft
  das Leserecht der Belegart am `Actor` und ob ihr Modul an ist (`module_off`).
- `StationeryService`: `GetAsync()`, `SaveAsync(StationeryInput, revision)`, `SampleAsync(StationeryInput)` → PNG.
- DTOs in `MatBiz.Contracts/Documents`: `DocumentFile` (`FileName`, `ContentType`, `Content`, `Sha256`), `DocumentPreview`,
  `DocumentArtifactDto` (`Kind`, `Profile`, `FileName`, `Length`, `Sha256`), `StationeryDto`, `StationeryInput`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Company/Stationery`; `/doc/File` (Download und Seitenbild für angemeldete Personen) |
| API | je Belegart `GET /api/apps/v1/<modul>/<segment>/{appId}/pdf`, `GET …/{appId}/preview?page=1&dpi=110` (PNG, Kopfzeile `X-Page-Count`), `GET …/{appId}/files`; `GET/PUT /api/apps/v1/company/stationery`, `POST /api/apps/v1/company/stationery/sample` (PNG) |
| Rechte | PDF und Vorschau: `ReadPermission` der Belegart; Briefpapier: `kernel.company.manage` |
| Erweiterungspunkte | `IPrintCustomizer` (Belegarten), `PdfIssueStep`, `MatBiz.Rendering` mit `LetterFrame` für weitere Schreiben |

## Nicht im Umfang

- E-Rechnung (XML, Einbetten in PDF/A-3, Prüfung): V-08. Dieses Paket liefert nur den Schalter `pdfA`.
- Papieransicht im Editor und Vorschau ungespeicherter Eingaben: V-05. Liste mit Vorschau der Rechnungen: V-09.
- Versand per Mail und Freigabelink: V-11. Mahnschreiben: V-10. Vorlagen einzelner Belegarten: W-02, W-03. Bon mit 80 mm: E-10.
- Logo hochladen und prüfen: K-02. Drucken ohne Dialog und Etiketten im Client: D-08.
- MatBill und MatBillDesktop auf das Paket umstellen: kein Paket dieses Plans; als Vorschlag anlegen, dort nichts ändern.

## Fertig, wenn

- [ ] Die sieben Tests aus `DocumentTests` sind nach `tests/MatBiz.Rendering.Tests` übernommen und auf das Druckmodell umgestellt.
- [ ] `WindowTests.The_sender_line_and_the_recipient_stand_in_the_window_of_the_envelope` ist übernommen: Absenderzeile 45 bis 62,7 mm
      von oben, Empfänger bis 90 mm, linker Rand ab 20 mm, für jedes Layout, jede Logogröße und jedes Design.
- [ ] Neue Tests im Paket: `The_discount_column_and_the_document_discount_appear_only_when_used`, `A_delivery_note_shows_no_prices`,
      `The_notes_of_the_tax_cases_are_printed_once`, `Every_label_exists_in_german_and_english`.
- [ ] `DocumentOutputTests.A_draft_is_drawn_fresh_and_an_issued_document_returns_the_stored_bytes`: zweimal gelesen dieselben Bytes
      und derselbe Hash, auch nachdem Briefpapier, Logo und Stammdaten der Firma geändert wurden.
- [ ] `DocumentOutputTests.Issuing_stores_the_pdf_in_the_same_transaction`: Scheitert das Zeichnen, gibt es weder Nummer noch Ablage.
- [ ] `DocumentOutputTests.The_preview_of_an_issued_document_keeps_the_paper_of_the_day_of_issue` (Bild vor und nach einer Änderung
      des Briefpapiers gleich; 300 dpi liefert ein größeres Bild).
- [ ] `StationeryTests`: Eine Firma sieht das Briefpapier einer anderen nicht; `SaveAsync` mit alter `revision` ergibt
      `BizConflictException`; eine Farbe, die keine ist, wird am Feld abgelehnt.
- [ ] API-Test mit `test.note`: `pdf`, `preview` und `files` antworten; Modul aus ergibt 404 `module_off`, ohne Leserecht 403; der
      Vertragstest in `tests/contracts` ist aktualisiert.
- [ ] Architekturtest ergänzt: `MatBiz.Rendering` referenziert kein MatBiz-Projekt; `MatBiz.Web` und die Module referenzieren es nicht.
- [ ] Ende zu Ende (`tests/e2e/flows/30-stationery.mjs`, Rahmen aus F-06): Briefpapier ändern, das Musterbild ändert sich, die Seite
      ist bei 390 px bedienbar. Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Entscheidung des Inhabers (README, Entscheidung 2): ein gemeinsames Paket für PDF und E-Rechnung statt einer dritten Kopie. Der Plan
  rechnet damit, dass es im Repo MatBiz entsteht und wie `MatBiz.Domain` veröffentlicht wird (Name `MatBiz.Rendering`;
  `MatBiz.Documents` ist für das Modul Dokumente vergeben). Es kennt weder `MatBiz.Domain` noch `MatBill.Domain`: Summen kommen fertig
  gerechnet im Druckmodell an, im Paket wird nichts gerechnet. Nur so kann MatBill es später nehmen, ohne MatBiz mitzuziehen.
- Abgelegt wird in der Datenbank, nicht im Dateidienst (K-15 ist keine Voraussetzung): Nummer, Festschreibung und PDF stehen in einer
  Transaktion. Seitenbilder lassen sich aus einem fertigen PDF nicht zeichnen (QuestPDF zeichnet nur sein eigenes Modell); deshalb
  liegt das Druckmodell neben dem PDF. Maßgeblich bleibt das PDF.
- QuestPDF verlangt eine Lizenzangabe. MatBill setzt `LicenseType.Community` in `src/MatBill/Program.cs`; der Kommentar dort nennt als
  Grenze eine Million US-Dollar Jahresumsatz. Prüfen: Bedingungen für ein Produkt, das bei Kunden läuft. Das ist eine Entscheidung
  des Inhabers; der Plan rechnet mit der Community-Lizenz.
- Lato bringt QuestPDF mit (Ordner `LatoFont` in der Ausgabe). Text in einem SVG-Logo setzt der Zeichner nur in Systemschriften,
  deshalb kopiert das `Dockerfile` Lato nach `/usr/share/fonts`, und `SvgForPdf` schreibt serifenlose Schriftlisten auf Lato um.
- Unterhalb der Seiten gibt es kein `HttpContext`: Dienste liefern Bytes, Seite und API setzen Dateiname und Kopfzeilen.

## Umsetzung (22.12.2026)

- **Paket `MatBiz.Rendering` 0.1.0** (`src/MatBiz.Rendering`, QuestPDF 2025.12.4 fest, keine MatBiz-Referenz): Druckmodell `PrintDocument`
  (dazu `Number` für die Metadaten, `Currency`, `Subject`, `TermsTitle`, `SignatureTitle`), `PrintLine` (`IsText`, `Notes`), `PrintTotals`
  (`DiscountPercent`, `DiscountLabel`, `TaxLines` als `PrintTaxLine(Label, Percent, Net, Tax)`, Label null = „Umsatzsteuer“),
  `PrintCashDiscount`, `PrintStationery` (`CompanyLines`, `SenderLine`, `FooterColumns` fertig gefüllt, `LogoImage`, Akzent, Design,
  Layout, Logogröße, Signatur). `DocumentPdf.Render/RenderImages/SvgForPdf`, `LetterFrame` (Seite, Kopf mit fester Höhe + Anschriftfeld
  mit Spalte daneben, Fuß; für V-10), `DocumentFooter.Fill(values, templates, language)` statt `Columns(CompanyConfig)`, `DocFmt.For(language)`
  (Instanz statt statischer Klasse, weil die Sprache des Belegs gilt), `PrintTexts.Expand` (aus MatBills `Texts.Expand`) und
  `PrintTexts.CashDiscount`. Die festen Wörter samt Standard-Fuß und Zahlungsbedingungen stehen als eingebettete JSON
  (`Resources/labels.de.json`, `.en.json`), weil der Architekturtest Umlaute in `.cs`-Literalen verbietet. Spalte „Pos.“ neu; der Kopf ohne
  Logo zeigt Name und zweite Namenszeile.
- **Tests im Paket** (`tests/MatBiz.Rendering.Tests`, PdfPig 0.1.16): die sieben aus MatBills `DocumentTests` (der Test der fertigen Texte
  prüft jetzt die Bedingungen und den Fuß in `PrintLabels`), `WindowTests` (30 Fälle), die vier neuen und zwei weitere (Brutto, Text- und
  Notizzeilen, Unterschriftsfelder, Englisch; Stempel, PDF/A, dpi).
- **Kern** (`src/MatBiz.Kernel/Documents/Output/`, eine Migration `DocumentOutput`): `kernel.Stationery` (Spalten null = nicht gewählt),
  `kernel.DocumentArtifact` (`IAppendOnly`: der Kontext verweigert Ändern und Löschen; `INotInChangeLog`), `kernel.PrintAsset`.
  `StationeryService` (alles mit `kernel.company.manage`; ein unveränderter Standard-Fuß wird als keiner gespeichert),
  `StationeryEditionStep` (Abschnitt `templates`: `design`, `layout`, `logoSize`, `accentColor`, `signature`), `PrintDocumentBuilder`
  (Fakten über `PrintFacts`: `number`, `date`, `customerNumber`, `supplyDate`, `dueDate`, `validUntil`, `paymentTerm`, `reference`,
  `buyerReference`, `field.<key>`; leere `Facts` nehmen `PrintFacts.Default`; Zahlungsbedingungen nur bei Ausgangsbelegen mit Preisen, die
  fällig werden), `IPrintCustomizer` mit Manifest-Eintrag `module.PrintCustomizer<T>()`, `IDocumentOutput`/`DocumentOutput`,
  `PdfIssueStep` (im Manifest des Kerns, läuft also vor den Schritten der Module). `RenderingSetup.Configure()` ruft
  `AddDocumentOutput` (aus `AddMatBizKernel` über `AddDocuments`) und jedes Zeichnen. Ein festgeschriebener Beleg ohne Ablage (gibt es nicht)
  antwortet `not_found` (`doc.Error.NoFile`).
- **Web:** `DocumentApi.MapDocumentType` mappt `pdf`, `preview`, `files` (Vertrag `tests/contracts/documents.json`, 14 Wege),
  `Api/Kernel/StationeryApi.cs`, Seite `/Company/Stationery` (Reiter „Briefpapier“, Musterbild über `?handler=Sample&v=<revision>`),
  `/doc/File` (`Pages/Doc/File`). Contracts 0.30.0 (`DocumentFile`, `DocumentPreview`, `DocumentArtifactDto`, `DocumentArtifactKind`,
  `StationeryDto`, `StationeryInput`, `StationeryChoices`).
- **Akzent:** `#17b0a7` darf nur in `app.css` und `AppPlatform` stehen (Test `The_accent_is_one_line`): die Vorgabe der Firma kommt aus
  `StationeryDefaults`, die der Host mit `AppPlatform.Accent` anmeldet (eine Zeile in `Program.cs`); das Paket selbst fällt auf MatBills Blau zurück.
- **Schriften:** Wurden die allerersten Belege gleichzeitig gezeichnet, fehlten in den parallelen Tests gelegentlich die Buchstaben der
  normalen Schrift (QuestPDF 2025.12.4). `RenderingSetup.Configure()` zeichnet deshalb einmal, allein, eine kleine Seite in jedem Schnitt
  (danach 10 von 10 Läufen grün).
- **Abweichung:** `IPrintCustomizer` nennt `PrintDocument` aus dem Paket; die Assembly eines Moduls darf das Paket deshalb über diese Naht
  referenzieren (Ausnahme in `ArchitectureRules.ModuleReferences`), sein Projekt nie (`RenderingReferences`). `MatBiz.Web` referenziert es
  weder als Assembly noch im Projekt; die Wahlwerte stehen dafür in `StationeryChoices` (ein Test hält sie gleich).
- **Vorschau (R-01, 22.12.2026):** `DocumentPdf.RenderPage` macht nur die Seiten bis zur verlangten zu Bildern und bricht mit der Anfrage
  ab; die Vorschau geht bis Seite 100 (`IDocumentOutput.MaxPreviewPages`), das PDF hat alle.
- **Für spätere Pakete:** V-08 legt sein XML als weiteres `DocumentArtifact` (`Kind` `Xml`, `Profile`) im selben Schritt ab und ruft
  `DocumentPdf.Render(..., pdfA: true)`; V-09 setzt den Titel „Rechnungskorrektur“ über einen `IPrintCustomizer`; V-10 zeichnet mit
  `LetterFrame`; W-02 setzt `SignatureFields`. Vorschlag P-14: MatBill und MatBillDesktop auf das Paket umstellen.

### Nachbesserung R-02 (22.12.2026)

- **Lange Werte:** Ein Fakt nimmt höchstens 55 mm, die Signatur 80 mm; längere Texte brechen um, statt die Ausstellung zu verhindern.
- **Langer Firmenname** im Kopf ohne Logo wird kleiner gezeichnet; der Kopf bleibt 30 mm hoch, die Anschrift bleibt im Fenster.
- **Einzelpreis** mit zwei bis vier Nachkommastellen (`DocFmt.Price`), Beträge weiter mit zweien.
- **USt-IdNr. des Kunden** (`PrintFacts.CustomerVatId`) steht bei Steuerkategorie K und AE auf jedem Ausgangsbeleg mit Preisen, auch wenn die Belegart sie nicht nennt.
- **Gegenbeleg:** kein Skonto, keine Fälligkeit, kein Zahlungsziel; dafür immer „Zu Beleg“ mit der Nummer des Originals (`PrintFacts.CounterOf`).
  „Zu Beleg“ ist neutral, weil der Kern Rechnung und Lieferschein nicht unterscheidet; V-09 kann über seinen `IPrintCustomizer` genauer werden.
- **Belege an Lieferanten** (`Direction` Input) drucken weder Skonto noch „Fällig am“; ein in der Belegart genanntes Zahlungsziel bleibt.
- **Eigenes Fälligkeitsdatum:** Weicht es vom Zahlungsziel ab, nennt der Beleg nur das Datum („bis zum …“), nicht mehr die Tage oder „sofort“.
- **Eigener Fuß ohne Steuerangabe:** Fehlen USt-IdNr. und Steuernummer, kommt die USt-IdNr. (sonst die Steuernummer) unter die letzte Spalte;
  von Hand eingetippt zählt, Leerzeichen spielen keine Rolle. Bei Steuerkategorie K und AE ersetzt die Steuernummer die USt-IdNr. nicht (§ 14a UStG):
  Sie kommt dann auch neben der Steuernummer dazu (`PrintStationeryFactory.Build(..., needsVatId)`).
- **Fußzeile:** höchstens 12 Zeilen je Spalte (`too_many`); mehr ließen auf der Seite keinen Platz für den Beleg.
- **Logo:** Was sich nicht zeichnen lässt, ersetzt der Name der Firma (`LetterFrame.CanDraw`); ein SVG ohne Größe ließ sonst den Rest der Seite leer.
- **Ein PDF nach dem anderen:** Gleichzeitig gezeichnet, verlor etwa jedes 40. PDF den Text hinter den Buchstaben (sieht richtig aus, lässt sich aber
  nicht durchsuchen). `DocumentPdf.Render` zeichnet deshalb nacheinander; wer selbst `GeneratePdf` aufruft, muss das auch tun. Seitenbilder sind frei.
- **Gleichzeitig ausstellen:** Ein Übergang sperrt zuerst die Zeile des Belegs, der zweite bekommt `conflict` und verbraucht keine Nummer;
  zwei erste Belege mit einem neuen Logo warten aufeinander und gelingen beide.
- **Seite des Musterbilds:** `page` kommt nur aus der Adresse (`/doc/File?handler=Preview&page=2`): Razor Pages hat einen eigenen Routenwert `page`,
  der sonst gewinnt. Derselbe Fehler ist in den Listen Personen, Firmen, Benutzer, Import und Sicherung behoben (`ListQuery.Page(Request)`).
