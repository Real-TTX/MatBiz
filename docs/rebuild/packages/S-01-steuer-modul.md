---
id: S-01
title: Modul Steuer: Sätze, Voranmeldung, Meldungen
phase: S
lane: server
repo: MatBiz
size: M
depends: [V-09, W-04]
status: fertig
---

# S-01 · Modul Steuer: Sätze, Voranmeldung, Meldungen

## Ziel

Das Modul `tax` macht aus den Steuerfällen der Belege die Zahlen für das Finanzamt: die Umsatzsteuer-Voranmeldung je Monat oder
Quartal nach Kennzahlen, jede Zahl bis zum Beleg aufklappbar, dazu die Zusammenfassende Meldung, die Übersicht für OSS und die
Überwachung der Grenzen für Kleinunternehmer. Sätze und Steuerfälle der Firma werden hier gepflegt. Gesendet wird nichts.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.3, 5.2 und 5.3; `docs/rebuild/README.md`, Entscheidung 6;
  `docs/rebuild/research/09-erp-markt-und-recht.md`, Abschnitt 2 (Kennzeichen [V] an einer Quelle geprüft, [K] nur Wissen des Berichts).
- Mockup `docs/rebuild/mockups/06-steuer.html`: Kopf mit Zeitraum, „Monat/Quartal", „DATEV-Export", „Voranmeldung prüfen"; Tabelle
  der Kennzahlen in Gruppen mit Belegzahl, Bemessungsgrundlage und Steuer; Zeile „Zahllast"; Hinweis zu § 25a; Karten „Steuerfälle",
  „E-Rechnung", „Prüfung". Mockup `01-heute.html`: Eintrag „Umsatzsteuer-Voranmeldung November fällig am … · Zahllast …".
