---
id: E-02
title: Serien & Chargen
phase: E
lane: server
repo: MatBiz
size: M
depends: [W-01]
status: fertig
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

- [x] `TrackingRulesTests` in den Domain-Tests: Vorschlag nach Haltbarkeit, gesperrte und leere Chargen übersprungen, Summe der
      Teilmengen, doppelte Seriennummer, Warnfrist.
- [x] `TrackingTests.A_serial_comes_in_once_and_leaves_once`: zweiter Zugang derselben Nummer und Abgang einer fremden Nummer werden
      beim Festschreiben abgelehnt.
- [x] `TrackingTests.A_batch_never_goes_below_zero_and_two_bookings_at_once_do_not_lose_stock` (gleichzeitig, gegen PostgreSQL).
- [x] `TrackingTests.A_draft_may_be_incomplete_but_issuing_is_refused` und `…An_expired_batch_is_refused_or_warned_by_the_setting`.
- [x] `TrackingTests.The_same_movement_event_twice_writes_one_entry`.
- [x] `TrackingTests.A_manual_booking_stays_open_until_its_numbers_are_assigned`: offener Eintrag, Punkt in „Zu erledigen",
      Nachtragen; danach stimmt der Bestand je Charge.
- [x] `TrackingTests.A_batch_is_traced_from_its_receipt_to_every_customer` (zwei Abgänge an zwei Kontakte, CSV der Empfänger) und
      `…The_mode_of_an_item_with_stock_cannot_change`.
- [x] Nach jedem Szenario gilt: Summe der Chargenbestände plus offene Einträge eines Artikels = Bestand aus `IStockReader` (Hilfsprüfung).
- [x] Modul aus: Feld an Positionen, Reiter, Seiten und API sind weg (404 `module_off`), die Daten bleiben; Test dazu.
- [x] Ende zu Ende im Rahmen aus F-06: Artikel auf Charge stellen, Zugang mit Haltbarkeit, Beleg mit Charge festschreiben, Abgang,
      Rückverfolgung öffnen; geprüft auch bei 390 px.
- [x] Texte deutsch und englisch (`Resources/Texts/tracking.de.json`, `tracking.en.json`), Vertragstest und Ereigniskatalog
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

## Umsetzung

### Anders als geplant

- **Das Ereignis weckt nur.** Der Handler liest nicht die Nutzlast von `stock.movement.booked`, sondern das Journal des Lagers ab der letzten gelesenen Stelle (`IStockJournal`, neuer Lesevertrag,
  umgesetzt in `MatBiz.Stock`). So ist egal, ob ein Ereignis doppelt, verspätet, in falscher Reihenfolge oder gar nicht kommt. Das Schema und die Seiten des Lagers sind unverändert.
- **Zwei Stellen im Lager sind geändert:** Das Journal nennt bei einem Wareneingang die Bestellung; `IStockJournal` nennt den Wareneingang dazu. Und ein stornierter Lieferschein, auf dem Ware
  hinausging und andere zurückkam, bucht beides einzeln zurück statt nur die Summe; vorher stand bei gleicher Menge gar nichts im Journal, und die Nummern wären vertauscht geblieben. Ein stornierter
  Auftrag macht es ebenso, solange er nur einmal gebucht hat.
- **Tabellen:** Dazu kommen `TrackingPosition` (bis wohin ein Artikel gelesen ist), `TrackingClaim` (vergebene Nummern, siehe unten) und an `TrackingEntry` die Spalten `Sequence`, `Booking`, `Kind`, `LocationName`, `DocumentType`, `PairMovementAppId`
  (Umbuchung), `ReversalOfId`, `ReplacedById`, `Wanted`, `Unnamed`, `ReasonKey`, `ReasonArgs` und der Zustand `Offset` (hat sich mit einem Storno erledigt).
- **Bestand je Charge:** kein Upsert, sondern eine Sperre je Artikel (`HoldItemAsync`), unter der Journal, Einträge und Bestände in einer Transaktion geschrieben werden; dazu `CHECK (Quantity >= 0)`.
- **`LineFieldType.Lines`** (eine Zeile je Wert), `LineFieldDto.Hint` und `Wide`, `LineFieldError.Code`, `LineContext.LocationId` und `Printed` und `ILineExtension.ForCopy` sind neu im Kern.
- **Eigene Seiten** zusätzlich zur Liste oben: `/tracking/Batches/Edit`, `/tracking/Batches/Block` und `/tracking/Assign` (Nummern einer Bewegung). In einer Tabelle wird nichts eingegeben.
- **API zusätzlich:** `GET serials/find?number=&item=` für Scanner.
- **„Alles angekommen"** in der Bestellung legt bei Artikeln mit Nummern einen Entwurf an und öffnet ihn, statt mit einem Fehler zu enden.
- **Feature** heißt `tracking.numbers`: Ein Feature muss mit der Id des Moduls und einem Punkt beginnen.
- **Branchen:** Es gibt noch keine Branchendatei, in der das Modul einzuschalten wäre (B-01, B-04).

