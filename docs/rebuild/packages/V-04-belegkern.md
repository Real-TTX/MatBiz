---
id: V-04
title: Belegkern
phase: V
lane: server
repo: MatBiz
size: L
depends: [V-03, K-08, K-14]
status: fertig
---

# V-04 · Belegkern

## Ziel

Angebot, Auftrag, Lieferschein, Rechnung, Gutschrift, Bestellung und Eingangsrechnung werden Belegarten auf einem gemeinsamen Kern: ein
Modell mit Positionen, eine Rechnung der Summen, ein Weg zum Festschreiben. Ein Modul meldet seine Belegart mit Zuständen an und
bekommt dafür Momentaufnahme, Nummer in derselben Transaktion, Unveränderlichkeit mit Hash, Gegenbeleg und Belegkette, auch in Teilen.
Die Regeln liegen rein in `MatBiz.Domain` (auch der Desktop-Client rechnet damit), die Ablage im Kern.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.3, 5.1, 5.2, 5.5; `docs/rebuild/README.md`, Entscheidung 2;
  `docs/rebuild/research/06-matbill-und-rechnungscode.md`, Abschnitt 2; Paket V-03 (`TaxEngine`, `TaxMath`, `TaxDecision`, `PriceMode`).
- Was K-01, K-02, K-08 und K-14 auf `next` hinterlassen haben: `BizDbContext` und der Kontext des Kerns, Stammdaten der Firma,
  der Nummerndienst (Aufruf in der Transaktion des Aufrufers), der Audit-Eintrag.
- Branch `gen2`: `src/Modules/MatBiz.Modules.Invoicing/Services/InvoicingService.cs` (`IssueAsync`, `Fix`, `CancelAsync`: Nummer erst
  beim Ausstellen, Gutschrift mit negierten Mengen), `src/Modules/MatBiz.Modules.Sales/Services/SalesService.cs` (`LineNet`, `Totals`,
  `CreateOrderAsync`: Kopie von Kopf und Positionen), `tests/MatBiz.Tests/Platform/SalesRulesTests.cs`,
  `tests/MatBiz.Tests/Integration/InvoicingTests.cs` (`A_credit_note_cancels_an_invoice_and_numbers_never_have_gaps`).
- MatBill, `origin/dev` (nur lesen): `src/MatBill.Domain/Billing/InvoiceMath.cs`, `Amount.cs`; `src/MatBill/Services/NumberService.cs`
  (Kommentar zur Nummer in der Transaktion); `tests/MatBill.Tests/Integration/FinanceTests.cs`
  (`Cancelling_writes_a_cancellation_invoice_with_its_own_number_and_negative_amounts`).
- Mockup `docs/rebuild/mockups/png/04-beleg.png`: Die Summen dort sind ein Testfall dieses Pakets.

## Umfang

**Sitzung 1: Regeln in `MatBiz.Domain/Documents/` (rein, mit Tests in `tests/MatBiz.Domain.Tests/Documents/`).**

1. `MatBiz.Domain` referenziert das Paket `MatBill.Domain` 1.0.0 unverändert (Paketquelle aus F-02; steht die Referenz noch nicht im
   Projekt, trägt dieses Paket sie ein). Genutzt
   werden `InvoiceMath.Round`, `InvoiceMath.DueDate` und `Amount`; `InvoiceMath.Totals` kennt weder Rabatt noch Steuerfall und bleibt
   Vergleichswert im Test.
2. `DocumentMath.LineAmount(quantity, unitPrice, discountPercent)` = `Round(quantity × unitPrice × (100 − discountPercent) / 100)`
   (Formel aus Generation 2). Der Betrag ist netto oder brutto, je nach `PriceMode` des Belegs. Textpositionen haben keinen Betrag.
3. `DocumentMath.Totals(lines, priceMode, discount)` → `DocumentTotals(LinesTotal, Discount, Net, Tax, Gross, TaxLines)`:
   a) Positionsbeträge je Gruppe (`CaseKey`, `Percent`) summieren. b) Belegrabatt je Gruppe abziehen: bei `DiscountPercent`
   `Round(Summe × Prozent / 100)`; bei `DiscountAmount` `Round(Betrag × Summe / Gesamtsumme)`, die Gruppe mit der größten Summe bekommt
   den Rest, damit die Teile genau den Betrag ergeben. c) `TaxMath.Breakdown` über die verminderten Summen: Steuer einmal je Gruppe.
   d) `Net`, `Tax`, `Gross` sind die Summen der Steuerzeilen. Je Beleg gilt nur eine der beiden Rabattformen.
4. `CashDiscount.Of(gross, percent, days, documentDate)` → `Amount` = `Round(gross × percent / 100)`, `Payable`, `Until`. Die
   Fälligkeit ist `InvoiceMath.DueDate(documentDate, paymentTermDays)`.
5. `DocumentFlow`: prüft die Zustände und Übergänge einer Belegart (jeder Zustand hat eine Phase, genau ein Anfangszustand, jede
   Aktion eindeutig je Ausgangszustand, höchstens ein Übergang mit `Effect.Issue` je Weg) und nennt die erlaubten Aktionen eines Zustands.
6. `DocumentHash.Compute(content)`: SHA-256 als 64 Zeichen Hex über eine feste Textform des festgeschriebenen Belegs (UTF-8, Felder in
   fester Reihenfolge, Beträge mit 2, Mengen mit 3, Preise mit 4 Nachkommastellen in invarianter Schreibweise, Datum ISO): Firma,
   Belegart, Art, Nummer, Daten, alle Momentaufnahmen, Texte, Felder, Positionen mit Steuerentscheidung, Steuerzeilen, Summen.

