---
id: W-03
title: Modul Einkauf
phase: W
lane: server
repo: MatBiz
size: L
depends: [W-01, V-01, V-05]
status: fertig
---

# W-03 · Modul Einkauf

## Ziel

Das Kernmodul `purchasing` führt die Konditionen der Lieferanten je Artikel, Bestellungen als Belegart auf dem Belegkern und den
Wareneingang in Teilen, der das Lager bucht. Aus den Meldebeständen entsteht ein Bestellvorschlag, aus dem mit einem Schritt Bestellungen
werden. Die Regeln kommen aus den Modulen „Purchasing" und „Suppliers" der Generation 2; Lieferanten selbst sind jetzt Kontakte.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.3, 5.2 und 5.5; Mockup `docs/rebuild/mockups/05-lager.html` (Spalte „Bestellt", Karte
  „Bestellvorschlag") und `01-heute.html` (Eintrag „Wareneingang B-2026-0073 erwartet").
- Branch `gen2`: `src/Modules/MatBiz.Modules.Purchasing/Services/PurchasingService.cs` (`AddLineAsync`: Preis und Mindestmenge des
  Lieferanten; `PlaceAsync`, `CancelAsync`, `ReceiveAsync`; `IsEditable`, `CanReceive`, `CanCancel`), `Data/PurchasingDbContext.cs`
  (`PurchaseOrder`, `PurchaseLine`, `GoodsReceipt`, `GoodsReceiptLine`), `PurchasingModule.cs` (Rechte, Ereignisse).
- Branch `gen2`: `src/Modules/MatBiz.Modules.Suppliers/Services/SupplierService.cs` (`SavePriceAsync`, `DeletePriceAsync`,
  `SourcesAsync`), `Data/SuppliersDbContext.cs` (`SupplierPrice`), `Services/Transfer.cs` (CSV der Lieferanten).
