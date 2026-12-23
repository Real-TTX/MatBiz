---
id: W-02
title: Lieferscheine und Teillieferung
phase: W
lane: server
repo: MatBiz
size: M
depends: [W-01]
status: fertig
---

# W-02 · Lieferscheine und Teillieferung

## Ziel

Ein Auftrag wird in einer oder mehreren Lieferungen ausgeliefert. Der Lieferschein ist eine Belegart auf dem Belegkern; beim Ausstellen
wird er festgeschrieben, das Lager bucht die Ware ab und die Reservierung sinkt. Damit ist die Kette Auftrag → Lieferschein → Rechnung
vollständig, auch in Teilen.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 4.3 (Ereignisse, Erweiterungspunkte), 5.2 (Belegkern, Belegkette, Festschreiben).
- Pakete V-04 (Belegkern: Belegart anmelden, Zustände, Kette, „Nachfolger erzeugen"), V-05 (Beleg-Editor), V-06 (Auftrag, seine
  Zustände und Ereignisse), V-07 (PDF), V-09 (Rechnung aus Auftrag), W-01 (`StockService.BookAsync`, Reservierungen).
- Branch `gen2`: `src/Modules/MatBiz.Modules.Stock/Services/StockBooker.cs`, Fall `sales.order.completed` (Freigeben und Abbuchen,
  einmal je Ereignis); `src/Modules/MatBiz.Modules.Sales/Services/SalesService.cs` (Übergänge des Auftrags). Einen Lieferschein gab es
  in Generation 2 nicht; hier wird nichts portiert außer der Buchungsregel.
- Mockup `docs/rebuild/mockups/05-lager.html`: Zeile „Lieferschein LS-2026-0204 … −2 Abgang" im Journal.

## Umfang

1. **Belegart `sales.delivery`** im Modul `sales` (Projekt `src/Modules/MatBiz.Sales`) beim Belegkern anmelden: Zustände `Draft` →
   `Issued` → `Cancelled`; Nummernkreis `sales.delivery` mit Muster `LS-{YYYY}-{NNNN}` (K-08). Die Nummer kommt nach der Einstellung
   `sales.delivery.numberAt` beim Ausstellen, lückenlos (`Issued`, Vorgabe), oder schon beim Anlegen (`Created`). Der Lieferschein trägt Positionen mit
   Menge und Einheit, Lieferanschrift, Lieferdatum, Versandart und Paketnummer; Preise sind auf dem Beleg nicht sichtbar.
2. **Aus dem Auftrag erzeugen:** `DeliveryService.CreateFromOrderAsync(orderId, lines?)` schlägt je Position die noch offene Menge vor
   (bestellt minus geliefert). Geliefert zählt, was auf ausgestellten, nicht stornierten Lieferscheinen steht; die Summe liest der Dienst
   aus der Belegkette des Kerns (`IDocuments.OpenQuantitiesAsync(orderAppId, "sales.delivery")`, V-04). Mehr als offen wird abgelehnt
   (`code: quantity_exceeds_open`), außer die Einstellung `sales.delivery.allowOver` ist an.
3. **Ausstellen** (`IssueAsync`): Der Belegkern vergibt die Nummer und schreibt fest; in derselben Transaktion erscheint
   `sales.delivery.issued` (Nutzlast `DeliveryIssuedEvent` in `MatBiz.Contracts`: `DeliveryId`, `Number`, `OrderId`, `OrderNumber`,
   `ContactName`, `DeliveryDate`, Positionen mit `OrderLineId`, `ItemId`, `Quantity`, `Unit`). Der Auftrag wechselt auf
   „teilweise geliefert" oder „geliefert"; diese Zustände und Übergänge des Auftrags ergänzt dieses Paket (V-06 hat sie nicht).
4. **Stornieren** (`CancelAsync(id, reason)`): Ein ausgestellter Lieferschein wird nie geändert. Storno setzt den Zustand, veröffentlicht
   `sales.delivery.cancelled` und macht die Mengen im Auftrag wieder offen. Entwürfe lassen sich löschen. Das gilt für den Lieferschein
   selbst: Eine ausgestellte Korrektur dazu (Gegenbeleg) ist endgültig, der Kern bietet dort kein Storno an und lehnt es ab (V-04), denn ihre
   Mengen können schon neu geliefert sein. Einen Irrtum berichtigt ein neuer Lieferschein.