- Pakete und ihr Code auf `next`: V-03 (`TaxProfile`, `TaxCase.ReportFields(percent)`, `RecapitulativeStatement`, `TaxLine` mit
  `SelfAssessedTax`, `TaxProfile.With`, `SmallBusinessLimits`, `VatId`), V-04 (`ITaxProfileSource`, `IDocuments`, `DocumentTotalsDto`
  mit `TaxLines`, `IDocumentValidator`), V-09 (`IInvoiceReader`), W-04 (`IPurchaseInvoiceReader`, `IPayablesReader`), K-06
  (`IEditionStep`, Abschnitt `tax` der Branchen), V-10
  (`IReceivablesReader`: Skonto je Steuerfall und Satz), E-01 (`IMarginReader.TotalsAsync`), K-17 (Quelle für „Zu erledigen").
- In Generation 2 und in MatBill gibt es keine Vorlage: dort standen drei Sätze fest im Code, eine Voranmeldung gab es nicht.

## Umfang

1. Projekt `src/Modules/MatBiz.Tax` mit `TaxModule : IBizModule`: Id `tax`, `Tier.Core`, Bereich „Finanzen", `Requires` `invoicing`,
   `Uses` `purchasing`, `payments`, `used`; Texte in `Resources/Texts/tax.de.json`, `.en.json`. S-02 und S-03 bauen auf diesem Projekt auf.
2. Sätze und Steuerfälle der Firma: Tabellen `tax.Rate` und `tax.CaseSetting`; `CompanyTaxProfileSource : ITaxProfileSource` legt sie
   über das Länderprofil (`TaxProfile.With`). Ein Satz hat Land, Klasse, Prozent und Gültigkeit; Zeiträume einer Klasse überschneiden
   sich nicht. Ein Steuerfall lässt sich für neue Belege abschalten, sein Hinweistext und seine Kennzahlen lassen sich überschreiben;
   Schlüssel und Kategorie sind fest, gelöscht wird nichts. Seiten „Steuersätze" und „Steuerfälle" („Verwalten" im Mockup).
2a. `TaxEditionStep : IEditionStep` für den Abschnitt `tax` einer Branche (K-06): Die Einstellungen `items.priceMode` und
   `items.defaultRateClass` aus dem Abschnitt setzt K-06 als Einstellungen; dieser Schritt übernimmt den Rest (Steuerfälle an oder aus,
   `tax.vat.period`), nur wo die Firma nichts gewählt hat.
3. Vordruck als Daten: `MatBiz.Domain/Tax/Reporting/VatReturnForm` mit Jahr, Gruppen, Kennzahlen, Bezeichnungen (de, en) und
   Reihenfolge; die Fassung für Deutschland nennt genau die Kennzahlen, die die Steuerfälle aus V-03 melden (siehe Hinweise).
4. Reine Regel `VatReturnMath.Compute(form, entries)`: Jeder Eintrag ist eine Steuerzeile eines Belegs mit Richtung, Steuerfall,
   Satz, Netto, Steuer und selbst geschuldeter Steuer. Über `ReportFields(percent)` landet Netto in der Kennzahl der
   Bemessungsgrundlage, die Steuer in der Steuer- oder Vorsteuerkennzahl; ein Fall mit `SelfAssessed` füllt beide Seiten. Ergebnis:
   je Kennzahl Belege, Bemessungsgrundlage und Steuer, die Summen „Umsatzsteuer" und „Vorsteuer" und die Zahllast.
5. `VatReturnService.ComputeAsync(period)` sammelt die Einträge: festgeschriebene Rechnungen und Gutschriften über `IInvoiceReader`
   (V-09) und freigegebene Eingangsrechnungen und Gutschriften der Lieferanten über `IPurchaseInvoiceReader.ApprovedAsync` (W-04, mit
   Steuerzeilen), Gegenbelege mit ihrem Vorzeichen.
   Zum Zeitraum gehört ein Ausgangsbeleg nach Leistungsdatum (sonst Belegdatum), ein Eingangsbeleg nach Eingangsdatum. Dazu Skonto
   (`IReceivablesReader`, `IPayablesReader`) im Zeitraum der Zahlung und die Marge nach § 25a (`IMarginReader`). Fehlt ein Modul,
   fehlt sein Anteil, und die Seite sagt das.
6. Aufklappen: `DocumentsAsync(period, field)` nennt die Belege einer Kennzahl mit Betrag und Steuerfall; jeder führt zum Beleg.
7. Prüfen und abschließen: „Voranmeldung prüfen" läuft die Prüfungen (Nummernkreise des Zeitraums lückenlos, kein Beleg ohne
   Steuerfall, keine Entwürfe mit Datum im Zeitraum, USt-IdNr. bei innergemeinschaftlichen Fällen plausibel). `FinalizeAsync` legt
   den Stand als `tax.Return` mit seinen Einträgen ab; danach bleibt er stehen. Kommt später ein Beleg in den Zeitraum, zeigt die Seite
   die Abweichung und bietet „Berichtigte Voranmeldung" an. `MarkSubmittedAsync` vermerkt die Abgabe von Hand. Zum Übertragen
   gibt es die Kennzahlen als CSV und als Blatt (prüfen: PDF über `ILetterOutput` aus V-10, sonst die Druckansicht der Seite).
8. Zusammenfassende Meldung: je Zeitraum und USt-IdNr. des Kunden die Summe der Bemessungsgrundlagen aus Fällen mit
   `RecapitulativeStatement`, getrennt nach Lieferung und Leistung, mit Prüfung der Schreibweise (`VatId.IsPlausible`) und CSV.
9. OSS-Übersicht: je Quartal, Zielland und Satz Bemessungsgrundlage und Steuer aus dem Fall `oss`; dazu die Summe der Fernverkäufe
   des laufenden und des vorigen Jahres gegen die Schwelle aus der Einstellung.
10. Kleinunternehmer: Ist die Firma Kleinunternehmer (K-02), zeigt die Seite den Nettoumsatz des Vorjahres und des laufenden Jahres
    gegen `SmallBusinessLimits`; ab 80 Prozent und beim Überschreiten entsteht ein Eintrag in „Zu erledigen". Ein `IDocumentValidator`
    meldet am Entwurf, der die Grenze des laufenden Jahres überschreitet, den Hinweis `tax_small_business_limit` (nicht sperrend).
11. Seite „Steuer" wie im Mockup, mit Tabelle (Filter „Alle, Mit Werten, Umsätze, Vorsteuer", Reihenfolge des Vordrucks), Karte
    „Steuerfälle" (Belege je Fall mit Kategorie), Karte „E-Rechnung" (Anteil der Ausgangsrechnungen mit `EInvoiceFormat`; Zeile
    „Eingang" nur, wenn `purchasing` die Zahlen liefert) und Karte „Prüfung". Die Knöpfe „DATEV-Export" und „Festschreiben"
    gehören S-02 und S-03 und erscheinen, wenn deren Teil da ist. Eintrag „Voranmeldung fällig" für „Zu erledigen" (K-17).

### Daten

| Tabelle (Schema `tax`) | Wichtige Spalten | Regel |
|---|---|---|
| `Rate` | `Country`, `RateClass`, `Percent`, `ValidFrom`, `ValidTo` | keine Überschneidung je (`Country`, `RateClass`) |
| `CaseSetting` | `CaseKey`, `Active`, `NoteDe`, `NoteEn`, `Reporting` (jsonb) | eine Zeile je Fall; fehlt sie, gilt das Länderprofil |
| `Return` | `Year`, `Period` (`M01` bis `M12`, `Q1` bis `Q4`), `Sequence` (0 = erste, danach Berichtigungen), `State` (`Final`, `Submitted`), `FormYear`, `NoInputTax`, `Figures` (jsonb), `Payable`, `FinalizedAt`, `FinalizedBy`, `SubmittedDate`, `Reference` | eindeutig (`Year`, `Period`, `Sequence`); nie geändert außer `State`, `SubmittedDate`, `Reference` |
| `ReturnEntry` | `ReturnId`, `DocumentAppId`, `DocumentNumber`, `Source`, `CaseKey`, `Percent`, `Field`, `Base`, `Tax` | angelegt mit dem Abschluss, nie geändert |

### Dienste (Business)

- `TaxSettingsService`: `RatesAsync()`, `SaveRateAsync(RateInput, revision)`, `DeleteRateAsync(id)`, `CasesAsync()`,
  `SaveCaseAsync(caseKey, CaseSettingInput, revision)`. `TaxReportService`: `RecapitulativeAsync(TaxPeriod)`, `OssAsync(year, quarter)`,
  `SmallBusinessAsync()`, `CaseCountsAsync(TaxPeriod)`, `EInvoiceShareAsync(TaxPeriod)`.
- `VatReturnService`: `ListAsync(year)`, `ComputeAsync(TaxPeriod)` → `VatReturnDto`, `DocumentsAsync(TaxPeriod, field, PageQuery)`,
  `CheckAsync(TaxPeriod)` → `TaxCheckDto`, `FinalizeAsync(TaxPeriod)`, `MarkSubmittedAsync(returnId, date, reference)`, `CsvAsync(…)`.
- DTOs in `MatBiz.Contracts/Tax`: `TaxPeriod`, `VatReturnDto` (`Groups`, `Fields`, `OutputTax`, `InputTax`, `Payable`, `State`,
  `Difference`), `VatFieldDto`, `VatEntryDto`, `TaxCheckDto`, `RecapitulativeRowDto`, `OssRowDto`, `SmallBusinessDto`, `RateDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/tax`, `/tax/Fields` (Belege einer Kennzahl), `/tax/Recapitulative`, `/tax/Oss`, `/tax/Rates`, `/tax/Cases` |
| API | unter `/api/apps/v1/tax`: `GET/POST rates`, `PUT/DELETE rates/{id}`, `GET cases`, `PUT cases/{key}`, `GET vat-returns?year=`, `GET vat-returns/{period}`, `GET vat-returns/{period}/fields/{field}/documents`, `POST vat-returns/{period}/check`, `POST vat-returns/{period}/finalize`, `POST vat-returns/{id}/submitted`, `GET vat-returns/{period}/csv`, `GET recapitulative/{period}`, `GET oss/{period}`, `GET small-business` (`{period}` als `2026-11` oder `2026-Q4`) |
| Rechte | `tax.read`, `tax.returns` (prüfen, abschließen, Abgabe vermerken), `tax.manage` (Sätze, Fälle), `tax.export` |
| Ereignisse | veröffentlicht `tax.return.finalized`; behandelt keine (gerechnet wird beim Lesen) |
| Einstellungen | `tax.vat.period` (`Month`), `tax.vat.extension` (aus), `tax.vat.dueDay` (10), `tax.oss.enabled` (aus), `tax.oss.threshold` (10000) |
| Erweiterungspunkte | `CompanyTaxProfileSource`, `TaxEditionStep`; Platz für Aktionen im Kopf der Seite (S-02, S-03) |

## Nicht im Umfang

- Steuerfälle, Sätze des Länderprofils und Rechnen der Steuer: V-03. Speichern des Steuerfalls am Beleg: V-04.
- Senden an das Finanzamt (ELSTER, ERiC): X-03. DATEV-Export und Konten: S-02. Festschreiben des Zeitraums: S-03.
- Rechnen der Marge nach § 25a: E-01. Vorsteuer erfassen: W-04. Buchen der Zahllast: E-11. Österreich und Schweiz: X-04.
- Prüfung einer USt-IdNr. gegen VIES, Jahreserklärung, Istversteuerung nach Zahlungseingang: nicht geplant (bei Bedarf Vorschlag).

## Fertig, wenn

- [x] Reiner Test `VatReturnMathTests.The_return_of_the_mockup_adds_up`: 38.463,00 zu 19 % und 640,00 zu 7 %, Erwerb 4.200,00 zu
      19 %, Vorsteuer 4.134,37 ergeben Umsatzsteuer 8.150,77, Vorsteuer 4.932,37, Zahllast 3.218,40.
- [x] Reine Tests `A_self_assessed_case_fills_tax_and_input_tax`, `A_credit_note_lowers_base_and_tax`,
      `A_case_without_report_fields_appears_nowhere`, `Every_field_of_the_tax_cases_exists_in_the_form`.
- [x] Test `A_document_belongs_to_the_period_of_its_supply_date` und `Cash_discount_corrects_the_period_of_the_payment`.
- [x] Test `The_documents_of_a_field_add_up_to_its_figure` (Summe der aufgeklappten Belege gleich der Kennzahl, für jede Kennzahl).
- [x] Test `A_final_return_keeps_its_figures_and_a_late_document_shows_as_difference`.
- [x] Test `The_recapitulative_statement_groups_by_vat_id` und `The_oss_overview_groups_by_country_and_rate`.
- [x] Test `A_company_rate_overrides_the_profile_and_overlapping_periods_are_refused`; `A_switched_off_case_is_not_offered`;
      `The_tax_section_of_an_edition_is_applied_only_where_the_company_chose_nothing`.
- [x] Test `The_small_business_limits_warn_at_eighty_percent_and_when_exceeded` (Grenzen aus `SmallBusinessLimits`).
- [x] API-Tests für `vat-returns`, `recapitulative`, `oss`; ohne `tax.read` 403; Modul aus ergibt 404 `module_off`; Vertragstest
      aktualisiert. Die Umsätze eines Zeitraums stimmen mit `reports` überein, wenn W-05 fertig ist (eigener Test, sonst übersprungen).
- [x] Ende zu Ende (Playwright, Demodaten): Seite „Steuer" für den Vormonat, Kennzahl aufklappen, Beleg öffnen, prüfen, abschließen,
      CSV laden; bei 390 px bedienbar. Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Kennzahlen: research/09 nennt keine einzige. Sie kommen aus den Steuerfällen (V-03, dort als „prüfen" markiert) und aus dem Mockup
  (81, 86, 41, 43, 60, 89, 66, 61, 83). Vordruck und Zuordnung stehen als Daten mit der Markierung „zu prüfen"; ein Steuerberater
  prüft sie im Paket S-04 gegen den amtlichen Vordruck des Jahres, vor M3. Der Agent erfindet keine weiteren Kennzahlen. Dasselbe gilt für Rundung der Bemessungsgrundlagen, Abgabefrist und Dauerfristverlängerung: Sie sind
  Einstellungen mit Vorgabe, keine geprüften Regeln.
- Geprüft in research/09: Kleinunternehmer seit 2025 mit 25.000 € netto im Vorjahr und fester Grenze von 100.000 € im laufenden Jahr;
  der Umsatz, der die Grenze überschreitet, ist schon steuerpflichtig. Nur Wissen des Berichts: Schwelle von 10.000 € für
  Fernverkäufe (OSS), Zusammenfassende Meldung bei innergemeinschaftlichen Lieferungen, Abgabe über ERiC.
- Der Satz „Ab 01.01.2028 Pflicht für alle Ausgangsrechnungen an Unternehmen" in der Karte „E-Rechnung" ist in research/09 geprüft;
  ab 01.01.2027 gilt die Pflicht schon bei mehr als 800.000 € Gesamtumsatz im Jahr 2026.
- Entscheidung des Inhabers (README, Entscheidung 6): keine Buchhaltung im Kern. Die Voranmeldung entsteht deshalb aus Belegen und
  Steuerfällen, nicht aus Konten; was nie ein Beleg war (Privatentnahmen, Anlagenkäufe ohne Eingangsrechnung), fehlt und steht als
  Hinweis auf der Seite.
- Freigegebene Eingangsrechnungen liest das Modul nur über `IPurchaseInvoiceReader` aus W-04, nie über Tabellen von `purchasing`.
  K-17 ist mit M1 fertig; die Einträge in „Zu erledigen" gehören fest zum Paket.

## Umsetzung

### Wie es rechnet

- **Eine Quelle für jede Zahl:** `VatReturnMath` (Domain) macht aus Einträgen Buchungen „Eintrag → Kennzahl" (`VatPosting`). Kennzahl, Summen, Zahllast, Liste der Belege, CSV, Blatt und
  Ablage lesen dieselben Buchungen. Gerundet wird hier nichts; jeder Eintrag hat die Cent seines Belegs. Einzige Ausnahme: die selbst geschuldete Steuer auf ein Skonto (`VatReturnMath.Discount`).
- **Was in einen Zeitraum gehört**, entscheidet nur `TaxDay` (Domain): Verkauf nach dem letzten Leistungstag (sonst Belegdatum), Einkauf nach Eingangsdatum; eine Gutschrift (`Correction`) nach
  ihrem eigenen Tag, ein Storno (`Cancellation`) nach dem Tag des Belegs, den es zurücknimmt. Die Leser filtern danach in SQL (`InvoiceDateKind.TaxDay`, `PurchaseInvoiceDate.TaxDay`) und liefern den
  Tag im Feld `TaxDay`; ein Test hält beides zusammen. Skonto zählt am Tag der Zahlung. Voranmeldung, Meldungen und Grenzen lesen dieselben Einträge.
- **Lesen:** Ein Zeitraum wird je Aufruf einmal gelesen; die Zahl der Abfragen hängt nicht von der Zahl der Belege ab (Test).
- **Kleinunternehmer:** kein Vorsteuerabzug, aber die selbst geschuldete Steuer. Steuerfreie Umsätze stehen neben der Grenze, nicht in ihr. Der Hinweis am Entwurf liest nur Summen
  (`TaxReader.SalesAsync`), ein Test vergleicht sie mit der Seite.
- **Kleinunternehmer und abgelegte Voranmeldungen:** `Return.NoInputTax` sagt, ob ohne Vorsteuer gerechnet wurde. Damit wird der Zeitraum danach immer neu gerechnet (Seite, Belege einer Kennzahl,
  Prüfung, Abschluss); der Schalter von heute gilt nur für Zeiträume ohne Voranmeldung. **Bekannte Grenze:** Wer mit falschem Schalter abgeschlossen hat, kann das nicht mehr über den Schalter berichtigen.
- **Fällige Voranmeldungen** (`ReturnPeriods.DueAsync`, eine reine Regel; alle Fälle stehen als Tabelle in `ReturnPeriodsTests`):
  - Fällig ist jede abgelegte, die nicht abgegeben ist, und jeder abgelaufene Zeitraum ohne Voranmeldung ab der ältesten abgelegten. Ohne abgelegte beginnt es mit dem Zeitraum vor dem Einschalten des
    Moduls, frühestens mit dem ersten Beleg.
  - Das laufende Jahr hat die Länge aus der Einstellung, ein vergangenes die seiner jüngsten Voranmeldung. Wer im Januar umstellt, schuldet das 4. Quartal also weiter als Quartal (oder die Monate als Monate).
  - Hat ein Monat eines Quartals seine Voranmeldung, sind die übrigen Monate einzeln fällig, auch im laufenden Quartal.
  - Ein Kleinunternehmer schuldet nur Zeiträume mit selbst geschuldeter Steuer aus einer Eingangsrechnung, die noch gilt, oder mit Steuer in den Umsätzen (ohne OSS).
  - `/tax` öffnet den ältesten fälligen Zeitraum.
  - **Bekannte Grenzen:** Die Einstellung gilt ab sofort, auch für das laufende Jahr: Wer schon im Dezember umstellt, sieht bis Neujahr die neuen Zeiträume. Ohne eine Voranmeldung im alten Jahr gilt
    auch dort die Einstellung. Wer kein Kleinunternehmer mehr ist, wird nach allen Zeiträumen seit der ältesten Voranmeldung gefragt, weil der Schalter kein Datum hat.
- **Lücken in Nummern** liest `NumberGaps` mit dem Muster des Nummernkreises. Was nicht dazu passt, wird nach seiner Form beurteilt; Ziffern, die Jahr oder Monat des Belegdatums sind, zählen dabei nie
  als Zähler. Zwei Beispiele bleiben falsch, bis der Zähler am Beleg steht (unten).
- **Ausbuchungen** mit Steuer nennt der Zeitraum, in dem sie gebucht sind; die Prüfung hält dort an. Wird eine später zurückgenommen, steht das dort als eigener Hinweis und hält nichts an.
- **Wechsel des Landes:** Eine abgelegte Voranmeldung bleibt, wie sie ist, ohne Abweichung: Kennzahlen zweier Länder lassen sich nicht vergleichen.
- **Nummer und Partner** eines Belegs sieht, wer ihn lesen darf oder Voranmeldungen erstellt; die Zahlen sieht jeder mit `tax.read`.
- **Abschluss:** hinter einer Sperre wird frisch gelesen, dann werden `Return` und `ReturnEntry` angelegt; dazu ein eindeutiger Schlüssel. Zwei gleichzeitig ergeben eine Voranmeldung. `TaxDbContext`
  lehnt jede Änderung abgelegter Zahlen ab. `Stamp` verhindert, dass man andere Zahlen abschließt, als man gesehen hat. Eine berichtigte entsteht nur, wenn sich eine Zahl geändert hat.
- **Belegzahl im Kopf:** die Belege, aus denen die Zahlen bestehen, bei einer abgeschlossenen also die abgelegten.
- **Vordruck:** `VatReturnForm` für Deutschland, Fassung 2026; spätere Jahre nehmen die neueste. Er enthält genau die Kennzahlen der Steuerfälle aus V-03 und die 83. `ToCheck` nennt, was zu prüfen ist.
- **Österreich, Schweiz und jedes Land ohne Vordruck:** dieselben Summen je Steuerfall und Satz, ohne Kennzahlen, mit einem Satz als Hinweis. Prüfen, CSV und Blatt gehen, Abschließen nicht (`no_form`).
- **Was fehlt, wird genannt** und nie still weggelassen: Belege nach § 25a, Belege in fremder Währung (nie umgerechnet), Ausbuchungen mit Steuer, Belege ohne Kennzahl, ein ausgeschaltetes Modul, alles,
  was nie ein Beleg war. Die ersten vier hält auch die Prüfung an; abschließen kann man dann nur mit einer Bestätigung.

### Abweichungen

- `TaxPeriod` liegt in der Domain, nicht in den Verträgen: Die Regeln brauchen ihn.
- Die Texte stehen weiter in `src/MatBiz.Domain/Resources/Texts/tax.*.json` (V-03 hat die Datei angelegt, ein Schlüssel gehört in eine Datei). Der Katalog liest sie als Quelle mit; der
  Architekturtest nennt die Ausnahme.
- Kein Feld „Kennzahl suchen": Der Vordruck hat 18 Zeilen, die vier Filter genügen. „Reihenfolge des Formulars" ist kein Knopf, weil es keine andere gibt.
- Die Voranmeldung gibt es zusätzlich als PDF über `ILetterOutput`, ohne Änderung am Drucken. Es ist für die eigenen Unterlagen, nicht der Vordruck.
- Karte „E-Rechnung", „Eingang": die Zahl der freigegebenen Eingangsrechnungen. „Gelesen" und „zu prüfen" kennt der Einkauf nicht.
- Der Tag der Pflicht zur E-Rechnung (01.01.2028) steht am Vordruck, damit kein Code nach dem Land fragt. Die frühere Pflicht ab 01.01.2027 über 800.000 € Umsatz sagt die Seite nicht.
- `tax.vat.dueDay` wird nicht auf den nächsten Werktag geschoben.
- Ein eigener Hinweistext gilt für neue Belege; ausgestellte behalten ihren (`CaseNote` wird nur ergänzt). Ein abgeschalteter Fall verschwindet nur aus der Auswahl.
- Seit S-01 hat jeder Abschnitt einer Branche seinen Schritt; der Test der Vorschauseite prüft das jetzt andersherum.

### Wartet auf die Steuerberatung (S-04)

1. **Gutschrift und Storno:** Eine Gutschrift mindert die Steuer im Zeitraum ihres eigenen Datums (§ 17 UStG), die eines Lieferanten am Tag ihres Eingangs. Ein Storno nimmt eine falsche Rechnung zurück und
   zählt im Zeitraum dieser Rechnung; ist er abgeschlossen, führt es zu einer berichtigten Voranmeldung. Eine Stelle: `TaxDay`. Zu bestätigen, auch für die Zusammenfassende Meldung und OSS.
2. Alle Kennzahlen und ihre Zuordnung, auch die für den Erwerb und § 13b.
3. Volle Euro: Die Bemessungsgrundlagen behalten hier ihre Cent.
4. Vorsteuer nach Eingangsdatum; innergemeinschaftlicher Erwerb und § 13b haben eigene Regeln für den Zeitpunkt.
5. Anzahlungen und Abschlagsrechnungen zählen nach Leistungsdatum, nicht nach Geldeingang. Istversteuerung gibt es nicht.
6. Ausbuchungen (uneinbringliche Forderungen) mindern nichts, sie werden nur genannt.
7. Kleinunternehmer: gerechnet nach Leistungsdatum; das Gesetz zählt vereinnahmtes Geld. Welche steuerfreien Umsätze zählen (§ 19 Abs. 2 UStG), sagt der Beleg nicht: Sie stehen als eigener Betrag da.
   Der Schalter an der Firma hat kein Datum: Nach einem Wechsel rechnet auch ein alter, nicht abgeschlossener Zeitraum mit ihm; ein abgeschlossener behält seinen Stand.
8. Schwelle der Fernverkäufe: Auch Leistungen an Verbraucher im EU-Ausland zählen mit. Die Summe kann zu hoch sein, nie zu niedrig.
9. Abgabefrist, Dauerfristverlängerung und Meldezeitraum der Zusammenfassenden Meldung.
10. Skonto auf eine später stornierte Rechnung wird am Tag des Stornos zurückgenommen, nicht im Zeitraum der Zahlung: Zwei Zeiträume weichen um diesen Betrag ab, zusammen stimmen sie.
11. Satz bei einem Leistungszeitraum über einen Satzwechsel: heute der des ersten Tags, § 27 Abs. 1 UStG sieht auf den letzten (eigenes Paket, unten).

### Für die nächsten Pakete

- **S-02 (DATEV):** Knopf in `TopActions` von `Areas/tax/Pages/Index.cshtml`, Recht `tax.export`. Die Einträge eines Zeitraums gibt `TaxReader.ReadAsync`, mit Fall, Satz, Quelle und Beleg.
- **Eigenes kleines Paket (Belegkern)**, drei Dinge, die am Beleg fehlen:
  1. **Satz bei einem Leistungszeitraum:** Über einen Satzwechsel hinweg gilt heute der Satz des ersten Leistungstags, die Steuer zählt aber am letzten. Den Satz nach
     `SupplyDateTo ?? SupplyDate ?? DocumentDate` wählen, an drei Stellen gleich: `DocumentService.Compute.cs`, `DocumentLinePage.cs`, `InvoiceMapping.cs`.
  2. **Zähler der Nummer:** Beim Ausstellen Zähler und Zählzeitraum am Beleg speichern; `NumberGaps` gruppiert dann nach Nummernkreis und Zeitraum, egal welches Muster galt. Bis dahin meldet die Prüfung
     falsche Lücken, wenn alte Nummern zufällig zum neuen Muster passen oder das Muster hin und zurück wechselt:
     - `RE-{YYYY}-{MM}{NNN}` mit `RE-2026-11001` bis `11003` und `RE-2026-12001`, danach `RE-{YYYY}-{NNNN}`: gemeldet wird `RE-2026-11004` bis `RE-2026-12000`.
     - 1 bis 3 mit Muster A, 4 und 5 mit B, ab 6 wieder A: gemeldet werden 4 und 5.
  3. **Hinweistext:** Ein eigener Hinweistext steht am Beleg nur als Schlüssel. Ist das Modul Steuer aus, zeigt der Beleg (und die Gutschrift dazu) den Standardsatz. Beim Ausstellen Schlüssel, Sprache und
     Wortlaut speichern; ein Gegenbeleg übernimmt ihn, die Prüfsummen alter Belege bleiben gültig.
- **S-03 (Festschreiben):** ein weiterer Punkt in der Karte „Prüfung" (`#tax-check`). Der Abschluss sperrt keine Belege, er legt Zahlen ab. `period_overlaps` verhindert Monat und Quartal zugleich.
- **S-04:** `VatReturnForm.ToCheck` und die Liste oben. Ein neues Jahr ist ein neuer Eintrag in `VatReturnForm`, abgelegte behalten ihr `FormYear`.
- **E-01 (§ 25a):** Belege mit dem Fall `margin` haben keine Kennzahl und stehen als Hinweis da (`VatReturnService.Margin`). E-01 gibt `TaxReader.LoadAsync` je Beleg einen Eintrag mit der Marge und
  braucht dafür eine Kennzahl am Fall; dann entfallen Hinweis und Prüfpunkt.
- **X-03 (ELSTER):** liest eine abgelegte Voranmeldung (`Return.Figures`, `FormYear`), nie einen Entwurf, und vermerkt die Abgabe mit `MarkSubmittedAsync`. Volle Euro rundet erst X-03.
- **X-04:** Ein Vordruck für Österreich oder die Schweiz ist ein `VatReturnForm` und die Kennzahlen an den Steuerfällen; die Seite braucht nichts Neues.
- **D-Pakete:** `GET tax/vat-returns/{period}` hat fertige Namen und Hinweise in der Sprache der Person. `Stamp` beim Abschließen mitgeben.
- **Auswertungen:** Der Umsatz dort geht nach Rechnungsdatum, eine Gutschrift in beiden nach ihrem eigenen. Über Mai und Juni zusammen stimmen beide überein, ein einzelner Monat darf abweichen (`The_turnover_agrees_with_the_reports`).
