---
id: E-09
title: Service & Wartung
phase: E
lane: server
repo: MatBiz
size: M
depends: [V-09]
status: fertig
---

# E-09 · Service & Wartung

## Ziel

Betriebe, die Anlagen beim Kunden betreuen, führen diese Anlagen mit Wartungsintervall, sehen fällige Wartungen und arbeiten Serviceaufträge
(Reparatur, Wartung, Installation) mit Stunden und Material ab. Ein erledigter Auftrag wird mit einem Klick zu einem Rechnungsentwurf. Das Modul
`service` ist eine Erweiterung: aus, bis eine Firma es einschaltet.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3 (Schichten), 4.1 bis 4.3 (Manifest, Schalten, Verträge), 5.1, 5.2 (Belegkette), 5.5 (Client-API).
- Vorlage in Generation 2 (Branch `gen2`), seit 1.11.2026 geparkt und nie an spätere Plattformänderungen angepasst:
  - `parked/Modules/MatBiz.Modules.Service/Data/ServiceDbContext.cs`: `Equipment`, `Ticket`, `TicketItem` und die Enums `TicketKind`,
    `TicketPriority`, `TicketStatus`, `ItemKind`.
  - `parked/Modules/MatBiz.Modules.Service/Services/ServiceService.cs`: die Regeln `NextStatuses`, `NextAfter`, `IsOpen`, `Hours`, `Amount`,
    `PlanMaintenanceAsync`, `SetStatusAsync`, `AddItemAsync`, `RemoveItemAsync`.
  - `parked/Modules/MatBiz.Modules.Service/ServiceModule.cs` (Rechte, Ereignisse, Einstellungen `hourlyRate`, `dueDays`) und
    `Api/ServiceApi.cs` (Form der Endpunkte).
  - `parked/tests/ServiceTests.cs`: zwei Tests, die mitkommen.
- Die Pakete V-04 (`IDocuments.CreateAsync`, `DocumentInput`), V-09 (Belegart `invoicing.invoice`), V-01 (`IContactReader`), V-02
  (`IItemReader.LineAsync`), K-08 (`INumbers`) und K-17 (`ITodoSource`), jeweils die Abschnitte „Dienste“.

## Umfang

1. Projekt `src/Modules/MatBiz.Service` mit `ServiceModule : IBizModule`: Id `service`, `Tier = Extension`, Bereich „Betrieb“,
   `Requires = [contacts, invoicing]`, `Uses = [items, stock]`, Symbol `wrench`. Das Manifest meldet Rechte, Menü („Serviceaufträge“,
   „Anlagen & Wartung“), die Nummernkreise `service.asset` (Muster `A-{NNNNN}`) und `service.order` (`S-{NNNNN}`), Einstellungen,
   Ereignisse, eine Kachel, die Suche und die Features an. Die eigene Tabelle `NumberSequence` aus Generation 2 entfällt (Nummernkreise
   des Kerns, K-08).
2. Reine Regeln nach `MatBiz.Domain` als `ServiceRules`: Statusfolge (`NextStatuses`), nächster Termin (`NextAfter`), offene Zustände,
   Summe der Stunden, Betrag eines Auftrags (je Position auf zwei Stellen gerundet), Prüfung „Stunden in Viertelstunden, mehr als 0 und
   höchstens 24“. Die Texte der Meldungen kommen in den Textkatalog, nicht in die Regeln.
3. `Models/` und `Data/` (alles `internal`) mit erster Migration; die Entitäten heißen jetzt `Asset`, `ServiceOrder`, `ServiceOrderItem`.
4. `Business/AssetService` und `Business/ServiceOrderService` (öffentlich, sprechen nur DTOs). Wer handelt und welches Datum „heute“ ist,
   kommt von `IBizHost`, nicht aus `HttpContext` oder `DateTime.Now`.