5. **Lager reagiert** (im Projekt `src/Modules/MatBiz.Stock`, neuer `DeliveryHandler`): `sales.delivery.issued` bucht je Lagerartikel
   einen Abgang (`Kind = Issue`, `ReferenceType = "sales.delivery"`, `EventId` des Umschlags, `allowNegative: true`) und senkt die
   Reservierung der Auftragsposition um die gelieferte Menge. `sales.delivery.cancelled` bucht die Menge als Zugang zurück und reserviert
   sie wieder, solange der Auftrag offen ist. Beides einmal je Ereignis.
6. **Einstellung `stock.issueOn`:** den Wert `delivery` ergänzen und zur Vorgabe machen. Bei `delivery` gibt der Abschluss eines
   Auftrags (`sales.order.completed`) nur noch den Rest der Reservierung frei und bucht nichts ab; bei `order` bleibt es beim Verhalten
   aus W-01, und Lieferscheine buchen nicht.
7. **Rechnung aus Lieferschein:** Aktion „In Rechnung stellen" am Lieferschein (`IRecordActions`, Beitrag des Moduls `invoicing`, weil
   `sales` das Modul `invoicing` nicht kennt): erzeugt über „Nachfolger erzeugen" des Belegkerns einen Rechnungsentwurf mit den gelieferten
   Mengen und den Preisen des Auftrags. Mehrere Lieferscheine **desselben Auftrags** lassen sich in einen Entwurf übernehmen. Eine Menge
   wird nie zweimal berechnet: Der Entwurf aus dem Auftrag (V-09) zieht ab, was schon über Lieferscheine berechnet ist, und umgekehrt.
8. **Seiten** in `src/MatBiz.Web/Areas/sales/Pages/Deliveries`: Liste (Filter Entwurf, ausgestellt, storniert, nicht berechnet), eigene
   Seite je Lieferschein mit Belegkette, Bearbeiten im Beleg-Editor (V-05) ohne Preisspalten, PDF. Am Auftrag ein Reiter „Lieferungen"
   mit bestellt, geliefert, offen je Position und dem Knopf „Lieferschein anlegen".
9. **PDF:** Vorlage „Lieferschein" über den PDF-Dienst aus V-07 (Anschriftfeld nach DIN 5008, Positionen ohne Preise, Feld
   „Ware erhalten: Datum, Unterschrift"). Texte der Vorlage deutsch und englisch.
10. **API** und Texte (`Resources/Texts/sales.de.json`, `sales.en.json`, nur neue Schlüssel).

### Daten

Der Lieferschein liegt im Belegkern; dieses Paket legt keine eigene Belegtabelle an. Zusatzfelder des Lieferscheins (`DeliveryDate`,
`ShippingMethod`, `TrackingNumber`, `Packages`, `Weight`) stehen in der Feldliste der Belegart (`Fields` an der Anmeldung, V-04) und
liegen als jsonb am Beleg. Im Schema `stock` kommt nichts hinzu; die Reservierung aus W-01
trägt bereits `OrderLineId`.

### Dienste (Business)

- `DeliveryService` (Modul `sales`): `ListAsync(DeliveryQuery)`, `GetAsync(id)`, `CreateFromOrderAsync(orderId, lines?)`,
  `UpdateAsync(id, DeliveryInput, revision)`, `DeleteDraftAsync(id)`, `IssueAsync(id)`, `CancelAsync(id, reason)`,
  `OpenQuantitiesAsync(orderId)` (bestellt, geliefert, offen je Position), `PdfAsync(id)`.
- DTOs in `MatBiz.Contracts/Sales`: `DeliveryDto`, `DeliveryLineDto`, `DeliveryInput`, `OpenQuantityDto`, `DeliveryIssuedEvent`,
  `DeliveryCancelledEvent`.
