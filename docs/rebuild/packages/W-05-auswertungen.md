---
id: W-05
title: Modul Auswertungen
phase: W
lane: server
repo: MatBiz
size: M
depends: [V-09, K-18]
status: fertig
---

# W-05 · Modul Auswertungen

## Ziel

Das Modul `reports` sammelt aus den Ereignissen der anderen Module Einzelwerte in einer eigenen Tabelle und rechnet daraus Kennzahlen
mit Vergleich zum Vorjahr, die besten Kunden und Artikel und frei zusammengestellte eigene Ansichten, jeweils als Diagramm, als
Tabelle und als CSV. Es liest nie das Schema eines anderen Moduls und bremst deshalb keines.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.2, 4.3, 5.5 und 6 (`mat-chart`); `docs/rebuild/research/01-matbiz-generation-2.md`,
  Abschnitt 6.
- Generation 2 (Branch `gen2`), Ordner `src/Modules/MatBiz.Modules.Reporting`:
  - `Data/ReportingDbContext.cs`: Entität `Fact` (`Kind`, `FactDate`, `CustomerId`, `CustomerName`, `Amount`, `Reference`, `EventId`),
    eindeutig über (`TenantId`, `EventId`), Index über (`TenantId`, `Kind`, `FactDate`).
  - `Services/ReportingService.cs`: `FactCollector` (jedes Ereignis einmal; Umsatz aus `invoicing.invoice.issued`, Zahlung aus
    `invoicing.payment.received`, Auftragseingang aus `sales.order.confirmed`), `YearAsync`, `YearReport.Growth` (kein Vorjahr, kein
    Wachstum), `CustomerFigures` mit Anteil, `RevenueTile`, `FactExport`.
  - `ReportingModule.cs` (Rechte `reporting.read`, `reporting.export`), `Api/ReportingApi.cs` (ein Endpunkt), Seite
    `Areas/reporting/Pages/Index.cshtml(.cs)` (baut das Diagramm noch selbst als SVG; das entfällt).
  - `tests/MatBiz.Tests/Integration/ReportingTests.cs`: `Revenue_payments_and_the_best_customers_of_a_year`.
- Pakete und ihr Code auf `next`: V-09 (`InvoiceEvent` mit `Taxes` und `Lines`, `IInvoiceReader`), V-06 (Ereignisse des Auftrags), V-10
  (`payments.payment.recorded`, `payments.payment.reversed`), K-07 (Handler, Katalog), K-18 (`ITile`, Seite „Heute", Wechsel
  des Zeitraums), K-12 (Listen). MatDesign, Paket U-01: `mat-chart` (Balken, Linie, Ring; Tabelle als Rückfall).
- Mockup `docs/rebuild/mockups/01-heute.html`: Kachel „Umsatz Dezember … +12,4 % zum Vormonat", Diagramm „Umsatz netto 2026 2025" mit
  dem Verweis „Auswertungen", Wechsel „Woche, Monat, Quartal, Jahr".

## Umfang

1. Projekt `src/Modules/MatBiz.Reports` mit `ReportsModule : IBizModule`: Id `reports`, `Tier.Core`, Bereich „Finanzen", kein `Requires`,
   `Uses` `invoicing`, `sales`, `payments`, `purchasing`. Bereich und API in `MatBiz.Web`, Texte in `Resources/Texts/reports.de.json`
   und `.en.json`.
2. Tabelle `reports.Fact` (unten) und `FactCollector` nach der Vorlage, erweitert: Eine Rechnung ergibt einen Einzelwert je Position
   (`Part` = Positionsnummer) mit Artikel, Menge, Netto und Steuerfall; eine Gutschrift dasselbe mit negativem Vorzeichen; ein
   bestätigter Auftrag den Auftragseingang je Position; eine Zahlung und ihr Storno den Zahlungseingang. Eindeutig über
   (`EventId`, `Part`): Ein zweimal zugestelltes Ereignis zählt einmal.
