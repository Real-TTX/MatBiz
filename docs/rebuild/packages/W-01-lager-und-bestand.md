---
id: W-01
title: Modul Lager & Bestand
phase: W
lane: server
repo: MatBiz
size: L
depends: [V-02, V-06, K-07]
status: fertig
---

# W-01 · Modul Lager & Bestand

## Ziel

Das Kernmodul `stock` führt den Bestand jedes Artikels je Lagerort: ein unveränderliches Lagerjournal, ein atomar geführter Bestand,
Reservierungen aus bestätigten Aufträgen, Meldebestand mit Ereignis, Inventur und Umbuchung. Andere Module fragen den Bestand über
`IStockReader` und buchen über `IStockBooking`. Die Regeln kommen mit ihren Tests aus Generation 2; neu sind Lagerwert und Inventurliste.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3, 5.1, 5.5 und 6; Mockup `docs/rebuild/mockups/05-lager.html`.
- Branch `gen2`, Ordner `src/Modules/MatBiz.Modules.Stock`: `Services/StockService.cs` (Regeln in `BookAsync`, `CountAsync`,
  `TransferAsync`, `SetMinimumAsync`, `ReserveAsync`, `ReleaseAsync`, `SaveWarehouseAsync`, `WatchAsync`), `Services/StockBooker.cs`
  (Ereignisse, jedes einmal gebucht; `StockTile`, `StockExport`), `Data/StockDbContext.cs`, `StockModule.cs` (Rechte, Ereignisse,
  Einstellungen), `Api/StockApi.cs`; Tests in `tests/MatBiz.Tests/Integration/StockTests.cs` (zwei, beide werden übernommen).
- Pakete und ihr Code auf `next`: K-01 (`LogChangeAsync` für Roh-SQL), K-07 (`IEventHandler`), V-02 (`IItemReader`,
  `ItemRef.TracksStock`), V-04 (`IDocuments`), V-06 (Belegart und Ereignisse des Auftrags), K-12, K-13, K-18, K-21.

## Umfang

**Sitzung 1: Modul, Journal, Bestand, Lagerorte.**

1. Projekt `src/Modules/MatBiz.Stock` mit `Models/`, `Data/` (internal: `StockDbContext : BizDbContext`, Schema `stock`, erste
   Migration), `Business/` und `StockModule : IBizModule` (`Id = "stock"`, `Tier.Core`, Bereich „Ware", `Requires` `items`, `Uses`
   `sales`, `purchasing`, Feature `stock`). Rechte, Ereignisse und Einstellungen wie unten im Manifest erklären.
2. `StockService.BookAsync` übernehmen: Bewegung ins Journal und Bestand in **einer** Transaktion. Der Bestand ändert sich mit
   `INSERT … ON CONFLICT ("CompanyId","ItemId","LocationId") DO UPDATE SET "Quantity" = … + EXCLUDED."Quantity", "Revision" = … + 1
   RETURNING` (zwei gleichzeitige Buchungen verlieren nichts); danach `LogChangeAsync<StockLevel>` (K-01) für den Strom `changes`.
   Von Hand geht nichts unter null, aus Ereignissen schon (`allowNegative`). Mit `EventId` je Artikel und Lagerort nur einmal.
3. Lagerorte (`LocationService.SaveAsync` nach `SaveWarehouseAsync`): Kürzel 1 bis 20 Zeichen, eindeutig je Firma, genau ein
   Standardlagerort; der erste („HL", „Hauptlager") entsteht bei Bedarf. Ein Lagerort mit Bewegungen wird nur stillgelegt.
4. Lagerwert: Ein Zugang kann `UnitCost` tragen; `StockSetting.AverageCost` ist der gleitende Durchschnitt je Artikel, sonst gilt
   `ItemRef.PurchasePrice` (prüfen: V-02 gibt ihn nur mit dem Recht heraus, ein Handler im Hintergrund braucht ihn auch). Reine
   Regeln in `src/MatBiz.Domain/Stock/StockRules.cs`: Durchschnitt, verfügbar, „unter Meldebestand", Rundung auf drei Stellen.
5. Lese-Vertrag `IStockReader` und Schreib-Vertrag `IStockBooking` in `src/MatBiz.Contracts/Stock/` (unten) mit ihren leeren
   Umsetzungen im Kern und der Umsetzung in diesem Modul. `IStockBooking.BookAsync(source, key, lines)` ist idempotent: Ein zweiter
   Aufruf mit derselben Quelle und demselben Schlüssel bucht nichts.

