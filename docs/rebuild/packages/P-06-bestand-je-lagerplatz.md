---
id: P-06
title: Bestand je Lagerplatz
phase: P
lane: server
repo: MatBiz
size: M
depends: [W-01, E-15]
status: vorschlag
---

# P-06 · Bestand je Lagerplatz

## Ziel

Der Bestand wird nicht nur je Lagerort, sondern je Lagerplatz (Regal, Fach) geführt: Wareneingang bucht auf einen Platz, die Entnahme
nennt den Platz, die Inventur zählt je Platz, und ein Artikel darf auf mehreren Plätzen liegen.

## Warum

W-01 führt `StockLevel` je (`ItemId`, `LocationId`), E-15 gibt einem Artikel je Lagerort einen festen Platz als Angabe. Für den
Großhandel (B-04) und größere Läger reicht das nicht: Ware liegt auf Nachschub- und Greifplätzen, die Inventur geht Regal für Regal.

## Grober Umfang

- Tabelle `stock.Bin` (`LocationId`, `Code`, `Name`, `IsActive`) und `BinId?` an `StockLevel`, `StockMovement`, `StockReservation`,
  `StocktakeLine`; der Bestand je Ort bleibt die Summe der Plätze.
- `IStockBooking.BookAsync` (G13) nimmt einen optionalen Platz je Zeile; Umlagern zwischen Plätzen als eigene Buchung.
- Wareneingang (W-03) schlägt den festen Platz aus E-15 vor; Lieferschein (W-02) und Kommissionierliste nennen den Platz.
- Einstellung `stock.useBins` je Lagerort, aus, bis jemand sie einschaltet; Plätze aus CSV (K-21).

## Abhängigkeiten

W-01 (Bestand, Buchungen), E-15 (fester Platz je Artikel). Berührt W-02, W-03 und den Client (D-07).

## Offene Fragen

- Wird der feste Platz aus E-15 in diese Tabelle überführt, oder bleibt er eine Angabe am Artikel?
- Chargen und Seriennummern (E-02) je Platz: gleich mit, oder später?
- Wer bestimmt beim Kommissionieren den Platz: der Mensch oder eine Regel (ältester Bestand zuerst)?
