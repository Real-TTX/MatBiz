---
id: P-18
title: Schweiz, zweiter Schnitt
phase: P
lane: server
repo: MatBiz
size: M
depends: [X-04, V-10, S-01]
status: vorschlag
---

# P-18 · Schweiz, zweiter Schnitt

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
- Den Zahlteil einmal durch das Validierungsportal von SIX und den Drucktest einer Bank schicken.
- Textkatalog de-CH (kein „ß“, „Mehrwertsteuer“, „MWST-Nummer“).
- Zahlen auf Schweizer Belegen in der Schreibweise des Landes („1’949.75“ mit Punkt, heute „1.949,75“); der Zahlteil hat sie schon.
- Büsingen (DE, 78266) zählt für die MWST als Inland (ESTV „Versandhandel und Plattformbesteuerung“, Fußnote 1). Das Land allein sagt das nicht:
  heute wählt die Firma bei einem Kontakt dort den Fall „steuerbar“ von Hand. Keine Regel nach Postleitzahl, bis ein Anwender es braucht.
- Ab welchem Betrag die Nummer des Kunden auf die Rechnung gehört und ob die Bezugsteuer einen eigenen Hinweis braucht (Art. 26 MWSTG, Text auf
  fedlex ohne JavaScript nicht abrufbar).
- Ein zweites Konto für den Zahlteil: heute nimmt der Zahlteil das Standardkonto; ist es ein QR-IBAN und der Beleg nicht in CHF, gibt es einen
  Hinweis statt eines Zahlteils.
- eBill, wenn ein Anwender es braucht.
- Prüfung aller `ToCheck` des Profils durch eine Treuhand in der Schweiz (wie S-04).

## Nicht im Umfang

Lohn, Buchhaltung nach OR, Übermittlung an die ESTV, Firmen mit Sitz in Liechtenstein (Kunden dort sind seit X-04 Inland), Französisch und
Italienisch.
