# MatBiz.Domain

Die reinen Regeln von MatBiz: Belegrechnung, Steuerfälle, Nummernmuster, Preisfindung, Lagerregeln. Ohne Dateien, ohne Uhr, ohne
Datenbank, ohne Reflection (trimmbar, `IsAotCompatible`).

- Der Server nimmt das Paket als Projekt, der Desktop-Client und jede andere App als NuGet-Paket `MatBiz.Domain` aus GitHub Packages
  (`MatDesign/docs/DOMAIN-PACKAGES.md`). Niemand kopiert Logik.
- Einzige Abhängigkeit sind reine Domain-Pakete derselben Art: `MatBill.Domain` 1.0.0, unverändert genutzt. Neue Regeln entstehen hier,
  nicht im Repo MatBill.
- Die Version steht von Hand in `MatBiz.Domain.csproj` (SemVer). Eine veröffentlichte Version ändert sich nie; wer sie anhebt, hebt
  `MatBiz.Contracts` im selben Commit mit an. Veröffentlicht wird vom Workflow `domain` im Repo MatBiz (Tag `MatBiz.Domain/v<version>`).

## Inhalt

| Typ | Regel |
|---|---|
| `Rounding` | kaufmännisches Runden auf n Stellen (ab der Hälfte weg von null) |
| `PriceMode` | Preise eines Belegs netto oder brutto |
| `Tax.*` | Steuer-Engine: Länderprofil, Sätze mit Gültigkeit, Steuerfälle als Daten (Abschnitt „Tax") |
| `Documents.*` | Belegrechnung (Abschnitt „Documents"): Positionsbetrag, Summen mit Belegrabatt, Skonto, Zustände und Übergänge einer Belegart, Hash eines festgeschriebenen Belegs |
| `Companies.*` | Stammdaten einer Firma: `Slug` (Kürzel aus dem Namen), `Iban` (Prüfsumme modulo 97), `Bic` (Form), `SenderLine` (Absenderzeile), `LogoImage` (Art eines Logos an seinen ersten Bytes, SVG ohne Skript) |
| `Transfer.*` | CSV wie Tabellenprogramme: `Csv` (Lesen mit `;`, `,` oder Tab, Anführungszeichen, Umbruch in der Zelle, UTF-8/UTF-16/Windows-1252, Zeile der Datei je Datensatz; Schreiben mit `;`, BOM, Zellen gegen Formeln entschärft, Zahlen bleiben Zahlen), `ImportValue` (Zahlen deutsch und international, Ja/Nein, Enums), `ColumnMatch.AutoMap` (Spalte zu Feld über Name, Bezeichnung, Alias) |
| `Payments.*` | Zahlungen und Mahnen (V-10): Stand eines Postens und Verteilung einer Zahlung, älteste Fälligkeit zuerst (`SettlementRules`), Skonto innerhalb der Frist und seine Aufteilung auf Steuerfall und Satz (`CashDiscountRules`), nächste Mahnstufe, Abzug eines Guthabens, Zinsen (`DunningRules`) |
| `Pos.*` | Kasse (E-10): `PosMath.Settle` rechnet Zahlung, Rückgeld und was fehlt (Rückgeld nur auf Bargeld, Schritte der kleinsten Münze), dazu Vorschläge für Bargeld, Soll und Differenz |
| `Banking.*` | Kontoauszüge (E-06): `StatementFile.Read` liest CSV, CAMT und MT940 mit festen Grenzen (`StatementLimits`) und nennt Probleme statt zu werfen, `StatementDedup` gibt jeder Buchung den Schlüssel gegen doppeltes Einlesen, `PaymentMatcher` schlägt den offenen Posten vor (automatisch ab 80 Punkten mit 20 Abstand) |
| `Accounting.*` | Buchhaltung (E-11): Regeln der doppelten Buchung (`Ledger`: zwei Zeilen, eine Seite je Zeile, Soll gleich Haben, Umkehr) und welche Zeilen ein Beleg, eine Zahlung, eine Mahngebühr oder eine Schicht ergibt (`LedgerRules`, mit den Konten aus `DatevAccountPlan`); was nicht sicher zu buchen ist, ist eine Lücke (`LedgerGapCode`), nie geraten |
| `Reports.*` | Auswertungen (W-05): Tage von Woche, Monat, Quartal und Geschäftsjahr, Zeitraum davor und Vorjahr (angebrochen bis zum selben Tag), Punkte einer Reihe samt ihren Tagen im Vorjahr, Veränderung und Anteil (`PeriodRules`) |
| `Pricing.*` | Preislisten und Kreditlimit (E-15): `PriceListRules.Resolve` wählt die Preisliste eines Kunden (Kontakt vor Gruppe, dann Rang), darin die größte erreichte Menge, sonst den Rabatt der Liste; `Adjust` rundet einen Auf- oder Abschlag je Preis; `CreditRules.Unbilled` ist der noch nicht berechnete Teil eines Auftrags mit Steuer und Belegrabatt |
| `Staff.*` | Personal (E-13, Abschnitt „Staff“): Stunden einer Zeit ohne Pause, vorgeschlagene Pause, Arbeitstage nach Wochenmuster ohne Feiertage, Zahlen eines Jahres (`StaffRules`, `StaffYear`), `AbsenceKind`, `AbsenceStatus` |

## Tax

Die eine Stelle, die Umsatzsteuer bestimmt und rechnet (Namensraum `MatBiz.Domain.Tax`). Kein Modul rechnet Steuer selbst: Belegkern,
PDF, E-Rechnung, Voranmeldung und DATEV lesen nur diese Daten.

- **Profil:** `TaxProfiles.Germany` (`TaxProfiles.Find("DE")`; andere Länder `null`, AT und CH kommen mit X-04). Ein Profil hat Währung,
  Bargeldrundung, Sätze je Satzklasse mit Zeitraum (`TaxRate`, `ValidTo` einschließlich), Steuerfälle (`TaxCase`) und die Grenzen des
  § 19. Zwei Sätze derselben Klasse und desselben Landes dürfen sich nicht überschneiden (der Konstruktor wirft). `TaxProfile.With(rates,
  cases)` legt Daten darüber (gleicher Schlüssel ersetzt: Satz über Land, Klasse und Beginn, Fall über `Key`).
- **Satz:** `TaxProfile.Rate(klasse, leistungsdatum, land)`. Maßgeblich ist das Leistungsdatum. Sätze vor 2021 fehlen absichtlich
  (`tax_rate_missing`, bis X-06 sie nachträgt).
- **Engine:** `TaxEngine.Decide` (Fall + Klasse + Leistungsdatum → `TaxDecision`, die der Belegkern je Position speichert, oder ein
  `TaxProblem`), `TaxEngine.Suggest` (Vorschlag eines Falls, keine Rechtsauskunft) und `TaxEngine.Check` (was dem gewählten Fall fehlt).
  Fachliche Fehler sind Ergebnisse mit Code (`TaxProblems`), keine Ausnahmen.
- **Texte:** `TaxTexts.Get(key, "de"|"en")`: Pflichthinweise (`tax.note.*`), Namen der Fälle (`tax.case.<schlüssel>`) und Satzklassen
  (`tax.class.<klasse>`), damit Server, PDF und Desktop-Client denselben Wortlaut haben.
- **Hilfen:** `EuCountries` (die 27 Mitgliedstaaten, `EL` gilt als `GR`), `VatId` (`Normalize`, `Country`, `IsPlausible`, `LooksValid` mit genau neun Ziffern für `DE`; nur die Form).
- Enums werden als Text gespeichert und übertragen (`JsonStringEnumConverter`).

### Rundungsregel

Zwei Stellen, ab der Hälfte weg von null (wie `InvoiceMath.Round` in MatBill.Domain). `TaxMath.Breakdown(beträge, PriceMode)` gruppiert
die Positionen nach Fall und Satz und rundet die Steuer **einmal je Gruppe** auf die Summe, nie je Position:

- netto: Netto = Summe, Steuer = `Round(Netto × Satz / 100)`, Brutto = Netto + Steuer;
- brutto: Brutto = Summe, Netto = `Round(Brutto × 100 / (100 + Satz))`, Steuer = Brutto − Netto;
- Fälle mit `SelfAssessed` (Empfänger schuldet die Steuer): Steuer 0, Netto = Brutto = Summe, `SelfAssessedTax` = `Round(Netto × Satz / 100)`;
- Reihenfolge der Steuerzeilen: Satz absteigend, dann `Sort` des Falls.

### Schlüssel der Fälle (Vertrag, nie umbenennen)

| Schlüssel | Richtung | Satz | Kategorie | Hinweis |
|---|---|---|---|---|
| `taxable` | Ausgang | nach Klasse | S, Z bei 0 % | – |
| `exempt` | Ausgang | keiner | E | Text des Belegs |
| `small-business` | Ausgang | keiner | E | § 19 UStG |
| `reverse-charge` | Ausgang | keiner | AE | Steuerschuldnerschaft des Leistungsempfängers |
| `eu-service` | Ausgang | keiner | AE | wie `reverse-charge` |
| `intra-eu-supply` | Ausgang | keiner | K | steuerfreie innergemeinschaftliche Lieferung |
| `export` | Ausgang | keiner | G | steuerfreie Ausfuhrlieferung |
| `outside-scope` | Ausgang | keiner | O | nicht im Inland steuerbar |
| `margin` | Ausgang | keiner | E (`VATEX-EU-F`) | § 25a, nur je Position |
| `oss` | Ausgang | Zielland | S | – |
| `input` | Eingang | nach Klasse | S | – |
| `input-reverse-charge` | Eingang | nach Klasse, selbst geschuldet | AE | – |
| `input-intra-eu` | Eingang | nach Klasse, selbst geschuldet | K | – |
| `input-none` | Eingang | keiner | E | – |

Satzklassen: `standard`, `reduced`, `zero`, `restaurant-food`.

### Zu prüfen

Kennzahlen der Voranmeldung, DATEV-Schlüssel, Wortlaut der Hinweise, Kategorie und Befreiungscode von `margin`, die Voraussetzungen von
§ 13b, innergemeinschaftlicher Lieferung, Ausfuhr, nicht steuerbarer Leistung, OSS und § 25a, der Beginn des Satzes 19 % für
`restaurant-food` (2024-01-01) und die Tabelle von `Suggest` sind Annahmen des Plans oder ungeprüftes Wissen. Jeder solche Wert nennt
sein Feld in `ToCheck` (`TaxCase.ToCheck`, `TaxRate.ToCheck`); eine Steuerberatung prüft sie im Paket S-04 vor M3 und leert die Liste.

## Documents

Die Regeln des Belegkerns (V-04, Namensraum `MatBiz.Domain.Documents`); die Ablage liegt im Kern (`MatBiz.Kernel/Documents`).

- **Position:** `DocumentMath.LineAmount(menge, preis, rabatt%)` = `Round(menge × preis × (100 − rabatt) / 100)`, netto oder brutto je
  nach `PriceMode` des Belegs. Textpositionen haben keinen Betrag.
- **Summen:** `DocumentMath.Totals(positionen, priceMode, rabatt, profil)` summiert je Gruppe aus Steuerfall und Satz, zieht den
  Belegrabatt je Gruppe ab (Prozent: `Round(Summe × % / 100)`; Betrag: `Round(Betrag × Summe / Gesamtsumme)`, die Gruppe mit der größten
  Summe bekommt den Rest) und rechnet dann `TaxMath.Breakdown` über die verminderten Summen. Netto, Steuer und Brutto sind die Summen der
  Steuerzeilen. Je Beleg gilt nur eine Rabattform.
- **Skonto und Fälligkeit:** `CashDiscount.Of(brutto, %, tage, belegdatum)` (`Amount`, `Payable`, `Until`); `DocumentMath.DueDate` ist
  `InvoiceMath.DueDate` aus MatBill.Domain.
- **Belegkette:** `DocumentLedger` (aus `ChainLine`s) sagt je Position, was für eine Zielart genommen, vorgemerkt und offen ist, entlang aller
  Positionen davor; kein Stück wird zweimal berechnet. `DiscountShare` ist der Anteil eines Betragsrabatts für einen Nachfolger oder einen
  Gegenbeleg: nach dem Wert von allem, was bisher genommen ist, abzüglich dessen, was die Belege davor haben. Beides prüfen Tausende
  zufällige Ketten (`ChainWalkTests`).
- **Zustände:** `DocumentFlow` prüft Zustände (`DocumentState`, je eine `DocumentPhase`) und Übergänge (`DocumentTransition` mit
  `DocumentEffect`): genau ein Zustand der Phase `Draft` (der Anfangszustand), jede Aktion eindeutig je Ausgangszustand, `Issue` nur von
  `Draft` nach `Issued`, `Cancel` nur von `Issued` nach `Cancelled`, ohne Effekt bleibt die Phase. So stellt kein Weg zweimal aus.
- **Hash:** `DocumentHash.Compute(inhalt)` = SHA-256 (64 Zeichen Hex) über eine feste Textform (`TextForm`, erste Zeile
  `matbiz-document-2`): Felder in fester Reihenfolge, Beträge 2, Mengen 3, Preise 4, Prozente 2 Nachkommastellen, invariant, Datum ISO,
  „nichts" als `~`. Momentaufnahmen und Felder (JSON) gehen in kanonischer Form ein (`CanonicalJson`: Schlüssel sortiert, Felder ohne Wert
  weg, ohne Leerraum), damit die Schreibweise von `jsonb` nicht zählt. Die erste Fassung (`matbiz-document-1`) kennt Zeitpunkt und Person
  des Festschreibens nicht; `ComputeLike(inhalt, gespeichert)` prüft einen Beleg nach der Fassung, mit der er festgeschrieben wurde.

## Staff

Die Regeln des Moduls „Personal“ (E-13, Namensraum `MatBiz.Domain.Staff`), aus `HrService` von Generation 2; „heute“ ist immer ein Argument.

- `StaffRules.Hours(start, end, pause)`: Ende minus Beginn minus Pause, nie negativ, zwei Stellen.
- `StaffRules.DefaultBreak(minuten)`: 30 Minuten über sechs, 45 über neun Stunden – nur ein Vorschlag beim Gehen (`staff.autoBreak`), keine
  Prüfung; der Recherchebericht 09 belegt die Regel nicht.
- `StaffRules.WorkingDays(von, bis, wochenmuster, feiertage)`: Tage des Musters (Vorgabe Montag bis Freitag) ohne die Feiertage der Firma.
- `StaffRules.YearSummary(...)` → `StaffYear`: Anspruch, genommen (genehmigter Urlaub), beantragt, frei (Anspruch − genommen − beantragt),
  Krankheitstage, geleistete und Soll-Stunden ab Eintritt (oder 1. Januar) bis heute (oder Austritt, 31. Dezember); Soll je Arbeitstag =
  Wochenstunden ÷ Tage des Musters, ohne Feiertage und genehmigte Abwesenheiten. Eine Abwesenheit über den Jahreswechsel zählt mit ihren Tagen
  im Jahr.
