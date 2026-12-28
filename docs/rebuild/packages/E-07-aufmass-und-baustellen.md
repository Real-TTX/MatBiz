---
id: E-07
title: Aufmaß & Baustellen
phase: E
lane: server
repo: MatBiz
size: L
depends: [V-06, V-09]
status: fertig
---

# E-07 · Aufmaß & Baustellen

## Ziel

Ein Handwerksbetrieb führt seine Baustellen: Auftraggeber, Aufträge und Nachträge, die vor Ort gemessenen Mengen je Position (Aufmaß)
und die Rechnungen dazu. Aus dem Leistungsstand entstehen Abschlagsrechnungen, die nur das Neue berechnen, und am Ende die
Schlussrechnung mit der Aufstellung aller bisherigen Rechnungen und dem Sicherheitseinbehalt. Bauleistungen an Bauunternehmen laufen
über den Steuerfall § 13b, Rechnungen an Privatkunden nennen den Lohnanteil (§ 35a EStG). Das Modul `site` ist neu, ohne Vorlage.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3, 5.1 bis 5.3, 5.5; Mockup `docs/rebuild/mockups/11-branche-handwerk.html`.
- `docs/rebuild/research/09-erp-markt-und-recht.md`, Abschnitte 2 und 3; alles zu diesem Paket ist dort „[K]“, also nicht nachgeprüft.
- Paket V-04: `IDocuments` (`CreateSuccessorAsync`, `OpenQuantitiesAsync`, `ChainAsync`), `SourceLineAppId`, `IDocumentValidator`.
  Pakete V-03 (Steuerfall § 13b), K-13 und V-05 (`ILineExtension`), V-06 (Auftrag), V-09 (`IInvoiceReader`, Ereignisse), K-08, K-17.

## Umfang

**Sitzung 1: Modul, Baustelle, Aufmaß.**

1. Projekt `src/Modules/MatBiz.Site` (`Models/`, `Data/` internal mit Schema `site`, `Business/`) und `SiteModule : IBizModule`: Id
   `site`, `Tier = Extension`, Bereich „Betrieb“ (die Branche Handwerk nennt ihn „Baustellen“, B-03), `Requires = [sales, invoicing]`,
   `Uses = [projects]`, Symbol `hard-hat` (prüfen: Symbolsatz von MatUi), Nummernkreis `site.site` mit dem Muster `BV-{YYYY}-{NNN}`.
2. Baustelle: Name, Auftraggeber (Kontakt als `AppId`, Name als Momentaufnahme), Anschrift, Leitung, Beginn, Abnahme, Ende der
   Gewährleistung, Einbehalt in Prozent mit Fälligkeit, Schalter „Auftraggeber ist selbst Bauunternehmen“ (§ 13b) und „Privatkunde“
   (§ 35a). Zustände `Planned`, `Running`, `Accepted` (braucht das Abnahmedatum), `Closed`.
3. Aufträge zuordnen: Ein bestätigter Auftrag (V-06) gehört zu höchstens einer Baustelle, weitere kommen als Nachtrag dazu. Gelesen
   wird über `IDocuments`, nie aus dem Schema `sales`. Aktion „Baustelle anlegen“ am Auftrag (`IRecordActions`).
4. Aufmaß: ein Blatt je Termin mit Titel, Datum, Person und Zeilen. Eine Zeile gehört zu einer Auftragsposition oder ist frei
   (Zusatzleistung mit eigenem Preis), trägt Ort oder Bauteil, einen Rechenansatz („3 × 4,20 × 2,50“) und die Menge. Reine Regel
   `MatBiz.Domain/Site/MeasureExpression.cs`: eigener Parser für `+ - × * / ( )` mit Dezimalkomma, Ergebnis auf drei Stellen, kein
   Auswerten von Code. Nur ein abgeschlossenes Blatt (`Final`) zählt; es ändert sich nie, korrigiert wird mit einem neuen Blatt.
5. Leistungsstand je Auftragsposition: Summe der Mengen aus abgeschlossenen Blättern; Pauschalpositionen bekommen einen Stand in Prozent.

