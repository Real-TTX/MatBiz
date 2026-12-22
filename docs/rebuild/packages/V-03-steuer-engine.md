---
id: V-03
title: Steuer-Engine
phase: V
lane: server
repo: MatBiz
size: M
depends: [F-02]
status: fertig
---

# V-03 · Steuer-Engine

## Ziel

`MatBiz.Domain` bekommt die eine Stelle, die Umsatzsteuer bestimmt und rechnet: ein Länderprofil für Deutschland mit Steuersätzen, die
ein Gültigkeitsdatum haben, und Steuerfälle als Daten. Jeder Steuerfall nennt Satzregel, Pflichthinweis, Kategorie der E-Rechnung,
Kennzahl der Voranmeldung und DATEV-Schlüssel. Belegkern, PDF, E-Rechnung, Voranmeldung und DATEV lesen nur noch diese Daten; kein Modul
rechnet Steuer selbst. Generation 2 hatte `[19, 7, 0]` dreimal fest im Code.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3 und 5.3; `docs/rebuild/research/09-erp-markt-und-recht.md`, Abschnitt 2 (Steuerfälle,
  Kennzeichen [V] belegt und [K] ungeprüft); `docs/rebuild/research/01-matbiz-generation-2.md`, Abschnitt 8.
- Branch `gen2`: `src/Modules/MatBiz.Modules.Sales/Services/SalesService.cs` (`VatRates`, `VatGroups`, `Totals`: Steuer je Satz einmal
  gerundet), `src/Modules/MatBiz.Modules.Invoicing/Services/InvoicingService.cs` (`VatGroups` mit `MarginScheme`),
  `tests/MatBiz.Tests/Platform/SalesRulesTests.cs` (`The_vat_is_computed_once_per_rate_and_added_up`),
  `src/Modules/MatBiz.Modules.Invoicing/Areas/invoicing/Pages/Print.cshtml` Zeile 80 (Hinweistext zu § 25a).
- MatBill, Stand `origin/dev` (nur lesen): `src/MatBill.Domain/Billing/InvoiceMath.cs` (`Round`, `Totals`, `TaxGroup`),
  `src/MatBill/Services/EInvoice.cs` Zeile 247 (`Category`: nur S, Z, E), `src/MatBill/Configuration/AppConfig.cs` Zeile 203
  (`SmallBusinessNote`), `tests/MatBill.Domain.Tests/BillingTests.cs`.

## Umfang

1. Ordner `src/MatBiz.Domain/Tax/` und Tests in `tests/MatBiz.Domain.Tests/Tax/` (prüfen: Name des Testprojekts aus F-02). Der Code ist
   rein: keine Abhängigkeit außer der Laufzeit, keine Uhr, keine Datenbank, keine Ausnahmen für fachliche Fehler (Ergebnis mit `code`).
2. Typen des Modells (unten) und `TaxProfiles.Germany` mit den Sätzen und Steuerfällen der beiden Tabellen. `TaxProfiles.Find("DE")`
   liefert es, jedes andere Land `null` (AT und CH: X-04).
3. `TaxProfile.Rate(rateClass, date, country = null)`: der Satz, dessen Zeitraum das Datum enthält; `null`, wenn keiner gilt. Zwei Sätze
   derselben Klasse dürfen sich nicht überschneiden (Prüfung im Konstruktor des Profils, eigener Test).
4. `TaxEngine.Decide`, `TaxEngine.Suggest`, `TaxEngine.Check` und `TaxMath` (unten) mit den Testtabellen aus „Fertig, wenn".
5. `TaxProfile.With(rates, cases)` ergänzt ein Profil um eigene Sätze und Fälle (gleicher Schlüssel ersetzt). Damit legt S-01 später
   Daten der Firma darüber, etwa Sätze anderer EU-Länder für `oss`; dieses Paket liefert keine ausländischen Sätze.
6. `TaxTexts`: Pflichthinweise und Bezeichnungen der Fälle und Satzklassen deutsch und englisch im Paket (Muster:
   `NumberPattern.Texts` in `MatBill.Domain`), damit Server, PDF und Desktop-Client denselben Wortlaut haben.
7. `EuCountries` (die 27 Mitgliedstaaten als ISO-Codes) und `VatId` (`Normalize`: Großbuchstaben ohne Leerzeichen und Punkte;
   `Country`: die ersten zwei Zeichen, `EL` steht für Griechenland; `IsPlausible`: zwei Buchstaben und 2 bis 12 Buchstaben oder Ziffern).
