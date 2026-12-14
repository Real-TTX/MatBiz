---
id: E-08
title: Produktion
phase: E
lane: server
repo: MatBiz
size: M
depends: [W-01]
status: offen
---

# E-08 · Produktion

## Ziel

Ein Betrieb, der aus Teilen etwas herstellt, pflegt je Artikel eine Stückliste und fertigt über Fertigungsaufträge: Der Auftrag kopiert
die Komponenten mal der Menge, und sein Abschluss bucht die Komponenten aus dem Lager und das fertige Produkt hinein, jedes genau
einmal. Das Modul `production` ist eine Erweiterung; die Regeln kommen mit ihrem Test aus dem geparkten Modul von Generation 2.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3, 5.1 und 5.5.
- Vorlage in Generation 2 (Branch `gen2`), seit 1.11.2026 geparkt und seither nicht an die Plattform angepasst:
  - `parked/Modules/MatBiz.Modules.Production/Data/ProductionDbContext.cs`: `Bom`, `BomLine`, `ProductionOrder`, `OrderComponent`,
    `OrderStatus`. Das Lesemodell `ProductRef` und die Tabelle `NumberSequence` kommen nicht mit.
  - `parked/Modules/MatBiz.Modules.Production/Services/ProductionService.cs`: `SaveBomAsync` (Prüfungen der Stückliste),
    `ContainsAsync` (kein Artikel in seinem eigenen Baum, bis ganz nach unten), `CreateOrderAsync`, `StartAsync`, `CompleteAsync`,
    `CancelAsync`, `IsOpen`, `Payload`; dazu `ProductionTile`, `ProductionSearch`, `OrderExport`.
  - `parked/Modules/MatBiz.Modules.Production/ProductionModule.cs` (Rechte, Ereignisse, Menü), `Api/ProductionApi.cs`,
    `Areas/production/Pages/` (`Index`, `Details`, `New`, `Boms`).
  - `src/Modules/MatBiz.Modules.Stock/Services/StockBooker.cs`, Fall `"production.order.completed"`: so hat das Lager in
    Generation 2 gebucht (Komponenten als `Issue`, das Produkt als `Receipt`, je Ereignis einmal).
  - `parked/tests/ProductionTests.cs`: ein Test, der mitkommt.
- Pakete W-01 (`IStockReader`, `StockService.BookAsync`, `EventId` als Schlüssel), V-02 (`IItemReader`), K-07 (Outbox), K-08 (`INumbers`).

## Umfang

1. Projekt `src/Modules/MatBiz.Production` mit `Models/`, `Data/` (internal: `ProductionDbContext : BizDbContext`, Schema `production`,
   erste Migration), `Business/` und `ProductionModule : IBizModule`: Id `production`, `Tier = Extension`, Bereich „Ware“,
   `Requires = [items, stock]`, `Uses = [tracking]`, Symbol `layers`. Nummernkreis `production.order` (Muster `FA-{NNNNN}`), Menü
   („Fertigungsaufträge“, „Stücklisten“), Rechte, Ereignisse, Einstellungen, Kachel, Suche, Feature `production`.
2. Reine Regeln nach `MatBiz.Domain/Production/BomRules.cs`: Prüfung einer Stückliste (mindestens eine Komponente, jede Menge größer
   als 0 und höchstens 1.000.000, jede Komponente nur einmal, der Artikel nicht in seinem eigenen Baum), Bedarf eines Auftrags
   (Komponentenmenge × Auftragsmenge, drei Nachkommastellen), Herstellkosten je Stück aus den Einstandspreisen der Komponenten.
3. Stücklisten: eine je Artikel, mit Notiz. Artikel und Komponenten kommen über `IItemReader`; eine Leistung wird nicht gefertigt und
   ist keine Komponente. Mehrstufig heißt: Eine Komponente darf selbst eine Stückliste haben; sie wird mit einem eigenen Auftrag
   gefertigt, der Auftrag löst nur die erste Stufe auf.
4. Fertigungsauftrag: Artikel, Menge, geplanter Start, Termin (nicht vor dem Start), Notiz. Beim Anlegen werden Nummer, Artikeltext,
   Einheit und die Komponenten mit ihrem Bedarf als Momentaufnahme kopiert; eine spätere Änderung der Stückliste ändert offene
   Aufträge nicht. Ohne Stückliste gibt es keinen Auftrag.
5. Ablauf `Planned` → `Started` → `Completed`, daneben `Cancelled` (nur mit Grund, nur solange offen). Solange der Auftrag läuft, lassen
   sich die Ist-Mengen der Komponenten ändern (Mehrverbrauch, Ausschuss); beim Abschluss wird die gefertigte Menge genannt (Vorgabe:
   die Auftragsmenge). Nach dem Abschluss ändert sich nichts mehr.