**Sitzung 2: Abschlags- und Schlussrechnung.**

6. Reine Regel `MatBiz.Domain/Site/ProgressBilling.cs`: Eingang je Auftragsposition sind beauftragte Menge, Leistungsstand und die
   schon berechnete Menge (`Taken` und `Drafted` aus `IDocuments.OpenQuantitiesAsync(auftrag, "invoicing.invoice")`). Ergebnis: die
   Menge dieser Rechnung (Stand minus berechnet; unter null ist ein Fehler) und die **Aufstellung**: Leistungsstand gesamt, jede
   bisherige Rechnung mit Netto, Steuer und Brutto, diese Rechnung, Einbehalt, jetzt zahlbar.
7. Abschlagsrechnung: `PreviewAsync` zeigt Positionen und Aufstellung, `DraftAsync` legt über `IDocuments.CreateSuccessorAsync` einen
   Entwurf der Art `invoicing.invoice` aus den Aufträgen der Baustelle an, mit genau diesen Mengen. So trägt jede Position
   `SourceLineAppId`, die Belegkette stimmt, und keine Menge wird zweimal berechnet. Betreff „n. Abschlagsrechnung, BV-… Name“,
   Leistungszeitraum, die Aufstellung als Text am Ende. Grundlagen: `Measured` (Aufmaß) oder `Percent` (ein Stand für alle Positionen).
8. Schlussrechnung: der Rest jeder Position nach dem letzten Aufmaß, Mehrmengen und freie Zeilen als Positionen ohne Quelle, die
   Aufstellung aller Rechnungen und der Einbehalt mit Fälligkeit. Sie verlangt die Abnahme und ist die letzte Rechnung der Baustelle.
9. Rückweg über `invoicing.invoice.issued` und `invoicing.invoice.cancelled` (zählt nicht mehr; die Seite warnt), Handler idempotent.
   Einen gelöschten Entwurf meldet der Belegkern mit `kernel.document.deleted` (V-04); der Handler gibt den Eintrag in `SiteInvoice` frei.

**Sitzung 3: Steuer, Lohnanteil, Seiten, API.**

10. § 13b: Ist der Schalter gesetzt, bekommt jeder Beleg der Baustelle den Steuerfall „Steuerschuld des Empfängers“ aus V-03 als
    Vorschlag. Hinweistext, Satz und Code kommen aus der Steuer-Engine; das Modul rechnet keine Steuer.
11. Lohnanteil: `ILineExtension` je Position (Vorgabe 100 % bei einer Leistung, 0 % bei Ware). Bei „Privatkunde“ steht am Ende der
    Rechnung „Im Rechnungsbetrag enthaltene Lohnkosten“ mit Netto, Steuer und Brutto; ein `IDocumentValidator` meldet, wenn er fehlt.
12. Seiten in `src/MatBiz.Web/Areas/site/Pages`: `Index` (wie im Mockup: Fortschritt mit `mat-meter`, „abgerechnet x von y“, nächster
    Schritt aus `SiteRules.NextStep`), `Details` (Reiter Übersicht, Aufträge, Aufmaß, Rechnungen, Dateien über K-15), `Edit`,
    `Measurements`, `Measurements/Edit` (für das Telefon, weil vor Ort erfasst wird), `Invoice` (Vorschau, „Entwurf anlegen“).
13. API in `src/MatBiz.Web/Api/site`, Kachel „Laufende Baustellen“ (`ITile`), Reiter am Kontakt (`IRecordTabs`), Suche, `ITodoSource`
    („Aufmaß fehlt“, „Abschlagsrechnung fällig“, „Einbehalt wird fällig“), Texte `site.de.json` und `site.en.json`, Demodaten.

### Daten

