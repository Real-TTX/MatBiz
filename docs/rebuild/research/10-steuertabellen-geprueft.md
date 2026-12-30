# Prüfliste: Steuerwerte und Steuerregeln im Programm MatBiz

| | |
|---|---|
| **Zweck** | MatBiz ist ein Programm für Rechnungen, Einkauf, Lager und Buchhaltung. Bevor es echte Zahlen verarbeitet, soll eine Steuerberatung jeden steuerlichen Wert und jede Regel darin prüfen. |
| **Stand** | 30.12.2026, abgeschrieben aus dem Programm |
| **Vordruck** | Umsatzsteuer-Voranmeldung 2026 |
| **Geprüft von** | |
| **Geprüft am** | |

## So füllen Sie die Liste aus

- Jede Zeile nennt eine Frage und was das Programm **heute** tut. Das ist keine Empfehlung: Niemand hat die Werte bewertet.
- **Ergebnis:** „ja“, „nein“ oder der richtige Wert. **Anmerkung der Beratung:** Begründung, Ausnahme oder Rechtsquelle.
- Die Liste hat 267 Zeilen in 16 Gruppen. Wenn die Zeit knapp ist, beginnen Sie mit „Zuerst klären“.
- Firmen, Beträge und Tage in den Beispielen sind erfunden.

Was in der Spalte „Quelle“ steht:

- **[V] im Recherchebericht belegt:** Eine Recherche vom 13.12.2026 fand dafür eine Quelle.
- **[K] nicht nachgeprüftes Fachwissen:** bekannt, aber ohne nachgelesene Quelle.
- **Annahme des Plans:** beim Planen angenommen, keine Quelle.
- **Regel des Programms:** beim Bau so entschieden, keine Quelle, soweit keine genannt ist.

## Zuerst klären

Diese zehn Punkte betreffen das meiste Geld oder das größte Risiko.

| Nr. | Thema | Was heute geschieht | Frage | Zeilen | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|
| Z1 | **Kennzahlen der Voranmeldung** | Alle Zuordnungen sind Annahmen und wurden nie am amtlichen Vordruck geprüft. Ein Fehler trifft jede Voranmeldung. | Stimmen alle Kennzahlen in Gruppe 4 mit dem Vordruck 2026 überein? | 4.1, 4.20, 4.21, 4.23 | | |
| Z2 | **Anzahlungen und Abschläge** | Die Steuer entsteht im Programm nur nach dem Leistungstag der Rechnung, nie durch Geldeingang. Versteuerung nach vereinnahmten Entgelten gibt es nicht. | Muss Geld, das vor der Leistung eingeht, im Monat des Eingangs versteuert werden? | 5.3, 5.2 | | |
| Z3 | **Storno und Gutschrift** | Ein Storno ändert den Monat der ursprünglichen Rechnung, eine Gutschrift den Monat ihres eigenen Datums. | Sind beide Zeitpunkte richtig? | 5.5, 5.4 | | |
| Z4 | **Zeitpunkt der Vorsteuer** | Sie zählt nach dem Eingang der Rechnung; ist dieser Monat schon festgeschrieben, am Tag der Freigabe. | Ist das richtig, auch bei Erwerben aus der EU und § 13b? | 6.1, 6.2, 6.3 | | |
| Z5 | **Steuerschuld des Empfängers (§ 13b)** | Beim Verkauf reicht ein Schalter an der Baustelle. Beim Einkauf wird § 13b für Leistungen aus Ländern außerhalb der EU nicht vorgeschlagen, und für DATEV fehlt das Konto. | Wann muss das Programm § 13b vorschlagen, und auf welche Konten? | 12.1, 6.8, 4.14, 9.42 | | |
| Z6 | **Differenzbesteuerung (§ 25a)** | Einzeldifferenz ohne Verrechnung von Verlusten; die Marge steht in 81 oder 86, in DATEV fehlt ihre Steuer. | Sind Rechenregel, Kennzahl und Buchung richtig? | 7.1, 7.2, 7.5, 8.15 | | |
| Z7 | **Uneinbringliche Forderungen** | Eine ausgebuchte Rechnung mindert die Steuer nicht. Das Programm weist nur darauf hin. | Wann und in welchem Monat ist die Steuer zu mindern? | 5.8, 7.13 | | |
| Z8 | **DATEV: Datei und Konten** | Die Datei wurde nie in DATEV eingelesen, die Konten stammen aus öffentlichen Listen oder einem früheren Programm. | Lässt sich eine Beispieldatei einlesen, und stimmen die Konten in Gruppe 9? | 8.1, 8.6, 9.1, 8.8 | | |
| Z9 | **Kleinunternehmer** | Der Umsatz wird nach Leistungstag gezählt, nicht nach Geldeingang, und der Wechsel zur Regelbesteuerung hat kein Datum. | Wie ist zu zählen, und ab wann genau gilt der Wechsel? | 5.17, 5.18, 5.20 | | |
| Z10 | **Kaution und Sicherheitseinbehalt** | Eine einbehaltene Kaution ordnet das Programm nicht ein. Ein Sicherheitseinbehalt am Bau wird sofort voll versteuert. | Wann ist eine einbehaltene Kaution steuerpflichtig, und wann mindert ein Einbehalt die Steuer? | 13.5, 12.5 | | |

## 1. Steuersätze und Grenzen (Deutschland)

Welcher Satz ab welchem Tag gilt und welche Grenzen das Programm kennt.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 1.1 | V-03 | **Regelsatz.** Sind Satz und Beginn richtig? | 19 % ab 01.01.2021, ohne Ende | [K] nicht nachgeprüftes Fachwissen | TaxProfiles.cs | | |
| 1.2 | V-03 | **Ermäßigter Satz.** Sind Satz und Beginn richtig? | 7 % ab 01.01.2021, ohne Ende | [K] nicht nachgeprüftes Fachwissen | TaxProfiles.cs | | |
| 1.3 | V-03 | **Nullsatz (steuerpflichtig zu 0 %).** Darf er für jeden Artikel wählbar sein, und stimmt der Beginn? | 0 % ab 01.01.2021, ohne Ende. Das Programm nennt nicht, für welche Waren er gilt; wer den Artikel anlegt, wählt ihn selbst. | Annahme des Plans | TaxProfiles.cs | | |
| 1.4 | V-03 | **Speisen in der Gastronomie bis Ende 2025.** Ist der 01.01.2024 der richtige Beginn? | 19 % vom 01.01.2024 bis 31.12.2025 | Annahme des Plans (Beginn) | TaxProfiles.cs | | |
| 1.5 | V-03, B-04 | **Speisen in der Gastronomie ab 2026.** Richtig, dass Speisen 7 % und Getränke 19 % haben? | 7 % ab 01.01.2026 ohne Ende; Getränke haben den Regelsatz. *Beispiel:* Essen 20,00 € netto, Getränk 5,00 € netto: 1,40 € und 0,95 € Steuer. | [V] im Recherchebericht belegt | TaxProfiles.cs | | |
| 1.6 | V-03 | **Leistungen vor 2021.** Reicht es, dass das Programm dafür keinen Satz kennt? | Liegt der Leistungstag vor dem 01.01.2021, meldet das Programm, dass der Satz fehlt, und rechnet nicht. | Annahme des Plans | TaxProfiles.cs | | |
| 1.7 | R-07 | **Welcher Tag bestimmt den Satz?** Ist diese Reihenfolge richtig? | Der letzte Tag des Leistungszeitraums; ohne Zeitraum der Leistungstag; ohne diesen das Rechnungsdatum. | Regel des Programms; dort genannt: § 13 Abs. 1 Nr. 1 a, § 27 Abs. 1 UStG | SupplyDay.cs | | |
| 1.8 | R-07 | **Satzwechsel mitten im Leistungszeitraum.** Darf der Satz des letzten Tages für die ganze Rechnung gelten? | Ja, für alles gilt der Satz des letzten Tages; im Entwurf steht ein Hinweis. *Beispiel (erfunden):* Leistung 15.12. bis 15.01., ab 01.01. gälte ein neuer Satz: Die ganze Rechnung bekommt den neuen. | Regel des Programms | SupplyDay.cs, DocumentService.Compute.cs | | |
| 1.9 | R-07, S-01 | **Abo, im Voraus berechnet, über einen Satzwechsel hinweg.** Gilt auch hier für alles der Satz des letzten Tages? | Ja, dieselbe Regel; das Programm teilt die Rechnung nicht auf. *Beispiel:* Jahresabo 01.07. bis 30.06., Satzwechsel am 01.01.: ganze Rechnung mit dem neuen Satz. | Regel des Programms | SupplyDay.cs | | |
| 1.10 | V-03 | **Rundung der Steuer.** Ist es richtig, einmal je Steuersatz und Rechnung zu runden, nicht je Position? | Einmal je Steuerfall und Satz über die ganze Rechnung, ab einem halben Cent nach oben. *Beispiel:* 3 Positionen zu 10,03 € netto = 30,09 €, davon 19 % = 5,72 € (je Position gerundet wären es 5,73 €). | Regel des Programms | TaxMath.cs | | |
| 1.11 | V-03, W-04 | **Kleinbetragsrechnung (§ 33 UStDV).** Ist 250 € brutto die richtige Grenze, und dürfen diese Angaben darunter fehlen? | Bis einschließlich 250,00 € brutto fragt das Programm bei **Eingangsrechnungen** nicht nach Rechnungsnummer, Steuernummer oder USt-IdNr. des Lieferanten, Lieferdatum und richtigem Empfänger. Darüber sind fehlende Angaben Hinweise, keine Sperre. Für eigene Rechnungen gibt es keine Erleichterung. | Recherchebericht nennt 250 € nur als Ausnahme von der E-Rechnung | TaxProfiles.cs, InvoiceChecks.cs | | |
| 1.12 | V-03 | **Steuernummer oder USt-IdNr. auf der eigenen Rechnung.** Reicht eine von beiden? | In Deutschland ersetzt die Steuernummer die USt-IdNr.; eine von beiden muss da sein. | [K] nicht nachgeprüftes Fachwissen | TaxProfile.cs | | |
| 1.13 | V-03, S-01 | **Kleinunternehmer (§ 19 UStG), Grenze Vorjahr.** Richtig? | 25.000 € netto, gültig ab 01.01.2025 | [V] im Recherchebericht belegt | TaxProfiles.cs | | |
| 1.14 | V-03, S-01 | **Kleinunternehmer, Grenze laufendes Jahr.** Richtig? | 100.000 € netto, gültig ab 01.01.2025 | [V] im Recherchebericht belegt | TaxProfiles.cs | | |
| 1.15 | S-01 | **Schwelle für Verkäufe an Verbraucher in anderen EU-Ländern.** Richtig? | 10.000 € netto im Jahr, alle EU-Länder zusammen; die Firma kann den Wert ändern. | [K] nicht nachgeprüftes Fachwissen | TaxModule.cs | | |

## 2. Steuerfälle und Hinweise auf der Rechnung

