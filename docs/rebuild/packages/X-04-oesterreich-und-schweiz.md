---
id: X-04
title: Österreich und Schweiz
phase: X
lane: server
repo: MatBiz
size: L
depends: [V-03]
status: fertig
---

# X-04 · Österreich und Schweiz

## Ziel

Eine Firma mit Sitz in Österreich oder der Schweiz arbeitet mit MatBiz: eigene Steuersätze und Steuerfälle, die Pflichtangaben und
Formate des Landes, Schweizer Franken mit Rundung auf fünf Rappen. Das Modell sieht beide Länder seit V-03 vor; hier bekommen sie
ihre Daten und ihre Formate. Dies ist ein Ausblick; vor dem Start wird je Land ein Paket geschnitten.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitt 5.3; `research/09-erp-markt-und-recht.md`, Abschnitt 2 „Austria and Switzerland“.
- Paket V-03: `TaxProfile(Country, Currency, CashRounding, Rates, Cases, SmallBusinessLimits)`, `TaxProfiles.Find`, `TaxProfile.With`,
  Satzklassen als Schlüssel. Pakete V-04 (`ITaxProfileSource`, `Currency` am Beleg), K-02 (`Company.Country`), V-07, V-08, S-01, E-10.

## Umfang

Warum später: Deutschland muss vollständig sein (M3 und M6), und jedes Land braucht jemanden vor Ort, der Belege und Meldungen prüft.

1. Österreich, Daten: `TaxProfiles.Austria` mit den Sätzen 20, 13 und 10 % (im Bericht „[K]“) und 4,9 % auf ausgewählte
   Grundnahrungsmittel seit 1.7.2026 (BGBl. I 37/2026, im Bericht geprüft), Kleinunternehmergrenze 55.000 EUR mit 10 % Toleranz
   (geprüft), Steuerfälle mit Hinweistexten und Kennzahlen der österreichischen Voranmeldung (U30; prüfen, nicht im Bericht).
2. Österreich, Formate: ebInterface für Rechnungen an den Bund („[K]“) als weiteres `EInvoiceFormat` in V-08; landesübliche Kennungen
   der Firma (prüfen). Die Registrierkasse (RKSV, „[K]“) gehört zur Kasse und wird mit X-05 zusammen geschnitten.
3. Schweiz, Daten: `TaxProfiles.Switzerland` mit 8,1, 2,6 und 3,8 %, `CHF`, `CashRounding = 0.05`, kein OSS (alles „[K]“); Steuerfälle (prüfen).
4. Schweiz, Formate: QR-Rechnung als Zahlteil im PDF (V-07) mit strukturierter Anschrift, Typ S, seit 21.11.2025 allein zulässig
   (im Bericht geprüft); QR-IBAN und Referenz in den Bankdaten der Firma; eBill später.
5. Querschnitt: Währung der Firma statt fest EUR in Belegkern, Zahlungen, Auswertungen und DATEV-Export (der entfällt außerhalb DE);
   Rundung des Zahlbetrags nach `CashRounding`; Texte de-AT und de-CH (kein „ß“, „Mehrwertsteuer“); Seite „Steuer“ nach Länderprofil.
6. Branchen und Demodaten: je Land eine Beispielfirma; die Editionen aus B-01 bis B-04 tragen das Steuerprofil als Feld.

## Nicht im Umfang

Lohn, Buchhaltung nach UGB oder OR, Meldung an FinanzOnline oder die ESTV, Liechtenstein, Französisch und Italienisch, Fremdwährung je Beleg.

## Fertig, wenn

- [x] Je Land ein Paket mit eigenem „Fertig, wenn“; jede Zahl des Profils trägt ihre Quelle und das Datum der Prüfung.
      Die beiden Länder sind unten als eigene Abschnitte „Österreich“ und „Schweiz“ mit eigenem „Fertig, wenn“ geschnitten; was erst nach
      V-08, V-10, S-01, S-02, W-05 und den B-Paketen geht, steht als Vorschlag in P-17 (Österreich) und P-18 (Schweiz). Quellen: Tabelle
      „Quellen“ unten und im Code `TaxRate.Source`, `TaxCase.Source`, `SmallBusinessLimit.Source`, `TaxProfile.Sources` (Test
      `CountryProfileTests.Every_value_names_its_source_and_what_is_to_check`).
