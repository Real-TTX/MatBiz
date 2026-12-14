---
id: E-12
title: Vermietung
phase: E
lane: server
repo: MatBiz
size: M
depends: [W-01, V-09]
status: offen
---

# E-12 · Vermietung

## Ziel

Ein Betrieb vermietet Gegenstände (Technik, Werkzeug, Mobiliar): Er sieht in einem Kalender, was wann frei ist, legt einen Mietvertrag an,
nimmt eine Kaution, gibt aus, nimmt zurück und rechnet nach Zeiträumen ab. Kein Gegenstand wird für denselben Zeitraum zweimal vergeben.
Das Modul `rental` ist eine Erweiterung.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3, 5.1, 5.2 (Belegkette, Momentaufnahme), 5.5.
- Es gibt keine Vorlage in Generation 2 und in keinem anderen Repo. Der Recherchebericht
  `docs/rebuild/research/09-erp-markt-und-recht.md` nennt in Abschnitt 3 für die Vermietung: Verfügbarkeitskalender, Kautionen,
  Mietverträge mit Abrechnung nach Zeiträumen, Zustand des Gegenstands (dort als ungeprüfte Einschätzung markiert).
- Als Muster für ein Erweiterungsmodul mit Abrechnung über einen Rechnungsentwurf: Paket E-09 (Schritt „Abrechnung“).
- Die Pakete V-04 (`IDocuments.CreateAsync`, `GetAsync`), V-09 (Belegart `invoicing.invoice`), V-01 (`IContactReader.SnapshotAsync`),
  V-02 (`IItemReader`), W-01 (`IStockReader`, `IStockBooking`), K-08 (`INumbers`).

## Umfang

1. Projekt `src/Modules/MatBiz.Rental` mit `RentalModule : IBizModule`: Id `rental`, `Tier = Extension`, Bereich „Betrieb“,
   `Requires = [contacts, items, invoicing]`, `Uses = [stock]`, Nummernkreise `rental.unit` (`M-{NNNNN}`) und `rental.contract`
   (`MV-{YYYY}-{NNNN}`).
2. Reine Regeln nach `MatBiz.Domain` als `RentalRules`:
   - Verfügbarkeit: freie Menge eines Mietgegenstands in einem Zeitraum = Menge − Summe der Mengen aller Vertragspositionen, die den
     Zeitraum berühren und nicht storniert oder zurückgegeben sind. Zeiträume sind ganze Tage, beide Enden eingeschlossen.
   - Preis: Tage × Tagespreis; gibt es einen Wochen- oder Monatspreis, gilt die günstigste Zerlegung in Monate, Wochen und Tage.
   - Abrechnungszeiträume: Ein Vertrag wird je nach `BillingCycle` einmal am Ende, wöchentlich oder monatlich abgerechnet; die Regel
     liefert die noch nicht abgerechneten Abschnitte bis zu einem Stichtag, den letzten anteilig nach Tagen.
   - Statusfolge des Vertrags: Draft → Reserved → Out → Returned → Closed; Cancelled nur aus Draft und Reserved.
3. `Models/`, `Data/` (`internal`), Migration.
4. `Business/RentalUnitService` (Mietgegenstände) und `Business/RentalContractService` (Verträge, Ausgabe, Rücknahme, Kaution).
   Reservieren und Ausgeben prüfen die Verfügbarkeit in derselben Transaktion unter einer Zeilensperre auf dem Mietgegenstand
   (`SELECT … FOR UPDATE`), damit zwei gleichzeitige Verträge nicht beide gewinnen.
5. `Business/RentalBillingService.BillAsync(contractId, until)`: legt mit `IDocuments.CreateAsync("invoicing.invoice", DocumentInput)`
   (V-04) einen Rechnungsentwurf mit einer Position je Vertragsposition und Abschnitt an (Text mit Zeitraum, `SupplyDate` und
   `SupplyDateTo` am Beleg, Vertragsnummer im Feld `Reference`) und merkt die Abschnitte mit der `AppId` des Entwurfs in `RentalBilling`.
   Ein Abschnitt wird nie zweimal abgerechnet; wird der Entwurf gelöscht, gibt ein Handler auf `kernel.document.deleted` (V-04) die
   Abschnitte wieder frei. Ein Mietvertrag ist kein Beleg des Belegkerns und steht nicht in der Belegkette. Steuerfälle bestimmt der Belegkern.
6. Kaution als eigener Vorgang, nicht als Rechnungsposition: erhalten, erstattet, einbehalten (mit Grund). Wird ein Teil einbehalten, bietet
   die Seite an, dafür eine Position in den nächsten Rechnungsentwurf zu legen; den Steuerfall wählt der Mensch (siehe Hinweise).
