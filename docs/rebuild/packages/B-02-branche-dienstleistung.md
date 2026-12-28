---
id: B-02
title: Branche Dienstleistung
phase: B
lane: server
repo: MatBiz
size: S
depends: [K-06, E-04, E-05]
status: fertig
---

# B-02 · Branche Dienstleistung

## Ziel

Die Vorlage „Dienstleistung" (Agentur, Beratung, Freiberufler) liegt als Datei `dienstleistung.json` vor. Sie schaltet Projekte &
Zeiten und Abos ein, lässt das Lager aus, nennt Artikel „Leistungen" und bringt Einheiten, Felder und Kacheln für Arbeit nach Aufwand
mit. Eine kleine Beispielfirma zeigt die Vorlage im Einsatz. Das Paket ist ein Datenpaket: die Datei, ihre Beispieldaten und die Tests.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 4.2 (Schalten), 4.4 und 4.5; Mockup `docs/rebuild/mockups/02-module.html` (Kachel
  „Dienstleistung: Projekte, Zeiten, Abos"); `docs/rebuild/research/09-erp-markt-und-recht.md`, Abschnitt 3 (Dienstleister: Zeiten,
  Projekte und Budgets, Retainer und wiederkehrende Rechnungen, Auslagen; dort als ungeprüfte Einschätzung markiert).
- Paket K-06: Format der Datei (Kopf, Abschnitte, `EditionRules`), Ablauf „Anwenden", Punkt 5 (ein Kernmodul, das die Vorlage nicht
  nennt, bleibt, wie es ist). **Weicht K-06 im Aufbau ab, gilt K-06; der Inhalt unten bleibt.** Paket B-01 als Muster.