8. `README.md` des Pakets `MatBiz.Domain` um den Abschnitt „Tax" ergänzen (Schlüssel der Fälle, Rundungsregel).

### Daten

Keine Tabelle. Die Typen in `MatBiz.Domain.Tax` (alle unveränderlich, Enums werden als Text gespeichert und übertragen):

- `TaxRate(Country, RateClass, Percent, ValidFrom, ValidTo?)`; `RateClass` ist ein Schlüssel als Text (`standard`, `reduced`, `zero`,
  `restaurant-food`), damit AT und CH weitere Klassen bringen können.
- `TaxCase(Key, Direction, RateRule, Category, ExemptionCode?, NoteKey?, Requires, RecapitulativeStatement, Reporting, DatevKeys, Sort)`
  mit `TaxDirection { Output, Input }`, `TaxRateRule { ByClass, None, Destination }`, `SelfAssessed` (bool: Der Empfänger rechnet und
  schuldet die Steuer selbst, der Beleg weist keine aus), `Requires` als Flags `TaxRequirement { SellerVatId, BuyerVatId, BuyerBusiness,
  BuyerInEu, BuyerOutsideEu, BuyerAbroad, ExemptionReason, SmallBusiness, LineOnly }`,
  `Reporting`: Liste `TaxReportRule(Percent?, BaseField?, TaxField?, InputTaxField?)`, `DatevKeys`: Liste `TaxDatevRule(Percent?, Key)`.
- `TaxDecision(CaseKey, RateClass, Percent, Category, ExemptionCode?, NoteKey?, SelfAssessed)`: das, was der Belegkern je Position als
  Momentaufnahme speichert. `Percent` ist 0 bei `RateRule.None`.
- `TaxLine(CaseKey, Percent, Category, Net, Tax, Gross, SelfAssessedTax)`: eine Steuerzeile des Belegs (eine Gruppe).
- `TaxSituation(Direction, CompanySmallBusiness, CompanyVatId?, CompanyUsesOss, PartnerCountry, PartnerIsBusiness, PartnerVatId?,
  Supply)` mit `SupplyKind { Goods, Service }`; `TaxProblem(Code, Field?)`; `PriceMode { Net, Gross }` (Namensraum `MatBiz.Domain`).
- `TaxProfile(Country, Currency, CashRounding, Rates, Cases, SmallBusinessLimits)`; Deutschland: `EUR`, `0.01`, Grenzen 25.000 EUR
  (Vorjahr, netto) und 100.000 EUR (laufendes Jahr) ab 2025-01-01 (Bericht 09, belegt). Die Grenzen nutzt erst S-01.

Sätze des Profils DE:

| Klasse | Satz | gültig | Quelle |
|---|---|---|---|
| `standard` | 19 % | ab 2021-01-01 | Bericht 09 [K]; ältere Zeiträume fehlen absichtlich (siehe Hinweise) |
| `reduced` | 7 % | ab 2021-01-01 | Bericht 09 [K] |
| `zero` | 0 % | ab 2021-01-01 | Satz 0 für Umsätze mit Nullsatz |
| `restaurant-food` | 19 % | 2024-01-01 bis 2025-12-31 | prüfen: Beginn des Zeitraums |
| `restaurant-food` | 7 % | ab 2026-01-01 | Bericht 09 [V]; Getränke bleiben `standard` |