3. Behandelt werden `invoicing.invoice.issued`, `invoicing.creditNote.issued`, `sales.order.confirmed`, `sales.order.cancelled`,
   `payments.payment.recorded`, `payments.payment.reversed` (prüfen: Namen und Nutzlasten im Ereigniskatalog aus V-06 und V-10). Steht
   `purchasing.invoice.approved` (W-04) im Katalog, kommt der Einzelwert „Aufwand" dazu; sonst bleibt er weg.
4. `OnEnabledAsync` und die Aktion „Neu einlesen" (eigenes Recht) füllen die Tabelle nach: ausgestellte Rechnungen über
   `IInvoiceReader.IssuedAsync`, anderes über die Wiederholung der Ereignisse (prüfen: `IEventReplay` oder sein Nachfolger in K-07).
   Einlesen ist wiederholbar und verdoppelt nichts.
5. Reine Regeln `MatBiz.Domain/Reports/PeriodRules.cs`: Grenzen von Woche, Monat, Quartal und Jahr zu einem Tag, der Zeitraum davor,
   derselbe Zeitraum im Vorjahr (auch für einen angebrochenen Zeitraum: bis zum selben Tag), Veränderung in Prozent (ohne Basis keine).
6. `ReportService` (unten): Kennzahlen eines Zeitraums mit Vorzeitraum und Vorjahr (Umsatz netto, Auftragseingang, Zahlungseingang,
   Zahl der Rechnungen, Durchschnitt je Rechnung), Reihen je Tag, Woche oder Monat, die besten Kunden und Artikel mit Anteil am Umsatz.
7. Eigene Ansichten: eine gespeicherte Auswahl aus Kennzahl, Gruppierung (Monat, Quartal, Kunde, Artikel, Steuerfall), Zeitraum
   (fest oder gleitend, etwa „letzte 12 Monate"), Vergleich und Darstellung (Balken, Linie, Ring, nur Tabelle). Sie gehört einer Person
   oder ist für die Firma freigegeben. `RunAsync` rechnet sie über einer festen, geprüften Auswahl von Spalten; freie Formeln gibt es nicht.
8. Seite „Auswertungen": Wechsel des Zeitraums, vier Kennzahlen (`mat-stat`), Diagramm „Umsatz netto" mit Vorjahr, beste Kunden, beste
   Artikel, darunter die eigenen Ansichten. Diagramme mit `mat-chart` (U-01), wenn der Baustein in der MatUi-Version des Repos da
   ist; sonst `mat-meter` in der Tabelle. Jede Zahl führt zur Liste ihrer Einzelwerte, jeder Einzelwert zu seinem Beleg (`IRecordLinks`).
9. CSV: jede Ansicht und die Liste der Einzelwerte, mit den Spalten der Anzeige, Trennzeichen und Zahlenformat wie im Export des Kerns
   (K-21, siehe Hinweise).
10. Beiträge zu „Heute" (K-18): Kachel `reports.revenue` („Umsatz" des gewählten Zeitraums mit Veränderung) und das Diagramm
    `reports.revenueByMonth` (laufendes Jahr gegen Vorjahr). Beide folgen dem Wechsel des Zeitraums und fehlen, wenn das Modul aus ist.
11. Demodaten „Klangwerk": keine eigenen; die Einzelwerte entstehen aus den Belegen der Demodaten. Geprüft wird nur, dass danach beide
    Jahre Werte haben.

### Daten

