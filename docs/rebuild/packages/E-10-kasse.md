---
id: E-10
title: Kasse
phase: E
lane: server
repo: MatBiz
size: L
depends: [W-01, V-10]
status: in-arbeit
---

# E-10 · Kasse

## Ziel

Ein Laden oder eine Theke verkauft direkt: Artikel antippen oder scannen, Zahlungsart wählen, Wechselgeld sehen, Bon drucken. Jeder Verkauf
ist ein festgeschriebener Beleg mit lückenloser Nummer, der Bestand sinkt, und am Abend steht ein Tagesabschluss mit gezähltem Bargeld.
Das Modul `pos` ist eine Erweiterung. Für den echten Betrieb in Deutschland fehlt danach noch die technische Sicherheitseinrichtung (X-05).

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3, 5.2 (Festschreiben, Nummer in derselben Transaktion), 5.3 (Steuer), 5.5, 6, 7.
- Die Pakete V-04 (`DocumentTypeDefinition`, `IDocuments`, `IDocumentTypeHandler` mit `context.Transaction` und `context.Publish`,
  `CreateCounterAsync`), V-10 (Werteliste `payments.method`), W-01 (`IStockBooking.BookAsync(source, key, lines)`), V-07 (PDF).
- Es gibt keine Vorlage in Generation 2. TapSale ist nur Vorbild für die Bedienung, nicht für den Code (Stand `origin/dev`):
  `TapSale/src/TapSale.Web/Pages/Sale/Index.cshtml`, `wwwroot/js/sale.js` (Raster, Warenkorb, Zahlung), `Pages/Sale/Shift.cshtml`
  (Schicht), `Models/Domain.cs` (`CashShift`, `Sale`, `SaleLine`), `Services/SaleCalculator.cs` mit `tests/TapSale.Tests/SaleCalculatorTests.cs`.
- `docs/rebuild/research/09-erp-markt-und-recht.md`, Abschnitt 2 „Interfaces“, Zeile POS.

## Umfang

**Sitzung 1: Modul, Daten, Verkauf und Bon über die API.** Danach lässt sich ohne Oberfläche verkaufen und stornieren.

1. Projekt `src/Modules/MatBiz.Pos` mit `PosModule : IBizModule`: Id `pos`, `Tier = Extension`, Bereich „Verkauf“,
   `Requires = [items, payments]`, `Uses = [stock, contacts]`. Es meldet die Belegart `pos.receipt` (Kassenbon) am Belegkern an
   (`AddDocumentType`): Nummernkreis `pos.receipt` (Muster `KB-{YYYY}-{NNNNNN}`), `NumberAt.Issued`, `MovesGoods`, Preise brutto, die
   Zustände `Draft`, `Issued` und `Cancelled`. Den Entwurf sieht niemand: Er lebt nur zwischen Anlegen und Ausstellen in Schritt 4.
2. Reine Regeln nach `MatBiz.Domain` als `PosMath`: Wechselgeld, Aufteilung auf mehrere Zahlungsarten (Summe der Zahlungen = Betrag des Bons,
   Wechselgeld nur aus Bargeld), erwarteter Kassenbestand einer Schicht. Summen und Steuer rechnet der Belegkern, nicht dieses Modul.
3. `Models/`, `Data/` (`internal`) und Migration für die Tabellen unten.
4. `Business/SaleService.CompleteAsync`: prüft die offene Schicht und die Zahlungen, legt den Bon mit `IDocuments.CreateAsync` an und
   stellt ihn sofort mit `TransitionAsync` aus (Nummer, Steuer je Satz, Hash). `PosReceiptHandler : IDocumentTypeHandler` schreibt in
   derselben Transaktion (`context.Transaction`) `Sale` und `SalePayment` und veröffentlicht `pos.sale.completed`: kein Bon ohne
   Verkauf, kein Verkauf ohne Bon. Der Aufruf verlangt einen `Idempotency-Key`; derselbe Schlüssel ergibt denselben Verkauf.
   `CancelAsync` erzeugt den Gegenbeleg (`CreateCounterAsync`, sofort ausgestellt) und einen zweiten `Sale` der Art `Cancellation`.
