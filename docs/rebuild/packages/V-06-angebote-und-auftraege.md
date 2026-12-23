---
id: V-06
title: Modul Angebote & Aufträge
phase: V
lane: server
repo: MatBiz
size: M
depends: [V-01, V-02, V-05]
status: fertig
---

# V-06 · Modul Angebote & Aufträge

## Ziel

Das Kernmodul `sales` meldet die Belegarten Angebot und Auftrag am Belegkern an: Zustände, Übergänge, der Weg vom Angebot zum
Auftrag und die Ereignisse, auf die Lager, Rechnungen und Vertriebskanäle warten. Es ist das erste echte Belegmodul und damit das
Muster für V-09, W-02 und W-03: ein Modul besteht aus Anmeldung, Regeln, Handler und dünnen Seiten, nicht aus einer eigenen Belegtabelle.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3, 5.2 und 5.5.
- Code auf `next`: aus V-04 `IDocuments`, `DocumentTypeDefinition`, `IDocumentTypeHandler`, `IDocumentValidator`, `DocumentFlow`,
  `DocumentApi.MapDocumentType`; aus V-05 `DocumentEditPage`, `DocumentViewPage`, `DocumentListPage`, `IDocumentEditor`,
  `DocumentDefaults` und das Beispiel `sample.note`; aus K-05 `BizModule`, `ModuleBuilder` (`Right`, `Menu`, `Database`, `Add<T>`); die
  Erweiterungsmethoden `DocumentType` (V-04), `NumberRange` (K-08), `Event` (K-07), `Setting` (K-09), `RecordType` (K-13), `Create` (K-11).
