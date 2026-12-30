---
id: E-12
title: Vermietung
phase: E
lane: server
repo: MatBiz
size: M
depends: [W-01, V-09]
status: fertig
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

- [x] `RentalRulesTests`: Verfügbarkeit bei sich berührenden und überlappenden Zeiträumen (Rückgabe am 10., neue Ausgabe am 10. zählt
      als Überschneidung), Preiszerlegung in Monate, Wochen und Tage, Abschnitte je `BillingCycle` mit anteiligem Rest, Statusfolge.
- [x] `RentalContractTests.Two_reservations_at_once_do_not_both_win`: Zwei gleichzeitige Aufrufe für das letzte freie Stück ergeben
      einen Erfolg und eine Ablehnung mit Meldung am Feld.
- [x] `RentalContractTests.Hand_out_and_return_follow_the_flow`: Ausgabe nur aus `Reserved`, mit `depositRequired` erst nach erhaltener
      Kaution; Rückgabe mit Zustand; ein gesperrter Gegenstand ist im Kalender nicht mehr frei.
- [x] `RentalBillingTests.A_period_is_billed_once`: monatlicher Vertrag über zehn Wochen, drei Läufe, kein Abschnitt doppelt, die Summe
      der Entwürfe entspricht dem Vertragspreis; jeder Entwurf nennt die Vertragsnummer als Bezug; ein gelöschter Entwurf gibt frei.
- [x] `RentalDepositTests`: erhalten, teilweise einbehalten, Rest erstattet; die Summe geht auf; ohne Grund kein Einbehalt.
- [x] `RentalApiTests`: `409` bei alter `revision`, `403` ohne Recht, `404 module_off`; Vertragstest mit `tests/contracts` grün.
- [x] Modul aus: Menü, Seiten, Kachel und Features fehlen, die Daten bleiben (Test).
- [x] Durchlauf von Ende zu Ende mit Playwright: Mietgegenstand anlegen, Vertrag für nächste Woche, reservieren, Kalender zeigt den Balken,
      Kaution, ausgeben, zurücknehmen, abrechnen, Rechnungsentwurf öffnet sich; Kalender geprüft bei 390 px.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Kaution und Steuer: Der Recherchebericht 09 sagt nichts dazu, wie eine einbehaltene Kaution steuerlich zu behandeln ist. Das Paket legt
  deshalb keinen Steuerfall fest; die Position entsteht nur auf Wunsch, und der Mensch wählt den Steuerfall. Vor dem Echtbetrieb prüfen.
- Lager: Mietgegenstände führt dieses Modul selbst, nicht `stock`; sie sind kein Verkaufsbestand. Ist `stock` an, zeigt die Seite des
  Mietgegenstands über `IStockReader` den Bestand des verknüpften Artikels an, und Ausgabe und Rücknahme buchen über den
  Schreib-Vertrag `IStockBooking` aus W-01 (Schritt 7a); am Lager selbst wird nichts geändert.
- Kein Ausschluss über `EXCLUDE USING gist`: Das bräuchte die Erweiterung `btree_gist` in jeder Datenbank und rechnet keine Mengen. Die
  Zeilensperre aus Schritt 4 reicht und läuft auch in der Datenbank von MatCloud (X-01).
- Zeiträume sind Kalendertage ohne Uhrzeit, in der Zeitzone der Firma (`IBizHost`). Stundenweise Miete ist nicht vorgesehen.

## Umsetzung

MatBiz.Contracts 0.80.0, MatBiz.Domain 0.45.0, Ablauf `tests/e2e/flows/89-rental.mjs`, Beschreibung der API in `docs/API.md`.

### Was es gibt

- **Mietgeräte** mit Stückzahl, Stück außer Betrieb, Tages-, Wochen- und Monatspreis (netto), Kaution, Seriennummer, Zustand und auf Wunsch einem Artikel. Gesperrte sind nirgends frei.
- **Mietverträge** `Draft` → `Reserved` → `Out` → `Returned` → `Closed`, daneben `Cancelled`. Positionen haben eine eigene Seite mit „Speichern und nächste“, die Tabelle am Vertrag zeigt nur an.
- **Kalender** für Woche und Monat: Balken je Vertrag, mehrere Zeilen, wenn von einem Gerät mehrere Stück vergeben sind; auf dem Handy eine Liste je Tag.
- **Übergabe und Rücknahme** auch in Teilen, mit Zustand, Notiz und Sperre je Position. **Kaution** erhalten, erstattet, einbehalten mit Grund.
- **Abrechnen**: ein Entwurf mit einer Zeile je Position und Abschnitt, Vertragsnummer als Bezug, Mietzeit als Leistungszeitraum.
- Reiter „Mietverträge“ am Kontakt, Kachel „Heute zurück, heute raus“, Suche, Verlauf, Demo. Wie viele überfällig oder abzurechnen sind, steht an den Ansichten der Vertragsliste; einen Zähler im Menü verlangt der Umfang nicht.

### Wie reserviert und abgerechnet wird