| Tabelle (Schema `reports`) | Wichtige Spalten | Regel |
|---|---|---|
| `Fact` | `Kind` (`Revenue`, `OrderIntake`, `Payment`, `Expense`), `FactDate`, `ComparedFrom` (ab wann der Wert verglichen wird), `ContactAppId`, `ContactName`, `ItemAppId`, `ItemNumber`, `ItemName`, `Quantity`, `Amount`, `TaxCase`, `Stands` (die Rechnung gilt noch), `DocumentType`, `DocumentAppId`, `Reference`, `EventId`, `Part` | eindeutig (`CompanyId`, `EventId`, `Part`); Index (`CompanyId`, `Kind`, `FactDate`); nie geändert, kein Audit, kein Eintrag im Änderungsprotokoll |
| `ReadMark` | `Round`, `DoneDate` | eine Zeile je Firma: ob alles eingelesen ist (siehe Umsetzung) |
| `View` | `Name`, `OwnerAccountId`, `Shared`, `Position`, `Definition` (jsonb: Kennzahl, Gruppierung, Zeitraum, Vergleich, Filter, Darstellung) | Name eindeutig je Person und unter den freigegebenen |

### Dienste (Business)

- `ReportService`: `SummaryAsync(PeriodInput)` → `SummaryDto`, `SeriesAsync(measure, PeriodInput, grain)` → `SeriesDto`,
  `TopContactsAsync(PeriodInput, take)`, `TopItemsAsync(PeriodInput, take)`, `FactsAsync(ListRequest)`, `RebuildAsync()`.
- `ReportViewService`: `ListAsync()`, `GetAsync(id)`, `SaveAsync(ViewInput, revision)`, `DeleteAsync(id)`, `RunAsync(id)` und
  `RunAsync(ViewDefinition)` → `ReportResultDto` (Spalten, Zeilen, Summen, Reihen für das Diagramm), `CsvAsync(id)`.
- DTOs in `MatBiz.Contracts/Reports`: `PeriodInput`, `SummaryDto` (je Kennzahl Wert, Vorzeitraum, Vorjahr, Veränderung), `SeriesDto`,
  `RankingRowDto`, `FactDto`, `ViewDto`, `ViewInput`, `ViewDefinition`, `ReportResultDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/reports`, `/reports/Facts`, `/reports/Views/Edit`, `/reports/Views/Run` |
| API | unter `/api/apps/v1/reports`: `GET summary`, `GET series`, `GET top/contacts`, `GET top/items`, `GET facts`, `POST rebuild`, `GET/POST views`, `GET/PUT/DELETE views/{id}`, `GET views/{id}/result`, `GET views/{id}/csv` |
| Rechte | `reports.read`, `reports.export`, `reports.manage` (Ansichten freigeben, neu einlesen) |
| Ereignisse | veröffentlicht keine; behandelt die in Schritt 3 genannten |
| Einstellungen | `reports.fiscalYearStartMonth` (1), `reports.topCount` (10) |
| Erweiterungspunkte | Kachel und Diagramm für „Heute" (`ITile`); eigene Kennzahlen anderer Module sind nicht vorgesehen |

## Nicht im Umfang

- Der Baustein `mat-chart` selbst: U-01 (MatDesign). Die Seite „Heute" und ihr Wechsel des Zeitraums: K-18.
- Kennzahlen der Voranmeldung und Steuer je Kennzahl: S-01. Summen- und Saldenliste, GuV, offene Posten als Bericht: E-11 und V-10.
- Lagerwert, Umschlag und Bestandsberichte: W-01 liefert die Kachel „Lagerwert" selbst. Auswertung von Zeiten und Projekten: E-05.
- Auswertungen im Desktop-Client: kein Paket dieses Plans (der Client liest `summary` und `series`, wenn er sie braucht).
- Berichte per Mail nach Zeitplan, Export nach Excel, frei rechnende Formeln: nicht geplant; bei Bedarf `status: vorschlag`.

## Fertig, wenn

- [x] Übernommen aus Generation 2 und auf die neue API umgestellt: `Revenue_payments_and_the_best_customers_of_a_year` (Umsatz 5.000,
      Zahlungen 3.570, vier Rechnungen, bester Kunde mit 80 % Anteil; eine stornierte Rechnung zählt mit ihrer Gutschrift null).