Ein Steuerfall sagt, ob und mit welchem Satz Steuer anfällt, welcher Satz auf der Rechnung steht und welchen Code eine E-Rechnung trägt. Zu welcher Kennzahl er gehört, steht in Gruppe 4.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 2.1 | V-03 | **Kleinunternehmer.** Ist dieser Wortlaut ausreichend? | „Gemäß § 19 UStG wird keine Umsatzsteuer berechnet.“ Keine Steuer; der Fall geht nur, wenn die Firma Kleinunternehmer ist. E-Rechnung: Code E (steuerfrei). | Wortlaut aus einem früheren Programm des Inhabers | TaxProfiles.cs, tax.de.json | | |
| 2.2 | V-03 | **Steuerfreier Umsatz (z. B. § 4 UStG).** Reicht es, dass ein Mensch den Grund frei eintippt? | Keine Steuer. Ohne eingetragenen Grund lässt sich die Rechnung nicht ausstellen; einen festen Text gibt es nicht. E-Rechnung: Code E. | Annahme des Plans | TaxProfiles.cs, tax.de.json | | |
| 2.3 | V-03 | **§ 13b, der Kunde schuldet die Steuer.** Sind Wortlaut und Bedingung richtig? | „Steuerschuldnerschaft des Leistungsempfängers“. Bedingung: Der Kunde ist als Unternehmen eingetragen. Das Programm schlägt den Fall nie nach Land oder Kunde vor. E-Rechnung: Code AE. | [K] nicht nachgeprüftes Fachwissen | TaxProfiles.cs, tax.de.json | | |
| 2.4 | V-03 | **Dienstleistung an ein Unternehmen in einem anderen EU-Land.** Sind Wortlaut und Bedingungen richtig? | „Steuerschuldnerschaft des Leistungsempfängers“. Bedingungen: Kunde in einem anderen EU-Land, Unternehmen, mit USt-IdNr.; eigene USt-IdNr. vorhanden. Code AE. | [K] nicht nachgeprüftes Fachwissen | TaxProfiles.cs, tax.de.json | | |
| 2.5 | V-03 | **Lieferung an ein Unternehmen in einem anderen EU-Land.** Sind Wortlaut und Bedingungen richtig? | „Steuerfreie innergemeinschaftliche Lieferung“. Bedingungen: Kunde in einem anderen EU-Land mit USt-IdNr. eines anderen Landes als Deutschland; eigene USt-IdNr. vorhanden. Eine Gelangensbestätigung verlangt das Programm nicht. Code K. | [K] nicht nachgeprüftes Fachwissen | TaxProfiles.cs, tax.de.json, TaxEngine.cs | | |
| 2.6 | V-03 | **Lieferung in ein Land außerhalb der EU.** Sind Wortlaut und Bedingung richtig? | „Steuerfreie Ausfuhrlieferung“. Bedingung: Kunde außerhalb der EU. Einen Ausfuhrnachweis verlangt das Programm nicht. Code G. | Annahme des Plans | TaxProfiles.cs, tax.de.json, TaxEngine.cs | | |
| 2.7 | V-03 | **Leistung mit Ort im Ausland (nicht steuerbar).** Sind Wortlaut und Bedingung richtig? | „Nicht im Inland steuerbare Leistung“. Bedingung: Kunde im Ausland. Code O. Es gibt keinen Fall „nicht steuerbar“ für Kunden in Deutschland (z. B. Schadenersatz). | Annahme des Plans | TaxProfiles.cs, tax.de.json | | |
| 2.8 | V-03, S-01 | **Fernverkauf an Verbraucher in der EU (OSS).** Richtig so? | Steuer mit dem Satz des Ziellandes; kein Hinweistext. Bedingung: Verbraucher in einem anderen EU-Land. Die Sätze anderer Länder liefert das Programm nicht mit, die Firma trägt sie ein. OSS ist anfangs aus. Code S. | [K] nicht nachgeprüftes Fachwissen | TaxProfiles.cs, tax.de.json, TaxModule.cs | | |
| 2.9 | R-07 | **Geänderter Hinweistext.** Richtig, dass alte Rechnungen ihren Text behalten? | Der Wortlaut wird beim Ausstellen mit der Rechnung gespeichert. Ein geänderter Text gilt nur für neue Rechnungen. | Regel des Programms | Paket R-07 | | |
| 2.10 | V-03, V-08 | **Befreiungscodes in der E-Rechnung.** Sind es die richtigen Codes? | § 13b und EU-Dienstleistung: VATEX-EU-AE. EU-Lieferung: VATEX-EU-IC. Ausfuhr: VATEX-EU-G. Nicht steuerbar: VATEX-EU-O. Differenzbesteuerung: VATEX-EU-F. Kleinunternehmer und steuerfrei: kein Code, nur der Text. | Annahme des Plans | EInvoiceDataBuilder.cs, TaxProfiles.cs | | |
| 2.11 | S-01 | **Pflicht, E-Rechnungen auszustellen.** Welcher Tag soll dort stehen, und wer ist ausgenommen? | Die Steuerseite sagt: „Ab 01.01.2028 Pflicht für alle Ausgangsrechnungen an Unternehmen.“ Ein früherer Tag für größere Firmen und Ausnahmen stehen dort nicht. | Annahme des Plans; siehe Widerspruch W1 | VatReturnForm.cs, tax.de.json | | |
| 2.12 | V-08 | **E-Rechnung ohne Leistungsdatum.** Darf das Rechnungsdatum als Leistungstag eingetragen werden? | Fehlt der Leistungstag, steht in der E-Rechnung das Rechnungsdatum als Leistungstag. | Regel des Programms | EInvoiceDataBuilder.cs | | |
| 2.13 | V-03, S-01 | **Prüfung der USt-IdNr. des Kunden.** Genügt die Prüfung der Schreibweise? | Geprüft wird nur, ob die Nummer richtig aufgebaut ist. Eine Abfrage bei den Behörden (VIES, BZSt) gibt es nicht. | Regel des Programms | VatId.cs | | |

## 3. Vorschlag des Steuerfalls, Versand und gemischte Rechnungen

Das Programm schlägt den Steuerfall aus Land, Art des Kunden und Art der Position (Ware oder Dienstleistung) vor. Ein Mensch kann ihn ändern.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 3.1 | V-03 | **Kunde in Deutschland.** Richtig, dass immer der steuerpflichtige Fall vorgeschlagen wird? | Steuerpflichtig, auch bei Bauleistungen an Unternehmen; § 13b nur nach Wahl oder über den Schalter der Baustelle (Zeile 12.1). | Regel des Programms | TaxEngine.cs | | |
| 3.2 | V-03 | **Unternehmen in einem anderen EU-Land mit USt-IdNr.** Richtig? | Ware: steuerfreie innergemeinschaftliche Lieferung. Dienstleistung: Steuerschuld des Kunden. Hat eine der beiden Seiten keine gültig aufgebaute USt-IdNr.: steuerpflichtig mit deutscher Steuer. | Regel des Programms | TaxEngine.cs | | |
| 3.3 | V-03 | **Verbraucher in einem anderen EU-Land.** Richtig? | Ware mit eingeschaltetem OSS: Steuer des Ziellandes. Sonst, und bei Dienstleistungen immer: deutsche Steuer. | Regel des Programms | TaxEngine.cs | | |
| 3.4 | V-03 | **Unternehmen außerhalb der EU, Dienstleistung.** Richtig, dass keine deutsche Steuer anfällt? | Vorschlag „nicht im Inland steuerbar“, unabhängig von der Art der Dienstleistung. | Regel des Programms | TaxEngine.cs | | |
| 3.5 | V-03 | **Verbraucher außerhalb der EU, Dienstleistung.** Richtig, dass immer deutsche Steuer anfällt? | Vorschlag „steuerpflichtig“ mit deutschem Satz. *Beispiel:* Beratung 100,00 € für eine Privatperson in der Schweiz: 19,00 € Steuer. | Annahme des Plans | TaxEngine.cs | | |
| 3.6 | R-07 | **Kleinunternehmer mit Kunden im Ausland.** Gilt auch dort immer der Hinweis nach § 19? | Ja, das Programm schlägt ihn unabhängig vom Land des Kunden vor. | Regel des Programms | TaxEngine.cs | | |
| 3.7 | V-04, S-01 | **Versand und Verpackung neben Ware, Kunde in der EU.** Folgt der Versand der Ware (Nebenleistung) oder ist er eine eigene Dienstleistung? | Ist „Versandkosten“ als Dienstleistung angelegt, bekommt die Position einen eigenen Steuerfall. *Beispiel:* Ware 500,00 € und Versand 20,00 € an ein Unternehmen in Österreich: 500,00 € in Kennzahl 41 und Zusammenfassende Meldung „Ware“, 20,00 € in Kennzahl 21 und Meldung „Leistung“. Ist der Versand als Ware oder ohne Artikel erfasst, folgt er der Ware. | Regel des Programms | SupplyCases.cs, SupplyProposal.cs | | |
| 3.8 | V-04, S-01 | **Versand und Verpackung neben Ware, Unternehmen außerhalb der EU.** Folgt der Versand der Ausfuhr? | *Beispiel:* Ware 500,00 € und Versand 20,00 € (als Dienstleistung angelegt) in die Schweiz: 500,00 € steuerfreie Ausfuhr (Kennzahl 43), 20,00 € nicht steuerbar (Kennzahl 45). | Regel des Programms | SupplyCases.cs, SupplyProposal.cs | | |
| 3.9 | V-04 | **Versand neben Ware zu 7 %, Kunde in Deutschland.** Welcher Satz gilt für den Versand? | Der Satz, der beim Artikel „Versand“ eingetragen ist, unabhängig von der Ware. *Beispiel:* Buch 20,00 € zu 7 %, Versand 5,00 € mit Regelsatz: 1,40 € und 0,95 € Steuer. | Regel des Programms | SupplyProposal.cs | | |
| 3.10 | V-08 | **Gemischte E-Rechnung in ein Land außerhalb der EU.** Sind zwei getrennte Rechnungen richtig, oder gehört alles unter „Ausfuhr“? | Eine E-Rechnung mit Ausfuhr und nicht steuerbarer Leistung zugleich lässt sich nicht ausstellen: „Stell nicht steuerbare Leistungen in einen eigenen Beleg.“ Als gewöhnliches PDF geht sie. | Regel des Programms; siehe Widerspruch W2 | EInvoiceRules.cs, EInvoiceIssueStep.cs, einvoice.de.json | | |
| 3.11 | V-04 | **Position ohne Artikel, Kunde im Ausland.** Genügt ein Hinweis? | Die Position gilt als Ware. Weiß das Programm nicht, was verkauft wird, steht da: „Ware oder Leistung? Prüfe den Steuerfall.“ Ausstellen geht trotzdem. | Regel des Programms | SupplyCases.cs, doc.de.json | | |
| 3.12 | E-09 | **Ersatzteile auf der Rechnung eines Reparaturauftrags, Kunde im Ausland.** Teil der Dienstleistung oder eigene Lieferung? | Die ganze Rechnung bekommt den Steuerfall einer Dienstleistung, auch die Teile. *Beispiel:* Arbeit 200,00 € und Teil 300,00 € an ein Unternehmen in Frankreich: 500,00 € in Kennzahl 21, nichts in 41. | Regel des Programms | ServiceBillingService.cs, DocumentEditor.cs | | |
| 3.13 | E-05 | **Rechnung aus einem Projekt, Kunde im Ausland.** Richtig, dass sie als Dienstleistung gilt? | Berechnet werden nur Stunden, immer als Dienstleistung. Ware, die jemand danach im Entwurf ergänzt, muss er selbst dem richtigen Steuerfall zuordnen, wenn das Programm keinen eigenen vorschlägt. | Regel des Programms | ProjectBillingService.cs | | |
| 3.14 | E-04 | **Abo mit Ware (z. B. monatliche Lieferung), Kunde im Ausland.** Richtig, dass Dienstleistung vorgeschlagen wird? | Für die Rechnung wird der Fall einer Dienstleistung vorgeschlagen; ein Mensch kann ihn für die ganze Rechnung oder je Position ändern. | Regel des Programms | SubscriptionScope.cs | | |

## 4. Umsatzsteuer-Voranmeldung: Kennzahlen (Vordruck 2026)

