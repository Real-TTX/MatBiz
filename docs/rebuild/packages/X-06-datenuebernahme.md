---
id: X-06
title: Datenübernahme aus MatBill und Generation 2
phase: X
lane: server
repo: MatBiz
size: M
depends: [V-12]
status: offen
---

# X-06 · Datenübernahme aus MatBill und Generation 2

## Ziel

Wer von MatBill oder von einem MatBiz der Generation 2 kommt, nimmt seine Daten mit: Kontakte, Artikel, Belege mit ihren Nummern
und PDFs, offene Posten. Ausgestellte Belege kommen als Altbelege an, unverändert und mit ihrer alten Nummer; die Nummernkreise
laufen danach lückenlos weiter. Dies ist ein Ausblick und wird nur gebaut, wenn eine echte Installation ihn braucht.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 5.1, 5.2 und 10; `README.md`, Entscheidungen 1 und 2; `research/06`, Abschnitte 2 und 3.
- MatBill, Stand `origin/dev`: `docs/APP-API.md` (`GET /changes`, `GET /documents/{id}/pdf`, Abschnitt „How MatBill maps its data“),
  `src/MatBill/Services/AppLibraryService.cs`, `ExportService.cs`. Branch `gen2`: je Modul `Data/<Modul>DbContext.cs` unter `src/Modules`.
- Pakete V-04 (Festschreiben, Hash), K-08 (`SetNextAsync`, `INumberUsage`), K-21 (Import mit Probelauf), V-10 (offene Posten).

## Umfang

Warum später: Generation 2 hat keine Installation im Betrieb, und MatBill bleibt ein eigenes Produkt mit seinen Daten (README,
Entscheidung 2). Übernommen wird erst, wenn jemand wirklich wechselt; dann zeigen dessen Daten, was der Importer können muss.

1. Rahmen `MatBiz.Kernel/Migration`: eine Übernahme ist ein Lauf mit Quelle, Probelauf, Protokoll je Datensatz und Zuordnung von
   alter zu neuer Id; ein zweiter Lauf ergänzt, statt zu verdoppeln. Seite unter den Einstellungen der Firma, nur für Verwalter.
2. Altbeleg: Weg im Belegkern, einen bereits ausgestellten Beleg mit fremder Nummer, Datum, Summen, Momentaufnahme und PDF
   abzulegen, als „übernommen“ gekennzeichnet, ohne neu zu rechnen und ohne Ereignis „ausgestellt“. V-04 sieht das nicht vor; den
   Weg baut P-10, und er braucht das Ja des Inhabers, weil er die Regel „Rechnungen und Gutschriften bekommen ihre Nummer beim
   Ausstellen, lückenlos“ berührt. Hier wird er nur genutzt.
3. Quelle MatBill: über die App-API mit Geräte-Anmeldung (Kunden, Artikel, Rechnungen, Angebote, Serien, Ausgaben mit Belegen),
   PDFs und E-Rechnungen als Dateien; Entwürfe bleiben Entwürfe; Serien werden Abos (E-04), wenn das Modul an ist.
4. Quelle Generation 2: lesender Zugriff auf deren Datenbank (Verbindungszeichenfolge für einen Lauf), je Schema ein Leser; Kunden
   und Lieferanten werden Kontakte mit Rollen, § 25a-Felder gehen an E-01, Lagerbestand als Anfangsbestand (eine Buchung je Artikel).
5. Danach: Nummernkreise weiterstellen (`SetNextAsync`), offene Posten für unbezahlte Altbelege, Bericht „Summen alt gegen neu“.

## Nicht im Umfang

MatBill ablösen oder zum „MatBiz nur mit Rechnungen“ machen; Übernahme aus fremden Programmen (CSV über K-21); Umzug nach MatCloud (X-01).

## Fertig, wenn

- [ ] Eine echte Installation will wechseln, ihre Daten liegen als Kopie vor; `MigrationTests.A_second_run_adds_nothing`, `…A_dry_run_writes_nothing`.
- [ ] Ein übernommener Altbeleg zeigt sein ursprüngliches PDF, lässt sich nicht ändern und ist nur durch einen Gegenbeleg zu korrigieren.
- [ ] Nach der Übernahme vergibt die nächste Rechnung die nächste Nummer; `INumberUsage` meldet die alten Nummern als belegt.
- [ ] Der Bericht „alt gegen neu“ stimmt je Jahr und Steuersatz auf den Cent; Abweichungen stehen mit Belegnummer im Protokoll.

## Hinweise

- Entscheidung des Inhabers: ob überhaupt. Der Plan nimmt an: nein, bis ein echter Bedarf da ist; MatBill wird nicht verändert.
- Voraussetzungen außer `depends`: V-10 (offene Posten), W-01 (Bestände), E-04 (Serien); ein Schlüssel für die App-API von MatBill.
- Offene Fragen: Steuerfälle alter Belege (MatBill kennt nur S, Z, E; Generation 2 nur 19, 7, 0 und § 25a) auf welche Fälle aus V-03?
  Zählen Altbelege in Voranmeldung und DATEV-Export, oder gelten Zeiträume vor dem Stichtag als abgeschlossen? Bleibt die alte
  Installation lesbar, bis die Aufbewahrungsfrist endet (acht Jahre für Buchungsbelege, Bericht 09), oder zieht alles um?