**Sitzung 2: Ablage und Entwürfe in `MatBiz.Kernel/Documents/`, DTOs in `MatBiz.Contracts/Documents/`.**

7. Tabellen und Migration im Kontext des Kerns (unten). `DocumentTypeDefinition` und `services.AddDocumentType(definition)`; das
   Register kennt nur Belegarten eingeschalteter Module (prüfen: hat das Manifest aus K-05 einen Eintrag für Belegarten, ruft er dasselbe).
8. `ITaxProfiles.ForCompanyAsync()` liefert das Profil zum Land der Firma (Vorgabe `DE`) und legt die Daten aller `ITaxProfileSource`
   darüber (S-01 liefert später eine). Aus Firma und Momentaufnahme des Kontakts entsteht die `TaxSituation`.
9. `IDocuments`: Entwurf anlegen (die Nummer gleich dabei bei `NumberAt.Created`), ändern (ganzer Beleg, `revision`), löschen, lesen,
   auflisten, `CalculateAsync` ohne Speichern. Bei jedem Speichern: Steuerfall je Position (eigener, sonst der des Kopfes; fehlt der,
   `TaxEngine.Suggest`), `TaxEngine.Decide` zum Leistungsdatum (sonst Belegdatum, sonst heute aus der Uhr des `Actor`), Summen, Hinweise
   der Steuerfälle, `ILineExtensions.ValidateAllAsync` (K-13, `LineStage.Draft`) über die Positionen, Liste der Probleme. Die Daten der
   Positionserweiterungen liegen je Erweiterungs-Id in `DocumentLine.Extensions`. Ein Entwurf darf Probleme haben; er wird trotzdem
   gespeichert. Das Löschen eines Entwurfs schreibt das Ereignis `kernel.document.deleted` (`TypeId`, `AppId`, `Number` falls vergeben;
   Präfix `kernel` wie alle Kernereignisse, K-07; gelöscht werden nur Entwürfe) in die Outbox, damit Module ihre Vormerkungen lösen.
10. Wächter im Kontext des Kerns: Hat ein Beleg die Phase `Issued` oder `Cancelled`, dürfen sich nur `State`, `Phase`, `StateChangedAt`,
    `StateReason`, `FirstSentDate`, `LastSentDate`, `Revision` und die Audit-Spalten ändern (Zustandsfelder, nicht im Hash); seine Positionen lassen sich weder ändern noch ergänzen noch löschen;
    Soft-Delete ist verboten. Ein Verstoß bricht `SaveChanges` ab. Die Dienste lehnen vorher mit `document_issued` ab.

**Sitzung 3: Festschreiben, Gegenbeleg, Kette, API.**

11. `TransitionAsync` mit `Effect.Issue`, in einer Transaktion: Revision und Phase prüfen, mindestens eine Artikelposition, Kontakt und
    Anschrift, `TaxEngine.Check`, `ILineExtensions.ValidateAllAsync` mit `LineStage.Commit` und alle `IDocumentValidator` ohne Problem;
    neu rechnen; Momentaufnahme der Firma (`Seller`); Nummer aus dem Nummerndienst zum Belegdatum (bei `NumberAt.Issued`, lückenlos); `IssuedAt`, `IssuedBy`, Zustand, `ContentHash`; dann alle
    `IDocumentIssueStep` und der `IDocumentTypeHandler`; speichern mit Audit-Eintrag. Scheitert ein Schritt, gibt es keine Nummer.
12. Gegenbeleg `CreateCounterAsync`: nur für festgeschriebene Belege der Art `Regular`. Ohne Positionsliste entsteht ein Entwurf der
    Art `Cancellation` mit allen Positionen, negierten Mengen, unveränderter Steuerentscheidung und negiertem Belegrabatt; mit
    Positionsliste die Art `Correction` (Teilmengen, `DiscountAmount` wird nicht übernommen). Je Position gilt: Summe der Gegenmengen
    höchstens die Menge des Originals (`quantity_exceeds_open`). Ist alles gegengebucht und der Gegenbeleg festgeschrieben, bekommt das
    Original die Phase `Cancelled` und den `CancelledState` seiner Belegart.
13. Nachfolger `CreateSuccessorAsync`: Die Zielart nennt die erlaubten Vorgänger (`Predecessors`). Quellen sind festgeschrieben und
    nicht storniert, gehören zu derselben Firma, demselben Kontakt, Preismodus und Steuerfall (`sources_differ`). Kopiert werden
    Momentaufnahme, Bedingungen, Bezug und die Positionen mit offener Menge; jede Position trägt `SourceLineAppId`. Den Zustand der
    Quelle ändert der Kern nicht, das tut der Handler der Belegart.
14. `OpenQuantitiesAsync(appId, targetTypeId)`: je Position `Quantity`, `Taken` (Mengen auf festgeschriebenen, nicht stornierten Belegen
    der Zielart, deren Positionen über `SourceLineAppId` direkt oder über Zwischenbelege auf diese Position zurückgehen, abzüglich
    Gegenbelege), `Drafted` (dasselbe auf Entwürfen) und `Open`: der kleinste Rest entlang der Position und ihrer Vorgänger. So wird
    eine Menge nie zweimal übernommen, gleich auf welcher Stufe der Kette sie genommen wurde. `ChainAsync` liefert Vorgänger,
    Nachfolger und Gegenbelege mit Art, Nummer, Zustand, Datum und Brutto.
