---
id: E-02
title: Serien & Chargen
phase: E
lane: server
repo: MatBiz
size: M
depends: [W-01]
status: in-arbeit
---

# E-02 · Serien & Chargen

## Ziel

Ein Artikel kann mit Seriennummern oder mit Chargen geführt werden, Chargen auf Wunsch mit Mindesthaltbarkeitsdatum. Jede
Belegposition, die solche Ware bewegt, nennt die Nummern; jede Lagerbewegung wird den Nummern zugeordnet, und zu jeder Nummer lässt
sich zurückverfolgen, woher sie kam und wohin sie ging. Das brauchen Handel (Geräte), Gastronomie und Lebensmittel (Chargen,
Haltbarkeit) und die Produktion. Das Modul `tracking` ist eine Erweiterung; das Lager bleibt unverändert.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.2, 4.3, 5.1; `docs/rebuild/research/09-erp-markt-und-recht.md`, Abschnitt 3
  (Gastronomie, Produktion; dort alles ungeprüft).
- Pakete: W-01 (Journal `StockMovement` mit `ReferenceType`, `ReferenceId`, `EventId`; Ereignis `stock.movement.booked`;
  `IStockReader`), K-13 (`ILineExtension` mit `AppliesTo(LineScope)`, `FieldsAsync`, `ValidateAsync` und `LineStage`, `PrintTextAsync`;
  `IRecordTabs`, `IRecordSource`), V-04 (`DocumentTypeDefinition.MovesGoods` und `Direction`, `IDocuments.GetAsync`, `TypesAsync`),
  K-07 (`IEventHandler`), K-17 (`ITodoSource`, Benachrichtigungen), K-18 (`ITile`).
- Branch `gen2`, nur als Muster, denn Generation 2 hatte keine Chargen (geprüft: kein Treffer im Lager-Modul):
  `src/Modules/MatBiz.Modules.Stock/Services/StockService.cs` (`BookAsync`: unveränderliches Journal plus atomarer Bestand mit
  `INSERT … ON CONFLICT … RETURNING`), `…/Stock/Services/StockBooker.cs` (jedes Ereignis wird genau einmal gebucht),
  `tests/MatBiz.Tests/Integration/StockTests.cs`.

## Umfang

1. Projekt `src/Modules/MatBiz.Tracking` mit `Models/`, `Data/` (internal: `TrackingDbContext : BizDbContext`, Schema `tracking`,
   erste Migration), `Business/` und `TrackingModule : IBizModule`: Id `tracking`, `Tier = Extension`, Bereich „Ware",
   `Requires = [stock]`, `Uses = [sales, purchasing, production]`, Feature `tracking`.
2. Führung je Artikel: Reiter „Serien & Chargen" am Artikel (`IRecordTabs` für `items.item`, Seite `/tracking/Item`) mit der Art
   `None`, `Serial` oder `Batch` und dem Schalter „Mindesthaltbarkeit ist Pflicht". Die Art lässt sich nur ändern, solange der Artikel
   keinen Bestand hat (`IStockReader.LevelAsync`).
3. Chargen und Seriennummern als Datensätze mit Liste, Detailseite und Suche (`IRecordSource` für `tracking.batch`, `tracking.serial`).
4. Reine Regeln in `src/MatBiz.Domain/Tracking/TrackingRules.cs`: Vorschlag (früheste Haltbarkeit zuerst, gesperrte und leere Chargen
   nie, abgelaufene nach Einstellung), Prüfung einer Zuordnung (bei `Serial` so viele Nummern wie die Menge, jede einmal; bei `Batch`
   Teilmengen, deren Summe die Menge ergibt; keine Charge unter 0) und „läuft ab in n Tagen".
