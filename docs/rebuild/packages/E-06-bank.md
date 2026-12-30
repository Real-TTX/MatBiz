---
id: E-06
title: Bank: Umsätze lesen und zuordnen
phase: E
lane: server
repo: MatBiz
size: M
depends: [V-10]
status: fertig
---

# E-06 · Bank: Umsätze lesen und zuordnen

## Ziel

Die Buchhaltung lädt den Kontoauszug als Datei hoch (CSV jeder Bank, CAMT, MT940), und MatBiz ordnet die Umsätze den offenen Rechnungen
zu: eindeutige Treffer von selbst, alle anderen als Vorschlag mit Begründung. Aus einer Zuordnung wird eine Zahlung im Modul
`payments`; niemand tippt Zahlungseingänge mehr ab. Leser und Zuordnung kommen aus MatBill, wo sie im Betrieb sind, und werden zu
gemeinsamem Code statt zu einer zweiten Kopie.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3, 5.1, 9; `research/06-matbill-und-rechnungscode.md`, Abschnitte 2 und 5.
- Repo MatBill, Stand `origin/dev` (nur lesen: `git -C ../MatBill show origin/dev:<Pfad>`):
  - `src/MatBill.Core/Banking/StatementLine.cs`: `StatementLine` (Betrag mit Vorzeichen, Eingang positiv), `Fingerprint`,
    `StatementDedup.Keys` (zwei gleiche Umsätze an einem Tag bleiben zwei, dieselbe Datei noch einmal bringt nichts Neues), `SepaPurpose`.
  - `src/MatBill.Core/Banking/CsvStatement.cs`: `CsvTable`, `CsvMapping`, `CsvStatement.Decode` (UTF-8 oder Windows-1252), `Read`
    (Kontozeilen über der Kopfzeile), `Guess` (Spalten erraten), `Lines`, `StatementProblem` (Probleme als Textschlüssel).
  - `src/MatBill.Core/Banking/BankFormats.cs`: `StatementFormats.Detect`, `CamtStatement.Read` (camt.052, .053, .054, DTD verboten),
    `Mt940Statement.Read`, `Info86`, `StatementInfo` (IBAN, Saldo, Saldodatum).
  - `src/MatBill.Core/Banking/PaymentMatcher.cs`: `OpenItem`, `PaymentInfo`, `MatchCandidate`, `MatchReason`,
    `PaymentMatcher.Candidates` und `Auto` (`AutoThreshold = 80`, `AutoMargin = 20`).
  - `src/MatBill/Services/BankingService.cs` (`BankingService.Read`, `ImportAsync`; `MatchingService` mit `CandidatesAsync`,
    `AutoMatchAsync`, `AssignAsync`, `UnassignAsync`, `IgnoreAsync`) nur als Ablauf, die Datei hängt am `MbDbContext`;
    `src/MatBill/Data/Entities/Finance.cs` (`BankAccount`, `BankTransaction`, `BankImport`, `MatchState`); Seiten unter
    `src/MatBill/Pages/Banking/`; `tests/MatBill.Tests/Core/BankingTests.cs`: elf Tests, die mitkommen.
- Pakete V-10 (Zahlungen, offene Posten, Skonto) und W-04 (`PayAsync` der Eingangsrechnung), jeweils der Abschnitt „Dienste“.

## Umfang

1. Gemeinsamer Code: die vier Dateien aus `MatBill.Core/Banking` nach `src/MatBiz.Domain/Banking/` (Namensraum `MatBiz.Domain.Banking`)
   übernehmen. Sie sind rein (kein EF, kein Web) und liegen damit im NuGet-Paket `MatBiz.Domain`, das auch der Desktop-Client nimmt.
   Anzupassen sind nur: `OpenItem.Id` wird `Guid` (die `AppId`), die Textschlüssel heißen `bank.problem.*` und `bank.reason.*`, und
   `Amount.TryParse`/`ParseOr` kommen weiter aus `MatBill.Domain` (V-04 bindet das Paket ein). Die Punkte des `PaymentMatcher` bleiben.