### Was immer gilt

- Je Lagerort ergeben die bekannten Nummern und die offenen Bewegungen zusammen den Bestand des Lagers, und die Einträge einer Bewegung ergeben ihre Menge. `TrackingFactory.AgreesAsync` prüft beides nach jedem Schritt.
- Was das Lager gebucht hat, wird nie abgelehnt oder verworfen. Fehlt eine Nummer, wartet die Bewegung als `Open`; passt eine genannte Nummer nicht (schon da, nicht da, liegt an einem anderen Ort),
  als `Conflict` mit Grund. Je Bewegung wartet höchstens ein Eintrag.
- Beim Ausstellen, Buchen eines Wareneingangs und beim Buchen von Hand wird eine falsche Nummer dagegen abgelehnt. Davor liest das Modul das Journal bis zum Ende, damit die Buchung von eben zählt. Von Hand darf das Feld leer bleiben,
  und Gesperrtes oder Abgelaufenes darf hinaus: So wird es ausgebucht.
- **Modul aus und wieder an:** Beim Einschalten wird das Journal ab der letzten Stelle gelesen. Nummern, die an Belegen stehen, werden zugeordnet, der Rest steht offen. Ein stündlicher Lauf holt nach, was ein verlorenes Ereignis übersah.
  Lässt sich ein Artikel nicht lesen, läuft es mit den übrigen weiter. Ist der Einkauf aus, warten seine Zugänge unter „Offen".
- **Storno:** Eine zweite Buchung desselben Belegs in die Gegenrichtung bringt dieselben Nummern zurück. Was offen war, erledigt sich mit. Ist eine Nummer inzwischen weiter, wird daraus ein Konflikt.
  Wurde die Art seither gewechselt, wartet die Ware auf eine Nummer der neuen Art.
- **Umbuchung:** Die Nummern gehen von selbst mit, wenn es nur eine Möglichkeit gibt (alles an dem Ort, eine einzige Charge). Sonst steht die Umbuchung einmal offen, und eine Eingabe gilt für beide Hälften.
- **Art ändern:** nur, wenn an jedem Lagerort 0 liegt und nichts offen ist. Eine Buchung, die dazwischenkommt, wird zuerst gelesen.
- **Teile eines Stücks** (Zählung auf 1,5): Von Hand werden sie bei Seriennummern abgelehnt. Was eine Zählung oder Umbuchung davon bringt, wartet und erledigt sich, sobald es sich am selben Ort aufhebt.
- **Artikel ohne Bestandsführung** fragt keine Nummern, auch wenn die Art noch gesetzt ist. Der Reiter bleibt so lange da, damit man sie auf „Ohne Nummern" stellen kann.

### Vergebene Nummern (`TrackingClaim`)

- **Was:** Eine Nummer, die auf einem ausgestellten Lieferschein steht und deren Ware das Lager noch nicht ausgebucht hat. Eine Zeile je Position und Nummer: Lieferschein, Auftrag, Position, Artikel, Nummer, Menge.
- **Wozu:** Vorschlag, Auswahl und Prüfung aller anderen Belege zählen sie als vergeben; ein zweiter Lieferschein wird mit `tracking_not_in_stock` abgelehnt, und der Text nennt den ersten (ohne das Leserecht nur, dass es einen gibt).
- **Entsteht** mit dem Ereignis des ausgestellten Lieferscheins, was auch immer eingestellt ist. Bucht der Lieferschein selbst, lebt sie einen Takt; geht die Ware mit dem Auftrag (`stock.issueOn` = `order`), bis der Auftrag abgeschlossen ist.
- **Endet,** sobald das Modul die Bewegung des Lieferscheins oder seines Auftrags liest, der Lieferschein storniert wird oder der Artikel eine andere Art bekommt. Geht eine Seriennummer auf anderem Weg hinaus, endet sie auch.
- **Eine Regel für Buchungen ohne Beleg** (von Hand, Inventur): Sie beenden nur, was sonst nichts mehr ausbucht. Vergeben bleibt eine Charge also, wenn die Ware des Lieferscheins schon gebucht ist und nur noch auf ihre Nummer
  wartet, oder wenn der offene Auftrag beim Abschluss noch etwas ausbucht. Dieselbe Regel gilt beim Vorschlag: Was nur eine Buchung von Hand hinausbringt, wird beim Buchen von Hand auch angeboten. Wer bucht, ist dafür egal.
