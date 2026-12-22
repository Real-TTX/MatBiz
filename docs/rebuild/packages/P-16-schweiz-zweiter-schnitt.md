---
id: P-16
title: Schweiz, zweiter Schnitt
phase: P
lane: server
repo: MatBiz
size: M
depends: [X-04, V-10, S-01]
status: vorschlag
---

# P-16 · Schweiz, zweiter Schnitt

## Ziel

Eine Firma in der Schweiz arbeitet von der Rechnung bis zur MWST-Abrechnung: Zahlungen mit QR-Referenz, die Ziffern der Abrechnung, ein
Zahlteil, den eine Bank ohne Rückfrage annimmt, Texte auf de-CH.

## Warum

X-04 hat `TaxProfiles.Switzerland` (CHF, Rundung 0,05), die Fälle und die QR-Rechnung gebaut. Die Ziffern der Abrechnung ließen sich an keiner
amtlichen Quelle lesen (die Formulare der ESTV antworteten mit 404), Zahlungen gibt es noch nicht (X-04, Abschnitt „Schweiz“, offener Punkt).

## Grober Umfang

- Ziffern der MWST-Abrechnung (effektive Methode) am Original der ESTV erheben und ins Profil schreiben; Saldosteuersatz als eigene Frage.
- Zahlungen (V-10) gegen `DocumentTotalsDto.Payable`, Zuordnung über die QR-Referenz (camt.054, E-06); BESR-ID bzw. Präfix der
  QR-Referenz in den Bankdaten der Firma.
- Schrift des Zahlteils nach der Richtlinie (Arial, Frutiger, Helvetica oder Liberation Sans; Liberation Sans unter SIL OFL einbetten);
  einmal durch das Validierungsportal von SIX und den Drucktest einer Bank.
- Textkatalog de-CH (kein „ß“, „Mehrwertsteuer“, „MWST-Nummer“), Standard-Land neuer Kontakte aus dem Land der Firma.
- eBill, wenn ein Anwender es braucht.
- Prüfung aller `ToCheck` des Profils durch eine Treuhand in der Schweiz (wie S-04).

## Nicht im Umfang

Lohn, Buchhaltung nach OR, Übermittlung an die ESTV, Liechtenstein, Französisch und Italienisch.
