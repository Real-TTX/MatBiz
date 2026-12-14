---
id: B-01
title: Branche Handel
phase: B
lane: server
repo: MatBiz
size: S
depends: [K-06, E-01, E-02, E-03]
status: offen
---

# B-01 · Branche Handel

## Ziel

Die Vorlage „Handel" (Laden, Online-Shop, Gebrauchtware) liegt als Datei `handel.json` vor. Wer sie auf eine Firma anwendet, bekommt
das Menü, die Kacheln und die Nummern der Mockups: Kernmodule an, dazu Vertriebskanäle, Gebrauchtware und Serien & Chargen, passende
Wertelisten und Felder. Die Beispielfirma „Klangwerk HiFi GmbH" nutzt genau diese Vorlage. Das Paket ist ein Datenpaket: kein neuer
Dienst, keine neue Seite, nur die Datei, ihre Beispieldaten und die Tests, die sie festhalten.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 4.4 und 4.5; Mockups `docs/rebuild/mockups/01-heute.html` (Menü, Kacheln, Nummern,
  Artikel und Kunden der Beispielfirma) und `02-module.html` (welche Schalter nach „Handel" an sind, was „empfohlen" heißt).
- Paket K-06: Format der Datei (Kopf `id`, `version`, `icon`, `order`, `sample`; Abschnitte `modules`, `terms`, `menu`, `lookups`,
  `fields`, `settings`, `numbers`, `home`, `tax`, `templates`), `EditionRules`, „Anwenden" (schaltet ein, legt an, schaltet nie aus,
  überschreibt nichts, was die Firma gesetzt hat). **Weicht K-06 im Aufbau ab, gilt K-06; der Inhalt unten bleibt.**
- Pakete E-01 (`used`, Werteliste `used.condition`, Steuerfall `margin`), E-02 (`tracking`), E-03 (`channels`), V-01 (Menü „Kunden"
  und „Lieferanten", Wertelisten `contacts.group`, `contacts.source`, Nummernkreis `contacts.contact`), V-02 (Menü „Artikel",
  Werteliste `items.unit`, Nummernkreise `items.goods` und `items.service`, Einstellungen `items.priceMode`,
  `items.defaultRateClass`; Hersteller, Herstellernummer und GTIN sind dort echte Felder), V-03 (Steuerfälle, Satzklassen), W-05
  (Kacheln `reports.revenue`, `reports.revenueByMonth`), K-18 (`IHomeLayout`), F-06 (`IDemoData`, `DemoContext.Klangwerk`).
- Branch `gen2`: `docs/EINRICHTUNG-HANDEL.md` (wie der HiFi-Handel eingerichtet wurde), `tests/e2e/demo/seed-api.js` (Artikel wie
  „TD 160 Super Plattenspieler", „2270 Stereo-Receiver", „Emit 20 Kompaktlautsprecher (Paar)", „Tonabnehmer MM-95").

## Umfang