- [x] Reine Tests `PeriodRulesTests`: Woche über den Jahreswechsel, Quartal, angebrochener Monat gegen denselben Stand im Vorjahr,
      Schaltjahr, Geschäftsjahr ab einem anderen Monat, Veränderung ohne Basis.
- [x] Test `An_event_delivered_twice_counts_once` und `Rebuilding_twice_changes_nothing`.
- [x] Test `An_invoice_with_two_items_feeds_the_item_ranking` und `A_credit_note_lowers_revenue_and_ranking`.
- [x] Test `A_view_groups_revenue_by_tax_case_and_its_csv_has_the_same_rows` und `A_private_view_is_invisible_to_others`.
- [x] Test `Facts_of_another_company_never_show` und `With_the_module_off_handlers_do_not_run_and_switching_on_catches_up`.
- [x] API-Tests: `summary`, `series`, `top/items`, `views`; ohne `reports.read` 403, ohne `reports.export` kein CSV; Modul aus ergibt
      404 `module_off` und die Kachel fehlt auf „Heute"; Vertragstest aktualisiert.
- [x] Ende zu Ende (Playwright, Rahmen aus F-06) mit den Demodaten: Seite zeigt Kennzahlen und Diagramm für beide Jahre, Wechsel auf
      „Quartal" ändert die Zahlen, eine eigene Ansicht „Umsatz nach Kunde" anlegen, ausführen, als CSV laden; bei 390 px bedienbar.
- [x] Das Diagramm hat eine Tabelle als Rückfall und besteht in hell und dunkel; in `app.css` steht keine Farbe.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Die Id des Moduls ist `reports` (ARCHITECTURE.md, Abschnitt 4.4), nicht mehr `reporting`; Rechte und Routen heißen entsprechend.
- Umsatz ist netto und folgt dem Rechnungsdatum, nicht dem Zahlungseingang. Die Voranmeldung (S-01) rechnet eigenständig über
  `IInvoiceReader`; beide Zahlen müssen für denselben Zeitraum übereinstimmen, ein Test in S-01 prüft das.
- Einzelwerte tragen Namen von Kontakt und Artikel als Momentaufnahme. Ein später umbenannter Kunde erscheint unter dem alten Namen;
  gruppiert wird deshalb über `ContactAppId` und angezeigt wird der jüngste Name.
- K-21 (Import und Export) ist mit M1 fertig: Das Modul meldet seine Listen als Exportquelle an und nutzt dessen CSV-Schreiber.
- Die Tabelle wächst mit jeder Position. Summen laufen in der Datenbank (`GROUP BY`), nicht im Speicher wie in der Vorlage.
- Solange U-01 nicht veröffentlicht ist, bleibt die Seite bei `mat-stat`, `mat-meter` und Tabellen; ein eigenes SVG in der Seite
  oder ein Diagramm-Skript von außen ist kein Ersatz.

## Umsetzung

### Anders als geplant

- **Schlüssel eines Einzelwerts:** nicht (`EventId`, `Part`), sondern der Beleg und sein Schritt: (`CompanyId`, `Kind`, `DocumentAppId`, `Step`, `Part`). Beim Einlesen über die Lese-Verträge
  gibt es keine Nummer der Zustellung; mit ihr im Schlüssel stünde derselbe Beleg zweimal da. `Step` 0 ist „gemacht", 1 „zurückgenommen" (stornierter Auftrag). Eine Spalte `EventId` gibt es nicht.
- **Gleicher Inhalt auf beiden Wegen:** Ereignis und Lese-Vertrag ergeben für denselben Beleg dieselben Werte. Schreiben heißt darum vergleichen: gleich bleibt stehen, anders wird ersetzt, nie wird ein
  Schritt gelöscht. Je Firma schreibt immer nur einer (`pg_advisory_xact_lock`). Doppelte, späte und vertauschte Zustellung und „Neu einlesen" im selben Moment verdoppeln und verlieren nichts.
