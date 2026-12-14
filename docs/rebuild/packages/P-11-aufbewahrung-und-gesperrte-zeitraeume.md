---
id: P-11
title: Aufbewahrung und gesperrte Zeiträume in allen Modulen
phase: P
lane: server
repo: MatBiz
size: M
depends: [S-03, V-01, V-10, K-19]
status: vorschlag
---

# P-11 · Aufbewahrung und gesperrte Zeiträume in allen Modulen

## Ziel

Jedes Modul, das löscht oder bucht, fragt auf dieselbe Weise `IRetention` (sperren statt löschen) und `IPeriodLocks` (S-03).

## Warum

S-03 baut die Verträge und die Sperre für Belege, schreibt aber selbst, dass Zahlungen (V-10) und Kontakte (V-01) je einen Vorschlag
brauchen. V-01 und V-10 decken inzwischen je ihren Fall ab, mit eigenen Codes und Texten; Dokumente (V-13), Artikel, Lagerbuchungen
und die Wiederherstellung einer Sicherung (K-19) fragen gar nicht. Belege sind 8 Jahre aufzubewahren (Bericht 09 [V]), Bücher und
Verfahrensdokumentation 10 Jahre (Bericht 09 [K]).

## Grober Umfang

- Im Kern `RetentionGuard.EnsureDeletableAsync(RecordRef)` und `PeriodGuard.EnsureOpenAsync(date)` mit einheitlichen Codes
  (`retained`, `period_locked`) und Texten; ist `tax` aus, gelten die Vorgaben aus S-03 (nichts gesperrt, 8 Jahre).
- Je Stelle ein Test: V-01 und V-02 (Kontakt, Artikel mit Belegen in der Frist: sperren), V-10 (Zahlung, Ausbuchung, Mahngebühr im
  gesperrten Monat), W-01 (Lagerbuchung, Inventur), V-13 und K-15 (Dokument oder Anhang zu einem Beleg in der Frist).
- K-19: Eine Wiederherstellung, die festgeschriebene Zeiträume zurücksetzen würde, sagt das in der Bestätigung und verlangt ein zweites Ja.

## Abhängigkeiten

S-03 (Verträge), V-01, V-10, K-19; berührt V-02, V-13, W-01, K-15.

## Offene Fragen

- DSGVO: Löschung eines gesperrten Kontakts? Vorschlag: sperren, ausblenden, nach der Frist löschen lassen (nie automatisch, S-03).
- Wiederherstellen über eine Sperre hinweg: verbieten oder nur warnen?