- [x] Tabellentests der Steuer-Engine je Land (Sätze mit Gültigkeit, jeder Steuerfall, Kleinunternehmergrenze) in den Domain-Tests:
      `tests/MatBiz.Domain.Tests/Tax/CountryProfileTests.cs`, dazu `VatIdTests.Austrian_and_swiss_numbers_have_their_form`.
- [x] Ein Beleg in CHF rundet den Zahlbetrag auf 0,05; die QR-Rechnung besteht die Prüfung eines Validators. Validator: der Decoder der
      Bibliothek SwissQRBill (`QRBill.DecodeQrCodeText`, prüft gegen die Swiss Implementation Guidelines QR-bill), angewandt auf den QR-Code,
      der mit ZXing aus dem gedruckten Seitenbild (PNG, 200 dpi) zurückgelesen wird, dazu die Regeln der Richtlinie im Test ausgeschrieben
      (Kopf, Adresstyp S, Betrag, Referenz mit Prüfziffer modulo 10 rekursiv bzw. ISO 11649, Trailer): `SwissQrBillTests`. Das
      Validierungsportal von SIX (Hochladen eines PDF) ist nicht benutzt; das bleibt eine Prüfung von Hand vor dem ersten echten Anwender.
- [x] Eine Firma in Wien und eine in Zürich durchlaufen Kontakt bis Zahlung von Ende zu Ende; die deutsche Firma daneben bleibt gleich.
      Abweichung: bis „ausgestellt und gedruckt, Zahlbetrag bereit“ (`CountryDocumentTests`); die Zahlung selbst gibt es erst mit V-10, die
      dann `DocumentTotalsDto.Payable` nimmt (P-17, P-18). Rechnungsarten gibt es erst mit V-09; der Test nimmt die Testbelegart `test.bill`.
- [x] Kein Modul enthält ein `if (country == …)`: Ein Architekturtest sucht danach (`CountryTests`, Regel `ArchitectureRules.CountryBranches`
      über Module, MatBiz.Web, Kern und Host); alles Landesspezifische steht im Profil.

## Österreich

Stand nach X-04: Firma mit Land `AT` bekommt `TaxProfiles.Austria` (EUR), die Sätze 20/10/13 % und 4,9 % ab 1.7.2026, alle 14 Steuerfälle
mit österreichischen Hinweisen und Kennzahlen der U 30, soweit sie in den amtlichen Erläuterungen stehen, die Kleinunternehmergrenze
55.000 EUR brutto mit 10 % Toleranz, die Form der UID-Nummer (`ATU` und acht Ziffern), eine Beispielfirma „Alpenklang Handels GmbH“ in Wien.

Fertig, wenn:

- [x] Sätze mit Gültigkeit: `standard` 20 %, `reduced` 10 %, `reduced-second` 13 % ab 2021-01-01, `basic-food` 4,9 % ab 2026-07-01 (davor
      `tax_rate_missing`), `restaurant-food` und `accommodation` 10 %; `zero` gibt es nicht (`tax_class_unknown`).
- [x] Jeder Fall hat Kategorie, Hinweis (wo § 11 einen verlangt), Voraussetzungen und `ToCheck`; `Suggest` und `Check` je Fall als Tabelle.
- [x] Kleinunternehmergrenze 55.000 / 60.500 EUR, `Gross = true`, ab 2025-01-01.
- [x] Eine Firma in Wien schreibt an einen Kunden in Graz (20 % und 4,9 %) und an einen in München (innergemeinschaftliche Lieferung mit
      österreichischem Hinweis); Beleg in EUR, ohne Rundung, ohne Zahlteil.
- [ ] Offen in P-17: ebInterface (nach V-08), Kennzahlen der U 30 ohne Lücke (S-01, S-04), RKSV (mit X-05), de-AT in der Oberfläche,
      Zahlungen und Auswertungen (V-10, W-05), Seite „Steuer“ (S-01), Steuerprofil in den Editionen (B-01 bis B-04).

## Schweiz

Stand nach X-04: Firma mit Land `CH` bekommt `TaxProfiles.Switzerland` (CHF, Rundung 0,05), die Sätze 8,1 / 2,6 / 3,8 % ab 2024-01-01, die
Fälle ohne EU-Fälle und ohne OSS, „MWST“ als Wort der Steuer auf dem Papier, die Form der UID (`CHE` und neun Ziffern, `MWST`/`TVA`/`IVA`
dahinter), die QR-Rechnung als eigene letzte Seite ausgestellter, fälliger Belege, eine Beispielfirma „Seeklang AG“ in Zürich mit QR-IBAN.