15. `DocumentApi.MapDocumentType(group, typeId)` in `src/MatBiz.Web/Api/Kernel/DocumentApi.cs` (unten) und die Testbelegart
    `test.note` im Testprojekt, an der alle Tests dieses Pakets laufen. Texte in `doc.de.json` und `doc.en.json` (nicht `documents.*`: so heißt das Modul Dokumente).

### Daten

Schema `kernel`, alle Entitäten `internal`, Spalten aus ARCHITECTURE 5.1. Mengen `numeric(14,3)`, Preise `numeric(18,4)`, Prozente
`numeric(5,2)`, Beträge `numeric(18,2)`. Verweise auf Kontakt und Artikel sind `AppId` ohne Fremdschlüssel.

| Tabelle | Wichtige Spalten |
|---|---|
| `Document` | `TypeId`, `Kind` (Regular, Cancellation, Correction), `Phase` (Draft, Issued, Cancelled), `State`, `StateChangedAt`, `StateReason`, `Number`, `NumberRange`, `DocumentDate`, `SupplyDate`, `SupplyDateTo`, `DueDate`, `ValidUntil`, `ContactAppId`, `Contact` (jsonb: Nummer, Name, Zusatz, Ansprechperson, E-Mail, Land, `IsBusiness`, `VatId`, `TaxNumber`, `BuyerReference`, `InvoiceEmail`, Sprache), `BillingAddress`, `ShippingAddress` (jsonb), `Seller` (jsonb, ab dem Festschreiben), `Currency`, `PriceMode`, `TaxCase`, `ExemptionReason`, `DiscountPercent`, `DiscountAmount`, `DiscountLabel`, `PaymentTermDays`, `CashDiscountPercent`, `CashDiscountDays`, `Reference`, `Subject`, `IntroText`, `ClosingText`, `Language`, `Fields` (jsonb), `LinesTotal`, `DiscountTotal`, `NetTotal`, `TaxTotal`, `GrossTotal`, `TaxLines` (jsonb), `CounterOfAppId`, `IssuedAt`, `IssuedBy`, `ContentHash`, `FirstSentDate`, `LastSentDate` (Zustandsfelder, nach dem Festschreiben änderbar) |
| `DocumentLine` | `DocumentId`, `Position`, `Kind` (Item, Text), `ItemAppId`, `ItemNumber`, `Name`, `Description`, `Quantity`, `Unit`, `UnitPrice`, `DiscountPercent`, `TaxCase`, `RateClass`, `TaxPercent`, `TaxCategory`, `Amount`, `SourceLineAppId`, `Fields` (jsonb), `Extensions` (jsonb, Daten je Erweiterungs-Id aus K-13) |
| `DocumentLink` | `FromDocumentId`, `ToDocumentId`, `Kind` (Successor, Counter); eindeutig über alle drei |
| `PaymentTerm` | `Name`, `NetDays`, `CashDiscountPercent`, `CashDiscountDays`, `IsDefault`, `SortOrder` |

Eindeutig je Firma: (`NumberRange`, `Number`), wo `Number` gesetzt ist. Index auf (`CompanyId`, `TypeId`, `State`, `DocumentDate`),
(`CompanyId`, `ContactAppId`) und `DocumentLine.SourceLineAppId`.

### Dienste (Business)

- `IDocuments`: `TypesAsync()`, `ListAsync(DocumentQuery)` → `DocumentPage`, `GetAsync(appId)`, `CreateAsync(typeId, DocumentInput)`,
  `UpdateAsync(appId, DocumentInput, revision)`, `DeleteDraftAsync(appId, revision)`, `CalculateAsync(typeId, DocumentInput)`,
  `TransitionAsync(appId, action, revision, reason = null)`, `CreateCounterAsync(appId, CounterInput)`,
  `CreateSuccessorAsync(SuccessorInput)`, `ChainAsync(appId)`, `OpenQuantitiesAsync(appId, targetTypeId)`, `VerifyAsync(appId)`.
  Jede Methode prüft das Recht der Belegart am `Actor` und ob das Modul der Belegart an ist (`module_off`).
- `DocumentTypeDefinition`: `Id` (`<modul>.<name>`), `ModuleId`, `ApiSegment`, `NameKey`, `TitleKey`, `Direction` (`TaxDirection`),
  `ContactRole`, `NumberRange`, `DefaultPattern`, `NumberAt` (Created, Issued), `ShowPrices`, `MovesGoods`, `States`
  (`Key`, `Phase`, `LabelKey`, `Tone`), `Transitions` (`Action`, `From`, `To`, `Effect` None/Issue/Cancel, `RequiresReason`,
  `Permission`), `CancelledState`, `Predecessors`, `CounterTypeId` (leer: dieselbe Art), `Fields` und `LineFields`
  (`Key`, `Type`, `Required`, `LabelKey`), `Facts` (Schlüssel der Angaben im Kopf des Papiers), `ReadPermission`, `WritePermission`,
  `IssuePermission`, `DeletePermission`.
- Nähte für Module: `IDocumentValidator.ValidateAsync(context)` (fügt Probleme hinzu; läuft beim Speichern und Festschreiben, nur für
  eingeschaltete Module), `IDocumentTypeHandler.OnTransitionAsync(context)` (einer je Belegart; `context.Publish(type, payload)`
  schreibt das Ereignis in derselben Transaktion in die Outbox, `context.Transaction` für eigene Tabellen des Moduls),
  `IDocumentIssueStep.OnIssuingAsync(DocumentIssueContext, ct)` (für alle Belegarten; V-07 und V-08 hängen PDF und XML daran).
- `IContactUsage` (Vertrag aus V-01): `LastUsedAsync(contactAppId)` → Datum des jüngsten festgeschriebenen Belegs mit diesem Kontakt;
  V-01 sperrt damit Kontakte in der Aufbewahrungsfrist, statt sie zu löschen.
