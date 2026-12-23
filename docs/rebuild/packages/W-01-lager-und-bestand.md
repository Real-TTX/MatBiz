---
id: W-01
title: Modul Lager & Bestand
phase: W
lane: server
repo: MatBiz
size: L
depends: [V-02, V-06, K-07]
status: in-arbeit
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

- [ ] Übernommen und grün: `StockTests.Purchasing_brings_goods_in_sales_reserves_and_takes_them_out` (Zugang hier über `IStockBooking`
      mit `Key`, weil der Wareneingang erst mit W-03 kommt) und `Goods_move_between_warehouses_and_the_source_never_goes_below_zero`.
- [ ] Neuer Test `Two_bookings_at_once_lose_nothing`: 20 gleichzeitige Buchungen ergeben genau die Summe; das Journal hat 20 Zeilen.
- [ ] Neue Tests `An_event_delivered_twice_books_once`, `A_booking_with_the_same_source_and_key_books_once` (`IStockBooking`), `The_journal_cannot_be_changed_or_deleted`,
      `Falling_below_the_reorder_level_is_one_event_until_it_recovers`,
      `A_posted_stocktake_books_only_the_differences_and_never_changes`; reine Tests `StockRulesTests` in den Domain-Tests.
- [ ] Vertragstest: die Endpunkte unter `/api/apps/v1/stock` stehen in `tests/contracts`; `PUT` mit alter `revision` antwortet `409`;
      `GET changes` nennt einen gebuchten Bestand; die beiden Ereignisse stehen in `tests/contracts/events.json`.
- [ ] Ende zu Ende (Playwright, Rahmen aus F-06): Lagerort anlegen, Zugang buchen, Auftrag bestätigen, „reserviert" und „verfügbar"
      stimmen, Umbuchung, Inventurliste buchen; die Seite ist bei 390 px bedienbar.
- [ ] Modul aus: Menü, Seiten und API antworten nicht mehr (404 `module_off`), `IStockReader.Available` ist falsch, die Daten bleiben;
      nach dem Einschalten stehen die Reservierungen der offenen Aufträge wieder da.
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- `StockService.Rows()` und `Movements()` geben in Generation 2 `IQueryable` heraus; hier nehmen die Dienste Abfrage-Objekte und liefern
  Seiten von DTOs (`ListRequest` aus K-12 geht in den Dienst). K-07 stellt mindestens einmal zu; einmalig macht die Buchung der Index.
- Reserviert wird im Standardlagerort. „Verfügbar" ist Bestand minus Reservierung und darf negativ sein (Fehlmenge, im Mockup rot).
  Der Meldebestand gilt je Artikel über alle Lagerorte. Reservierungen stehen nie im Journal; die Karte „Letzte Bewegungen" vereint beides.
- Entscheidung des Inhabers: Bewertet wird zum gleitenden Durchschnitt; der Plan rechnet damit, andere Verfahren sind nicht vorgesehen.