Fertig, wenn:

- [x] Sätze mit Gültigkeit: `standard` 8,1 %, `reduced` 2,6 %, `accommodation` 3,8 % ab 2024-01-01 (davor `tax_rate_missing`).
- [x] Fälle `taxable`, `exempt`, `small-business`, `export`, `outside-scope`, `margin`, `input`, `input-reverse-charge` (Bezugsteuer),
      `input-none`; ein EU-Fall gibt `tax_case_unknown`. `Suggest`: jedes andere Land ist Ausland (Ware → `export`, Leistung → `outside-scope`,
      auch an Private: `TaxProfile.ServiceToConsumerAbroad`).
- [x] Kleinunternehmen: 100.000 CHF (Art. 10 Abs. 2 lit. a MWSTG), wie das Jahr bemessen wird, ist zu prüfen (`ToCheck`).
- [x] Zahlbetrag auf 0,05 gerundet (`DocumentTotals.Rounding`/`Payable`, `DocumentTotalsDto.Rounding`/`Payable`, Zeilen „Rundung“ und
      „Zahlbetrag“ im PDF); die Steuer bleibt ungerundet.
- [x] QR-Rechnung: Zahlteil mit Empfangsschein, Adresstyp S, QR-IBAN mit QR-Referenz aus der Belegnummer, IBAN mit Creditor Reference (RF);
      Entwürfe bekommen keinen Zahlteil; Daten, die die Prüfung nicht bestehen (IBAN außerhalb CH/LI, Anschrift ohne Ort), drucken den Beleg
      ohne Zahlteil statt mit einem falschen.
- [x] Empfangsschein und Zahlteil in Liberation Sans 2.1.5 (SIL OFL 1.1, eingebettet, `THIRD-PARTY-NOTICES.md`), Größen nach der Richtlinie;
      der übrige Beleg bleibt in Lato.
- [ ] Offen in P-18: Ziffern der MWST-Abrechnung (amtliche Quelle nicht geöffnet), BESR-ID/Referenzpräfix in den Bankdaten, eBill,
      de-CH in der Oberfläche, Zahlungen mit QR-Referenz (V-10, E-06), Prüfung im Validierungsportal von SIX.

## Quellen

Gelesen am 22.12.2026. „zu prüfen“ heißt: Feld steht in `ToCheck`, eine Steuerberatung bestätigt es (S-04).