**Sitzung 2: Reservierung, Meldebestand, Inventur, Umbuchung.**

6. `StockEventHandler` nach `StockBooker`: `sales.order.confirmed` reserviert die Mengen der Lagerartikel (ersetzt, was der Auftrag
   vorher hielt), `sales.order.cancelled` gibt frei, `sales.order.completed` gibt frei und bucht nach `stock.issueOn = order` den Rest
   ab (Nutzlast `SalesDocumentEvent` aus V-06 mit allen Positionen in `Lines`). Ob ein Artikel Bestand führt, sagt `ItemRef.TracksStock`; das Lesemodell `ProductRef` und der Knopf „einlesen" entfallen.
7. Meldebestand: `SetReorderLevelAsync` (Meldebestand, optional Sollbestand) und die Überwachung nach `WatchAsync`: Fällt der Bestand
   über alle Lagerorte unter den Meldebestand, erscheint `stock.level.low` **einmal**, bis der Artikel wieder darüber liegt (`IsLow`).
8. Umbuchung (`TransferAsync`): zwei Bewegungen in einer Transaktion, die Quelle geht nie unter null. Inventur: Einzelzählung
   (`CountAsync`, bucht die Differenz als `Adjustment`) und Inventurliste (`Stocktake` für einen Lagerort: Sollmengen einfrieren,
   Zählmengen erfassen, „Buchen" schreibt je Abweichung eine Bewegung und schließt die Liste; eine gebuchte Liste ändert sich nie).
9. `OnEnabledAsync`: Reservierungen aus den offenen, bestätigten Aufträgen neu aufbauen (`IDocuments.ListAsync` für die Belegart des
   Auftrags), weil Ereignisse eines ausgeschalteten Moduls nicht nachgeliefert werden (K-07).

**Sitzung 3: Seiten, API, Beiträge, Ende zu Ende.**

10. Seiten in `src/MatBiz.Web/Areas/stock/Pages` nach dem Mockup: Übersicht mit vier Kennzahlen (`mat-stat`), Lagerort-Chips, Filter
    (alle, unter Meldebestand, reserviert, zuletzt bewegt), Tabelle je Artikel und Lagerort, daneben die letzten Bewegungen. Zugang,
    Abgang, Umbuchung und Inventur sind eigene Seiten. „Buchen" zeigt die Felder aus `ILineExtensions.For(new LineScope(
    "stock.movement", true))` (K-13), prüft sie mit `LineStage.Commit` und legt sie in `StockMovement.Extensions` ab.
11. API in `src/MatBiz.Web/Api/stock`, Kachel „Lagerwert / unter Meldebestand" (`ITile`), Reiter „Bestand" am Artikel (`IRecordTabs`,
    ersetzt `IProductStock`), Exportquelle `stock.levels` (`IExportSource`, K-21). Texte in
    `Resources/Texts/stock.de.json` und `.en.json`; die deutschen Fehlersätze aus Generation 2 werden Textschlüssel einer
    `BizException` mit `code`. Demodaten „Klangwerk": drei Lagerorte und die Bestände des Mockups.

### Daten

Schema `stock`, Spalten aus ARCHITECTURE 5.1. Verweise auf Artikel und Belege sind `AppId` (uuid) ohne Fremdschlüssel. Der `DbContext`
verbietet `Update` und `Delete` auf `StockMovement` (Test).

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `Location` | `Code`, `Name`, `Address`, `IsDefault`, `IsActive` | `Code` eindeutig je Firma; ein Standard |
| `StockLevel` | `ItemId`, `LocationId`, `Quantity` numeric(14,3) | eindeutig (`CompanyId`,`ItemId`,`LocationId`); kein Audit |
| `StockSetting` | `ItemId`, `ReorderLevel`, `TargetLevel`, `AverageCost`, `IsLow` | eine Zeile je Artikel |
| `StockMovement` | `ItemId`, `LocationId`, `Kind` (Receipt, Issue, Adjustment, Transfer), `Quantity` (+/−), `Balance`, `UnitCost`, `MovementDate`, `ReferenceType`, `ReferenceId`, `ReferenceLabel`, `Note`, `EventId`, `Extensions` (jsonb) | nie geändert, nie gelöscht; eindeutig (`EventId`,`ItemId`,`LocationId`), wenn `EventId` gesetzt |
| `StockReservation` | `OrderId`, `OrderNumber`, `OrderLineId`, `ItemId`, `LocationId`, `Quantity` | Index (`OrderId`), (`ItemId`); kein Audit |
| `Stocktake`, `StocktakeLine` | `LocationId`, `CountDate`, `Status` (Open, Posted); `ItemId`, `Expected`, `Counted`, `MovementId` | gebucht = unveränderlich |

### Dienste (Business)

- `StockService`: `LevelsAsync(StockQuery)`, `LevelAsync(itemId)`, `SummaryAsync()`, `BookAsync(BookingInput)`, `CountAsync(CountInput)`,
  `TransferAsync(TransferInput)`, `SetReorderLevelAsync(itemId, ReorderInput)`, `MovementsAsync(MovementQuery)`, `ReservationsAsync(itemId)`.
- `LocationService`: `ListAsync()`, `GetAsync(id)`, `SaveAsync(LocationInput)`, `DeactivateAsync(id)`. `StocktakeService`: `ListAsync()`,
  `GetAsync(id)`, `StartAsync(locationId)`, `SetCountsAsync(id, counts)`, `PostAsync(id)`, `DiscardAsync(id)`.
- `IStockReader`: `bool Available`, `LevelAsync(itemId)`, `LevelsAsync(itemIds)`, `BelowReorderLevelAsync()`; alle liefern
  `StockLevelDto` (Bestand, reserviert, verfügbar, Meldebestand, Sollbestand, Durchschnittspreis, je Lagerort).
- `IStockBooking` (Schreib-Vertrag): `bool Available`, `BookAsync(source, key, lines)` mit `source` als `StockSource`
  (`ReferenceType`, `ReferenceId`, `ReferenceLabel`, Datum, Lagerort, `AllowNegative`), `key` als Idempotenzschlüssel und `lines` als
  Positionen (`ItemId`, Menge mit Vorzeichen, `UnitCost`, `Extensions`); eine dünne Hülle um `StockService.BookAsync`. E-08, E-09,
  E-10 und E-12 buchen darüber.
- DTOs in `MatBiz.Contracts/Stock`: `StockLevelDto`, `StockSummaryDto`, `MovementDto`, `LocationDto`, `ReservationDto`, `StocktakeDto`,
  die Eingaben und die Nutzlasten `StockMovementEvent` (mit `MovementAppId`, `Extensions`) und `StockLowEvent`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/stock`, `/stock/Item`, `/stock/Movements`, `/stock/Book`, `/stock/Transfer`, `/stock/Locations`, `/stock/Locations/Edit`, `/stock/Stocktakes`, `/stock/Stocktakes/Edit` |