- `IDocuments.SetSentDatesAsync(appId, sentAt)` setzt `FirstSentDate` (nur beim ersten Mal) und `LastSentDate`, auch nach dem Festschreiben (V-11).
- `IPaymentTerms`: `ListAsync()`, `SaveAsync(PaymentTermInput, revision)`, `DeleteAsync(appId)`; angelegt werden „Sofort", „14 Tage
  netto", „30 Tage netto" und „14 Tage netto, 2 % Skonto in 7 Tagen".
- DTOs: `DocumentDto` (Kopf, `Lines`, `Totals`, `Notes`, `Problems`, `Actions`), `DocumentLineDto`, `DocumentTotalsDto`,
  `DocumentInput`, `DocumentLineInput` (`AppId` hält die Identität einer Position), `DocumentPartyDto`, `DocumentAddressDto`,
  `DocumentListItem`, `DocumentQuery`, `DocumentPage`, `DocumentChainDto`, `DocumentOpenQuantity`, `CounterInput`, `SuccessorInput`,
  `DocumentTypeDto`, `DocumentProblemDto(Code, Field, LineAppId, Blocking)`, `PaymentTermDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | keine (V-05) |
| API | je Belegart unter `/api/apps/v1/<modul>/<segment>`: `GET`, `POST`, `POST calculate`, `GET/PUT/DELETE {appId}`, `POST {appId}/actions/{action}`, `POST {appId}/counter`, `POST from` (Nachfolger), `GET {appId}/chain`, `GET {appId}/open-quantities?target=`; dazu `GET/PUT/DELETE /api/apps/v1/payment-terms` |
| Rechte | die der Belegart; Zahlungsbedingungen: das Recht, die Firma zu verwalten (prüfen: Name aus K-02) |
| Ereignisse | veröffentlicht `kernel.document.deleted` (Entwurf gelöscht); sonst veröffentlicht die Belegart ihre über `context.Publish` |
| Einstellungen | keine |
| Erweiterungspunkte | `AddDocumentType`, `IDocumentValidator`, `IDocumentTypeHandler`, `IDocumentIssueStep`, `ITaxProfileSource` |

## Nicht im Umfang

- Seiten, Editor, Verwaltung der Zahlungsbedingungen im Web: V-05. Belegarten selbst: V-06 (Angebot, Auftrag), V-09 (Rechnung,
  Gutschrift), W-02, W-03, W-04. PDF und abgelegte Dateien am Beleg (`kernel.DocumentArtifact`): V-07. E-Rechnung: V-08.
- Zahlungen, offene Posten, Skonto bei Zahlung mit Korrektur der Steuer: V-10. Versand: V-11. Periodensperre und Prüfer-Export: S-03.
- Abschlags- und Schlussrechnung: E-07. Fremdwährung mit Kurs, Alternativ- und Bedarfspositionen, Zwischensummen: nicht geplant; bei
  Bedarf Datei mit `status: vorschlag`. Rundung auf 0,05 CHF: X-04.
- Änderungen an `MatBill.Domain` im Repo MatBill: kein Teil dieses Pakets (siehe Hinweise).

## Fertig, wenn

- [ ] `DocumentMathTests`: `A_line_is_quantity_times_price_less_discount_rounded_to_cents` (2 × 12,99 → 25,98; mit 10 % → 23,38;
      1 × 0,325 → 0,33); `The_quote_of_the_mockup_adds_up` (Positionen 712,00, 649,00, 136,00, 840,00, 2040,00, 1123,20 zu 19 %,
      `DiscountAmount` 54,82 → `LinesTotal` 5500,20, Netto 5445,38, Steuer 1034,62, Brutto 6480,00).
- [ ] `A_percent_discount_reduces_every_tax_group` (100,00 zu 19 % und 50,00 zu 7 %, 10 % → Steuer 17,10 und 3,15, Brutto 155,25);
      `An_amount_discount_is_spread_and_the_largest_group_takes_the_rest` (dieselben Positionen, 10,00 → Rabatt 6,67 und 3,33, Steuer
      17,73 und 3,27, Netto 140,00, Brutto 161,00); `Gross_prices_keep_the_gross_total` (119,00 zu 19 % und 10,70 zu 7 % brutto →
      Netto 110,00, Steuer 19,70, Brutto 129,70); `Without_discount_the_totals_equal_InvoiceMath`.
- [ ] `Cash_discount_and_due_date`: Brutto 6480,00, 2 % in 7 Tagen, 14 Tage netto, Datum 2026-12-11 → Skonto 129,60, zahlbar 6350,40
      bis 2026-12-18, fällig 2026-12-25. `DocumentHashTests.The_hash_is_stable_and_changes_with_every_field`; `DocumentFlowTests`.
- [ ] `DocumentDraftTests`: anlegen, ändern, löschen; alte `revision` ergibt `409` mit dem aktuellen Stand; ein Entwurf mit
      `tax_buyer_vat_id_missing` wird gespeichert und nennt das Problem; der Beleg einer anderen Firma ist unsichtbar; ein gelöschter
      Entwurf schreibt `kernel.document.deleted` in die Outbox; eine Test-Erweiterung lässt im Entwurf durch, was sie beim Festschreiben
      ablehnt, und ihre Daten liegen unter ihrer Id; `FirstSentDate` und `LastSentDate` lassen sich nach dem Festschreiben setzen.
- [ ] `DocumentIssueTests.Issuing_takes_the_number_in_the_same_transaction`: zwei gleichzeitige Festschreibungen ergeben zwei
      aufeinanderfolgende Nummern; wirft ein `IDocumentIssueStep`, bleibt der Beleg Entwurf und die nächste Nummer ist dieselbe.
- [ ] `An_issued_document_never_changes`: Dienst antwortet `document_issued`; eine Änderung an Kopf oder Position direkt über den
      Kontext bricht `SaveChanges` ab; `VerifyAsync` meldet eine per SQL geänderte Zeile.
- [ ] `The_snapshot_survives_changes_of_company_and_contact`; `Issuing_is_refused_while_problems_block` (ohne Position, ohne Anschrift,
      `tax_rate_missing`).
- [ ] `DocumentCounterTests`: `A_full_counter_document_negates_every_total_and_cancels_the_original` (aus Generation 2 übernommen, mit
      lückenlosen Nummern); `A_partial_counter_document_cannot_exceed_the_original`.
- [ ] `DocumentChainTests.A_successor_takes_open_quantities_and_never_more`: 10 Stück, Nachfolger über 4 und 6, danach offen 0; über
      eine Zwischenart genommen zählt ebenso; `The_chain_lists_predecessors_successors_and_counter_documents`.
- [ ] `A_type_of_a_switched_off_module_answers_module_off`; API-Test und Vertragstest für `test.note` (siehe Hinweise zu K-16).
- [ ] Architekturtest ergänzt: Nur `MatBiz.Kernel` kennt die Entitäten `Document*`; Texte deutsch und englisch, Build ohne Warnung.

## Hinweise

- Entscheidung des Inhabers (README, Entscheidung 2): Rechenregeln werden mit MatBill geteilt. Der Plan rechnet damit, dass MatBiz
  `MatBill.Domain` 1.0.0 als Paket unverändert nutzt und alles Neue (Rabatt, Brutto, Steuerfälle, Skonto) in `MatBiz.Domain` liegt;
  niemand ändert das Repo MatBill.
- Nummer beim Anlegen oder beim Festschreiben: Steuerlich relevante Belege (Rechnung, Gutschrift, Storno und Korrektur, Lieferschein,
  wenn so eingestellt) bekommen ihre Nummer beim Festschreiben, lückenlos (`NumberAt.Issued`, die Vorgabe). `NumberAt.Created` gibt es
  für Angebot und Auftrag (Generation 2 und das Mockup zeigen dort Entwürfe mit Nummer, „AN-2026-0193, Entwurf"); ein gelöschter
  Entwurf lässt dann eine Lücke.
- Felder einer Belegart (`Fields`, `LineFields`) liegen als jsonb am Beleg, werden mit festgeschrieben und gehen in den Hash. Eigene
  Tabellen eines Moduls verweisen über `DocumentAppId` und schreiben in `IDocumentTypeHandler` mit `context.Transaction`.
- Ein Modul legt einen Beleg einer fremden Belegart über `IDocuments.CreateAsync` oder `CreateSuccessorAsync` an (Rechnungsentwurf
  aus Service, Abo, Lieferschein); es referenziert dafür kein anderes Modul. Die Regeln der Zielart greifen über deren Validator.
- K-04, K-05 und K-16 sind mit M1 fertig: Rechte prüft das Paket an der Schnittstelle des `Actor`, das Modul über das Register, und
  `DocumentApi` bekommt seinen API- und Vertragstest hier. Aktionen laufen nur über `POST {appId}/actions/{action}`; welche erlaubt
  sind, steht in `DocumentDto.Actions`. Eigene Pfade wie `/issue` gibt es nicht.
- Kontakt und Artikel kommen als Werte in `DocumentInput`; der Kern fragt weder `IContactReader` noch `IItemReader` (das tut V-05).
- Der Hash sichert den einzelnen Beleg. Eine Verkettung der Hashes über den Nummernkreis ist nicht gefordert; S-03 kann sie ergänzen.

## Umsetzung (22.12.2026)

- **Domain** (`MatBiz.Domain` 0.7.0, `Documents/`): `DocumentMath` (`LineAmount`, `Totals` mit `DocumentAmount`/`DocumentDiscount`,
  `DueDate`), `CashDiscount.Of`, `DocumentFlow` mit `DocumentState`/`DocumentTransition` (Anfangszustand = der eine Zustand der Phase
  `Draft`; `Issue` nur Draft → Issued, `Cancel` nur Issued → Cancelled, ohne Effekt bleibt die Phase; daraus folgt „höchstens ein Issue je
  Weg"), `DocumentHash` (Textform `matbiz-document-1`, JSON kanonisch: Schlüssel sortiert, `null` weg, Zahlen als Dezimal). Die Enums
  (`DocumentKind`, `DocumentPhase`, `DocumentEffect`, `NumberAt`, `DocumentLineKind`, `DocumentLinkKind`, `DocumentTone`) liegen in der
  Domain, damit Contracts und Desktop sie teilen. Beim Betragsrabatt nimmt bei gleicher Summe die Gruppe mit dem höheren Satz den Rest.
- **Belegart anmelden:** Statt `services.AddDocumentType` ist es der Eintrag im Manifest aus K-05 (der `ModuleBuilder` sah ihn vor):
  `module.DocumentType(definition)` bzw. `DocumentType<THandler>(definition)`, dazu `DocumentValidator<T>()`, `DocumentIssueStep<T>()`,
  `TaxProfileSource<T>()`. So gilt alles nur, solange das Modul an ist. `DocumentType` meldet den Nummernkreis mit an (Bezeichnung =
  `NameKey`), wenn das Modul ihn nicht selbst meldet. `IDocumentTypes` prüft beim ersten Gebrauch alle Belegarten (Präfix, Segment,
  Zustände, Vorgänger und Gegenbelegart vorhanden) und wirft sonst.
- **Ablage:** `kernel.Document` (Datensatzart `kernel.document`), `DocumentLine` (`IAuditChild`, nicht im Änderungsprotokoll),
  `DocumentLink` (echt gelöscht, mit Fremdschlüsseln im Schema `kernel`), `PaymentTerm` (`kernel.paymentTerm`); Migration `Documents`.
  Zusätzlich zur Tabelle im Paket: `Document.ContactName` (aus der Momentaufnahme, für Liste und Suche), an der Position `TaxCaseOwn`
  (Steuerfall der Position selbst, sonst folgt sie dem Kopf; `DocumentLineDto.OwnTaxCase` zum Zurückschicken), `TaxExemptionCode`,
  `TaxNoteKey`, `TaxSelfAssessed` (die ganze `TaxDecision` als Momentaufnahme). Eingaben werden auf die Stellen der Spalten gerundet
  (Menge 3, Preis 4, Prozent 2), damit der Hash vor und nach dem Speichern gleich ist.
- **Wächter:** `KernelDbContext.SaveChangesAsync` ruft `DocumentGuard.CheckAsync` vor jedem Speichern (Code `document_issued`).
- **Dienste:** `IDocuments` (wie im Paket, dazu `SetSentDatesAsync`, `VerifyAsync` → `DocumentVerificationDto`), `IPaymentTerms`
  (Lesen jedes Mitglied, Ändern `kernel.company.manage`; die vier Vorgaben entstehen beim ersten Lesen in der Sprache der Firma),
  `ITaxProfiles` (`ForCompanyAsync`, `SituationAsync`), `IContactUsage` (`MatBiz.Contracts/Contacts`, Datum des jüngsten festgeschriebenen
  Belegs, auch wenn er später storniert wurde; V-01 legt die Schnittstelle evtl. gleich an: beim Zusammenführen eine von beiden behalten). Kontakt und Artikel
  kommen als Werte; die Art der Leistung (Ware/Dienstleistung) für `TaxEngine.Suggest` ist vorerst immer `Goods` (es gibt kein Feld dafür).
- **Probleme:** `DocumentProblemDto` trägt zusätzlich `Text` (in der Sprache der Person). Codes des Kerns: `lines_missing`,
  `line_name_missing`, `contact_missing`, `address_missing` (Ort der Rechnungsanschrift), `field_required`, `field_invalid`,
  `tax_line_only`, `quantity_exceeds_open`, `counter_line_unknown`, `source_cancelled`, dazu alle `tax_*` der Engine und `ext.<Id>.<Key>` der Erweiterungen;
  Texte `doc.Problem.<code>` (Test `Every_problem_of_a_document_has_its_text`). Festschreiben mit blockierenden Problemen wirft
  `DocumentProblemsException` (`document_problems`, mit der Liste).
- **Gegenbeleg:** ohne Positionen eine Stornierung der noch offenen Mengen, mit Positionen eine Korrektur; offen = Menge − Gegenmengen
  aller nicht stornierten Gegenbelege (auch Entwürfe). Leistungsdatum wie das Original. Ist jede Menge genau zurückgenommen, wird das
  Original `Cancelled` und sein Handler hört die Aktion `counter`.
- **Nachfolger/offene Mengen:** Wie im Paket; Entwürfe anderer Nachfolger zählen mit (`Drafted`), damit nichts doppelt übernommen wird.
  Kopiert werden Kopf (Kontakt, Anschriften, Währung, Preismodus, Steuerfall, Bedingungen, Texte), Rabatt, Leistungsdatum und die Felder,
  die die Zielart kennt.
- **Entscheidungen aus der Prüfung (R-01, 22.12.2026):**
  - Negative Mengen (Abzug, Rückware) bleiben erlaubt; Gegenbeleg, Nachfolger und `open` rechnen mit dem Vorzeichen der Position. In
    `CounterLineInput` und `SuccessorLineInput` meinen 1 und −1 bei einem Abzug dasselbe Stück.
  - Der ganze Beleg zählt: was eine Position nimmt, fehlt der nächsten an derselben Position und an allen davor in der Kette.
  - Ist der Ursprungsbeleg inzwischen storniert, blockiert `source_cancelled` Entwurf und Festschreiben. Ein Gegenbeleg senkt die offene
    Menge an seinem Beleg; für die Belege dahinter zählt das Größere aus dem, was nach ihm übrig ist, und dem, was davor festgeschriebene
    Belege anderer Arten davon halten, abzüglich des Berechneten und nie mehr als die Menge der Position. Was geliefert ist, wird also
    berechnet, auch wenn der Rest des Auftrags danach storniert wird, aber kein Stück zweimal: von 10 Stück 4 weitergeführt und 6
    zurückgenommen, dann sind es über beide Wege zusammen 4.
  - Ein Auftrag, der berechnet ist, darf zurückgenommen und neu geschrieben werden. Der neue Auftrag über dieselben Stücke hat zum Berechnen
    nur offen, was noch nicht berechnet ist: nach 10 von 10 nichts, nach 4 von 10 noch 6, ebenso nach Lieferungen aus dem ersten Auftrag.
  - Ein Entwurf mit falschem Vorzeichen (von Hand geändert) nimmt nichts und gibt nichts zurück; er öffnet also keine Menge.
  - Ein festgeschriebener Gegenbeleg ist endgültig: Ein Übergang mit `DocumentEffect.Cancel` wird an ihm nicht angeboten und mit
    `action_not_allowed` abgelehnt, was immer der Ablauf der Belegart sagt. Sonst wären nach 10 bestellt, 10 geliefert, 4 korrigiert und 4 neu
    geliefert mit dem Storno der Korrektur 14 von 10 geliefert. Einen Irrtum berichtigt ein neuer Beleg; Entwürfe löscht man wie bisher.
  - Ein Gegenbeleg behält Käufer samt Rechnungs- und Lieferanschrift, Währung, Preismodus, Steuerfall, Rabatt und Preise des Originals, gleich was der Client schickt, und
    wird nicht gegen den heutigen Steuerstatus der Firma geprüft. Er nimmt Mengen zurück und ändert nie einen Preis; für einen anderen
    Preis storniert man und schreibt neu. Die Leitweg-ID darf man ändern; nennt der Client keine, bleibt die des Originals (V-08).
  - Vom Betragsrabatt nimmt jeder Gegenbeleg den Anteil nach dem Wert seiner Positionen zurück, der letzte den Rest (anders als Schritt 12,
    nach dem eine Korrektur keinen trägt). So geht jeder Steuersatz so zurück, wie er berechnet wurde, gleich in welcher Reihenfolge:
    1000,00 zu 19 % und 1000,00 zu 7 % abzüglich 500,00 ergeben −892,50 und −802,50, zusammen −1695,00. Es bleibt nur die Rundung, weil
    jeder Beleg seine Positionen und seine Steuer für sich auf Cent rundet. Preise, Rabatt und Steuer einer Position kommen bei jedem
    Speichern vom Original, auch wenn der Client sie zwischendurch als Text geschickt hat.
  - Den Betragsrabatt nimmt ein Nachfolger mit, nach derselben Regel wie ein Gegenbeleg (`DiscountShare` in der Domain): nach dem Wert von
    allem, was bisher genommen ist, abzüglich dessen, was auf den Belegen davor steht. Ein Cent Rundung geht so an den nächsten Teil, der
    letzte bekommt den Rest, ein vollständiger Nachfolger alles. Was Gegenbelege der Quelle zurückgenommen haben, ist davon weg. Ein Abzug
    trägt seinen Anteil mit umgekehrtem Vorzeichen: 2 × 100,00 und −1 × 50,00 abzüglich 15,00 sind allein 180,00 und −45,00, zusammen 135,00.
    Stücke und Geld kommen dabei aus denselben Belegen: Der Betrag eines Gegenbelegs zählt erst, wenn er festgeschrieben ist; für Entwürfe
    zählt der Anteil nach dem Wert der Stücke, die sie wirklich zurücknehmen, nie der Betrag, der auf ihnen steht. Ein umgedrehter oder
    doppelter Entwurf verschiebt also kein Geld. Einen von Hand geänderten Rabatt holen die nächsten Teile auf, auch den eines Entwurfs, drehen ihn aber nie um.
    Heben sich Ware und Abzug eines Auftrags fast auf (354,00 und −356,00), kann ein Teil davon um einige Cent abweichen, denn der Rabatt des
    Auftrags steht auf ganze Cent; als Ganzes berechnet stimmt er. Von 100.000 zufälligen Ketten weichen deshalb 13 um 3 Cent oder mehr ab,
    im schlimmsten Fall um 62, mit Entwürfen von Gegenbelegen dazwischen 12, im schlimmsten Fall um 27. Liegen auch Entwürfe von Rechnungen
    dazwischen, sind es 16, im schlimmsten Fall um 50.
  - Eine falsche Menge in einem Entwurf verschiebt keinen Rabatt eines anderen Belegs (R-06). Der Entwurf eines Nachfolgers zählt für den Rabatt
    der anderen mit Stücken und Betrag, oder mit keinem von beiden: dann, wenn er mehr hat, als die festgeschriebenen Belege von einer Position
    lassen, aus der er kommt (auch auf dem Weg über einen Beleg dazwischen: 100 Stück aus einem Auftrag über 10, dessen Angebot 1000 hat), oder
    wenn er kein Stück des Belegs hält, weil er umgedreht ist (`DocumentLedger.ForDiscount`). Haben Entwürfe erst zusammen zu viel von einer
    Position, zählt keiner von ihnen, denn welcher falsch ist, sieht man ihnen nicht an. Was vor einer Korrektur des Auftrags geliefert ist, steht
    weiter; ein Entwurf darüber ist richtig. Für die offenen Mengen zählt jeder Entwurf weiter wie bisher.
    Auf weniger Stücke geändert ist ein Entwurf richtig: Er behält seinen Betrag und wird damit ausgestellt, und die nächsten Teile desselben
    Belegs bekommen entsprechend weniger.
  - Ein Beleg mit einem Betragsrabatt wird nur allein übernommen, sonst `sources_differ` mit dem Text zum Rabatt. Der Betrag gehört zu einem
    Beleg; über die Positionen mehrerer verteilt, gewährten Korrektur und neue Rechnung ihn anderthalbmal oder halb, und die Reihenfolge der
    Quellen änderte den Preis. Ein früher so zusammengefasster Beleg wird weiter gezeigt, korrigiert und storniert; der Rabatt der
    Korrektur kommt aus ihm selbst, nicht aus seinen Quellen.
  - Eine Sperrregel für die ganze Kette: Wer einen Beleg aus anderen erzeugt, einen Entwurf ändert oder löscht oder den Zustand eines Belegs ändert,
    sperrt zuerst seine Zeile und die aller Belege, auf die er zurückgeht (Quellen, deren Quellen, das Original eines Gegenbelegs), in einer
    Abfrage und in der Reihenfolge ihrer Datenbank-Id, und liest erst dann. So wird kein Auftrag storniert, während seine Rechnung ausgestellt
    wird, zwei Nachfolger oder zwei Gegenbelege sehen einander, auch auf verschiedenen Stufen der Kette, und niemand blockiert den anderen. Worauf
    ein Beleg zurückgeht, steht seit seiner Entstehung fest: Verknüpfungen entstehen mit ihm und gehen nur mit einem Entwurf, aus dem nichts
    entstanden ist. Zugleich erzeugte Rechnungen einer Kette bekommen also denselben Rabatt wie nacheinander erzeugte. Ein Cent kann dabei bleiben,
    wenn erst ein Teil des Angebots und dann der Auftrag daraus berechnet wird, denn der Auftrag trägt seinen eigenen, schon gerundeten Betrag.
  - Mehrere Quellen: verschiedene Prozentrabatte lehnt der Kern ebenso ab; ohne Kontakt-Id entscheiden Name und Rechnungsanschrift;
    Leistungszeit vom frühesten bis zum spätesten Tag; bekäme eine übernommene Position am letzten Leistungstag (R-07) einen anderen Steuersatz
    als in ihrer Quelle, ebenfalls `sources_differ`, auch wenn die Quellen verschiedene Satzklassen haben. Ein Beleg ohne Leistungsdatum gibt keines
    weiter; hat keine Quelle eines, entscheidet das Datum des neuen Belegs.
  - Die Regeln für offene Mengen und Rabattanteile liegen rein in der Domain (`DocumentLedger`, `DiscountShare`); der Kern lädt nur die Positionen
    der Kette. `ChainWalkTests` geht 6000 zufällige Ketten (Teile, Korrekturen, Stornierungen, neue Rechnungen) ohne Datenbank durch: kein Stück
    steht zweimal auf einer Rechnung, und alles Berechnete abzüglich der Korrekturen ergibt die Belege, aus denen es kommt, auf 2 Cent.
    In 4000 weiteren liegen Entwürfe von Gegenbelegen herum, richtige, umgedrehte und solche, die dasselbe zurücknehmen wie ein anderer; in
    noch einmal 4000 auch Entwürfe von Rechnungen, richtige, überschriebene, umgedrehte und auf weniger Stücke geänderte.
    `ChainWalkServerTests` hält den Kern mit Datenbank an 20 dieser Ketten Beleg für Beleg gegen die Regeln.
  - Die Kette zeigt nur Belege, deren Art die Person lesen darf und deren Modul an ist; offene Mengen einer Zielart brauchen deren
    Leserecht. Für Regeln der Module (V-06 `has_successors`) gibt es `IDocuments.HasSuccessorsAsync`: ja oder nein, ohne Rechtefilter.
  - Eine entfernte Position, die der Client mit ihrer Kennung wieder schickt, kommt mit ihrer Herkunft zurück; die Kennung einer Position
    eines anderen Belegs ergibt eine neue Kennung. Eine gelöschte Zahlungsbedingung kommt mit ihrer Kennung ebenso zurück;
    die Kennung einer anderen Firma ist wie überall `id_taken` (409, K-01).
  - Texte (Einleitung, Schluss, Beschreibung) haben höchstens 10.000 Zeichen; ein Betrag über den Stellen der Spalte ist `invalid`
    (`doc.Error.AmountTooLarge`) statt eines Datenbankfehlers.
  - Der Hash hat die zweite Fassung (`matbiz-document-2`): Zeitpunkt und Person des Festschreibens gehören dazu, denn der Zeitpunkt ist
    ein Teil dessen, was die GoBD unverändert verlangt. Belege mit einem Hash der ersten Fassung prüft `DocumentHash.ComputeLike` weiter
    nach ihr; ein neues Feld kommt nur in die neueste Fassung.
  - „Heute" (Belegdatum eines neuen Belegs, daraus Fälligkeit und Skonto) ist der Tag der Firma, nicht der Person: `ICompanyClock` im
    Kern, ebenso für Nummernkreise, Kontakte, Artikelpreise, Aufgaben und die Plattform (K-08, K-09, K-17).
- **API:** `DocumentApi.MapDocumentType(group, typeId)` (alle Wege mit `Produces`), `GET/PUT/DELETE payment-terms`; Vertrag der Wege und
  Formen einer Belegart in `tests/contracts/documents.json` (Test `The_api_of_a_document_type_stays_backward_compatible`), Ereignis
  `kernel.document.deleted` in `tests/contracts/events.json`. Die Testbelegarten `test.note`, `test.order`, `test.slip`, `test.bill` liegen in
  `tests/MatBiz.Tests/Documents/DocumentsFactory.cs`.
- **Versionen und Prüfung:** `MatBiz.Domain` 0.7.0, `MatBiz.Contracts` 0.27.0 (auf V-13); mit den Korrekturen aus R-01
  0.16.0 und 0.40.0, mit R-06 0.17.0 und 0.40.1. Der Architekturtest `DocumentTests` prüft, dass `Document`, `DocumentLine`, `DocumentLink` intern sind und der Kern seine Interna nur Testprojekten öffnet (das Modul Dokumente hat eine
  eigene Entität `Document` in seinem Schema; ein Textvergleich über die Quellen taugt deshalb nicht).
- **Offen für spätere Pakete:** V-05 baut Seiten und Editor auf `IDocuments`/`CalculateAsync`; V-06/V-09 melden ihre Belegarten an;
  V-07/V-08 hängen sich als `IDocumentIssueStep` an. Die Spalte `mat-lines` (U-02) braucht dieses Paket nicht.
