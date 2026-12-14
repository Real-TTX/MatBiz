---
id: P-12
title: Lager-Karte im Beleg-Editor
phase: P
lane: server
repo: MatBiz
size: S
depends: [V-05, W-01]
status: vorschlag
---

# P-12 · Lager-Karte im Beleg-Editor

## Ziel

Rechts im Beleg-Editor steht wie im Mockup die Karte „Lager": je Position mit Lagerartikel verfügbar, benötigt, Ort und ein Hinweis,
wenn es knapp wird, mit offener Bestellung („knapp · 2 benötigt · 2 verfügbar · Nachschub B-2026-0073").

## Warum

`docs/rebuild/mockups/04-beleg.html` zeigt die Karte neben „Status" und „Marge". V-05 sagt selbst: „Karte ‚Lager' mit Verfügbarkeit:
braucht `IStockReader` (W-01); kein Paket nennt sie, Vorschlag anlegen." Ohne sie merkt der Verkauf erst beim Auftrag, dass Ware fehlt.

## Grober Umfang

- Partial `_DocumentStock.cshtml` in der Seitenleiste des Editors (V-05), nur wenn `IStockReader.Available` (Modul `stock` an).
- Daten über `IStockReader.LevelsAsync(itemIds)`: verfügbar = Bestand minus Reservierungen; je Position „verfügbar", „knapp", „nicht
  da"; Ort mit dem meisten Bestand. Offene Bestellungen über einen Lese-Vertrag von W-03 (prüfen: Name, oder `IStockReader` um
  erwartete Zugänge erweitern).
- Der Client fragt `GET /api/apps/v1/stock/levels` (W-01) selbst (D-06); `DocumentDto` bleibt ohne Lagerdaten.
- Der Satz unter „Als Auftrag übernehmen" („… und reserviert im Lager") nur, wenn `stock` an ist.

## Abhängigkeiten

V-05 (Editor, Seitenleiste), W-01 (`IStockReader`); W-03 für den Nachschub.

## Offene Fragen

- Zählen Reservierungen des Auftrags, der gerade bearbeitet wird, gegen den eigenen Bedarf?
- Soll die Karte bei knapper Ware eine Alternative vorschlagen (P-05)?