1. Datei `src/MatBiz.Kernel/Editions/handel.json` mit dem Inhalt unten; Name und Kurztext als `editions.handel.Name` („Handel" /
   „Retail") und `editions.handel.Text` („Laden, Online-Shop, Gebrauchtware" / „Shop, online shop, used goods") in `editions.*.json`.
2. `HandelDemo : IDemoData` (Ordnung nach den Seedern der Module): wendet die Vorlage über `EditionService.ApplyAsync("handel")` auf
   Klangwerk an und ergänzt, was nur der Handel hat (Beispieldaten unten), über die öffentlichen Dienste; legt nur an, was fehlt.
3. Tests `EditionHandelTests` (Liste unter „Fertig, wenn") und der Ende-zu-Ende-Schritt `tests/e2e/flows/<nn>-edition-handel.mjs`.

### Daten: Inhalt von `handel.json`

Kopf: `id` `handel`, `version` 1, `icon` `store` (prüfen: Name im Symbolsatz von MatUi), `order` 1, `sample` `klangwerk`.

| Abschnitt | Inhalt |
|---|---|
| `modules.on` | `contacts`, `items`, `sales`, `invoicing`, `payments`, `tax`, `stock`, `purchasing`, `reports`, `channels`, `used`, `tracking` |
| `modules.recommended` | `pos` (Kasse), `bank`; auf der Seite „Module" unter „Für Handel empfohlen", aus, bis jemand einschaltet |
| `terms` | leer: Die Begriffe des Kerns („Kunden", „Artikel", „Aufträge") sind die des Handels |
| `menu.areaOrder` | Verkauf, Ware, Finanzen, Betrieb |
| `lookups`, `fields` | siehe Listen unten |
| `numbers` | `items.goods` `A-{NNNNN}`, `items.service` `L-{NNNNN}`, `contacts.contact` `K-{NNNNN}`, `sales.quote` `AN-{YYYY}-{NNNN}`, `sales.order` `AU-{YYYY}-{NNNN}`, `invoicing.invoice` `RE-{YYYY}-{NNNN}`, `invoicing.creditNote` `GS-{YYYY}-{NNNN}`, `sales.delivery` `LS-{YYYY}-{NNNN}`, `purchasing.order` `B-{YYYY}-{NNNN}`, `purchasing.invoice` `ER-{YYYY}-{NNNN}` (Schlüssel der Kreise aus V-06, V-09, W-02, W-03, W-04; `used.voucher` behält sein Muster aus E-01) |
| `home` | `reports.revenue`, offene Forderungen, offene Angebote, Lagerwert (vier Kennzahlen); dann `reports.revenueByMonth` (breit), „Zu erledigen", letzte Belege, unter Meldebestand; danach Bestellungen aus Kanälen und „Läuft bald ab" (prüfen: Kachel-Ids in V-10, V-06, W-01, V-09, E-03, E-02) |
| `settings` | `items.priceMode` = `Gross` (Verkauf an Verbraucher), `items.defaultRateClass` = `standard`, `stock.issueOn` = `delivery` (Abbuchen mit dem Lieferschein, W-02), `tracking.warnDays` = 30, `used.requireVoucher` = an |
| `tax` | Land `DE`, Vorgabe Steuerfall `taxable`; `margin` (§ 25a) nur je Position über `used`; Fernverkauf `oss` aus, bis die Firma es einschaltet. Angewendet über die Einstellungen `items.priceMode` und `items.defaultRateClass` (oben) und den `TaxEditionStep : IEditionStep` aus S-01 |

Wertelisten (`lookups`; Schlüssel klein, Bezeichnung deutsch / englisch; vorhandene Werte bleiben, es wird nur ergänzt):

- `contacts.group`: `endkunde` Endkunde / Consumer, `stammkunde` Stammkunde / Regular, `gewerbe` Gewerbe / Business, `haendler`
  Händler / Reseller, `online` Online-Kunde / Online customer.
- `contacts.source`: `laden` Laden / Shop, `online-shop` Online-Shop, `ebay` eBay, `kleinanzeigen` Kleinanzeigen, `empfehlung`
  Empfehlung / Referral, `messe` Messe / Fair.
- `items.unit`: `paar` Paar / Pair, `set` Set (Stück, m, Rolle und Paket bringt V-02 mit).
- Eigene Liste `custom.versandart`: `abholung` Abholung / Pickup, `paket` Paket / Parcel, `sperrgut` Sperrgut / Bulky, `spedition`
  Spedition / Freight.

Eigene Felder (`fields`; Art nach K-10):

| Datensatz | Schlüssel | Art | Bezeichnung de / en | Abschnitt |
|---|---|---|---|---|
| `items.item` | `garantie-monate` | Number | Garantie in Monaten / Warranty in months | Handel |
| `items.item` | `lieferumfang` | LongText | Lieferumfang / Scope of delivery | Handel |
| `contacts.contact` | `newsletter` | Bool | Newsletter erlaubt / Newsletter allowed | Handel |
| `contacts.contact` | `kundenkarte` | Text | Kundenkarte / Loyalty card | Handel |
| `sales.order` | `versandart` | Select (`custom.versandart`) | Versandart / Shipping method | Versand |
| `sales.order` | `sendungsnummer` | Text | Sendungsnummer / Tracking number | Versand |

Beispieldaten (`HandelDemo`, alles erfunden, Domain nur `.example`; was die Seeder der Module schon anlegen, wird nicht doppelt angelegt):

- Lagerorte Hauptlager, Außenlager, Werkstatt (F-06). Kunden: Hotel Hafenblick KG, Studio Nordlicht, Café Elbblick, Praxis Dr.
  Albers (Gruppe Gewerbe), Thomas Brandt (Endkunde, Newsletter erlaubt). Lieferanten: Audiovertrieb Süd, Stadtwerke.
- Artikel mit Meldebestand wie im Mockup: `A-00214` Lautsprecherkabel 2×2,5 mm² (50 m) 2 von 10, `A-00087` Phono-Vorverstärker PV-20
  2 von 5, `A-00301` Plattenspieler-Riemen Typ B 10 von 20 (Werkstatt), `A-00156` Netzleiste 8-fach, geschirmt 4 von 6; dazu
  Tonabnehmer MM-95 und Emit 20 Kompaktlautsprecher (Paar) mit Garantie und Lieferumfang.
- Gebrauchtware: „TD 160 Super Plattenspieler" und „2270 Stereo-Receiver" als Einzelstücke mit Zustand `gebraucht`, Ankaufbeleg und
  Seriennummer; eine Rechnung über eines davon mit dem Steuerfall `margin`.
- Ein Artikel in einem Vertriebskanal als Entwurf eines Angebots (kein Aufruf nach außen; prüfen: Testkanal aus E-03).
- Ein Auftrag mit Versandart „Paket" und Sendungsnummer.

## Nicht im Umfang

- Format, Seite „Module", Anwenden und Begriffe: K-06. Die Module selbst: E-01, E-02, E-03 und die Kernmodule.
- Kasse (E-10) und Bank (E-06): nur als Empfehlung genannt. Preislisten und Lagerplätze: Branche Großhandel (B-04).
- Kacheln, Seeder und Nummernkreise der Module: bei den Modulen. Dieses Paket ordnet und ergänzt nur.
- Belegvorlagen (Abschnitt `templates`, Designs der PDF): V-07; die Vorlage nennt keine eigene.

## Fertig, wenn

- [ ] `EditionFileTests.Every_edition_file_is_valid` (K-06) nimmt `handel.json` an; dazu der eigene Test
      `Every_module_list_record_type_range_setting_and_tile_named_exists` gegen Register und Manifeste (nur `pos` und `bank` dürfen fehlen).
- [ ] Test `Applying_to_an_empty_company_gives_the_menu_of_the_mockup`: Heute, Aufgaben; Verkauf: Kunden, Angebote, Aufträge,
      Rechnungen; Ware: Artikel, Lager, Einkauf, Vertriebskanäle; Finanzen: Zahlungen, Steuer, Auswertungen; Fuß: Module,
      Verbindungen, Einstellungen (prüfen: wo „Lieferanten" aus V-01 steht; das Mockup zeigt den Eintrag nicht).
- [ ] Test `Applying_switches_on_and_never_off_and_twice_changes_nothing` (ein vorher eingeschaltetes Modul `projects` bleibt an; ein
      von der Firma umbenannter Wert einer Werteliste bleibt umbenannt; keine doppelten Felder).
- [ ] Test `The_numbers_of_the_mockup_come_out`: erste Rechnung des Jahres `RE-2026-0001`, Ware `A-00001`, Bestellung `B-2026-0001`.
- [ ] Test `The_home_page_shows_the_four_figures_in_the_order_of_the_mockup`; die Seite „Module" zeigt „Für Handel empfohlen" mit
      Kasse und Bank und drei eingeschaltete Erweiterungen.
- [ ] Test `A_new_item_takes_its_price_as_gross_and_the_standard_rate` (Einstellungen der Vorlage wirken im Formular und in der API).
- [ ] Test `The_demo_company_has_a_used_item_sold_under_the_margin_scheme_and_a_serial_number` (`--demo` zweimal: kein Unterschied).
- [ ] Ende zu Ende (Playwright, Rahmen aus F-06): neue Firma anlegen und dabei „Handel" wählen (K-22), Vorschau lesen; Menü und Startseite wie
      oben; Bild von „Heute" und „Module" bei 1360 px neben den Mockups abgelegt; 390 px ohne Querscrollen.
- [ ] Namen und Kurztexte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- **Entscheidung des Inhabers** (README, Entscheidung 7): Handel ist die erste Branche; der Plan rechnet damit.
- Das Mockup „Module" zeigt „9 von 10" Kernmodulen an, weil „Dokumente" aus ist. Das Modul `documents` kommt aus V-13; Handel nennt
  es nicht in `modules.on`, die Seite zeigt also die Kernmodule der Branche eingeschaltet und „Dokumente" aus. Der Test zählt die
  eingeschalteten Module, nicht die Gesamtzahl.
- Die Branche wird beim Anlegen einer Firma gewählt (K-22) und schaltet genau die Module aus `modules.on` ein; eine neue Firma hat
  vorher keine Module. Beispieldaten entstehen nur über `--demo` (F-06, K-06), als eigene Demofirma. `sample` im Kopf ist ein Vermerk;
  in eine echte Firma kommen nie Beispieldaten.
- Rechtliches: § 25a verlangt den Einkaufspreis je Stück und weist keine Steuer aus (Bericht 09, dort als ungeprüft markiert). Die
  Vorlage schaltet das Modul nur ein; Regeln und Hinweistext liegen in E-01 und V-03.
- Eigene Felder steuern nie Logik. Was eine Regel braucht (Zustand, Einzelstück, Seriennummer), ist ein echtes Feld der Erweiterung.
