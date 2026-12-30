---
id: B-03
title: Branche Handwerk
phase: B
lane: server
repo: MatBiz
size: S
depends: [K-06, E-05, E-07]
status: fertig
---

# B-03 · Branche Handwerk

## Ziel

Die Vorlage „Handwerk" (Elektro, Sanitär, Ausbau) liegt als Datei `handwerk.json` vor. Wer sie anwendet, bekommt dieselbe Software
mit anderem Gesicht, wie im Mockup: der Bereich „Baustellen" mit Baustellen, Aufmaß und Zeiten direkt unter dem Verkauf, Einheiten und
Felder des Baus, Kacheln „Laufende Baustellen" und „Stunden diese Woche", Preise netto. Die Beispielfirma „Elektro Brandt GmbH" zeigt
sie. Das Paket ist ein Datenpaket: die Datei, ihre Beispieldaten und die Tests; kein `if` im Code.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 4.4, 4.5 und 5.3; Mockup `docs/rebuild/mockups/11-branche-handwerk.html` (Menü, vier
  Kennzahlen, Karten „Baustellen", „Zu erledigen", „Diese Woche", „Hinweis", Namen und Nummern der Beispielfirma) und
  `02-module.html` (Karte „Handwerk: Aufmaß, Baustellen, § 13b").
- `docs/rebuild/research/09-erp-markt-und-recht.md`, Abschnitt 2 (§ 13b, § 14 Abs. 4; beides dort als ungeprüft markiert) und
  Abschnitt 3 (Handwerk: Aufmaß, Abschlags- und Schlussrechnung mit Einbehalt, § 13b mit Bescheinigung nach § 48b, Lohnanteil für
  § 35a; als Einschätzung markiert).
- Paket K-06: Format der Datei, `menu.areaOrder`, `terms` als Textschlüssel je Sprache, „Anwenden"; Paket K-11, Hinweis zum Bereich
  „Baustellen" (kein fünfter Bereich, sondern „Betrieb" mit Begriff und Reihenfolge der Branche). **Weicht K-06 im Aufbau ab, gilt
  K-06; der Inhalt unten bleibt.** Paket B-01 als Muster für Aufbau, Tests und Seeder.
- Pakete E-07 (`site`: Bereich „Betrieb", Nummernkreis `site.site` mit `BV-{YYYY}-{NNN}`, Einstellungen `retentionPercent`,
  `defaultBasis`, `labourNote`, Kachel „Laufende Baustellen", Schalter „Auftraggeber ist selbst Bauunternehmen" und „Privatkunde" an
  der Baustelle), E-05 (`projects`: Menü „Projekte" und „Meine Zeiten", Kachel der Stunden), E-13 (`staff`), V-02 (`items.unit`,
  `items.priceMode`), V-03 (Steuerfall `reverse-charge` mit Hinweis und Code AE), K-18, F-06.

## Umfang

1. Datei `src/MatBiz.Kernel/Editions/handwerk.json` mit dem Inhalt unten; Name und Kurztext als `editions.handwerk.Name`
   („Handwerk" / „Trades") und `.Text` („Aufmaß, Baustellen, § 13b" / „Site measurement, building sites, reverse charge").
2. `HandwerkDemo : IDemoData` (nur mit `--demo`): legt die Beispielfirma „Elektro Brandt GmbH" als Demofirma mit dieser Branche an
   (K-02, K-22) und
   füllt sie über die öffentlichen Dienste der Module; legt nur an, was fehlt.
3. Tests `EditionHandwerkTests` und der Ende-zu-Ende-Schritt `tests/e2e/flows/<nn>-edition-handwerk.mjs`.

### Daten: Inhalt von `handwerk.json`

Kopf: `id` `handwerk`, `version` 1, `icon` `hard-hat` (prüfen: Name im Symbolsatz von MatUi, wie in E-07), `order` 3, `sample`
`elektro-brandt`.

