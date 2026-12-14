---
id: P-08
title: Einsatzplan und Bescheinigung § 48b
phase: P
lane: server
repo: MatBiz
size: M
depends: [E-07, E-13]
status: vorschlag
---

# P-08 · Einsatzplan und Bescheinigung § 48b

## Ziel

Zwei Dinge aus dem Mockup der Branche Handwerk: der Einsatzplan der Woche (wer ist an welchem Tag auf welcher Baustelle, mit Urlaub und
Berufsschule) und die Überwachung der Freistellungsbescheinigungen nach § 48b EStG von Subunternehmern, mit Hinweis vor dem Ablauf.

## Warum

`docs/rebuild/mockups/11-branche-handwerk.html` zeigt die Karte „Diese Woche … Einsatzplan" mit vier Monteuren und die Aufgabe
„Bescheinigung § 48b läuft ab · Subunternehmer Trockenbau Wulf · 31.12. · Anfordern". E-07 nennt beide als je ein Vorschlagspaket.
Was eine fehlende Bescheinigung bedeutet, ist nicht geprüft: Bericht 09 führt § 48b nur als Einschätzung ohne Quelle.

## Grober Umfang

- Einsatzplan: Tabelle `site.Assignment` (`StaffId` aus E-13, `SiteId`, `Date`, `Part` ganzer oder halber Tag, `Note`); Abwesenheiten
  aus E-13 werden gezeigt, nicht doppelt erfasst. Seite „Einsatzplan" (Personen als Zeilen, Tage als Spalten; bei 390 px ein Tag je
  Abschnitt) und die Kachel „Diese Woche" (K-18). Rechte `site.plan.read`, `site.plan.manage`.
- § 48b am Lieferanten (V-01): Bescheinigung als Anhang (K-15) mit gültig bis, Steuernummer, Finanzamt; Liste aller Bescheinigungen;
  Punkt in „Zu erledigen" (K-17) 30 Tage vor dem Ablauf; Hinweis an einer Eingangsrechnung (W-04) ohne gültige Bescheinigung.

## Abhängigkeiten

E-07 (Baustellen), E-13 (Personal, Abwesenheiten); berührt V-01, W-04, K-17, K-18 und die Demodaten von B-03.

## Offene Fragen

- Gehört der Einsatzplan zu `site` oder zu `staff` (E-13), damit ihn auch der Kundendienst (E-09) nutzt?
- Soll MatBiz bei fehlender Bescheinigung einen Abzug berechnen oder nur warnen? (Rechtsfrage, vor dem Bau mit der Beratung.)
