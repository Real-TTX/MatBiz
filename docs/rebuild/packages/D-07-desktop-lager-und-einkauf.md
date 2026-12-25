---
id: D-07
title: Lager, Lieferscheine und Einkauf
phase: D
lane: desktop
repo: MatBizDesktop
size: M
depends: [D-06, W-01, W-02, W-03]
status: fertig
---

# D-07 · Lager, Lieferscheine und Einkauf

## Ziel

Der Client zeigt den Bestand je Artikel und Lagerort, bucht Zugang, Abgang, Umbuchung und Inventur und führt Bestellungen bis zum
Wareneingang. Gebucht wird immer am Server; der Client zeigt danach, was der Server geantwortet hat. Damit ist die Kette „Ware" im Client
so vollständig wie die Kette „Verkauf" nach D-06. Die Lieferscheine im Client gehören zu diesem Paket.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md` (Repo MatBiz), Abschnitte 4.3, 5.5 und 7.
- Paket W-01 (Abschnitte „Dienste" und „Schnittstellen": Endpunkte unter `/api/apps/v1/stock`, DTOs `StockLevelDto`, `StockSummaryDto`,
  `MovementDto`, `LocationDto`, `ReservationDto`, `StocktakeDto`, Rechte `stock.read`, `stock.book`, `stock.manage`).
- Paket W-03 (Endpunkte unter `/api/apps/v1/purchasing`, DTOs `PurchaseOrderDto`, `ReceiptDto`, `OpenLineDto`, `ReorderLineDto`,
  `OnOrderDto`, `SupplierConditionDto`, Rechte `purchasing.read`, `purchasing.write`, `purchasing.receive`), Paket W-02 (Lieferscheine).
