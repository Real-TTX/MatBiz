---
id: R-07
title: Belegkern: Preise des Kleinunternehmers, Satz, Zähler und Hinweistext
phase: R
lane: server
repo: MatBiz
size: M
depends: [S-01, E-01]
status: in-arbeit
---

# R-07 · Belegkern: Preise des Kleinunternehmers, Satz, Zähler und Hinweistext

## Ziel

Vier Fehler am Beleg sind behoben, die die Prüfung von S-01 und E-01 gefunden hat: Der Kunde eines Kleinunternehmers zahlt den Preis des Artikels,
ein Leistungszeitraum über einen Satzwechsel bekommt den richtigen Satz, und ein ausgestellter Beleg behält seinen Zähler und seinen Hinweistext.

## Vorher lesen

- `docs/rebuild/packages/S-01-*.md`, Abschnitt „Für die nächsten Pakete" (Eigenes kleines Paket) und die Punkte für die Steuerberatung.
- `docs/rebuild/packages/V-04-belegkern.md`, Abschnitt „Umsetzung"; `docs/rebuild/packages/V-02-*.md` (Artikelpreise).
- `src/Modules/MatBiz.Items/Business/ItemReader.cs` (`LineAsync`), `ItemService.cs` (`Net`), `src/MatBiz.Domain/Items/ItemMath.cs`.
- `src/MatBiz.Kernel/Documents/DocumentService.Compute.cs`, `DocumentService.Issue.cs`, `src/MatBiz.Web/Documents/DocumentLinePage.cs`, `InvoiceMapping.cs`.
- `NumberGaps` und die Prüfung der Nummern im Modul Steuer.

## Umfang

1. **Preise des Kleinunternehmers.** Ein Artikel zu 449,00 brutto steht auf einem Nettobeleg eines Kleinunternehmers mit 377,31, der Kunde zahlt zu
   wenig. Ein Kleinunternehmer weist keine Steuer aus: Brutto und Netto sind bei ihm derselbe Betrag, in beide Richtungen, auch bei Staffeln, in der
   Marge des Artikels und überall, wo sonst ein Preis umgerechnet wird.
2. **Satz bei einem Leistungszeitraum.** Der Satz richtet sich nach `SupplyDateTo ?? SupplyDate ?? DocumentDate`, überall gleich (Beleg, Auswahl an der
   Position, Einlesen von Eingangsrechnungen, Preisumrechnung). Wechselt der Satz innerhalb des Zeitraums, sagt es der Entwurf in einem Satz.
3. **Zähler der Nummer.** Beim Ausstellen werden Nummernkreis, Zähler und Zählzeitraum am Beleg gespeichert. Die Suche nach Lücken gruppiert danach und
   nicht mehr nach dem Muster von heute. Belege von vorher haben die Angaben nicht: Für sie bleibt die heutige Regel.
4. **Hinweistext.** Beim Ausstellen werden Schlüssel, Sprache und Wortlaut der Steuerhinweise gespeichert. Der Beleg zeigt sie, auch wenn das Modul
   Steuer aus ist oder jemand den Text später ändert; ein Gegenbeleg übernimmt sie.

## Nicht im Umfang

- Ein Datum am Schalter „Kleinunternehmer" der Firma (S-04).
- Teilleistungen mit verschiedenen Sätzen auf einer Position.

## Fertig, wenn

- [ ] 449,00 brutto bleiben beim Kleinunternehmer 449,00, auf Netto- und Bruttobelegen; eine Firma mit Steuer rechnet wie bisher um.
- [ ] Leistung 16.12.2026 bis 15.01.2027 mit einem Satz von 20 % ab 01.01.2027: 1.000,00 ergeben 200,00 Steuer, Seite und Beleg nennen denselben Satz.
- [ ] Die beiden Beispiele aus S-01 (Wechsel von Monat auf Jahr, Muster A, B, A) melden keine falsche Lücke; eine echte Lücke wird gemeldet.
- [ ] Modul Steuer aus: Rechnung und Gutschrift zeigen den eigenen Text; die Prüfsummen alter Belege bleiben gültig (`VerifyAsync`).
- [ ] Jeder neue Test fällt durch, wenn man die Regel herausnimmt.