5. Zuordnung an der Belegposition: `TrackingLineExtension : ILineExtension` (Id `tracking.numbers`) gilt für jede Belegart mit
   `MovesGoods`; Lieferschein (W-02) und Wareneingang (W-03) bekommen das Feld dadurch ohne Änderung dort. Die Richtung kommt aus
   `IDocuments.TypesAsync()` (`Direction`): Ein Eingang nennt neue Nummern (Charge mit Haltbarkeit, Seriennummern), ein Ausgang wählt
   aus dem Bestand. Im Entwurf (`LineStage.Draft`) darf die Zuordnung fehlen oder unvollständig sein, bei `LineStage.Commit` lehnt
   die Erweiterung ab (`tracking_incomplete`, `tracking_not_in_stock`, `tracking_batch_blocked`, `tracking_batch_expired`).
   `PrintTextAsync` druckt die Nummern unter den Positionstext („SN: …", „Charge … · MHD …").
6. Zuordnung an der Lagerbewegung: `MovementHandler` (`IEventHandler`) für `stock.movement.booked` (prüfen: Nutzlast in W-01; gebraucht
   werden Bewegung, Artikel, Lagerort, Menge, `ReferenceType`, `ReferenceId`). Zeigt der Verweis auf einen Beleg, liest der Handler
   ihn über `IDocuments.GetAsync` und nimmt die Nummern der Positionen dieses Artikels; er schreibt je Nummer einen Eintrag in
   `TrackingEntry`, legt bei einem Eingang Charge oder Seriennummern an und führt den Bestand je Charge und Lagerort atomar nach
   (Upsert wie im Lager). Idempotent über die Bewegung.
7. Bewegungen ohne Nummern (Buchung von Hand auf `/stock/Book`, Inventur, Umbuchung, Abbuchen aus einem Ereignis): Das Lager bucht
   immer, `tracking` hält es nicht auf. Der Handler schreibt den Eintrag mit `State = Open`; die Seite „Offene Zuordnungen" trägt die
   Nummern nach (`AssignmentService.AssignAsync`), und `ITodoSource` meldet „Nummern nachtragen". Eine Umbuchung behält ihre Nummern,
   wenn Quelle und Ziel in einer Bewegungsgruppe liegen (prüfen: Kennzeichen der Umbuchung in W-01), sonst ist auch sie offen.
8. Rückverfolgung: Seite und API zeigen für eine Nummer die Kette aus Zugängen (Beleg, Lieferant, Datum) und Abgängen (Beleg, Kunde,
   Datum, Menge). Bei einer Charge gibt es die Liste der Empfänger als CSV (Rückruf). Chargen lassen sich mit Grund sperren.