2. Projekt `src/Modules/MatBiz.Bank` (`Models/`, `Data/` internal mit Schema `bank`, `Business/`) mit `BankModule : IBizModule`: Id `bank`,
   `Tier = Extension`, Bereich „Finanzen“, `Requires = [payments]`, `Uses = [purchasing]`, Symbol `landmark` (prüfen: Symbolsatz von MatUi).
3. Bankkonten: Name, IBAN, BIC, Bank, Währung, aktiv. Das Geschäftskonto aus den Stammdaten der Firma (K-02) wird beim Einschalten
   als erstes Konto vorgeschlagen (`OnEnabledAsync` legt es an, wenn noch keines da ist).
4. Einlesen in drei Schritten wie in MatBill: Datei wählen, Vorschau (Format erkannt, bei CSV die Spaltenzuordnung zum Ändern,
   Probleme je Zeile), Übernehmen. `ImportAsync` schreibt neue Umsätze, zählt bekannte als Dubletten (`ImportKey` aus
   `StatementDedup.Keys`), setzt Saldo und fehlende IBAN aus der Datei und merkt sich die Spaltenzuordnung je Konto, solange die
   Kopfzeile gleich bleibt. Die Datei selbst wird als Anhang des Imports abgelegt (K-15).
5. Zuordnen: Für einen Umsatz liefert `CandidatesAsync` die Vorschläge aus `PaymentMatcher.Candidates`. Eingänge werden gegen offene
   Ausgangsrechnungen geprüft, Ausgänge gegen offene Eingangsrechnungen (nur wenn `purchasing` an ist). Die offenen Posten kommen über
   `IReceivablesReader.OpenAsync(asOf)` aus `MatBiz.Contracts/Payments` (V-10; prüfen: `OpenItemDto` trägt Belegnummer, Kontakt, IBAN
   des Kontakts und offenen Betrag) und für Eingangsrechnungen über den Lese-Vertrag aus W-04 (prüfen: Name).
6. Buchen: `AssignAsync` legt über den Schreib-Vertrag `IPaymentBooking.RecordAsync(source, key, PaymentInput)` aus
   `MatBiz.Contracts/Payments` (V-10) eine Zahlung an (`source` = `bank`, `key` = `AppId` der Zuordnung; Datum = Buchungstag, Betrag,
   Art „Überweisung“) und merkt sich deren `AppId`. Teilzahlung und Skonto entscheidet
   `payments` nach seinen Regeln; ein Umsatz kann auf mehrere Rechnungen verteilt werden (Sammelüberweisung), die Summe der Teile ist
   höchstens der Betrag des Umsatzes. `UnassignAsync` nimmt die Zahlung über `IPaymentBooking.ReverseAsync` zurück.
7. Von selbst zuordnen: nach jedem Import und auf Knopfdruck läuft `AutoMatchAsync`; es bucht nur, was `PaymentMatcher.Auto` als
   eindeutig liefert (mindestens 80 Punkte und 20 Abstand zum zweiten). Schaltbar mit der Einstellung `autoMatch`.
8. Ignorieren mit Notiz (Gebühren, private Entnahmen, Umbuchungen) und Zurückholen. Ein Umsatz wird nie geändert und nie gelöscht.
9. Seiten in `src/MatBiz.Web/Areas/bank/Pages`: `Index` (Konten mit Saldo, darunter die Umsätze mit Filter offen, zugeordnet,
   ignoriert; Listen-Baukasten K-12), `Import` (drei Schritte), `Transaction` (ein Umsatz mit Vorschlägen und ihren Gründen),
   `Accounts/Edit`. Kachel „Offene Umsätze“ (`ITile`), Reiter „Bankumsätze“ an der Rechnung (`IRecordTabs`).
10. API in `src/MatBiz.Web/Api/bank`, Texte in `Resources/Texts/bank.de.json` und `bank.en.json`, Tests, Vertragsdateien.

### Daten