Welcher Umsatz in welcher Kennzahl landet. Frage in jeder Zeile: Ist das die richtige Kennzahl im amtlichen Vordruck 2026, und passt die Bezeichnung? Keine dieser Zuordnungen wurde am amtlichen Vordruck geprüft.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 4.1 | V-03, S-01 | **Kennzahl 81.** Kennzahl und Bezeichnung richtig? | „Umsätze zu 19 %“: Bemessungsgrundlage und Steuer. Enthält auch die Marge aus § 25a zu 19 %. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.2 | V-03, S-01 | **Kennzahl 86.** Kennzahl und Bezeichnung richtig? | „Umsätze zu 7 %“: Bemessungsgrundlage und Steuer. Enthält auch die Marge aus § 25a zu 7 %. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.3 | V-03, S-01 | **Kennzahl 87.** Kennzahl und Bezeichnung richtig? | „Umsätze zu 0 %“: nur Bemessungsgrundlage der steuerpflichtigen Umsätze zum Nullsatz. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.4 | V-03, S-01 | **Kennzahl 35.** Kennzahl und Bezeichnung richtig? | „Umsätze zu anderen Steuersätzen“: Bemessungsgrundlage aller Umsätze, deren Satz weder 19, 7 noch 0 % ist. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.5 | V-03, S-01 | **Kennzahl 36.** Kennzahl und Bezeichnung richtig? | „Steuer zu anderen Steuersätzen“: die Steuer zu Kennzahl 35. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.6 | V-03, S-01 | **Kennzahl 41.** Kennzahl und Bezeichnung richtig? | „Innergemeinschaftliche Lieferungen“: Lieferungen an Unternehmen in der EU mit USt-IdNr. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.7 | V-03, S-01 | **Kennzahl 43.** Kennzahl und Bezeichnung richtig? | „Weitere steuerfreie Umsätze mit Vorsteuerabzug“: nur Ausfuhren in Länder außerhalb der EU. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.8 | V-03, S-01 | **Kennzahl 48.** Kennzahl und Bezeichnung richtig? | „Steuerfreie Umsätze ohne Vorsteuerabzug“: jeder Umsatz mit dem Fall „steuerfrei“, gleich welcher Grund eingetragen ist. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.9 | V-03, S-01 | **Kennzahl 60.** Kennzahl und Bezeichnung richtig? | „Umsätze, für die der Empfänger die Steuer schuldet“: eigene Rechnungen nach § 13b an Unternehmen. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.10 | V-03, S-01 | **Kennzahl 21.** Kennzahl und Bezeichnung richtig? | „Sonstige Leistungen im EU-Ausland“: Dienstleistungen an Unternehmen in der EU; sie stehen auch in der Zusammenfassenden Meldung. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.11 | V-03, S-01 | **Kennzahl 45.** Kennzahl und Bezeichnung richtig? | „Übrige nicht steuerbare Umsätze“: Leistungen mit Ort im Ausland, die nicht in Kennzahl 21 stehen. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.12 | V-03, S-01 | **Kennzahl 89.** Kennzahl und Bezeichnung richtig? | „Innergemeinschaftliche Erwerbe zu 19 %“: Bemessungsgrundlage und Steuer der Einkäufe von Ware aus der EU. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.13 | V-03, S-01 | **Kennzahl 93.** Kennzahl und Bezeichnung richtig? | „Innergemeinschaftliche Erwerbe zu 7 %“: Bemessungsgrundlage und Steuer der Einkäufe von Ware aus der EU zum ermäßigten Satz. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.14 | V-03, S-01 | **Kennzahl 84.** Kennzahl und Bezeichnung richtig? | „Bezogene Leistungen mit Steuerschuld des Empfängers“: Bemessungsgrundlage **aller** Einkäufe nach § 13b, auch der aus der EU und der Bauleistungen. *Beispiel:* EU-Dienstleistung 1.000,00 €: 84 = 1.000,00 €, 85 = 190,00 €, 67 = 190,00 €. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.15 | V-03, S-01 | **Kennzahl 85.** Kennzahl und Bezeichnung richtig? | „Steuer auf bezogene Leistungen“: die Steuer zu Kennzahl 84. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.16 | V-03, S-01 | **Kennzahl 66.** Kennzahl und Bezeichnung richtig? | „Vorsteuer aus Rechnungen“: Vorsteuer aus inländischen Eingangsrechnungen. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.17 | V-03, S-01 | **Kennzahl 61.** Kennzahl und Bezeichnung richtig? | „Vorsteuer aus innergemeinschaftlichen Erwerben“: gleich hoch wie die Steuer auf diese Erwerbe. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.18 | V-03, S-01 | **Kennzahl 67.** Kennzahl und Bezeichnung richtig? | „Vorsteuer aus Leistungen nach § 13b“: gleich hoch wie Kennzahl 85. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.19 | S-01 | **Kennzahl 83.** Ist das die Kennzahl für den Betrag, der zu zahlen ist oder erstattet wird? | Summe der geschuldeten Steuer minus Summe der Vorsteuer. *Beispiel:* 1.900,00 € minus 700,00 € = 1.200,00 €. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.20 | S-01 | **Gruppen und Reihenfolge.** Entsprechen sie dem Vordruck? | Steuerpflichtig (81, 86, 87, 35, 36); steuerfrei, nicht steuerbar, § 13b (41, 43, 48, 60, 21, 45); Erwerbe (89, 93); Empfänger schuldet (84, 85); Vorsteuer (66, 61, 67). | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.21 | S-01 | **Fehlende Kennzahlen.** Welche braucht eine gewöhnliche Firma noch? | Nur die genannten gibt es. Es gibt keinen Steuerfall und keine Kennzahl für Einfuhrumsatzsteuer, unentgeltliche Entnahmen, Dreiecksgeschäfte und die Sondervorauszahlung. Innergemeinschaftliche Erwerbe zu einem anderen Satz als 19 oder 7 % passen in keine Kennzahl; das Programm nennt sie als offen. | Annahme des Plans | VatReturnForm.cs, TaxProfiles.cs, tax.de.json | | |
| 4.22 | S-01 | **Spätere Jahre.** Darf der Vordruck 2026 weiter gelten, bis ein neuer eingetragen ist? | Ja, ohne Warnung: Ein späteres Jahr nimmt den neuesten vorhandenen Vordruck, heute immer den von 2026. | Regel des Programms | VatReturnForm.cs | | |
| 4.23 | S-01 | **Volle Euro.** Müssen Bemessungsgrundlagen auf volle Euro abgerundet werden? | Das Programm behält die Cent. *Beispiel:* 10.000,87 € bleibt 10.000,87 €. | Annahme des Plans | VatReturnForm.cs, Paket S-01 | | |

## 5. Voranmeldung: Wann etwas zählt, Fristen, Meldungen

In welchen Monat eine Steuer fällt. Gerechnet wird immer nach vereinbarten Entgelten.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 5.1 | S-01 | **Eigene Rechnung.** Zählt sie im Monat der Leistung, nicht des Rechnungsdatums? | Im Monat des letzten Leistungstages; ohne Angabe im Monat des Rechnungsdatums. *Beispiel:* Leistung 28.11., Rechnung 05.12.: November. | Regel des Programms | TaxDay.cs, SupplyDay.cs | | |
| 5.2 | S-01 | **Versteuerung nach vereinnahmten Entgelten (Ist).** Wird sie gebraucht? | Gibt es nicht. Jede Rechnung zählt nach der Leistung, auch wenn sie noch nicht bezahlt ist. | Regel des Programms | TaxDay.cs, TaxReader.cs | | |
| 5.3 | S-01 | **Anzahlung und Abschlag.** Muss die Steuer im Monat des Geldeingangs entstehen? | Geldeingang löst keine Steuer aus; gezählt wird nur nach dem Leistungstag der Rechnung. *Beispiel:* Abschlagsrechnung 1.190,00 €, Leistung bis 28.11., bezahlt 20.01.: Steuer im November. Vorauszahlung im Oktober ohne Rechnung: in keiner Voranmeldung. | Regel des Programms | TaxDay.cs, TaxReader.cs | | |
| 5.4 | S-01 | **Gutschrift über einen Teil einer Rechnung.** Mindert sie die Steuer im Monat der Gutschrift? | Ja, im Monat ihres eigenen Datums. *Beispiel:* Rechnung Oktober 1.190,00 €, Gutschrift 10.12. über 119,00 €: 19,00 € weniger im Dezember. | Regel des Programms; dort genannt: § 17 UStG | TaxDay.cs | | |
| 5.5 | S-01 | **Storno einer ganzen Rechnung.** Wirkt es zurück in den Monat der Rechnung? | Ja. *Beispiel:* Rechnung Oktober 1.190,00 €, Storno im Dezember: Oktober sinkt um 190,00 €; war er abgeschlossen, entsteht eine berichtigte Voranmeldung für Oktober. Dasselbe gilt für Zusammenfassende Meldung und OSS. | Regel des Programms | TaxDay.cs | | |
| 5.6 | V-10, S-01 | **Skonto, das ein Kunde abzieht.** Mindert es die Steuer im Monat der Zahlung? | Ja, anteilig je Satz. *Beispiel:* Rechnung 1.190,00 €, 2 % Skonto = 23,80 €: 20,00 € weniger Umsatz und 3,80 € weniger Steuer im Monat der Zahlung. | Regel des Programms | TaxReader.cs, CashDiscountRules.cs | | |
| 5.7 | S-01 | **Skonto auf eine später stornierte Rechnung.** Darf die Korrektur am Tag des Stornos zählen? | Ja. Das Storno wirkt im Monat der Rechnung, die Rücknahme des Skontos am Tag des Stornos. Zwei Monate weichen dadurch um das Skonto ab, zusammen stimmen sie. | Regel des Programms | TaxReader.cs, Paket S-01 | | |
| 5.8 | S-01 | **Uneinbringliche Forderung.** Wann und wie soll die Steuer gemindert werden? | Eine ausgebuchte Rechnung mindert nichts. Das Programm nennt sie nur und hält die Prüfung an: „mindert die Steuer hier nicht: Kläre es mit deiner Steuerberatung“. *Beispiel:* 1.190,00 € ausgebucht: 190,00 € Steuer bleiben stehen. | Regel des Programms | TaxReader.cs, VatReturnService.cs, tax.de.json | | |
| 5.9 | S-01 | **Rechnung in fremder Währung.** Nach welchem Kurs ist umzurechnen? | Das Programm rechnet nicht um. Der Beleg fehlt in den Summen und wird als fehlend genannt. | Regel des Programms | TaxReader.cs, tax.de.json | | |
| 5.10 | E-10, S-01 | **Verkäufe an der Kasse.** Wie sollen sie in die Voranmeldung? | Sie fehlen in Voranmeldung und DATEV-Datei; der Kassenabschluss liefert Summen je Satz als Tabelle. Eine technische Sicherheitseinrichtung (TSE) gibt es noch nicht: In Deutschland ist jeder Bon ein „Übungsbeleg – kein Kassenbeleg“. | Regel des Programms | TaxReader.cs, pos.de.json, Paket E-10 | | |
| 5.11 | S-01 | **Zeitraum der Voranmeldung.** Ist Monat ein richtiger Startwert? | Monat; umstellbar auf Quartal. Das Programm prüft nicht, was das Finanzamt verlangt. | Annahme des Plans | TaxModule.cs | | |
| 5.12 | S-01 | **Abgabetag.** Richtig, und was gilt an Wochenenden und Feiertagen? | Der 10. Tag nach Ende des Zeitraums. Er wird nicht auf den nächsten Werktag verschoben. *Beispiel:* November: 10.12. | Annahme des Plans | TaxModule.cs, TaxPeriod.cs | | |
| 5.13 | S-01 | **Dauerfristverlängerung.** Reicht es, die Frist um einen Monat zu verlängern? | Anfangs aus. Eingeschaltet gilt ein Monat mehr. *Beispiel:* November: 10.01. Die Sondervorauszahlung rechnet das Programm nicht und zieht sie nicht ab. | Annahme des Plans | TaxModule.cs, TaxPeriod.cs | | |
| 5.14 | S-01 | **Zusammenfassende Meldung, Inhalt.** Richtig? | Je USt-IdNr. eine Summe, Ware und Dienstleistung getrennt, netto mit Cent. Quelle sind die Rechnungen der Kennzahlen 41 und 21. | Annahme des Plans | TaxStatements.cs | | |
| 5.15 | S-01 | **Zusammenfassende Meldung, Zeitraum und Frist.** Welcher Zeitraum gilt für Ware, welcher für Dienstleistungen, und bis wann ist sie abzugeben? | Sie wird für den gewählten Monat oder das gewählte Quartal gezeigt. Eine eigene Regel, wann monatlich gemeldet werden muss, und eine eigene Abgabefrist hat das Programm nicht. | Annahme des Plans | TaxReportService.cs | | |
| 5.16 | S-01 | **Was für die Schwelle von 10.000 € zählt.** Dürfen Dienstleistungen mitzählen? | Alles, was Verbraucher in anderen EU-Ländern kaufen, netto, auch Dienstleistungen und Verkäufe eines Kleinunternehmers; Differenzbesteuertes nicht. Die Summe kann dadurch zu hoch sein. | Regel des Programms | TaxStatements.cs | | |
| 5.17 | S-01 | **Umsatz für die Grenzen des § 19.** Muss nach vereinnahmtem Geld gerechnet werden? | Gerechnet wird nach Leistungstag, nicht nach Geldeingang. Nicht mitgezählt: Leistungen mit Ort im Ausland, EU-Dienstleistungen, OSS. Steuerfreie Umsätze stehen als eigener Betrag daneben. | Regel des Programms | TaxStatements.cs | | |
| 5.18 | E-01, S-01 | **Gebrauchtware in den Grenzen des § 19.** Zählt der volle Verkaufspreis oder nur die Marge? | Der volle Preis, den der Kunde zahlt. *Beispiel:* Ankauf 249,00 €, Verkauf 449,00 €: 449,00 € zählen. | Regel des Programms | TaxStatements.cs, TaxReader.cs | | |
| 5.19 | S-01 | **Warnung vor der Grenze.** Genügt sie? | Ab 80 % der Grenze warnt das Programm, dass sie nahe ist; als überschritten gilt sie erst oberhalb des Betrags. *Beispiel:* bei 100.000,00 € noch nicht überschritten, bei 100.000,01 € ja. Das Programm stellt nicht von selbst auf Steuer um. | Annahme des Plans | TaxStatements.cs | | |
| 5.20 | S-01, S-02, R-07 | **Wechsel vom Kleinunternehmer zur Regelbesteuerung.** Ab welchem Umsatz genau muss er greifen, und braucht der Schalter ein Datum? | Der Schalter hat kein Datum. Er gilt ab dem Umlegen für alles, auch für ältere Zeiträume ohne abgeschlossene Voranmeldung. Eine abgeschlossene behält ihren Stand. | Regel des Programms | Pakete S-01, S-02, R-07 | | |
| 5.21 | S-01 | **Kleinunternehmer als Käufer.** Richtig, dass er § 13b und Erwerbsteuer schuldet, aber keine Vorsteuer abzieht? | Ja. *Beispiel:* EU-Dienstleistung 1.000,00 €: 190,00 € zu zahlen, 0,00 € Vorsteuer. | Regel des Programms | VatReturnService.cs, Paket S-01 | | |

