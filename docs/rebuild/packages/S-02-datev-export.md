---
id: S-02
title: DATEV-Export
phase: S
lane: server
repo: MatBiz
size: M
depends: [S-01, V-10, W-04]
status: fertig
---

# S-02 · DATEV-Export

## Ziel

Die Steuerberatung bekommt die Belege eines Zeitraums als DATEV-Buchungsstapel: Ausgangsrechnungen und Gutschriften,
Eingangsrechnungen, Zahlungen mit Skonto, dazu Debitoren und Kreditoren und die Belegbilder. Welche Buchung auf welches Konto und mit
welchem Schlüssel geht, bestimmen der Steuerfall und eine Kontenzuordnung, die die Firma pflegt. Der Export aus Generation 2 wird
übernommen und um alles erweitert, was dort fehlte.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.3, 5.3 und 10; `docs/rebuild/README.md`, Entscheidung 6;
  `docs/rebuild/research/09-erp-markt-und-recht.md`, Abschnitt 2 („Interfaces", DATEV); `research/01-matbiz-generation-2.md`, Abschnitt 8.
- Generation 2 (Branch `gen2`):
  - `src/Modules/MatBiz.Modules.Invoicing/Services/DatevExport.cs` (100 Zeilen): `DatevAccounts`, `Build` (Kopfzeile mit `"EXTF"`,
    `700`, `21`, `"Buchungsstapel"`, `13`; Spaltenzeile; je Rechnung und Satz eine Buchung brutto vom Debitor an das Erlöskonto,
    Gutschrift mit `"H"`, Belegdatum `ddMM`, Belegfeld 1 = Nummer, Belegfeld 2 = stornierte Nummer, BU-Schlüssel leer), `Quote`,
    `FileEncoding` (`windows-1252`, Zeilenende CR LF), Beginn des Wirtschaftsjahres aus der Einstellung.
  - `src/Modules/MatBiz.Modules.Invoicing/InvoicingModule.cs`: Einstellungen `datev.consultant`, `datev.client`,
    `datev.fiscalYearStart`, `datev.accountLength`, `datev.debtor` (10000), `datev.revenue19` (8400), `datev.revenue7` (8300),
    `datev.revenue0` (8100), `datev.revenueMargin` (8200), alle SKR03.
  - `src/Modules/MatBiz.Modules.Invoicing/Areas/invoicing/Pages/Datev.cshtml(.cs)` (Zeitraum höchstens ein Jahr, Dateiname
    `EXTF_Buchungsstapel_<von>_<bis>.csv`); `tests/MatBiz.Tests/Platform/DatevExportTests.cs` (die ersten beiden Tests).
- Pakete und ihr Code auf `next`: V-03 (`TaxCase.DatevKey(percent)`), V-09 (`IInvoiceReader.IssuedAsync` mit Beträgen je Steuerfall
  und Satz), V-10 (`IReceivablesReader.PaymentsAsync` mit Skonto je Steuerfall und Satz), W-04 (`IPurchaseInvoiceReader.ApprovedAsync` mit
  Steuerzeilen und `CostCategory`, `IPayablesReader`, `OriginalAsync`), V-07 und V-08 (`IDocumentOutput`), K-15 (Dateien), E-01 (`IMarginReader`), S-01 (Modul `tax`).

## Umfang

1. Der Export gehört zum Modul `tax` (`src/Modules/MatBiz.Tax`) aus S-01.
2. Reiner Schreiber in `MatBiz.Domain/Datev/`: `DatevHeader`, `DatevBooking` (Umsatz, Soll/Haben, Konto, Gegenkonto, BU-Schlüssel,
   Belegdatum, Belegfeld 1 und 2, Skonto, Buchungstext), `ExtfWriter.Bookings(header, bookings)` und `ExtfWriter.Parties(…)` für
   Debitoren und Kreditoren. `Build` und `Quote` kommen aus der Vorlage; der Text ist ein `string`, die Bytes macht der Dienst.
3. Reine Regel `DatevRules.Bookings(…)`, je Quelle:
   - Ausgangsrechnung und Gutschrift: je Steuerfall und Satz eine Buchung brutto, Debitor an Erlöskonto; Gutschrift umgekehrt.
   - Eingangsrechnung (gelesen über `IPurchaseInvoiceReader`): je Aufwandsart, Steuerfall und Satz eine Buchung, Aufwandskonto an
     Kreditor; Gutschrift des Lieferanten umgekehrt.
   - Zahlungseingang und Zahlungsausgang: Geldkonto der Zahlungsart an Debitor oder Kreditor an Geldkonto; ein Storno umgekehrt.
   - Skonto: je Steuerfall und Satz eine Buchung auf das Konto „Gewährte Skonti" oder „Erhaltene Skonti" der Zuordnung.
   - Ausbuchung eines Restes und Mahngebühren: nur, wenn die Zuordnung ein Konto dafür nennt; sonst erscheinen sie in der Liste
     „nicht exportiert".
4. BU-Schlüssel: Ist das Konto der Zuordnung als Automatikkonto markiert, bleibt der Schlüssel leer (wie in Generation 2). Sonst
   kommt er aus `TaxCase.DatevKey(percent)`, überschreibbar je Zeile der Zuordnung.
5. Kontenzuordnung je Firma (Tabelle unten) mit Seite: Erlöskonten je Steuerfall und Satz, Aufwandskonten je Aufwandsart, Geldkonten je
   Zahlungsart, Skontokonten, Sammelkonten. Vorgabe „SKR03" mit den Konten aus Generation 2; „SKR04" und „leer" als weitere Vorlagen
   (siehe Hinweise). `IDatevAccounts` in `MatBiz.Contracts/Tax` gibt die Zuordnung an E-11 heraus.
6. Debitoren und Kreditoren: Modus `Collective` (ein Sammelkonto je Seite, wie Generation 2) oder `Individual` (je Kontakt eine
   Nummer aus einem Bereich, vergeben beim ersten Export, danach fest). Im Modus `Individual` entsteht die Stammdatendatei mit Name,
   Anschrift, USt-IdNr. aus der Momentaufnahme des jüngsten Belegs.
7. `DatevExportService.PreviewAsync(DatevRange)`: Zahl der Buchungen je Quelle, Summen und die Liste dessen, was fehlt (Beleg ohne
   Konto, Zahlungsart ohne Geldkonto, Berater- oder Mandantennummer leer). Mit Lücken gibt es keinen Export.
8. `CreateAsync(DatevRange)`: schreibt ein ZIP in den Dateidienst (K-15) und einen Eintrag `tax.DatevExport`. Im ZIP liegen
   `EXTF_Buchungsstapel_<von>_<bis>.csv`, bei `Individual` `EXTF_Debitoren-Kreditoren.csv` und der Ordner `Belege/` mit den abgelegten
   PDF und XML der Ausgangsbelege (`IDocumentOutput`) und den Originaldateien der Eingangsrechnungen, benannt nach Belegfeld 1.
   Exportiert werden festgeschriebene Belege und Zahlungen des Zeitraums; was schon in einem früheren Export war, nur auf Wunsch.
9. Seite „DATEV-Export": Zeitraum (höchstens ein Jahr), Auswahl der Quellen, Vorschau, „Exportieren", Liste früherer Exporte zum
   erneuten Laden. Der Knopf „DATEV-Export" im Kopf der Seite „Steuer" (S-01) führt hierher.
10. Einstellungen aus Generation 2 übernehmen und unter `tax.datev.*` führen; sie gelten je Firma.

### Daten

| Tabelle (Schema `tax`) | Wichtige Spalten | Regel |
|---|---|---|
| `DatevAccount` | `Purpose` (`Revenue`, `Expense`, `Money`, `DiscountGranted`, `DiscountReceived`, `DebtorCollective`, `CreditorCollective`, `WriteOff`, `Fee`), `CaseKey`, `Percent`, `CostCategory`, `PaymentMethod`, `Account`, `Automatic`, `TaxKey` | eindeutig je Zweck und Schlüsselspalten; Konto nur Ziffern in der Sachkontenlänge |
| `DatevParty` | `ContactAppId`, `Role` (`Debtor`, `Creditor`), `Account` | eindeutig (`ContactAppId`, `Role`) und (`Account`); einmal vergeben, nie geändert |
| `DatevExport` | `From`, `To`, `Sources`, `Bookings`, `FileId`, `Sha256`, `CreatedAt`, `CreatedBy` | nie geändert, nie gelöscht |
| `DatevExportItem` | `ExportId`, `Source`, `RecordAppId` | sagt, was schon exportiert ist |

### Dienste (Business)

- `DatevSettingsService`: `GetAsync()`, `SaveAsync(input, revision)`, `AccountsAsync()`, `SaveAccountsAsync(rows, revision)`,
  `ApplyTemplateAsync(chart)`. `DatevExportService`: `PreviewAsync(DatevRange)` → `DatevPreviewDto`, `CreateAsync(DatevRange)` →
  `DatevExportDto`, `ListAsync(PageQuery)`, `FileAsync(exportId)` → `DocumentFile`.
- `IDatevAccounts` (für andere Module): `ChartAsync()`, `RevenueAsync(caseKey, percent)`, `ExpenseAsync(costCategory)`,
  `MoneyAsync(paymentMethod)`, `PartyAsync(contactAppId, role)`.
- DTOs in `MatBiz.Contracts/Tax`: `DatevRange` (`From`, `To`, `Sources`, `IncludeExported`), `DatevPreviewDto`, `DatevGapDto`,
  `DatevExportDto`, `DatevAccountDto`, `DatevSettingsDto`, `DatevSettingsInput`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/tax/Datev`, `/tax/Datev/Accounts` |
| API | unter `/api/apps/v1/tax`: `GET/PUT datev/settings`, `GET/PUT datev/accounts`, `POST datev/accounts/template`, `GET datev/preview?from=&to=`, `GET/POST datev/exports`, `GET datev/exports/{id}/file` |
| Rechte | `tax.export` (Vorschau, Export, Laden), `tax.manage` (Einstellungen und Konten); beide deklariert S-01 |
| Ereignisse | veröffentlicht `tax.datev.exported`; behandelt keine (gelesen wird über die Lese-Verträge) |
| Einstellungen | `tax.datev.consultant`, `tax.datev.client`, `tax.datev.fiscalYearStartMonth` (1), `tax.datev.accountLength` (4), `tax.datev.chart` (`SKR03`), `tax.datev.partyMode` (`Collective`), `tax.datev.debtorFrom` (10000), `tax.datev.creditorFrom` (leer; prüfen: üblicher Bereich) |
| Erweiterungspunkte | `IDatevAccounts` |

## Nicht im Umfang

- Buchhaltung mit Journal, Konten und Abschluss: E-11 (nutzt `IDatevAccounts`). Kennzahlen der Voranmeldung: S-01.
- Festschreiben des Zeitraums und Export für die Betriebsprüfung: S-03. Bankumsätze: E-06. Kassenbuch: E-10.
- Übertragung an DATEV über eine Online-Schnittstelle (Rechnungsdatenservice, „DATEV XML-Schnittstelle online"): nicht geplant; der
  Export ist eine Datei zum Hochladen. Bei Bedarf Datei mit `status: vorschlag`. Lohn, Anlagen, Kostenstellen: nicht geplant.

## Fertig, wenn

- [x] Übernommen aus Generation 2 nach `tests/MatBiz.Domain.Tests/Datev/`:
      `Each_rate_of_an_invoice_is_one_booking_from_the_debtor_to_the_revenue_account` (vier Buchungen, Kopfzeile und die vier Zeilen
      Zeichen für Zeichen wie in der Vorlage) und `The_fiscal_year_starts_in_the_month_of_the_settings`.
- [x] Reine Tests: `An_incoming_invoice_is_booked_from_the_expense_account_to_the_creditor`,
      `A_payment_with_cash_discount_books_the_discount_per_rate`, `A_reversed_payment_is_booked_the_other_way`,
      `An_automatic_account_gets_no_tax_key_and_another_one_the_key_of_the_tax_case`, `Text_is_quoted_and_cut_to_the_field_length`.
- [x] Test `The_preview_names_every_gap_and_an_export_with_gaps_is_refused`.
- [x] Test `A_record_is_exported_once_unless_asked_again` und `A_debtor_number_is_given_once_and_never_changes`.
- [x] Test `The_zip_holds_the_batch_the_parties_and_one_file_per_document` (Datei `windows-1252`, Zeilenende CR LF, Hash am Eintrag).
- [x] Test `The_sum_of_the_revenue_bookings_equals_the_issued_invoices_of_the_period` (gegen `IInvoiceReader`).
- [x] API-Tests: `preview`, `exports`, `file`; ohne `tax.export` 403; Modul aus ergibt 404 `module_off`; eine Firma sieht die Exporte
      einer anderen nicht; Vertragstest aktualisiert.
- [x] Ende zu Ende (Playwright, Demodaten): Berater- und Mandantennummer eintragen, Vorlage SKR03 anwenden, Vormonat exportieren,
      ZIP laden; die Seiten sind bei 390 px bedienbar. Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Geprüft in research/09: EXTF als CSV, Kopf mit Hauptversion 700, Buchungsstapel in Formatversion 12 oder 13, Debitoren und
  Kreditoren in Formatversion 5; daneben gibt es die „DATEV XML-Schnittstelle online" für Rechnungsdaten mit Belegbildern, und die
  alte API `accounting:extf-files` ist abgekündigt. Alles Weitere steht nicht im Bericht und ist zu prüfen, bevor es geschrieben
  wird: Kategorie und Spalten der Stammdatendatei, weitere Spalten des Buchungsstapels, Bereiche der Personenkonten, der Wert für
  „Festschreibung" im Kopf (die Vorlage schreibt 0). Quelle dafür ist die Dokumentation unter developer.datev.de.
- Konten: Belegt sind nur die SKR03-Konten der Vorlage (8400, 8300, 8100, 8200, Sammeldebitor 10000). Die DATEV-Schlüssel der
  Steuerfälle sind in V-03 als „prüfen" markiert. Die Vorlage „SKR04" und alle weiteren Konten (Aufwand, Geld, Skonto) stehen als
  Daten mit der Markierung „zu prüfen" und nennen je Konto ihre Quelle; ein Steuerberater prüft sie im Paket S-04, vor M3. Was keine
  Quelle hat, bleibt leer, und die Vorschau meldet die Lücke. Der Agent erfindet keine Kontonummern.
- Belegfeld 2 trägt in der Vorlage die stornierte Rechnungsnummer. Prüfen mit der Steuerberatung, ob dort die Fälligkeit erwartet wird.
- Differenzbesteuerung: Positionen mit dem Steuerfall `margin` gehen auf das Erlöskonto dieser Zuordnung (Vorgabe 8200 wie in der
  Vorlage). Die Steuer aus der Marge steht seit E-01 in der Voranmeldung (`TaxReader.EntriesAsync` nach `TaxDay` liefert genau ihre Einträge);
  die Vorschau erklärt sie deshalb nicht, und gebucht wird sie hier nicht.
- S-01 (Modul `tax`) steht in `depends`; K-15 und K-21 sind mit M1 fertig.
- Mahngebühren und Zinsen stehen nur auf dem Mahnschreiben (V-10); ohne Konto in der Zuordnung werden sie nicht exportiert.

## Umsetzung

### Wie es bucht

- **Eine Regel für jede Buchung:** `DatevRules` (Domain) macht aus einem Beleg oder einer Zahlung Buchungen, Lücken und das, was draußen bleibt; `DatevAccountPlan` sucht das Konto, `ExtfWriter` schreibt.
  Das Personenkonto steht als Konto, das andere als Gegenkonto. Ein negativer Betrag wird andersherum gebucht, nie mit Vorzeichen.
- **Lieber keine Buchung als eine falsche:** Fehlt ein Konto oder ein Schlüssel, oder ergeben die Buchungen eines Belegs nicht seinen Betrag auf den Cent, ist das eine Lücke, und es gibt keinen Export.
  Eine Rundung des Zahlbetrags (Schweiz, 0,05) ist eine eigene Buchung und braucht ihr Konto. Zwei Belege mit gleichem Belegfeld 1 (36 Zeichen, erlaubte Zeichen) sind auch eine Lücke.
- **Zeitraum nach dem Belegdatum**, bei Zahlungen nach ihrem Tag. Zählt die Steuer in einem anderen Monat (`TaxDay`), sagt es die Vorschau; auf Wunsch stehen Leistungsdatum und Datum der Steuerperiode
  in den Spalten 115 und 116. Gutschriften und Stornos stehen an ihrem eigenen Tag, mit der Nummer des Originals in Belegfeld 2.
- **Dateien:** je Monat ein Buchungsstapel, höchstens 99.999 Buchungen (dann `_2`), nie über den Beginn des Wirtschaftsjahres. `Festschreibung` ist 0. Zeichen, die windows-1252 nicht hat, werden ersetzt.
- **Zahlungen:** Geld auf das Konto der Zahlungsart, Skonto je Steuerfall und Satz aus den Buchungen der Zahlung. Eine Verrechnung bewegt kein Geld und ergibt keine Buchung.
- **Die Steuer passt nicht zum Satz:** DATEV rechnet sie aus Betrag und Satz. Verglichen wird je Steuerfall und Satz; bis zu einem Cent je Position (mindestens 0,02) ist es Rundung und nur ein Hinweis, darüber
  bleibt der Beleg ganz draußen und wird von Hand gebucht. Eine Lücke wäre falsch: Ein freigegebener Beleg lässt sich nicht mehr ändern, der ganze Monat hinge an ihm.
- **Kleinunternehmer:** ein Erlöskonto; was Lieferanten berechnen, ist brutto Aufwand ohne Schlüssel. Ob Vorsteuer galt, entscheidet jeder Beleg für sich: nach der abgeschlossenen Voranmeldung seines Zeitraums
  (`NoInputTax`), nicht nach dem Schalter von heute. Ist keine abgeschlossen und die Firma heute Kleinunternehmer, ist ein Beleg mit Vorsteuer eine Lücke.
- **Eine Stelle entscheidet:** `DatevJudge` sagt je Vorgang, was von ihm noch zu exportieren ist; der Export, die Vorschau und der Hinweis „Aus früheren Monaten" gehen alle danach. Genannt wird nur, was
  eine Buchung oder eine Lücke hat, nie eine Verrechnung und nie etwas, das nur ohne Konto draußen bleibt.
- **Konto des Belegs:** `DatevExportItem` merkt sich das Personenkonto. Zahlung, Skonto, Gutschrift und Storno folgen ihm, auch wenn die Firma inzwischen vom Sammelkonto auf eigene Konten gewechselt hat (oder
  zurück). Kein Kontakt bekommt ein Konto, auf dem als Sammelkonto schon gebucht wurde, und kein Sammelkonto die Nummer eines Kontakts.
- **Anschrift:** Die Stammdaten nehmen den jüngsten Beleg; hat ein früherer Export schon einen jüngeren geschickt, bleibt der Kontakt weg. Ein Storno zählt mit dem Tag des Originals, denn es trägt dessen Anschrift.
- **Kontenrahmen:** Er kommt nur mit einer Vorlage (auch „Eigener Kontenrahmen", der alle Konten entfernt), damit der Kopf der Datei nie einen anderen nennt als die Konten. Die Einstellungen zeigen ihn nur.
- **Formulare von gestern:** Die Zeile eines Kontos bleibt, wenn es entfernt wird; ihre Revision steigt nur. Auch die Vorlage prüft, ob sich seit dem Anzeigen etwas geändert hat (`accountsRevision`).
- **Einmal exportiert:** `DatevExportItem` hat einen eindeutigen Schlüssel je Vorgang; wer gleichzeitig exportiert, wartet an der Sperre und findet nur noch den Rest. Was später dazukam, nennt die Vorschau
  des nächsten Monats (höchstens drei Monate zurück). `TaxDbContext` lehnt jede Änderung an Exporten und Personenkonten ab.
- **ZIP:** entsteht in einer temporären Datei, ein Beleg nach dem anderen. `IFiles.SaveMadeAsync` (neu im Kernel) legt eine Datei ab, die MatBiz selbst gemacht hat; die Grenzen für hochgeladene gelten dort nicht.
- **Rechte:** Eine Quelle exportiert nur, wer ihre Belege lesen darf; Zahlungen von Kunden nennen Rechnungen und brauchen beide Rechte. Dasselbe gilt für das Laden eines Exports.

### Nicht in der Datei

Steht in der Vorschau und als `Nicht-im-Export.csv` im ZIP: Belege und Zahlungen in fremder Währung (nie umgerechnet), ausgebuchte Reste und Mahngebühren ohne Konto, was vor einer Eingangsrechnung schon gezahlt
war (die Rechnung selbst ist ganz gebucht), Belege, deren Steuer nicht zum Satz passt, und das Skonto dazu. Belege ohne Datei (von Hand erfasst oder verloren) sind gebucht; die Vorschau nennt sie als Hinweis, die Liste im ZIP auch. Fremde Währung, unpassende Steuer, Reste und Gebühren gelten nicht als exportiert: Ein Rest oder eine Gebühr folgt, sobald das Konto da ist.

Verbindet ein Vorgang zwei verschiedene Personenkonten (nach dem Wechsel zwischen Sammelkonto und eigenen Konten), bucht der Export nichts um: Die Verrechnung, die spätere Zuordnung eines Rests und deren
Storno stehen einmal je Kontenpaar mit Konto Soll, Konto Haben und Betrag in der Liste. Beim Storno einer Zahlung geht das Geld von dem Konto zurück, auf dem es gebucht war. Bei gleichen Konten steht nichts
in der Liste. Was davon in einem früheren Monat liegt und in keiner Liste stand, nennt die Vorschau als Hinweis `earlier_by_hand`, ebenso Belege mit unpassender Steuer.

### Abweichungen

- Die Einstellungen stehen in einer eigenen Tabelle `tax.DatevSetting` statt unter `tax.datev.*`: Der Einstellungsdienst verlangt `settings.manage`, die Konten gehören aber zu `tax.manage`.
- `DatevAccount` hat eine Spalte `Slot` (Zweck, Steuerfall, Satz, Aufwandsart, Zahlungsart als ein Wort) statt fünf Spalten: ein eindeutiger Schlüssel ohne Sonderfälle für leere Werte.
- Jede Zeile hat ihre eigene Revision, deshalb `SaveAccountsAsync(rows)` ohne eine gemeinsame. Weitere Zwecke: `Rounding`.
- `DatevSettingsInput` hat keinen Kontenrahmen; `POST datev/accounts/template` setzt ihn.
- `IDatevAccounts.ExpenseAsync` und `RevenueAsync` geben Konto und Schlüssel (`DatevTarget`); `ExpenseAsync` nimmt auch Steuerfall, Satz und den Tag der Steuer, weil das Konto davon abhängt.
- Die Seite wählt Monat oder Quartal mit dem Schalter der Steuer; jeder andere Zeitraum bis zu einem Jahr geht über die API.

### Bekannte Grenzen

- Der Export läuft in der Anfrage: Ein Monat mit sehr vielen Belegen dauert entsprechend. Scheitert das Speichern nach dem Ablegen der Datei, bleibt sie ohne Eintrag liegen.
- Der Schalter „Kleinunternehmer" hat kein Datum (S-04). Wer gewechselt hat und die Voranmeldung von davor erst jetzt abschließt, muss ihn dafür kurz zurückstellen, sonst wird sie ohne Vorsteuer abgeschlossen.
- Ist eine Zahlung exportiert, ihre Rechnung aber noch nicht, und wechselt die Firma dazwischen das Sammelkonto, stehen beide auf verschiedenen Konten.
- Das Skonto auf einen Beleg, dessen Steuer nicht passt, steht in der Liste des Exports, in dem die Zahlung war, danach nicht mehr.
- Umbuchungen zwischen zwei Personenkonten muss jemand von Hand buchen; bis dahin sind beide Konten in DATEV nicht ausgeglichen.
- Der Hinweis auf Früheres von Hand bleibt, bis ein Export über den Tag des Vorgangs läuft; stehen in dem Zeitraum sonst keine neuen Buchungen, geht das nur mit einem längeren Zeitraum.
- Eine vor der Eingangsrechnung geleistete Zahlung ist nur ein Hinweis; die Rechnung selbst wird ganz gebucht.
- Die Tabelle der BU-Schlüssel und das Prüfprogramm von DATEV waren nicht zugänglich: Kein Export wurde bisher in DATEV eingelesen.

### Für die Steuerberatung (S-04)

Alles hier ist zu prüfen; die Quelle jedes Kontos steht in `DatevCharts`, die des Formats in `ExtfWriter`.

1. Alle Konten beider Vorlagen und welche davon Automatikkonten sind. Leer geblieben sind: § 13b beim Einkauf, Karte, online und ohne Zahlungsart, Fracht, Ausstattung, steuerpflichtig zu 0 %, Rundung,
   Ausbuchung, Mahngebühr.
2. Die BU-Schlüssel der Steuerfälle (V-03) und ihre vierstellige Schreibweise (`0009`), auch für OSS und § 13b.
3. Personenkonto als Konto und Sachkonto als Gegenkonto: Bezieht sich der Schlüssel auf das richtige?
4. Leistungsdatum und Datum der Steuerperiode (Spalten 115, 116): Soll der Export sie füllen?
5. Belegfeld 2 trägt die stornierte Nummer: Wird dort die Fälligkeit erwartet?
6. Differenzbesteuerung (§ 25a): gebucht wird nur der Erlös auf 8200/4200, nicht die Steuer aus der Marge.
7. Im Voraus berechnete Abos werden nicht abgegrenzt.
8. Stornos sind umgekehrte Buchungen, keine Generalumkehr.
9. Kleinunternehmer: Konten 8192/4184 und 8707/4707 ab 2026.
10. Skonto auf steuerfreie und differenzbesteuerte Umsätze geht auf das allgemeine Skontokonto, nicht steuerbare Umsätze auf 8338/4338.
11. Ausgebuchte Reste mit Steuer: Konto und Berichtigung.
12. Sachkonten mit mehr als vier Stellen bekommen Nullen am Ende; Bereich der Kreditoren ab 70000.
13. `Festschreibung` 0: Die Steuerberatung schreibt selbst fest.
14. Umbuchungen zwischen zwei Personenkonten desselben Kunden oder Lieferanten (`Nicht-im-Export.csv`, Konto Soll und Haben): von Hand buchen, oder soll der Export es tun?

## Geprüft

- Domain: 2967 Tests, davon die neuen unter `Datev/` (Regeln, Zuordnung, Format Zeichen für Zeichen). Server: `DatevExportTests` (39) gegen echte Rechnungen, Zahlungen und Eingangsrechnungen, dazu die ganze
  Steuer, Dateien, Architektur, Texte, Verträge, Migrationen.
- Ende zu Ende: `79-datev.mjs` bei 1360 px hell und 390 px dunkel: Nummern eintragen, Vorlage anwenden, Lücke schließen, exportieren, ZIP lesen.
- Nicht geprüft: das Einlesen in DATEV.