Schema `bank`, Pflichtspalten aus ARCHITECTURE 5.1; Rechnung und Zahlung nur als `AppId` ohne Fremdschlüssel.

- `BankAccount`: `Name`, `Iban` (je Firma eindeutig), `Bic`, `BankName`, `Currency`, `Balance`, `BalanceDate`, `CsvMapping` (jsonb), `IsActive`.
- `BankImport`: `BankAccountId`, `Source` (csv, camt, mt940), `FileName`, `FileId`, `ImportDate`, `Total`, `Added`, `Duplicates`, `Matched`.
- `BankTransaction`: `BankAccountId`, `BankImportId`, `BookingDate`, `ValueDate`, `Amount` numeric(18,2) mit Vorzeichen, `Currency`,
  `CounterpartyName` (300), `CounterpartyIban` (40), `Purpose` (2000), `EndToEndId` (100), `ImportKey`, `State` (Open, Matched,
  Ignored), `MatchedAutomatically`, `MatchScore`, `Note`. Eindeutig: `BankAccountId` + `ImportKey`.
- `BankAllocation`: `BankTransactionId`, `ItemKind` (invoice, incoming), `DocumentId`, `DocumentNumber`, `Amount`, `PaymentId`.

### Dienste (Business)

- `BankAccountService`: `ListAsync()`, `FindAsync(id)`, `SaveAsync(BankAccountInput)`, `DeactivateAsync(id, revision)`.
- `StatementImportService`: `PreviewAsync(accountId, bytes, CsvMappingDto?)` → `ImportPreviewDto`, `ImportAsync(accountId, bytes,
  fileName, CsvMappingDto?)` → `BankImportDto`, `ImportsAsync(accountId)`.
- `MatchingService`: `ListAsync(TransactionQuery)`, `FindAsync(id)`, `CandidatesAsync(id)`, `AssignAsync(id, AllocationInput[])`,
  `UnassignAsync(id)`, `IgnoreAsync(id, note)`, `ReopenAsync(id)`, `AutoMatchAsync(ids?)` → Anzahl.
- DTOs in `MatBiz.Contracts/Bank`: `BankAccountDto`, `BankAccountInput`, `BankTransactionDto`, `TransactionQuery`, `MatchCandidateDto`
  (Beleg, Punkte, Gründe als Textschlüssel), `AllocationInput`, `ImportPreviewDto`, `CsvMappingDto`, `BankImportDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/bank`, `/bank/Import`, `/bank/Transaction`, `/bank/Accounts/Edit` |
| API | unter `/api/apps/v1/bank`: `GET/POST accounts`, `GET/PUT/DELETE accounts/{id}`, `POST accounts/{id}/imports/preview`, `POST accounts/{id}/imports`, `GET accounts/{id}/imports`, `GET transactions`, `GET transactions/{id}`, `GET transactions/{id}/candidates`, `POST transactions/{id}/assign`, `POST transactions/{id}/unassign`, `POST transactions/{id}/ignore`, `POST transactions/{id}/reopen`, `POST transactions/auto-match` |
| Rechte | `bank.read`, `bank.import`, `bank.match`, `bank.manage` (Konten) |
| Ereignisse | `bank.statement.imported`, `bank.transaction.matched`, `bank.transaction.unmatched` (veröffentlicht) |
| Einstellungen | `autoMatch` (Vorgabe an) |
| Erweiterungspunkte | `ITile` „Offene Umsätze“, `IRecordTabs`; Feature `bank` |

## Nicht im Umfang

- Zahlungen, offene Posten, Skonto-Regeln und Mahnwesen selbst: V-10. Dieses Paket ruft nur dessen Verträge.
- Eingangsrechnungen und ihre Zahlung: W-04. Ist `purchasing` aus, bleiben Ausgänge Vorschläge ohne Ziel und lassen sich nur ignorieren.
- Abruf beim Kreditinstitut (PSD2 über Enable Banking wie `EnableBanking.cs` in MatBill, FinTS/EBICS), SEPA-Überweisungsdateien und
  Lastschriften: je ein Vorschlagspaket; der Abruf braucht einen Vertrag mit einem Anbieter und Schlüssel des Inhabers.
