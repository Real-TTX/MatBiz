---
id: P-05
title: Artikelbeziehungen und Vorschaubilder
phase: P
lane: server
repo: MatBiz
size: M
depends: [V-02, K-15]
status: vorschlag
---

# P-05 · Artikelbeziehungen und Vorschaubilder

## Ziel

Ein Artikel nennt sein Zubehör, seine Alternativen und Ersatzteile, und der Beleg-Editor schlägt sie beim Erfassen vor. Bilder der
Artikel kommen in Listen, im Editor und im Client als kleine Vorschaubilder statt in voller Größe.

## Warum

V-02 nimmt beides aus („Zubehör, Alternativen und Ersatzteile (`ProductRelation`) … kein Paket"; „Verkleinerte Vorschaubilder: nicht
in diesem Paket"). Generation 2 hatte die Beziehungen schon. Ohne Vorschaubilder lädt eine Liste mit 50 Zeilen bis zu 50 Bilder zu je 5 MB.

## Grober Umfang

- Port von Branch `gen2`: `src/Modules/MatBiz.Modules.Products/Services/Relations.cs` (`RelationService.OfAsync`, `UsedByAsync`,
  `AddAsync`, `RemoveAsync`: nie der Artikel selbst, jedes Paar einmal je Art), `RelationKind` aus `Data/ProductsDbContext.cs`, der Teil
  „Relations" von `tests/MatBiz.Tests/Integration/ProductVariantsTests.cs`.
- Tabelle `items.ItemRelation` (`ItemId`, `RelatedItemId`, `Kind`), Reiter „Zubehör" am Artikel, `IItemReader.RelatedAsync(itemId)` für
  den Hinweis im Beleg-Editor (V-05), API `items/{id}/relations`.
- Vorschaubilder 96 und 320 px als WebP beim Hochladen (`IFiles`, `Purpose = "thumbnail"`; prüfen: Bibliothek und Lizenz), `ItemImage`
  merkt ihre `FileId`; ein einmaliger Lauf rechnet bestehende Bilder nach; `ItemDto` nennt die Adresse für den Client.

## Abhängigkeiten

V-02 (Artikel, Bilder), K-15 (Dateiablage). V-05 nutzt die Vorschläge, D-05 die Vorschaubilder.

## Offene Fragen

- Welche Bibliothek für das Verkleinern ist im Container erlaubt? Gelten Beziehungen auch für Varianten oder nur den Hauptartikel?