## 6. Einkauf und Vorsteuer

Wie Eingangsrechnungen behandelt werden.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 6.1 | S-01, W-04 | **Vorsteuer, Zeitpunkt.** Zählt sie im Monat, in dem die Rechnung eingegangen ist? | Ja, nach dem Eingangstag; ohne ihn nach dem Rechnungsdatum. Ob die Leistung schon erbracht ist, prüft das Programm nicht. *Beispiel:* Rechnung vom 28.10., Eingang 03.11.: November. | Regel des Programms | TaxDay.cs | | |
| 6.2 | S-03 | **Eingangsrechnung, deren Eingangsmonat schon festgeschrieben ist.** Darf die Vorsteuer am Tag der Freigabe zählen? | Ja. *Beispiel:* Eingang 30.10., Oktober am 05.12. festgeschrieben, Rechnung am 10.12. freigegeben: Vorsteuer im Dezember, keine berichtigte Voranmeldung für Oktober. | Regel des Programms | DocumentService.Compute.cs, TaxDay.cs | | |
| 6.3 | S-01 | **Erwerb aus der EU und Einkauf nach § 13b, Zeitpunkt.** Welcher Tag gilt hier? | Derselbe wie bei jeder Eingangsrechnung: der Eingangstag. Eine eigene Regel gibt es nicht. | Regel des Programms | TaxDay.cs | | |
| 6.4 | S-01 | **Gutschrift eines Lieferanten.** Mindert sie die Vorsteuer im Monat ihres Eingangs? | Ja, ohne Eingangstag nach ihrem Datum. | Regel des Programms | TaxDay.cs | | |
| 6.5 | W-04 | **Skonto, das die Firma bei Lieferanten abzieht.** Mindert es die Vorsteuer im Monat der Zahlung? | Ja, anteilig je Satz; nur innerhalb der Frist. *Beispiel:* Rechnung 1.190,00 €, 2 % Skonto: 3,80 € weniger Vorsteuer. | Regel des Programms; dort genannt: § 17 UStG | TaxReader.cs, Paket W-04 | | |
| 6.6 | V-03 | **Lieferant in Deutschland.** Richtig, dass Vorsteuer vorgeschlagen wird? | Ja, auch bei Bauleistungen. § 13b nur, wenn die E-Rechnung ihn nennt (Code AE) oder ein Mensch ihn wählt. | Regel des Programms | TaxEngine.cs, InvoiceMapping.cs | | |
| 6.7 | V-03 | **Lieferant in der EU mit USt-IdNr.** Richtig? | Ware: innergemeinschaftlicher Erwerb. Dienstleistung: § 13b, die Firma schuldet die Steuer. | Regel des Programms | TaxEngine.cs | | |
| 6.8 | V-03, W-04 | **Dienstleistung eines Unternehmens außerhalb der EU (z. B. Software aus den USA).** Müsste hier § 13b vorgeschlagen werden? | Vorgeschlagen wird „ohne Vorsteuer“: keine Steuer geschuldet, keine abgezogen. Nennt das Papier keine Steuer, steht da: „Der Lieferant sitzt im Ausland und berechnet keine Steuer. Prüfe den Steuerfall.“ *Beispiel:* 1.000,00 €: in keiner Kennzahl, bis jemand § 13b wählt. | Regel des Programms | TaxEngine.cs, purchasing.de.json | | |
| 6.9 | W-04 | **Satz bei § 13b und Erwerb aus der EU.** Ist der Regelsatz als Startwert richtig? | Immer 19 %, bis ein Mensch einen anderen Satz wählt, denn die Rechnung nennt keinen. | Regel des Programms | InvoiceMapping.cs | | |
| 6.10 | W-04 | **Ausländische Umsatzsteuer auf einer Rechnung.** Richtig, dass sie Aufwand ist? | Sie ist keine Vorsteuer, sondern Teil der Kosten. Einen Antrag auf Vergütung im Ausland kennt das Programm nicht. *Beispiel:* Hotel in Österreich 100,00 € und 10,00 € Steuer: 110,00 € Aufwand. | Regel des Programms | InvoiceMapping.cs | | |
| 6.11 | R-07 | **Eingangsrechnung mit altem Satz, Leistungszeitraum endet unter dem neuen.** Richtig, dass ein Mensch prüfen muss? | Das Programm erkennt den alten Satz nicht als Vorsteuer; die Position wird „ohne Vorsteuer“, bis jemand sie ändert. | Regel des Programms | InvoiceMapping.cs | | |
| 6.12 | W-04 | **Fehlende Pflichtangaben (§ 14 Abs. 4 UStG).** Darf eine Rechnung trotzdem mit Vorsteuer freigegeben werden? | Fehlende Nummer, Steuernummer, Lieferdatum, Anschrift oder ein anderer Empfänger sind Hinweise, sie sperren nicht. | [K] nicht nachgeprüftes Fachwissen | InvoiceChecks.cs | | |
| 6.13 | W-04 | **Abweichende Steuer auf der Eingangsrechnung.** Gilt der Betrag, der auf dem Papier steht? | Ja, die Beträge des Lieferanten gelten, wie sie gedruckt sind. Bis 0,02 € und dazu 0,01 € je Position gilt eine Abweichung zwischen Positionen und Summe als Rundung. | Regel des Programms | SupplierInvoiceFigures.cs, StatedTotals.cs | | |
| 6.14 | W-04 | **Teilweiser Vorsteuerabzug.** Wird er gebraucht? | Es gibt nur „mit Vorsteuer“ oder „ohne Vorsteuer“ je Position. Eine Aufteilung (gemischte Nutzung, § 15 Abs. 4 UStG) rechnet das Programm nicht. | Regel des Programms | TaxProfiles.cs | | |

## 7. Differenzbesteuerung (§ 25a UStG, Gebrauchtware)

Verkauf gebrauchter Ware, bei der nur der Unterschied zwischen Verkaufs- und Einkaufspreis besteuert wird. Zahlen im Beispiel: Ankauf 249,00 €, Verkauf 449,00 €.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 7.1 | E-01 | **Rechenregel.** Ist die Steuer so richtig aus der Marge gerechnet? | Marge = Verkaufspreis − Ankaufspreis; die Steuer steckt darin. *Beispiel:* 449,00 − 249,00 = 200,00 €; 200,00 : 1,19 = 168,07 € netto und 31,93 € Steuer. | [K] nicht nachgeprüftes Fachwissen | MarginScheme.cs | | |
| 7.2 | E-01 | **Verkauf mit Verlust.** Richtig, dass er andere Margen nicht mindert? | Eine negative Marge zählt als 0 und wird nicht verrechnet. *Beispiel:* Stück A +200,00 €, Stück B −50,00 €: versteuert werden 200,00 €, nicht 150,00 €. | [K] nicht nachgeprüftes Fachwissen | MarginScheme.cs | | |
| 7.3 | E-01 | **Gesamtdifferenz und Verzicht.** Werden sie gebraucht? | Beides gibt es nicht, nur die Einzeldifferenz je Stück. Wer verzichten will, wählt an der Position einen anderen Steuerfall. | Annahme des Plans | MarginScheme.cs | | |
| 7.4 | E-01 | **Satz auf die Marge.** Darf ein ermäßigter Satz auf die Marge gelten? | Es gilt der Satz, der beim Artikel eingetragen ist, am Leistungstag; auch 7 % sind möglich. | Annahme des Plans | MarginScheme.cs | | |
| 7.5 | S-01, E-01 | **Marge in der Voranmeldung.** Stehen Marge und Steuer in den richtigen Kennzahlen? | 19 % in 81, 7 % in 86, andere in 35 und 36. *Beispiel:* 168,07 € und 31,93 € in 81. Verkaufspreis (449,00 €) und Ankaufspreis erscheinen nirgends. | Annahme des Plans | TaxProfiles.cs, TaxReader.cs | | |
| 7.6 | V-03 | **Hinweis auf der Rechnung.** Ist der Wortlaut richtig? | „Gebrauchtgegenstände/Sonderregelung: Für die mit § 25a gekennzeichneten Positionen gilt die Differenzbesteuerung nach § 25a UStG; die Umsatzsteuer wird nicht gesondert ausgewiesen.“ An der Position steht „§ 25a“; die Zeile „Netto“ entfällt. | Wortlaut aus einem früheren Programm des Inhabers | TaxProfiles.cs, tax.de.json | | |
| 7.7 | V-03, V-08 | **E-Rechnung bei Differenzbesteuerung.** Kategorie und Code richtig? | Kategorie E (steuerfrei) mit Code VATEX-EU-F und dem Hinweistext. | Annahme des Plans | TaxProfiles.cs | | |
| 7.8 | E-01 | **Ankaufbeleg.** Verlangt § 25a einen Beleg, und welche Angaben braucht er? | Ohne Ankaufspreis und ohne Ankaufbeleg lässt sich die Rechnung nicht ausstellen; die Pflicht zum Beleg ist abschaltbar. Er enthält Verkäufer, Tag, Stück, Zustand, Seriennummer, Preis und die Erklärung in Zeile 7.9. | Annahme des Plans | UsedModule.cs, UsedDocuments.cs | | |
| 7.9 | E-01 | **Erklärung des privaten Verkäufers.** Ist der Text ausreichend? | „Die aufgeführten Gegenstände sind mein Eigentum und frei von Rechten Dritter. Ich verkaufe sie zum genannten Betrag.“ Die Firma kann ihn ändern. | Vorschlag beim Bau | used.de.json | | |
| 7.10 | E-01 | **Ankauf von Privat.** Reicht das Häkchen, und was gilt bei Ankauf von einem Händler? | Auf dem Ankaufbeleg ist „Verkäufer ist Privatperson“ vorbelegt. Ob die Voraussetzungen des § 25a erfüllt sind, entscheidet der Mensch, der den Artikel markiert. | Annahme des Plans | UsedDocuments.cs, used.de.json | | |
| 7.11 | E-01 | **Skonto auf Gebrauchtware.** Mindert es die Marge am Tag der Zahlung? | Ja. *Beispiel:* 2 % von 449,00 € = 8,98 €; Marge 191,02 €, davon 160,52 € netto und 30,50 € Steuer. | Annahme des Plans | MarginScheme.cs | | |
| 7.12 | E-01 | **Skonto, danach Rückgabe eines Teils.** Bleibt der Rest unverändert? | Der Skontoanteil des zurückgenommenen Stücks geht mit ihm zurück und wird nicht auf die übrigen verteilt. | Regel des Programms | Paket E-01 | | |
| 7.13 | E-01 | **Kunde zahlt nicht.** Mindert der Ausfall die Marge? | Nein, das Programm nennt den Fall nur. | Regel des Programms | TaxReader.cs | | |
| 7.14 | E-01 | **Preisnachlass ohne Rückgabe.** Ist Storno und neue Rechnung der richtige Weg? | Ein Einzelstück kommt ganz zurück oder gar nicht. Ein niedrigerer Preis braucht Storno und neue Rechnung. | Regel des Programms | UsedDocuments.cs | | |
| 7.15 | E-01 | **Ankaufspreis wird nachgetragen.** Richtig, dass die Steuer im Monat des Verkaufs zählt? | Ja; war der Monat abgeschlossen, führt es zu einer berichtigten Voranmeldung. | Regel des Programms | Paket E-01 | | |
| 7.16 | E-01 | **Gebrauchtware in ein Land außerhalb der EU.** Geht die steuerfreie Ausfuhr der Differenzbesteuerung vor? | Ja: Vorgeschlagen wird „Ausfuhr“ über den vollen Preis (449,00 € in Kennzahl 43), keine Marge. Wählt jemand trotzdem § 25a, steht da: „Der Beleg ist eine Ausfuhr. Prüfe den Steuerfall.“ | Regel des Programms; dort genannt: § 25a Abs. 5 UStG | UsedDocuments.cs, used.de.json | | |
| 7.17 | E-01 | **Gebrauchtware an ein Unternehmen in der EU.** Bleibt es bei der Differenzbesteuerung? | Ja, vorgeschlagen wird § 25a, keine steuerfreie innergemeinschaftliche Lieferung. | Regel des Programms | UsedDocuments.cs | | |
| 7.18 | E-01 | **Kleinunternehmer mit Gebrauchtware.** Richtig, dass § 25a entfällt? | Es wird nichts vorgeschlagen; die Rechnung trägt den Hinweis nach § 19, Steuer 0. | Regel des Programms | UsedDocuments.cs | | |
| 7.19 | E-01 | **Mehrere gleiche Gebrauchtartikel.** Darf es nur einen Ankaufspreis geben? | Ja, je Artikel einer. Wer zu einem anderen Preis kauft, legt einen eigenen Artikel an. | Regel des Programms | UsedDocuments.cs | | |