| Abschnitt | Inhalt |
|---|---|
| `modules.on` | `contacts`, `items`, `sales`, `invoicing`, `payments`, `tax`, `stock`, `purchasing`, `reports`, `site`, `projects` |
| `modules.recommended` | `staff` (Einsatzplan, Urlaub), `service` (Wartung beim Kunden), `bank`, `assistant` |
| `terms` | Titel des Bereichs „Betrieb": „Baustellen" / „Sites"; Menüeintrag „Meine Zeiten" (E-05): „Zeiten" / „Time"; Titel und Menüeintrag des Moduls `items`: „Artikel & Leistungen" / „Items & services"; „Projekte" (E-05): „Bauvorhaben intern" / „Internal projects" (prüfen: Textschlüssel in K-11, E-05, E-07 und V-02) |
| `menu.areaOrder` | Verkauf, Betrieb, Ware, Finanzen |
| `lookups`, `fields` | siehe Listen unten |
| `numbers` | `site.site` `BV-{YYYY}-{NNN}`, `sales.quote` `AN-{YYYY}-{NNNN}`, `sales.order` `AU-{YYYY}-{NNNN}`, `invoicing.invoice` `RE-{YYYY}-{NNNN}`, `invoicing.creditNote` `GS-{YYYY}-{NNNN}`, `items.goods` `A-{NNNNN}`, `items.service` `L-{NNNNN}`, `contacts.contact` `K-{NNNNN}` |
| `home` | `reports.revenue`, offene Forderungen, laufende Baustellen, Stunden dieser Woche (vier Kennzahlen); dann Liste der Baustellen (breit), „Zu erledigen", `reports.revenueByMonth`, offene Angebote (prüfen: Kachel-Ids in V-10, E-07, E-05, V-06) |
| `settings` | `items.priceMode` = `Net`, `items.defaultRateClass` = `standard`, `site.defaultBasis` = `Measured`, `site.labourNote` = an, `site.retentionPercent` = 0 (Einbehalt vereinbart der Betrieb je Baustelle), `stock.issueOn` = `delivery`, `invoicing.paymentTermDays` = 14 |
| `tax` | Land `DE`, Vorgabe Steuerfall `taxable`. `reverse-charge` (§ 13b) schlägt E-07 je Baustelle vor, wenn der Auftraggeber selbst Bauunternehmen ist; die Vorlage setzt nichts an Kontakten. Angewendet über die Einstellungen `items.priceMode` und `items.defaultRateClass` (oben) und den `TaxEditionStep : IEditionStep` aus S-01 |

Wertelisten (`lookups`; vorhandene Werte bleiben, es wird nur ergänzt):

