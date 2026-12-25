---
id: E-01
title: Gebrauchtware und Differenzbesteuerung
phase: E
lane: server
repo: MatBiz
size: M
depends: [V-02, V-09]
status: fertig
---

# E-01 · Gebrauchtware und Differenzbesteuerung

## Ziel

Ein Händler führt gebrauchte Ware als das, was sie ist: mit Zustand, als Einzelstück, mit Ankaufbeleg und Ankaufpreis. Verkauft er
sie nach § 25a UStG, zeigt die Rechnung für die Position keine Umsatzsteuer und trägt den Pflichthinweis; die Marge und die darin
enthaltene Steuer stehen für Voranmeldung und DATEV bereit. Generation 2 kannte nur das Kennzeichen und rechnete keine Marge, das
holt dieses Paket nach. Das Modul `used` ist eine Erweiterung; der Kern und das Modul `items` wissen nichts von ihm.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3, 5.2, 5.3; `docs/rebuild/research/01-matbiz-generation-2.md`, Abschnitt 8;
  `docs/rebuild/research/09-erp-markt-und-recht.md`, Abschnitt 2 (§ 25a steht dort nur als ungeprüftes Wissen „[K]").
- Pakete: V-02 (`IItemReader`, `ItemRef`), V-03 (Steuerfall `margin`, `TaxMath.NetOfGross`, `TaxProfile.Rate`), V-04 (`AddDocumentType`,
  `IDocuments`, `IDocumentTypeHandler`, `IDocumentValidator`, `ITaxProfiles`), K-13 (`ILineExtension` mit `LineStage`, `IRecordTabs`,
  `IRecordActions`), V-09 (Ereignisse, `InvoiceEvent`), K-10 (Wertelisten), K-21 (`IImportTarget`).
- Branch `gen2`, Ordner `src/Modules/MatBiz.Modules.Products`: `Data/ProductsDbContext.cs` (Felder `Condition`, `ConditionNote`,
  `SerialNumber`, `IsUnique`, `MarginScheme` an `Product`), `Services/ProductService.cs` (Prüfungen: unbekannter Zustand, Seriennummer
  höchstens 100 Zeichen, Zustandsbeschreibung höchstens 4000, § 25a nur für Waren), `ProductsModule.cs` (Werteliste
  `products.condition`), `Services/Transfer.cs` (Importspalten `condition`, `serialNumber`, `isUnique`, `marginScheme` mit Aliasen).
- Branch `gen2`: `src/Modules/MatBiz.Modules.Invoicing/Services/InvoicingService.cs` (Position mit § 25a: Satz 0, Preis ist Endpreis),
  `tests/MatBiz.Tests/Integration/RetailTests.cs` (zwei Tests, kommen mit), `docs/EINRICHTUNG-HANDEL.md`.

## Umfang

1. Projekt `src/Modules/MatBiz.Used` mit `Models/`, `Data/` (internal: `UsedDbContext : BizDbContext`, Schema `used`, erste Migration),
   `Business/` und `UsedModule : IBizModule`: Id `used`, `Tier = Extension`, Bereich „Ware", `Requires = [items, invoicing]`,
   `Uses = [sales, channels]`, Feature `used`; Rechte, Menü, Einstellungen, Werteliste, Nummernkreis, Belegart, Ereignisse im Manifest.
2. Reine Regel `src/MatBiz.Domain/Used/MarginScheme.cs`: `Compute(salePrice, purchasePrice, ratePercent)` → `MarginResult(Margin,
   MarginNet, MarginVat)`. `Margin` = Verkaufspreis minus Ankaufpreis, mindestens 0; `MarginNet` = `TaxMath.NetOfGross(Margin,
   ratePercent)`; `MarginVat` = `Margin − MarginNet`. Jedes Stück für sich, keine Verrechnung negativer Margen (siehe Hinweise).
3. Werteliste `used.condition` (K-10) mit den Werten aus Generation 2: `neu` Neu, `vorfuehr` Vorführgerät, `b-ware` B-Ware,
   `gebraucht` Gebraucht, `defekt` Defekt / für Bastler.
4. Angaben am Artikel: `UsedItemService` und der Reiter „Gebrauchtware" am Artikel (`IRecordTabs` für `items.item`; der Reiter ist die
   Seite `/used/Item`). Die Prüfungen aus `ProductService` kommen mit; die Angaben gibt es nur für Waren (`ItemRef.Kind`). Grundlage der
   Marge ist `UsedItem.PurchasePrice` (Ankaufpreis des Stücks, nach dem Verkauf gesperrt); der Einkaufspreis aus V-02 ist nur Vorschlag.