6. Fehlteile: Die Detailseite zeigt je Komponente Bedarf, Bestand und verfügbare Menge aus `IStockReader`. Mit der Einstellung
   `requireComponents` (Vorgabe aus) lehnt der Abschluss ab, wenn eine Komponente fehlt; sonst bucht das Lager ins Minus, und der
   Fehlbestand bleibt dort sichtbar.
7. Buchen: `CompleteAsync` setzt den Status und veröffentlicht `production.order.completed` (mit Ist-Mengen und gefertigter Menge) in
   einer Transaktion. Der Handler `ProductionStockHandler` **in diesem Modul** nimmt das eigene Ereignis und bucht über den
   Buchungsvertrag des Lagers: je Komponente ein Abgang, für das Produkt ein Zugang mit den Herstellkosten als `UnitCost`, Verweis
   `production.order` mit Nummer, die Id des Ereignisses als Schlüssel für die Einmaligkeit. Scheitert die Buchung, liefert die
   Outbox erneut zu; doppelt gebucht wird nie.
8. Buchungsvertrag: `IStockBooking.BookAsync(source, key, lines)` aus `MatBiz.Contracts/Stock` (W-01; Quelle mit Lagerort und
   `AllowNegative`, Idempotenzschlüssel, Positionen mit Vorzeichen). Am Lager wird nichts geändert. Ist `stock` aus, lässt sich
   `production` nicht einschalten (`Requires`).
9. Seiten in `src/MatBiz.Web/Areas/production/Pages` mit dem Listen-Baukasten (K-12): `Index` (Aufträge mit Status, Termin,
   überfällig), `Details` (Komponenten mit Bedarf, Ist, verfügbar; Knöpfe Starten, Abschließen, Stornieren), `Edit` (neuer Auftrag),
   `Boms` (Liste), `Boms/Edit` (Stückliste eines Artikels als eigene Seite). Reiter „Stückliste“ und „Fertigung“ am Artikel
   (`IRecordTabs`), Kachel „Offene Fertigungsaufträge / überfällig“ (`ITile`), CSV-Quelle „Fertigungsaufträge“ nach `OrderExport`
   (`IExportSource`, K-21).
10. API in `src/MatBiz.Web/Api/production`; Texte in `Resources/Texts/production.de.json` und `production.en.json` (die festen
    deutschen Fehlersätze aus Generation 2 werden Textschlüssel); Vertragsdateien; Demodaten.

### Daten

Schema `production`, Pflichtspalten aus ARCHITECTURE 5.1; Artikel nur als `AppId` (uuid) ohne Fremdschlüssel.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `Bom` | `ItemId`, `Notes` (bis 2000) | eine je Artikel und Firma (eindeutig unter den nicht gelöschten Zeilen) |
| `BomLine` | `BomId`, `ComponentId`, `Quantity` numeric(14,3) je Stück | eindeutig (`BomId`, `ComponentId`) |
| `ProductionOrder` | `Number`, `ItemId`, `ItemNumber`, `ItemName`, `Unit`, `Quantity`, `CompletedQuantity`, `Status` (Planned, Started, Completed, Cancelled), `PlannedStart`, `DueDate`, `CompletedDate`, `UnitCost`, `Notes`, `CancelReason` | `Number` eindeutig je Firma; Index (`CompanyId`, `Status`, `DueDate`) |
| `OrderComponent` | `OrderId`, `ComponentId`, `ComponentNumber`, `ComponentName`, `Unit`, `Quantity` (Soll), `ActualQuantity` (Ist) | Fremdschlüssel im eigenen Schema |

### Dienste (Business)

- `BomService`: `ListAsync(BomQuery)`, `FindAsync(itemId)`, `SaveAsync(itemId, BomInput, revision)`, `DeleteAsync(itemId, revision)`,
  `WhereUsedAsync(componentId)`.
- `ProductionOrderService`: `ListAsync(ProductionOrderQuery)`, `FindAsync(id)` (mit Bestand je Komponente), `CreateAsync(ProductionOrderInput)`,
  `UpdateAsync(id, ProductionOrderInput, revision)` (nur `Planned`), `SetActualAsync(id, componentId, quantity)`, `StartAsync(id)`,
  `CompleteAsync(id, CompleteInput)`, `CancelAsync(id, reason)`.