## 8. DATEV: Datei und Regeln

Das Programm schreibt eine Datei „Buchungsstapel“ für DATEV. Sie wurde noch nie in DATEV oder dessen Prüfprogramm eingelesen.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 8.1 | S-02 | **Probelauf.** Lässt sich eine Beispieldatei fehlerfrei in DATEV einlesen? | Noch nie geprüft. Das Programm erzeugt die Datei nach der öffentlichen Beschreibung des Formats (EXTF, Version 700). | als offen genannt | ExtfWriter.cs, Paket S-02 | | |
| 8.2 | S-02 | **Format.** Nehmen Sie diese Fassung an? | Buchungsstapel: Kategorie 21, Version 13. Personenkonten: Kategorie 16, Version 5. Zeichensatz Windows-1252. Eine Datei je Monat, höchstens 99.999 Buchungen, nie über ein Wirtschaftsjahr hinaus. | Annahme des Plans | ExtfWriter.cs, DatevRules.cs | | |
| 8.3 | S-02 | **Festschreibung.** Sollen die Buchungen als nicht festgeschrieben ankommen? | Ja: Kennzeichen 0 im Kopf und in jeder Buchung. | Annahme des Plans | ExtfWriter.cs | | |
| 8.4 | S-02 | **Länge der Sachkonten und Beginn des Wirtschaftsjahres.** Richtige Startwerte? | 4 Stellen; Januar. | Annahme des Plans | Datev.cs | | |
| 8.5 | S-02 | **Personenkonten.** Sammelkonto oder ein Konto je Kunde und Lieferant? | Startwert Sammelkonto: Kunden 10000, Lieferanten 70000. Wahlweise ein Konto je Kunde (10000 bis 69999) und Lieferant (70000 bis 99999). | 10000: früheres Programm des Inhabers; 70000 und Bereiche: Hilfeseite von Lexware | Datev.cs, DatevCharts.cs | | |
| 8.6 | V-03, S-02 | **Steuerschlüssel.** Sind das die richtigen? | Umsatz 19 %: 3; Umsatz 7 %: 2; Vorsteuer 19 %: 9; Vorsteuer 7 %: 8. Bei Automatikkonten bleibt das Feld leer. | Annahme des Plans | TaxProfiles.cs, DatevAccountPlan.cs | | |
| 8.7 | V-03, S-02 | **Steuerschlüssel für § 13b und Erwerb aus der EU.** Welche gelten? | Keine hinterlegt. Erwerbe aus der EU gehen auf Automatikkonten (Zeilen 9.28 und 9.29); für § 13b-Einkäufe fehlt auch das Konto (Zeile 9.42). | Lücke, bewusst offen | TaxProfiles.cs, DatevCharts.cs | | |
| 8.8 | S-02 | **Monat der Buchung.** Darf nach Belegdatum gebucht werden, wenn die Steuer in einen anderen Monat fällt? | Ja, DATEV bekommt das Belegdatum. Das Leistungsdatum (Spalten 115 und 116) wird nur auf Wunsch gefüllt. *Beispiel:* Leistung 28.11., Rechnung 05.12.: Voranmeldung November, DATEV Dezember. | Regel des Programms; siehe Widerspruch W5 | Datev.cs, DatevJudge.cs, TaxDay.cs | | |
| 8.9 | S-02 | **Storno.** Ist eine umgedrehte Buchung am Tag des Stornos richtig, oder braucht es eine Generalumkehr? | Umgedrehte Buchung am Tag des Stornos, ohne Kennzeichen für Generalumkehr. Belegfeld 1: Nummer des Stornos, Belegfeld 2: Nummer der Rechnung. | Annahme des Plans | DatevRules.cs, Paket S-02 | | |
| 8.10 | S-02 | **Konto und Gegenkonto.** Steht der Steuerschlüssel an der richtigen Seite? | Konto ist das Personenkonto, Gegenkonto das Sachkonto. Der Schlüssel steht vierstellig (0009). | Annahme des Plans | DatevRules.cs, ExtfWriter.cs, Paket S-02 | | |
| 8.11 | S-02 | **Belegfeld 2.** Erwarten Sie dort die Fälligkeit? | Dort steht nur bei Storno und Gutschrift die Nummer der ursprünglichen Rechnung, nie eine Fälligkeit. | Annahme des Plans | DatevRules.cs, Paket S-02 | | |
| 8.12 | S-02 | **Sachkonten mit mehr als vier Stellen.** Richtig, dass Nullen am Ende dazukommen? | Ja. *Beispiel:* aus 8400 wird bei fünf Stellen 84000. | Annahme des Plans | DatevAccountPlan.cs, Paket S-02 | | |
| 8.13 | S-02 | **Umbuchung zwischen zwei Personenkonten desselben Partners.** Von Hand buchen, oder soll die Datei sie enthalten? | Sie steht nicht in der Datei, sondern mit Soll- und Habenkonto in der Liste „Nicht im Export“. | Regel des Programms | DatevJudge.cs | | |
| 8.14 | S-02 | **Skonto auf steuerfreie, differenzbesteuerte, nicht steuerbare und OSS-Umsätze.** Ist das allgemeine Skontokonto richtig? | Ja, dorthin geht es: 8730 (SKR03), 4730 (SKR04). | Regel des Programms; siehe Widerspruch W6 | DatevAccountPlan.cs, DatevCharts.cs | | |
| 8.15 | S-02, E-01 | **Differenzbesteuerung in DATEV.** Wie soll die Steuer aus der Marge ankommen? | Der ganze Verkaufspreis geht auf 8200 (SKR03) oder 4200 (SKR04), ohne Steuer. Die Steuer aus der Marge steht nicht in der Datei. *Beispiel:* 449,00 € Erlös; die 31,93 € Steuer bucht niemand. | Regel des Programms | DatevCharts.cs, Paket S-02 | | |
| 8.16 | S-02 | **Abweichung zwischen Steuer der Rechnung und Rechnung von DATEV.** Ist die Grenze vertretbar? | Bis 0,02 € oder 0,01 € je Position (der höhere Wert) nur ein Hinweis; darüber fehlt der Beleg in der Datei und steht in einer Liste. | Annahme des Plans | DatevAccountPlan.cs | | |
| 8.17 | S-02 | **Was nicht in der Datei steht.** Genügt die beigelegte Liste „Nicht im Export“? | Fremde Währung; Ausbuchungen und Mahngebühren ohne Konto; Zahlungen an Lieferanten vor der Rechnung; Belege mit unpassender Steuer; Umbuchungen zwischen Personenkonten. Kassenumsätze fehlen ganz. | Regel des Programms | DatevJudge.cs, Paket S-02 | | |
| 8.18 | S-02, E-04 | **Im Voraus berechnete Abos.** Muss abgegrenzt werden? | Das Programm grenzt nicht ab; die ganze Rechnung ist Erlös an ihrem Tag. *Beispiel:* Jahresabo 1.200,00 € netto am 01.07.: 1.200,00 € Erlös im Juli. | Regel des Programms | Paket S-02 | | |

## 9. DATEV: Konten der Vorlagen SKR03 und SKR04