5. Ankaufbeleg als Belegart `used.voucher` (`AddDocumentType`): `Direction = Input`, Vorgabe-Steuerfall `input-none`, Nummernkreis
   `used.voucher` mit `AK-{YYYY}-{NNNN}`, `NumberAt.Issued`, `MovesGoods` aus, API-Segment `vouchers`, Zustände `Draft`, `Issued`,
   `Cancelled`; Felder `SellerIsPrivate` und `Declaration`. `VoucherHandler : IDocumentTypeHandler` trägt beim Ausstellen in
   `context.Transaction` je Position Ankaufpreis, Datum und Beleg am Stück ein und veröffentlicht `used.voucher.issued`. Aktion
   „Ankaufbeleg erstellen" am Artikel (`IRecordActions`). Das PDF kommt aus V-07.
6. `UsedLineExtension : ILineExtension` (Id `used.piece`) für die Belegarten des Verkaufs (`sales.quote`, `sales.order` aus V-06,
   `invoicing.invoice` aus V-09): zeigt Zustand und Seriennummer an der Position, lehnt bei
   `LineStage.Commit` ab, wenn ein Einzelstück eine andere Menge als 1 hat (`used_unique_quantity`) oder schon verkauft ist
   (`used_piece_sold`), und druckt „Zustand: … · Seriennummer: …" unter den Positionstext.
7. `UsedDocumentValidator : IDocumentValidator`: Eine Position mit Steuerfall `margin` verlangt einen Artikel mit `MarginScheme`
   (`used_not_margin_item`), einen Ankaufpreis (`used_purchase_price_missing`) und bei `used.requireVoucher` einen ausgestellten
   Ankaufbeleg (`used_voucher_missing`); alle drei sperren das Ausstellen. Ein Artikel mit `MarginScheme` auf einer Position mit
   anderem Steuerfall ergibt nur den Hinweis `used_margin_expected`. Prüfen in V-05 und V-06: Gibt es eine Naht, über die ein Modul
   beim Einfügen eines Artikels den Steuerfall der Position vorschlägt, schlägt `used` dort `margin` vor; sonst wählt ihn ein Mensch,
   und die Lücke wird als Datei mit `status: vorschlag` notiert.
8. `MarginHandler` (`IEventHandler`) für `invoicing.invoice.issued` und `invoicing.creditNote.issued`: liest den Beleg über
   `IDocuments.GetAsync` und schreibt je Position mit Steuerfall `margin` einen Eintrag in `MarginRecord` (Satz: `TaxProfile.Rate` der
   Satzklasse der Position zum Leistungsdatum, Profil aus `ITaxProfiles.ForCompanyAsync()`). Die Rechnung setzt das Einzelstück auf
   `Sold` und veröffentlicht `used.item.sold`; ein Gegenbeleg schreibt den Gegeneintrag und gibt das Stück frei. Idempotent über `LineAppId`.
9. Seiten „Gebrauchtware" (Stücke mit Zustand, Status, Ankaufpreis), „Ankaufbelege" (Liste, Bearbeiten mit den Bausteinen aus V-05)
   und „Margen" (Zeitraum, Summe von Marge und enthaltener Steuer, CSV); dieselben Daten in der API.
10. `IImportTarget` `used.items` (K-21): Artikelnummer, Zustand, Zustandsbeschreibung, Seriennummer, Einzelstück,
    Differenzbesteuerung, Ankaufpreis; Aliase aus `Transfer.cs`. Die Zeile findet ihren Artikel über die Nummer (`IItemReader.SearchAsync`).