- `items.unit`: `m3` m³, `lfm` lfm / Running metre, `std` Std / Hour (prüfen: V-02 hat schon „Stunde"; dann entfällt `std`), `satz`
  Satz / Set, `psch` psch / Lump sum (prüfen: V-02 hat „Pauschale"), `to` t.
- `contacts.group`: `privat` Privatkunde / Private customer, `gewerbe` Gewerbe / Business, `bauunternehmen` Bauunternehmen /
  Building contractor, `hausverwaltung` Hausverwaltung / Property management, `oeffentlich` Öffentliche Hand / Public sector,
  `subunternehmer` Subunternehmer / Subcontractor.
- `contacts.source`: `empfehlung` Empfehlung / Referral, `ausschreibung` Ausschreibung / Tender, `architekt` Architekt / Architect,
  `stammkunde` Stammkunde / Regular, `notdienst` Notdienst / Emergency call.
- Eigene Liste `custom.gewerk`: `elektro` Elektro / Electrical, `sanitaer` Sanitär / Plumbing, `heizung` Heizung / Heating,
  `trockenbau` Trockenbau / Drywall, `maler` Maler / Painting, `tischler` Tischler / Joinery, `dach` Dach / Roofing.

Eigene Felder (`fields`):

| Datensatz | Schlüssel | Art | Bezeichnung de / en | Abschnitt |
|---|---|---|---|---|
| `site.site` (prüfen: Datensatzart in E-07) | `gewerk` | Select (`custom.gewerk`) | Gewerk / Trade | Baustelle |
| `site.site` | `bauleiter` | Text | Bauleitung vor Ort / Site manager | Baustelle |
| `site.site` | `zugang` | LongText | Zugang, Schlüssel, Ansprechpartner / Access and contact on site | Baustelle |
| `contacts.contact` | `freistellung-bis` | Date | Freistellungsbescheinigung § 48b gültig bis / Exemption certificate valid until | Bau |
| `contacts.contact` | `steuernummer-bau` | Text | Steuernummer auf der Bescheinigung / Tax number on the certificate | Bau |
| `sales.quote` | `ausfuehrung` | Text | Ausführungszeitraum / Execution period | Angebot |

Beispieldaten (`HandwerkDemo`, alles erfunden, Domain nur `.example`): Firma „Elektro Brandt GmbH", Hamburg, Regelbesteuerung.

- Kunden: Hansebau GmbH und Nordprojekt Bau GmbH (Gruppe Bauunternehmen), Hotel Hafenblick KG, Praxis Dr. Albers, Studio Nordlicht,
  Café Elbblick (Gewerbe), ein Privatkunde; Subunternehmer Trockenbau Wulf mit „Freistellung gültig bis" zum Jahresende.
- Leistungen und Material: Monteurstunde und Meisterstunde (Std), Leitung NYM-J 3×1,5 (m), Steckdose mit Montage (Stück),
  Unterverteilung (Stück), Wallbox 11 kW (Stück), Anfahrt (psch).
- Sechs Baustellen wie im Mockup, mit Auftragssumme und abgerechnetem Betrag: `BV-2026-014` Neubau Kita Sonnenweg (Hansebau, § 13b,
  92.000 €, 18.400 €, Aufmaß offen), `BV-2026-009` Sanierung Westflügel (42.000 €, 12.600 €, zweite Abschlagsrechnung als Entwurf),
  `BV-2026-007` Wohnanlage Elbterrassen (Nordprojekt, § 13b, 64.000 €, 51.200 €), `BV-2026-011` Praxisumbau (28.000 €, 21.000 €,
  Schlussrechnung offen), `BV-2026-016` Wallboxen Tiefgarage (16.800 €), `BV-2026-018` Beleuchtung Gastraum (9.600 €, Start im Januar).
  Die Jahre folgen `Today`, die Nummern dem Muster.
- Eine ausgestellte Abschlagsrechnung an Hansebau ohne Umsatzsteuer mit dem Hinweis der Steuerschuldnerschaft, eine an den
  Privatkunden mit ausgewiesenem Lohnanteil.
- Vier Personen (Jonas Petersen, Mehmet Arslan, Lea Hoffmann, Tim Schröder) mit Zeiten der laufenden Woche auf den Baustellen
  (`projects`, E-05); ist `staff` (E-13) vorhanden, auch als Beschäftigte, sonst entfällt dieser Teil ohne Fehler.

## Nicht im Umfang

- Format, Seite „Module", Anwenden, Begriffe und Reihenfolge der Bereiche: K-06 und K-11. Baustellen, Aufmaß, Abschlags- und
  Schlussrechnung, § 13b und Lohnanteil: E-07. Zeiten: E-05. Beschäftigte und Abwesenheiten: E-13.
- Die Karte „Diese Woche" (Einsatzplan je Person und Tag) und die Karte „Hinweis" des Mockups: Kein Modul im Plan liefert sie;
  als Paket mit `status: vorschlag` notieren, nicht hier nachbauen.
- Erinnerung „Bescheinigung § 48b läuft ab": Das Feld `freistellung-bis` hält nur das Datum. Die Erinnerung ist das Vorschlagspaket,
  das E-07 nennt, oder eine Regel in E-14.
- GAEB-Austausch (X83/X84), mobile Erfassung auf der Baustelle (X-02), Service & Wartung (E-09).

## Fertig, wenn

- [x] `EditionFileTests.Every_edition_file_is_valid` (K-06) nimmt `handwerk.json` an; der eigene Test
      `Every_module_list_record_type_range_setting_and_tile_named_exists` lässt nur fehlen, was der Plan später baut.
- [x] Test `Applying_gives_the_area_Baustellen_right_after_Verkauf`: Verkauf: Kunden, Angebote, Aufträge, Rechnungen; Baustellen:
      Baustellen, Aufmaß, Zeiten; Ware: Artikel & Leistungen, Lager, Einkauf; Finanzen: Zahlungen,
      Steuer, Auswertungen; kein Eintrag „Vertriebskanäle" (prüfen: der Eintrag „Projekte" aus E-05 steht zusätzlich im Bereich).
- [x] Test `The_terms_hold_for_this_company_only`: eine zweite Firma mit „Handel" liest weiter „Betrieb" und „Artikel"; englisch
      heißt der Bereich „Sites".
- [x] Test `Applying_switches_on_and_never_off_and_twice_changes_nothing`; eine neue Firma mit „Handwerk" hat genau die Module aus
      `modules.on`.
- [x] Test `The_first_site_of_the_year_is_BV_2026_001_and_prices_are_net`.
- [x] Test `The_home_page_starts_with_revenue_receivables_running_sites_and_hours`.
- [x] Test `The_demo_company_has_six_sites_and_an_invoice_under_reverse_charge_without_tax` (`--demo` zweimal: kein Unterschied).
- [x] Ende zu Ende (Playwright, Rahmen aus F-06): neue Firma anlegen und dabei „Handwerk" wählen (K-22), Baustelle anlegen; Bild von „Heute" bei 1360 px
      neben dem Mockup abgelegt; 390 px ohne Querscrollen.
- [x] Name und Kurztext deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- **Entscheidung des Inhabers** (README, Entscheidung 7): Handwerk gehört zu den ersten drei Branchen; der Plan rechnet damit.
- Das Mockup zeigt „Zeiten" im Menü und „Stunden diese Woche" als Kennzahl; beides kommt aus `projects` (E-05), das in `depends` steht.
- Ein Begriff benennt um, er blendet nichts aus. Den Eintrag „Projekte" aus E-05 zeigt das Mockup nicht; er bleibt mit dem Begriff
  oben stehen. Wer ihn nicht will, braucht eine Einstellung in E-05 (Vorschlag), keinen Sonderfall der Branche.
- Rechtliches: Die Vorlage trifft keine steuerliche Aussage und setzt keinen Kunden auf § 13b. Wortlaut der Hinweise, Einbehalt und
  Lohnanteil liegen in E-07 und V-03; der Bericht 09 führt § 13b, § 48b und § 35a ohne geprüfte Quelle. Je ein Beispiel prüft ein
  Steuerberater im Paket S-04, vor M3 (so verlangt es E-07).
- `site.retentionPercent` bleibt 0: Ein Einbehalt ist eine Vereinbarung im Vertrag, kein Wert, den eine Vorlage vorgeben sollte.

## Umsetzung

`src/MatBiz.Kernel/Editions/handwerk.json`, Beispielfirma `src/MatBiz.Web/Demo/HandwerkDemo.cs`, Tests
`tests/MatBiz.Tests/Editions/EditionHandwerkTests.cs`, Ablauf `tests/e2e/flows/92-handwerk.mjs`. MatBiz.Contracts und MatBiz.Domain
unverändert, MatBiz.Rendering 0.15.0.

### Drei allgemeine Erweiterungen

- **`menu.first`**: eine Liste von Einträgen (Textschlüssel), die in ihrem Bereich zuerst stehen, in dieser Reihenfolge. Ohne sie stünden
  Projekte und Zeiten (E-05) vor Baustellen und Aufmaß. Gilt wie `areaOrder`, solange die Branche die der Firma ist.
- **Einheiten in der E-Rechnung:** „Satz“ geht als SET hinaus, „Running metre“ wie „lfm“ als MTR; vorher als „Stück“ (C62).
- **`SiteBillingService.CatchUpAsync` ist öffentlich:** Der Seeder stellt Baustellenrechnungen aus, ohne dass die App die Ereignisse liefert;
  ohne den Aufruf hielte die Baustelle ihre Schlussrechnung für einen Entwurf und ließe sich nicht abschließen.

### Abweichungen vom Umfang

- **Zeichen:** `hard-hat` gibt es im Symbolsatz von MatUi nicht, die Branche trägt `ruler` wie das Modul `site`.
- **Einheiten:** `std` und `psch` entfallen, „Stunde“ und „Pauschale“ gibt es schon. **Herkunft:** `empfehlung` gibt es schon, `stammkunde`
  heißt dort „Bestandskunde“.
- **Feld `ausfuehrung` am Angebot** entfällt: Belege sind kein Ziel für eigene Felder.
- **`invoicing.paymentTermDays`** gibt es nicht. Die Vorgabe jeder Firma ist 14 Tage netto; der Test prüft die Fälligkeit.
- **Abschnitt `tax`** fehlt: `TaxEditionStep` kennt nur Zeitraum und Steuerfälle, an beidem ändert die Branche nichts.
- **Heute:** Eine Kachel „Stunden diese Woche“ gibt es nicht; an ihrer Stelle steht `projects.hours` („Offene Stunden“, noch nicht berechnet).
  Die breite Liste der Baustellen gibt es als Kachel auch nicht.
- **Begriff „Projekt“:** Nicht nur Titel und Menü, alle Texte von `projects` sagen „Bauvorhaben“ (englisch „internal project“), sonst stünden
  zwei Wörter auf einer Seite. `items.Module.Name` heißt schon „Artikel & Leistungen“.
- **Zweite Firma im Test der Begriffe:** „Dienstleistung“ statt „Handel“, B-01 gibt es hier noch nicht.
- **Beispielfirma:** sieben Baustellen. Sechs sind offen wie im Mockup, die siebte ist abgeschlossen: Den Lohnanteil weist nur die Rechnung
  einer Baustelle aus, also braucht der Privatkunde eine. Die Nummern laufen von `BV-<Jahr>-001` bis `-007` nach dem Eingang der Aufträge.
- **Stunden der Woche** liegen auf Bauvorhaben mit dem Namen der Baustelle: Eine Baustelle nimmt keine Stunden an. Sie sind nicht abrechenbar,
  weil nach Aufmaß abgerechnet wird; abrechenbar ist der Notdienst.
- **§ 13b in der Beispielfirma:** Bei beiden Bauunternehmen steht der Steuerfall am Kontakt. Die Branche selbst setzt niemanden auf § 13b.
- `staff` ist nur in der Beispielfirma eingeschaltet. Das Material dort führt keinen Bestand.

### Wechsel der Branche

`Another_industry_later_leaves_what_the_company_entered`: „Dienstleistung“ und danach wieder „Handwerk“ lassen Baustelle, Feldwerte, umbenannte
Listenwerte, Einstellungen, Nummernmuster und die eigene Anordnung von „Heute“ stehen; kein Modul geht aus.

### Offen, nicht Teil dieses Pakets

- Stunden direkt auf eine Baustelle buchen (heute doppelt: Baustelle und Bauvorhaben).
- Kacheln „Stunden diese Woche“ und „Baustellen“ (breit); Karten „Diese Woche“ und „Hinweis“ des Mockups.
- Eigene Felder an Belegen (Ausführungszeitraum).
- Unter „Artikel & Leistungen“ heißt der Knopf weiter „Neuer Artikel“, auch für eine Leistung.
- Der Steuerberater prüft § 13b, § 48b und § 35a in S-04; die Texte kommen aus E-07 und V-03.

### Für B-01 und B-04

- `menu.first` ordnet Einträge, `menu.without` blendet sie aus.
- `The_words_are_the_same_keys_in_both_languages_and_keep_their_placeholders` sucht auch Texte eines Moduls, die ein Begriff vergessen hat.
- Die Reihenfolge der Karten (`order`) steht in `CreationTests`, die Namen der Beispielfirmen in `DemoTests`.