- **Frei** ist die Stückzahl weniger der größten Menge, die an einem Tag des Zeitraums gleichzeitig weg ist. Zwei Verträge nacheinander nehmen dasselbe Stück; die Summe aller berührten Positionen aus dem Umfang hätte es
  zweimal gezählt. Was draußen ist, bleibt belegt, bis es zurück ist, auch über den letzten Tag hinaus.
- Geprüft wird in der Transaktion, die speichert, unter Sperre: zuerst die Zeile des Vertrags, dann die Mietgeräte nach ihrer Id. Das gilt für Reservieren, Verlängern, Verschieben, neue Positionen und Übergabe.
  Ein neuer Vertrag mit mehreren Positionen sperrt alle seine Mietgeräte auf einmal, gleich in welcher Reihenfolge sie kommen. Geprüft werden nur Tage, die dazukommen.
- **Übergabe**: Für die reservierten Tage zählt nur, was wirklich draußen oder außer Betrieb ist. Ist ein Stück verspätet, bekommt das vorhandene, wer zuerst kommt. Geht etwas früher hinaus, müssen die Tage davor ganz frei sein.
- **Verschieben**: Bleibt der Vertrag gleich lang, ziehen alle Positionen um gleich viele Tage mit. Wird er länger oder kürzer, folgen die an seinem Anfang und Ende; läge eine andere damit außerhalb, wird sie genannt und abgelehnt.
- Entwurf und Vermerke sind eine Transaktion (`IDocuments.TogetherAsync`) auf der gesperrten Zeile des Vertrags. Wer als Zweiter kommt, bekommt denselben Entwurf.
- Ein **Abschnitt** kostet, um wie viel die Miete mit ihm wächst. Alle zusammen kosten deshalb genau, was die ganze Zeit kostet, auch wenn der Vertrag länger oder kürzer wird oder ein Abschnitt in der Mitte wieder frei wird.
- **Entwurf gelöscht, Rechnung storniert**: Ihre Tage und der einbehaltene Teil der Kaution sind wieder offen, ein abgeschlossener Vertrag steht wieder auf `Returned`. Es zählt, wie der Beleg jetzt steht, nicht die Reihenfolge der
  Ereignisse; was bei ausgeschaltetem Modul geschah, wird beim Einschalten nachgeholt.
- **Kopie einer Rechnung**: Sie rechnet nichts ab und gibt nichts frei. Nennt eine andere Rechnung den Vertrag als Bezug, fragt die Seite einmal nach; die API antwortet `invoice_exists`, bis `again` mitkommt.
- Eine Gutschrift über einen Teil öffnet nichts.
- **Neuer Steuersatz**: Eine Rechnung hat einen Leistungstag und damit einen Satz. Ändert er sich zwischen zwei Abschnitten, kommen erst die mit dem alten Satz auf einen Entwurf, die anderen auf den nächsten; die Seite nennt den Betrag, der
  folgt. Seite und Entwurf fragen dieselbe Stelle (`SplitAsync`). Die einbehaltene Kaution geht auf die letzte Rechnung.
- **Aus der Rechnung genommen**: Entfernt jemand eine Zeile aus dem Entwurf, zählt sie weiter als berechnet. Der Vertrag sagt es, und Abschließen fragt nach. „Wieder öffnen“ (`POST reopen`) gibt genau diese Zeilen frei, nie von allein: Wer
  mehrere Zeilen durch eine ersetzt hat, bekäme die Tage sonst ein zweites Mal.
- **Lager**: Die Übergabe bucht einmal hinaus (`out:<Position>`), die Rücknahme nimmt genau diese Buchung zurück (`ReverseAsync`), damit
  auch die richtige Seriennummer zurückkommt. Fehlt ein Teil, geht er danach noch einmal hinaus (`missing:<Position>`), und jemand nennt seine Nummer. Ein gelöschter Artikel wird übergangen und hält keine andere Position auf. Was ohne Lager hinausging, wird nie nachgebucht; was mit Lager hinausging und ohne zurückkam,
  kommt beim Einschalten zurück.

### Entscheidungen

- Eine Position behält die Preise, die das Mietgerät hatte, als sie entstand oder ein anderes Gerät bekam. Ein eigener Preis im Vertrag ist nicht vorgesehen; ein Rabatt gehört in den Rechnungsentwurf.
- **Kommt etwas früher zurück**, zählt die vereinbarte Zeit, außer jemand wählt „Berechnen bis“. **Kommt es später**, zählt jeder Tag. Was schon berechnet ist, nimmt die Rücknahme nicht zurück (`billed_beyond`): erst die Rechnung stornieren.
- **Wird früher übergeben**, zählt die Miete ab dem vereinbarten Tag; belegt ist das Gerät ab der Übergabe.
- Tage, die nichts mehr kosten, stehen als „Ohne Berechnung“ auf der Rechnung, sobald etwas anderes berechnet wird. Allein machen sie keine Rechnung.
- `depositRequired` verlangt die vereinbarte Kaution, sonst die Summe der Vorschläge. Nennt ein Gerät keine, ist die Summe nicht bekannt: Dann muss etwas erhalten oder die Kaution im Vertrag eingetragen sein (0 heißt keine).
- Storno und Abschluss gehen erst, wenn keine Kaution mehr da ist; Abschluss mit offener Miete nur, wenn jemand ausdrücklich verzichtet.
- Fehlt etwas bei der Rückgabe, ist es immer gesperrt, Beschädigtes auf Wunsch. Von mehreren Stück gehen nur die betroffenen außer Betrieb.
- Der Kunde steht ab der Reservierung fest. Wird er gelöscht, sperren ihn die Kontakte nur (`IContactUsage`); dann lässt sich im Vertrag ein anderer wählen, damit die Miete nicht verloren geht. Ein stornierter Vertrag hält ihn nur, wenn Kaution
  geflossen ist.