- Branch `gen2`, Modul `src/Modules/MatBiz.Modules.Sales/`:
  - `Services/SalesService.cs` (648 Zeilen): `NextSteps` (Wege von Angebot und Auftrag), `IsEditable`, `SetStatusAsync` (Versenden und
    Bestätigen brauchen eine Position, Stornieren einen Grund), `CreateOrderAsync` (nur aus versendetem oder angenommenem Angebot, nur
    einmal; das Angebot gilt danach als angenommen), `Validate` („Gültig bis" nicht vor dem Belegdatum, Bezug höchstens 100 Zeichen),
    `Payload` (`SalesEventPayload` mit `Items` und `Lines`).
  - `SalesModule.cs`: Rechte, die acht Ereignisse, Einstellungen `quoteValidDays` (30) und `terms`.
  - Nicht übernehmen: `SalesDbContext` mit `SalesDocument`, `SalesLine`, `NumberSequence`, `CustomerRef`, `ProductRef`;
    `Services/SalesCatalog.cs` (Lesemodelle); `Services/SalesChannelOrders.cs` (E-03); `Areas/sales/Pages/Print.cshtml` (V-07); die
    Einstellungen `companyName`, `companyAddress`, `channelCustomer`; die API je Position (`documents/{id}/lines`).
- Tests: `tests/MatBiz.Tests/Platform/SalesRulesTests.cs` (`Quotes_and_orders_have_their_own_ways`),
  `tests/MatBiz.Tests/Integration/SalesTests.cs` (`A_quote_gets_lines_and_totals_and_becomes_an_order`), `PriceTiersTests.cs` (zweite
  Hälfte: Rechnungs- und Lieferanschrift gehen vom Angebot in den Auftrag).
- Mockup `docs/rebuild/mockups/png/04-beleg.png`: Angebot AN-2026-0193 als Entwurf mit Nummer, Karte „Nächster Schritt" mit
  „Als Auftrag übernehmen", Menü „Angebote" und „Aufträge" mit Zähler.

## Umfang

1. Projekt `src/Modules/MatBiz.Sales` mit `Business/` und `SalesModule : BizModule`: Id `sales`, Tier `Core`, Bereich `Sales`,
   `Requires = [contacts, items]`. Das Modul hat kein eigenes Schema und keinen `DbContext`: Beide Belegarten liegen im Belegkern.
2. Belegart `sales.quote` (Segment `quotes`, Richtung `Output`, `ContactRole` Kunde, Nummernkreis `sales.quote` mit Vorgabe
   `AN-{YYYY}-{NNNN}`, `NumberAt.Created`, Preise sichtbar). Zustände und Übergänge:

   | Zustand | Phase | Aktionen |
   |---|---|---|
   | `Draft` | Draft | `send` → `Sent` (`Effect.Issue`) |
   | `Sent` | Issued | `accept` → `Accepted`; `reject` → `Rejected` (Grund möglich, nicht Pflicht) |
   | `Accepted`, `Rejected` | Issued | keine |

3. Belegart `sales.order` (Segment `orders`, Nummernkreis `sales.order` mit Vorgabe `AU-{YYYY}-{NNNN}`, `NumberAt.Created`,
   `Predecessors = [sales.quote]`, Feld `DeliveryDate` als Wunschtermin, `CancelledState = Cancelled`):

   | Zustand | Phase | Aktionen |
   |---|---|---|
   | `Open` | Draft | `confirm` → `Confirmed` (`Effect.Issue`); `cancel` → `Cancelled` (`Effect.Cancel`, Grund Pflicht) |
   | `Confirmed` | Issued | `complete` → `Completed`; `cancel` → `Cancelled` (`Effect.Cancel`, Grund Pflicht) |
   | `Completed`, `Cancelled` | Issued, Cancelled | keine |

   Für beide Arten: `Facts` Nummer, Datum, Kundennummer, Bezug, beim Angebot „Gültig bis", beim Auftrag Wunschtermin. Gegenbelege
   gibt es für sie nicht (prüfen: Schalter an `DocumentTypeDefinition`; fehlt er, lehnt der Validator mit `counter_not_supported` ab).
4. `SalesValidator : IDocumentValidator` für beide Arten: „Gültig bis" nicht vor dem Belegdatum (`valid_until_before_date`), Bezug
   höchstens 100 Zeichen; beim Auftrag blockiert `quote_not_accepted` das Bestätigen, solange ein Vorgänger-Angebot nicht `Accepted` ist.
5. `SalesHandler : IDocumentTypeHandler` (je Art): veröffentlicht bei jedem Übergang das Ereignis der Tabelle unten über
   `context.Publish`; lehnt `cancel` ab, wenn der Auftrag festgeschriebene, nicht stornierte Nachfolger hat (`has_successors`, gelesen
   über `IDocuments.HasSuccessorsAsync`; die Kette zeigt nur, was die Person lesen darf).
6. `SalesService.ToOrderAsync(quoteAppId, lines = null)`: Das Angebot muss `Sent` oder `Accepted` sein; ein `Sent` wird erst über
   `TransitionAsync(…, "accept")` angenommen, dann entsteht der Auftrag über `IDocuments.CreateSuccessorAsync` im Zustand `Open` mit
   den offenen Mengen. Ist nichts mehr offen, antwortet der Dienst `nothing_open` (Generation 2: „schon ein Auftrag geworden").
7. `SalesDefaults`: liefert je Art die `DocumentDefaults` aus den Einstellungen (Preismodus, Gültigkeit in Tagen, Einleitung,
   Schlusstext); `IDocumentEditor.NewAsync` setzt damit „Gültig bis" = Datum plus `sales.quoteValidDays`.
8. Seiten in `src/MatBiz.Web/Areas/sales/Pages`: `Quotes/Index`, `Quotes/Edit`, `Quotes/Details`, `Orders/Index`, `Orders/Edit`,
   `Orders/Details`; jede erbt von der Seite aus V-05 und nennt `TypeId` und `Defaults`. Der Knopf „Als Auftrag übernehmen" am Angebot
   ruft `ToOrderAsync` (eigener Handler `OnPostToOrderAsync`) und öffnet den Auftrag. „Kopieren" am Angebot ruft
   `IDocumentEditor.CopyAsync`. Menü „Angebote" und „Aufträge" im Bereich Verkauf, je mit Zähler (`IMenuBadge` aus K-11: Angebote in
   `Sent`, Aufträge in `Open`), Einträge im Menü „Neu".
9. API in `src/MatBiz.Web/Api/sales/SalesApi.cs`: `DocumentApi.MapDocumentType` für beide Arten, dazu `POST quotes/{appId}/order`.
   Vertragstest aktualisiert.
10. Datensatzarten `sales.quote` und `sales.order` (K-13): `IRecordSource` (Titel „Angebot AN-…", Suche über Nummer, Kontakt, Bezug und
    Betreff), Reiter „Angebote & Aufträge" am Kontakt (`IRecordTabs` für `contacts.contact`), `IAttachmentAccess` für beide Arten (K-15).
11. Kachel `sales.openQuotes` (`ITile` aus K-18: Anzahl und Nettosumme der Angebote in `Sent`) und `SalesTodoSource : ITodoSource`
    (K-17; Angebot in `Sent`, dessen „Gültig bis" in höchstens sieben Tagen liegt oder vorbei ist).
12. Demodaten „Klangwerk" (Seeder aus F-06): das Angebot des Mockups für „Café Elbblick" (sechs Positionen, eine Textzeile, Nachlass
    54,82 „Nachlass auf runden Endbetrag", 14 Tage netto mit 2 % Skonto in 7 Tagen; Brutto 6.480,00), dazu je zwei Angebote in `Sent`
    und `Accepted` und drei Aufträge in `Open`, `Confirmed` und `Completed`. Texte in `sales.de.json` und `sales.en.json`.

### Daten

Keine eigene Tabelle. Angebot und Auftrag sind Zeilen in `kernel.Document` und `kernel.DocumentLine` (V-04); der Wunschtermin liegt in
`Document.Fields`. Wer Belege des Moduls lesen will, fragt `IDocuments` mit `TypeId`, nie ein Schema `sales`.

### Dienste (Business)

- `SalesService`: `ToOrderAsync(quoteAppId, lines = null)` → `DocumentDto` des Auftrags; `OpenQuotesAsync()` → Anzahl und Summe (Kachel).
- `SalesDefaults.For(typeId)` → `DocumentDefaults`. Alles andere (anlegen, ändern, löschen, Aktionen, Kette) geht direkt über
  `IDocuments` mit den Typ-Ids; die Konstanten stehen in `MatBiz.Contracts/Sales/SalesDocuments.cs` (`Quote`, `Order`, Namen der
  Zustände und Aktionen), damit andere Module und der Client sie ohne Verweis auf `MatBiz.Sales` nennen können.
- `SalesDocumentEvent` in `MatBiz.Contracts/Sales`: `AppId`, `TypeId`, `Number`, `State`, `ContactAppId`, `ContactNumber`, `ContactName`,
  `DocumentDate`, `DeliveryDate`, `Reference`, `Currency`, `PriceMode`, `Net`, `Tax`, `Gross`, `SourceAppId` (das Angebot), `Reason`,
  `Lines` (`LineAppId`, `Position`, `ItemAppId`, `ItemNumber`, `Name`, `Quantity`, `Unit`, `UnitPrice`, `DiscountPercent`, `TaxCase`,
  `TaxPercent`, `Amount`; Textzeilen fehlen).

### Schnittstellen

| | |
|---|---|
| Seiten | `/sales/Quotes`, `/sales/Quotes/Edit`, `/sales/Quotes/Details`, `/sales/Orders`, `/sales/Orders/Edit`, `/sales/Orders/Details` |
| API | unter `/api/apps/v1/sales`: `quotes` und `orders` je mit den Endpunkten aus V-04 und V-05 (`GET`, `POST`, `POST calculate`, `POST prepare`, `POST line`, `POST price-mode`, `GET/PUT/DELETE {appId}`, `POST {appId}/actions/{action}`, `POST from`, `GET {appId}/chain`, `GET {appId}/open-quantities`); `POST quotes/{appId}/order`; PDF und Vorschau kommen aus V-07 |
| Rechte | `sales.quotes.read`, `sales.quotes.write`, `sales.quotes.issue`, `sales.orders.read`, `sales.orders.write`, `sales.orders.issue` |
| Ereignisse | veröffentlicht `sales.quote.sent`, `sales.quote.accepted`, `sales.quote.rejected`, `sales.order.confirmed`, `sales.order.completed`, `sales.order.cancelled`, alle mit `SalesDocumentEvent` |
| Einstellungen | `sales.quoteValidDays` (30), `sales.priceMode` (`Net`), `sales.quoteIntro`, `sales.quoteClosing`, `sales.orderIntro`, `sales.orderClosing`; Nummernkreise `sales.quote`, `sales.order` |
| Erweiterungspunkte | Datensatzarten `sales.quote`, `sales.order` (nehmen `IRecordActions` und `IRecordTabs` auf); Reiter am Kontakt; Kachel; `ITodoSource` |

## Nicht im Umfang

- Lieferschein, Teillieferung und die Zustände „teilweise geliefert" und „geliefert" des Auftrags: W-02. Reservieren und Abbuchen im
  Lager: W-01 (es behandelt die Ereignisse dieses Pakets).
- Rechnung aus dem Auftrag und die Aktion „Rechnung erstellen": V-09. PDF: V-07. Versand per Mail und die Aktion „Senden": V-11; bis
  dahin heißt `send` „Als versendet markieren".
- Aufträge aus Vertriebskanälen: E-03 (ruft `IDocuments.CreateAsync` und die Aktion `confirm`). Aufmaß und Nachträge: E-07.
- Einen bestätigten Auftrag ändern, Alternativpositionen im Angebot, Auftragsbestätigung als eigene Belegart, selbsttätiges
  Abschließen: nicht geplant; bei Bedarf Datei mit `status: vorschlag`. Angebote und Aufträge im Desktop-Client: D-06.

## Fertig, wenn

- [x] `SalesFlowTests.Quotes_and_orders_have_their_own_ways` (übernommen, über `DocumentFlow` an den beiden Anmeldungen): aus `Draft`
      nur `send`; aus `Sent` `accept` und `reject`; aus `Completed` nichts; `Confirmed` kennt `cancel`; bearbeitbar sind nur `Draft`
      und `Open`.
- [x] `SalesTests.A_quote_gets_lines_and_totals_and_becomes_an_order` (übernommen, neue API): Angebot mit Positionen und Summen,
      `send`, `POST quotes/{appId}/order`; das Angebot ist `Accepted`, der Auftrag `Open` mit denselben Positionen, Anschriften und
      Bedingungen; die Kette zeigt beide; ein zweiter Aufruf antwortet `nothing_open`.
- [x] `A_quote_has_its_number_as_a_draft_and_is_fixed_when_sent` (`AN-<Jahr>-0001`, danach `document_issued` beim Ändern);
      `A_new_quote_is_valid_for_the_days_of_the_setting`; `Valid_until_is_not_before_the_date`.
- [x] `Confirming_needs_a_line_and_cancelling_needs_a_reason`; `An_order_from_a_quote_that_is_only_sent_cannot_be_confirmed`
      (`quote_not_accepted` über `POST orders/from`); `An_order_with_an_issued_successor_is_not_cancelled` (Testbelegart als Nachfolger).
- [x] `Every_transition_publishes_its_event_once_with_the_lines`: `sales.order.confirmed` liegt mit Artikelpositionen, Mengen und
      Summen in der Outbox; ein gescheiterter Übergang hinterlässt kein Ereignis.
- [x] API-Tests: alte `revision` → `409`; ohne `sales.orders.issue` ist `confirm` `403`; Modul aus → `404` `module_off`; `GET changes`
      nennt den Beleg; Vertragstest in `tests/contracts` aktualisiert.
- [x] Die Suche findet „AN-2026-0193"; der Reiter am Kontakt listet seine Angebote und Aufträge; ist `sales` aus, fehlen Reiter,
      Menü, Zähler und Kachel.
- [x] Ende zu Ende (Playwright, Rahmen aus F-06): Angebot für „Café Elbblick" mit den Positionen des Mockups erfassen (Summe
      6.480,00 €), versenden, als Auftrag übernehmen, bestätigen; beide Seiten sind bei 390 px bedienbar.
- [x] Architekturtest: `MatBiz.Sales` referenziert kein anderes Modul und kein EF Core; Texte deutsch und englisch, Build ohne Warnung.

## Hinweise

- Nummer beim Anlegen: Angebot und Auftrag bekommen ihre Nummer schon als Entwurf (`NumberAt.Created`), wie in Generation 2 und im
  Mockup („AN-2026-0193, Entwurf"); ein gelöschter Entwurf lässt eine Lücke. Lückenlos und beim Festschreiben nummeriert werden nur
  steuerlich relevante Belege (Rechnung, Gutschrift, Lieferschein, wenn so eingestellt); so ist es entschieden.
- Festgeschrieben wird trotzdem: Ein versendetes Angebot und ein bestätigter Auftrag ändern sich nicht mehr. Wer nachbessert, kopiert
  das Angebot in einen neuen Entwurf; der Verlauf nennt die Quelle („Aus AN-2026-0188 kopiert").
- Annehmen und Auftrag anlegen sind zwei Schritte in zwei Transaktionen (`accept`, dann `CreateSuccessorAsync`). Scheitert der
  zweite, bleibt ein angenommenes Angebot ohne Auftrag; „Als Auftrag übernehmen" steht dann weiter bereit.
- Die Ereignisse tragen alle Positionen, damit `stock` (W-01) reservieren kann, ohne `sales` zu fragen. Einkaufspreise stehen nie in
  der Nutzlast. Die Namen der Ereignisse sind Vertrag für W-01, E-03 und V-12 und bleiben, wie sie in Generation 2 hießen.
- Die Ereignisse `sales.quote.created` und `sales.order.created` aus Generation 2 entfallen: Entwürfe sieht der Client über
  `GET changes`, und niemand reagiert auf einen Entwurf.
- Schichten: Das Modul hat keine Entität. Seiten und API rufen `IDocuments`, `IDocumentEditor` und `SalesService`; wer handelt, sagt
  `IBizHost.Actor`. Die Rechte der Belegarten prüft der Belegkern, die Seiten zeigen nur, was `DocumentDto.Actions` nennt.

## Umsetzung (23.12.2026)

- **Modul** `src/Modules/MatBiz.Sales`: nur `Business/` und `SalesModule`; kein Schema, kein EF Core, kein Verweis auf ein anderes Modul. Die
  Architekturregel sagt seitdem: `Models/` und `Data/` gibt es zusammen oder gar nicht, `Business/` immer.
- **Contracts:** `Sales/SalesDocuments.cs` (`Quote`, `Order`, `DeliveryDate`, `QuoteStates`, `QuoteActions`, `OrderStates`, `OrderActions`,
  `QuoteToOrderInput(Lines, Id)`), `Sales/SalesDocumentEvent.cs` (`SalesEvents`, `SalesDocumentEvent`, `SalesDocumentEventLine`).
- **Abweichung Namen:** Zustände und Aktionen sind klein geschrieben (`draft`, `sent` …) wie überall im Belegkern (V-04), nicht `Draft`, `Sent`.
- **Vom Angebot zum Auftrag** (`SalesService.ToOrderAsync`): Rechte, Zustand, die gewünschte Id (`IDocuments.RequireFreeIdAsync`), offene Mengen und
  Positionen (gerundet und mit Vorzeichen wie im Kern) werden geprüft, bevor das Angebot angenommen wird; eine Ablehnung lässt es, wie es war. Einleitung und Schlusstext gehen wie der ganze Beleg vom Angebot in den Auftrag; die Texte
  der Einstellungen gelten nur für neue Aufträge.
- **Belegkern, für alle Belegarten** (nötig, weil Angebote und Aufträge es als erste brauchen):
  - `DocumentEffect.Cancel` geht auch aus einem Entwurf (offener Auftrag); der Beleg war nie festgeschrieben, sein PDF ist das eines Entwurfs.
  - `HasSupplyDate`, `HasValidUntil`, `HasDueDate` an `DocumentTypeDefinition`: Was eine Art nicht hat, zeigt der Editor nicht und speichert der Kern nicht.
  - `RecordType` an `DocumentTypeDefinition`: Reiter, Aktionen und Dateien der eigenen Datensatzart stehen in der Ansicht des Belegs.
  - `OffersReason` an `DocumentTransition` (Grund möglich, nicht Pflicht); `DocumentValidationContext.SourcesAsync` (woraus ein Beleg entsteht).
  - `IDocuments.SummaryAsync` (Anzahl und Summen je Währung) für Kacheln und Zähler, `DocumentQuery.ValidUntilTo`.
  - `DocumentViewPage.SuccessorHandler` und `OffersSuccessor`; `DocumentApi.MapDocumentType` nimmt die Vorgaben aus dem Scope der Anfrage.
  - `DemoSeeder` macht den Seeder eines Moduls erst in der Firma: Vorher bekam er von anderen Modulen immer den leeren Lesevertrag (`IContactReader`).
  - Ansicht des Belegs: „Als … übernehmen" steht als nächster Schritt vor den Aktionen; eine Anschrift nennt das Land beim Namen und nur, wenn es
    ein anderes ist als das der Firma; `DocumentViewPage.Icon` ist das Zeichen des Reiters (wie im Menü).
  - Eine Kopie steht im Verlauf („Aus AN-2026-0188 kopiert", Aktion `copied`).
  - Ein Beleg, der als Entwurf storniert wurde, war nie ausgestellt: `IContactUsage` fragt nach `IssuedAt`, nicht nach der Phase. Wer „wurde
    ausgestellt" meint, fragt immer `IssuedAt`.
  - Ein Übergang speichert einen Grund nur, wenn seine Aktion einen verlangt oder anbietet; der Editor schickt sein Feld mit jedem Knopf.
  - Vereinbarte Preise bleiben auch bei dem, der den Beleg davor nicht lesen darf: Der Editor fragt den Kern (`IDocumentOrigins`, nur im Kern).
    `ChainAsync` verrät nichts davon, und „aus dem Vorgänger" steht nur bei dem am Preis, der ihn lesen darf.
  - Editor und Positionsseite: Ist der Beleg inzwischen kein Entwurf mehr, öffnet sich seine Ansicht und sagt, dass nichts gespeichert
    wurde, auch wenn das Speichern auf das Ausstellen gewartet hat (`DocumentPageModel.FixedAsync`).
- **Listen und Ansichten:** `ListSource.Describe` darf `null` antworten (kein Leserecht); `ListCatalog` lässt die Liste dann weg.
- **„Zu erledigen":** Ein Punkt verlangt auch das Leserecht seiner Datensatzart, wie es K-17 für Benachrichtigungen hält. `RecordType(…, decideRight:)`
  nennt ein Recht, das ohne Leserecht genügt (`staff.approve`: Wer nur entscheidet, kommt allein über den Punkt zum Antrag).
- **Sperren:** Das Modul nimmt keine eigenen; es gilt die eine Regel des Belegkerns (R-01). Bewiesen am echten Auftrag:
  `Two_clicks_at_the_same_moment_make_one_order`, `Cancelling_waits_for_the_successor_that_is_being_issued`.
- **`has_successors`** sagt auch dem, der den Nachfolger nicht lesen darf, dass es einen gibt, aber nicht welchen.
- **`GET changes`** nennt den Beleg als `kernel.document` mit Id und Revision, ohne `record`: Der Belegkern meldet keinen Leser an. Den Inhalt
  holt der Client an der Adresse der Belegart (D-06 entscheidet, ob ein Leser dazukommt).
- **Gegenbelege:** keinen Schalter gebaut; `SalesValidator` lehnt mit `counter_not_supported` ab, auch den Entwurf.
- **„Kopieren"** gibt es am Angebot, nicht am Auftrag (so der Umfang).
- **Seite `/sales/Contact`** (Reiter am Kontakt): Sie prüft beide Leserechte selbst, weil eines genügt, und steht deshalb in
  `RightTests.OpenModuleEndpoints`.
- **Menü:** Angebote `file-text`, Aufträge `clipboard`; die Musternotizen haben dafür jetzt `comment`, weil jedes Zeichen nur einmal vorkommt.
- **Demodaten:** Die Nummern beginnen bei `AN-…-0189` und `AU-…-0112`, damit das Angebot des Mockups `AN-2026-0193` heißt.

### Für die nächsten Pakete

- **V-07:** Skonto und Zahlungsbedingung stehen im Angebot und im Auftrag, werden aber nicht gedruckt (beide Arten haben keine Fälligkeit).
- **V-09:** Rechnung aus dem Auftrag: `Predecessors = [sales.order]`. Ein ausgestellter Nachfolger sperrt das Stornieren von selbst. Menü: Ordnung 16.
- **W-01, W-02, E-03:** `sales.order.confirmed` trägt alle Artikelpositionen; `LineAppId` ist die Id der Position, auf die `SourceLineId` eines
  Nachfolgers zeigt. E-03 legt Aufträge mit `IDocuments.CreateAsync(SalesDocuments.Order, …)` an und ruft `confirm`.