Je Zeile das Konto in SKR03 / SKR04. „Automatik“ heißt: DATEV soll die Steuer aus dem Konto selbst rechnen. Frage in jeder Zeile: Sind beide Konten für diesen Zweck richtig, und stimmt „Automatik“?

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 9.1 | S-02 | **Erlöse 19 %.** Konten richtig? | 8400 / 4400, Automatik | SKR03: früheres Programm des Inhabers; SKR04: Kontenliste steuerschroeder.de | DatevCharts.cs | | |
| 9.2 | S-02 | **Erlöse 7 %.** Konten richtig? | 8300 / 4300, Automatik | SKR03: früheres Programm des Inhabers; SKR04: Kontenliste steuerschroeder.de | DatevCharts.cs | | |
| 9.3 | S-02 | **Erlöse steuerfrei ohne Vorsteuerabzug.** Konten richtig? | 8100 / 4100 | SKR03: früheres Programm des Inhabers; SKR04: Kontenliste steuerschroeder.de | DatevCharts.cs | | |
| 9.4 | S-02 | **Erlöse als Kleinunternehmer.** Konten richtig? | 8192 / 4184 | Hilfeseite von Lexware „Änderungen des Kontenrahmens 2026“ | DatevCharts.cs | | |
| 9.5 | S-02 | **Erlöse nach § 13b (Kunde schuldet).** Konten richtig? | 8337 / 4337 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.6 | S-02 | **Erlöse aus EU-Dienstleistungen.** Konten richtig? | 8336 / 4336 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.7 | S-02 | **Steuerfreie innergemeinschaftliche Lieferungen.** Konten richtig? | 8125 / 4125 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.8 | S-02 | **Steuerfreie Ausfuhren.** Konten richtig? | 8120 / 4120 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.9 | S-02 | **Nicht steuerbare Umsätze (Ort im Ausland).** Konten richtig? | 8338 / 4338 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.10 | S-02 | **Differenzbesteuerte Erlöse (§ 25a).** Konten richtig? | 8200 / 4200 | SKR03: früheres Programm des Inhabers; SKR04: Kontenliste steuerschroeder.de | DatevCharts.cs | | |
| 9.11 | S-02 | **Erlöse aus Fernverkauf (OSS).** Konten richtig? | 8320 / 4320, Automatik | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.12 | S-02 | **Gewährtes Skonto, allgemein.** Konten richtig? | 8730 / 4730 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.13 | S-02 | **Gewährtes Skonto 19 %.** Konten richtig? | 8736 / 4736, Automatik | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.14 | S-02 | **Gewährtes Skonto 7 %.** Konten richtig? | 8731 / 4731, Automatik | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.15 | S-02 | **Gewährtes Skonto als Kleinunternehmer.** Konten richtig? | 8707 / 4707 | Hilfeseite von Lexware „Änderungen des Kontenrahmens 2026“ | DatevCharts.cs | | |
| 9.16 | S-02 | **Gewährtes Skonto § 13b.** Konten richtig? | 8741 / 4741 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.17 | S-02 | **Gewährtes Skonto EU-Dienstleistungen.** Konten richtig? | 8742 / 4742 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.18 | S-02 | **Gewährtes Skonto innergemeinschaftliche Lieferungen.** Konten richtig? | 8743 / 4743 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.19 | S-02 | **Erhaltenes Skonto, allgemein.** Konten richtig? | 3730 / 5730 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.20 | S-02 | **Erhaltenes Skonto 19 %.** Konten richtig? | 3736 / 5736, Automatik | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.21 | S-02 | **Erhaltenes Skonto 7 %.** Konten richtig? | 3731 / 5731, Automatik | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.22 | S-02 | **Erhaltenes Skonto Erwerb EU 19 %.** Konten richtig? | 3748 / 5748, Automatik | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.23 | S-02 | **Erhaltenes Skonto Erwerb EU 7 %.** Konten richtig? | 3746 / 5746, Automatik | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.24 | S-02 | **Erhaltenes Skonto § 13b 19 %.** Konten richtig? | 3151 / 5951, Automatik | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.25 | S-02 | **Wareneinkauf ohne Steuer.** Konten richtig? | 3200 / 5200 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.26 | S-02 | **Wareneinkauf 19 %.** Konten richtig? | 3400 / 5400, Automatik | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.27 | S-02 | **Wareneinkauf 7 %.** Konten richtig? | 3300 / 5300, Automatik | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.28 | S-02 | **Erwerb aus der EU 19 %.** Konten richtig? | 3425 / 5425, Automatik | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.29 | S-02 | **Erwerb aus der EU 7 %.** Konten richtig? | 3420 / 5420, Automatik | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.30 | S-02 | **Fremdleistungen.** Konten richtig? | 3100 / 5900 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.31 | S-02 | **Miete.** Konten richtig? | 4210 / 6310 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.32 | S-02 | **Energie.** Konten richtig? | 4240 / 6325 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.33 | S-02 | **Büro.** Konten richtig? | 4930 / 6815 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.34 | S-02 | **Telefon und Internet.** Konten richtig? | 4920 / 6805 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.35 | S-02 | **Fahrzeuge.** Konten richtig? | 4530 / 6530 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.36 | S-02 | **Reisen.** Konten richtig? | 4660 / 6650 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.37 | S-02 | **Werbung.** Konten richtig? | 4600 / 6600 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.38 | S-02 | **Versicherungen und Beiträge.** Konten richtig? | 4360 / 6400 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.39 | S-02 | **Sonstiger Aufwand.** Konten richtig? | 4900 / 6300 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.40 | S-02 | **Kasse (Barzahlung).** Konten richtig? | 1000 / 1600 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.41 | S-02 | **Bank (Überweisung, Lastschrift).** Konten richtig? | 1200 / 1800 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | DatevCharts.cs | | |
| 9.42 | S-02 | **Zwecke ohne Konto.** Welche Konten gehören hierher? | Leer sind: Einkauf nach § 13b, Karten- und Online-Zahlungen, Fracht und Porto, Geräte und Ausstattung, Umsätze zu 0 %, Rundung, Ausbuchung, Mahngebühr. Solange nichts eingetragen ist, meldet die Vorschau das fehlende Konto. | bewusst leer: keine eindeutige Quelle | DatevCharts.cs | | |

## 10. Buchhaltung im Programm (noch in Arbeit)

Eine eigene Buchhaltung mit Journal. Konten als SKR03 / SKR04, zusätzlich zu Gruppe 9.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 10.1 | E-11 | **Umsatzsteuer 19 %.** Konten richtig? | 1776 / 3806 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.2 | E-11 | **Umsatzsteuer 7 %.** Konten richtig? | 1771 / 3801 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.3 | E-11 | **Umsatzsteuer aus Erwerb EU 19 %.** Konten richtig? | 1774 / 3804 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.4 | E-11 | **Umsatzsteuer aus Erwerb EU, anderer Satz.** Konten richtig? | 1772 / 3802 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.5 | E-11 | **Umsatzsteuer nach § 13b 19 %.** Konten richtig? | 1787 / 3837 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.6 | E-11 | **Umsatzsteuer nach § 13b, anderer Satz.** Konten richtig? | 1785 / 3835 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.7 | E-11 | **Umsatzsteuer aus Fernverkauf (OSS).** Konten richtig? | 1767 / 3817 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.8 | E-11 | **Vorsteuer 19 %.** Konten richtig? | 1576 / 1406 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.9 | E-11 | **Vorsteuer 7 %.** Konten richtig? | 1571 / 1401 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.10 | E-11 | **Vorsteuer aus Erwerb EU 19 %.** Konten richtig? | 1574 / 1404 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.11 | E-11 | **Vorsteuer aus Erwerb EU, anderer Satz.** Konten richtig? | 1572 / 1402 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.12 | E-11 | **Vorsteuer nach § 13b 19 %.** Konten richtig? | 1577 / 1407 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.13 | E-11 | **Vorsteuer nach § 13b, anderer Satz.** Konten richtig? | 1578 / 1408 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.14 | E-11 | **Umsatzsteuer-Vorauszahlungen.** Konten richtig? | 1780 / 3820 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.15 | E-11 | **Eigenkapital.** Konten richtig? | 0800 / 2900 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.16 | E-11 | **Gewinnvortrag.** Konten richtig? | 0860 / 2970 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.17 | E-11 | **Privatentnahmen.** Konten richtig? | 1800 / 2100 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.18 | E-11 | **Privateinlagen.** Konten richtig? | 1890 / 2180 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.19 | E-11 | **Saldenvorträge.** Konten richtig? | 9000 / 9000 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.20 | E-11 | **Löhne und Gehälter.** Konten richtig? | 4100 / 6000 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.21 | E-11 | **Abschreibungen.** Konten richtig? | 4830 / 6220 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.22 | E-11 | **Nebenkosten des Geldverkehrs.** Konten richtig? | 4970 / 6855 | Kontenliste steuerschroeder.de (SKR03, SKR04, Stand 30.06.2026) | Zweig wp/E-11-buchhaltung: DatevCharts.cs | | |
| 10.23 | E-11 | **Beleg eines abgeschlossenen Monats.** Darf er am ersten offenen Tag gebucht werden? | Ja: am Tag nach dem letzten abgeschlossenen Monat, mit dem Belegtag im Text. Für die Umsatzsteuer zählt er an seinem ursprünglichen Steuertag. *Beispiel:* Oktober abgeschlossen, Beleg vom 20.10.: gebucht am 01.11., Steuer im Oktober, also berichtigte Voranmeldung. | Regel des Programms | Zweig wp/E-11-buchhaltung: Ledger.cs, Booker.cs | | |
| 10.24 | E-11 | **Reihenfolge beim Monatsabschluss.** Genügt sie den Grundsätzen ordnungsmäßiger Buchführung? | Erst werden die Belege des Monats festgeschrieben, danach das Journal abgeschlossen. Dazwischen sind Buchungen von Hand noch möglich. Monate schließen der Reihe nach und öffnen nie wieder. Es darf nichts ungebucht und keine Kassenschicht offen sein. | Regel des Programms | Zweig wp/E-11-buchhaltung: PeriodService.cs | | |
| 10.25 | E-11 | **Unveränderbarkeit.** Reicht es, dass das Programm Änderungen an Buchungen ablehnt? | Das Programm lehnt jede Änderung ab; die Datenbank selbst verhindert sie nicht. | Regel des Programms | Zweig wp/E-11-buchhaltung: Paket E-11 | | |
| 10.26 | E-11 | **Was von Hand zu buchen ist.** Mit welchem Buchungssatz jeweils? | Fremde Währung, Zahlung an Lieferanten vor der Rechnung, Ausbuchung mit Steuer, Steuer aus der Marge (§ 25a) eines Monats, Kassendifferenzen, Gutscheine. Das Programm listet sie unter „Nicht gebucht“. | Regel des Programms | Zweig wp/E-11-buchhaltung: Paket E-11 | | |
| 10.27 | E-11, V-10 | **Mahngebühren.** Ist es richtig, sie ohne Umsatzsteuer zu buchen, und auf welches Konto? | Erlös ohne Umsatzsteuer; das Konto nennt die Firma selbst. | Regel des Programms; siehe Widerspruch W7 | Zweig wp/E-11-buchhaltung: Paket E-11; DatevCharts.cs | | |
| 10.28 | E-11 | **Jahreswechsel.** Darf der Gewinnvortrag von Hand gebucht werden? | Das Programm bucht ihn nicht. Bestandskonten laufen weiter, Erfolgskonten beginnen bei null. | Regel des Programms | Zweig wp/E-11-buchhaltung: Paket E-11 | | |
| 10.29 | E-11 | **Kleinunternehmer.** Ist nicht abziehbare Steuer Aufwand, auch die selbst geschuldete nach § 13b? | Ja, beides geht in den Aufwand der Eingangsrechnung. | Regel des Programms | Zweig wp/E-11-buchhaltung: Posting-Regeln | | |

## 11. Aufbewahrung und Festschreibung (GoBD)

