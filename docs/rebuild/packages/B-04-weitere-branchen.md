---
id: B-04
title: Produktion, Gastronomie, Großhandel
phase: B
lane: server
repo: MatBiz
size: M
depends: [K-06, E-02, E-08, E-10, E-15]
status: fertig
---

# B-04 · Produktion, Gastronomie, Großhandel

## Ziel

Drei weitere Vorlagen liegen als Dateien vor: „Produktion" (Stücklisten, Fertigung), „Gastronomie" (Kasse, Chargen, Haltbarkeit,
Speisen mit 7 % und Getränke mit 19 %) und „Großhandel" (Preislisten, Kreditlimit, Lagerplätze). Jede schaltet ihre Erweiterungen
ein, bringt Begriffe, Einheiten, Felder, Kacheln und eine kleine Beispielfirma mit. Damit sind alle sechs Karten der Seite „Module"
belegt. Das Paket ist ein Datenpaket: drei Dateien, drei Seeder, die Tests.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 4.4, 4.5 und 5.3; Mockup `docs/rebuild/mockups/02-module.html` (Karten „Produktion:
  Stücklisten, Fertigung", „Gastronomie: Kasse, Chargen, MHD", „Großhandel: Preislisten, Lagerplätze").
- `docs/rebuild/research/09-erp-markt-und-recht.md`: Abschnitt 2 (Speisen in der Gastronomie dauerhaft 7 % seit 01.01.2026, Getränke
  19 %: dort mit Quelle belegt; Kasse: TSE, DSFinV-K, Belegausgabe und Meldepflicht) und Abschnitt 3 (Merkmale der drei Branchen,
  dort als ungeprüfte Einschätzung markiert).
- Paket K-06 (Format, `terms`, `menu.areaOrder`, „Anwenden"); **weicht K-06 im Aufbau ab, gilt K-06, der Inhalt unten bleibt.**
  Pakete B-01 bis B-03 als Muster für Aufbau, Tests und Seeder.
- Pakete E-08 (`production`: Menü „Fertigungsaufträge" und „Stücklisten", Nummernkreis `production.order` mit `FA-{NNNNN}`,
  Einstellungen `requireComponents`, `bookStock`), E-10 (`pos`: Belegart und Nummernkreis `pos.receipt` mit `KB-{YYYY}-{NNNNNN}`,
  Einstellungen `receiptFooter`, `defaultContact`, `askCustomer`, Kachel „Kasse heute"; TSE erst mit X-05), E-15 (`pricelists`:
  Preislisten, Kreditlimit, Lagerplätze), E-02 (`tracking`: `warnDays`, `blockExpired`, `suggestEarliest`, Kachel „Läuft bald ab"),
  V-02 (`items.unit`, `items.priceMode`, `items.defaultRateClass`; Verpackungseinheit, Zolltarifnummer und Ursprungsland sind dort
  echte Felder), V-03 (Satzklassen `standard`, `reduced`, `restaurant-food`; Steuerfälle `intra-eu-supply`, `export`).

## Umfang

1. Dateien `produktion.json`, `gastronomie.json`, `grosshandel.json` unter `src/MatBiz.Kernel/Editions/` mit dem Inhalt unten; Namen
   und Kurztexte in `editions.*.json`: „Produktion" / „Manufacturing" („Stücklisten, Fertigung" / „Bills of material, production"),
   „Gastronomie" / „Hospitality" („Kasse, Chargen, MHD" / „Till, batches, best before"), „Großhandel" / „Wholesale" („Preislisten,
   Lagerplätze" / „Price lists, bin locations").
2. Je Vorlage ein Seeder (`ProduktionDemo`, `GastronomieDemo`, `GrosshandelDemo : IDemoData`, nur mit `--demo`), der eine eigene
   Demofirma mit dieser Branche anlegt (K-02, K-22) und wenige Datensätze über die öffentlichen Dienste der Module ergänzt.
3. Tests `EditionProduktionTests`, `EditionGastronomieTests`, `EditionGrosshandelTests` und je ein Ende-zu-Ende-Schritt.

### Daten: Inhalt der drei Dateien

Kopf: `id` wie der Dateiname, `version` 1, `order` 4, 5, 6; `icon` `layers`, `utensils`, `boxes` (prüfen: Namen im Symbolsatz von
MatUi); `sample` `regalwerk`, `elbblick`, `audiovertrieb`. Gemeinsam in `modules.on`: `contacts`, `items`, `invoicing`, `payments`,
`tax`, `stock`, `purchasing`, `reports`; gemeinsam in `numbers`: die Muster aus B-01 für Angebot, Auftrag, Rechnung, Gutschrift,
Bestellung, Kontakt und Artikel.

| Abschnitt | Produktion | Gastronomie | Großhandel |
|---|---|---|---|
| `modules.on` zusätzlich | `sales`, `production`, `tracking` | `pos`, `tracking` | `sales`, `pricelists` |
| `modules.recommended` | `staff`, `bank`, `pricelists` | `sales` (Catering-Angebote), `staff`, `bank` | `tracking`, `channels`, `bank`, `automation` |
| `terms` | Titel des Bereichs „Betrieb": „Fertigung" / „Production" | Kontakte als Kunden: „Gäste" / „Guests"; Modul `items`: „Speisen & Getränke" / „Food & drinks"; Modul `stock`: „Warenlager" / „Stores" | keine |
| `menu.areaOrder` | Verkauf, Betrieb, Ware, Finanzen | Verkauf, Ware, Finanzen, Betrieb | Verkauf, Ware, Finanzen, Betrieb |
| `numbers` zusätzlich | `production.order` `FA-{NNNNN}` | `pos.receipt` `KB-{YYYY}-{NNNNNN}` | keine |
| `home` | offene Fertigungsaufträge / überfällig, unter Meldebestand, Lagerwert, `reports.revenue`; dann „Zu erledigen", `reports.revenueByMonth` | „Kasse heute", `reports.revenue`, „Läuft bald ab", unter Meldebestand; dann „Zu erledigen", `reports.revenueByMonth` | `reports.revenue`, offene Forderungen, Lagerwert, unter Meldebestand; dann Kunden über Kreditlimit (prüfen: Kachel in E-15), „Zu erledigen", `reports.revenueByMonth` |
| `settings` | `items.priceMode` = `Net`, `production.bookStock` = an, `production.requireComponents` = an, `tracking.suggestEarliest` = an | `items.priceMode` = `Gross`, `items.defaultRateClass` = `restaurant-food`, `tracking.warnDays` = 3, `tracking.blockExpired` = an, `pos.askCustomer` = aus | `items.priceMode` = `Net`, `stock.issueOn` = `delivery`, `invoicing.paymentTermDays` = 30 |
| `tax` | Land `DE`, Vorgabe `taxable` | Land `DE`, Vorgabe `taxable`; Speisen `restaurant-food`, Getränke `standard` (je Artikel) | Land `DE`, Vorgabe `taxable`; `intra-eu-supply` und `export` schlägt die Steuer-Engine aus dem Kontakt vor |

Der Abschnitt `tax` wird über die Einstellungen `items.priceMode` und `items.defaultRateClass` (Zeile `settings`) und den
`TaxEditionStep : IEditionStep` aus S-01 angewendet.

Wertelisten (`lookups`; vorhandene Werte bleiben, es wird nur ergänzt):

- Produktion: `items.unit` + `g` g, `satz` Satz / Set, `karton` Karton / Carton; eigene Liste `custom.werkstoff`: `stahl` Stahl /
  Steel, `edelstahl` Edelstahl / Stainless steel, `aluminium` Aluminium, `kunststoff` Kunststoff / Plastic, `holz` Holz / Wood.
- Gastronomie: `items.unit` + `portion` Portion, `glas` Glas / Glass, `flasche` Flasche / Bottle, `kiste` Kiste / Crate, `fass`
  Fass / Keg; eigene Liste `custom.allergen` mit den 14 Hauptallergenen der Kennzeichnung (prüfen: Liste und Wortlaut gegen die
  Lebensmittelinformations-Verordnung; der Bericht 09 nennt Allergene nur als Merkmal, ohne Liste); eigene Liste
  `custom.lagerung`: `trocken` Trocken / Dry, `kuehl` Kühl / Chilled, `tk` Tiefkühl / Frozen.
- Großhandel: `contacts.group` + `fachhandel` Fachhandel / Specialist retailer, `grosskunde` Großkunde / Key account,
  `wiederverkaeufer` Wiederverkäufer / Reseller, `filialist` Filialist / Chain, `export` Export; `items.unit` + `karton` Karton /
  Carton, `palette` Palette / Pallet, `ve` VE / Pack unit; eigene Liste `custom.lieferbedingung`: `exw` EXW, `fca` FCA, `dap` DAP,
  `ddp` DDP.

Eigene Felder (`fields`):

| Vorlage | Datensatz | Schlüssel | Art | Bezeichnung de / en |
|---|---|---|---|---|
| Produktion | `items.item` | `zeichnungsnummer` | Text | Zeichnungsnummer / Drawing number |
| Produktion | `items.item` | `aenderungsstand` | Text | Änderungsstand / Revision |
| Produktion | `items.item` | `werkstoff` | Select (`custom.werkstoff`) | Werkstoff / Material |
| Gastronomie | `items.item` | `allergene` | MultiSelect (`custom.allergen`) | Allergene / Allergens |
| Gastronomie | `items.item` | `lagerung` | Select (`custom.lagerung`) | Lagerung / Storage |
| Gastronomie | `items.item` | `pfand` | Bool | Pfandartikel / Deposit item |
| Großhandel | `contacts.contact` | `lieferbedingung` | Select (`custom.lieferbedingung`) | Lieferbedingung / Delivery terms |
| Großhandel | `contacts.contact` | `mindestbestellwert` | Number | Mindestbestellwert netto / Minimum order value (net) |
| Großhandel | `contacts.contact` | `aussendienst` | Text | Betreuung im Außendienst / Sales representative |

Beispieldaten (alles erfunden, Domain nur `.example`, Beträge relativ zu `Today`):

- **Regalwerk Süd GmbH** (Produktion): Erzeugnis „Schwerlastregal SR-200" mit Stückliste aus Regalständer 2000 mm, Fachboden
  1000 mm und Schraubenset M8 (Namen aus `tests/e2e/demo/seed-api.js`, Branch `gen2`); ein fertiggemeldeter und ein überfälliger
  Fertigungsauftrag; eine Komponente unter Meldebestand.
- **Café Elbblick GmbH** (Gastronomie): zehn Artikel in den Kategorien Speisen (`restaurant-food`) und Getränke (`standard`) mit
  Allergenen; zwei Chargen mit Haltbarkeit, eine davon läuft in zwei Tagen ab; eine Kassenschicht mit fünf Bons, darunter einer
  mit Speise und Getränk; die Kasse ohne Signatur (siehe Hinweise).
- **Audiovertrieb Süd GmbH** (Großhandel): zwei Preislisten („Fachhandel", „Großkunde"), Klangwerk HiFi GmbH als Kunde mit
  Kreditlimit, ein Kunde in Österreich mit erfundener, formal plausibler USt-IdNr. und einer Rechnung als innergemeinschaftliche
  Lieferung, Artikel mit Verpackungseinheit und Lagerplatz.

## Nicht im Umfang

- Format, Seite „Module", Anwenden, Begriffe: K-06. Die Module: E-08, E-10, E-15, E-02.
- TSE, DSFinV-K und Meldung der Kasse: X-05. Rezepturen, Tischplan, Bestellungen am Tisch: kein Paket im Plan (E-08 nennt Rezepturen
  nur als Abgrenzung). Kalkulation, mehrstufige Disposition, Maschinenbelegung: kein Paket im Plan.
- EDI (EDIFACT, Peppol), Streckengeschäft, Provisionen im Außendienst, weitere Branchen (Vermietung, Vereine): kein Paket im Plan.

## Fertig, wenn

- [x] `EditionFileTests.Every_edition_file_is_valid` (K-06) nimmt alle drei Dateien an; je Datei der Test
      `Every_module_list_record_type_range_setting_and_tile_named_exists` (nur empfohlene Module dürfen fehlen).
- [x] Je Vorlage `Applying_switches_on_and_never_off_and_twice_changes_nothing` und ein Menütest: Produktion zeigt den Bereich
      „Fertigung" mit Fertigungsaufträgen und Stücklisten nach dem Verkauf; Gastronomie zeigt „Gäste", „Speisen & Getränke", „Kasse"
      und in einer neu angelegten Firma (vor der Branche ohne Module, K-22) keine Einträge „Angebote" und „Aufträge"; Großhandel zeigt „Preislisten"
      (prüfen: Einträge aus den Manifesten von E-08, E-10 und E-15).
- [x] Test `Gastronomie_a_new_item_is_gross_and_restaurant_food_and_a_drink_is_standard`: mit Leistungsdatum ab 01.01.2026 rechnet
      die Steuer-Engine für die Speise 7 % und für das Getränk 19 %; ein Bon mit beiden weist zwei Steuerzeilen aus.
- [x] Test `Gastronomie_an_expired_batch_cannot_be_sold_and_three_days_before_it_shows_on_the_home_page`.
- [x] Test `Produktion_completing_an_order_books_components_out_and_the_product_in_with_the_edition_settings`.
- [x] Test `Grosshandel_the_customer_of_a_price_list_gets_its_price_and_an_eu_customer_gets_the_intra_eu_case`.
- [x] Test `The_three_demo_companies_exist_side_by_side_and_do_not_see_each_other` (`--demo` zweimal: kein Unterschied).
- [ ] Die Seite „Module" zeigt sechs Branchen in der Reihenfolge des Mockups und „Eigene Auswahl" zuletzt. (Fünf stimmen; Handel fehlt bis B-01.)
- [x] Ende zu Ende (Playwright, Rahmen aus F-06): je Vorlage neue Firma mit dieser Branche anlegen (K-22), ein typischer Schritt (Fertigungsauftrag
      anlegen; Bon kassieren; Preisliste zuweisen); Bild von „Heute" je Vorlage bei 1360 px; 390 px ohne Querscrollen.
- [x] Namen und Kurztexte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- **Entscheidung des Inhabers** (README, Entscheidung 7): Diese drei Branchen kommen nach Handel, Dienstleistung und Handwerk.
- Gastronomie und Kasse: Ohne TSE (X-05) darf die Kasse in Deutschland nicht im echten Betrieb laufen (E-10). Die Vorschau der
  Vorlage und die Seite „Module" sagen das, solange `pos.signed` fehlt; die Beispielfirma ist ausdrücklich eine Vorführung.
- Rechtliches: Belegt ist im Bericht 09 nur „Speisen 7 % seit 01.01.2026, Getränke 19 %". Ob eine einzelne Leistung als Speise
  gilt (Außer-Haus-Verkauf, Kombiangebote), entscheidet die Vorlage nicht; der Artikel trägt die Satzklasse, der Betrieb wählt sie.
- `sales` steht bei der Gastronomie nur als Empfehlung, obwohl es ein Kernmodul ist: Ein Café braucht keine Aufträge. In einer
  bestehenden Firma bleibt es an; ausschalten kann es nur ein Mensch. „Gäste" gilt nur in der Oberfläche, die API sagt `contacts`.
- Die Beispielfirmen heißen wie Geschäftspartner von Klangwerk (Audiovertrieb Süd, Café Elbblick), sind aber eigene Firmen der
  Installation und teilen keine Daten.

## Umsetzung

`src/MatBiz.Kernel/Editions/produktion.json`, `gastronomie.json`, `grosshandel.json`; Beispielfirmen `src/MatBiz.Web/Demo/ProduktionDemo.cs`,
`GastronomieDemo.cs`, `GrosshandelDemo.cs` mit dem gemeinsamen Teil `IndustryDemo.cs`; Tests `tests/MatBiz.Tests/Editions/EditionProduktionTests.cs`,
`EditionGastronomieTests.cs`, `EditionGrosshandelTests.cs`; Ablauf `tests/e2e/flows/93-branchen.mjs`. MatBiz.Domain unverändert, in
MatBiz.Contracts kommt nur `EditionChangeKind.Keep` dazu.

### Allgemeine Erweiterungen

- **Branche wechseln:** Was die bisherige Branche gesetzt und seither niemand geändert hat, weicht der neuen (`Set`): Einstellungen, wenn der
  gespeicherte Wert der ihrer Datei ist, und die Startseite, wenn sie noch genau deren Kacheln in deren Reihenfolge zeigt. Alles andere ist
  Eigenes der Firma und bleibt; die Vorschau zeigt dann ihren Wert mit „bleibt“ (`Keep`), „schon da“ heißt nur noch „gleich“. Nummernmuster
  ändern sich nie von selbst, sagen aber ebenso „bleibt“. Vorhandene Artikel behalten Satzklasse und Preisart. Produktion und Großhandel nennen
  `items.defaultRateClass` darum selbst.
- **Vorschau des Menüs** spricht mit den Wörtern der gezeigten Branche und nennt auch Einträge, die in ihren alten Bereich zurückgehen.
- **`menu.move`** (Bereich → Einträge): Einträge, die in einem anderen Bereich stehen als ihr Modul. Das Modul `production` gehört zum Bereich
  „Ware“; ohne `move` bliebe „Fertigung“ leer. Gilt wie `areaOrder` und `first`, solange die Branche die der Firma ist.
- **`items.defaultRateClass`** bietet auch „Speisen in der Gastronomie“ an. Die Satzklasse gab es, die Einstellung kannte sie nicht. Ein Land
  ohne diese Klasse nimmt wie bisher den Normalsatz.
- **Hinweis zur Kasse:** Die Vorschau einer Branche mit Kasse und die Kachel „Kasse“ auf der Seite „Module“ sagen „Nur zum Üben …“, solange
  niemand signiert (`SaleService.IsPracticeAsync`); die Auswahl der Branche einer neuen Firma sagt es auch
  (`TillPractice`). Mit X-05 verschwindet der Satz von selbst.
- **`EditionTestBase`**: die Helfer, die B-02 und B-03 je für sich hatten, stehen einmal; alle fünf Testklassen erben davon.

### Abweichungen vom Umfang

- **Zeichen:** `utensils` und `boxes` gibt es im Symbolsatz nicht; `layers` trägt schon „Eigene Auswahl“. Jede Branche trägt das Zeichen ihres
  Moduls: `wrench` (Fertigung), `grid` (Kasse), `box` (Lager).
- **`invoicing.paymentTermDays`** gibt es nicht. Die Kunden der Beispielfirma haben 30 Tage am Kontakt; eine neue Firma beginnt mit 14 Tagen.
- **Abschnitt `tax`** fehlt: `TaxEditionStep` kennt nur Zeitraum und Steuerfälle, an beidem ändern die drei nichts.
- **Heute:** Eine Kachel „unter Meldebestand“ gibt es nicht, die Zahl steht unter `stock.value`. Bei der Produktion ist
  `invoicing.receivables` die vierte Kachel.
- **„Rechnungsumsatz“ in der Gastronomie:** `reports.revenue` und das Diagramm zählen nur Rechnungen, keine Bons. Neben „Kasse heute“ hieße
  „Umsatz“ etwas Falsches, darum heißen beide dort „Rechnungsumsatz“.
- **„Gäste“:** Alle Texte der Module, die „Kunde“ sagen, haben den Begriff, sonst stünden zwei Wörter auf einer Seite. „Kundennummer“ und die
  gedruckten Belege bleiben.
- **`channels`** ist empfohlen, das Modul gibt es noch nicht; die Vorschau nennt es „nicht verfügbar“.
- **Seite „Module“:** Sie zeigt fünf Branchen und „Eigene Auswahl“ zuletzt. Die sechste, Handel (B-01), gibt es hier noch nicht; sie kommt mit
  `order` 1 nach vorn.
- **Einheiten:** `items.unit` hat „Rolle“, „Paket“ und „Stück“ schon; nur die genannten kommen dazu.

### Allergene

Die 14 Werte stehen in der Reihenfolge von Anhang II der Verordnung (EU) Nr. 1169/2011, jeweils mit dem führenden Namen des Eintrags. Geprüft
am 30.12.2026: englisch gegen legislation.gov.uk (Anhang II), deutsch gegen die Wiedergabe des Anhangs beim Bundesministerium für Ernährung
(„Allergenkennzeichnung“); EUR-Lex gab keinen Text heraus. Die Ausnahmen des Anhangs stehen nicht in der Liste.

### Beispielfirmen

- **Regalwerk Süd GmbH:** zehn Regale heute fertig (`FA-00001`), acht überfällig (`FA-00002`); Baumarkt Lindner wartet auf zwanzig, zwölf
  liegen da. Von den Schraubensets sind vier da, der
  Meldebestand ist zehn, die Lieferung ist seit gestern fällig und steht unter „Zu erledigen“.
- **Café Elbblick GmbH:** Käsekuchen `KK-118` läuft in zwei Tagen ab, der nächste kommt heute. Fünf Bons, alle als Übungsbons ohne Signatur wie bei
  Klangwerk (E-10). Die Schicht bleibt offen.
- **Audiovertrieb Süd GmbH:** Listen „Fachhandel“ (10 %) und „Großkunde“ (18 %) nach Preisgruppe, Klangwerk im Limit, Hörraum Isar darüber und im
  Verzug, Wien als innergemeinschaftliche Lieferung.
- **USt-IdNrn. aller Beispieldaten** haben die richtige Form und eine falsche Prüfziffer (`SampleVatIdTests`), auch die von Klangwerk.
- „Zu erledigen“ füllt sich 20 Sekunden nach dem Start der App und dann stündlich (K-17). Werden Beispieldaten daneben angelegt, steht dort bis dahin
  nichts, obwohl die Kacheln schon Überfälliges zählen.
- Der Bestand ist jeweils nach der letzten Rechnung gezählt: Eine Rechnung ohne Lieferschein bucht kein Lager.

### Offen, nicht Teil dieses Pakets

- Nennt die neue Branche eine Einstellung nicht, bleibt der Wert der alten: `items.defaultKind` (Dienstleistung), `tracking.warnDays`,
  `tracking.blockExpired` und `pos.askCustomer` (Gastronomie). Nach „Eigene Auswahl“ gilt jeder Wert als eigener der Firma.
- „Zu erledigen“ kennt keine Punkte für überfällige Fertigungsaufträge, Artikel unter Meldebestand, bald ablaufende Chargen und Kunden über dem
  Kreditlimit; nur die Kacheln zeigen sie.
- Bons im Umsatz (`reports`) und in der Umsatzsteuer (`tax`).
- E-Rechnung: Karton, Palette, VE, Portion, Glas, Flasche, Kiste und Fass gehen als „Stück“ (C62) hinaus.
- „Neuer Artikel“ heißt in der Gastronomie weiter so.
- `StockReader` (W-01) merkt sich die Lagerorte je Scope: Liest jemand Bestände, bevor die erste Buchung den ersten Lagerort anlegt, kennt
  derselbe Scope ihn danach nicht, und `production.requireComponents` meldet fehlende Teile. Eine Seite je Anfrage ist davon nicht betroffen.