| Wert | Quelle | Stand der Quelle |
|---|---|---|
| AT 20 %, 10 %, 13 % ab 1.1.2021 | RIS, UStG 1994 § 10 Abs. 1–3, Fassung 1.1.2021–30.6.2026 (BGBl. I Nr. 3/2021) und ab 1.7.2026; USP „Steuersätze und Steuerbefreiungen der Umsatzsteuer“ (BMF) | RIS 22.12.2026; USP aktualisiert 1.7.2026 |
| AT 4,9 % ab 1.7.2026 (Anlage 3) | RIS, UStG 1994 § 10 Abs. 1a, Fassung ab 1.7.2026, BGBl. I Nr. 37/2026 | 22.12.2026 |
| AT Speisen in der Gastronomie und Beherbergung 10 % | RIS § 10 Abs. 2; USP (Beherbergung unter 10 %) | wie oben; Beginn 2021 zu prüfen (befristete Sätze außerhalb § 10 nicht gelesen) |
| AT Kleinunternehmergrenze 55.000 EUR, Vorjahr und laufendes Jahr, 10 % Toleranz bis Jahresende | RIS, UStG 1994 § 6 Abs. 1 Z 27 (Fassung ab 1.1.2026, BGBl. I Nr. 98/2025); USP „Kleinunternehmerregelung ab 2025“ (brutto, seit 1.1.2025) | RIS 22.12.2026; USP 26.2.2025 |
| AT Hinweis Steuerbefreiung; Hinweis „Steuerschuldnerschaft des Leistungsempfängers“ und UID des Empfängers | RIS, UStG 1994 § 11 Abs. 1 Z 3 lit. e, Abs. 1a | 22.12.2026; Wortlaut der Hinweise zu prüfen |
| AT Ausfuhr § 6 Abs. 1 Z 1 iVm § 7; ig. Lieferung Art. 6 Abs. 1 iVm Art. 7 | RIS § 6; BMF Ausfüllhilfe U 1a-2025, Punkt 4 | U 1a Version 3.10.2025 |
| AT KZ 011, 017, 019/020, 021, 037, 057/066, 060, 065, 070 | BMF Ausfüllhilfe U 1a-2025 (Punkte 1, 3, 4, 9–15, 19–30), U 30a-2026 (Version 20.8.2025) | zu prüfen |
| AT KZ 124 (4,9 %), KZ 125 (ig. Erwerb 4,9 %) | BMF UVA-Struktur ab 7/2026 (24.4.2026), Dokumentenversion UVA ab 07/2026 (8.7.2026) | zu prüfen |
| AT KZ 022/029/006 für 20/10/13 % | abgeleitet aus der Prüfformel des BMF (KZ006+007+022+029+037+052+124); die Zuordnung zum Satz steht in keiner geöffneten Quelle, das Formular U 30 war nicht abrufbar | zu prüfen |
| AT KZ Kleinunternehmer | nicht erhoben (Punkt 10 der U 1a ohne Kennzahl im gelesenen Text) | leer, zu prüfen |
| CH 8,1 %, 2,6 %, 3,8 % ab 1.1.2024 | ESTV „MWST-Steuersätze Schweiz“; MWSTG SR 641.20 Art. 25 (fedlex, Stand 1.1.2025) | ESTV aktualisiert 27.11.2026 |
| CH Befreiung von der Steuerpflicht unter 100.000 CHF | MWSTG Art. 10 Abs. 2 lit. a (lit. c: 250.000 CHF für Vereine, nicht abgebildet) | Bemessung des Jahres zu prüfen |
| CH Rechnungsinhalt (Satz und Steuerbetrag), Ausfuhr, Ort der Leistung, Margenbesteuerung, Bezugsteuer | MWSTG Art. 26 Abs. 2, Art. 23 Abs. 2 Ziff. 1, Art. 8 Abs. 1, Art. 24a, Art. 45 | Hinweistexte zu prüfen |
| CH Ziffern der MWST-Abrechnung | nicht erhoben: die Formulare der ESTV antworteten mit 404 | leer, zu prüfen |
| CH QR-Rechnung, nur Adresstyp S seit 21.11.2025 | Bericht 09 [V]; Umsetzung und Prüfung mit SwissQRBill 3.5.1 (Swiss Implementation Guidelines QR-bill) | — |

## Hinweise

- Voraussetzungen außer `depends`: V-04, V-07, V-08, V-10, S-01 und K-02 fertig; für die Kasse E-10 und X-05.
- Der Recherchebericht prüft nur drei Angaben an einer Quelle (4,9 %, 55.000 EUR, QR-Rechnung Typ S). Alle anderen Sätze,
  Kennzahlen, Pflichtangaben und Hinweistexte sind dort Wissen ohne Quelle oder fehlen; sie werden vor dem Bau am Original erhoben.
- Offene Fragen: Gibt es einen ersten echten Anwender je Land? Welche Formate sind Pflicht, welche Kür (eBill, Peppol)?
- Entscheidung des Inhabers: ob AT und CH überhaupt kommen. Der Plan nimmt an: nur vorbereitet im Modell, gebaut nach M6 bei Bedarf.

## Umsetzung (22.12.2026)

- **Domain 0.13.0** (`src/MatBiz.Domain/Tax`): `TaxProfiles.Austria`, `TaxProfiles.Switzerland` (`TaxProfiles.Countries.cs`), `TaxProfiles.All`,
  `Find` für DE/AT/CH, `CashRoundingOf(currency)`. Neu am Profil: `InEu`, `TaxNameKey` (CH: `tax.name.ch` = „MWST“), `PaymentSlip`
  (`SwissQrBill`), `ServiceToConsumerAbroad`, `TextVariant` mit `CaseNameKey`/`ClassNameKey` (Namen `tax.case.at.*`, `tax.case.ch.*`), `Sources`;
  `With` behält sie. Neu an `TaxRate`/`TaxCase`: `Source`; an `SmallBusinessLimit`: `Gross`, `ToCheck`, `Source`. Satzklassen `reduced-second`,
  `basic-food`, `accommodation`. `TaxMath.CashRound`, `DocumentTotals.Rounding`/`Payable`, `DocumentMath.PayableRounding`. `TaxEngine.Suggest`
  nimmt bei einem Profil außerhalb der EU jedes andere Land als Drittland. `VatId`: Formen für AT und CH, `Normalize` nimmt bei `CHE` den
  Bindestrich weg.
