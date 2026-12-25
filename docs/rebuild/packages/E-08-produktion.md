---
id: E-08
title: Produktion
phase: E
lane: server
repo: MatBiz
size: M
depends: [W-01]
status: fertig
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

- [x] `ProductionTests.An_order_consumes_components_and_makes_the_article` ist aus `parked/tests/ProductionTests.cs` übernommen und
      auf `/api/apps/v1/production` umgestellt: kein Auftrag ohne Stückliste, keine Leistung, kein Artikel im eigenen Baum, `FA-00001`,
      zwölf Beine für drei Werkbänke, Stornieren nur mit Grund, zweimal Abschließen abgelehnt, danach Bestand 3, 7 und 28.
- [x] `BomRulesTests` in den Domain-Tests: die Prüfungen der Stückliste, der Kreis über drei Stufen, Bedarf und Herstellkosten.
- [x] `ProductionTests.A_completion_delivered_twice_books_once_even_after_a_crash_in_between`: Das Ereignis zweimal zustellen ändert den Bestand einmal.
- [x] `ProductionTests.Actual_quantities_are_what_gets_booked_and_held` und
      `…With_require_components_a_missing_part_stops_the_completion`; `…A_changed_bill_leaves_open_orders_alone_until_somebody_takes_it_over`.
- [x] `ProductionAccessTests.The_api_does_what_the_pages_do` und die Nachbarn: `409` bei alter `revision`, `403` ohne Recht (Stücklisten nur mit `production.boms`), `404 module_off`.
- [x] `ProductionAccessTests.Switched_off_nothing_is_held_and_switched_on_again_it_is`: `stock` lässt sich nicht ausschalten, solange `production` an ist (`Requires`); ausgeschaltet ist alles weg, die Daten bleiben.
- [x] Ende zu Ende im Rahmen aus F-06: Stückliste anlegen, Auftrag anlegen, starten, Ist-Menge ändern, abschließen; das Lager zeigt
      die Bewegungen mit dem Verweis auf den Auftrag; die Seiten sind bei 390 px bedienbar.
- [x] Texte deutsch und englisch, Vertragstest und Ereigniskatalog aktualisiert, Architekturtests grün, Build ohne Warnung.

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

## Umsetzung

MatBiz.Contracts 0.66.0, MatBiz.Domain 0.38.0, Ablauf `tests/e2e/flows/80-production.mjs`.

### Was es gibt

