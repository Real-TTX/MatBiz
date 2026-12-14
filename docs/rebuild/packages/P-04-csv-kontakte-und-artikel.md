---
id: P-04
title: CSV für Kontakte und Artikel
phase: P
lane: server
repo: MatBiz
size: S
depends: [K-21, V-01, V-02]
status: vorschlag
---

# P-04 · CSV für Kontakte und Artikel

## Ziel

Kontakte und Artikel lassen sich wie in Generation 2 als CSV importieren und exportieren: je Modul ein Importziel und eine
Exportquelle für den Baukasten aus K-21, mit denselben Prüfungen wie das Formular.

## Warum

K-21 baut nur den Rahmen. V-01 und V-02 nennen den Import beide als „kein Paket". Ohne ihn gibt es keinen Weg, einen Kundenstamm oder
eine Artikelliste aus einem fremden Programm zu übernehmen; X-06 deckt nur MatBill und Generation 2 ab.

## Grober Umfang

- Port von Branch `gen2`: `src/Modules/MatBiz.Modules.Crm/Services/Transfer.cs` (`CustomerImport : IImportTarget`, Typ
  `crm.customers`, Nummer vom Server) und `src/Modules/MatBiz.Modules.Products/Services/Transfer.cs` (`ProductImport` mit GTIN, Satz,
  Einheit, Kategorie über den Namen, Einkaufspreis nur mit Recht; `ProductExport` mit Einkaufspreis und Marge nur mit Recht), samt
  `tests/MatBiz.Tests/Integration/TransferTests.cs` (drei Tests).
- Neue Typen `contacts.contacts` und `items.items`; Rolle des Kontakts als Spalte; eigene Felder (K-10) als Spalten; die Lieferanten aus
  `MatBiz.Modules.Suppliers/Services/Transfer.cs` gehen in `contacts` auf. Nur über `ContactService` und `ItemService`.

## Abhängigkeiten

K-21 (Rahmen), V-01 (Kontakte), V-02 (Artikel). Aktualisieren statt Anlegen: P-03.

## Offene Fragen

- Übernimmt der Import eine Nummer aus der Datei (alte Kundennummer), oder vergibt immer der Server wie in Generation 2?
- Bilder und Staffelpreise im Import: Spalten, eigene Zeilen, oder gar nicht?
