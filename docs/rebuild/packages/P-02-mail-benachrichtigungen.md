---
id: P-02
title: Mail-Benachrichtigungen und Meldung gescheiterter Sicherungen
phase: P
lane: server
repo: MatBiz
size: S
depends: [K-17, K-19, K-20]
status: vorschlag
---

# P-02 · Mail-Benachrichtigungen und Meldung gescheiterter Sicherungen

## Ziel

Benachrichtigungen aus K-17 gehen auf Wunsch auch per Mail, je Person und Art einstellbar (sofort, täglich gesammelt, nie). Eine
gescheiterte Sicherung meldet sich bei jedem Verwalter der Installation per Mail und in der Glocke.

## Warum

K-20 schreibt ausdrücklich „Benachrichtigungen per Mail hat im Plan noch kein Paket". K-19 hält einen gescheiterten Lauf nur in
`BackupRun` und im Audit fest; ein kleiner Betrieb merkt eine Woche ohne Sicherung erst, wenn er sie braucht.

## Grober Umfang

- Vorlieben je Person über `IPersonPreferences` (K-03): je Art „sofort", „täglich um 7 Uhr", „nie"; Seite im eigenen Konto. Standard:
  nur Wichtiges sofort (gescheiterte Sicherung, gescheiterte Mail an Kunden).
- Ein Handler auf die Benachrichtigungen aus K-17 reiht Mails über `IMail.QueueAsync` ein (Vorlage `kernel.notification`, `DedupKey`
  = Id der Benachrichtigung); die Sammelmail über P-01 oder einen eigenen Lauf.
- K-19 veröffentlicht `kernel.backup.failed` (Ziel, Plan, Fehler in Worten); daraus Benachrichtigung und Mail an alle Verwalter. Zwei
  gescheiterte Läufe hintereinander ergeben eine Mail. Ohne Mailweg bleibt die Glocke, und die Seite sagt das.

## Abhängigkeiten

K-17 (Benachrichtigungen), K-19 (Läufe), K-20 (Mail, Vorlagen). Mit P-01 entfällt der eigene Lauf der Sammelmail.

## Offene Fragen

- Wohin geht die Meldung, wenn die Mail selbst scheitert (Vorschlag: Glocke, Startseite)? Auch an Verwalter ohne Mitgliedschaft?
- Soll eine Meldung über MatCloud gehen, wenn kein eigener Weg da ist (C-05)?