- **Summe je Beleg:** Die Einzelwerte eines Belegs ergeben auf den Cent seinen Nettobetrag. Der Rabatt des Belegs steckt in den Positionen (`InvoiceEventLine.Net`, `DocumentMath.SpreadNet`); bliebe
  ein Rest, steht er als eigener Teil (`Part` 0) da. Geprüft mit 3.000 erzeugten Rechnungen und 3.000 Aufträgen.
- **Storno:** Eine stornierte Rechnung behält ihre Werte an ihrem Tag, der Gegenbeleg nimmt sie an seinem zurück. Ein stornierter Auftrag zählt mit Minus am Tag des Stornos. Ob eine Rechnung noch gilt,
  steht an ihren eigenen Einzelwerten (`Stands`): aus `invoicing.invoice.cancelled` und aus `Phase` des Lese-Vertrags, nie aus der Art eines Gegenbelegs. So ist es gleich, ob der Knopf, eine
  Gutschrift über alles oder die letzte von mehreren Teilgutschriften sie storniert hat, wann das war und in welcher Reihenfolge die Ereignisse kommen; einmal storniert, bleibt sie es. Das Storno ändert
  nur dieses Kennzeichen, die Zeilen bleiben an ihrem Platz: Nach ihm geht der jüngste Name, wenn zwei Belege denselben Tag haben.
- **Zahl, „n storniert" und Durchschnitt** gelten für die Rechnungen, die im Zeitraum ausgestellt wurden: ihre Zahl (auch die stornierten), wie viele davon seither storniert wurden, und der Nettobetrag
  der übrigen geteilt durch deren Zahl. Der Durchschnitt sagt, was berechnet wurde: Eine Teilgutschrift senkt den Umsatz an ihrem Tag, den Durchschnitt nicht.
- **Aufträge** liest der Sammler über `IDocuments` (das Ereignis sagt nur, welchen): Das Ereignis kennt weder den Rabatt je Position noch den Tag des Stornos.
- **Zahlungen:** nur, was Geld bewegt. Verrechnung, Skonto, Ausbuchung und Anfangsbestand bringen nichts.
- **Fremde Währung:** Es wird nie umgerechnet und nie zusammengezählt. Alle Kennzahlen, Ranglisten, Ansichten und Kacheln rechnen in der Währung der Firma; ein Satz nennt die Zahl der übrigen Belege und
  führt zu ihnen.
- **Rechte je Kennzahl** (`Measure`), zusätzlich zu `reports.read`: Umsatz, Rechnungen, Durchschnitt, Artikel und Steuerfälle `invoicing.read`; Auftragseingang `sales.orders.read`; Zahlungen
  `payments.read`; alles mit Kunden (Rangliste, Gruppierung, Filter, Spalte, Suche, CSV) `contacts.read`. Ist das Modul aus oder fehlt das Recht, gibt es die Kennzahl nicht, auch nicht über eine
  freigegebene Ansicht. Margen und Einkaufspreise zeigt das Modul nirgends.
- **Belege mit einem Datum nach heute** gehören in den Zeitraum ihres Datums, überall gleich: Kennzahl, Diagramm, Ansicht, CSV, API und Einzelwerte. Nur in der Veränderung fehlen sie, denn auch der
  frühere Zeitraum endet am selben Tag. Was einen solchen Beleg zurücknimmt (Storno, Gutschrift, auch über einen Teil), fehlt dort bis zum Tag dieses Belegs ebenso; sonst senkte das Minus von heute die
  Veränderung, während das Plus noch bevorsteht. Der Tag steht am Einzelwert (`Fact.ComparedFrom`): für eine Gutschrift aus `InvoiceEvent.CounterOfDate` (neu, optional, in Ereignis und Lese-Vertrag
  gleich, aus `DocumentOrigin.DocumentDate`), für einen Auftrag aus dem Auftrag. Dieselbe Regel gilt für den früheren Zeitraum, solange er nur bis zum selben Tag zählt (`ComparedDays`); ein ganzer
  Zeitraum wird verglichen, wie er ist. Ein Diagramm reicht bis zum letzten Punkt mit einem Wert (`ReportService.Drawn`), leere Punkte davor zeigen „–".