7. Rücknahme mit Zustand je Position (in Ordnung, beschädigt, fehlt) und Notiz; ein beschädigter Gegenstand kann gesperrt werden
   (`IsAvailable = false`) und fehlt dann im Kalender.
7a. Lager: Ist `stock` an und der Mietgegenstand mit einem Artikel verknüpft, bucht die Ausgabe einen Abgang und die Rücknahme einen
   Zugang (ein fehlender Gegenstand bleibt ausgebucht) über `IStockBooking.BookAsync(source, key, lines)` aus W-01, Quelle
   `rental.contract` mit der Vertragsnummer, Schlüssel je Vorgang und Position; so wird nie doppelt gebucht.
8. Seiten in `src/MatBiz.Web/Areas/rental/Pages`: `Units/Index`, `Units/Edit`, `Contracts/Index`, `Contracts/Details`, `Contracts/Edit`,
   `Calendar` (Mietgegenstände als Zeilen, Tage als Spalten, Belegung als Balken, Wahl von Woche und Monat). Der Kalender ist eine
   Tabelle aus MatUi-Mitteln; bei 390 px zeigt er eine Liste je Tag.
9. API in `src/MatBiz.Web/Api/Rental/RentalApi.cs`, Beiträge: Reiter „Mietverträge“ am Kontakt (`IRecordTabs`), Kachel „Heute zurück,
   heute raus“ (`ITile`), Suche. Texte in `Resources/Texts/rental.de.json` und `rental.en.json`, Tests, Durchlauf von Ende zu Ende.

### Daten

Schema `rental`, Standardspalten aus `BizDbContext`.

- `RentalUnit`: `Number`, `Name`, `ItemId` (uuid des Artikels, optional), `SerialNumber`, `Quantity` (1 für ein Einzelstück), `DayPrice`,
  `WeekPrice`, `MonthPrice` (die beiden letzten optional), `Deposit` (Vorschlag für die Kaution), `Condition` (Text), `IsAvailable`, `Notes`.
- `RentalContract`: `Number`, `ContactId` (uuid), `ContactName` und Anschrift als Momentaufnahme, `FromDate`, `ToDate`, `Status`,
  `BillingCycle` (AtEnd, Weekly, Monthly), `BilledUntil`, `Notes`.
- `RentalLine`: `ContractId`, `UnitId` (Fremdschlüssel im eigenen Schema), `Quantity`, `FromDate`, `ToDate`, `Price` (Momentaufnahme der
  drei Preise), `HandedOutAt`, `ReturnedAt`, `ReturnState` (Ok, Damaged, Missing), `ReturnNote`. Index auf `UnitId` + `FromDate` + `ToDate`.
- `RentalDeposit`: `ContractId`, `Kind` (Received, Refunded, Retained), `Amount`, `Date`, `Method`, `Reason`.
- `RentalBilling`: `ContractId`, `LineId`, `FromDate`, `ToDate`, `InvoiceId` (uuid); eindeutig je `LineId` + `FromDate`.

### Dienste (Business)

- `RentalUnitService`: `ListAsync(RentalUnitQuery)`, `FindAsync(id)`, `SaveAsync(RentalUnitInput)`, `DeleteAsync(id, revision)`,
  `AvailabilityAsync(from, to)` (je Mietgegenstand freie Menge und Belegungen), `FreeAsync(unitId, from, to)`.
- `RentalContractService`: `ListAsync(RentalContractQuery)`, `FindAsync(id)`, `SaveAsync(RentalContractInput)`, `ReserveAsync(id)`,
  `HandOutAsync(id, lineIds)`, `ReturnAsync(id, ReturnInput)`, `CancelAsync(id, reason)`, `CloseAsync(id)`, `AddDepositAsync(id, DepositInput)`.
- `RentalBillingService`: `DueAsync(until)` (Verträge mit offenen Abschnitten), `BillAsync(contractId, until)`.
- DTOs in `MatBiz.Contracts` (Namensraum `Rental`): `RentalUnitDto`, `RentalUnitInput`, `AvailabilityDto`, `RentalContractDto`,
  `RentalContractInput`, `RentalLineDto`, `ReturnInput`, `DepositDto`, `DepositInput`, `RentalBillingDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/rental/Calendar`, `/rental/Contracts`, `/rental/Contracts/Details`, `/rental/Contracts/Edit`, `/rental/Units`, `/rental/Units/Edit` |