### Daten

Schema `used`, Pflichtspalten aus ARCHITECTURE 5.1; Artikel und Belege nur als `AppId` ohne Fremdschlüssel.

- `UsedItem`: `ItemAppId` (eindeutig je Firma), `Condition`, `ConditionNote` (4000), `SerialNumber` (100, Index), `IsUnique`,
  `MarginScheme`, `PurchasePrice`, `PurchaseDate`, `VoucherAppId`, `VoucherNumber`, `Status` (`Available`, `Sold`), `SoldDocumentAppId`.
- `MarginRecord` (nur anfügen; der Kontext verbietet Ändern und Löschen): `DocumentAppId`, `LineAppId` (eindeutig), `ItemAppId`,
  `DocumentNumber`, `DocumentDate`, `SupplyDate`, `Quantity`, `SalePrice`, `PurchasePrice`, `Margin`, `MarginNet`, `MarginVat`,
  `RatePercent`, `IsReversal`. Der Ankaufbeleg liegt im Belegkern (`kernel.Document`), seine beiden Felder in `Fields`.

### Dienste (Business)

- `UsedItemService`: `GetAsync(itemAppId)`, `SaveAsync(itemAppId, UsedItemInput, revision)`, `ListAsync(UsedItemQuery)`.
- `MarginService`: `ListAsync(MarginQuery)`, `TotalsAsync(from, to)`. Ankaufbelege laufen über `IDocuments` (kein eigener Dienst).
- Lese-Verträge in `MatBiz.Contracts/Used`: `IUsedItemReader.FindAsync(itemAppId)` → `UsedItemInfo` (Zustand mit Bezeichnung,
  Zustandsbeschreibung, Seriennummer, Einzelstück, Differenzbesteuerung, Status; ohne Ankaufpreis) und
  `IMarginReader.TotalsAsync(from, to)` → `MarginTotals` (Marge, Netto, Steuer je Satz). Ist das Modul aus, liefert der Kern leer.