- **Vergleiche:** Ein laufender Zeitraum wird mit dem Vorzeitraum und dem Vorjahr bis zum selben Tag verglichen, die Seite, die Ansicht und die Kachel sagen es. Das Diagramm zeigt die Monate des Vorjahres ganz, der
  laufende ist heller. Ganze Monate gehen Monate zurück, ganze Wochen 52 Wochen (auch KW 53, auch Tag für Tag: Dienstag neben Dienstag), alles andere dieselben Tage des Vorjahres; für den 29. Februar
  gibt es im Vorjahr keinen Wert.
- **Ansichten:** „Zeitraum davor" gibt es nicht für Monate und Quartale, die Linie nur für sie, den Ring nur für alles andere und nur ohne Werte unter null. Mehr als 200 Zeilen: der Rest steht als
  „Übrige" da. Das CSV hat dieselben Zeilen, keine Summenzeile. Zurücknehmen kann eine Freigabe nur, wem die Ansicht gehört (`only_owner`). Ein Name ist einmalig unter den freigegebenen und unter den
  eigenen, für sich; so verrät er niemandem eine fremde private Ansicht. Wer einen Filter oder die Kennzahl einer Ansicht nicht lesen darf (Kunde, Artikel mit `items.read`), kann sie nicht speichern
  und liest im Formular, welches Recht fehlt; löschen geht.
- **Erstes Einlesen:** `ReadMark` (eine Zeile je Firma) wird geöffnet, bevor alles gelesen wird, und danach geschlossen. Solange sie offen ist, sagen Seiten, Kachel und API, dass ältere Belege noch
  eingelesen werden, und `ReadJob` (gleich nach dem Start, dann alle 15 Minuten) liest zu Ende. Wer alles einliest, hält dafür die ganze Zeit eine Sperre seiner Verbindung
  (`pg_try_advisory_lock` je Firma): So unterscheidet der Job ein laufendes Einlesen von einem abgebrochenen, und mit dem Prozess endet auch die Sperre. Läuft schon eines, tut der Job nichts, und „Neu
  einlesen" beginnt kein zweites, sondern sagt es (`read_running`). Wird das Modul in dieser Zeit aus- und wieder eingeschaltet, bleibt `ReadMark` offen, und der Job liest danach noch einmal. Einmal begonnen, hört das Einlesen nicht auf, weil der Browser weg ist. Offen bleibt der Augenblick zwischen
  „an" und `OnEnabledAsync`, wenn das Modul schon einmal an war und der Server genau dort stirbt: Das Modul erfährt nicht, wann es eingeschaltet wurde; „Neu einlesen" holt es nach.
- **Eine Ansicht, deren Kennzahl es nicht mehr gibt**, bleibt bei der Person in der Liste, sagt „Wähle eine neue Kennzahl." und führt zum Formular.
- **Diagramme** zeichnet `mat-chart` (MatUi 0.20.0), der gemeinsame Teil ist `Pages/Shared/_BizChart.cshtml` (Modell `BizChart`), auch für die Kacheln. Die Tabelle darunter ist der Rückfall.
- **Der Name eines Kunden** in Ranglisten, Ansichten, CSV und Filtern ist der, den er heute in den Kontakten hat (`IContactReader`). Nur wen es dort nicht mehr gibt, oder solange das Modul Kontakte aus
  ist, der heißt wie auf seiner jüngsten Rechnung oder seinem jüngsten Auftrag. Zahlung, Gutschrift und Storno tragen den Namen eines älteren Belegs und zählen nur, wenn es sonst nichts gibt. Die Liste
  der Einzelwerte zeigt den Namen, der auf dem Beleg steht.