- Pakete E-05 (`projects`: Menü „Projekte" und „Meine Zeiten", Nummernkreis `projects.project` mit `P-{NNNNN}`, Einstellungen
  `hourlyRate`, `budgetWarnPercent`, `billingGrouping`, Kachel „Offene Stunden / Projekte über Budget"), E-04 (`subscriptions`:
  Einstellungen `autoIssueDefault`, `autoSendDefault`, `noticeDays`, Kachel „Wiederkehrender Umsatz je Monat"), V-01, V-02, V-03
  (Steuerfälle `taxable`, `eu-service`, `small-business`), W-04 (Eingangsrechnungen liegen im Modul `purchasing`), K-10, K-18, F-06.

## Umfang

1. Datei `src/MatBiz.Kernel/Editions/dienstleistung.json` mit dem Inhalt unten; Name und Kurztext als
   `editions.dienstleistung.Name` („Dienstleistung" / „Services") und `.Text` („Projekte, Zeiten, Abos" / „Projects, time,
   subscriptions") in `editions.*.json`.
2. `DienstleistungDemo : IDemoData` (nur mit `--demo`): legt die Beispielfirma als Demofirma mit dieser Branche an (K-02, K-22) und füllt sie
   über die öffentlichen Dienste der Module; legt nur an, was fehlt.
3. Tests `EditionDienstleistungTests` und der Ende-zu-Ende-Schritt `tests/e2e/flows/<nn>-edition-dienstleistung.mjs`.

### Daten: Inhalt von `dienstleistung.json`

Kopf: `id` `dienstleistung`, `version` 1, `icon` `briefcase`, `order` 2, `sample` `nordkurs`.

| Abschnitt | Inhalt |
|---|---|
| `modules.on` | `contacts`, `items`, `sales`, `invoicing`, `payments`, `tax`, `purchasing`, `reports`, `projects`, `subscriptions` |
| `modules.recommended` | `bank`, `automation`, `assistant`, `staff` |
| nicht genannt | `stock` und alle Erweiterungen, die Ware brauchen (`tracking`, `channels`, `used`, `production`, `pos`, `pricelists`, `rental`). Eine neue Firma hat vor der Wahl der Branche keine Module; nicht genannte bleiben deshalb aus. Die Vorlage schaltet nie etwas aus: Wird sie auf eine bestehende Firma mit Lager angewendet, bleibt das Lager an. |
| `terms` | Titel und Menüeintrag des Moduls `items`: „Leistungen" / „Services"; Titel des Bereichs „Ware": „Leistungen & Einkauf" / „Services & purchasing" (prüfen: Textschlüssel in V-02 und K-11, etwa `items.Title`; „Meine Zeiten" bleibt) |
| `menu.areaOrder` | Verkauf, Betrieb, Ware, Finanzen (Projekte und Zeiten stehen direkt unter dem Verkauf) |
| `lookups`, `fields` | siehe Listen unten |
| `numbers` | `sales.quote` `AN-{YYYY}-{NNNN}`, `sales.order` `AU-{YYYY}-{NNNN}`, `invoicing.invoice` `RE-{YYYY}-{NNNN}`, `invoicing.creditNote` `GS-{YYYY}-{NNNN}`, `projects.project` `P-{NNNNN}`, `contacts.contact` `K-{NNNNN}`, `items.service` `L-{NNNNN}` (Schlüssel der Kreise aus V-01, V-02, V-06, V-09, E-05) |
| `home` | `reports.revenue`, offene Forderungen, offene Stunden / Projekte über Budget, wiederkehrender Umsatz je Monat (vier Kennzahlen); dann `reports.revenueByMonth` (breit), „Zu erledigen", offene Angebote, letzte Belege (prüfen: Kachel-Ids in V-10, E-05, E-04, V-06, V-09) |
| `settings` | `items.priceMode` = `Net` (Geschäftskunden), `items.defaultRateClass` = `standard`, `projects.billingGrouping` = `PerPerson`, `projects.budgetWarnPercent` = 80, `subscriptions.autoIssueDefault` = an, `subscriptions.autoSendDefault` = aus, `invoicing.paymentTermDays` = 14 |
| `tax` | Land `DE`, Vorgabe Steuerfall `taxable`. `eu-service` schlägt die Steuer-Engine bei Unternehmern im EU-Ausland mit USt-IdNr. selbst vor. Kleinunternehmer (§ 19) ist eine Angabe der Firma (K-02), keine der Vorlage. Angewendet über die Einstellungen `items.priceMode` und `items.defaultRateClass` (oben) und den `TaxEditionStep : IEditionStep` aus S-01 |

Wertelisten (`lookups`; vorhandene Werte bleiben, es wird nur ergänzt):

- `items.unit`: `monat` Monat / Month, `km` km, `halbtag` halber Tag / Half day (Stunde, Tag, Pauschale und Stück bringt V-02 mit).
- `contacts.source`: `empfehlung` Empfehlung / Referral, `website` Website, `netzwerk` Netzwerk / Network, `ausschreibung`
  Ausschreibung / Tender, `bestandskunde` Bestandskunde / Existing customer.
- `contacts.group`: `einzelauftrag` Einzelauftrag / One-off, `rahmenvertrag` Rahmenvertrag / Framework contract, `retainer` Retainer,
  `partner` Partner.
- Eigene Liste `custom.taetigkeit`: `beratung` Beratung / Consulting, `konzept` Konzept / Concept, `umsetzung` Umsetzung /
  Implementation, `abstimmung` Abstimmung / Meeting, `reise` Reisezeit / Travel, `support` Support.

Eigene Felder (`fields`):

| Datensatz | Schlüssel | Art | Bezeichnung de / en | Abschnitt |
|---|---|---|---|---|
| `contacts.contact` | `bestellnummer-noetig` | Bool | Rechnung nur mit Bestellnummer / Invoice needs a purchase order number | Abrechnung |
| `contacts.contact` | `rechnungsweg` | Text | Rechnung geht an (Portal, Postfach) / Invoice goes to | Abrechnung |
| `projects.project` | `kundenreferenz` | Text | Bestellnummer des Kunden / Customer reference | Abrechnung |
| `projects.project` | `kostenstelle` | Text | Kostenstelle / Cost centre | Abrechnung |
| `sales.quote` | `gueltig-fuer` | Text | Leistungszeitraum im Angebot / Service period | Angebot |

Die Tätigkeit einer Zeitbuchung ist ein Feld von E-05. Prüfen: Nimmt E-05 dafür eine Werteliste, werden die Werte von
`custom.taetigkeit` in dessen Liste ergänzt und die eigene Liste entfällt.

Beispieldaten (`DienstleistungDemo`, alles erfunden, Domain nur `.example`): Firma „Nordkurs Beratung GmbH", Hamburg, mit Regelsteuer.

- Kunden: Hotel Hafenblick KG (Rahmenvertrag), Studio Nordlicht (Retainer), Praxis Dr. Albers (Einzelauftrag); ein Kunde in
  Österreich mit USt-IdNr. (erfundene, formal plausible Nummer), damit ein Beleg den Steuerfall `eu-service` zeigt.
- Leistungen: Beratung (Stunde, 120,00 € netto), Workshop (Tag, 960,00 €), Betreuung (Monat, 450,00 €), Reisekosten (km, 0,42 €;
  Betrag frei erfunden, keine steuerliche Aussage).
- Ein Projekt `P-00001` „Einführung Warenwirtschaft" mit Budget 80 Stunden, drei Meilensteinen und Zeiten zweier Personen in den
  letzten vier Wochen (relativ zu `Today`), davon ein Teil schon abgerechnet; ein zweites Projekt über 80 % des Budgets.
- Ein Abo „Betreuung monatlich" für Studio Nordlicht mit Vertrag (zwölf Monate, Verlängerung um zwölf, Kündigungsfrist 30 Tage) und
  zwei gelaufenen Rechnungen; ein offenes Angebot und eine überfällige Rechnung, damit „Zu erledigen" nicht leer ist.

## Nicht im Umfang

- Format, Seite „Module", Anwenden und Begriffe: K-06. Projekte & Zeiten: E-05. Abos: E-04.
- Auslagen und durchlaufende Posten als eigene Funktion, Abrechnung zum Festpreis nach Meilensteinen: keine Pakete im Plan (E-05
  nennt die zweite als Vorschlag). Zeiterfassung am Telefon: X-02.
- Personal, Urlaub und Arbeitszeiten: E-13 (nur als Empfehlung genannt). Aufgaben in MatDo: C-08.
- Kleinunternehmer-Regelung und ihre Grenzen: Angabe der Firma (K-02), Überwachung in S-01.

## Fertig, wenn

- [x] Test `The_file_is_valid_and_names_only_known_modules_lists_fields_ranges_and_tiles`.
- [x] Test `Applying_to_an_empty_company_leaves_stock_off_and_shows_the_service_menu`: Verkauf: Kunden, Angebote, Aufträge,
      Rechnungen, Abos; „Leistungen" statt „Artikel"; Einkauf; Betrieb: Projekte, Meine Zeiten; Finanzen: Zahlungen, Steuer,
      Auswertungen; kein Eintrag „Lager" (prüfen: Bereich und Reihenfolge der Einträge aus den Manifesten von E-04 und E-05).
- [x] Test `A_company_that_already_uses_stock_keeps_it_after_applying` und `Applying_twice_changes_nothing`.
- [x] Test `The_terms_say_Leistungen_in_german_and_Services_in_english` (Menü, Seitentitel, „Neu"-Menü).
- [x] Test `The_home_page_starts_with_revenue_receivables_open_hours_and_recurring_revenue`.
- [x] Test `The_demo_company_has_a_project_over_budget_a_running_subscription_and_an_eu_service_invoice` (`--demo` zweimal: kein
      Unterschied; die Rechnung an den Kunden in Österreich trägt den Hinweis der Steuerschuldnerschaft und keine Steuer).
- [x] Ende zu Ende (Playwright, Rahmen aus F-06): neue Firma anlegen und dabei „Dienstleistung" wählen (K-22), Zeit buchen, Projekt abrechnen; Bild von
      „Heute" bei 1360 px und 390 px ohne Querscrollen.
- [x] Name und Kurztext deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- **Entscheidung des Inhabers** (README, Entscheidung 7): Dienstleistung gehört zu den ersten drei Branchen; der Plan rechnet damit.
- Die Branche wird beim Anlegen einer Firma gewählt (K-22) und schaltet nur ein, was `modules.on` nennt; eine neue Firma hat vorher
  keine Module. Die Vorlage nennt `stock` nicht, also bleibt das Lager in einer neuen Firma aus; die Vorschau führt es unter „Von
  dieser Branche nicht gebraucht" (K-06). Einen eigenen Weg „Lager aus" gibt es nicht.
- `purchasing` bleibt an, obwohl es keine Ware gibt: Eingangsrechnungen (W-04) liegen in diesem Modul, und jeder Betrieb bekommt
  welche. Bestellungen und Wareneingang blendet das Modul ohne Lager selbst aus (`Uses`).
- Die Beispielfirma ist eine zweite Firma neben Klangwerk. Die Seeder der Module füllen nur Klangwerk (`DemoContext.Klangwerk`);
  dieser Seeder legt seine wenigen Datensätze deshalb selbst an und merkt sie über `Remember`.
- Rechtliches: Die Vorlage trifft keine steuerliche Aussage. Welche Leistung an wen wie besteuert wird, entscheidet die
  Steuer-Engine (V-03) aus Kontakt und Leistung; der Bericht 09 markiert § 13b und die Regeln für Leistungen ins Ausland als ungeprüft.

## Umsetzung

`src/MatBiz.Kernel/Editions/dienstleistung.json`, Beispielfirma `src/MatBiz.Web/Demo/DienstleistungDemo.cs`, Tests
`tests/MatBiz.Tests/Editions/EditionDienstleistungTests.cs`, Ablauf `tests/e2e/flows/89-dienstleistung.mjs`. MatBiz.Contracts 0.75.0
(nur `ItemDefaultsDto.Kind`), Domain unverändert.

### Drei allgemeine Erweiterungen

- **`menu.without`**: `{ "stock": ["sales.Menu.Deliveries", "purchasing.Menu.Receive"] }` lässt Einträge im Menü weg, solange das Modul aus
  ist und die Branche die der Firma ist. Nur das Menü: Seiten und Rechte bleiben, mit dem Modul sind die Einträge wieder da. Der Hinweis
  oben, das Modul blende sie ohne Lager selbst aus, stimmte nicht: W-02 und W-03 lassen beide mit Absicht auch ohne Lager zu.
- **Einstellung `items.defaultKind`** (Ware oder Leistung, Vorgabe Ware): womit das Formular eines neuen Artikels beginnt, samt Nummer und
  Einheit. Vorher begann es immer als Ware mit „Bestand führen“. Über die API bleibt ein Artikel ohne Angabe Ware.

- **Module einer Firma aus einem anderen Prozess** (`ModuleStateHandler`): Das Register der Module kannte nur Firmen, die beim Start da waren oder
  die der eigene Prozess schaltete. `--demo` neben der laufenden App machte Nordkurs, und die App zeigte dort Lager, Notizen und keine Projekte,
  bis zum Neustart. Jetzt liest sie den Stand neu, wenn `kernel.module.enabled` oder `.disabled` ankommt und nicht zu ihrem Register passt
  (Test `What_another_process_switched_is_read_when_its_event_arrives`). Vorher fiel es nicht auf, weil andere Beispielfirmen alle Kernmodule haben.

### Abweichungen vom Umfang

- Der Menüpunkt heißt „Meine Stunden“ (so nennt ihn E-04), nicht „Meine Zeiten“.
- Die Zeile einer Projektrechnung trägt „Std.“ aus den Texten von E-04, nicht die Einheit „Stunde“ der Leistung.

- `invoicing.paymentTermDays` gibt es nicht. Zahlungsziele stehen in `kernel.PaymentTerm`, die Vorgabe jeder neuen Firma ist 14 Tage netto;
  der Test prüft die Fälligkeit.
- Feld `gueltig-fuer` am Angebot entfällt: Belege sind kein Ziel für eigene Felder (nur Datensätze mit `.CustomFields(...)`).
- Kachel „letzte Belege“ entfällt: Es gibt keine.
- `contacts.source`: Empfehlung, Website und Bestandskunde bringt das Modul schon mit, ergänzt sind nur Netzwerk und Ausschreibung.
- `custom.taetigkeit`: Eine Zeitbuchung hat weder Werteliste noch eigene Felder. Damit die Liste einen Nutzen hat, gibt es am Projekt ein
  Auswahlfeld „Tätigkeit“.
- Abschnitt `tax` fehlt: `TaxEditionStep` kennt nur Zeitraum und Steuerfälle, die Branche ändert an beidem nichts.
- Zwei gelaufene Rechnungen des Abos: Eine Reihe holt Termine vor ihrem Start nie nach. Die erste Rechnung ist deshalb von Hand
  geschrieben (und bezahlt), das Abo geht aus ihr hervor, die zweite macht der Lauf von heute.
- Das zweite Projekt liegt über 100 % statt nur über 80 %, sonst zählt die Kachel es nicht als „über Budget“.
- Die zwei Personen haben Konten ohne Kennwort und sind nur Mitglied dieser Firma. Das Testkonto ist kein Mitglied, sonst verlöre es seine
  Vorgabefirma; als Administrator kommt es über den Umschalter hinein.

### Offen, nicht Teil dieses Pakets

- **Steuerfall von Hand (behoben am 28.12.2026, `SupplyCases`):** Eine von Hand geschriebene Rechnung an ein Unternehmen im EU-Ausland schlägt die innergemeinschaftliche Lieferung
  vor (`SituationAsync` ohne Angabe heißt Ware), auch wenn nur Leistungen darauf stehen. Abos und Projekte schlagen richtig `eu-service`
  vor. Bis das im Belegkern gelöst ist, trägt man den Steuerfall am Kontakt ein, wie es die Beispielfirma tut. Eigener Vorschlag: der
  Fall folgt der Art der Positionen.
- „halber Tag“ hat in der E-Rechnung keinen eigenen Code und geht als „Stück“ (C62) hinaus.
- Wählt man im Formular „Ware“, erscheint „Bestand führen“ auch ohne Lager.
- Am Auftrag gibt es weiter den Schritt zum Lieferschein, und „Nummernkreise“ nennt weiter alle Kreise, auch Ware, Lieferschein und Wareneingang.
- Die laufende App merkt sich die Branche einer Firma beim ersten Lesen. Läse sie genau zwischen dem letzten Modul und dem Ende des Anwendens in einem
  anderen Prozess, fehlten die Begriffe bis zum Neustart; gesehen wurde das nicht.

### Für B-01, B-03 und B-04

- **Was das Format kann:** `modules`, `terms` (jeder Schlüssel des Katalogs, auch Bereiche, Meldungen und Papiere), `menu.areaOrder`,
  `menu.without`, `lookups` (ergänzt nur), `fields` (Kontakte, Artikel, Projekte, Ablage, Service, Personal), `settings` (nur Ebene Firma),
  `numbers`, `home` (Kachel-Ids), `tax` (`period`, `cases`), `templates`. **Was es nicht kann:** Felder an Belegen, Zahlungsziele, einen
  Eintrag umordnen, etwas ausschalten.
- **Erst die Schlüssel prüfen:** Was es nicht gibt, ist kein Fehler der Datei, sondern still „noch nicht verfügbar“. Der Test
  `The_file_is_valid_and_names_only_known_modules_lists_fields_ranges_and_tiles` verlangt deshalb, dass die Vorschau nichts davon hat.
- **Test zum Abschreiben:** `EditionDienstleistungTests`. `No_page_of_the_daily_work_speaks_of_goods_or_the_stock` findet Wörter, die ein Begriff
  noch nicht ersetzt; bei B-03 und B-04 die Wörter und Seiten der Branche einsetzen.
- **Begriffe:** beide Sprachen mit denselben Schlüsseln und Platzhaltern. Einen Artikel umzubenennen heißt rund 60 Schlüssel (`items.*`,
  `doc.Line.*`, `reports.*`, `search.*`); die Liste hier ist die Vorlage. Der Einkauf sagt weiter „Artikel“.
- **Beispielfirma:** Seeder in `src/MatBiz.Web/Demo`, Ordnung nach allen Modulen, eigener Scope als `BizActor.System(<Firma>)`, eigene
  Schlüssel `company.<name>`, nie `DemoContext.CompanyId` ändern. Rechnungen in der Reihenfolge ihrer Daten. Danach den Namen in
  `DemoTests` und die Karte in `CreationTests` ergänzen.
- **Eine Rechnung braucht Stammdaten:** Eine neue Firma stellt erst aus, wenn Anschrift, Telefon, Steuernummer und Bankkonto da sind
  (E-Rechnung). Test und Ablauf füllen sie zuerst; der Ablauf 89 zeigt, wie.
- **Zahlen auf „Heute“** sammelt die App im Hintergrund: im Ablauf neu laden, bis sie da sind, im Test `ReportService.RebuildAsync()`.

### Wünsche für CLAUDE.md

- Im Absatz „A new industry (K-06)“: `menu.without`, `items.defaultKind` und als Vorlage `dienstleistung.json` mit `EditionDienstleistungTests` und
  `DienstleistungDemo` (eigene Beispielfirma je Branche).