- `DeliveryHandler` (Modul `stock`, internal): behandelt die beiden Ereignisse über `StockService`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/sales/Deliveries`, `/sales/Deliveries/Details`, `/sales/Deliveries/Edit`; Reiter „Lieferungen" am Auftrag |
| API | unter `/api/apps/v1/sales`: `GET deliveries`, `GET deliveries/{id}`, `POST orders/{id}/deliveries`, `PUT deliveries/{id}`, `DELETE deliveries/{id}`, `POST deliveries/{id}/actions/{action}` (`issue`, `cancel`, dieses nie an einer Korrektur; erlaubte Aktionen in `DocumentDto.Actions`), `GET deliveries/{id}/pdf`, `GET orders/{id}/open-quantities` |
| Rechte | `sales.deliveries.read`, `sales.deliveries.write`, `sales.deliveries.issue` |
| Ereignisse | veröffentlicht `sales.delivery.issued`, `sales.delivery.cancelled`; das Lager behandelt beide |
| Einstellungen | `sales.delivery.allowOver` (aus), `sales.delivery.showPrices` (aus), `sales.delivery.numberAt` (`Issued`); `stock.issueOn` bekommt den Wert `delivery` |
| Erweiterungspunkte | Aktion „In Rechnung stellen" (`IRecordActions`, aus `invoicing`), Reiter „Lieferungen" am Auftrag (`IRecordTabs`) |

## Nicht im Umfang

- Abschlags- und Schlussrechnung: E-07. Sammelrechnung über mehrere Aufträge oder Kunden: nicht geplant; bei Bedarf Datei mit
  `status: vorschlag`.
- Seriennummern und Chargen auf dem Lieferschein: E-02. Versandetiketten und Versanddienstleister: E-03.
- Rücksendungen mit Gutschrift: Gutschriften gehören zu V-09; hier gibt es nur das Storno des Lieferscheins.
- Lieferscheine im Desktop-Client: D-06 und D-07. Versand des PDF per Mail: V-11 (der Lieferschein meldet sich dort nur als Belegart an).

## Fertig, wenn

- [x] Test `An_order_is_delivered_in_two_parts`: Auftrag über 10 Stück, Lieferschein über 4 und über 6; offen sinkt auf 6 und 0, der
      Auftrag ist erst „teilweise geliefert", dann „geliefert".
- [x] Test `Issuing_a_delivery_books_stock_out_once`: Bestand und Reservierung sinken um die gelieferte Menge; dasselbe Ereignis ein
      zweites Mal zugestellt ändert nichts.
- [x] Test `More_than_open_is_refused` (`quantity_exceeds_open`) und `An_issued_delivery_cannot_be_changed`.
- [x] Test `Cancelling_a_delivery_brings_the_goods_back_and_reopens_the_order`.
- [x] Test `Delivered_quantities_are_invoiced_once`: Rechnungsentwurf aus Lieferschein, danach Entwurf aus dem Auftrag enthält nur den Rest.
- [x] Test `With_issueOn_order_a_delivery_books_nothing` (die Einstellung entscheidet, wer abbucht; nie beide).
- [x] Lieferscheinnummern sind lückenlos (Test des Nummernkreises `sales.delivery` mit zwei gleichzeitigen Ausstellungen).
- [x] Das PDF enthält Nummer, Lieferanschrift und Positionen ohne Preise (Textprüfung wie in den PDF-Tests von V-07).
- [x] Ende zu Ende: Auftrag bestätigen, Teillieferung ausstellen, im Lagerjournal steht „Lieferschein LS-…", Rest liefern, Rechnung
      aus beiden Lieferscheinen; die Belegkette zeigt Auftrag, zwei Lieferscheine, eine Rechnung.
- [x] Ist `stock` aus, lassen sich Lieferscheine weiter ausstellen; es wird nichts gebucht und nichts fehlt in der Oberfläche.
- [x] Vertragstest für die neuen Endpunkte; Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Der Lieferschein gehört zum Modul `sales`, nicht zu `stock`: Ein Betrieb ohne Lagerführung (Handwerk, Dienstleistung) braucht ihn
  auch. Das Lager reagiert über das Ereignis (ARCHITECTURE 4.3); zwischen Ausstellen und Buchung liegt die Zustellung der Outbox.
- Der Handler im Lager kennt nur die Nutzlast aus `MatBiz.Contracts`, kein Typ aus `MatBiz.Sales` (Architekturtest „Modul referenziert
  Modul nicht").
- Abbuchen darf unter null gehen (wie in Generation 2 beim abgeschlossenen Auftrag): Die Ware ist tatsächlich gegangen, das Lager zeigt
  den Fehlbestand. Eine Sperre „nur liefern, was da ist" ist eine Warnung im Editor über `IStockReader`, kein Verbot.
- Wechselt eine Firma `stock.issueOn` im laufenden Betrieb, gilt der neue Wert für Belege ab diesem Zeitpunkt; nichts wird nachgebucht.

## Umsetzung

### Anders als geplant

- **Was offen ist, zählt der Kern in beide Richtungen.** Eine Position zählt gegen alle Belege, aus denen sie entstand; der kleinste Rest gilt. Darum braucht die
  Rechnung aus dem Lieferschein kein eigenes Zählwerk. `Invoice.Predecessors` ist jetzt Auftrag und Lieferschein.
- **Regel „nie zweimal berechnet":** Eine Menge auf einer Rechnung, auch auf einem Entwurf, zählt an der Position des Lieferscheins und an der des Auftrags; offen ist
  der kleinere Rest. Der Kern sperrt vorher die ganze Kette mit dem Auftrag, zwei Entwürfe im selben Moment laufen nacheinander. Nach einer ausgestellten
  Gutschrift, einer stornierten Rechnung oder einem gelöschten Entwurf ist die Menge genau einmal wieder frei.
- **Lieferschein stornieren** geht nicht, solange etwas davon berechnet ist (`has_successors`, `IDocuments.IsTakenAsync`). Nach einer Gutschrift über alles davon geht es
  wieder, auch wenn die Rechnung für andere Lieferscheine weiter gilt. Ein Entwurf hält nicht auf: Er lässt sich danach nicht mehr ausstellen
  (`source_cancelled`) und zählt am Auftrag nicht mehr mit.
- **Mehr geliefert als bestellt** (`sales.delivery.allowOver`): Berechnet wird höchstens die Menge des Auftrags. Ein Abzug bleibt ein Abzug, auch wenn nichts mehr offen ist.
- **Rabatt als Betrag:** Der Entwurf eines Lieferscheins rechnet seinen Anteil bei jeder Änderung neu, denn niemand sieht ihn dort. Mehrere Lieferscheine eines solchen
  Auftrags gehen nicht in einen Entwurf (`sources_differ`, Regel aus V-04), nur einzeln.
- **Rechnung aus mehreren Lieferscheinen:** Zeitraum, Verweise und Nummern auf dem Papier kommen nur von denen, die mit einer Position darauf stehen. Fällt einer im Entwurf
  weg, räumt das Ausstellen auf; ein von Hand gesetztes Leistungsdatum bleibt. Texte des Auftrags kommen einmal, eine Überschrift direkt über einer Position wieder.
- **E-Rechnung:** Als Auftrag (BT-14) steht die Nummer des Auftrags hinter den Lieferscheinen; bei mehreren Aufträgen bleibt das Feld leer.
- **Anschriftfeld aller Belege:** Zuerst steht der Kontakt, darunter ein abweichender Name der Anschrift („Café Elbblick", „Anlieferung Hof"). Die E-Rechnung nennt den Kontakt als
  Käufer und den anderen Namen beim Ansprechpartner, der Schweizer Zahlteil nennt den Kontakt. Mehr als sieben Zeilen werden kleiner gedruckt.
- **`GET orders/{id}/open-quantities`** antwortet mit `DocumentOpenQuantity` des Kerns; ohne `target` sind es die Lieferscheine. `OpenQuantityDto` (mit Name, Einheit, Entwurf)
  nimmt nur der Reiter am Auftrag.
- **Lieferdatum** ist das Leistungsdatum des Kerns (`SupplyDate`), kein eigenes Feld. Die Rechnung aus Lieferscheinen bekommt es als Leistungsdatum oder Zeitraum.
- **Preise** liegen am gespeicherten Lieferschein (die Rechnung braucht sie), verlassen den Kern aber nie: nicht in DTO, Liste, Summe, Kette, Verlauf, Ereignis. Auf dem
  Papier stehen sie nur mit `sales.delivery.showPrices` und nur für jemanden mit `sales.orders.read`.
- **Auftrag am Lieferschein:** Nummer und Id sieht nur, wer Aufträge lesen darf, auch über die Suche. Auf dem Papier für den Kunden steht die Nummer immer.
- **Käufer** ist der des Auftrags und lässt sich am Lieferschein nicht ändern, die Lieferanschrift schon. Im Anschriftfeld des Papiers steht die Lieferanschrift.
- **Gegenbeleg:** Für Lieferscheine gibt es keinen (`counter_not_supported`), nur das Storno mit Grund.
- **Zustände des Auftrags:** `partlyDelivered` und `delivered` folgen den ausgestellten Lieferscheinen, niemand setzt sie. Aus einem abgeschlossenen Auftrag entsteht kein
  neuer (`order_completed`); wird sein Lieferschein storniert, ist der Auftrag wieder offen.
- **Lager:** Es zählt die Einstellung in dem Moment, in dem das Ereignis ankommt. Nach einem Wechsel mitten im Auftrag bucht das Lager nur, was laut Journal noch fehlt. Kommt
  das Storno vor dem Ausstellen an, bucht keines von beiden. Das Storno bucht genau zurück, was das Journal nennt, an denselben Lagerort (ist der inzwischen
  aus, an den Standard). Ein stornierter Auftrag bekommt zurück, was er selbst abgebucht hat; ein abgeschlossener bucht nur, was noch fehlt. Mehr
  Geliefertes holt er nie zurück, eine Rücknahme (negative Menge), die kein Lieferschein gebucht hat, bucht er ein.
- **Rechnung ohne gelieferte Positionen:** Stehen nur noch eigene Positionen darauf (Pauschale), bleiben Lieferschein und Leistungsdatum. Eine Position mit Menge 0 zählt nicht.
- **Auftrag stornieren** geht wieder, wenn seine Lieferscheine storniert sind, auch wenn deren Rechnung wegen einer eigenen Position (Versand) stehen bleibt. Was diese Rechnung
  nach der Gutschrift vom Rabatt behält, bekommt der nächste Lieferschein nicht noch einmal.
- **Bezug im Lagerjournal:** Er nennt jetzt die Art des Belegs, „Lieferschein LS-…" und auch „Auftrag AU-…".

### Für die nächsten Pakete

- **Neue Belegart ohne Preise oder nur aus einem anderen Beleg** (W-03 Wareneingang, E-08): `ShowPrices = false`, `OnlyFromSource = true`, `MovesGoods` an der
  `DocumentTypeDefinition`; dazu `NumberAtSetting`, `AllowOverSetting`, `PaperPricesSetting` mit `PaperPricesPermission`. Der Kopf ist `_DocumentGoodsHead`, ein Hinweis unter
  einer Position kommt aus `DocumentEditPage.LineNotesAsync`.
- **Liste „noch nicht …":** `DocumentQuery.OpenFor` nennt die Zielart; an der Seite ist es der Filter `open=<Belegart>`.
- **Felder, die nicht in den Verlauf gehören, je Datensatz:** `IAuditSelective` neben `[NoAudit]`.
- **V-11 (Versand):** Das PDF kommt über `IDocumentOutput` und hat Preise nur, wenn der, der sendet, Aufträge lesen darf. Soll der Kunde sie immer bekommen, muss V-11 das
  Papier als System holen.
- **E-02 (Serien, Chargen):** Der Lieferschein bucht in `OrderStock.IssueAsync` (`ReferenceType = "sales.delivery"`), nicht über `IStockBooking`: Buchung und Reservierung gehören in
  eine Transaktion. `DeliveryIssuedEvent.Lines` nennt je Position die des Auftrags (`OrderLineId`), noch nicht die des Lieferscheins.
- **E-03 (Versand):** Versandart, Paketnummer, Pakete und Gewicht sind Felder der Belegart (`fields.shippingMethod`, `trackingNumber`, `packages`, `weight`).
- **Druck:** `PrintDocument.LinesTitle` und `ShowItemNumbers` (Rendering 0.7.0) setzt ein `IPrintCustomizer`; der Lieferschein druckt „Artikel" und die Artikelnummer.
- **Leere Liste mit eigenem Satz:** `DocumentListPage.EmptyKey`.
- **E-07 (Abschlag, Schlussrechnung):** Die Schlussrechnung zählt über dieselbe Kette.
- **D-06, D-07:** Eigene Wege mit `DeliveryDto` (`docs/API.md`, Abschnitt `sales`); `GET changes` nennt Lieferscheine als `kernel.document`, ohne Preise.
- **Demodaten:** ein Auftrag für „Nordlicht Audio GmbH", zur Hälfte geliefert mit LS-…-0204 wie im Mockup.