Schema `site`, Pflichtspalten aus ARCHITECTURE 5.1; Kontakt, Auftrag, Position und Rechnung nur als `AppId` ohne Fremdschlüssel.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `Site` | `Number`, `Name`, `ContactId`, `ContactName`, `Street`, `PostalCode`, `City`, `Status`, `ManagerId`, `StartDate`, `AcceptanceDate`, `WarrantyUntil`, `RetentionPercent`, `RetentionDueDate`, `ReverseCharge`, `PrivateCustomer`, `Notes`, `CustomValues` | `Number` eindeutig je Firma |
| `SiteOrder` | `SiteId`, `OrderId`, `OrderNumber`, `NetAmount`, `IsChangeOrder` | `OrderId` eindeutig je Firma |
| `Measurement` | `SiteId`, `Title`, `MeasureDate`, `PersonId`, `Status` (Draft, Final), `Notes` | `Final` ist unveränderlich |
| `MeasurementLine` | `MeasurementId`, `OrderLineId` (null = frei), `Position`, `Description`, `Location`, `Formula`, `Quantity` numeric(14,3), `Unit`, `UnitPrice` (nur freie Zeile) | |
| `LineProgress` | `SiteId`, `OrderLineId`, `Percent` | eindeutig (`SiteId`, `OrderLineId`) |
| `SiteInvoice` | `SiteId`, `Kind` (Progress, Final), `Sequence`, `Basis`, `DocumentId`, `DocumentNumber`, `Status` (Draft, Issued, Cancelled), `Net`, `Tax`, `Gross`, `Retention`, `Payable` | höchstens ein Entwurf und eine nicht stornierte `Final` je Baustelle |

### Dienste (Business)

- `SiteService`: `ListAsync(SiteQuery)`, `FindAsync(id)`, `SaveAsync(SiteInput)`, `DeleteAsync(id, revision)`, `SetStatusAsync(id,
  status, date)`, `AddOrderAsync(id, orderId)`, `RemoveOrderAsync(id, orderId)`, `ProgressAsync(id)`.
- `MeasurementService`: `ListAsync(MeasurementQuery)`, `FindAsync(id)`, `SaveAsync(MeasurementInput)`, `FinalizeAsync(id, revision)`,
  `DeleteAsync(id, revision)` (nur Entwurf), `SetLineProgressAsync(siteId, orderLineId, percent)`.
- `SiteBillingService`: `PreviewAsync(siteId, SiteBillingInput)`, `DraftAsync(siteId, SiteBillingInput)`, `InvoicesAsync(siteId)`.
  DTOs in `MatBiz.Contracts/Site`: `SiteDto` (mit `OrderNet`, `BilledNet`, `ProgressPercent`, `NextStep`), `SiteInput`, `SiteQuery`,
  `SiteProgressDto`, `MeasurementDto`, `MeasurementInput`, `SiteBillingInput` (`Kind`, `Basis`, `Percent`), `SiteBillingPreviewDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/site`, `/site/Details`, `/site/Edit`, `/site/Measurements`, `/site/Measurements/Edit`, `/site/Invoice` |
| API | unter `/api/apps/v1/site`: `GET/POST sites`, `GET/PUT/DELETE sites/{id}`, `POST sites/{id}/status`, `POST/DELETE sites/{id}/orders/{orderId}`, `GET sites/{id}/progress`, `PUT sites/{id}/progress/{orderLineId}`, `GET/POST measurements`, `GET/PUT/DELETE measurements/{id}`, `POST measurements/{id}/finalize`, `GET sites/{id}/billing/preview`, `POST sites/{id}/invoices`, `GET sites/{id}/invoices` |
| Rechte | `site.read`, `site.write`, `site.measure`, `site.bill` |
| Ereignisse | veröffentlicht `site.site.created`, `site.site.accepted`, `site.measurement.finalized`, `site.invoice.drafted`; behandelt `invoicing.invoice.issued`, `invoicing.invoice.cancelled`, `kernel.document.deleted` |
| Einstellungen | `retentionPercent` (Vorgabe 0 = kein Einbehalt), `defaultBasis` (Vorgabe `Measured`), `labourNote` (Vorgabe an) |
| Erweiterungspunkte | `IRecordActions`, `IRecordTabs`, `ILineExtension`, `IDocumentValidator`, `ITile`, `ITodoSource`; Features `site`, `site.billing` |