| API | `GET/PUT/DELETE /api/apps/v1/rental/units[/{id}]`, `GET …/availability?from=&to=`, `GET/PUT/DELETE …/contracts[/{id}]`, `POST …/contracts/{id}/reserve`, `…/hand-out`, `…/return`, `…/cancel`, `…/close`, `…/deposits`, `…/bill` |
| Rechte | `rental.read`, `rental.write` (Verträge), `rental.units` (Mietgegenstände und Preise), `rental.bill` |
| Ereignisse | `rental.contract.reserved`, `rental.contract.handed-out`, `rental.contract.returned`, `rental.contract.billed` (veröffentlicht) |
| Einstellungen | `defaultBillingCycle` (Standard AtEnd), `returnDueHour` (nur Anzeige), `depositRequired` (Ausgabe erst nach erhaltener Kaution) |
| Erweiterungspunkte | `IRecordTabs` am Kontakt, `ITile`, Suche; Features `rental`, `rental.calendar` |

## Nicht im Umfang

- Verkauf von Zubehör und Verbrauchsmaterial zum Mietvertrag: normale Rechnungsposition in V-09, Bestand in W-01.
- Wiederkehrende Rechnungen ohne Mietgegenstand (Abos): E-04. Wartung der Mietgegenstände: E-09.
- Einzelne Seriennummern mit Verlauf: E-02. Online-Buchung durch Kunden: kein Paket.
- Mahnung überfälliger Rückgaben per Regel: E-14. Seiten im Desktop-Client: kein Paket, die API reicht dafür aus.

## Fertig, wenn

- [ ] `RentalRulesTests`: Verfügbarkeit bei sich berührenden und überlappenden Zeiträumen (Rückgabe am 10., neue Ausgabe am 10. zählt
      als Überschneidung), Preiszerlegung in Monate, Wochen und Tage, Abschnitte je `BillingCycle` mit anteiligem Rest, Statusfolge.
- [ ] `RentalContractTests.Two_reservations_at_once_do_not_both_win`: Zwei gleichzeitige Aufrufe für das letzte freie Stück ergeben
      einen Erfolg und eine Ablehnung mit Meldung am Feld.
- [ ] `RentalContractTests.Hand_out_and_return_follow_the_flow`: Ausgabe nur aus `Reserved`, mit `depositRequired` erst nach erhaltener
      Kaution; Rückgabe mit Zustand; ein gesperrter Gegenstand ist im Kalender nicht mehr frei.
- [ ] `RentalBillingTests.A_period_is_billed_once`: monatlicher Vertrag über zehn Wochen, drei Läufe, kein Abschnitt doppelt, die Summe
      der Entwürfe entspricht dem Vertragspreis; jeder Entwurf nennt die Vertragsnummer als Bezug; ein gelöschter Entwurf gibt frei.
- [ ] `RentalDepositTests`: erhalten, teilweise einbehalten, Rest erstattet; die Summe geht auf; ohne Grund kein Einbehalt.
- [ ] `RentalApiTests`: `409` bei alter `revision`, `403` ohne Recht, `404 module_off`; Vertragstest mit `tests/contracts` grün.
- [ ] Modul aus: Menü, Seiten, Kachel und Features fehlen, die Daten bleiben (Test).
- [ ] Durchlauf von Ende zu Ende mit Playwright: Mietgegenstand anlegen, Vertrag für nächste Woche, reservieren, Kalender zeigt den Balken,
      Kaution, ausgeben, zurücknehmen, abrechnen, Rechnungsentwurf öffnet sich; Kalender geprüft bei 390 px.
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Kaution und Steuer: Der Recherchebericht 09 sagt nichts dazu, wie eine einbehaltene Kaution steuerlich zu behandeln ist. Das Paket legt
  deshalb keinen Steuerfall fest; die Position entsteht nur auf Wunsch, und der Mensch wählt den Steuerfall. Vor dem Echtbetrieb prüfen.
- Lager: Mietgegenstände führt dieses Modul selbst, nicht `stock`; sie sind kein Verkaufsbestand. Ist `stock` an, zeigt die Seite des
  Mietgegenstands über `IStockReader` den Bestand des verknüpften Artikels an, und Ausgabe und Rücknahme buchen über den
  Schreib-Vertrag `IStockBooking` aus W-01 (Schritt 7a); am Lager selbst wird nichts geändert.
- Kein Ausschluss über `EXCLUDE USING gist`: Das bräuchte die Erweiterung `btree_gist` in jeder Datenbank und rechnet keine Mengen. Die
  Zeilensperre aus Schritt 4 reicht und läuft auch in der Datenbank von MatCloud (X-01).
- Zeiträume sind Kalendertage ohne Uhrzeit, in der Zeitzone der Firma (`IBizHost`). Stundenweise Miete ist nicht vorgesehen.