- Branch `gen2`: `src/Modules/MatBiz.Modules.Stock/Services/StockBooker.cs`, Fall `purchasing.goods.received`.
- Tests auf `gen2`: `tests/MatBiz.Tests/Integration/PurchasingTests.cs`, `tests/MatBiz.Tests/Integration/SuppliersTests.cs`.
- Pakete V-01 (`IContactReader`, Rolle „Lieferant"), V-02 (`IItemReader`), V-04 und V-05 (Belegart, Editor), W-01 (`IStockReader`).

## Umfang

**Sitzung 1: Modul, Konditionen, Bestellung.**

1. Projekt `src/Modules/MatBiz.Purchasing` (`Models/`, `Data/` internal mit `PurchasingDbContext`, Schema `purchasing`, `Business/`),
   `PurchasingModule : IBizModule` mit `Id = "purchasing"`, `Tier = Core`, `Area` „Ware", `Requires = [contacts, items]`,
   `Uses = [stock]`, Feature `purchasing`.
2. Konditionen (`ConditionService`, nach `SavePriceAsync`): je Lieferant und Artikel höchstens eine Kondition; Preis ab 0, Mindestmenge
   größer 0, Lieferzeit 0 bis 365 Tage; je Artikel genau ein bevorzugter Lieferant (ein neuer löst den alten ab).
3. Belegart `purchasing.order` beim Belegkern anmelden: Zustände `Draft` → `Ordered` → `PartiallyReceived` → `Received`, dazu
   `Cancelled` (aus `Draft`, `Ordered`, `PartiallyReceived`); Nummernkreis `purchasing.order`, Muster `B-{YYYY}-{NNNN}`. Die Nummer
   entsteht bei „Bestellen" (`PlaceAsync`), danach ist die Bestellung festgeschrieben. Eine neue Position übernimmt Preis,
   Lieferanten-Artikelnummer und Mindestmenge aus der Kondition; ohne Kondition ist der Preis Pflicht. Steuerfall je Position aus der
   Steuer-Engine (Eingangsseite), nie eine eigene Rechnung.
4. Seiten: Liste der Bestellungen, eigene Seite mit Belegkette, Bearbeiten im Beleg-Editor (V-05), Konditionen als Liste und Formular;
   Reiter „Einkauf" am Artikel (Bezugsquellen) und am Lieferanten (Konditionen, Bestellungen) über `IRecordTabs`.

**Sitzung 2: Wareneingang und Lager.**

5. `ReceiptService.ReceiveAsync` nach `PurchasingService.ReceiveAsync`: Mengen je Position, 0 heißt „nichts davon"; mehr als offen wird
   abgelehnt, außer `purchasing.allowOverDelivery` ist an; die Bestellung wird `Received`, wenn jede Position vollständig ist, sonst
   `PartiallyReceived`. In derselben Transaktion erscheint `purchasing.goods.received` (Nutzlast `GoodsReceivedEvent` in
   `MatBiz.Contracts`: `ReceiptId`, `OrderId`, `OrderNumber`, `SupplierId`, `SupplierName`, `ReceiptDate`, `DeliveryNote`, `LocationId`,
   Positionen mit `OrderLineId`, `ItemId`, `Quantity`, `Unit`, `UnitCost`, dazu `Complete`).
6. Ein falscher Wareneingang wird nicht geändert, sondern zurückgenommen: `ReverseAsync(receiptId, reason)` schreibt einen Gegeneintrag,
   öffnet die Mengen wieder und veröffentlicht `purchasing.goods.reversed`.
7. Im Projekt `src/Modules/MatBiz.Stock` ein `GoodsReceiptHandler`: `purchasing.goods.received` bucht je Lagerartikel einen Zugang
   (`Kind = Receipt`, `ReferenceType = "purchasing.order"`, `UnitCost` für den Durchschnittspreis, `EventId`, Lagerort aus dem Ereignis,
   sonst Standard), `purchasing.goods.reversed` bucht ihn zurück; Einstellung `stock.bookPurchasing` (an). Jedes Ereignis einmal.
8. `IPurchaseReader` in `MatBiz.Contracts` (leere Umsetzung im Kern, wenn das Modul aus ist): `OnOrderAsync(itemIds)` (offene bestellte
   Menge je Artikel mit Bestellnummer und erwartetem Datum), `PreferredSourceAsync(itemId)`.

**Sitzung 3: Bestellvorschlag, API, Ende zu Ende.**

9. Bestellvorschlag: reine Regel `MatBiz.Domain/Purchasing/ReorderRules.cs`: Ziel ist der Sollbestand, sonst der Meldebestand;
   Menge = Ziel − verfügbar − bereits bestellt, aufgerundet auf die Mindestmenge der Kondition; Lieferant ist der bevorzugte, sonst der
   günstigste; Artikel ohne Kondition erscheinen als „ohne Lieferant". `ReorderService.ProposeAsync()` liest `IStockReader`
   `.BelowReorderLevelAsync()`, `CreateOrdersAsync(lines)` legt je Lieferant einen Entwurf an.
10. Beiträge zur Lagerseite (`src/MatBiz.Web/Areas/stock/Pages`): Spalte „Bestellt", Filter „Unterwegs", Teilzahl „bereits bestellt"
    und die Karte „Bestellvorschlag" mit „Bestellungen anlegen"; alles nur, wenn `purchasing` an ist.
11. API, PDF-Vorlage „Bestellung" über den PDF-Dienst aus V-07, Eintrag „Wareneingang erwartet" in „Zu erledigen" am erwarteten Datum
    (`ITodoSource`, K-17), CSV-Quellen „Bestellungen" und „Konditionen" (`IExportSource`, K-21), Texte
    `Resources/Texts/purchasing.de.json` und `purchasing.en.json`.

### Daten

Schema `purchasing`. Die Bestellung liegt im Belegkern; Verweise auf Kontakt, Artikel und Beleg sind `AppId` ohne Fremdschlüssel.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `SupplierCondition` | `SupplierId`, `ItemId`, `SupplierSku`, `Price` numeric(18,4), `Currency`, `MinQuantity`, `LeadTimeDays`, `IsPreferred` | eindeutig (`CompanyId`,`SupplierId`,`ItemId`); ein `IsPreferred` je Artikel |
| `SupplierProfile` | `SupplierId`, `CustomerAccount` (unsere Kundennummer dort), `PaymentTermDays`, `IsBlocked`, `BlockReason` | eine Zeile je Lieferant; V-01 führt diese Felder nicht am Kontakt |
| `GoodsReceipt` | `OrderId`, `ReceiptDate`, `DeliveryNote`, `LocationId`, `ReversesId` | nie geändert; Rücknahme ist eine eigene Zeile |
| `GoodsReceiptLine` | `GoodsReceiptId`, `OrderLineId`, `ItemId`, `Quantity`, `UnitCost` | Summe je `OrderLineId` ist „erhalten" |

Zusatzfelder der Bestellung (`ExpectedDate`, `SupplierReference`, `DeliveryAddress`) stehen in der Feldliste der Belegart (`Fields`
an der Anmeldung, V-04) und liegen als jsonb am Beleg. Die erhaltene Menge je Position wird aus `GoodsReceiptLine` summiert, nicht doppelt gespeichert.

### Dienste (Business)

- `ConditionService`: `ListAsync(ConditionQuery)`, `SourcesAsync(itemId)`, `SaveAsync(ConditionInput)`, `DeleteAsync(id)`.
- `PurchaseOrderService`: `ListAsync(OrderQuery)`, `GetAsync(id)`, `CreateAsync(input)`, `UpdateAsync(id, input, revision)`,
  `DeleteDraftAsync(id)`, `PlaceAsync(id)`, `CancelAsync(id, reason)`, `PdfAsync(id)`.
- `ReceiptService`: `ListAsync(orderId)`, `OpenAsync(orderId)` (bestellt, erhalten, offen), `ReceiveAsync(orderId, ReceiptInput)`,
  `ReverseAsync(receiptId, reason)`.
- `ReorderService`: `ProposeAsync()`, `CreateOrdersAsync(lines)`.
- DTOs in `MatBiz.Contracts/Purchasing`: `ConditionDto`, `PurchaseOrderDto`, `ReceiptDto`, `OpenLineDto`, `ReorderLineDto`, `OnOrderDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/purchasing`, `/purchasing/Details`, `/purchasing/Edit`, `/purchasing/Receive`, `/purchasing/Conditions`, `/purchasing/Conditions/Edit`, `/purchasing/Reorder` |
| API | unter `/api/apps/v1/purchasing`: `GET/POST orders`, `GET/PUT/DELETE orders/{id}`, `POST orders/{id}/actions/{action}` (`place`, `cancel`; erlaubte Aktionen in `DocumentDto.Actions`), `GET orders/{id}/pdf`, `GET/POST orders/{id}/receipts`, `POST receipts/{id}/reverse`, `GET/POST conditions`, `PUT/DELETE conditions/{id}`, `GET reorder-proposal`, `POST reorder-proposal/orders` |
| Rechte | `purchasing.read`, `purchasing.write`, `purchasing.receive`, `purchasing.delete`, `purchasing.export`, `purchasing.conditions` |
| Ereignisse | veröffentlicht `purchasing.order.created`, `purchasing.order.placed`, `purchasing.order.cancelled`, `purchasing.goods.received`, `purchasing.goods.reversed`, `purchasing.condition.changed` |
| Einstellungen | `purchasing.deliveryAddress` (Vorschlag), `purchasing.allowOverDelivery` (aus); im Lager `stock.bookPurchasing` (an) |
| Erweiterungspunkte | `IPurchaseReader`, Reiter „Einkauf" an Artikel und Lieferant, Beiträge zur Lagerseite, Eintrag „Zu erledigen" |

## Nicht im Umfang

- Eingangsrechnungen, E-Rechnung lesen, Abgleich mit Bestellung und Wareneingang: W-04.
- Stammdaten der Lieferanten (Anschrift, USt-IdNr., Nummer): V-01. Kundenpreislisten und Staffeln im Verkauf: E-15.
- Seriennummern und Chargen beim Wareneingang: E-02. Bestellungen im Desktop-Client: D-07. Bestellung per Mail senden: V-11.
- Automatisches Bestellen ohne Bestätigung: nicht geplant; der Vorschlag wird immer von einem Menschen übernommen.

## Fertig, wenn

- [x] `PurchasingTests.An_order_takes_the_suppliers_price_and_its_goods_arrive_in_parts` und `Receiving_needs_its_own_right` sind
      übernommen und grün.
- [x] Aus `SuppliersTests` übernommen: `An_item_gets_conditions_with_one_preferred_supplier` (ohne Lesemodell, über `IItemReader`) und
      `Prices_need_their_own_right` (Recht `purchasing.conditions`, Seiten und API).
- [x] Neuer Test `A_goods_receipt_books_stock_in_once_with_its_cost`: Bestand steigt, der Durchschnittspreis folgt, ein doppelt
      zugestelltes Ereignis bucht nicht noch einmal.
- [x] Neuer Test `A_reversed_receipt_reopens_the_order_and_takes_the_goods_out`.
- [x] Reine Tests für `ReorderRules`: Sollbestand, Mindestmenge, bereits bestellt, kein Vorschlag bei ausreichendem Bestand.
- [x] Neuer Test `The_proposal_becomes_one_draft_per_supplier`.
- [x] Bestellnummern sind lückenlos und entstehen erst bei „Bestellen"; eine bestellte Bestellung lässt sich nicht mehr ändern (Test).
- [x] Ende zu Ende: Kondition anlegen, Artikel unter Meldebestand, Vorschlag übernehmen, bestellen, Wareneingang in zwei Teilen; auf
      der Lagerseite stehen „Bestellt" und danach der Zugang im Journal.
- [x] Ist `stock` aus, lassen sich Bestellung und Wareneingang weiter buchen; Vorschlag und Lager-Beiträge sind ausgeblendet.
- [x] Vertragstest für `/api/apps/v1/purchasing`; Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Generation 2 hielt Lieferanten, Artikel und Preise als Lesemodelle (`SupplierRef`, `ProductRef`, `PriceRef`) und hatte einen Knopf
  „einlesen". Das entfällt: gefragt wird über `IContactReader` und `IItemReader`, kopiert wird nur in den Beleg (Momentaufnahme).
- Die Einstellungen `companyName`, `companyAddress`, `numberPrefix` und `numberDigits` aus Generation 2 gibt es nicht mehr: Firma (K-02)
  und Nummernkreis (K-08) liefern das.
- Ein gesperrter Lieferant lässt sich nicht bestellen (`code: supplier_blocked`); bestehende Bestellungen bleiben.
- Preise der Konditionen sind netto in der Währung der Kondition; Umrechnung fremder Währungen ist nicht Teil dieses Pakets.
- Das PDF der Bestellung braucht V-07; ist es noch nicht fertig, bleibt nur dieser Punkt offen und das Paket nennt ihn unter „Hinweise".

## Umsetzung

### Anders als geplant

- **Der Wareneingang ist eine Belegart** (`purchasing.receipt`, Nummern `WE-{YYYY}-{NNNN}`), gebaut wie der Lieferschein: nur aus einer Bestellung, ohne Preise, mit Entwurf,
  Seiten je Position, „Einbuchen", Papier und Storno mit Grund. Die Tabellen `GoodsReceipt` und `GoodsReceiptLine` gibt es nicht, das Schema `purchasing` hat nur
  `SupplierCondition` und `SupplierProfile`. Die Rücknahme ist das Storno des Wareneingangs (`reversed`), kein Gegeneintrag.
- **Was offen ist, zählt der Belegkern** über die Kette, auch Entwürfe von Wareneingängen. Zwei, die im selben Moment einbuchen, laufen nacheinander; mehr als offen ist
  `quantity_exceeds_open`, außer `purchasing.allowOverDelivery` ist an.
- **Zustände der Bestellung** folgen den eingebuchten Wareneingängen in beide Richtungen, niemand setzt sie. Stornieren schließt nur den Rest: Was ankam, bleibt; wird es später
  zurückgenommen, öffnet das nichts mehr.
- **Bestellungen sind `DocumentDto`** und laufen über `DocumentApi.MapDocumentType` wie Angebote und Aufträge: kein `PurchaseOrderService`, kein `PurchaseOrderDto`, kein Ereignis
  `purchasing.order.created` (ein Entwurf ist keine Bestellung). Das Papier kommt über denselben Weg wie jedes andere.
- **Namen:** `SupplierConditionDto`, `SupplierConditionInput` und `ReceiptReverseInput`. `ConditionDto` und `ReverseInput` gibt es schon (Automatisierung, Zahlungen), und die
  Beschreibung der API kennt nur den kurzen Namen: Der zweite Typ hätte den ersten still ersetzt. `LayerTests.Every_type_of_the_contracts_has_a_name_of_its_own` prüft das jetzt.
- **Zusätzliche Wege der API:** `GET receipts/expected`, `GET receipts/{id}`, `GET conditions/{id}`, `GET/PUT suppliers/{id}` und die Wege für den Versand aus V-11.
- **Rechte:** Der Wareneingang hängt ganz an `purchasing.receive`. Wer nur dieses Recht hat, sieht die Bestellung ohne Preise unter „Wareneingang", aber weder ihre Seite noch einen
  Link darauf. Preise sehen heißt `purchasing.read`, Konditionen ändern `purchasing.conditions`.
- **Ereignisse:** `purchasing.goods.received` nennt Kosten und hängt darum an `purchasing.read`; `purchasing.goods.reversed` nennt keine und hängt an `purchasing.receive`.
- **Lager:** Der Schlüssel der Buchung ist der Schritt am Wareneingang (einbuchen, zurücknehmen), nicht die Nummer der Zustellung. So bucht auch eine zweite Zustellung nichts, und eine
  Rücknahme, die zuerst ankommt, macht das spätere Einbuchen wirkungslos. Der Bezug im Journal ist die Bestellung, die Notiz der Wareneingang. Die Rücknahme nimmt genau die Kosten
  heraus, die das Journal nennt (`StockRules.AverageWithout`).
- **Fremde Währung:** Die Menge wird ohne Kosten gebucht, die Seite „Wareneingang" sagt es in einem Satz. Einen Kurs erfindet MatBiz nicht. Die Bestellung hat die Währung als Liste im
  Kopf, die Preise der Konditionen folgen ihr; gilt eine Kondition in einer anderen, sagt es die Position. Der Verkauf hat keine Auswahl.
- **Anderer Lieferant im Entwurf:** Jede Position bekommt dessen Artikelnummer oder keine, auch bei einem Preis von Hand; die Auftragsnummer des alten Lieferanten geht.
- **Selbst berechnete Steuer** (innergemeinschaftlicher Erwerb, § 13b) steckt in keinem Preis des Lieferanten: Auch in einer Bruttobestellung sind die Kosten der volle Preis.
- **Ein Wareneingang in einem Aufruf** wird mit Datum, Lagerort und Lieferschein in einer Transaktion angelegt und vorher geprüft; eine Ablehnung lässt die `Id` frei.
- **Bestellvorschlag:** Bestellte Mengen **und Entwürfe** zählen als unterwegs, alle Entwürfe, nicht nur die aus dem Vorschlag. „Bestellungen anlegen" läuft je Firma nacheinander und
  rechnet den Vorschlag dabei neu; die Seite schickt nur, welche Artikel angehakt sind. Je Lieferant und Währung entsteht ein Entwurf, Mengen ändert man dort.
- **„Wareneingang erwartet"** steht in „Zu erledigen" und als Zahl am Menüpunkt; eine eigene Kachel auf „Heute" gibt es nicht.
- **Lagerseite:** Spalte „Bestellt" mit Nummer der Bestellung (nur in der ersten Zeile eines Artikels), Filter „Unterwegs", „n bereits bestellt" und die Karte „Bestellvorschlag". Ist
  `purchasing` aus, fehlt alles davon. Ohne `purchasing.read` bleiben Menge, Filter und Teilzahl; Nummer der Bestellung und Karte fehlen.
- **Branchen:** Es gibt noch keine Branchendatei außer dem Muster; „eigene Auswahl" schaltet jedes Kernmodul ein, also auch den Einkauf. `ProductModules` findet Module von selbst.
- **Symbole:** MatUi hat weder Einkaufswagen noch Lastwagen; „Bestellungen" nutzt `export`, „Wareneingang" `download`.
- **Demodaten:** `StockDemo` hat für zwei Artikel höhere Meldebestände, damit der Vorschlag etwas zeigt.

### Für die nächsten Pakete

- **Einkaufsbelege im Kern:** Ein Beleg mit `Direction = Input` nimmt den Preis nicht aus dem Verkauf. `IPriceSource.Direction` ist ohne Angabe `Output`; Preislisten (E-15) brauchen
  darum nichts zu tun. `IDocuments.OpenLinesAsync` nennt offene Positionen vieler Belege auf einmal, je Position: genommen, im Entwurf, offen.
- **W-04 (Eingangsrechnung):** Der Wareneingang trägt Lieferscheinnummer (`fields.deliveryNote`) und Eingangsdatum (`SupplyDate`), jede Position verweist auf die der Bestellung. Kosten
  stehen im Ereignis, nicht am Beleg. Ein berechneter Wareneingang darf nicht mehr storniert werden: Diese Prüfung gehört in den Handler des Wareneingangs, heute gibt es sie nicht.
  Unsere Kundennummer und das Zahlungsziel stehen in `SupplierProfile`.
- **W-05:** Zahlen für „erwartet" und „unterwegs" kommen aus `IPurchaseReader` (`OnOrderAsync`, `ProposalAsync`), nie aus den Tabellen.
- **E-02 (Serien, Chargen):** Seriennummern gehören als `LineExtension` an die Position von `purchasing.receipt`. Gebucht wird in `GoodsStock` im Lager in einer Transaktion;
  `GoodsEventLine` nennt die Position der Bestellung (`OrderLineId`), noch nicht die des Wareneingangs.
- **D-07 (Desktop):** `GET receipts/expected`, dann `POST orders/{id}/receipts` mit einer eigenen `Id`: Derselbe Aufruf noch einmal bucht nicht zweimal und gibt den ersten zurück.
- **Listen mit Kästchen:** `js/checks.js` (vorher `payments.js`) für jede Liste mit `data-check-group`; eine Summe mit `data-check-sum` folgt den Häkchen (`_ReorderSum`).
- **Felder für genau einen Beleg:** `DocumentFieldDefinition.OnlyThisDocument` (erwartetes Datum, Auftragsnummer des Lieferanten, Liefertermin des Auftrags): Eine Kopie beginnt ohne sie.
- **Nachfolger in einem Schritt:** `SuccessorInput` nimmt `SupplyDate` und `Fields` mit; danach muss niemand den Entwurf noch einmal speichern.