## Nicht im Umfang

- GAEB (X83, X84), Leistungsverzeichnisse mit Titeln und Losen, Kalkulation mit Zuschlägen, Abschlag als fester Betrag nach
  Zahlungsplan: später, je ein Vorschlagspaket. Die kumulierte Darstellung mit Abzugsblock (siehe Hinweise): P-07.
- Stunden der Monteure: E-05 und E-13. Einsatzplan der Woche und Bescheinigungen nach § 48b (beide im Mockup): P-08.
- Steuerfälle, Hinweistexte und Sätze: V-03. PDF und E-Rechnung: V-07, V-08. Zahlungen und Mahnungen: V-10. Aufmaß am Telefon ohne
  Netz und Fotos zur Zeile: X-02. Vorauswahl der Branche Handwerk: B-03.

## Fertig, wenn

- [x] `MeasureExpressionTests` (Domain): „3 × 4,20 × 2,50“ = 31,5; Klammern, Dezimalkomma; Division durch null und fremde Zeichen als Fehler.
- [x] `ProgressBillingTests` (Domain, als Tabelle): erste und zweite Abschlagsrechnung, zwei Steuersätze, Einbehalt, Mehrmenge in
      der Schlussrechnung, Stand unter dem Berechneten; `SiteTests.Measured_quantities_add_up_and_only_final_sheets_count`.
- [x] `SiteBillingTests.A_second_progress_invoice_bills_only_what_is_new` (danach stimmt `OpenQuantitiesAsync` des Auftrags),
      `…The_final_invoice_bills_the_rest_and_lists_every_earlier_invoice_and_the_retention`, `…A_final_invoice_needs_the_acceptance`.
- [x] `SiteBillingTests.A_cancelled_progress_invoice_counts_no_more`; `SiteApiTests`: `409` bei alter `revision`, `403` ohne Recht,
      `404 module_off`; ein abgeschlossenes Aufmaß ändert sich nicht.
- [x] `SiteTaxTests.A_site_for_a_builder_proposes_reverse_charge`, `…A_private_customer_gets_the_labour_block`; Modul aus: Daten bleiben.
- [x] Ende zu Ende im Rahmen aus F-06: Auftrag bestätigen, Baustelle anlegen, Aufmaß abschließen, erste Abschlagsrechnung ausstellen,
      die zweite berechnet nur das Neue, Abnahme, Schlussrechnung; das PDF zeigt Aufstellung und Einbehalt; Aufmaß bei 390 px.
- [x] Texte deutsch und englisch, Vertragstest aktualisiert, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Abschlags- und Schlussrechnungen sind Rechnungen der Art `invoicing.invoice` (Nummernkreis, offene Posten, E-Rechnung, DATEV). V-04
  kennt weder Abzugsblock noch Einbehalt; deshalb trägt jede Rechnung als Positionen nur die neue Leistung, die Aufstellung ist Text.
- Entscheidung des Inhabers: Der Plan nimmt diese Form an („Zuwachs“) und GAEB später. Die kumulierte Form (Gesamtleistung, darunter
  abgezogene Abschlagsrechnungen mit ihrer Steuer) braucht einen Abzugsblock in V-04, V-07 und V-08: P-07.
- Einbehalt: Die Rechnung ist in voller Höhe ein offener Posten. Prüfen, ob V-10 anderen Modulen erlaubt, einen Teil mit eigener
  Fälligkeit zu führen oder die Mahnung zu sperren; sonst steht der Einbehalt nur im Beleg und unter „Zu erledigen“.
