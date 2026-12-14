---
id: P-10
title: Altbelege übernehmen
phase: P
lane: server
repo: MatBiz
size: M
depends: [V-04, V-09]
status: vorschlag
---

# P-10 · Altbelege übernehmen

## Ziel

Der Belegkern nimmt Belege an, die anderswo ausgestellt wurden: mit fremder Nummer, Datum, Summen, Momentaufnahme und ursprünglichem
PDF. Ein Altbeleg ist von Anfang an festgeschrieben und wird nur durch einen Gegenbeleg korrigiert; X-06 baut darauf auf.

## Warum

Der Belegkern kennt nur einen Weg zur Nummer: das Ausstellen, lückenlos im eigenen Kreis (ARCHITECTURE 5.2, G11). Wer von MatBill oder
Generation 2 kommt, bringt Rechnungen mit Nummern mit, die in keinem Kreis von MatBiz entstanden sind und deren PDF das Original
bleibt. X-06 nennt diesen Weg als eigenes Paket mit Ja des Inhabers, weil er die Regel „Nummer nur beim Ausstellen" berührt.

## Grober Umfang

- `DocumentOrigin` (`Issued`, `Imported`) am Beleg; `IDocuments.ImportIssuedAsync(ImportedDocumentInput)` mit Nummer, Datum,
  Leistungsdatum, Momentaufnahme, Steuerzeilen, Summen und PDF (Datei über K-15, Hash wie beim Ausstellen).
- Prüfungen: Nummer eindeutig je Belegart und Firma, Summen stimmen mit den Steuerzeilen auf den Cent, Steuerfall bekannt (V-03).
- `INumberUsage` (K-08) meldet übernommene Nummern als belegt; `SetNextAsync` stellt den Kreis hinter die höchste.
- Altbelege zählen in offenen Posten (V-10), Liste, Suche, Belegkette; E-Rechnung nur übernommen, nie erzeugt; Recht `invoicing.import`.

## Abhängigkeiten

V-04 (Belegkern), V-09 (Rechnungen); K-08, K-15. X-06 baut darauf auf.

## Offene Fragen

- **Entscheidung des Inhabers:** Ist der Weg erlaubt? Ohne ihn kommen Altbelege nur als Dokumente (V-13) mit, nicht als Belege.
- Zählen Altbelege in Voranmeldung (S-01) und DATEV-Export (S-02), oder gelten Zeiträume vor dem Stichtag als abgeschlossen?