Festschreiben heißt: Ein Monat wird geschlossen, seine Belege sind danach unveränderlich.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 11.1 | S-03 | **Buchungsbelege.** Frist richtig? | 8 Jahre: Rechnungen und Belege, eigene und die von Lieferanten | dort genannt: § 147 AO, gelesen am 27.12.2026; [V] im Recherchebericht belegt | RetentionRules.cs | | |
| 11.2 | S-03 | **Bücher und Verfahrensdokumentation.** Frist richtig? | 10 Jahre | dort genannt: § 147 AO, gelesen am 27.12.2026 | RetentionRules.cs | | |
| 11.3 | S-03 | **Geschäftsbriefe.** Frist und Zuordnung richtig? | 6 Jahre: Angebote, Aufträge, Lieferscheine | dort genannt: § 147 AO, gelesen am 27.12.2026 | RetentionRules.cs | | |
| 11.4 | S-03 | **Beginn der Frist.** Ende des Jahres, in dem der Beleg entstand? | Ja. *Beispiel:* Rechnung aus 2026, 8 Jahre: bis 31.12.2034. Dass die Frist nicht endet, solange die Steuer noch festgesetzt werden kann, rechnet das Programm nicht. | dort genannt: § 147 AO, gelesen am 27.12.2026 | RetentionRules.cs | | |
| 11.5 | S-03 | **Nach Ablauf.** Richtig, dass nichts von selbst gelöscht wird? | Ja; Kontakte bleiben so lange wie ihr letzter Beleg. | Regel des Programms | Paket S-03 | | |
| 11.6 | S-03 | **Erinnerung ans Festschreiben.** Ist 40 Tage nach Monatsende spät genug und früh genug? | 40 Tage nach Ende des Monats; 0 schaltet sie ab, höchstens 365. *Beispiel:* Oktober: Hinweis ab 11.12., dem 41. Tag. | Annahme des Plans; siehe Widerspruch W4 | TaxScope.cs, TaxModule.cs, PeriodLockService.cs | | |
| 11.7 | S-03 | **Lücken im Nummernkreis.** Genügt eine schriftliche Begründung? | Fehlt eine Rechnungsnummer oder ist die Reihenfolge verletzt, hält das Programm das Festschreiben an. Wer das Recht dazu hat, bestätigt mit Grund, Name und Zeit; das bleibt für die Prüfung sichtbar. *Beispiel:* RE-0017 fehlt, Grund „beim Umzug der Daten verloren“. | Regel des Programms | PeriodPass.cs, tax.de.json | | |
| 11.8 | S-03 | **Fehlende Dateien (PDF, XML, Original).** Genügt auch hier eine Begründung? | Ja, wie bei Lücken. Ein nachträglich **veränderter** Beleg lässt sich nicht begründen: Der Monat bleibt offen, bis die Datei aus einer Sicherung zurück ist. | Regel des Programms | PeriodPass.cs, tax.de.json | | |
| 11.9 | S-03 | **Letzte Nummer fehlt.** Ist diese Grenze vertretbar? | Fehlt die jeweils letzte Nummer, merkt es das Programm erst, wenn eine spätere vergeben ist. | Regel des Programms | Paket S-03 | | |
| 11.10 | S-03 | **Korrektur in einem festgeschriebenen Monat.** Richtig, dass er nie wieder öffnet? | Ja; Storno und Gutschrift tragen das heutige Datum. Die Voranmeldung wird berichtigt, wenn ein Storno zurückwirkt (Zeile 5.5). | Regel des Programms | PeriodLockService.cs, Paket S-03 | | |
| 11.11 | S-03, E-06 | **Bankumsatz eines festgeschriebenen Monats.** Darf er heute gebucht werden? | Ja: Buchung heute, der Banktag bleibt gespeichert und steht im Buchungstext für DATEV. Das Skonto richtet sich nach dem Banktag, die Steuerminderung daraus zählt im heutigen Monat. *Beispiel:* Zahlung 30.10., zugeordnet am 10.12., Oktober fest: gebucht am 10.12., der Text beginnt mit „Bank 30.10.2026“. | Regel des Programms | PaymentService.cs, DatevText.cs, Paket S-03 | | |
| 11.12 | S-03 | **Eingangsrechnung ohne Datei.** Genügt ein Hinweis? | Sie wird genannt, hält das Festschreiben aber nicht auf. | Regel des Programms | Paket S-03 | | |
| 11.13 | S-03 | **Daten für die Prüfung.** Reicht die Form? | Tabellen (CSV) und Dateien in einem Archiv, ohne die Beschreibungsdatei index.xml. | Annahme des Plans | Paket S-03 | | |
| 11.14 | S-03 | **Verfahrensdokumentation.** Lesen und ändern Sie die Vorlage? | Das Programm liefert Textentwürfe, gekennzeichnet als „Vorlage, noch nicht steuerlich geprüft“. | Annahme des Plans | Paket S-03, tax.de.json | | |
| 11.15 | S-03, E-07 | **Aufmaße vom Bau.** Müssen sie aufbewahrt werden, und wie lange? | Keine eigene Regel. | Lücke, als offen genannt | Paket S-03 | | |

## 12. Baustellen und Handwerk

Abschlags- und Schlussrechnungen, § 13b, Bauabzugsteuer, Handwerkerleistungen.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 12.1 | E-07, B-03 | **§ 13b bei Bauleistungen.** Reicht ein Schalter an der Baustelle? | Nur wenn der Schalter „Kunde ist selbst Bauleister“ an ist, schlägt das Programm § 13b vor. Eine Bescheinigung (USt 1 TG) verlangt es nicht. Bei Bruttopreisen, Privatkunden und eigener Kleinunternehmerschaft geht es nicht. | Annahme des Plans; siehe Widerspruch W13 | SiteService.cs, site.de.json, Paket E-07 | | |
| 12.2 | E-07 | **Abschlagsrechnung.** Darf jede nur den Zuwachs berechnen? | Ja. *Beispiel:* fertig 10.000,00 €, bisher 6.000,00 € berechnet: Rechnung 4.000,00 € und 760,00 € Steuer. Darunter stehen alle früheren Rechnungen mit ihrer Steuer. | Regel des Programms; dort genannt: § 14 Abs. 5 UStG | SiteRules.cs, Paket E-07 | | |
| 12.3 | E-07 | **Schlussrechnung.** Genügt der Rest, oder muss die Gesamtleistung mit Abzug aller Abschläge dastehen? | Berechnet wird nur der Rest, mit der Aufstellung der früheren Rechnungen. Die Form „Gesamtleistung minus Abschläge“ gibt es noch nicht. | Regel des Programms; dort genannt: § 14 Abs. 5 S. 2 UStG | SiteRules.cs, Paket E-07 | | |
| 12.4 | E-07 | **Leistungszeitraum.** Richtig bestimmt? | Vom Tag nach der letzten Rechnung (sonst Baubeginn) bis zum letzten aufgemessenen Arbeitstag; Schlussrechnung bis zur Abnahme. | Regel des Programms; dort genannt: UStAE 13.2, § 13 UStG | SiteRules.cs | | |
| 12.5 | E-07 | **Sicherheitseinbehalt.** Muss die Steuer darauf sofort bezahlt werden? | Ja, der Einbehalt mindert weder Rechnung noch Steuer. *Beispiel:* Rechnung 11.900,00 €, 5 % Einbehalt = 595,00 €: Steuer 1.900,00 € sofort. Startwert 0 %; gerechnet vom Bruttobetrag, bei § 13b vom Nettobetrag. | Regel des Programms; dort als offen genannt: § 17 UStG, BFH V R 31/12 | SiteRules.cs, Paket E-07 | | |
| 12.6 | B-03 | **Bauabzugsteuer (§ 48b EStG).** Was muss das Programm können? | Es gibt nur zwei Felder am Kontakt: „Freistellungsbescheinigung § 48b gültig bis“ und „Steuernummer auf der Bescheinigung“. Keine Warnung bei Ablauf, kein Abzug von 15 %. | Annahme des Plans | Zweig wp/B-03-handwerk: handwerk.json | | |
| 12.7 | E-07, B-03 | **Handwerkerleistungen (§ 35a EStG), Text.** Ausreichend? | Bei Privatkunden: „Im Rechnungsbetrag enthaltene Lohnkosten: {Betrag} ({Steuer})“. Abschaltbar. | Annahme des Plans | site.de.json, SiteRules.cs | | |
| 12.8 | E-07 | **Lohnanteil.** Startwerte richtig, und gehören Maschinen- und Fahrtkosten dazu? | Dienstleistung 100 %, Ware 0 %, je Position änderbar; Hinweis am Feld: „Mit Maschinen- und Fahrtkosten.“ Ist ein Anteil unbekannt, fehlt der Text, und ein Hinweis erscheint. | Annahme des Plans | SiteRules.cs, site.de.json | | |
| 12.9 | E-07 | **Hinweis an Privatkunden, die Rechnung zwei Jahre aufzubewahren.** Wird er gebraucht (§ 14 Abs. 4 Nr. 9 UStG)? | Diesen Hinweis gibt es nicht. | Lücke, als offen genannt | Paket E-07 | | |
| 12.10 | E-07 | **Zusatzarbeiten auf der Baustelle.** Richtig, dass sie den Regelsatz bekommen? | Ja, immer 19 %. | Regel des Programms | SiteService.cs | | |

## 13. Vermietung

Vermietung beweglicher Sachen (Maschinen, Geräte).

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 13.1 | E-12 | **Steuersatz der Miete.** Gilt immer der Regelsatz? | Ja, 19 %, auch wenn der Gegenstand beim Verkauf 7 % hätte (Anlage 2 UStG). | Annahme des Plans | RentalBillingService.cs, Paket E-12 | | |
| 13.2 | E-12 | **Miete in Abschnitten.** Ist jeder berechnete Abschnitt eine Teilleistung? | Ja, jeder hat seinen eigenen Zeitraum und den Satz seines letzten Tages. *Beispiel:* Miete 15.11. bis 14.02., monatlich berechnet: drei Teilleistungen. | Annahme des Plans | RentalBillingService.cs, Paket E-12 | | |
| 13.3 | E-12 | **Satzwechsel innerhalb eines Abschnitts.** Zählt der letzte Tag des Abschnitts? | Ja, für den ganzen Abschnitt. Abschnitte mit verschiedenen Sätzen kommen auf getrennte Rechnungen. | Regel des Programms | RentalBillingService.cs, rental.de.json | | |
| 13.4 | E-12 | **Kaution.** Richtig, dass sie nicht als Umsatz zählt, und wie ist sie zu buchen? | Sie steht nur am Mietvertrag. Keine Rechnung, keine Steuer, keine Buchung als Verbindlichkeit. | Regel des Programms | Paket E-12 | | |
| 13.5 | E-12 | **Einbehaltene Kaution.** Schadenersatz ohne Steuer oder Entgelt mit Steuer? | Das Programm schlägt nichts vor: „Wähle den Steuerfall selbst, im Zweifel mit deiner Steuerberatung.“ Der Betrag gilt als brutto, oder er bleibt ganz von der Rechnung weg. Einen Fall „Schadenersatz“ gibt es nicht. *Beispiel:* 119,00 € für einen Schaden: als steuerpflichtig wären darin 19,00 € Steuer. | Regel des Programms | rental.de.json, Paket E-12 | | |
| 13.6 | E-12 | **Vermietung an Kunden im Ausland.** Reichen die allgemeinen Regeln? | Es gelten die Vorschläge für Dienstleistungen (Gruppe 3). Eine eigene Regel für Fahrzeuge oder langfristige Vermietung gibt es nicht. | Regel des Programms | Paket E-12 | | |

## 14. Handel, Gastronomie, Mahnwesen

Vorgaben der Branchen und des Mahnwesens.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 14.1 | B-01 | **Handel mit Gebrauchtware.** Richtig, dass § 25a nur je Position gilt, nie für die ganze Firma? | Ja; OSS ist anfangs aus, der Ankaufbeleg ist Pflicht. | Annahme des Plans | Paket B-01 (noch nicht gebaut) | | |
| 14.2 | B-04 | **Gastronomie.** Speisen ermäßigt, Getränke zum Regelsatz: Ausnahmen? | Speisen mit dem Satz „Speisen“ (heute 7 %), Getränke 19 %. Ausnahmen, etwa für Milchgetränke, sind nicht vorgesehen. | Annahme des Plans | Paket B-04 (noch nicht gebaut), TaxProfiles.cs | | |
| 14.3 | B-04 | **Menü aus Speise und Getränk zu einem Preis.** Wie ist aufzuteilen? | Noch keine Regel, auch nicht für Außer-Haus-Verkauf. | Lücke, nicht entschieden | Paket B-04 | | |
| 14.4 | V-10 | **Mahngebühr.** Welche Beträge je Mahnstufe sind vertretbar? | 0,00 € je Stufe, bis Sie Werte nennen. | Entscheidung im Plan | DunningDefaults.cs, README des Plans | | |
| 14.5 | V-10 | **Verzugszinsen.** Welcher Satz für Unternehmen, welcher für Verbraucher? | 0 %. Rechnung: offener Betrag × Satz × Tage : 365. *Beispiel mit angenommenen 10 %:* 1.000,00 €, 73 Tage: 20,00 €. | Entscheidung im Plan | Paket V-10 | | |
| 14.6 | V-10 | **Bezahlte Mahngebühr und Zinsen.** Richtig, dass keine Umsatzsteuer anfällt? | Ja, sie erscheinen nicht in der Voranmeldung. | Regel des Programms | Paket V-10 | | |

## 15. Österreich