- Buchungssätze „Bank an Forderung“: E-11 (reagiert auf die Ereignisse von `payments`). Konten im DATEV-Export: S-02.
- Eine Ausgabe direkt aus einem Umsatz anlegen (`CreateExpenseAsync` in MatBill): nicht übernommen. MatBill und MatBillDesktop auf
  den gemeinsamen Code umstellen: kein Paket dieses Plans; als Vorschlag anlegen, dort nichts ändern.

## Fertig, wenn

- [x] Die elf Tests aus `tests/MatBill.Tests/Core/BankingTests.cs` laufen als `BankingTests` in den Domain-Tests und sind grün, darunter
      `Two_equal_bookings_on_one_day_stay_two_and_the_same_file_again_brings_nothing_new` und `Number_and_amount_assign_by_themselves`.
- [x] `BankImportTests.The_same_file_twice_adds_nothing_and_counts_duplicates` gegen PostgreSQL, auch bei zwei gleichzeitigen Importen.
- [x] `BankMatchingTests.A_clear_incoming_payment_becomes_one_payment_on_its_invoice`: Rechnung ausstellen, CAMT-Datei mit Nummer im
      Verwendungszweck einlesen, die Rechnung ist bezahlt, der Umsatz steht auf `Matched` mit `MatchedAutomatically`.
- [x] `BankMatchingTests.An_amount_alone_is_only_a_suggestion`, `…Unassigning_takes_the_payment_back`, `…One_transfer_pays_two_invoices`.
- [x] `BankApiTests`: `403` ohne Recht, `404 module_off`; eine CSV ohne erkennbare Spalten liefert Probleme mit `code`, keinen Fehler 500.
- [x] Ende zu Ende im Rahmen aus F-06: Konto anlegen, Beispiel-CSV der Demodaten „Klangwerk“ einlesen, Spalten bestätigen, ein Umsatz
      ist von selbst zugeordnet, einer wird von Hand zugeordnet, einer ignoriert; die Seiten sind bei 390 px bedienbar.
- [x] Modul aus: Menü, Seiten, API und Kachel weg, Umsätze und Zuordnungen bleiben; die gebuchten Zahlungen in `payments` bleiben auch.
- [x] Texte deutsch und englisch (auch `bank.problem.*`, `bank.reason.*`), Vertragstest aktualisiert, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Der gemeinsame Code liegt in `MatBiz.Domain` (ein Paket, das Server und Client ohnehin nehmen); das Repo MatBill wird nicht
  geändert, MatBill kann ihn später von dort beziehen. `MatBill.Core` ist kein NuGet-Paket (es enthält auch TOTP und den
  Invoiz-Import) und wird nicht als Ganzes eingebunden.
- Gebucht wird nur über den Schreib-Vertrag `IPaymentBooking` aus V-10 (`RecordAsync`, `ReverseAsync`, mit Idempotenzschlüssel);
  `payments` wird aus diesem Branch nicht geändert.
- Bank-Modul und `payments` schreiben in zwei Schemas, also nicht in einer Transaktion. Reihenfolge: erst die `BankAllocation` ohne
  `PaymentId` speichern, dann die Zahlung mit der `AppId` der Zuordnung als Schlüssel anlegen, dann `PaymentId` eintragen und den
  Umsatz auf `Matched` setzen. Ein Abbruch dazwischen heilt beim nächsten Aufruf, weil derselbe Schlüssel dieselbe Zahlung liefert.
- CAMT wird mit verbotener DTD und ohne Resolver gelesen (`CamtStatement.Read`); das bleibt so. Dateigröße begrenzen (Vorgabe 10 MB).
- Aufbewahrung (Recherchebericht 09: acht Jahre für Buchungsbelege): Die eingelesene Datei bleibt als Anhang, Umsätze werden
  ignoriert statt gelöscht. Passt die Währung eines Umsatzes nicht zum Beleg, wird nur vorgeschlagen, nie von selbst gebucht.