- Rechtliches: Welche Form eine Schlussrechnung haben muss, wann die Steuer einer Abschlagsrechnung entsteht, der Wortlaut der
  Hinweise (§ 13b; Aufbewahrungshinweis für Privatkunden nach § 14 UStG) und übliche Einbehalte stehen im Recherchebericht nur als
  ungeprüftes Wissen oder gar nicht. Das Paket erfindet keine Werte (Texte aus V-03, Einbehalt als Eingabe); ein Beispiel jeder
  Rechnungsart geht als „zu prüfen“ in die Prüfung durch den Steuerberater (S-04, vor M3). Abschlags- und Schlussrechnungen gehören
  hierher (V-04 und W-02 verweisen auf dieses Paket).

## Umsetzung

Modul `site` (Contracts 0.78.0, Domain 0.44.0), Seiten unter `/site`, API unter `/api/apps/v1/site` (`docs/API.md`, Abschnitt `site`), Ablauf `tests/e2e/flows/88-site.mjs`.

### Wie abgerechnet wird

- **Nur die Belege sagen, was berechnet ist.** `SiteBillingService` liest die offenen Mengen der Aufträge aus `IDocuments`, auch die aus Rechnungen, die ohne die Baustelle entstanden. Eigene Tabellen halten
  nur Baustelle, Zuordnung, Blätter, Stände und je Rechnung Art, Folge und Beleg-Id. Eine stornierte, gelöschte oder gutgeschriebene Menge ist dadurch von selbst wieder offen.
- `DraftAsync` macht Entwurf, Zeile in `SiteInvoice` und Vermerke in einer Transaktion (`TogetherAsync`, Sperre auf der Baustelle). Dafür treten `CreateSuccessorAsync` und `UpdateAsync` des Kerns
  der umgebenden Transaktion bei. Ein Abbruch lässt nichts zurück; zwei Leute zugleich bekommen denselben Entwurf. Nach dem Anlegen liest der Dienst die Mengen noch einmal, falls jemand nebenbei abrechnet.
- Ein zweiter Klick öffnet den vorhandenen Entwurf (`existing`): Seine Positionen bleiben, seine Aufstellung folgt dem heutigen Stand. Was danach gemessen wird, kommt auf die nächste Rechnung. Text, den jemand um die Aufstellung herum schrieb, bleibt, auch ohne Leerzeile
  dazwischen: Die Zeilen der Aufstellung erkennt `SiteStatement` an ihren festen Wörtern, in jeder Sprache. Eine zweite, alte Aufstellung verschwindet und sperrt bis dahin das Ausstellen.
  Auf der Seite geht das mit „Aufstellung aktualisieren“ (Reiter Rechnungen, solange ein Entwurf da ist); die Hinweise am Beleg nennen diesen Knopf.
- `PreviewAsync` macht dasselbe und rollt es zurück: Vorschau und Entwurf können nicht auseinanderlaufen.
- **Abschlag**: Stand minus berechnet, höchstens die beauftragte Menge. **Schlussrechnung**: der Rest, dazu Mehrmengen und Zusatzleistungen ohne Quelle, nach der Abnahme, höchstens eine.
- **Grundlage** (Aufmaß oder Prozent): Ohne Angabe gilt die der letzten ausgestellten Rechnung der Baustelle, sonst die Einstellung (`SiteScope.BasesAsync`, eine Stelle für Seite, API und nächsten Schritt). In
  Prozent nimmt die Schlussrechnung je Position, was gemessen oder als Stand eingetragen ist, und sonst die ganze Position. Diese nennt die Vorschau (`Assumed`).
- Leistungszeitraum: vom Tag nach der letzten Rechnung (sonst Beginn der Baustelle) bis zum letzten Aufmaß; bei der Schlussrechnung bis zur Abnahme. Der Tag des Knopfdrucks zählt nie.
- Die Aufstellung ist ein Absatz im Schlusstext („Aufstellung BV-…“) und nennt jede Rechnung mit Netto und Steuer je Satz, wie sie berechnet wurde. Stimmt sie beim Ausstellen nicht mehr mit den
  Belegen überein, verhindert `SiteInvoiceValidator` das Ausstellen.

### Entscheidungen