| API | unter `/api/apps/v1/stock`: `GET summary` (`StockSummaryDto`: Lagerwert, Artikel unter Meldebestand, reserviert, Fehlmengen), `GET levels`, `GET levels/{itemId}`, `PUT levels/{itemId}/reorder`, `GET movements`, `GET reservations`, `POST bookings`, `POST counts`, `POST transfers`, `GET/POST locations`, `PUT/DELETE locations/{id}`, `GET/POST stocktakes`, `GET/PUT/DELETE stocktakes/{id}`, `POST stocktakes/{id}/post` |
| Rechte | `stock.read`, `stock.book`, `stock.manage`, `stock.export` |
| Ereignisse | veröffentlicht `stock.movement.booked`, `stock.level.low`; behandelt `sales.order.confirmed`, `sales.order.completed`, `sales.order.cancelled` |
| Einstellungen | `stock.bookSales` (an), `stock.issueOn` (`order`; W-02 ergänzt `delivery`), `stock.valuation` (`average`) |
| Erweiterungspunkte | `IStockReader`, `IStockBooking`, Kachel (`ITile`), Reiter „Bestand" am Artikel, `ILineExtension` an der Lagerbuchung |

## Nicht im Umfang

- Lieferscheine und Abbuchen beim Ausstellen: W-02. Wareneingang buchen, Spalte „Bestellt", Filter „Unterwegs", Bestellvorschlag: W-03.
- Seriennummern und Chargen: E-02. Zuordnung Artikel zu Lagerplatz: E-15; Bestand je Platz: Vorschlag. Fertigung: E-08. Vertriebskanäle: E-03. Seiten im
  Desktop-Client: D-07. Etiketten und Scanner: D-08. Lagerberichte über die Kachel hinaus: kein Paket (Vorschlag anlegen).

