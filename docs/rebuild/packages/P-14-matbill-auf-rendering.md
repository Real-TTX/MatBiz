---
id: P-14
title: MatBill und MatBillDesktop zeichnen mit MatBiz.Rendering
phase: P
lane: server
repo: MatBill
size: M
depends: [V-07, V-08]
status: vorschlag
---

# P-14 · MatBill und MatBillDesktop zeichnen mit MatBiz.Rendering

## Ziel

MatBill (Web) und MatBillDesktop zeichnen ihre Rechnungen und Angebote mit dem Paket `MatBiz.Rendering` statt mit ihren eigenen Kopien von
`InvoicePdf`; es gibt nur noch einen Zeichner für die Familie (README, Entscheidung 2).

## Warum

V-07 hat `InvoicePdf`, `InvoiceDocument`, `DocumentFooter`, `SvgForPdf`, `DocumentDesigns`, `DocumentLayouts`, `DocumentLogoSizes` und `DocFmt`
aus MatBill nach `MatBiz.Rendering` übernommen und erweitert (Rabatte, Brutto, Steuerfälle, Skonto, Textpositionen, Lieferschein,
Unterschriftsfelder, Englisch). MatBill und MatBillDesktop haben noch je eine Kopie; jede Verbesserung müsste dreimal gebaut werden. V-07 hat
dort nichts geändert („Nicht im Umfang").

## Grober Umfang

- MatBill: `InvoiceDocument` → `PrintDocument` (Fakten, Empfängerzeilen, Positionen, Summen aus `MatBill.Domain`), `CompanyConfig` →
  `PrintStationery` (Fußspalten über `DocumentFooter.Fill`, Logo), `InvoicePdf.Render`/`RenderImages` → `DocumentPdf`; `Texts.Expand` →
  `PrintTexts.Expand`; die Tests `DocumentTests` und `WindowTests` fallen dort weg (sie laufen in `tests/MatBiz.Rendering.Tests`).
- MatBillDesktop: dasselbe; das Paket in fester Version wie QuestPDF.
- Die HTML-Papiere (`_DocumentEditor`, `_DocumentView`) bleiben, müssen aber die Wörter von `PrintLabels` und die Maße von `LetterFrame` treffen.
- E-Rechnung: erst wenn V-08 sein XML in dasselbe Paket gelegt hat.

## Abhängigkeiten

V-07 (das Paket), V-08 (E-Rechnung im Paket). Das Paket muss auf GitHub Packages veröffentlicht sein (`domain.yml`, `MatBiz.Rendering`).

## Offene Fragen

- **Entscheidung des Inhabers:** Wann stellt MatBill um (es ist live mit echten Daten)? Gleiche QuestPDF-Version in allen drei Produkten?
- Lizenz von QuestPDF für Produkte, die bei Kunden laufen (Community-Lizenz, Grenze eine Million US-Dollar Jahresumsatz).
