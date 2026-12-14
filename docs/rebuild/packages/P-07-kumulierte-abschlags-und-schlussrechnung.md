---
id: P-07
title: Kumulierte Abschlags- und Schlussrechnung
phase: P
lane: server
repo: MatBiz
size: L
depends: [E-07, V-08]
status: vorschlag
---

# P-07 · Kumulierte Abschlags- und Schlussrechnung

## Ziel

Abschlags- und Schlussrechnungen gibt es auch kumuliert: oben die gesamte erbrachte Leistung, darunter ein Abzugsblock mit allen
bisherigen Abschlagsrechnungen samt Steuer, unten der zahlbare Betrag; PDF und E-Rechnung zeigen dieselbe Rechnung.

## Warum

E-07 baut nur die Form „Zuwachs" (jede Rechnung trägt die neue Leistung, die Aufstellung ist Text) und nennt die kumulierte Form als
Vorschlag, weil sie einen Abzugsblock in V-04, V-07 und V-08 braucht. Viele Auftraggeber am Bau verlangen sie; in der E-Rechnung
müssen abgezogene Vorauszahlungen eigene Angaben tragen statt Text.

## Grober Umfang

- Belegkern (V-04): `Deductions` am Beleg (abgezogene Rechnung, Netto und Steuer je Satz); Regeln in `MatBiz.Domain`
  (`ProgressInvoiceMath`): Leistung minus Abzüge, Steuer je Satz nur auf den Zuwachs, kein doppelter Abzug.
- PDF (V-07): Abzugsblock zwischen Positionen und Summen. E-Rechnung (V-08): Vorauszahlungen und Verweise auf vorherige Rechnungen
  (prüfen: Felder in ZUGFeRD-csharp und XRechnung; Bericht 09 belegt sie nicht).
- E-07: Einstellung `site.billingForm` (`Increment`, `Cumulative`) je Baustelle. Offene Posten (V-10) und DATEV (S-02) sehen nur den Zuwachs.

## Abhängigkeiten

E-07 (Baustellen, Abschläge), V-08 (E-Rechnung); ändert V-04 und V-07. Steuerfolgen prüft die Beratung (wie S-04).

## Offene Fragen

- **Entscheidung des Inhabers:** Ist die kumulierte Form für die erste Fassung des Handwerks nötig, oder genügt „Zuwachs"?
- Wie zeigen PDF und E-Rechnung einen Einbehalt? Wann entsteht die Steuer einer Abschlagsrechnung (Bericht 09: nicht geprüft)?