- **Der Name eines Artikels** kommt von der jüngsten Rechnung oder dem jüngsten Auftrag, nicht aus dem Artikelstamm: Er soll sagen, was verkauft wurde. Der Wortlaut einer Eingangsrechnung (Aufwand) zählt nur für einen Artikel, der nie verkauft wurde. Eine Rechnung aus einem Auftrag oder Lieferschein
  übernimmt dessen Positionen und bringt darum den Namen mit, den der Artikel im Auftrag hatte, auch wenn er seither anders heißt. Übernommene Positionen hinter alle anderen zu stellen hilft nicht: Wo aus
  Angeboten Aufträge und aus Aufträgen Rechnungen werden, gewänne dann eine Jahre alte, von Hand geschriebene Rechnung gegen jede neuere.
- **Freier Zeitraum** auf `/reports` nur über die Adresse (`?period=custom&from=…&to=…`), ohne Formular; im Formular einer Ansicht gibt es „Von – bis".
- **„Aufwand"** (`expense`) kam mit W-04 dazu: jede freigegebene Eingangsrechnung netto, Gutschriften mit Minus, Recht `purchasing.invoices.read`.
- **„Heute" am Handy:** Der Betrag einer Kachel brach dort vor dem Euro-Zeichen um, bei allen Kacheln. Eine Regel in `app.css` (nur die Größe, keine Farbe) hält ihn in einer Zeile.
- **Summe einer Ansicht:** die letzte Zeile der Tabelle, kein `tfoot`; MatUi ordnet am Handy nur die Zeilen des Tabellenkörpers an.
- **Architekturtests:** `Repo.ProjectFolder` merkt sich, was es gefunden hat. Die Prüfung der Texte lief sonst für jeden Schlüssel durch ganz `src`, unter Last länger als fünf Minuten.
- **Demodaten:** Rechnungen, Aufträge und Zahlungen der Demo liegen alle im laufenden Jahr (V-09), das Vorjahr ist dort null. Der End-to-End-Ablauf schreibt sich eine Rechnung des Vorjahres.

### Für die nächsten Pakete

- **Eine neue Art von Einzelwert** (W-04, „Aufwand"): eine Klasse von `FactSource` (`Hears`, `OfAsync` aus dem Ereignis, `ReadAsync` aus dem Lese-Vertrag, beide mit demselben Inhalt), ein Eintrag in
  `FactCollector.Sources()`, die Ereignisse mit `.On<FactHandler>` in `ReportsModule`, eine Zeile in `Measure.All` mit dem Recht des Moduls und die Texte `reports.Measure.<name>`. `FactKind.Expense` gibt
  es schon. Das Recht muss das sein, mit dem der Einkauf Beträge zeigt.
- **S-01:** Umsatz ist die Summe von `IInvoiceReader.IssuedAsync` nach Rechnungsdatum, netto, nur in der Währung der Firma. `ReportService.SummaryAsync` mit `PeriodKind.Custom` gibt sie für jeden Zeitraum.
- **X-07:** `GET reports/summary`, `series`, `top/*` und `views/{id}/result` liefern fertige Zahlen, Namen und Texte (`ChartTile` wie auf „Heute"). `MatBizJson` kennt die DTOs noch nicht.
- **E-05:** `Measure` ist nicht zum Erweitern durch andere Module gedacht; Zeiten bringen ihre eigenen Auswertungen oder eine eigene Art von Einzelwert (siehe oben).
- **Perioden:** `MatBiz.Domain/Reports/PeriodRules` (Woche, Monat, Quartal, Geschäftsjahr, Vorjahr bis zum selben Tag, Veränderung ohne Basis) ist für jedes Modul da.