## Umsetzung

### Anders als geplant

- **Stand von MatBill:** Die vier Dateien kommen aus `origin/main` (dort läuft MatBill). `OpenItem.Id` ist ein `Guid`; die Punkte sind dieselben. Neu ist nur, dass ein Partner mehrere
  bekannte IBANs haben kann (`PartyIbans`), dass die offenen Posten einmal aufbereitet werden (`OpenItemSet`), damit 10 000 Umsätze gegen 10 000 Rechnungen in Sekunden durch sind, und dass Zweifel
  zurückhalten (siehe „Im Zweifel entscheidet eine Person“).
- **Fehler, die beim Übernehmen auffielen** und hier behoben sind (in MatBill nicht): Der Saldo einer CAMT-Datei verlor sein Minus; eine Sammelbuchung wurde auch dann in ihre Teile zerlegt, wenn
  sie zusammen nicht den Betrag ergaben; zwei Umsätze mit derselben Bankreferenz wurden zu einem; ein unlesbarer Betrag in einer Soll-/Haben-Spalte wurde ein Umsatz über 0; ein sehr langer
  Betrag in einer MT940-Datei brach das Lesen ab.
- **Namen der DTOs:** `StatementAccountDto`, `StatementPreviewDto`, `StatementImportDto`, `BankMatchDto`, `BankAllocationInput`, weil `BankAccountDto` und `MatchCandidateDto` in den Verträgen schon
  vergeben sind. Statt `TransactionQuery` gilt der Listen-Baukasten (`ListRequest`).
- **Symbol** `book` (das Kontobuch): `landmark` gibt es im Symbolsatz von MatUi nicht, und `currency` gehört im Menü den Rechnungen. `Uses` nennt neben `purchasing` auch `contacts` (Namen und IBANs der Partner).
- **Zwei Schritte statt eines Klicks:** Wer von Hand zuordnet, wählt auf einer eigenen Seite die Rechnungen und prüft danach Beträge und Skonto (`/bank/Assign`). Auch Aufheben, Beiseitelegen und
  der Reiter der Rechnung haben eigene Seiten (`/bank/Unassign`, `/bank/Ignore`, `/bank/Document`). In einer Tabelle wird nichts eingegeben.
- **Zusätzlicher Endpunkt** `GET transactions/{id}/proposal`: was der Umsatz von den gewählten Rechnungen begleicht und wie viel Skonto am Buchungstag gilt.

### Wie gebucht wird

- **Höchstens einmal:** Wer einen Umsatz ändert, hält ihn (Sperre in PostgreSQL je Umsatz, nach 20 Sekunden `busy`). Zuerst wird die Zuordnung ohne Zahlung gespeichert, dann die Zahlung unter ihrem Namen
  gebucht, dann beides verbunden. Bricht der Server dazwischen ab, bucht der nächste Aufruf unter demselben Namen und bekommt dieselbe Zahlung. Lehnt das andere Modul ab, verschwindet die Zuordnung.
- **Ausgangsrechnungen** laufen über `IPaymentBooking` (Quelle `bank`, Schlüssel = `AppId` der Zuordnung), **Eingangsrechnungen** über `IPayablesBooking.PayAsync` mit derselben `AppId` als eigener Id.
- **Zugeordnet** ist ein Umsatz erst, wenn die Teile genau seinen Betrag ergeben. Ein Rest bleibt offen, oder er wird mit einem Schalter Guthaben des Kunden (nur bei Rechnungen eines Kunden).
- **Von selbst** wird nur gebucht, was mindestens 80 Punkte und 20 Abstand hat **und** genau den offenen Betrag trifft, in derselben Währung. Skonto, Teilbeträge, Gutschriften von Lieferanten, ein Umsatz,
  den jemand schon einmal gelöst hat, und die Fälle im nächsten Abschnitt warten auf eine Person.