- Preise sieht, wer `rental.read` hat: Übergabe und Rücknahme brauchen sie. Rechnungen und ihre Nummern sieht nur, wer Rechnungen lesen darf, den Bestand nur, wer das Lager lesen darf. Die Ansicht „Abzurechnen“ zählt nur für den, der es darf.
- Jede Änderung an Position, Kaution oder Abrechnung hebt die `Revision` des Vertrags, steht im Verlauf aber nur einmal (`RentalScope.SaveAsync`).
- Ereignisse nennen Ids und Nummern, keine Namen. `rental.contract.billed` braucht `rental.bill`.
- Ein Vertrag reicht von der ersten bis zur letzten Position. Beim Erfassen merkt sich die Seite die vereinbarten Tage für die nächste Position; wer später eine hinzufügt, bekommt die Tage des Vertrags vorgeschlagen.
- Ein Gerät, dessen Stück alle außer Betrieb sind, gilt überall als gesperrt, auch im Filter der Liste.

### Abweichungen vom Paket

- Features `rental.contracts` und `rental.calendar`: Ein Feature heißt nie wie sein Modul.
- Dazu gekommen: `Units/Details` (Ziel von Suche und Verknüpfung) und eigene Seiten für Position, Übergabe, Rücknahme, Kaution, Abrechnung und Storno. In der API `lines`, `DELETE deposits/{id}`, `GET due`, `GET summary`.
- `BilledUntil` wird aus den Vermerken gerechnet und nicht gespeichert. `HandedOutOn` und `ReturnedOn` sind Tage. `Tage × Tagespreis` ist die Obergrenze, der günstigste Weg gilt.
- Der Abschnitt kostet nicht anteilig nach Tagen, sondern nach dem Zuwachs der Miete: Nur so geht die Summe bei Wochen- und Monatspreisen auf.
- Eine eigene Datei `rental.css` für den Kalender (wie `pos.css`): MatUi hat keine Tabelle mit Balken über mehrere Tage.

### Grenzen

- Stundenweise Miete, eigene Felder, Preise je Kunde und ein Reiter an der Rechnung gibt es nicht. Eine Position kommt im Ganzen zurück, nicht stückweise.
- Fehlt bei der Rückgabe ein Teil und wurde der Standard-Lagerort seit der Übergabe geändert, geht das fehlende Stück am neuen Standard-Lagerort hinaus (`missing:<Position>`),
  obwohl die Rücknahme an den alten bucht. Die Summe stimmt; die beiden Orte gleicht eine Umbuchung aus.
- Kaution bucht nichts in Zahlungen oder Bank; sie ist nur am Vertrag vermerkt.
- Der einbehaltene Betrag ist brutto. Aus netto gerechnet kann die Zeile bei einzelnen Beträgen um einen Cent abweichen.
- Der Hinweis auf eine entfernte Zeile sieht nur, ob sie noch da ist: Eine geänderte Menge oder ein geänderter Preis fällt nicht auf. Am abgeschlossenen Vertrag steht er nicht mehr.
- Liegen mehrere einbehaltene Beträge vor und nach einem Satzwechsel und wird keine Miete mehr berechnet, gilt für alle der Satz des letzten Tages; der Betrag stimmt trotzdem.

### Das prüft ein Steuerberater

- Miete als sonstige Leistung zum Regelsatz: ermäßigte Gegenstände (Anlage 2 UStG) und Beförderungsmittel für Privatkunden im Ausland nimmt das Modul nicht aus.
- Abschnitte während der Mietzeit sind Teilleistungen mit eigenem Zeitraum; ein Satzwechsel in einem Abschnitt gilt nach dessen letztem Tag, und Abschnitte mit verschiedenen Sätzen bekommen eigene Rechnungen.
- Einbehaltene Kaution: Schadenersatz (nicht steuerbar) oder Entgelt. Das Programm schlägt nichts vor, der Mensch wählt den Steuerfall oder nimmt sie nicht auf die Rechnung. Einen Fall „Schadenersatz im Inland“ kennt der Belegkern nicht.
- Wie die Kaution gebucht wird (Verbindlichkeit), gehört in die Buchhaltung.
