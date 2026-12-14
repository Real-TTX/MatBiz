---
id: B-04
title: Produktion, Gastronomie, Großhandel
phase: B
lane: server
repo: MatBiz
size: M
depends: [K-06, E-02, E-08, E-10, E-15]
status: offen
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
| Großhandel | `contacts.contact` | `mindestbestellwert` | Number | Mindestbestellwert netto / Minimum order value |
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

- [ ] `EditionFileTests.Every_edition_file_is_valid` (K-06) nimmt alle drei Dateien an; je Datei der Test
      `Every_module_list_record_type_range_setting_and_tile_named_exists` (nur empfohlene Module dürfen fehlen).
- [ ] Je Vorlage `Applying_switches_on_and_never_off_and_twice_changes_nothing` und ein Menütest: Produktion zeigt den Bereich
      „Fertigung" mit Fertigungsaufträgen und Stücklisten nach dem Verkauf; Gastronomie zeigt „Gäste", „Speisen & Getränke", „Kasse"
      und in einer neu angelegten Firma (vor der Branche ohne Module, K-22) keine Einträge „Angebote" und „Aufträge"; Großhandel zeigt „Preislisten"
      (prüfen: Einträge aus den Manifesten von E-08, E-10 und E-15).
- [ ] Test `Gastronomie_a_new_item_is_gross_and_restaurant_food_and_a_drink_is_standard`: mit Leistungsdatum ab 01.01.2026 rechnet
      die Steuer-Engine für die Speise 7 % und für das Getränk 19 %; ein Bon mit beiden weist zwei Steuerzeilen aus.
- [ ] Test `Gastronomie_an_expired_batch_cannot_be_sold_and_three_days_before_it_shows_on_the_home_page`.
- [ ] Test `Produktion_completing_an_order_books_components_out_and_the_product_in_with_the_edition_settings`.
- [ ] Test `Grosshandel_the_customer_of_a_price_list_gets_its_price_and_an_eu_customer_gets_the_intra_eu_case`.
- [ ] Test `The_three_demo_companies_exist_side_by_side_and_do_not_see_each_other` (`--demo` zweimal: kein Unterschied).
- [ ] Die Seite „Module" zeigt sechs Branchen in der Reihenfolge des Mockups und „Eigene Auswahl" zuletzt.
- [ ] Ende zu Ende (Playwright, Rahmen aus F-06): je Vorlage neue Firma mit dieser Branche anlegen (K-22), ein typischer Schritt (Fertigungsauftrag
      anlegen; Bon kassieren; Preisliste zuweisen); Bild von „Heute" je Vorlage bei 1360 px; 390 px ohne Querscrollen.
- [ ] Namen und Kurztexte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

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