## Fertig, wenn

- [x] Übernommen und grün: `StockTests.Purchasing_brings_goods_in_sales_reserves_and_takes_them_out` (Zugang hier über `IStockBooking`
      mit `Key`, weil der Wareneingang erst mit W-03 kommt) und `Goods_move_between_warehouses_and_the_source_never_goes_below_zero`.
- [x] Neuer Test `Two_bookings_at_once_lose_nothing`: 20 gleichzeitige Buchungen ergeben genau die Summe; das Journal hat 20 Zeilen.
- [x] Neue Tests `An_event_delivered_twice_books_once`, `A_booking_with_the_same_source_and_key_books_once` (`IStockBooking`), `The_journal_cannot_be_changed_or_deleted`,
      `Falling_below_the_reorder_level_is_one_event_until_it_recovers`,
      `A_posted_stocktake_books_only_the_differences_and_never_changes`; reine Tests `StockRulesTests` in den Domain-Tests.
- [x] Vertragstest: die Endpunkte unter `/api/apps/v1/stock` stehen in `tests/contracts`; `PUT` mit alter `revision` antwortet `409`;
      `GET changes` nennt einen gebuchten Bestand; die beiden Ereignisse stehen in `tests/contracts/events.json`.
- [x] Ende zu Ende (Playwright, Rahmen aus F-06): Lagerort anlegen, Zugang buchen, Auftrag bestätigen, „reserviert" und „verfügbar"
      stimmen, Umbuchung, Inventurliste buchen; die Seite ist bei 390 px bedienbar.
- [x] Modul aus: Menü, Seiten und API antworten nicht mehr (404 `module_off`), `IStockReader.Available` ist falsch, die Daten bleiben;
      nach dem Einschalten stehen die Reservierungen der offenen Aufträge wieder da.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- `StockService.Rows()` und `Movements()` geben in Generation 2 `IQueryable` heraus; hier nehmen die Dienste Abfrage-Objekte und liefern
  Seiten von DTOs (`ListRequest` aus K-12 geht in den Dienst). K-07 stellt mindestens einmal zu; einmalig macht die Buchung der Index.
- Reserviert wird im Standardlagerort. „Verfügbar" ist Bestand minus Reservierung und darf negativ sein (Fehlmenge, im Mockup rot).
  Der Meldebestand gilt je Artikel über alle Lagerorte. Reservierungen stehen nie im Journal; die Karte „Letzte Bewegungen" vereint beides.
- Entscheidung des Inhabers: Bewertet wird zum gleitenden Durchschnitt; der Plan rechnet damit, andere Verfahren sind nicht vorgesehen.

## Umsetzung (23.12.2026)

- **Versionen:** Contracts 0.44.0 (`Stock/`, `IItemReader.SeesPurchasePrices` und `TrackedAsync`), Domain 0.20.0 (`Stock/StockRules.cs`).
- **Reihenfolge der Sperren**, für alle, die hier buchen: erst wofür gebucht wird (Auftrag `LockOrderAsync`, Inventur, Schlüssel der Buchung), dann die
  Lagerorte nach `Id`, dann die Artikel nach `ItemId` (ihre Zeile in `StockSetting` ist die Sperre), dann die Bestände eines Artikels nach Lagerort.
  Die Reihenfolge der Zeilen einer Buchung ist egal. Bewiesen: `Bookings_of_the_same_items_in_opposite_order_never_wait_for_each_other`.
- **Einmal buchen:** Neue Tabelle `StockBooking` mit eindeutigem (`CompanyId`, `Key`). Der Schlüssel wird vor allem anderen eingetragen; ein zweiter
  Arbeiter wartet dort und bucht nichts. Schlüssel ist die Id des Ereignisses oder ein Hash aus `ReferenceType`, `ReferenceId` und `key`.
  **Abweichung:** Der eindeutige Index des Journals hat zusätzlich `LineNo`, damit derselbe Artikel in einer Buchung zweimal vorkommen darf.
- **Reservierung = was der Auftrag jetzt sagt:** `OrderStock.SyncAsync` liest den Auftrag über `IDocuments`, nie aus der Nutzlast (Ereignisse kommen doppelt
  und nicht immer in ihrer Reihenfolge). Nur wenn das Modul `sales` aus ist, gilt die Nutzlast. Abgeschlossen: Reservierung weg, Abgang am Lagerort der
  Reservierung, sonst am Standardlagerort; eine Position mit negativer Menge kommt zurück. `OrderStates` sind klein geschrieben (V-06).