- **Verkäufe buchen nichts aus** (`stock.bookSales` aus): Die Nummer ist dem Kunden zugesagt. Sie bleibt vergeben, bis jemand sie von Hand ausbucht oder den Lieferschein storniert. Buchungen von Hand hält sie nie auf, denn so geht
  die Ware dort hinaus. Die Menge einer Charge zählt dann von selbst für den ältesten Lieferschein.
- **Einstellung geändert:** Vergebenes bleibt vergeben, und dieselben Wege beenden es. Nichts bleibt für immer hängen: Stornieren und Ausbuchen von Hand gehen immer.
- **Modul war aus:** Beim Einschalten enden die vergebenen Nummern stornierter Lieferscheine. Neue entstehen dabei nicht.
- **Nach dem Abschluss des Auftrags:** Wird sein Lieferschein storniert, bucht das Lager nichts zurück. Die Nummern des Auftrags, die auf keinem anderen Lieferschein stehen, darf der neue Lieferschein desselben Auftrags wieder nennen.
  Es zählt, was mit dem Auftrag und allen seinen Lieferscheinen hinausging, abzüglich dessen, was die anderen Lieferscheine nennen und was danach von Hand zurückkam.

### Was mit den Nummern mitgeht

| Weg | Nummern |
|---|---|
| Angebot, Auftrag, Bestellung | haben keine: Dort bewegt sich nichts |
| Auftrag → Lieferschein, Bestellung → Wareneingang | werden dort eingetragen; bei einem Teil jeder Lieferschein seine eigenen |
| Lieferschein → Rechnung | gehen mit und stehen auf der Rechnung, wenn Anzahl oder Summe zur Menge passen. Bei einem Teil des Lieferscheins druckt die Rechnung keine, denn welche gemeint sind, ist nicht bekannt |
| Rechnung ohne Lieferschein, Auftrag als Auslöser (`stock.issueOn`) | Bucht der Auftrag, gelten die Nummern seiner Lieferscheine; ohne sie wartet die Bewegung |
| Gutschrift | bewegt keine Ware. Rückware kommt über einen stornierten Lieferschein oder eine Position mit negativer Menge zurück |
| Duplikat eines Belegs | startet ohne Nummern |

### Gebrauchtware (E-01)

- Die Seriennummer am Stück ist ein Text und bucht nichts; die hier geführte gehört zum Bestand. Beide Felder treffen sich nie im selben Formular: Zustand und Seriennummer des Stücks stehen an Angebot, Auftrag, Rechnung
  und Ankaufbeleg, die geführten Nummern werden an Lieferschein, Wareneingang und beim Buchen von Hand eingetragen.
- Auf Rechnung und Gutschrift drucken beide, auf Papier und in der E-Rechnung. Ist die Nummer dieselbe, steht sie einmal da, als „Seriennummer: …" beim Zustand (`LineContext.Printed` sagt, was die anderen drucken).
  Sind sie verschieden, stehen beide da: Dann stimmt eine der Angaben nicht.
- Der Ankaufbeleg bucht kein Lager. Ein angekauftes Stück kommt mit einem Wareneingang oder einer Buchung von Hand ins Lager, und dort wird seine Nummer eingetragen.

### Rechte und Firmen

- Nummer, Verweis und Kontakt eines Belegs sieht nur, wer Belege dieser Art lesen darf; sonst bleibt der Schritt mit Tag und Menge stehen, und die Seite sagt, dass etwas fehlt.
- Die Empfängerliste (CSV) braucht zusätzlich `transfer.export` und das Leserecht für jede Belegart darin: Eine Rückrufliste ist vollständig oder gar nicht da. Der Knopf steht nur da, wenn beides stimmt.
- In ihr stehen nur Kunden, keine Rückgabe an den Lieferanten und keine Inventur. Lieferungen, deren Nummern noch offen sind oder deren Ware noch nicht ausgebucht ist, stehen mit „noch offen" in der Spalte „Zuordnung".
  Hat eine Lieferung nur andere Nummern genannt, fehlt sie. Hat sie für einen Teil keine genannt, steht sie mit diesem Teil da.