- **Storno an der Rechnung:** Wird eine Zahlung in `payments` oder `purchasing` zurückgenommen, ist auch der Umsatz wieder offen (`payments.payment.reversed`, neu `purchasing.payment.reversed` mit
  dem Recht `purchasing.invoices.read`). War das Modul in der Zeit aus, holt es das beim Einschalten nach (`MatchingService.CatchUpAsync`).

### Im Zweifel entscheidet eine Person

Eine falsche Buchung ist schlimmer als eine fehlende. Diese Fälle sind deshalb nur ein Vorschlag:

- **Der Zweck nennt einen anderen Beleg** (`DocumentNumbers.NamesAnother`, Grund `bank.reason.OtherNumber`). Es gibt zwei Fälle:
  - **Die eigene Nummer steht da**, mit oder ohne Buchstaben („2026-0042“): Gebucht wird ohnehin nur der genaue offene Betrag. Zweifel macht nur eine andere Nummer mit denselben Buchstaben, eine andere
    hinter „Rechnung“, „Rg.“, „RE“ oder eine Aufzählung direkt vor oder hinter der eigenen („+ 0043“, „und 2026-0043“). Auftrag, Lieferschein, Angebot, Vertrag, Projekt, Zeiträume, Tage und Referenzen stören nicht.
  - **Die eigene Nummer fehlt:** Jede Nummer derselben Art wartet, auch ohne Buchstaben, ebenso jede Nummer hinter „Rechnung“, „Rg.“ oder „Nr.“. Tage, Beträge mit Währung, IBAN, Kundennummern und Mandate zählen nicht;
    bei Nummern wie 2026-10-04 zählt „2026-10-03“ als Nummer.
  - **Es warten weiter:** eine abgekürzte eigene Nummer („Rechnung 0042“), dieselben Ziffern mit anderen Buchstaben („GS-2026-0042“), ohne die eigene Nummer auch „Beitrag 2025/2026“ und „20261003“, und bei Nummern
    ohne Gruppen (RE-10042) eine gleich lange Zahl direkt dahinter (Postleitzahl). Die Schreibweisen stehen als Tabellen in `MatchDoubtTests`.
- **Das Geld kam vor dem Datum der Rechnung** und der Zweck nennt ihre Nummer nicht.
- **Die IBAN ist nur gelernt:** Was Zuordnungen von Hand über ein Konto verraten, gibt Punkte im Vorschlag, bucht aber nie. Führt eine IBAN zu mehreren Kontakten (PayPal, Klarna) oder gehört sie der Firma
  selbst, zählt sie gar nicht. Von selbst zählt nur die IBAN am Kontakt oder auf der Eingangsrechnung.
- **Der Umsatz ist wohl schon da** (`MaybeTwice`, `maybeDuplicate`): Tag und Betrag stehen schon aus einer anderen Datei da, und diese Datei enthält jenen Umsatz nicht. Banken schreiben denselben Umsatz je nach
  Export anders. Das gilt auch für eine Sammelbuchung, die einmal als Summe und einmal in ihren Teilen kommt (`BatchTotal` an den Teilen), in beiden Reihenfolgen. Die Vorschau zählt sie, die Seite des
  Umsatzes sagt es.

### Fremde Dateien

- Höchstens 10 MB und 10 000 Umsätze; keine DTD, kein Resolver; begrenzte Tiefe, Feldlängen und Spalten. UTF-8, UTF-16 und Windows-1252. Was nicht zu lesen ist, wird ein Problem mit `code` und Zeile,
  nie ein Fehler 500.
- Zwischen Vorschau und Übernahme liegt die Datei höchstens eine Stunde unter einem zufälligen Namen im Ordner der Firma. Danach ist sie Anhang des Imports. Eine CSV in
  Windows-1252 wird als UTF-8 abgelegt, eine MT940 als `.txt`.