- DTOs: `UsedItemDto`, `UsedItemInput`, `UsedItemQuery`, `UsedItemInfo`, `MarginRecordDto`, `MarginQuery`, `MarginTotals`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/used` (Stücke), `/used/Item` (Reiter am Artikel), `/used/Vouchers`, `/used/Vouchers/Edit`, `/used/Margins` |
| API | unter `/api/apps/v1/used`: `GET items`, `GET/PUT items/{itemId}`, `GET margins`, `GET margins/totals`; `vouchers` mit allen Endpunkten aus `DocumentApi.MapDocumentType` (anlegen, ändern, `actions/issue`, Gegenbeleg, PDF) |
| Rechte | `used.read`, `used.write`, `used.voucher` (Ankaufbelege ausstellen), `used.margin` (Ankaufpreis und Marge sehen) |
| Ereignisse | veröffentlicht `used.voucher.issued`, `used.item.sold`; behandelt `invoicing.invoice.issued`, `invoicing.creditNote.issued` |
| Einstellungen | `used.voucherText` (Erklärung des Verkäufers auf dem Ankaufbeleg), `used.requireVoucher` (Vorgabe an) |
| Erweiterungspunkte | `IRecordTabs` und `IRecordActions` am Artikel, `ILineExtension`, `IDocumentValidator`, Belegart `used.voucher`, `IUsedItemReader`, `IMarginReader`, `IImportTarget` |

## Nicht im Umfang

- Der Steuerfall `margin` selbst (Satzregel, Pflichthinweis, Kategorie der E-Rechnung): V-03. Die Marge in der Voranmeldung: S-01. Das
  Erlöskonto im DATEV-Export (Generation 2: `datev.revenueMargin`, Vorgabe 8200): S-02. Beide lesen über `IMarginReader`.
- Seriennummern mit Bestand und Rückverfolgung: E-02; hier bleibt die Seriennummer ein Textfeld am Stück. Bestand und Wareneingang
  des angekauften Stücks: W-01, W-03 (der Ankaufbeleg bucht kein Lager).
- Angebote auf Kanälen und das Beenden eines verkauften Einzelstücks dort: E-03 (liest `IUsedItemReader`). Branche Handel: B-01.

## Fertig, wenn

- [x] `MarginSchemeTests` (Domain): Verkauf 449,00, Ankauf 249,00, 19 % → Marge 200,00, Netto 168,07, Steuer 31,93; Marge ≤ 0 → 0.
- [x] `UsedTests.A_used_single_piece_keeps_its_condition_and_is_sold_under_the_margin_scheme` (Übernahme aus `RetailTests`, über die
      neue API): Angebot → Auftrag → Rechnung behalten den Steuerfall `margin`; Stück 449,00 plus Versand 10,00 zu 19 % ergibt Steuer
      1,90 und brutto 460,90; ein unbekannter Zustand und § 25a an einer Leistung werden abgelehnt.
- [x] `UsedTests.Articles_from_a_spreadsheet_bring_their_condition_and_margin_scheme` (Übernahme aus `RetailTests`, über `used.items`).
- [x] `UsedTests.Issuing_the_invoice_writes_the_margin_and_the_counter_document_reverses_it`: Eintrag, Gegeneintrag, Stück wieder
      `Available`; dasselbe Ereignis zweimal zugestellt ändert nichts.
- [x] `UsedTests.A_voucher_gets_its_number_on_issue_and_sets_the_purchase_price`; ohne Ankaufpreis oder (bei `used.requireVoucher`)
      ohne Ankaufbeleg wird die Rechnung nicht ausgestellt; `…A_single_piece_is_sold_once_and_only_with_quantity_one`.
- [x] `UsedTests.The_purchase_price_is_hidden_without_the_right`: API und Seiten ohne `used.margin` zeigen weder Ankaufpreis noch Marge.
- [x] Das PDF der Rechnung zeigt für die Position keine Steuer, den Hinweis des Steuerfalls und Zustand mit Seriennummer; der
      Ankaufpreis steht nirgends, auch nicht im XML der E-Rechnung.
- [x] Modul aus: Reiter, Seiten und API sind weg (404 `module_off`), `IUsedItemReader` liefert leer, die Daten bleiben; Test dazu.
- [x] Ende zu Ende im Rahmen aus F-06: Ankaufbeleg ausstellen, Stück als Einzelstück kennzeichnen, verkaufen, Marge prüfen; bei 390 px.
- [x] Texte deutsch und englisch (`Resources/Texts/used.de.json`, `used.en.json`), Vertragstest und Ereigniskatalog aktualisiert,
      Architekturtests grün, Build ohne Warnung.

## Hinweise

- Rechtliches: Der Bericht 09 führt § 25a nur als ungeprüftes Wissen („purchase price per item, no VAT shown, the note
  Gebrauchtgegenstände/Sonderregelung"). Die Rechenregel in Schritt 2 (Einzeldifferenz, Satz der Satzklasse, keine Verrechnung
  negativer Margen), die Voraussetzungen des § 25a und die Codes des Steuerfalls `margin` stehen als „zu prüfen" markiert; ein
  Steuerberater prüft sie im Paket S-04, vor M3. Der Agent
  erfindet keine weiteren Regeln (Gesamtdifferenz, Verzicht auf die Differenzbesteuerung); wer sie braucht, legt einen Vorschlag an.
- Entscheidung des Inhabers: ob § 25a einen Ankaufbeleg verlangt. Der Plan nimmt `used.requireVoucher` = an (so setzt es auch B-01).
- Der Hinweistext auf dem Beleg kommt aus dem Steuerfall (V-03); Generation 2 druckte ihn in `…/Invoicing/Areas/invoicing/Pages/
  Print.cshtml`. Kein Modul rechnet Steuer selbst: Die Marge ist eine Regel in `MatBiz.Domain`, das Modul speichert ihr Ergebnis.
- Der Ankaufpreis steht bewusst nicht an der Belegposition (deren Felder stehen in der API des Belegs und im Hash), sondern nur in
  `UsedItem` und `MarginRecord` hinter `used.margin`. `MarginHandler` läuft kurz nach dem Ausstellen (Outbox); zwei Rechnungen über
  dasselbe Stück in dieser Lücke meldet der zweite Eintrag in „Zu erledigen" (K-17).

## Umsetzung (25.12.2026)

- **Modul** `src/Modules/MatBiz.Used`, Menü „Gebrauchtware", „Ankaufbelege", „Margen" im Bereich „Ware". Rechte: `used.read` (Betrachter), `used.write` (Mitarbeiter), `used.margin` und
  `used.voucher` (Leitung). Features heißen `used.items` und `used.margins`, nie wie das Modul.
- **Genau ein Verkauf je Einzelstück:** Verkauf und Marge entstehen nicht erst nach dem Ausstellen, sondern in einem Schritt **in der Transaktion des Belegkerns** (`UsedIssueStep`), unter der Sperre der
  Firma. Von zwei gleichzeitigen Rechnungen gewinnt eine, die andere bleibt Entwurf mit `used_piece_sold`, und keine Nummer geht verloren. Die Ereignisse `invoicing.*.issued` laufen als zweites Netz
  hinterher; doppelt zugestellt ändern sie nichts. „Verkauft" folgt aus den stehenden Verkäufen (`PieceSale`), es gibt kein Kennzeichen, das jemand setzen könnte.
- **Eine Reihenfolge** (`MarginFamily` in `MatBiz.Domain`, geführt von `MarginBook`): Rechnung, Gutschriften und Zahlungen eines Verkaufs werden immer in der Reihenfolge gerechnet, in der sie
  gebucht wurden (`IssuedAt`, `ReceivedPaymentDto.BookedAt`), nie in der, in der ihre Ereignisse ankommen. Vor jeder Gutschrift holt der Schritt die Zahlungen aus `IReceivablesReader.PaymentsOfAsync`
  nach. Gebucht wird je Vorgang und Zeile nur, was noch fehlt; ein zweiter Lauf ändert nichts, und Nachholen ergibt dasselbe wie live.
- **Eine Familie:** Jeder Eintrag in `MarginRecord` ist der Unterschied zwischen dem neuen Stand der Zeile (`MarginScheme.State` aus Menge, Verkaufspreis, Ankaufpreis und Satz der **ursprünglichen**
  Zeile) und dem, was schon gebucht ist. So hebt ein voller Gegenbeleg genau auf, was die Rechnung buchte, auf den Cent, auch nach mehreren Teilgutschriften, in jeder Reihenfolge und wenn der
  Ankaufpreis des Artikels inzwischen ein anderer ist. Der Kontext nimmt nur neue Einträge an, Ändern und Löschen lehnt er ab.
- **Teilgutschrift** geht bei Mengenware. Ein Einzelstück wird nur ganz zurückgenommen; **Preisnachlass ohne Rückgabe** heißt stornieren und neu berechnen. Eine negative Position mit § 25a auf einer
  Rechnung wird abgelehnt.
- **Rückkauf:** Ein neuer Ankaufbeleg schließt den früheren Verkauf ab, das Stück hat dann seinen neuen Ankaufpreis. Wird die alte Rechnung danach storniert, geht nur deren Marge zurück; das Stück bleibt,
  wie es ist, auch wenn es inzwischen wieder verkauft ist.
- **Skonto** auf eine Rechnung mit § 25a mindert den Verkaufspreis und damit die Marge, am Tag der Zahlung, verteilt auf alle dann noch verkauften Zeilen nach ihrem Preis, auch auf solche, deren Marge
  noch fehlt. Wird der Preis nachgetragen, kommt nur deren Anteil dazu. Die Rücknahme der Zahlung bucht genau die gebuchten Anteile zurück. **Zu prüfen.**
- **Ankaufbeleg und Verkauf:** Der Eintrag merkt sich den Beleg, dessen Preis er nahm (`MarginRecord.VoucherAppId`). Solange ein stehender Verkauf darauf beruht, lässt sich der Beleg nicht stornieren, auch
  bei Mengenware. Mengenware mit § 25a hat **einen** Ankaufpreis: Ein Beleg mit einem anderen wird gesperrt (`used_other_price`), dafür legt man einen eigenen Artikel an. Dasselbe gilt andersherum: Ein
  Artikel, dessen stehende Belege verschiedene Preise brachten, lässt sich nicht nachträglich markieren, auch nicht über den Import (`VoucherHandler.OnePriceAsync`; `VoucherLine` kennt Menge und Betrag).
- **Ausfuhr:** Auf einem Beleg mit dem Steuerfall `export`, oder an einer Position, die jemand so stellt, wird `margin` nicht vorgeschlagen; es entsteht keine Marge. **Zu prüfen.**
- **Fremde Währung:** Eine Rechnung mit § 25a gibt es nur in der Währung der Firma; ein Ankaufbeleg ebenso.
- **Angebote, Aufträge, Abos** reservieren nichts. Wer zuerst berechnet, hat verkauft; das zweite Abo oder der zweite Auftrag bekommt beim Ausstellen „schon verkauft". Fehlende Ankaufpreise und
  Belege sind auf Angebot und Auftrag ein Hinweis, auf der Rechnung eine Sperre.
- **Steuerfall:** Es gab keine Naht, über die ein Modul ihn vorschlägt. Neu im Kern: `ILineTaxCaseSource` (`LineTaxCaseSource<T>()` im Manifest). Kommt ein Artikel mit § 25a in eine Position, steht
  dort `margin` und als Preis der Endpreis. Kleinunternehmern wird nichts vorgeschlagen.
- **Papier:** Die Zeile hat statt eines Satzes die Marke „§ 25a" (`tax.mark.margin`, je Land). Ohne andere Zeilen fällt die Steuerspalte weg, und die Marke steht unter der Position. Die Zeile „Netto" entfällt, sobald
  eine solche Position dabei ist: Sie wäre falsch und ließe rechnen. Den Hinweis bringt der Steuerfall aus V-03, in der E-Rechnung Kategorie E mit VATEX-EU-F.
- **Ankaufpreis und Marge** stehen nur in `used.UsedItem`, `used.MarginRecord` und am Ankaufbeleg, den nur lesen darf, wer `used.margin` hat (Liste, Suche, Beleg, API). Position, Ereignis,
  Suche und XML kennen ihn nicht; das Protokoll
  nennt ihn beim Stück nur mit `used.margin` (`[AuditRight]`), beim Ankaufbeleg nie (`AuditPrices = false`). Wer das Recht nicht hat, sieht „Ankaufpreis fehlt" als Sperre, nie den Betrag; Export und Import lassen die Spalte weg oder lehnen sie ab.
- **Modul aus und wieder ein:** `OnEnabledAsync` holt Rechnungen, Gutschriften und Skonti nach, beliebig oft. Als Einzelstück verkauft gilt dabei nur, was nach `UniqueSince` ausgestellt wurde. Zeilen, deren
  Marge nicht zu ermitteln ist (kein Ankaufpreis, kein Artikel, kein Satz, fremde Währung), stehen als Lücke auf „Margen"; wo ein Ankaufpreis hilft, auch unter „Zu erledigen", ein Klick trägt ihn nach. Ist
  die Zeile ganz zurückgenommen, geht die Lücke: bei fremder Währung und fehlendem Satz immer, bei fehlendem Preis nur, wenn die Rücknahme nach Belegdatum, Leistungsdatum und Steuertag im selben Monat
  liegt (sonst fehlt der Betrag in beiden). „Zu erledigen" zählt nur, was der Voranmeldung fehlt. Der
  Satz ist der bei Ausstellung, auch wenn die Firma inzwischen Kleinunternehmer ist. Der Eintrag behält das Datum der Rechnung und kann damit in einem schon gemeldeten Zeitraum liegen.
- **Steuertag:** Jeder Eintrag und jede Lücke trägt den Tag, an dem seine Steuer zählt (`MarginRecord.TaxDay`, dieselbe Regel `TaxDay.OfSale` wie bei den Belegen): die Rechnung nach dem letzten Leistungstag,
  die Gutschrift nach ihrem Datum, der Storno nach der Rechnung, das Skonto nach der Zahlung. Er ist die Vorgabe der Seite „Margen", der API und des Exports; Leistungs- und Belegdatum bleiben wählbar. Nach
  dem Steuertag nennt `Missing` auch ältere Verkäufe ohne Marge, zu denen im Zeitraum eine Gutschrift oder ein Skonto gehört, und keinen, der im selben Zeitraum ganz zurückgenommen ist.
- **In der Voranmeldung (S-01)** stehen je Satz die Marge ohne ihre Steuer und die Steuer darin in den Kennzahlen der steuerpflichtigen Umsätze: 19 % in 81, 7 % in 86, jeder andere Satz in 35 und 36.
  Österreich und die Schweiz haben noch keinen Vordruck, dort steht je Satz eine eigene Zeile, die in der Summe der Steuer mitzählt. Die Zeilen der Belege selbst und ihr Skonto zählen nicht mit. Gerundet
  wird einmal je verkaufter Zeile, wie im Eintrag; alles Weitere sind Summen, deshalb stimmen Voranmeldung und Seite „Margen" auf den Cent. Eine Marge mit Satz 0 steht nirgends.
- **Was fehlt, sagt die Voranmeldung:** Verkäufe ohne Marge (mit Link auf „Margen" für alle, die `used.margin` haben) oder alle Belege nach § 25a, solange das Modul aus ist. Beides hält die Prüfung an wie
  Belege in fremder Währung. Ein nachgetragener Preis zählt am Steuertag der Rechnung; ist der Zeitraum abgeschlossen, erscheint er als Abweichung und führt zu einer berichtigten Voranmeldung.
- **Ausbuchung** einer Rechnung nach § 25a mindert die Marge nicht. Sie wird wie jede andere genannt, wenn Steuer in ihrer Marge steckt oder ihre Marge nicht bekannt ist (`IMarginReader.TaxesOfAsync`).
- **Einzelne Margen in der Voranmeldung** sieht nur, wer `used.margin` hat. Alle anderen sehen unter einer Kennzahl je Satz eine Zeile „n Belege" ohne Nummer, Partner und Link, auch bei abgelegten: Aus Preis
  und Marge ließe sich der Ankaufpreis errechnen. **Bekannte Grenze:** Gibt es im Zeitraum nur einen solchen Verkauf, verrät ihn die Summe.
- **Papier des Ankaufbelegs:** Zustand und Seriennummer an jeder Position, eine einzige Summe ohne Netto und Steuer, Erklärung in der Sprache des Verkäufers (Naht `DocumentFieldDefinition.TextKey`; ein eigener
  Text aus den Einstellungen bleibt, wie er ist). Bezahlt wird sofort: keine Zahlungsbedingung (`DocumentTypeDefinition.HasPaymentTerm`).
- **Export und Import** lesen einander: drei Nachkommastellen schreibt der Export als vier, weil „1.125" sonst tausend hieße; der Import findet einen Artikel in jedem Status (`IItemReader.FindByNumberAsync`).
  Der gemeinsame Leser (`Csv.Parse`) nimmt den Apostroph wieder weg, den der Export vor `-`, `+`, `=` und `@` setzt; das gilt für jeden Import.
- **Abweichung Liste:** `ListAsync(ListRequest)` wie in allen Listen (K-12) statt `UsedItemQuery`.
- **Abweichung Ankaufbeleg:** Kein Gegenbeleg; ein Ankaufbeleg wird storniert und stellt den vorigen Stand des Stücks wieder her, solange es nicht verkauft ist. Der erste Schritt `/used/Vouchers/New`
  fragt nur Verkäufer, Tag und Preis, danach öffnet der Entwurf. Positionen haben ihre eigene Seite.
- **Abweichung Seite:** `/used/ItemEdit` neben `/used/Item`: Der Reiter zeigt, das Formular ist eine eigene Seite. `/used/Gap` trägt einen fehlenden Ankaufpreis nach.
- **Bekannte Grenze:** Die Marge, die der Belegeditor (V-05) neben einer Position zeigt, rechnet mit dem Einkaufspreis des Artikels (V-02), nicht mit dem Ankaufpreis des Stücks.
- **Änderungen im Kern**, alle klein: `DocumentTypeDefinition.DefaultTaxCase` und `AuditPrices`, `ILineTaxCaseSource`, `LineContext.Language`, Zusatzfeld nur zum Lesen (`LineFieldType.Info`), lange Textfelder im
  Belegkopf mehrzeilig, `PrintLine.TaxMark`, `PrintTotals.HasUnstatedTax`, `TaxProfile.CaseMarkKey`, leere Leser für `used`; dazu `HasPaymentTerm`, `DocumentFieldDefinition.Multiline` und `TextKey`,
  `IReceivablesReader.PaymentsOfAsync`, `IItemReader.FindByNumberAsync`. `MatBiz.Rendering` steht auf 0.10.0.
- **Demodaten:** vier Geräte (A-00401 bis A-00404), drei mit Ankaufbeleg; der Technics ist verkauft, dem Dual fehlt der Ankauf noch.

### Zu prüfen (S-04, Steuerberater)

- Einzeldifferenz je Stück, keine Verrechnung negativer Margen, Satz der Satzklasse zum Leistungstag.
- Ob § 25a einen Ankaufbeleg verlangt (`used.requireVoucher`, Vorgabe an) und welche Angaben er braucht; der Text der Erklärung ist ein Vorschlag.
- Skonto als Minderung der Marge am Tag der Zahlung; Forderungsausfall mindert die Marge heute nicht, die Voranmeldung nennt ihn nur.
- Marge und ihre Steuer in den Kennzahlen der steuerpflichtigen Umsätze (81, 86, 35/36), auch ein ermäßigter Satz auf die Marge.
- Österreich: Marge in der Kennzahl der Umsätze ihres Satzes (hinterlegt: 022, 029, 006, 124). Schweiz: Ob das Formular die Marge will oder den ganzen Preis mit dem Ankauf als Abzug.
- Kleinunternehmergrenze: Es zählt, was die Kunden zahlen, nicht die Marge.
- Ausfuhr: Die Steuerbefreiung geht der Differenzbesteuerung vor (§ 25a Abs. 5 UStG nimmt nur die innergemeinschaftliche Lieferung aus); so rechnet das Modul.
- Skonto vor einer Gutschrift: Der Anteil einer später zurückgenommenen Zeile geht mit ihr zurück und wird nicht auf die übrigen verteilt.
- Kleinunternehmer: kein Vorschlag, im Eintrag Satz 0.
- Die Marken für Österreich („§ 24") und die Schweiz („Art. 24a") sowie Kategorie und Code in der E-Rechnung.

### Für die nächsten Pakete

- **S-02:** `IMarginReader` (`MatBiz.Contracts/Used/UsedReaders.cs`) kommt aus dem Kern und ist immer da; `Available` ist aus, solange das Modul aus ist. In den Steuerzeilen der Belege steht der volle
  Verkaufspreis unter `margin` mit Steuer 0. `EntriesAsync(from, to, TaxDay)` liefert Marge, Netto und Steuer je Vorgang mit Belegart, Nummer und Beleg, genau die Einträge der Voranmeldung; ihre Summe ist
  `TotalsAsync`. Ist `Missing` nicht leer oder `Available` aus, ist der Zeitraum unvollständig. Der Leser prüft kein Recht: Einzelne Ankaufpreise zeigt nur, wer `used.margin` hat.
- **X-04:** Die Kennzahlen für Österreich stehen am Steuerfall `margin`, sobald es einen Vordruck gibt; für die Schweiz fehlen sie.
- **E-03, B-01:** `IUsedItemReader.FindManyAsync` sagt Zustand, Seriennummer und ob ein Stück verkauft ist, nie den Preis; `used.item.sold` meldet den Verkauf. B-01 schaltet `used` ein und setzt `used.requireVoucher`.