- **Stückliste** je Artikel, jede Komponente auf eigener Seite („Speichern und nächste"). Kein Kreis über alle Stufen, auch nicht, wenn zwei gleichzeitig speichern (Sperre je Firma).
- **Auftrag** `Planned` → `Started` → `Completed`, daneben `Cancelled` mit Grund. Er kopiert die Komponenten. Ändert sich die Stückliste danach, sagt es ein geplanter Auftrag, und ein Knopf übernimmt sie.
- **Fertig melden** ganz oder in Teilen (`ProductionOutput`), **Zurücknehmen** mit Grund. Die Seite nennt das Material, bevor sie bucht.
- **Rest nicht mehr fertigen** fragt nach dem restlichen Material: zurück ins Lager (Vorgabe) oder verbraucht.
- Reiter „Stückliste" und „Fertigung" am Artikel, Kachel, Suche, CSV, `GET changes`, Demo (Aktiv-Subwoofer).

### Wie gebucht wird

- `ProductionStock.SyncAsync` macht das Lager so, wie der Auftrag es sagt. Es läuft gleich nach dem Speichern, mit jedem eigenen Ereignis noch einmal, stündlich und beim Einschalten des Moduls.
  Scheitert das Lager, bleibt die Meldung „Wird gebucht", und die Outbox versucht es wieder.
- Eine Meldung ist **eine** Buchung: alle Komponenten hinaus, der Artikel herein. Schlüssel im Lager ist die Id der Meldung. Ein Absturz zwischen Buchung und Vermerk bucht deshalb nichts zweimal.
- Die Kosten je Stück werden **vor** dem ersten Versuch festgeschrieben, damit ein zweiter Versuch dieselben nimmt. Komponente: Durchschnittspreis, sonst Einkaufspreis. Fehlt einer, bleiben sie leer.
- Ein Teil nimmt seinen Anteil an der tatsächlichen Menge; was gerundet wurde, gleicht der nächste aus, der letzte nimmt den Rest. Komponenten mit Seriennummern gehen in ganzen Stücken.
- Mehr als bestellt nimmt entsprechend mehr. Hat jemand die tatsächliche Menge gesetzt, gilt die.
- Verbrauchtes Material ist eine Meldung mit 0 Stück. Sie bucht nur Komponenten; ihr `UnitCost` ist, was sie zusammen kosten, und geht in die Kosten je Stück des Auftrags ein.
- Reservierung und Buchung sind im Lager **eine** Transaktion (`StockSource.Holds`), deshalb stimmt „verfügbar" in jedem Ereignis des Lagers.
- Scheitert ein Auftrag beim stündlichen Lauf oder beim Einschalten, steht es im Protokoll, und die anderen laufen weiter.
- Doppelklick: `RequestId`. Zwei Personen: Zeilensperre und `revision`.

### Entscheidungen

- **Eigene Tabellen, keine Belegart.** Ein Auftrag hat keinen Kontakt, keinen Preis und keine eingetippten Positionen; `MovesGoods` und `OnlyFromSource` hätten hier nur Ausnahmen gebraucht.
- **Das Lager wurde doch etwas geändert** (der Auftrag verlangt Reservierung und Rücknahme): `IStockBooking.ReverseAsync` und `ReserveAsync`, `IStockReader.HeldByAsync`, `StockBooking.ReversalOf`,
  `StockReservation.ReferenceType` (Migration `StockHolds`, bisherige Zeilen gelten als Kundenauftrag). Die Reservierungen eines ausgeschalteten Moduls gibt das Lager frei.
- Die Karte „Letzte Bewegungen" gibt Reservierungen höchstens die Hälfte der Plätze, solange es genug Buchungen gibt (`StockService.LatestAsync`). Ein Auftrag hält je Komponente eine Zeile und verdrängte sonst alle Buchungen.
- Eine Rücknahme bringt genau die Nummern zurück, die hinausgingen (`StockJournalEntry.Reverses`), und nimmt den Artikel zu den Kosten heraus, mit denen er kam. Auch die Komponenten kommen mit den Kosten
  zurück, mit denen sie gingen: Der Abgang merkt sie sich in der Bewegung. Sonst bleibt die Regel aus W-01, ein Zugang ohne Kosten lässt den Durchschnitt stehen.
- Mehr als 10.000.000 von einer Komponente kann das Lager nicht buchen. Ein solcher Auftrag wird beim Anlegen abgelehnt, mit dem Namen der Komponente.
- Ein Artikel, der gelöscht ist oder für den kein Bestand geführt wird, lässt sich weder anlegen noch fertig melden. Geschieht es erst zwischen Meldung und Buchung, wartet die Meldung, denn Komponenten gehen nie allein.
- Nummern von Aufträgen nennen Lagerjournal und Rückverfolgung nur dem, der `production.read` hat, auch bei ausgeschaltetem Modul.
- Die Stückliste eines gelöschten Artikels bleibt in der Liste und lässt sich dort löschen (`BomDto.IsGone`).
- `UnitCost` steht an der Meldung, der Auftrag zeigt den Durchschnitt seiner Meldungen. Verbrauchte Mengen werden gerechnet, nicht gespeichert.
- Rezeptwechsel mitten im Auftrag gibt es nicht: Läuft er, ändert man die tatsächliche Menge. Eine neue Komponente braucht einen neuen Auftrag.
- Das Feature heißt `production.orders` (nie die bloße Modul-Id). Symbol `wrench`; `layers` gehört den Chargen.
- `production.requireComponents` prüft den Bestand am Standardlagerort, denn dort wird gebucht, und lässt je Firma nur eine Meldung oder Buchung zur Zeit durch.
- Meldungen ohne Lagerbuchung (`production.bookStock` aus) bleiben für immer ohne, auch wenn die Einstellung wieder an ist.

### Bekannte Grenzen

- Gebucht wird nur am Standardlagerort. Mehrstufig fertigt man mit einem Auftrag je Stufe.
- Zurückgenommen wird mit dem heutigen Tag. Ist der Artikel schon verkauft, geht der Bestand ins Minus wie überall im Lager.
- Eine Stückliste ist kein Treffer der Suche; man findet sie über den Artikel.
- Verbrauchtes Material ändert den Durchschnittspreis der schon gebuchten Stücke nicht, nur die Kosten am Auftrag.
- Ist gar nichts gelungen, meldet man 0 Stück mit „Auftrag damit abschließen"; einen eigenen Knopf gibt es dafür nicht.

### Für spätere Pakete

- E-09, E-10, E-12: Wer reserviert und bucht, gibt der Buchung mit `StockSource.Holds` mit, was der Vorgang danach noch hält. `ReserveAsync(source, lines)` setzt, was ein Vorgang hält (leer gibt frei); `ReferenceType` muss mit `<modul>.` beginnen. `ReverseAsync(source, key)` nimmt die Buchung mit diesem Schlüssel
  genau einmal zurück.
- `_LineFields.cshtml` mit `LineFieldsModel` zeichnet die Felder von `ILineExtension` in jedem Formular, auch mehrere Positionen in einem.
- B-04: Rezepturen setzen auf `Bom` auf.

## Geprüft

- Server: 141 Tests, darunter alle der Fertigung (`ProductionTests`, `ProductionEdgeTests`, `ProductionAccessTests`, `ProductionTrackingTests`), Architektur, Texte und Verträge; dazu in derselben Runde
  Lager, Rückverfolgung und Seiten. Domain: `BomRulesTests` (8).
- Zu jeder Korrektur aus der Durchsicht gibt es einen eigenen Test in `ProductionEdgeTests` oder `BomRulesTests`.
- Ende zu Ende: `80-production.mjs` bei 1360 px hell und 390 px dunkel, 290 Prüfungen; alle Bilder in beiden Größen angesehen.
- Nicht geprüft: die ganze Suite und die anderen Abläufe auf diesem Stand (CI); die neuen Tests liefen nicht gegen den alten Code.