5. Bestand: Ist `stock` an, bucht `PosStockHandler` in diesem Modul auf `pos.sale.completed` die Positionen aus dem Lager der Kasse aus
   und auf `pos.sale.cancelled` zurück, über `IStockBooking` (W-01) mit der Id des Ereignisses als Schlüssel, also genau einmal.
6. Naht für X-05: `IReceiptSigner` in `MatBiz.Contracts` (`SignAsync(ReceiptToSign) → ReceiptSignature?`) mit einer leeren Umsetzung im
   Kern. `SaleService` ruft sie vor dem Ausstellen auf und speichert das Ergebnis in `Sale.SignatureData`.
7. API für Kassen, Schichten (nur öffnen) und Verkäufe; Tests der Sitzung.

**Sitzung 2: Verkaufsseite und Bon.** Danach kann ein Mensch im Browser kassieren.

8. Seite `/pos` aus MatUi-Mitteln (eine kleine Stylesheet-Datei im Bereich `pos` nur für die Anordnung des Rasters): Kasse wählen,
   Schicht öffnen, Schnelltasten nach Gruppen, Suchfeld (ein Handscanner tippt wie eine Tastatur), Warenkorb mit Menge und Rabatt je
   Position, Zahlung (bar mit gegebenem Betrag und Wechselgeld, Karte, Gutschein, gemischt), Abschluss.
9. Bon: PDF im Bonformat über den PDF-Dienst aus V-07 (eigene Vorlage, 80 mm breit) und eine Druckansicht; „Letzten Bon drucken“ und
   „Stornieren“ aus der Liste der Verkäufe einer Schicht (`/pos/Sales`).
10. Einstellungen und Verwaltung: `/pos/Registers` (Kassen mit Lager und Schnelltasten), Bontext, Laufkundschaft als Standardkontakt.
11. Hinweis „Übungsbetrieb“: Ist das Länderprofil der Firma DE und keine Signatur angemeldet, zeigt die Verkaufsseite dauerhaft einen
    Hinweis, und jeder Bon trägt die Zeile „Übungsbeleg – kein Kassenbeleg“.

**Sitzung 3: Tagesabschluss.** Danach ist ein Kassentag vollständig.

12. Einlagen und Entnahmen (`CashMovement`), Zwischenbericht, Abschluss mit gezähltem Bargeld: Summen je Zahlungsart und Steuersatz,
    erwarteter und gezählter Bestand, Differenz; lückenlose Nummer je Kasse (Nummernkreis `pos.closing`), danach unveränderlich.
13. Seiten `/pos/Shifts` und `/pos/Shifts/Details` (Bericht, Druck, CSV), Kachel „Kasse heute“, Ereignis `pos.shift.closed`; dazu
    Durchlauf von Ende zu Ende, Texte in `Resources/Texts/pos.de.json` und `pos.en.json`, Vertragsdateien.

### Daten

Schema `pos`, Standardspalten aus `BizDbContext`.

- `Register`: `Name`, `Code`, `WarehouseId` (uuid aus `stock`, optional), `IsActive`.
- `QuickKey`: `RegisterId` (null = alle Kassen), `ItemId` (uuid), `Label`, `Group`, `SortOrder`.
- `Shift`: `RegisterId`, `Status` (Open, Closed), `OpenedAt`, `OpenedById`, `OpeningCash`, `ClosedAt`, `ClosedById`, `ExpectedCash`,
  `CountedCash`, `Difference`, `ClosingNumber`, `ClosingData` (jsonb). Je Kasse höchstens eine offene Schicht (eindeutiger Teilindex).
- `Sale`: `ShiftId`, `RegisterId`, `Kind` (Sale, Cancellation), `DocumentId` (uuid des Bons im Belegkern), `OriginalSaleId`, `ContactId`
  (optional), `Total`, `Tendered`, `Change`, `StartedAt`, `FinishedAt`, `ClientKey` (eindeutig je Firma), `SignatureData` (jsonb, null).
- `SalePayment`: `SaleId`, `Kind` (Cash, Card, Voucher, Other), `Method`, `Amount`, `Reference`.
- `CashMovement`: `ShiftId`, `Kind` (Deposit, Withdrawal), `Amount`, `Reason`, `At`.