- **Namen aus V-06/V-04:** `SalesDocumentEvent.Lines[].ItemAppId` und `LineAppId`; die Reservierung hält `OrderLineId` = `LineAppId`.
- **Artikel, die erst später geführt werden:** Ein Auftrag merkt sich an `StockSetting.LeftOut`, dass er einen nicht geführten Artikel ausgelassen hat.
  `items.item.updated` (`StockItemHandler`) fragt den Artikel, wie er jetzt ist, und rechnet die Reservierungen nur dann neu, wenn das nicht mehr zusammenpasst;
  eine Preisänderung kostet einen Blick. Aufträge und dieser Handler schließen sich je Artikel gegenseitig aus (`ShareItemsAsync`, `FollowItemAsync`, in der
  Reihenfolge der Sperren zwischen Auftrag und Lagerorten).
- **`sales` nach `stock` eingeschaltet:** `kernel.module.enabled` (`StockModuleHandler`) rechnet die Reservierungen neu; andersherum tut es `OnEnabledAsync`.
- **Auftragsnummern** sieht nur, wer die Art des Belegs lesen darf (`StockContext.HiddenDocuments`, das `ReadPermission` des Belegtyps): sonst sind Nummer und
  Ids in `ReservationDto` und `MovementDto` `null`, auch auf den Seiten und in `GET changes`, und Suche und Sortierung kennen sie nicht. Lagerorte und Inventuren
  bleiben sichtbar. Die Ereignisse tragen den Bezug weiter.
- **Gelöschte und nicht mehr geführte Artikel** halten einen Lagerort nicht fest und zählen dort nicht mit; ihre Reservierungen schon, bis der Auftrag endet.
- **Einstellungen** wirken beim nächsten Ereignis oder beim Wiedereinschalten; eine geänderte `stock.bookSales` räumt nichts rückwirkend auf.
- **Lagerwert:** Bis ein Zugang mit `UnitCost` kommt, gilt der Einkaufspreis des Artikels. Der erste solche Zugang mischt sich mit dem, was schon da liegt, zu
  diesem Preis (gelesen als System der Firma, egal wer bucht; gezeigt wird er nur mit dem Recht); kennt niemand einen, gilt sein Preis für alles. Zugänge ohne
  `UnitCost` ändern den Durchschnitt nicht. Bei leerem oder negativem Bestand ist der Preis des Zugangs der neue Durchschnitt. Gerundet wird nur in der Anzeige (gespeichert sechs Stellen).
- **Wer Kosten sieht:** `IItemReader.SeesPurchasePrices` (Einstellung `items.usePurchasePrices` und Recht `items.purchase_prices`). Ohne es sind `UnitCost`,
  `AverageCost` und `Value` überall `null`, ein mitgeschicktes `UnitCost` wird nicht übernommen. **Kein Ereignis trägt Kosten**: Regeln und Webhooks
  lesen es ohne Recht. `IStockBooking` nimmt `UnitCost` immer an (der Aufrufer ist ein Modul).
- **Meldebestand** gegen den Bestand über alle Lagerorte, nicht gegen „verfügbar" (so der Umfang). `StockLevelDto.Revision` ist die Revision des
  Meldebestands; Buchungen machen sie nicht alt.
- **Inventur, Abweichung:** Der Sollbestand ist nicht eingefroren, sondern wird mit jeder Zählung neu gelesen; was während des Zählens verkauft wird, ist
  keine Differenz. Je Lagerort eine offene Inventur. „Abschließen" bucht alle Differenzen oder keine; nicht gezählte Artikel bleiben, wie sie sind.
  Eine Einzelzählung (`CountAsync`) während einer offenen Inventur rechnet ihre Differenz dort an, damit sie nicht zweimal gebucht wird.
- **`Idempotency-Key`, für alle Module:** Ein Aufruf mit Schlüssel läuft zu Ende, auch wenn der Client weg ist (`IdempotencyFilter`). Ohne das war eine Buchung
  gebucht, ihr Schlüssel wieder frei, und die Wiederholung buchte noch einmal.