- **Zahlbetrag ohne Schema-Änderung:** Die Rundung folgt der Währung des Belegs (`TaxProfiles.CashRoundingOf`), die mit dem Beleg
  festgeschrieben ist; `DocumentTotalsDto.Rounding`/`Payable` werden beim Lesen gerechnet. Keine Kern-Migration, kein neues Feld im Hash.
- **Rendering 0.3.0:** `PrintSwissQrBill`, `QrBillAddress`, `SwissQrBills` (Referenzen, `Check`, `QrText`, Zeichnen von Empfangsschein und
  Zahlteil, 105 mm am Fuß einer eigenen Seite), `PrintDocument.SwissQrBill`, `PrintTotals.Rounding`, Zeilen „Rundung“ und „Zahlbetrag“, neue
  Wörter in `labels.*.json`. Mit Rundung stehen Gesamtbetrag und Rundung als kleine Zeilen da, der Zahlbetrag ist die große Zeile. Der
  Zahlteil nimmt rechts den Rest der Seite (QuestPDF zeichnet A4 595 Punkte breit, 0,3 weniger als 210 mm). Paket `Codecrete.SwissQRBill.Core` 3.5.1 (MIT, ohne SkiaSharp); in den Tests `ZXing.Net` 0.16.11 und
  `StbImageSharp` 2.30.16. `DocumentPdf.Build`: die erste Seite steht jetzt in `Letter(...)`.
- **Kern:** `PrintDocumentBuilder` nimmt `ITaxProfiles`: Wort der Steuer und Namen der Fälle aus dem Profil, Rundung, QR-Rechnung aus der
  Momentaufnahme `Seller` (nur ausgestellte, fällige Ausgangsbelege). `CompanyService`: leere Währung = Währung des Länderprofils. Demo:
  `CountryCompaniesDemo` (Order 11, ohne Mitglieder, ändert `DemoContext.CompanyId` nicht).
- **E-Rechnung:** `EInvoiceTotals.Rounding` (BT-114), BT-115 = `Payable` wie auf dem Papier und im Zahlteil; `EInvoiceRules` prüft BR-CO-16 mit Rundung
  (`EInvoiceRoundingTests`, die XML gehen in der CI durch den KoSIT-Validator; `CountryDocumentTests` liest die XML eines Schweizer ZUGFeRD).
- **Skonto:** gerechnet auf den Zahlbetrag und in CHF auf 0,05 gerundet; Zahlteil und BT-115 tragen immer den vollen Zahlbetrag, Skonto bleibt
  eine Bedingung (Papier, `#SKONTO#` im XML).
- **Anmeldung:** `CompanyResolver`: ein Administrator, der Mitglied genau einer Firma ist, landet dort, auch wenn die Installation weitere hat
  (vorher keine Firma, sobald die Demo-Firmen dazukamen; Flows 12-invite und 12-shell).
- **Kontakte:** Steuerfälle eines Kontakts kommen aus dem Profil der Firma (`ContactService.TaxCasesAsync`, Prüfung beim Speichern) statt
  fest aus `TaxProfiles.Germany`.
- **Contracts 0.35.0:** `DocumentTotalsDto.Rounding`, `Payable`.
- **Nicht gebaut (Voraussetzungen fehlen):** ebInterface (V-08 läuft), Zahlungen (V-10), Auswertungen (W-05), DATEV (S-02), Seite „Steuer“
  (S-01), Editionen mit Steuerprofil (B-01 bis B-04), de-AT/de-CH im ganzen Textkatalog, RKSV (X-05). Siehe P-17 und P-18.
- **Für spätere Pakete:** V-10 bucht gegen `Payable`, nicht `Gross`; der QR-Referenz eines Schweizer Belegs ist `SwissQrBills.QrReference(Nummer)`
  (E-06 kann camt.054 daran zuordnen). Der Standardwert des Landes neuer Kontakte (`ContactsModule.DefaultCountry`) ist noch „DE“; eine
  Firma in AT/CH setzt ihn in den Einstellungen. Die Namen der Steuerzeilen in `DocumentDto.Totals.TaxLines[].Label` sind noch die deutschen
  (`ToDto` kennt das Profil nicht); das Papier nimmt die des Landes.