5. Abrechnung: `BillAsync` legt mit `IDocuments.CreateAsync("invoicing.invoice", DocumentInput)` (V-04) einen Rechnungsentwurf an: eine
   Position je Auftragsposition, Kontakt und Anschrift aus `IContactReader.SnapshotAsync`, Leistungsdatum = `DoneDate`, die Nummer des
   Serviceauftrags im Feld `Reference`. Den Steuerfall bestimmt der Belegkern über die Steuer-Engine; das Modul rechnet keine Steuer.
   Der Auftrag merkt sich `InvoiceId` und steht danach auf `Billed`. Ein Serviceauftrag ist kein Beleg des Belegkerns und steht deshalb
   nicht in der Belegkette; die Verbindung zeigen der Bezug auf der Rechnung und der Reiter aus Schritt 9.
6. Wartung: Liste der fälligen Anlagen (nächster Termin höchstens `dueDays` Tage entfernt), „Wartung einplanen“ legt einen Auftrag der Art
   `Maintenance` an, höchstens einen offenen je Anlage. Mit der Einstellung `autoPlan` erledigt das ein täglicher Hintergrunddienst für jede
   Firma, in der das Modul an ist.
7. Seiten in `src/MatBiz.Web/Areas/service/Pages`: `Orders/Index`, `Orders/Details`, `Orders/Edit`, `Assets/Index`, `Assets/Details`,
   `Assets/Edit`, gebaut mit dem Listen-Baukasten (K-12). Stunden und Material werden auf der Detailseite des Auftrags erfasst.
8. API in `src/MatBiz.Web/Api/Service/ServiceApi.cs`; Seiten und API rufen dieselben Dienste.
9. Beiträge zu anderen Modulen: Reiter „Anlagen“ und „Serviceaufträge“ am Kontakt, Reiter „Serviceauftrag“ an der Rechnung
   (`IRecordTabs`), Kachel „Wartungen fällig“ (`ITile`), Suche über Aufträge und Anlagen (`IRecordSource`), eigene Felder für beide
   Datensatzarten (K-10), fällige Wartungen als Punkte unter „Zu erledigen“ (`ITodoSource`).
10. Texte in `Resources/Texts/service.de.json` und `service.en.json`, Tests, Durchlauf von Ende zu Ende, Vertragsdateien in `tests/contracts`.

### Daten

Schema `service`. Jede Tabelle trägt die Standardspalten aus `BizDbContext` (`Id`, `AppId`, `CompanyId`, `Revision`, Audit, `UpdateState`).

- `Asset`: `Number`, `Name`, `SerialNumber`, `ContactId` (uuid, `AppId` des Kontakts, kein Fremdschlüssel), `ContactName` (Momentaufnahme),
  `Location`, `InstalledOn`, `IntervalMonths` (null = keine Wartung), `LastMaintenance`, `NextMaintenance`, `IsActive`, `Notes`,
  `CustomValues` (jsonb). Eindeutig: `CompanyId` + `Number` unter den nicht gelöschten Zeilen; Index auf `CompanyId` + `NextMaintenance`.
- `ServiceOrder`: `Number`, `Title`, `Kind` (Repair, Maintenance, Installation, Other), `Priority` (Low, Normal, High, Urgent), `Status`
  (New, Scheduled, InProgress, Done, Billed, Cancelled), `ContactId`, `ContactName`, `AssetId` (Fremdschlüssel im eigenen Schema, beim
  Löschen der Anlage null), `TechnicianId` (uuid der Person), `ScheduledDate`, `DoneDate`, `Description`, `Resolution`, `InvoiceId`
  (uuid des Rechnungsentwurfs, null vor der Abrechnung), `CustomValues`.
- `ServiceOrderItem`: `OrderId`, `Kind` (Labor, Material), `WorkDate`, `Description`, `Quantity` und `UnitPrice` (numeric(12,2)),
  `ItemId` (uuid eines Artikels, optional), `PersonId` (wer gearbeitet hat, nur bei Labor).

Regeln aus Generation 2, die bleiben: Eine Wartung gehört zu einer Anlage und übernimmt deren Kontakt. `Scheduled` braucht einen Termin,
`Done` braucht eine Beschreibung der Arbeit. Wird eine Wartung erledigt, setzt das die Anlage auf `LastMaintenance = heute` und
`NextMaintenance = heute + Intervall`. Auf einen erledigten oder stornierten Auftrag wird nichts mehr gebucht.