- DTOs in `MatBiz.Contracts/Production`: `BomDto`, `BomInput`, `BomLineDto`, `ProductionOrderDto` (mit `IsOverdue`, `Components`),
  `ProductionOrderInput`, `OrderComponentDto` (Soll, Ist, Bestand, verfügbar), `CompleteInput`, `ProductionOrderEvent`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/production`, `/production/Details`, `/production/Edit`, `/production/Boms`, `/production/Boms/Edit` |
| API | unter `/api/apps/v1/production`: `GET boms`, `GET/PUT/DELETE boms/{itemId}`, `GET boms/where-used/{componentId}`, `GET/POST orders`, `GET/PUT orders/{id}`, `PUT orders/{id}/components/{componentId}`, `POST orders/{id}/start`, `POST orders/{id}/complete`, `POST orders/{id}/cancel` |
| Rechte | `production.read`, `production.write` (Aufträge), `production.boms` (Stücklisten pflegen) |
| Ereignisse | veröffentlicht `production.order.created`, `production.order.started`, `production.order.completed` (mit verbrauchten Komponenten), `production.order.cancelled`; behandelt das eigene `production.order.completed` |
| Einstellungen | `requireComponents` (Vorgabe aus), `bookStock` (Vorgabe an; aus = Fertigung ohne Lagerbuchung) |
| Erweiterungspunkte | `IRecordTabs` am Artikel, `ITile`, Suche nach Auftragsnummer und Artikel; Feature `production` |

## Nicht im Umfang

- Journal, Bestand, Lagerwert und der Buchungsvertrag `IStockBooking` selbst: W-01. Dieses Paket ändert am Lager nichts.
- Chargen und Seriennummern der Komponenten und des Produkts: E-02 (hängt an der Lagerbewegung mit dem Verweis auf den Auftrag).
- Material für offene Aufträge reservieren, Bedarf aus Kundenaufträgen ableiten (MRP), Arbeitspläne, Maschinen, Kapazitäten,
  Rückmeldung von Arbeitszeit: je ein Vorschlagspaket. Bestellvorschläge für fehlende Komponenten liefert W-03 über den Meldebestand.
- Rezepturen, Allergene und die Vorauswahl der Branche Produktion: B-04. Seiten im Desktop-Client: ein späteres D-Paket.

## Fertig, wenn

- [ ] `ProductionTests.An_order_consumes_components_and_makes_the_article` ist aus `parked/tests/ProductionTests.cs` übernommen und
      auf `/api/apps/v1/production` umgestellt: kein Auftrag ohne Stückliste, keine Leistung, kein Artikel im eigenen Baum, `FA-00001`,
      zwölf Beine für drei Werkbänke, Stornieren nur mit Grund, zweimal Abschließen abgelehnt, danach Bestand 3, 7 und 28.
- [ ] `BomRulesTests` in den Domain-Tests: die Prüfungen der Stückliste, der Kreis über drei Stufen, Bedarf und Herstellkosten.
- [ ] `ProductionStockTests.A_completion_delivered_twice_books_once`: Das Ereignis zweimal zustellen ändert den Bestand einmal.
- [ ] `ProductionStockTests.Actual_quantities_and_the_made_quantity_are_what_gets_booked` und
      `…With_require_components_a_missing_part_stops_the_completion`; `ProductionOrderTests.A_changed_bom_leaves_open_orders_alone`.
- [ ] `ProductionApiTests`: `409` bei alter `revision`, `403` ohne Recht (Stücklisten nur mit `production.boms`), `404 module_off`.
- [ ] `ProductionModuleTests`: `production` lässt sich ohne `stock` nicht einschalten; ausgeschaltet ist alles weg, die Daten bleiben.
- [ ] Ende zu Ende im Rahmen aus F-06: Stückliste anlegen, Auftrag anlegen, starten, Ist-Menge ändern, abschließen; das Lager zeigt
      die Bewegungen mit dem Verweis auf den Auftrag; die Seiten sind bei 390 px bedienbar.
- [ ] Texte deutsch und englisch, Vertragstest und Ereigniskatalog aktualisiert, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Die geparkte Vorlage ist eine Quelle für Regeln, nicht für den Aufbau: `Orders()`, `Products()` und `Boms()` geben `IQueryable`
  heraus, die API baut EF-Abfragen, und der Meldesatz „noch nicht eingelesen“ gehört zum Lesemodell, das es nicht mehr gibt.
- In Generation 2 kannte das Lager das Ereignis der Fertigung. Im Neubau soll ein Kernmodul keine Erweiterung kennen; deshalb bucht
  die Fertigung selbst über den Schreib-Vertrag `IStockBooking` aus W-01. Denselben Vertrag nutzen E-09 (Material), E-10 (Kasse)
  und E-12 (Vermietung).
- Fertigung und Lager schreiben in zwei Schemas, also nicht in einer Transaktion. Die Einmaligkeit hält das Lager über den Schlüssel
  (`EventId` je Artikel und Lagerort, W-01), die Wiederholung die Outbox; der Test wartet auf den Zusteller wie in Generation 2.
- Gebucht wird im Standardlagerort. Herstellkosten: der Durchschnittspreis aus `IStockReader` (`StockLevelDto`, W-01); fehlt er,
  gilt der Einkaufspreis aus `IItemReader`. Fehlt beides, bleibt `UnitCost` leer, und die Seite sagt das.
- `CompleteAsync` nimmt eine Zeilensperre auf den Auftrag (`FOR UPDATE`), damit zwei gleichzeitige Abschlüsse nur ein Ereignis ergeben.