9. Haltbarkeit: Liste „Läuft bald ab", Kachel (`ITile`) und eine Benachrichtigung je Charge, einmal, wenn die Warnfrist beginnt
   (täglicher Lauf als Hintergrunddienst je Firma über `IBizHost.RunAs`; „heute" aus `IBizHost.Clock`).

### Daten

Schema `tracking`, Pflichtspalten aus ARCHITECTURE 5.1; Artikel, Lagerort, Beleg und Kontakt nur als `AppId` ohne Fremdschlüssel.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `ItemTracking` | `ItemAppId`, `Mode` (None, Serial, Batch), `BestBeforeRequired`, `WarnDays` (leer: Einstellung) | eine Zeile je Artikel und Firma |
| `Batch` | `ItemAppId`, `Number` (60), `BestBefore`, `ProducedOn`, `SupplierBatch`, `Note`, `IsBlocked`, `BlockReason`, `WarnedDate` | eindeutig (`CompanyId`, `ItemAppId`, `Number`) |
| `Serial` | `ItemAppId`, `Number` (100), `Status` (InStock, Out, Scrapped), `BatchId`, `LocationAppId` | eindeutig (`CompanyId`, `ItemAppId`, `Number`) |
| `BatchLevel` | `BatchId`, `LocationAppId`, `Quantity` numeric(14,3) | eindeutig über beide; geändert nur per Upsert in der Transaktion des Eintrags |
| `TrackingEntry` | `MovementAppId`, `ItemAppId`, `LocationAppId`, `BatchId`, `SerialId`, `Quantity` (mit Vorzeichen), `State` (Assigned, Open, Conflict), `DocumentAppId`, `DocumentNumber`, `LineAppId`, `ContactAppId`, `ContactName`, `BookedAt` | nur anfügen; ein offener Eintrag wird durch zugeordnete Einträge derselben Bewegung ersetzt, nie gelöscht (`ReplacedById`) |

### Dienste (Business)

- `TrackingSetupService`: `GetAsync(itemAppId)`, `SetAsync(itemAppId, TrackingSetupInput, revision)`.
- `BatchService`: `ListAsync(BatchQuery)`, `GetAsync(id)`, `SaveAsync(BatchInput, revision)`, `BlockAsync(id, reason)`,
  `UnblockAsync(id)`, `ExpiringAsync(days)`. `SerialService`: `ListAsync(SerialQuery)`, `GetAsync(id)`, `FindAsync(itemAppId, number)`.
- `AssignmentService`: `SuggestAsync(itemAppId, locationAppId, quantity)`, `OpenAsync(OpenQuery)`, `AssignAsync(movementAppId,
  AssignmentInput)`. `TraceService`: `TraceBatchAsync(id)`, `TraceSerialAsync(id)` → `TraceDto`, `RecipientsCsvAsync(batchId)`.
- Lese-Vertrag `ITrackingReader` in `MatBiz.Contracts/Tracking`: `ModeAsync(itemAppId)`, `NumbersOfLineAsync(documentAppId,
  lineAppId)`; leere Umsetzung im Kern. DTOs: `TrackingSetupDto`, `TrackingSetupInput`, `BatchDto`, `BatchInput`, `SerialDto`,
  `AssignmentInput`, `AssignmentSuggestionDto`, `OpenAssignmentDto`, `TraceDto`, `TraceStepDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/tracking/Batches`, `/tracking/Batches/Details`, `/tracking/Serials`, `/tracking/Serials/Details`, `/tracking/Open`, `/tracking/Expiring`, `/tracking/Item` (Reiter am Artikel) |
| API | unter `/api/apps/v1/tracking`: `GET/PUT items/{itemId}`, `GET/POST batches`, `GET/PUT batches/{id}`, `POST batches/{id}/block`, `POST batches/{id}/unblock`, `GET batches/{id}/trace`, `GET batches/{id}/recipients`, `GET serials`, `GET serials/{id}`, `GET serials/{id}/trace`, `GET suggest`, `GET open`, `POST movements/{movementId}/assign`, `GET expiring` |
| Rechte | `tracking.read`, `tracking.write`, `tracking.block` (Chargen sperren und freigeben) |
| Ereignisse | veröffentlicht `tracking.batch.created`, `tracking.batch.blocked`, `tracking.batch.expiring`, `tracking.serial.registered`; behandelt `stock.movement.booked` |
| Einstellungen | `tracking.warnDays` (Vorgabe 30), `tracking.blockExpired` (Vorgabe an), `tracking.suggestEarliest` (Vorgabe an) |
| Erweiterungspunkte | `ILineExtension`, `IRecordTabs` am Artikel, `IRecordSource`, `ITile`, `ITodoSource`, `ITrackingReader` |

## Nicht im Umfang

- Journal, Bestand, Reservierung und Inventur des Lagers: W-01. Dieses Paket ändert weder das Schema `stock` noch dessen Seiten.
- Lieferscheine und Teillieferung: W-02. Wareneingang: W-03. Beide bekommen die Zuordnung über die `ILineExtension`.
- Verbrauch von Chargen und Zugang der gefertigten Charge in der Fertigung: E-08 (dessen Bewegungen erscheinen hier als offen, bis
  E-08 die Nummern mitgibt). Die Seriennummer als Textfeld am gebrauchten Einzelstück: E-01.
- Scanner und Etiketten im Client: D-08. Vorauswahl in den Branchen: B-01, B-04. Allergene und Rezepte: kein Paket im Plan.

## Fertig, wenn

- [ ] `TrackingRulesTests` in den Domain-Tests: Vorschlag nach Haltbarkeit, gesperrte und leere Chargen übersprungen, Summe der
      Teilmengen, doppelte Seriennummer, Warnfrist.
- [ ] `TrackingTests.A_serial_comes_in_once_and_leaves_once`: zweiter Zugang derselben Nummer und Abgang einer fremden Nummer werden
      beim Festschreiben abgelehnt.
- [ ] `TrackingTests.A_batch_never_goes_below_zero_and_two_bookings_at_once_do_not_lose_stock` (gleichzeitig, gegen PostgreSQL).
- [ ] `TrackingTests.A_draft_may_be_incomplete_but_issuing_is_refused` und `…An_expired_batch_is_refused_or_warned_by_the_setting`.
- [ ] `TrackingTests.The_same_movement_event_twice_writes_one_entry`.
- [ ] `TrackingTests.A_manual_booking_stays_open_until_its_numbers_are_assigned`: offener Eintrag, Punkt in „Zu erledigen",
      Nachtragen; danach stimmt der Bestand je Charge.
- [ ] `TrackingTests.A_batch_is_traced_from_its_receipt_to_every_customer` (zwei Abgänge an zwei Kontakte, CSV der Empfänger) und
      `…The_mode_of_an_item_with_stock_cannot_change`.
- [ ] Nach jedem Szenario gilt: Summe der Chargenbestände plus offene Einträge eines Artikels = Bestand aus `IStockReader` (Hilfsprüfung).
- [ ] Modul aus: Feld an Positionen, Reiter, Seiten und API sind weg (404 `module_off`), die Daten bleiben; Test dazu.
- [ ] Ende zu Ende im Rahmen aus F-06: Artikel auf Charge stellen, Zugang mit Haltbarkeit, Beleg mit Charge festschreiben, Abgang,
      Rückverfolgung öffnen; geprüft auch bei 390 px.
- [ ] Texte deutsch und englisch (`Resources/Texts/tracking.de.json`, `tracking.en.json`), Vertragstest und Ereigniskatalog
      aktualisiert, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Das Formular „Buchen" des Lagers (W-01) zeigt die Felder aus `ILineExtensions.For(new LineScope("stock.movement", true))` und legt
  sie in `StockMovement.Extensions` ab; `TrackingLineExtension` gilt auch für diesen Scope, und die Nummern kommen dann mit
  `StockMovementEvent.Extensions`. Inventur, Umbuchung und Abbuchen aus Ereignissen haben kein Feld; für sie gilt der Weg über
  „Offene Zuordnungen" (Schritt 7).
- Die Daten der Erweiterung liegen an der Position unter dem Schlüssel `tracking.numbers` (Ablage: V-04) und werden mit dem Beleg
  festgeschrieben; eine eigene Tabelle dafür gibt es nicht. Namen von Kontakten und Nummern von Belegen kommen als Momentaufnahme in
  `TrackingEntry`, nicht aus fremden Schemas.
- Zwischen Festschreiben und Lagerbewegung liegt ein Takt der Outbox. Wird in dieser Zeit dieselbe Seriennummer auf einem zweiten
  Beleg festgeschrieben, schreibt der Handler den zweiten Eintrag mit `State = Conflict` und meldet ihn; er verwirft nie eine Bewegung.
- Der Bestand je Charge ist eine zweite Wahrheit neben dem Bestand des Lagers; die Hilfsprüfung aus „Fertig, wenn" läuft in jedem Test.
- Rechtliches: Der Bericht 09 nennt Chargen mit Haltbarkeit und Rückverfolgung nur als Merkmal der Branchen (ungeprüft). Dieses Paket
  behauptet keine Erfüllung lebensmittelrechtlicher Pflichten; die Texte der Oberfläche sagen „Rückverfolgung", nicht „konform".