- **Einbehalt ändert weder Betrag noch Steuer** (Quelle: § 10 Abs. 1 und § 13 Abs. 1 UStG; Ausnahme § 17 UStG nach BFH V R 31/12, `ToCheck`). Er ist ein Anteil vom Brutto, bei § 13b vom Netto (VOB/B § 17
  Abs. 6). Er steht in der Aufstellung und unter „Zu erledigen“, 30 Tage vor seiner Fälligkeit; die Schlussrechnung verlangt diesen Tag.
- **§ 13b** ist nur ein Vorschlag des Steuerfalls `reverse_charge` am Beleg; Satz, Hinweis und Code macht die Steuer-Engine. Nicht zusammen mit Bruttopreisen und nicht zusammen mit „Privatkunde“.
- **Lohnanteil** (§ 35a EStG): Leistung 100 %, Ware 0 %, ohne Artikel unbekannt. Solange einer unbekannt ist, fehlt der Block, und der Beleg sagt es (Hinweis, keine Sperre).
- Was unbekannt ist, wird gesagt: Positionen ohne Aufmaß (`unmeasured`), Zusatzleistung ohne Preis (`price_missing`). Der Preis einer Zusatzleistung lässt sich auch am abgeschlossenen Blatt nachtragen
  (eigene Seite, Recht `site.write` und Lesen von Aufträgen), sonst käme niemand zur Schlussrechnung.
- Aufträge einer Baustelle müssen auf eine Rechnung passen: gleicher Kunde, Währung, Preisart, Steuerfall und Rabatt.
- Die Kopie einer stornierten Rechnung nennt die Baustelle, gehört aber zu keinem Auftrag: Die Seite fragt einmal nach (`invoice_exists`), der Beleg warnt.
- Preise sieht nur, wer Aufträge lesen darf; Rechnungen, „abgerechnet“ und die Schritte dazu nur, wer Rechnungen lesen darf. Zum Abrechnen braucht es beides und `site.bill`.
- Weitere Seiten: Abnahme, Auftrag zuordnen, Stand in Prozent, Blatt, Zeile, Preis. Symbol `ruler`, weil der Symbolsatz keinen Helm hat.
- **Prüferrolle (S-03)**: bekommt `site.read` nicht; das Modul steht nicht in `AuditExportService.ForAuditors`. Abschlags- und Schlussrechnungen samt Aufstellung sind Rechnungen der Buchhaltung, der Prüfer
  liest sie dort. Aufmaße sind Arbeitsunterlagen mit Orten und Personen; verlangt ein Prüfer sie als Nachweis, gibt der Inhaber das Recht einzeln.
- **Geschlossener Monat (S-03)**: Das Modul hat keine eigene Regel. Der Belegkern meldet `period_locked` am Entwurf und verweigert das Ausstellen; Entwurf und Rechnung entstehen nur über `IDocuments`. Die gemeinsame
  Transaktion lässt bei einem Fehler nichts zurück. Ein Aufmaß aus einem geschlossenen Monat bleibt erlaubt und bestimmt nur den Leistungszeitraum. Mit einem Datum im offenen Monat geht der Entwurf danach hinaus.
- Steht auf der Schlussrechnung keine Auftragsposition mehr, übernimmt sie vom Auftrag weder den festen Rabatt (er gehört zu dessen Positionen und ist mit ihnen gewährt) noch das Format der E-Rechnung (das bestimmt
  der Empfänger). Ein Rabatt in Prozent gilt weiter.