- **Listen über einen Datensatz, für alle:** `ListViews.Page(…, about:)` hält Angaben wie `item=<id>` in jeder Adresse der Liste (Suche, Filter, Sortierung, Seiten,
  Ansichten, „Ansicht speichern"); sie gehören nicht zur Ansicht. `/stock/Movements?item=<id>` sind die Bewegungen eines Artikels.
- **Keine Bearbeitung in Tabellen** (LIST-01): `/stock/Stocktakes/Line` zählt einen Artikel („Speichern und nächste" geht zum nächsten ungezählten),
  `/stock/Reorder` setzt den Meldebestand, `/stock/Count` ist die Einzelzählung. Die Zählseite schickt keine Revision: Mehrere zählen gleichzeitig.
- **Seiten:** Die Lagerorte sind Pillen über der Liste; „Reserviert" und „Unter Meldebestand" sind die Kennzahlen selbst (`show=reserved`, `show=low`) und
  der Filter der Liste. „Letzte Bewegungen" zeigt Buchungen und Reservierungen zusammen (`StockService.LatestAsync`), das Lagerjournal nur Buchungen.
  „Bestellt" und „Unterwegs" fehlen bis W-03.
- **Feature** heißt `stock.levels` (Namen von Features beginnen mit der Id des Moduls und einem Punkt).
- **Rechte:** `stock.book` = Zugang, Abgang, Umbuchung, Zählung, Inventur; `stock.manage` = Lagerorte und Meldebestände.
- **Listen, für alle:** `BizTable.Column(…, keepLabel: true)` behält am Telefon die Überschrift vor dem Wert (Zahlen, die ohne sie nichts sagen).
- **Demodaten:** drei Lagerorte des Mockups, Bestände der Artikel, die V-02 anlegt (die übrigen Artikel des Mockups gibt es dort nicht). Der Seeder verträgt
  eine laufende App, die den ersten Auftrag schon gebucht hat; so läuft es in `serve.mjs`.

**Für W-02 (Lieferschein):** Über `IStockBooking` buchen, `ReferenceType = "sales.delivery"`, `key` = Id des Ereignisses, `AllowNegative` an.
`stock.issueOn` bekommt den Wert `delivery` (`StockModule.IssueOn`); `OrderStock.IssuesOnOrder` bucht dann beim Abschluss nichts ab. Die Reservierung muss
von der offenen Menge kommen: in `OrderStock.ReadAsync` statt `Quantity` die Menge aus `IDocuments.OpenQuantitiesAsync`, und bei jedem Lieferschein
`SyncAsync` für seinen Auftrag. Wer Reservierungen ändert, nimmt vorher `StockSql.LockOrderAsync`.

**Für W-03 (Einkauf):** Wareneingang über `IStockBooking` mit `UnitCost` in der Währung der Firma und `ReferenceType = "purchasing.order"`; der Bestellvorschlag
liest `IStockReader.BelowReorderLevelAsync` (Menge bis `TargetLevel`) und hört auf `stock.level.low`. Spalte „Bestellt" und Filter „Unterwegs" kommen in
`StockLists.LevelSpec` und `StockRowDto`.

**Für E-08 (Produktion), E-09, E-10, E-12:** Verbrauch negativ, Fertigware positiv mit `UnitCost`, in einer Buchung. Den Durchschnittspreis gibt
`IStockReader.LevelAsync` nur dem System oder jemandem mit dem Recht für Einkaufspreise; er darf nicht in ein Ereignis.

**Für E-02 (Serien, Chargen):** `ILineExtension` mit `LineScope("stock.movement", true)`; „Buchen" zeichnet und prüft ihre Felder schon, die Daten stehen in
`StockMovement.Extensions` und in `StockMovementEvent.Extensions` (dort nichts ablegen, was nicht jeder lesen darf). `LineContext.LineId` ist die Id der Bewegung.

**Für D-07 (Desktop):** Alles steht in `docs/API.md`, Abschnitt `stock`. `GET changes` antwortet für `stock.level` und `stock.setting` mit dem `StockLevelDto` des
Artikels: ein Datensatz je `itemId`, nicht je Zeile. Buchungen antworten `201` und werden mit `Idempotency-Key` gefahrlos wiederholt; `below_zero` steht am
Feld `Quantity`. `ReservationDto.OrderId`, `OrderNumber` und `OrderLineId` und der Bezug einer Bewegung sind `null` für jemanden, der den Beleg nicht lesen darf:
dann ohne Spalte „Auftrag" zeichnen.