Steuerfälle des Profils DE (Spalten „Kennzahl" und „DATEV" sind nicht aus Bericht 09: Sie stehen als Daten mit der Markierung „zu
prüfen" im Profil; ein Steuerberater prüft sie im Paket S-04 gegen den Vordruck der Voranmeldung und die DATEV-Dokumentation, vor M3):

| Schlüssel | Richtung | Satzregel | Kategorie | Hinweis auf dem Beleg | Verlangt | Kennzahl (prüfen) | DATEV (prüfen) |
|---|---|---|---|---|---|---|---|
| `taxable` | Output | ByClass | S; Z bei Satz 0 | – | – | 81 (19 %), 86 (7 %), 87 (0 %), sonst 35/36 | 3 (19 %), 2 (7 %) |
| `exempt` | Output | None | E | Text des Belegs (`ExemptionReason`) | ExemptionReason | 48 | – |
| `small-business` | Output | None | E | „Gemäß § 19 UStG wird keine Umsatzsteuer berechnet." | SmallBusiness | keine | – |
| `reverse-charge` | Output | None | AE | „Steuerschuldnerschaft des Leistungsempfängers" | BuyerBusiness | 60 | – |
| `eu-service` | Output | None | AE | wie `reverse-charge` | BuyerInEu, BuyerBusiness, BuyerVatId, SellerVatId | 21, ZM | – |
| `intra-eu-supply` | Output | None | K | „Steuerfreie innergemeinschaftliche Lieferung" | BuyerInEu, BuyerVatId, SellerVatId | 41, ZM | – |
| `export` | Output | None | G | „Steuerfreie Ausfuhrlieferung" | BuyerOutsideEu | 43 | – |
| `outside-scope` | Output | None | O | „Nicht im Inland steuerbare Leistung" | BuyerAbroad | 45 | – |
| `margin` | Output | None | E (prüfen: Code `VATEX-EU-F`) | Wortlaut aus Generation 2, `Print.cshtml` Zeile 80 | LineOnly | über die Marge (E-01, S-01) | – |
| `oss` | Output | Destination | S | – | BuyerInEu, nicht BuyerBusiness | keine (OSS-Meldung, S-01) | – |
| `input` | Input | ByClass | S | – | – | Vorsteuer 66 | 9 (19 %), 8 (7 %) |
| `input-reverse-charge` | Input | ByClass, SelfAssessed | AE | – | – | 84/85, Vorsteuer 67 | – |
| `input-intra-eu` | Input | ByClass, SelfAssessed | K | – | – | 89 (19 %), 93 (7 %), Vorsteuer 61 | – |
| `input-none` | Input | None | E | – | – | keine | – |

### Dienste (Business)

Reine Funktionen, kein Dienst mit Zustand:

- `TaxEngine.Decide(profile, caseKey, rateClass, supplyDate, destinationCountry = null)` → `TaxDecision` oder `TaxProblem`
  (`tax_case_unknown`, `tax_class_unknown`, `tax_rate_missing`). `ByClass`: Satz der Klasse am Leistungsdatum im Land des Profils;
  `None`: 0; `Destination`: Satz der Klasse im Zielland (fehlt er: `tax_rate_missing`). Kategorie bei `taxable`: `S`, bei Satz 0 `Z`.
- `TaxEngine.Suggest(profile, situation)` → Schlüssel des vorgeschlagenen Falls (Tabelle unten). Es ist ein Vorschlag, ein Mensch kann
  jeden anderen Fall wählen; `reverse-charge`, `exempt` und `margin` schlägt die Engine nie von selbst vor.
- `TaxEngine.Check(profile, caseKey, situation, exemptionReason)` → Liste `TaxProblem` aus den `Requires` des Falls (Tabelle unten).
- `TaxMath.Round(value)`: zwei Stellen, `MidpointRounding.AwayFromZero` (wie `InvoiceMath.Round`). `TaxMath.Tax(net, percent)` =
  `Round(net × percent / 100)`. `TaxMath.NetOfGross(gross, percent)` = `Round(gross × 100 / (100 + percent))`.
- `TaxMath.Breakdown(amounts, priceMode)` mit `amounts` als Folge aus `TaxDecision` und Betrag → Liste `TaxLine`. Gruppiert wird nach
  (`CaseKey`, `Percent`). `Net`: `Net` = Summe der Beträge, `Tax` = `Tax(Net, Percent)`, `Gross` = `Net + Tax`. `Gross`: `Gross` =
  Summe, `Net` = `NetOfGross(Gross, Percent)`, `Tax` = `Gross − Net`. Bei `SelfAssessed` ist `Tax` 0 und `SelfAssessedTax` =
  `Tax(Net, Percent)`. Gerundet wird nie je Position. Reihenfolge: Satz absteigend, dann `Sort` des Falls.
- `TaxTexts.Get(key, language)`; `TaxCase.ReportFields(percent)` und `TaxCase.DatevKey(percent)` (Regel mit passendem Satz, sonst die
  Regel ohne Satz, sonst `null`).

### Schnittstellen

| | |
|---|---|
| Seiten, API, Rechte, Ereignisse, Einstellungen | keine; die Schlüssel der Fälle erscheinen ab V-04 in DTOs und Ereignissen |
| Erweiterungspunkte | `TaxProfile.With` für Daten der Firma (S-01) und für weitere Länderprofile (X-04) |

## Nicht im Umfang

- Positionen, Rabatte, Skonto, Summen des Belegs und das Speichern der `TaxDecision`: V-04. Welches Profil für eine Firma gilt
  (`ITaxProfiles` im Kern): V-04.
- Verwaltung von Sätzen und Fällen je Firma, Zahlen der Voranmeldung, ZM, OSS-Übersicht, Überwachung der Grenzen des § 19: S-01.
- Rechnen der Marge bei § 25a und Felder der Gebrauchtware: E-01. Buchungsschlüssel und Konten im Export: S-02.
- Kategorie-Codes in das XML schreiben: V-08. Prüfung einer USt-IdNr. gegen VIES: kein Paket dieses Plans (Vorschlag anlegen).
- Österreich, Schweiz, Rundung auf 0,05 CHF: X-04.

## Fertig, wenn

- [x] `TaxRateTests.The_rate_follows_the_date_of_supply` (Theory): `standard` am 2026-12-13 → 19; `reduced` → 7; `zero` → 0;
      `restaurant-food` am 2025-12-31 → 19 und am 2026-01-01 → 7; `standard` am 2020-12-31 → `tax_rate_missing`; Klasse `luxury` →
      `tax_class_unknown`. `Overlapping_rates_of_one_class_are_refused`.
- [x] `TaxMathTests.Tax_is_rounded_once_on_the_sum_of_a_group` (Theory, netto): 1500,00 zu 19 % → 285,00; drei Beträge 0,33 zu 19 % →
      Netto 0,99, Steuer 0,19 (je Position gerundet wären es 0,18); 7,50 zu 19 % → 1,43; 3,50 zu 7 % → 0,25; −7,50 zu 19 % → −1,43.
- [x] `TaxMathTests.Gross_prices_are_split_once_per_group` (Theory, brutto): 119,00 zu 19 % → Netto 100,00, Steuer 19,00; 100,00 zu
      19 % → 84,03 und 15,97; 9,99 zu 7 % → 9,34 und 0,65; drei Beträge 0,99 zu 19 % → Brutto 2,97, Netto 2,50, Steuer 0,47;
      −100,00 zu 19 % → −84,03 und −15,97.
- [x] `TaxMathTests.The_groups_of_generation_2_still_add_up`: Beträge 30,03 und 0,10 zu 19 %, 4,99 zu 7 %, 100,00 zu 0 % → Gruppen
      19 % (30,13 / 5,72), 7 % (4,99 / 0,35), 0 % (100,00 / 0,00); Netto 135,12, Steuer 6,07, Brutto 141,19 (aus `SalesRulesTests`).
- [x] `TaxMathTests.A_margin_line_shows_no_tax`: 449,00 mit `margin` und 10,00 mit `taxable` 19 % → Brutto 460,90, Steuer 1,90;
      `A_self_assessed_case_shows_no_tax_but_carries_it`: `input-reverse-charge`, 1000,00 zu 19 % → `Tax` 0, `SelfAssessedTax` 190,00.
- [x] `TaxSuggestTests` (Theory, Firma in DE mit USt-IdNr.): Kleinunternehmer → `small-business`; Käufer DE → `taxable`; FR,
      Unternehmer mit USt-IdNr., Ware → `intra-eu-supply`, Leistung → `eu-service`; FR, Unternehmer ohne USt-IdNr. → `taxable`; FR,
      privat, Ware → `taxable`, mit `CompanyUsesOss` → `oss`; CH, Ware → `export`; CH, Unternehmer, Leistung → `outside-scope`;
      Firma ohne USt-IdNr. und Käufer FR → `taxable`. Eingang: Lieferant DE → `input`; FR mit USt-IdNr., Ware → `input-intra-eu`,
      Leistung → `input-reverse-charge`; Firma Kleinunternehmer → `input-none`.
- [x] `TaxCheckTests` (Theory): `intra-eu-supply` ohne USt-IdNr. des Käufers → `tax_buyer_vat_id_missing`, ohne die der Firma →
      `tax_seller_vat_id_missing`, Käufer in DE → `tax_buyer_country_not_allowed`; `export` nach FR → `tax_buyer_country_not_allowed`;
      `taxable` als Kleinunternehmer → `tax_small_business_only`; `small-business` ohne Kennzeichen der Firma → `tax_not_small_business`;
      `exempt` ohne Grund → `tax_exemption_reason_missing`; `reverse-charge` an Privat → `tax_buyer_not_business`.
- [x] `TaxProfileTests.Every_case_of_the_german_profile_is_complete`: Schlüssel eindeutig, Kategorie aus S, Z, E, AE, K, G, O, jeder
      `NoteKey` in `TaxTexts` deutsch und englisch, `EuCountries` hat 27 Einträge; `With_replaces_by_key_and_adds_rates`.
- [x] `VatIdTests`: „de 123.456.789" wird `DE123456789`; `EL` ist Griechenland; „DE" allein ist nicht plausibel.
- [x] `MatBiz.Domain` hat weiterhin keine Paket- oder Projektreferenz, die dieses Paket hinzufügt; Architekturtests grün, Build ohne
      Warnung.

## Hinweise

- ARCHITECTURE 5.3 zählt „Regelsatz" und „ermäßigt" als Steuerfälle auf. Hier sind sie die Satzklassen `standard` und `reduced` des
  einen Falls `taxable`: Der Fall sagt, warum und wie besteuert wird, die Klasse der Position, zu welchem Satz. Sonst bräuchte jeder
  Fall mit Satz (auch `input-reverse-charge`) eine Kopie je Satz.
- Maßgeblich für den Satz ist das Leistungsdatum, nicht das Belegdatum; der Belegkern reicht es herein und nimmt das Belegdatum nur,
  wenn keines gesetzt ist. Sätze vor 2021 fehlen, weil dort zeitweise andere Sätze galten; ein älteres Datum ergibt
  `tax_rate_missing`, bis X-06 alte Belege übernimmt und die Zeiträume nachträgt.
- Recht: Belegt in Bericht 09 sind nur der Satz für Speisen ab 2026-01-01 und die Grenzen des § 19. Die Voraussetzungen von § 13b,
  innergemeinschaftlicher Lieferung, OSS und § 25a stehen dort als ungeprüftes Wissen. Der Agent erfindet keine weiteren Regeln und
  keine weiteren Kennzahlen; die Tabelle `Suggest` ist ein Vorschlag an den Menschen, keine Rechtsauskunft. Vor M3 prüft ein
  Steuerberater die Tabellen im Paket S-04; bis dahin rechnet der Plan mit den Tabellen dieses Pakets, als „zu prüfen" markiert.
- § 25a: Der Preis der Position ist der Endpreis, der Beleg weist dafür keine Steuer aus. Die Steuer aus der Marge ist eine eigene
  Regel (`MarginScheme.Compute`, E-01) und fließt nicht in `TaxMath.Breakdown`.
- `oss` braucht Sätze des Ziellands. Ohne Daten der Firma (S-01) endet `Decide` mit `tax_rate_missing`; das ist gewollt.
- Die Schlüssel der Fälle sind Vertrag: Sie stehen in Belegen, Ereignissen, im XML und im Export und werden nie umbenannt.

## Umsetzung (22.12.2026)

- Die Markierung „zu prüfen" heißt im Code `ToCheck`: `TaxCase.ToCheck` und `TaxRate.ToCheck` nennen die Felder, die S-04 bestätigen
  muss (`Reporting`, `DatevKeys` bei allen vierzehn Fällen; `NoteKey` = Wortlaut der Hinweise; `Requires` bei `reverse-charge`,
  `eu-service`, `intra-eu-supply`, `export`, `outside-scope`, `margin`, `oss`; `Category` und `ExemptionCode` bei `margin`; `ValidFrom` beim
  Satz `restaurant-food` 19 %). S-04 leert die Liste je bestätigtem Wert.
- „nicht BuyerBusiness" bei `oss` ist das eigene Flag `TaxRequirement.BuyerConsumer` (Code `tax_buyer_is_business`). Weitere Codes über die
  Tabelle hinaus: `tax_direction_mismatch` (Fall der anderen Richtung), `tax_seller_vat_id_invalid` und `tax_buyer_vat_id_invalid` (Nummer
  da, Form nicht plausibel). `tax_small_business_only` gilt für jeden Ausgangsfall mit Satz (`taxable`, `oss`).
- `TaxMath.Breakdown` nimmt optional das Profil für `Sort`; ohne Profil gilt bei gleichem Satz der Schlüssel. Fälle mit `SelfAssessed`
  werden auch im Bruttomodus nicht herausgerechnet (der Beleg enthält keine Steuer): Netto = Brutto = Summe.
- `Suggest` für Zeilen, die die Tabelle nicht nennt (zu prüfen in S-04): Leistung an Privat außerhalb der EU → `taxable`; `oss` nur für
  Ware; Eingang aus dem Ausland ohne die Voraussetzungen von `input-intra-eu`/`input-reverse-charge` → `input-none`.
- Befreiungscodes (VATEX) stehen nur bei `margin`; ob AE, K, G und O einen Code brauchen, klären V-08 und S-04.