- Dieselbe Datei zweimal, auch im selben Moment: ein eindeutiger Index je Konto über `ImportKey`, dazu eine Sperre je Konto. Der Schlüssel enthält Referenz **und** Tag, Betrag, Name und Zweck, damit zwei
  Zahlungen unter einer Sammelreferenz ihre Schlüssel behalten; Platzhalter wie `NOTPROVIDED` sind keine Referenz.
- Die eigene IBAN neben dem Auftraggeber zählt nicht zum Schlüssel. Wurde ein Umsatz gelesen, bevor die IBAN des Kontos bekannt war, gilt auch der Schlüssel mit ihr; jeder gespeicherte Umsatz steht dabei
  für genau einen der Datei.
- **Wessen Umsätze:** Dateien mit mehreren Konten geben nur die des gewählten her (`StatementAccounts`: IBAN, BLZ und Konto, bloße Nummer; CSV über die Spalte des eigenen Kontos). Passt keines, kommt
  `several_accounts` oder `wrong_account`; auch dann, wenn das gewählte Konto noch keine IBAN hat und die Datei einem anderen Konto der Firma gehört.
- **Nichts fällt still weg:** Eine Zeile mit Inhalt, deren Tag oder Betrag nicht zu lesen ist, wird mit ihrer Zeile in der Datei genannt. Der 30. Februar mancher Banken ist der letzte Tag des Monats, ein
  unlesbarer Wertstellungstag fehlt.
- **CSV der Banken:** Sparkasse, DKB, Commerzbank, Deutsche Bank, Postbank, ING und Volksbank stehen mit ihren Kopfzeilen in `BankExportTests`. Die Kopfzeilen sind aus dem Gedächtnis nachgebaut und an
  keinem echten Export geprüft. Hat eine Bank zwei Namensspalten (DKB), gilt bei Eingängen der Zahler, bei Ausgängen der Empfänger.
- Wartende Dateien räumt alle 15 Minuten ein Job weg (`StatementCleanup`), auch die einer Firma, die das Modul ausgeschaltet hat.

### Offen für später

- Erstattungen an Kunden und Anzahlungen ohne Rechnung lassen sich nur beiseitelegen.
- MatBill hat die oben genannten Fehler noch; das ist ein Vorschlag für das Repo MatBill.

### Für spätere Pakete

- Ereignisse `bank.statement.imported`, `bank.transaction.matched` und `.unmatched` (mit Zuordnungen, `paymentId` und Restbetrag) in `MatBiz.Contracts/Bank`; Buchungssätze (E-11) folgen den Ereignissen von
  `payments` und `purchasing`, nicht diesen.
- Ein Abruf bei der Bank (PSD2, FinTS) kann seine Umsätze als `StatementLine` über denselben Weg einlesen; `StatementImportService` prüft Dubletten und ordnet zu.
- Das Modul ist eine Erweiterung: Ein laufender Server erfährt nicht, dass `--demo` in einem anderen Prozess es eingeschaltet hat. Der Ablauf `74-bank` schaltet es deshalb selbst ein, wie `65-automation`.

### Geprüft

- Gegen PostgreSQL: `BankImportTests`, `BankMatchingTests` (gleichzeitig, wiederholt, Abbruch dazwischen, aufgeteilt, Skonto, zu viel, zu wenig, zurück, gesperrter Monat), `BankApiTests` (Rechte, fremde Firma, Modul
  aus, kaputte Dateien) und `BankPageTests`; ohne Datenbank `BankingTests`, `HostileStatementTests`, `BankExportTests` und `MatchDoubtTests`.
- `BankFactory.AgreeAsync` vergleicht nach jedem Schritt Umsatz, Zuordnungen und Zahlungen auf den Cent.
- `BankDoubtTests`, `BankExportTests` und `MatchDoubtTests` halten jeden Befund der Durchsicht fest.
- Ende zu Ende `74-bank` bei 1360 px hell und 390 px dunkel, jedes Bild angesehen.
- Die Demodaten haben jetzt sechs Zahlungen und vier bezahlte Rechnungen (eine über die Bank).