### Dienste (Business)

- `RegisterService`: `ListAsync()`, `SaveAsync(RegisterInput)`, `KeysAsync(registerId)`, `SaveKeysAsync(registerId, keys)`.
- `ShiftService`: `OpenAsync(registerId, openingCash)`, `CurrentAsync(registerId)`, `AddCashMovementAsync(shiftId, CashMovementInput)`,
  `ReportAsync(shiftId)`, `CloseAsync(shiftId, countedCash)`, `ListAsync(ShiftQuery)`.
- `SaleService`: `CompleteAsync(SaleInput, clientKey)`, `CancelAsync(saleId, reason)`, `ListAsync(SaleQuery)`, `FindAsync(id)`, `ReceiptPdfAsync(id)`.
- DTOs in `MatBiz.Contracts` (Namensraum `Pos`): `RegisterDto`, `QuickKeyDto`, `ShiftDto`, `ShiftReportDto`, `SaleDto`, `SaleInput`
  (Positionen mit `ItemId`, Menge, Preis, Rabatt; Zahlungen), `SalePaymentDto`, `CashMovementInput`, `ReceiptToSign`, `ReceiptSignature`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/pos`, `/pos/Sales`, `/pos/Shifts`, `/pos/Shifts/Details`, `/pos/Registers`, `/pos/Registers/Edit` |
| API | `GET/PUT /api/apps/v1/pos/registers[/{id}]`, `GET/PUT …/registers/{id}/keys`, `POST …/registers/{id}/shifts`, `GET …/shifts[/{id}]`, `POST …/shifts/{id}/cash-movements`, `GET …/shifts/{id}/report`, `POST …/shifts/{id}/close`, `POST …/sales`, `GET …/sales[/{id}]`, `POST …/sales/{id}/cancel`, `GET …/sales/{id}/receipt.pdf` |
| Rechte | `pos.sell`, `pos.cancel`, `pos.close` (Schicht abschließen, Einlagen und Entnahmen), `pos.read`, `pos.manage` |
| Ereignisse | `pos.sale.completed`, `pos.sale.cancelled`, `pos.shift.closed` (veröffentlicht) |
| Einstellungen | `receiptFooter`, `defaultContact` (Laufkundschaft), `askCustomer` (Kontakt am Bon anbieten) |
| Erweiterungspunkte | Belegart `pos.receipt`, `IReceiptSigner` (für X-05), `ITile` „Kasse heute“; Features `pos`, `pos.signed` |

## Nicht im Umfang

- Technische Sicherheitseinrichtung, DSFinV-K-Export und Meldung der Kasse: X-05. Registrierkassenpflicht in Österreich (RKSV): X-04.
- Kartenterminal ansteuern (ZVT oder ähnliches): Die Zahlungsart „Karte“ hält nur den Betrag fest; ein eigenes Paket als Vorschlag.
- Verkauf ohne Verbindung zum Server: gibt es nicht (ARCHITECTURE 7). TapSales Abgleich ohne Netz wird nicht übernommen.
- Kasse im Desktop-Client mit Bondrucker und Kassenlade: Drucken und Geräte gehören D-08; eine Kassenseite im Client ist ein Vorschlag.
- Offene Rechnungen an der Kasse bezahlen und Rechnung zum Bon: bleibt bei V-10 und V-09. Branche Gastronomie: B-04.

## Fertig, wenn

- [ ] `PosMathTests`: Wechselgeld, zu wenig gegeben wird abgelehnt, gemischte Zahlung muss den Betrag treffen, erwarteter Kassenbestand.
- [ ] `PosSaleTests.A_sale_issues_one_receipt_with_tax_per_rate`: Bon mit Nummer `KB-…`, zwei Steuersätze, jede Steuer einmal gerundet.
- [ ] `PosSaleTests.The_same_key_makes_one_sale` und `PosSaleTests.No_sale_without_an_open_shift`.
- [ ] `PosSaleTests.A_cancellation_is_a_counter_receipt`: Der erste Bon bleibt unverändert, der Gegenbeleg verweist auf ihn.
- [ ] `PosStockTests`: Mit `stock` an sinkt der Bestand genau einmal und steigt beim Storno; mit `stock` aus gelingt der Verkauf ohne Buchung.
- [ ] `PosShiftTests.Closing_counts_cash_and_numbers_reports_without_gaps`: Summen je Zahlungsart und Satz, Differenz, zwei Abschlüsse
      derselben Kasse haben aufeinanderfolgende Nummern; eine abgeschlossene Schicht nimmt nichts mehr an.
- [ ] `PosTrainingTests`: Im Länderprofil DE ohne Signatur trägt das Bon-PDF die Zeile „Übungsbeleg – kein Kassenbeleg“.
- [ ] `PosApiTests`: `403` ohne Recht, `404 module_off` bei ausgeschaltetem Modul; Vertragstest mit `tests/contracts` grün.
- [ ] Durchlauf von Ende zu Ende mit Playwright: Schicht öffnen, zwei Artikel, bar zahlen, Bon öffnen, stornieren, Einlage, Schicht
      abschließen; Verkaufsseite geprüft bei 390 px und in Tablet-Breite.
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Recht (Recherchebericht 09): KassenSichV mit TSE, DSFinV-K-Export und Belegausgabepflicht stehen dort als nicht nachgeprüftes Wissen.
  Belegt ist die Meldung der Kasse über ELSTER binnen eines Monats (§ 146a Abs. 4 AO, seit 2025, Bußgeld bis 25.000 EUR). Dieses Paket
  erfüllt nichts davon; es hält nur die Naht bereit.
- Entscheidung des Inhabers: ob eine Kasse mit TSE überhaupt gewollt ist. Der Plan rechnet damit, dass E-10 die Kasse baut und sie im
  Länderprofil DE bis X-05 nur im Übungsbetrieb läuft.
- Bleibt nach einem Absturz ein Entwurf der Art `pos.receipt` zurück, löscht ihn der Abschluss der Schicht (`DeleteDraftAsync`).
- Bestand: gebucht wird nur über den Schreib-Vertrag `IStockBooking` aus W-01 (`MatBiz.Contracts/Stock`); am Lager wird nichts
  geändert.
- Umsätze der Kasse sind keine Rechnungen: `IInvoiceReader` (V-09) kennt sie nicht. prüfen: Naht in S-01 und S-02 für weitere
  Umsatzquellen; fehlt sie, entsteht ein Vorschlagspaket, und bis dahin liefert der Tagesabschluss die Summen je Steuersatz als CSV.
- Steuersätze kommen über die Satzklasse des Artikels aus der Steuer-Engine (`restaurant-food`, `standard`: Daten, kein Code).
  `SalePayment.Kind` ist eine feste Liste (Wechselgeld, Kassenbestand); `Method` nennt dazu einen Wert der Werteliste `payments.method`.

## Umsetzung

Modul `src/Modules/MatBiz.Pos`, Regeln `MatBiz.Domain/Pos/PosMath`, Verträge `MatBiz.Contracts/Pos` (0.67.0, Domain 0.39.0, Rendering 0.12.0), Seiten `Areas/pos`, API `Api/pos` (Beschreibung in `docs/API.md`).

### Ein Verkauf, ein Bon

- `SaleService.CompleteAsync` schreibt Bon, `Sale`, `SalePayment` und Ereignis in **einer** Transaktion (`IDocuments.TogetherAsync`, das Modul tritt der Verbindung bei). Bricht etwas ab, ist auch die Nummer
  nicht verbraucht, und es bleibt kein Entwurf liegen; das Aufräumen beim Abschluss entfällt deshalb.
- Der Schlüssel des Verkaufs (`Idempotency-Key`, auf der Seite der Schlüssel des Warenkorbs) ist je Firma eindeutig und trägt den Fingerabdruck des Warenkorbs. Derselbe Schlüssel mit demselben Korb antwortet mit
  dem Verkauf, der schon da ist, mit einem anderen mit `key_reused`.
- Die Zeile der offenen Schicht ist gesperrt, solange ein Verkauf geschrieben wird: Verkauf, Einlage und Abschluss derselben Kasse kommen nacheinander. Zwei Kassen teilen nur den Nummernkreis.
- `total` ist der Betrag, den der Kunde gesehen hat. Hat sich ein Preis geändert, wird nichts verkauft (`total_changed`). Die Seite schickt genau den Betrag, der im Dialog steht: Nennt der Server beim
  Abschließen einen anderen, zeigt sie ihn und wartet auf einen neuen Druck.
- Ohne klare Antwort bleibt der Verkauf offen: Solange ändert nichts den Warenkorb, und die Frage „Noch einmal senden“ schließt nur mit der Antwort, auch nach dem Neuladen und für die nächste Person. Ein klares Nein
  ist nur `422` (und `403` beim ersten Versuch). Ein Warenkorb ohne offenen Verkauf gehört der Person, die ihn anlegte.
  Der offene Verkauf liegt je Kasse auch im `localStorage`: Ist sein Tab zu (oder 35 Sekunden stumm), fragt die nächste Seite dieser Kasse, sendet aber nichts von selbst. Ein Verkauf wartet 30 Sekunden auf die
  Antwort, Preis und Suche 10. Nach dem zweiten erfolglosen „Noch einmal senden“ (und bei einem übernommenen Verkauf sofort) lässt er sich nach einer Rückfrage verwerfen.
- `key_reused` heißt auf der Seite: Dieser Korb ist schon verkauft (kopierter Tab). Sie nimmt einen neuen Schlüssel, sendet aber erst nach einem neuen Druck.
- Einen Kassenbon legt nur die Kasse an (`PosReceiptHandler`): Der Belegkern lehnt Anlegen, Ausstellen und Stornieren außerhalb eines Verkaufs ab.
- `Sale.AppId` ist die Id des Belegs; eine eigene Spalte `DocumentId` gibt es nicht. Verkauf, Zahlung, Bewegung und abgeschlossene Schicht lassen sich auch im Code nicht ändern (`PosDbContext`), nur der Stand der
  Lagerbuchung.

### Entscheidungen

- **Zahlungen** stehen in `pos.SalePayment`, nicht in `payments`: Dort würde Geld ohne offenen Posten zum Guthaben des Kunden. Das Feld `Method` entfiel, `Kind` genügt.
- **Rückgeld** nur aus Bargeld. In Franken rundet der Belegkern den Bon auf 5 Rappen, Bargeld geht nur in diesen Schritten (es zählt die Währung, nicht das Land); auch wer mit Karte zahlt, zahlt den gerundeten Betrag.
- **Steuer** immer der Fall des Inlands, Preise brutto, Sprache der Firma. Kleinunternehmer: der Bon weist keine Steuer aus und nennt den Grund.
- **Gebrauchtware** (`used`) lehnt die Kasse ab („geht nur mit Rechnung“): Differenzbesteuerung und Verkäuferdaten kennt der Bon nicht.
- **Seriennummern und Chargen** (`tracking`) fragt die Kasse beim Hinzufügen ab; ohne sie lässt sich nicht bezahlen, eine Nummer, die nicht da ist, lehnt die Ausstellung ab. Zwei Kassen können dasselbe Stück nicht
  verkaufen: Der Artikel ist während des Verkaufs gesperrt, und wartet noch eine Buchung, wird sie zuerst nachgeholt (`busy`, wenn das nicht geht).
- **Bestand** bucht `PosStock` nach der Transaktion über `IStockBooking` (Quelle: der Verkauf, Schlüssel `goods`). Der Verkauf merkt sich, dass seine Ware wartet; nachgeholt wird beim nächsten Verkauf, beim Öffnen und
  Schließen, beim Einschalten und alle 5 Minuten. Ein eigener Ereignis-Handler, wie im Plan, hätte die Zusage „genau einmal“ nicht verbessert. Der Lagerort steht am Verkauf, damit ein Storno dorthin zurückgeht.
  Ist er inzwischen abgeschaltet, kommt die Ware an den Lagerort der Kasse, die storniert, sonst an den Standardort. Dasselbe gilt für Ware, die beim Abschalten noch auf ihre Buchung wartete.
- **Storno** nur ganz, mit Grund, in der Schicht, die an derselben Kasse gerade offen ist; das Geld geht zurück, wie es kam, und nur, wenn so viel Bargeld da ist. Zweimal gerufen gibt es einen Gegenbon. Wartet die Ware
  des Verkaufs noch, wird sie zuerst gebucht (`busy` bei Seriennummern und Chargen, wenn das nicht geht).
- **Abschluss**: Die Seite sagt beim Zählen nicht, was da sein sollte. `entries` schützt vor einem Verkauf, der während des Zählens dazukam. Die Nummer zählt die Kasse selbst (`Register.LastClosing`, in der
  Transaktion des Abschlusses) statt eines Nummernkreises, weil sie je Kasse läuft. Der Bericht liegt fertig in der Schicht. In der CSV nennt jede Zeile Kasse, Kürzel, Abschluss,
  Beginn und Ende (Zeitzone der Firma), der Dateiname Kasse, Tag und Nummer.
- **TSE (X-05)**: `IReceiptSigner` wird vor dem Ausstellen gefragt, die Antwort steht in `Sale.SignatureData`, ihre Zeilen auf dem Bon. Ohne Gerät ist in DE jeder Bon Übung; ein Storno dazu bleibt es auch, wenn später eines da ist.
- **Bon**: 80 mm breit und so lang wie sein Text (`PrintDocument.Receipt`). Er wird beim Ausstellen gezeichnet und abgelegt. „Druckansicht“ ist das PDF im Browser.
- Neu im Kern: `DocumentTypeDefinition.NeedsContact` (Vorgabe `true`); nur der Kassenbon kommt ohne Kontakt aus.
- Tasten einer Kasse speichert der Dienst als Ganzes, auch die für alle Kassen. Beim Einschalten entsteht „Kasse 1“. Kassen werden abgeschaltet, nie gelöscht.
- Über die API braucht jedes `GET` das Recht `pos.read`, auch Kassen, Tasten und eine einzelne Schicht (Umsatz, Differenz). Die Seite `/pos` geht weiter mit `pos.sell` allein.
- Verkaufen geht mit `pos.sell` allein, auch über die API. Der Belegkern verlangt dabei das Leserecht der Belegart; `PosScope.WithReceipts` gibt es ihm nur für diese Aufrufe, am Kern ändert sich nichts. Den Bon eines
  eigenen Verkaufs öffnet auch, wer nur verkauft (`/pos?handler=Receipt`); fremde Bons, Listen und die Seite eines Verkaufs brauchen `pos.read`.
- Der Lagerort heißt `LocationId` (nicht `WarehouseId`), die Wege und DTOs tragen `Pos` vor dem Namen, weil kurze Namen in den Verträgen nur einmal vorkommen dürfen.

### Grenzen

- **Nicht für den echten Betrieb in Deutschland**, bis X-05 fertig ist. Österreich (RKSV) hat keinen Hinweis; das gehört zu X-04.
- Die Umsatzsteuer (S-01, S-02) kennt die Bons nicht. Bis zu einem eigenen Paket liefert der Abschluss die Summen je Satz als CSV.
- Unterschreibt ein Gerät und bricht der Verkauf danach ab, gibt es eine Signatur ohne Bon; X-05 muss solche Vorgänge als abgebrochen melden.
- Zwischen Verkauf und Lagerbuchung liegt ein Augenblick: Ein Lieferschein kann in ihm dieselbe Seriennummer nehmen. Die Buchung wartet dann im Modul `tracking` als offen.
- Lehnt der Server einen Verkauf über die API ab, bleibt diese Antwort unter dem Schlüssel stehen; der nächste Versuch braucht einen neuen. Die Seite `/pos` ist davon nicht betroffen.

### Für spätere Pakete

- X-05: `IReceiptSigner` umsetzen; `PosShiftDto`, `PosShiftReportDto` und `Sale.SignatureData` sind die Quelle für DSFinV-K. `SaleService.IsPracticeAsync` und das Merkmal `pos.signed` schalten den Hinweis ab.
- Vorschlag: eine Naht „weitere Umsatzquellen“ in S-01/S-02, die `pos.receipt` je Satz und Monat liest. E-11 kann `pos.shift.closed` buchen.
- Vorschläge: Kartenterminal, Rechnung zum Bon, Teilrückgabe, Gutscheine mit Guthaben (heute hält „Gutschein“ nur Betrag und Nummer fest).