- Wer § 19 UStG nutzt, stellt auch einem Bauleister keine Rechnung nach § 13b (§ 13b Abs. 5 UStG): Der Schalter bleibt, die Abrechnung beachtet ihn dann nicht.
- „Abschlagsrechnung“ ist nur dann der nächste Schritt und unter „Zu erledigen“, wenn eine etwas zu berechnen hätte. Mehrmengen warten auf die Schlussrechnung.
- Eine Baustelle, die in Prozent abgerechnet wird, braucht kein Aufmaß: kein „Aufmaß fehlt“, der nächste Schritt ist die nächste Rechnung, und ist alles berechnet, keiner.
- Der Tag des Einbehalts an der Baustelle gilt auch für frühere Rechnungen („Zu erledigen“, Reiter). Auf der ausgestellten Rechnung bleibt der gedruckte.
- Jede Zeile hebt die Revision ihres Blatts. Abschließen und Löschen von einer alten Seite aus ist ein Konflikt; zwei Leute, die nebeneinander Zeilen schreiben, stören sich nicht.
- In einem Rechenansatz ist für englische Benutzer auch ein Komma vor genau drei Ziffern nicht eindeutig. Ein unveränderter Ansatz wird nicht neu gelesen.
- Solange ein Entwurf wartet, folgt der Einbehalt der Baustelle: Ändert er sich dort, stimmt die Aufstellung nicht mehr. Ein Entwurf der Schlussrechnung verlangt wie eine neue den Tag der Fälligkeit.
- Wird hinter der Schlussrechnung eine Abschlagsrechnung storniert und steht deren Leistung auf keiner Rechnung, warnt die Baustelle und nennt den Weg (Schlussrechnung stornieren und neu stellen);
  „Baustelle abschließen“ ist dann nicht der nächste Schritt, bleibt aber möglich. Eine Gutschrift über einen Teil löst das nicht aus. Unter „Zu erledigen“ steht es nicht.
- Preise von Zusatzleistungen gelten netto oder brutto wie der Auftrag, der zählt. Er lässt sich erst abnehmen, wenn ein anderer zählt oder die Preise weg sind.
- Die Tabelle heißt `BuildingSite`: `Site` ist der Namensraum.

### Bekannte Grenzen

- Ist nach der Abnahme nichts mehr zu berechnen, gibt es keine Schlussrechnung (`nothing_to_bill`); die Baustelle lässt sich trotzdem schließen.
- Eine Rechnung, die auch Aufträge außerhalb der Baustelle enthält, steht ganz in der Aufstellung.
- Ein Rabatt am Auftrag gilt auch für Mehrmengen und Zusatzleistungen; Zusatzleistungen haben den Regelsatz.
- Der Einbehalt sperrt keine Mahnung: V-10 kennt keinen Teil mit eigener Fälligkeit.
- Kein Aufbewahrungshinweis für Privatkunden (§ 14 Abs. 4 Nr. 9 UStG): Der Wortlaut gehört in V-03 und zum Steuerberater.
- Kein CSV und kein `GET changes` für Baustellen und Blätter; für ein Telefon ohne Netz (X-02) muss es dazukommen.

### Für den Steuerberater (S-04)

Form der Schlussrechnung („Zuwachs“ statt Abzugsblock), Leistungszeitraum einer Abschlagsrechnung, Einbehalt und § 17 UStG, Text zu den Lohnkosten, ob Aufmaße als Nachweis zur Rechnung aufzubewahren sind.

### Geprüft

- `MatBiz.slnx` baut ohne Warnung. `MatBiz.Domain.Tests` vollständig (3158).
- Tests des Moduls, `DocumentTogetherTests`, Vertrag, Ereignisse, Katalog, Türen, Architektur, Migration, Module, Texte, Belege. Nicht gelaufen: die ganze Suite, `MatBiz.Rendering.Tests`.
- Ablauf `88-site` in 1360 und 390 px, Bilder neben Projekten, Kunden und Belegen angesehen.
- Vertragsdateien: nur Ergänzungen.
- Nach der Prüfung vom 28.12.2026 (24 Befunde): alle behoben, je mit einem Test in `SiteReviewBillingTests`, `SiteReviewPageTests` oder `MeasureExpressionTests`. Mit ausgebauten Korrekturen wurde jeder davon rot.
- Zweite Durchsicht vom 28.12.2026 (sieben Punkte): behoben, je mit einem Test in denselben Klassen, auf dieselbe Weise geprüft.
- Der Änderungsstrom des Kerns nennt jeden Beleg mit seiner bloßen Kennung (`kernel.document`), auch wer keine Rechnungen sieht. Das gab es schon vor diesem Paket; das Modul selbst nennt nichts.