### Dienste (Business)

- `AssetService`: `ListAsync(AssetQuery)`, `FindAsync(id)`, `SaveAsync(AssetInput)`, `DeleteAsync(id, revision)`, `DueAsync()`,
  `PlanMaintenanceAsync(assetId)`.
- `ServiceOrderService`: `ListAsync(ServiceOrderQuery)`, `FindAsync(id)`, `SaveAsync(ServiceOrderInput)`, `DeleteAsync(id, revision)`,
  `SetStatusAsync(id, status, resolution)`, `AddItemAsync(id, ServiceOrderItemInput)`, `RemoveItemAsync(id, itemId)`, `BillAsync(id)`.
- DTOs in `MatBiz.Contracts` (Namensraum `Service`): `AssetDto`, `AssetInput`, `AssetQuery`, `ServiceOrderDto` (mit `Hours`, `Amount`,
  `NextStatuses`), `ServiceOrderInput`, `ServiceOrderQuery`, `ServiceOrderItemDto`, `ServiceOrderItemInput`, `ServiceOrderEvent`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/service/Orders`, `/service/Orders/Details`, `/service/Orders/Edit`, `/service/Assets`, `/service/Assets/Details`, `/service/Assets/Edit` |
| API | `GET/PUT/DELETE /api/apps/v1/service/assets[/{id}]`, `GET …/assets?due=true`, `POST …/assets/{id}/plan-maintenance`, `GET/PUT/DELETE …/orders[/{id}]`, `POST …/orders/{id}/items`, `DELETE …/orders/{id}/items/{itemId}`, `POST …/orders/{id}/status`, `POST …/orders/{id}/bill` |
| Rechte | `service.read`, `service.write`, `service.assets` (Anlagen und Intervalle ändern), `service.bill` |
| Ereignisse | `service.order.created`, `service.order.completed` (mit Positionen, Stunden, Betrag), `service.order.billed` (veröffentlicht) |
| Einstellungen | `hourlyRate` (Vorschlag für den Preis einer Stunde), `dueDays` (Standard 30, 0 bis 365), `autoPlan` (Standard aus) |
| Erweiterungspunkte | `IRecordTabs` am Kontakt, `ITile` „Wartungen fällig“, Suche; Features `service`, `service.maintenance` |

## Nicht im Umfang

- Zeiten auf Projekte buchen und Projekte abrechnen: E-05. Wartungsverträge mit wiederkehrender Rechnung: E-04.
- Serien- und Chargennummern des verbauten Materials: E-02. Der Bestand selbst gehört W-01; dieses Paket bucht Material nur über
  dessen Schreib-Vertrag `IStockBooking` (siehe Hinweise).
- Seiten im Desktop-Client und Erfassung am Telefon (X-02); die API reicht dafür. Regeln aus Service-Ereignissen: E-14. Handwerk: B-03.

## Fertig, wenn

- [x] `ServiceRulesTests.Statuses_follow_the_flow` ist aus `parked/tests/ServiceTests.cs` übernommen und grün, einschließlich
      `NextAfter(31.08.2026, 6) = 28.02.2027`.
- [x] `ServiceTests.Maintenance_and_orders_follow_the_rules` (in der Vorlage `Maintenance_and_tickets_follow_the_rules`) ist auf
      `/api/apps/v1/service` umgestellt und grün: Nummern `A-00001` und `S-00001`, Liste der fälligen Anlagen, nur eine offene Wartung je Anlage, Viertelstunden, Abschluss nur mit Beschreibung, Betrag
      249,80, nächster Termin um das Intervall verschoben, `service.order.completed` in der Outbox.
- [x] `ServiceBillingTests.A_done_order_becomes_one_invoice_draft`: Der Entwurf hat alle Positionen und die Auftragsnummer als Bezug; ein
      zweiter Aufruf liefert denselben Entwurf; ein Auftrag ohne Positionen oder ohne Kontakt wird mit einer Meldung am Feld abgelehnt.
- [x] `ServiceApiTests`: `PUT` mit alter `revision` gibt `409` mit dem aktuellen Stand, ohne Recht `403`, bei ausgeschaltetem Modul
      `404 module_off`.
- [x] `ServiceModuleTests.Switching_off_hides_everything_and_keeps_the_data`: Menü, Seiten, Kachel, Suche und Features sind weg, nach dem
      Einschalten sind Anlagen und Aufträge wieder da.
- [x] `ServiceAutoPlanTests`: Der Hintergrunddienst legt für eine fällige Anlage genau einen Wartungsauftrag an, auch bei zwei Läufen.
- [x] Durchlauf von Ende zu Ende mit Playwright (eigene Headless-Shell): Anlage anlegen, Wartung einplanen, Stunden und Material buchen,
      abschließen, abrechnen, der Rechnungsentwurf öffnet sich; geprüft auch bei 390 px.
- [x] OpenAPI und Ereigniskatalog in `tests/contracts` sind um `service` erweitert, der Vertragstest ist grün.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Die geparkte Vorlage ist eine Quelle für Regeln, nicht für den Aufbau: Dort geben Dienste `IQueryable` und Entitäten heraus, benutzen
  `MatBiz.Sdk.Ui.Fmt` und lesen die Währung aus den Einstellungen eines anderen Moduls (`settings.Get("products", "currency")`). Im Neubau
  kommt die Währung aus den Stammdaten der Firma.
- In Generation 2 war `Billed` nur ein Status von Hand. Neu setzt ihn allein `BillAsync`; der Rückweg `Done → InProgress` bleibt, solange
  kein Rechnungsentwurf besteht.
- Material aus dem Lager: Ein eigener Handler auf `service.order.completed` bucht das Material mit `ItemId` über
  `IStockBooking.BookAsync(source, key, lines)` aus `MatBiz.Contracts/Stock` (W-01) aus, mit der Id des Ereignisses als Schlüssel. Ist
  `stock` aus (`IStockBooking.Available` falsch), wird nichts gebucht; `stock` wird nicht aus diesem Branch geändert.
- Entscheidung des Inhabers: Service als eigenes Modul oder später MatTicket anbinden. Der Plan rechnet mit dem eigenen Modul, weil
  MatTicket heute keine Plattform-API hat (Recherchebericht 08).

## Umsetzung

MatBiz.Contracts 0.70.0, MatBiz.Domain 0.41.0, Ablauf `tests/e2e/flows/85-service.mjs`, Beschreibung der API in `docs/API.md`.

### Was es gibt

- **Anlagen** mit Kunde, Standort, Seriennummer, Intervall (1 bis 120 Monate) und nächster Wartung, die sich aus letzter Wartung oder Inbetriebnahme ergibt oder von Hand gesetzt wird.
- **Wartung einplanen**: ein Knopf an der Anlage, ein Punkt unter „Zu erledigen", oder von selbst (`autoPlan`, stündlicher Job). Höchstens eine offene Wartung je Anlage, das sichert auch ein eindeutiger Index.
- **Serviceaufträge** `New` → `Scheduled` → `InProgress` → `Done` → `Billed`, daneben `Cancelled`. Stunden und Material haben eine eigene Seite mit „Speichern und nächste". Die Tabelle am Auftrag zeigt nur an.
- **Rechnung anlegen**: ein Entwurf mit einer Zeile je Buchung, Auftragsnummer als Bezug, Tag der Erledigung als Leistungsdatum und den Standardtexten der Firma.
- Reiter „Anlagen" und „Serviceaufträge" am Kontakt, „Serviceauftrag" an der Rechnung, Kachel, Suche, eigene Felder, Verlauf, Demo.

### Wie abgerechnet und gebucht wird

- Entwurf und Vermerk am Auftrag sind eine Transaktion (`IDocuments.TogetherAsync`) auf der gesperrten Zeile des Auftrags. Wer als Zweiter kommt, bekommt denselben Entwurf.
- Entwurf gelöscht oder Rechnung storniert: Der Auftrag steht wieder auf `Done`. Es zählt immer, wie der Beleg jetzt steht, nicht die Reihenfolge der Ereignisse. Eine Gutschrift über einen Teil öffnet nichts.
- `ServiceStock.SyncAsync` macht das Lager so, wie die Aufträge es sagen: Offenes Material ist reserviert, erledigtes geht einmal hinaus, wieder aufgenommenes kommt einmal zurück (`ReverseAsync`).
  Es läuft gleich nach dem Speichern, mit jedem eigenen Ereignis, stündlich und beim Einschalten des Lagers. Schlüssel im Lager ist die Id der Erledigung (`OrderCompletion`), nicht die des Ereignisses.
- Material, das bei ausgeschaltetem Lager verbraucht wurde, wird nie nachgebucht. War es vor dem Ausschalten schon ausgebucht und wird der Auftrag ohne Lager aufgenommen und wieder erledigt,
  folgt das Lager beim Einschalten: einmal zurück, einmal hinaus.
- Beim Einschalten gibt das Lager auch frei, was es für erledigte, stornierte und gelöschte Aufträge noch hält (`IStockReader.HoldersAsync`).
- „Erledigt am" ist der Leistungstag der Rechnung und der Tag, ab dem die nächste Wartung zählt. Das Lager bucht am Tag, an dem jemand „Erledigt" drückt: Bewegungen werden nicht zurückdatiert.

### Entscheidungen

- **Preis unbekannt ist `null`, nie 0.** Der Auftrag zeigt dann „Preis fehlt", hat keinen Betrag, und die Abrechnung sagt es. 0 heißt kostenlos. Der Einzelpreis hat vier Nachkommastellen wie bei Artikeln, nicht zwei.
- `Scheduled` folgt dem Termin: Ein neuer Auftrag mit Termin ist geplant, ohne Termin wieder neu.
- An einem erledigten Auftrag lassen sich noch Tag, Text und Preis einer Buchung und der Kopf ändern, nicht Menge, Artikel, Art und Anlage. Dafür nimmt man ihn wieder auf; dann bekommt auch die Anlage ihre Termine zurück.
- Eine Anlage mit Aufträgen wird stillgelegt, nicht gelöscht. Ein Auftrag mit Buchungen wird storniert, nicht gelöscht.
- **Ein Auftrag behält seinen Kunden.** Den Kunden der Anlage bekommt er nur, wenn er selbst keinen hat, oder wenn eine Wartung auf eine andere Anlage umzieht (die Meldung nennt ihn dann).
  Bekommt die Anlage einen anderen Kunden, zieht ihre Wartung in derselben Transaktion mit, solange niemand begonnen hat und sie noch den bisherigen Kunden hat. Eine begonnene bleibt, und die Meldung nennt sie.
- **Anderer Artikel, neuer Text und Preis.** Was im Formular noch so steht wie gespeichert, gilt als nicht eingetragen. Ein Staffelpreis folgt der Menge, ein von Hand gesetzter Preis bleibt.
- **Gebrauchtware mit Differenzbesteuerung nimmt ein Auftrag nicht an** (`used_item`), wie die Kasse: beim Buchen und noch einmal bei der Abrechnung. Ihr Preis ist ein Endpreis, der Auftrag rechnet netto.
- „Erledigt" schlägt den letzten Tag mit Stunden vor, ohne Stunden den letzten mit Material, das nicht vor dem Termin gebucht ist (das war nur zurückgelegt), sonst heute. Nach dem Wiederaufnehmen
  bleibt der frühere Tag, bis eine spätere Arbeit dazukommt. In der API ist `doneDate` freiwillig.
- Eine Wartung, die spät eingetragen wird, setzt die Anlage nicht hinter eine spätere zurück.
- Steht die Auftragsnummer als Bezug auf einer anderen Rechnung oder einem Entwurf, fragt die Seite einmal nach; die API antwortet `invoice_exists`, bis `again` mitkommt.
- Der Auftrag zeigt „Rechnung netto" nur, wenn der Betrag vom eigenen abweicht (jemand hat den Entwurf geändert).
- Ein zweites „Erledigt" mit anderem Text oder Tag wird abgelehnt, statt den Text zu verschlucken.
- `autoPlan` plant jeden Termin einmal (`Asset.PlannedFor`): Wer den Auftrag storniert, bekommt ihn nicht am nächsten Tag wieder. Eine erledigte Wartung ist kein Plan für den nächsten Termin, auch wenn sie für den Tag der letzten oder einen
  früheren eingetragen wird.
- Ein anderer Tag der Inbetriebnahme verschiebt die nächste Wartung nur, wenn sie aus ihm berechnet war. Ein von Hand gewählter Tag bleibt.
- Ist ein Modul aus, reicht für seine Zeilen in der Rückrufliste `contacts.read`: Die Ware ist trotzdem draußen.
- Preise sieht jeder mit `service.read`: Wer Material bucht, muss sie kennen.
- Symbole `sliders` und `server`; `wrench` gehört der Fertigung. Das Feature heißt `service.orders`, nie die bloße Modul-Id.
- Techniker und Person sind Konten der Firma (`long`), wie in E-05, nicht `uuid`.

### Bekannte Grenzen

- Material mit Serien- oder Chargennummern: Der Auftrag fragt nicht nach ihnen. Das Lager bucht trotzdem, die Bewegung wartet als offen unter `/tracking/Open`, und dort nennt jemand die Nummer. Das bleibt so.
- Material ohne Stunden und ohne Termin gilt am Tag seiner Buchung als eingebaut; wer es nur zurücklegt, trägt den Tag beim Erledigen ein.
- Eine Anlage ohne Inbetriebnahme zählt ab dem Tag, an dem sie angelegt wurde. Wird die Inbetriebnahme nachgetragen, bleibt die nächste Wartung stehen; das Feld leeren rechnet neu.
- Die Frage nach einer zweiten Rechnung sieht nur, was die Auftragsnummer als Bezug trägt. Wer den Bezug ändert, wird nicht gefragt.
- Kein CSV, keine Anhänge, kein `GET changes` für Aufträge und Anlagen. Für ein Telefon ohne Netz (X-02) muss `GET changes` dazukommen.
- Gebucht wird am Standardlagerort.
- Der Reiter „Serviceaufträge" ist am Kontakt der achte und bei 1360 px abgeschnitten; das trifft jede Firma mit vielen Modulen und gehört in den Rahmen (K-13).

### Neue Nahtstellen

- `IRecordContacts` (Kern, `.RecordContacts<T>(Datensatzart)` im Manifest): für wen ein Datensatz ist, der kein Beleg ist. Die Rückrufliste einer Charge (E-02) nennt damit auch, wer Material mit einem
  Serviceauftrag bekam. Ein Fertigungsauftrag hat keine und bleibt draußen.
- `IInvoiceDefaults` (Contracts, vom Modul `invoicing`): womit eine neue Rechnung beginnt. Aufträge und Projekte (E-05) nehmen dieselbe Stelle wie der Rechnungseditor.
- `IStockReader.HoldersAsync(Datensatzart)`: welche Datensätze noch Ware halten. `DocumentQuery.Reference`: Belege mit genau diesem Bezug.

### Wünsche für CLAUDE.md

- Heißt eine Entität anders als ihre Datensatzart (`ServiceOrder` und `service.order`), braucht sie `[RecordType(…)]`. Sonst fehlt der Datensatz selbst im Verlauf, und nur seine Kinder stehen darin.
- `MATBIZ_UPDATE_CONTRACTS=1` schreibt `openapi-v1.json` und `events.json` in zwei Testklassen: `--filter "FullyQualifiedName~Contract|FullyQualifiedName~EventCatalog"`.

### Geprüft

Build ohne Warnung. `MatBiz.Domain.Tests` vollständig, die Tests des Moduls, Vertrag, Katalog, Türen, Architektur, Migration, Module, Start, Texte, Verlauf. Ablauf 85 in 1360 und 390 px.
Nach der Durchsicht (27.12.2026): `ServiceReviewTests` und `TrackingRecordTests` halten jede Korrektur fest; mit zurückgenommenen Korrekturen scheitern sie. Dazu die Tests der Serien und Chargen
und der Abrechnung von Projekten.
Die Vertragsdateien enthalten auch die Kasse (E-10), deren Stand sie noch nicht hatten; es sind nur Ergänzungen.