Eigener Abschnitt; nur zu prüfen, wenn Sie dazu Auskunft geben. Quellen: amtliche und öffentliche Seiten, gelesen am 22.12.2026.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 15.1 | X-04 | **Steuersätze.** Richtig? | 20 % Regelsatz, 10 % und 13 % ermäßigt, je ab 01.01.2022 | öffentliche Seite, gelesen am 22.12.2026 | TaxProfiles.Countries.cs | | |
| 15.2 | X-04 | **Grundnahrungsmittel.** Satz und Beginn richtig? | 4,9 % ab 01.07.2026 | öffentliche Seite, gelesen am 22.12.2026 | TaxProfiles.Countries.cs | | |
| 15.3 | X-04 | **Speisen in der Gastronomie und Übernachtung.** Richtig? | je 10 % | öffentliche Seite, gelesen am 22.12.2026 | TaxProfiles.Countries.cs | | |
| 15.4 | X-04 | **Kleinunternehmer, Grenzen.** Richtig? | 55.000 € brutto, laufendes Jahr bis 60.500 € brutto, ab 2025 | öffentliche Seite, gelesen am 22.12.2026 | TaxProfiles.Countries.cs | | |
| 15.5 | X-04 | **UID des Kunden.** Ab welchem Betrag nötig? | Hinweis ab mehr als 10.000 € brutto. Die eigene Steuernummer ersetzt die UID nicht. | öffentliche Seite, gelesen am 22.12.2026 | TaxProfiles.Countries.cs | | |
| 15.6 | X-04 | **Kennzahlen der Umsätze.** Richtig? | 20 %: 022; 10 %: 029; 13 %: 006; 4,9 %: 124. Dieselben für die Differenzbesteuerung. | 022, 029 und 006 abgeleitet, nicht nachgelesen | TaxProfiles.Countries.cs | | |
| 15.7 | X-04 | **Kennzahlen steuerfreier Umsätze.** Richtig? | Innergemeinschaftliche Lieferung 017; Ausfuhr 011; Steuerschuld des Kunden 021; sonst steuerfrei 020. Keine Kennzahl für Kleinunternehmer. | öffentliche Seite, gelesen am 22.12.2026; siehe Widerspruch W8 | TaxProfiles.Countries.cs | | |
| 15.8 | X-04 | **Kennzahlen des Einkaufs.** Richtig? | Vorsteuer 060; Steuerschuld des Empfängers 057, Vorsteuer daraus 066; Erwerbe 070 (4,9 %: 125), Vorsteuer daraus 065. Nicht enthalten: Bauleistungen (048, 082), Schrott (032, 089) und die Aufteilung der Erwerbe nach Sätzen (072, 073, 088). | öffentliche Seite, gelesen am 22.12.2026 | TaxProfiles.Countries.cs | | |
| 15.9 | X-04 | **Hinweise auf der Rechnung.** Wortlaut richtig? | „Umsatzsteuerfrei aufgrund der Kleinunternehmerregelung (§ 6 Abs. 1 Z 27 UStG).“; „Steuerfreie innergemeinschaftliche Lieferung (Art. 6 Abs. 1 iVm Art. 7 UStG)“; „Steuerfreie Ausfuhrlieferung (§ 6 Abs. 1 Z 1 iVm § 7 UStG)“; „Nicht im Inland steuerbare Leistung“ | öffentliche Seite, gelesen am 22.12.2026 | tax.de.json | | |
| 15.10 | X-04 | **Differenzbesteuerung (§ 24 UStG).** Wortlaut richtig? | „Differenzbesteuerung nach § 24 UStG für die so gekennzeichneten Positionen; die Umsatzsteuer wird nicht gesondert ausgewiesen.“ | öffentliche Seite, gelesen am 22.12.2026 | tax.de.json | | |
| 15.11 | X-04 | **Was fehlt.** Wird es gebraucht? | Kein Vordruck der Voranmeldung, keine DATEV-Schlüssel, kein Satz von 19 % für Jungholz und Mittelberg. | Lücke, als offen genannt | TaxProfiles.Countries.cs | | |
| 15.12 | X-04, S-03 | **Aufbewahrung.** Welche Fristen gelten? | Es gelten die deutschen Startwerte 8, 10 und 6 Jahre. | Regel des Programms | RetentionRules.cs, TaxScope.cs | | |

## 16. Schweiz und Liechtenstein

Eigener Abschnitt; nur zu prüfen, wenn Sie dazu Auskunft geben.

| Nr. | Paket | Gegenstand und Frage | Heutiger Wert | Quelle des Werts | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|---|
| 16.1 | X-04 | **Steuersätze.** Richtig? | 8,1 % Normalsatz, 2,6 % reduziert, 3,8 % Beherbergung, ab 01.01.2024 | öffentliche Seite, gelesen am 22.12.2026 | TaxProfiles.Countries.cs | | |
| 16.2 | X-04 | **Rundung.** Genügt es, den Zahlbetrag auf 5 Rappen zu runden? | Zahlbetrag auf 0,05 CHF, die Steuer nicht. *Beispiel:* 108,12 CHF wird 108,10 CHF. | öffentliche Seite, gelesen am 22.12.2026 | TaxProfiles.Countries.cs | | |
| 16.3 | X-04 | **Umsatzgrenze der Steuerpflicht.** Betrag und Zeitraum richtig? | 100.000 CHF, für Vorjahr und laufendes Jahr. Die Grenze von 250.000 CHF für Vereine fehlt. | öffentliche Seite, gelesen am 22.12.2026 | TaxProfiles.Countries.cs | | |
| 16.4 | X-04 | **Dienstleistung an Privatpersonen im Ausland.** Richtig, dass keine Schweizer Steuer anfällt? | Ja, Vorschlag „Leistung mit Ort im Ausland“. | öffentliche Seite, gelesen am 22.12.2026 | TaxProfiles.Countries.cs, TaxEngine.cs | | |
| 16.5 | X-04 | **Einkauf im Ausland.** Bezugsteuer richtig behandelt? | Es gibt den Fall „Bezugsteuer“ (Art. 45 MWSTG); vorgeschlagen wird er nicht, ein Mensch wählt ihn. | öffentliche Seite, gelesen am 22.12.2026 | TaxProfiles.Countries.cs, TaxEngine.cs | | |
| 16.6 | X-04 | **Hinweise auf der Rechnung.** Wortlaut richtig? | „Von der Steuer befreite Ausfuhr (Art. 23 Abs. 2 Ziff. 1 MWSTG)“; „Leistung mit Ort im Ausland (Art. 8 Abs. 1 MWSTG), nicht der Schweizer Mehrwertsteuer unterstellt“ | öffentliche Seite, gelesen am 22.12.2026 | tax.de.json | | |
| 16.7 | X-04 | **Gebrauchtware (Art. 24a MWSTG).** Marge oder voller Preis mit Abzug des Ankaufs? | Marge: „Margenbesteuerung nach Art. 24a MWSTG für die so gekennzeichneten Positionen; die Mehrwertsteuer wird nicht ausgewiesen.“ | öffentliche Seite, gelesen am 22.12.2026; Regel offen | TaxProfiles.Countries.cs, tax.de.json | | |
| 16.8 | X-04 | **Ziffern der MWST-Abrechnung.** Welche gelten je Fall? | Keine hinterlegt; das Formular war beim Bau nicht abrufbar. | Lücke, als offen genannt | TaxProfiles.Countries.cs | | |
| 16.9 | X-04 | **Gebiet.** Gehört Liechtenstein zum Inland, und was gilt für Büsingen? | Liechtenstein gilt als Inland; Büsingen muss ein Mensch von Hand wählen. | öffentliche Seite, gelesen am 22.12.2026 | TaxProfiles.Countries.cs | | |
| 16.10 | X-04, S-03 | **Aufbewahrung.** Welche Fristen gelten? | Es gelten die deutschen Startwerte 8, 10 und 6 Jahre. | Regel des Programms | RetentionRules.cs, TaxScope.cs | | |

## Widersprüche

Hier sagen zwei Stellen im Programm oder in seiner Baubeschreibung Verschiedenes. Nichts davon ist entschieden oder geändert.

| Nr. | Thema | Was sich widerspricht | Zeilen | Stelle | Ergebnis | Anmerkung der Beratung |
|---|---|---|---|---|---|---|
| W1 | **E-Rechnung: Tag der Pflicht** | Das Programm nennt nur den 01.01.2028 „für alle Ausgangsrechnungen an Unternehmen“. Der Recherchebericht nennt zusätzlich den 01.01.2027 für Firmen mit mehr als 800.000 € Umsatz im Jahr 2026 und Ausnahmen (Rechnungen bis 250 € brutto, Kleinunternehmer). | 2.11 | VatReturnForm.cs, tax.de.json gegen Bericht 09 und Paket S-01 | | |
| W2 | **Ware und Dienstleistung in ein Land außerhalb der EU** | Der Vorschlag gibt Ware und Dienstleistung auf derselben Rechnung verschiedene Steuerfälle (Ausfuhr und nicht steuerbar). Die Prüfung der E-Rechnung lehnt genau diese Mischung ab. | 3.10, 3.8 | SupplyCases.cs gegen EInvoiceRules.cs | | |
| W3 | **§ 13b: USt-IdNr. des Kunden** | Der Steuerfall verlangt nur, dass der Kunde Unternehmen ist. Die Prüfung der E-Rechnung verlangt zusätzlich seine USt-IdNr. | 2.3, 12.1 | TaxProfiles.cs gegen EInvoiceRules.cs | | |
| W4 | **Erinnerung ans Festschreiben** | Startwert 40 Tage. Die einzige gefundene Quelle sagt „bis zum Ablauf des folgenden Monats“, also 28 bis 31 Tage. | 11.6 | TaxModule.cs gegen Paket S-03 | | |
| W5 | **Monat in Voranmeldung und DATEV** | Die Voranmeldung zählt nach Leistungstag und das Storno im Monat der Rechnung. DATEV bekommt das Belegdatum und das Storno an seinem eigenen Tag. Beide Summen können je Monat abweichen. | 8.8, 8.9, 5.5 | TaxDay.cs gegen DatevJudge.cs; im Paket S-02 beschrieben | | |
| W6 | **Skonto auf nicht steuerbare Umsätze** | Die Beschreibung nennt 8338 / 4338. Das Programm nimmt das allgemeine Skontokonto 8730 / 4730. | 8.14 | Paket S-02, Nr. 10, gegen DatevAccountPlan.cs und DatevCharts.cs | | |
| W7 | **Konto der Mahngebühren** | Die Beschreibung der Buchhaltung spricht von dem Konto, das die Vorlage nennt. Die Vorlage nennt keines. | 10.27, 9.42 | Paket E-11 gegen DatevCharts.cs | | |
| W8 | **Österreich: Kennzahlen** | Die Quellentabelle führt auch 019 und 037 auf. Das Programm benutzt sie nicht. | 15.7 | Paket X-04 gegen TaxProfiles.Countries.cs | | |
| W9 | **§ 13b beim Einkauf** | Für erhaltenes Skonto nach § 13b gibt es ein Konto (3151 / 5951), für den Einkauf selbst keines. | 9.24, 9.42 | DatevCharts.cs in sich | | |
| W10 | **Herkunft der Aufbewahrungsfristen** | Der Plan führt 10 und 6 Jahre als ungeprüftes Wissen, das Programm nennt dafür § 147 AO, gelesen am 27.12.2026. | 11.2, 11.3 | Paket S-04 gegen RetentionRules.cs | | |
| W11 | **Befreiungscodes der E-Rechnung** | Das Steuerprofil kennt nur den Code der Differenzbesteuerung und nennt die übrigen offen. Beim Schreiben der E-Rechnung setzt das Programm für vier weitere Fälle Standardcodes ein. | 2.10 | TaxProfiles.cs, Paket V-03 gegen EInvoiceDataBuilder.cs | | |
| W12 | **Steuerschlüssel 3 und 2** | Sie sind für Umsätze hinterlegt, werden mit den Vorlagen aber nie geschrieben, weil 8400 / 4400 und 8300 / 4300 Automatikkonten sind. | 8.6, 9.1 | TaxProfiles.cs gegen DatevCharts.cs | | |
| W13 | **Name des Schalters für § 13b** | Die Beschreibung nennt ihn „Auftraggeber ist selbst Bauunternehmen“. Im Programm steht „Kunde ist selbst Bauleister“. | 12.1 | Pakete E-07 und B-03 gegen site.de.json | | |