- Mockups `docs/rebuild/mockups/05-lager.html` (Aufbau der Lagerseite im Web) und `09-desktop-mac.html` (Karte „Lager" neben den Positionen).
- Im eigenen Repo: die Seiten aus D-05 (`ItemPages.cs` als Muster) und aus D-06 `DocumentKinds`, `DocumentListPage`, `DocumentForm`.
- MatBillDesktop hat weder Lager noch Einkauf; Vorlage sind nur die Bausteine (`EntryList`, `DataTable`, `PageFrame`, `StatTile` in
  `src/MatBill/Controls/StatePill.cs`, `PageActions`).

## Umfang

1. **Arten und Dienste.** `CacheKinds.Register` für Bestand, Lagerort, Inventurliste und Bestellung (prüfen: welche davon im Strom
   `changes` stehen; W-01 nennt den Eintrag für `StockLevel` selbst als offen). `Business/StockService.cs` und
   `Business/PurchasingService.cs` als statische Klassen über `Cache` und dem Schreibweg aus D-03. Journal, Reservierungen, offene Mengen
   und der Bestellvorschlag werden bei Bedarf online gelesen und nicht zwischengespeichert; ohne Netz sagt die Seite das in einem Satz.
2. **Lager** (`Pages/StockPages.cs`), Eintrag „Lager" der Seitenleiste, nach Mockup 05:
   - Kopf „Lager" mit „Bestand über alle Lagerorte · Stand <Zeit des letzten Abgleichs>", Auswahl des Lagerorts (alle und jeder Lagerort).
   - Vier Kennzahlen als `StatTile` aus `GET /api/apps/v1/stock/summary` (`StockSummaryDto`, W-01); ohne Netz zeigt die Seite den
     letzten gelesenen Stand mit seiner Zeit.
   - Liste: Suche, Auswahl (alle, unter Meldebestand, reserviert, unterwegs), Sortierung. Spalten Artikel, Lagerort, Bestand, Reserviert,
     Verfügbar (negativ in der Gefahrenfarbe), Meldebestand, Bestellt. „Bestellt" nur mit dem Modul `purchasing`.
   - Aktionen: „Zugang" (gefüllt), „Abgang", „Umbuchen", „Inventur", „Meldebestand", rechts der Pager. Darunter „Letzte Bewegungen" mit
     dem Weg zum Lagerjournal.
3. **Buchen** als eigene Seiten, keine Dialoge: `StockBookingForm` (Zugang und Abgang: Artikel, Lagerort, Menge, beim Zugang Einstandspreis,
   Notiz; `POST bookings`), `StockTransferForm` (von, nach, Menge; `POST transfers`), `ReorderLevelForm` (Meldebestand und Sollbestand;
   `PUT levels/{itemId}/reorder`). Jeder Aufruf trägt einen `Idempotency-Key`; ein doppelter Klick bucht nicht doppelt. Die Regel „nie
   unter null von Hand" hält der Server; sein Satz steht am Feld „Menge".
4. **Inventur:** `StocktakesPage` (Listen mit Zustand offen oder gebucht) und `StocktakeForm` (Zeilen Artikel, Soll, Gezählt, Differenz;
   die Zählspalte ist per Tastatur durchlaufbar, Eingabe springt zur nächsten Zeile). „Speichern" schreibt Zählmengen
   (`PUT stocktakes/{id}`), „Buchen" fragt nach und ruft `POST stocktakes/{id}/post`; danach ist die Liste gesperrt. Die Einzelzählung
   (`POST counts`) ist die Aktion „Zählen" an einer Bestandszeile.
5. **Lagerjournal** (`MovementsPage`): Liste zum Lesen mit Art, Artikel, Lagerort, Menge mit Vorzeichen, Saldo, Bezug (Beleg mit Sprung),
   Datum; Filter Art, Lagerort, Zeitraum; seitenweise vom Server (`GET movements`). Es gibt hier nichts zu ändern oder zu löschen.
6. **Am Artikel:** `ItemForm` bekommt den Reiter „Bestand" (Bestand je Lagerort, reserviert mit den Aufträgen, Meldebestand) und, mit
   `purchasing`, den Reiter „Einkauf" (Konditionen der Lieferanten, nur lesen). Leistungen haben beide Reiter nicht.
7. **Einkauf:** Die Belegart „Bestellung" wird in `DocumentKinds` (D-06) angemeldet und nutzt dessen Liste und Formular: Zustände und
   Aktionen nach W-03 über `POST orders/{id}/actions/{action}` („Bestellen" ist `place`, „Stornieren" mit Grund ist `cancel`; welche
   erlaubt sind, nennt `DocumentDto.Actions`), „PDF öffnen", „Drucken". Dazu:
   - `ReceiptForm` („Wareneingang"): offene Zeilen der Bestellung (bestellt, erhalten, offen), Menge jetzt, Lagerort; `POST
     orders/{id}/receipts`. „Zurücknehmen" eines Wareneingangs mit Grund (`POST receipts/{id}/reverse`).
   - `ReorderPage` („Bestellvorschlag"): Zeilen aus `GET reorder-proposal` mit Lieferant, Menge und Preis, Auswahl je Zeile, „Bestellungen
     anlegen" (`POST reorder-proposal/orders`); die neuen Entwürfe erscheinen in der Liste.
8. **Lieferschein** (W-02, Modul `sales`): Belegart in `DocumentKinds` anmelden, Liste und Formular aus D-06, Aktion „Lieferschein" am
   Auftrag mit Auswahl der offenen Mengen (`GET orders/{id}/open-quantities`, `POST orders/{id}/deliveries`), „Ausstellen" und
   „Stornieren" über `POST deliveries/{id}/actions/{action}` (`issue`, `cancel`), „PDF öffnen", „Drucken". Ein Modul ohne Seite im
   Client (etwa Eingangsrechnungen) öffnet seine Seite am Server im Browser (D-04).
9. **Karte „Lager" im Auftrag** (Mockup 09): neben den Positionen je Lagerartikel „verfügbar", „reserviert für diesen Auftrag" und die
   Pille „knapp", wenn verfügbar unter der Menge liegt. Die Zahlen kommen aus dem Cache; ohne das Modul `stock` gibt es die Karte nicht.
10. **Anschluss:** Zähler an „Lager" (Artikel unter Meldebestand, rot) und „Einkauf" (bestellt, noch nicht vollständig erhalten);
    `PageRegistry.Register` für `stock` und `purchasing`; `SampleCompany` und `FakeMatBiz` bekommen Lagerorte (Hauptlager, Werkstatt,
    Außenlager), Bestände, Bewegungen, eine Inventurliste, Bestellungen und den Vorschlag samt allen genutzten Endpunkten. `Snapshot`:
    `stock`, `stock-booking`, `stocktake`, `movements`, `purchase-orders`, `receipt`, `reorder`, je hell und dunkel.

### Dienste (Business)

- `StockService`: `Levels(StockFilter)`, `LevelOf(itemId)`, `Summary()`, `Locations()`, `MovementsAsync(MovementFilter)`,
  `ReservationsAsync(itemId)`, `BookAsync(input)`, `TransferAsync(input)`, `CountAsync(input)`, `SetReorderLevelAsync(itemId, input)`.
- `StocktakeService`: `List()`, `Find(id)`, `StartAsync(locationId)`, `SaveCountsAsync(id, counts, revision)`, `PostAsync(id)`, `DiscardAsync(id)`.
- `PurchasingService`: `OpenLinesAsync(orderId)`, `ReceiveAsync(orderId, input)`, `ReverseAsync(receiptId, reason)`, `ProposalAsync()`,
  `CreateOrdersAsync(lines)`, `ConditionsOf(itemId)`; Bestellungen selbst laufen über `DocumentService` aus D-06.

### Schnittstellen

| | |
|---|---|
| Seiten | „Lager", Zugang/Abgang, Umbuchung, Meldebestand, Inventurlisten, Lagerjournal; „Einkauf" (Bestellungen), Wareneingang, Bestellvorschlag |
| API (genutzt) | `/api/apps/v1/stock`: `GET summary`, `GET levels`, `GET levels/{itemId}`, `PUT levels/{itemId}/reorder`, `GET movements`, `GET reservations`, `POST bookings`, `POST counts`, `POST transfers`, `GET locations`, `GET/POST stocktakes`, `GET/PUT/DELETE stocktakes/{id}`, `POST stocktakes/{id}/post`; `/api/apps/v1/purchasing`: `GET/POST orders`, `GET/PUT/DELETE orders/{id}`, `POST orders/{id}/actions/{action}`, `GET orders/{id}/pdf`, `GET/POST orders/{id}/receipts`, `POST receipts/{id}/reverse`, `GET conditions`, `GET reorder-proposal`, `POST reorder-proposal/orders`; `/api/apps/v1/sales`: `GET deliveries`, `GET/PUT/DELETE deliveries/{id}`, `POST orders/{id}/deliveries`, `POST deliveries/{id}/actions/{action}`, `GET deliveries/{id}/pdf`, `GET orders/{id}/open-quantities` |
| Rechte | `stock.read`, `stock.book`, `stock.manage`; `purchasing.read`, `purchasing.write`, `purchasing.receive` |
| Features | `stock`, prüfen: Name des Features für den Einkauf in W-03 |

## Nicht im Umfang

- Lagerorte anlegen und stilllegen, Lieferantenkonditionen pflegen: im Browser („Im Browser öffnen"); kein Paket dieses Abschnitts.
- Eingangsrechnungen (W-04) im Client: kein Paket; der Ordner, der sie annimmt, ist D-08.
- Zählen mit dem Scanner, Etiketten für Artikel und Lagerplatz: D-08. Seriennummern und Chargen: E-02 (Server), im Client kein Paket.
- Buchen ohne Netz: nie. D-09 erlaubt nur Entwürfe von Belegen, keine Lagerbuchung und keinen Wareneingang.
- Server-Seite: W-01, W-02, W-03.

## Fertig, wenn

- [x] `StockTests.A_booking_goes_to_the_server_and_the_list_shows_its_answer`: Der Client rechnet den Bestand nie selbst weiter.
- [x] `StockTests.A_double_click_books_once` (derselbe `Idempotency-Key`) und `StockTests.A_refusal_below_zero_shows_at_the_quantity`.
- [x] `StockTests.Offline_levels_read_and_no_booking_transfer_count_or_receipt_is_sent`.
- [x] `StockTests.A_posted_stocktake_is_read_only` und `StockTests.Without_the_right_to_book_the_services_refuse`.
- [x] `PurchasingTests.A_receipt_in_parts_leaves_the_rest_open_and_reversing_names_a_reason`.
- [x] `PurchasingTests.The_proposal_becomes_draft_orders_per_supplier`.
- [x] UI-Test `Stock_is_received_moved_and_counted_from_the_stock_page` (Zugang, Umbuchung, Inventurliste buchen; die Zahlen folgen dem Fake).
- [x] UI-Test `A_purchase_order_is_placed_and_received_in_two_parts`.
- [x] UI-Test `With_stock_off_there_is_no_entry_no_tab_and_no_card` (Modul `stock` fehlt in `me`; ebenso `purchasing`).
- [x] Neue Seiten in `Every_page_opens_in_light_and_dark` und „keine eigene Farbe"; Bilder in `docs/images`.
- [x] Build ohne Warnung, `--self-test` grün.
- [ ] `CLAUDE.md` nachgeführt (der Text liegt bereit und wartet auf die Freigabe des Inhabers).

## Hinweise

- D-06 steht in `depends`: Die Schritte 7 bis 9 bauen auf `DocumentKinds`, `DocumentListPage` und `DocumentForm` aus D-06.
- W-02 steht in `depends`; der Lieferschein im Client (Schritt 8) gehört fest zu diesem Paket.
- Mengen haben drei Nachkommastellen (`numeric(14,3)` am Server). Eingabe und Anzeige über `BizCells`, nie über `double`.
- „Verfügbar" ist Bestand minus Reservierung und darf negativ sein; das ist eine Fehlmenge und kein Anzeigefehler.
- Nach jeder Buchung stößt der Dienst den Abgleich an (`SyncService.SyncNowAsync`), damit Bestand und Zähler sofort stimmen.
- Reicht eine Sitzung nicht: erst Lager (Schritte 1 bis 6) mit allen Tests, dann Einkauf.

## Umsetzung

**Gebaut.** Dienste `StockService`, `StocktakeService`, `PurchasingService`, `DeliveryService`. Bestände je Artikel, Lagerorte, Inventuren,
Lieferantenkonditionen, Bestellungen und Lieferscheine liegen im Cache; Journal, Reservierungen, offene Mengen, Wareneingänge und Bestellvorschlag werden
beim Öffnen gefragt, ohne Verbindung sagt die Seite das in einem Satz. Jede Buchung geht über `Records.PostAsync` mit einem `WriteAttempt` (ein Doppelklick
bucht einmal) und stößt danach den Abgleich an. Offline wird nichts gebucht oder vorgemerkt. Nach einer neuen Anmeldung wird eine Buchung ohne Antwort nicht
noch einmal geschickt; die Person sieht zuerst nach.

**Lager.** Liste mit Kennzahlen und letzten Bewegungen, Zugang, Abgang, Umbuchen, Zählen, Meldebestand, Lagerjournal, Inventur; am Artikel die Reiter
„Bestand“ und „Einkauf“. Die Karte „Lager“ am Auftrag rechnet bei bestätigten Aufträgen das Reservierte mit; an gelieferten und abgeschlossenen gibt es sie
nicht. Lagerorte und Konditionen pflegt man im Browser.

**Einkauf.** Die Bestellung ist eine Belegart in `DocumentKinds` (`IsPurchase`) und nutzt Liste und Formular der anderen Belege. Der Preis einer Position kommt
vom Server (`orders/line`), nie aus dem Verkaufspreis. Wareneingang in Teilen, Zurücknehmen mit Grund; steht Ware auf einem Entwurf, sagt die Seite das und
öffnet ihn im Browser. „Bestellvorschlag“ gibt es nur mit dem Modul Lager, daraus wird ein Entwurf je Lieferant.

**Lieferschein.** Entsteht nur aus einem Auftrag, mit Auswahl der offenen Mengen; eigenes Formular ohne Preise (`HasPrices` ist falsch), Ausstellen,
Stornieren mit Grund, PDF. Mehr als offen lehnt der Client nicht ab: Er zeigt es als Hinweis, der Server entscheidet (auch beim Wareneingang).

**Abweichungen.** (1) Gezählt wird nicht in der Tabelle, sondern Artikel für Artikel auf einer eigenen Seite mit „Speichern und nächste“ (Strg+Eingabe),
ebenso die Mengen eines Wareneingangs; gebucht wird alles zusammen, einmal. (2) Lieferscheine haben weder Vorschau noch „Drucken“, weil der Server dafür keine
Seitenbilder liefert; gedruckt wird aus der PDF-Datei.

**Mehrere zugleich.** Während gespeichert wird, sind die Felder nur lesbar (`FormPage.HoldsInput`). Die Zahl eines Kollegen kommt nie in ein Zählfeld, in dem
jemand tippt; der Hinweis nennt sie („schon gezählt: 5“).

**Grenzen.** Bei einem teilweise gelieferten Auftrag ist „knapp“ vorsichtig gerechnet, weil der Cache die noch offene Menge nicht kennt. Eine Position ohne
offene Menge wird nicht angeboten. Auf einem echten Mac hat das Programm noch niemand von Hand benutzt.

**Geprüft.** Unabhängige Prüfung mit 21 Befunden, alle behoben. 248 Tests im Kern und 214 der Oberfläche, grün auf Windows und Mac. `LiveServerTests` 7 von 7
gegen einen echten Server (`next`, Demodaten): Lieferschein, offene Mengen, Bestellung und Wareneingang samt Rücknahme werden dort mit dem Testserver verglichen.

**Wünsche an den Server.** `from`/`to` für `GET stock/movements`; `preview` und `chain` für Lieferscheine; ein Artikelfilter für `GET purchasing/conditions`; im
Abgleich je Auftrag, was er hält und was noch zu liefern ist, und die Artikelnummer gelöschter Bestandszeilen; eine Kennung für Buchungen, damit eine Buchung
ohne Antwort wiedergefunden wird; ob mehr als offen erlaubt ist und ob Lieferschein und Wareneingang Ware buchen.