- Wer einen Lieferschein schreibt, wählt Nummern auch ohne `tracking.read`.
- Stehen Bewegungen des Artikels noch offen, sagt die Rückverfolgung, dass sie unvollständig sein kann.

### Offen für später

- Der Vorschlag am Lieferschein gilt über alle Lagerorte, denn den Ort bestimmt erst das Lager. Liegt die gewählte Nummer woanders, wird daraus ein Konflikt, der den Ort nennt.
- Zwischen Ausstellen und vergebener Nummer liegt ein Takt der Outbox: Zwei Lieferscheine mit derselben Nummer im selben Moment gehen beide hinaus, der zweite steht als Konflikt da.
- Nennt der neue Lieferschein eines schon abgeschlossenen Auftrags eine andere Nummer als der stornierte, bucht das Lager nichts, und die alte bleibt draußen. Von Hand: die alte einbuchen, die neue ausbuchen.
- Kommt nach dem Storno von Hand neue Ware derselben Charge herein, gilt sie als die zurückgebuchte: Der neue Lieferschein des Auftrags nimmt sie aus dem Bestand, und sie bleibt vergeben, bis jemand sie ausbucht.
- Ein Auftrag, der wieder geöffnet und noch einmal gebucht wurde, bucht beim Storno nur die Summe zurück. Ging er in beide Richtungen, bleiben dann die Nummern vertauscht; von Hand einbuchen und ausbuchen.
- Ein Lieferschein, der ausgestellt wird, während das Modul aus ist, vergibt seine Nummern nicht. Bewegt sich die Ware später, werden sie zugeordnet.
- Bekommt eine Charge einen anderen Namen, behalten ausgestellte Belege den alten. Eine Bewegung, die danach kommt, steht als Konflikt da.
- Mehr als drei neue Chargen je Position: speichern und die Position noch einmal öffnen, dann stehen drei weitere Zeilen da.
- Eine Nummer mit unlesbaren Zeichen (falsch eingestellter Scanner) lehnt das Buchen ab. In einem Entwurf wird sie nicht gespeichert.
- Gründe eines Konflikts nennen die erste Nummer; alle stehen in `wanted`.
- Nummern werden genau verglichen, Groß- und Kleinschreibung zählt.

### Geprüft

- `TrackingRulesTests` (ohne Datenbank), `TrackingTests`, `TrackingDocumentTests`, `TrackingClaimTests`, `TrackingEdgeTests`, `TrackingUsedTests`, `TrackingAccessTests`, `TrackingDemoTests` gegen PostgreSQL.
- Ende zu Ende `78-tracking` bei 1360 px hell und 390 px dunkel, jedes Bild angesehen.
- Demo: der Streaming-Verstärker mit zwei Seriennummern, das Kabel in zwei Chargen; keine neuen Artikel, Belege oder Bewegungen. Nur Artikel, die kein Demo-Lieferschein bewegt, sonst hinge es davon ab, ob daneben eine App läuft.

## Für die nächsten Pakete

- **B-01 (Handel):** `tracking` in `modules.on`; `tracking.warnDays` 30. **B-04 (Gastronomie, Großhandel):** `tracking.warnDays` 3, `tracking.blockExpired` an.
- **E-08 (Produktion):** Eine Belegart mit `MovesGoods` bekommt das Feld von selbst; `Direction` sagt, ob Nummern neu sind oder aus dem Bestand kommen. Bucht die Fertigung ohne Beleg, legt sie die Nummern unter
  `tracking.numbers` in `Extensions` der Bewegung; ohne sie steht die Bewegung unter „Offen".
- **Wer an Positionen druckt:** `LineContext.Printed` nennt die Daten aller Erweiterungen, die dort drucken, nach ihrer Id. Was schon dasteht, druckt man nicht noch einmal.
- **D-08 (Scanner):** Das Feld für Seriennummern nimmt eine Nummer je Zeile, also auch einen Scanner mit Enter; `GET serials/find` sagt, wo eine Nummer ist.
- **Garantie, Service:** `ITrackingReader.NumbersOfLineAsync` nennt die Nummern einer Position; ohne das Modul ist die Antwort leer.
- Wer dem Lager folgt, nimmt `IStockJournal` und merkt sich die Stelle; Buchungen eines Artikels stehen dort in der Reihenfolge, in der sie festgeschrieben wurden.
