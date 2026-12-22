---
id: P-17
title: Österreich, zweiter Schnitt
phase: P
lane: server
repo: MatBiz
size: M
depends: [X-04, V-08, V-10, S-01]
status: vorschlag
---

# P-17 · Österreich, zweiter Schnitt

## Ziel

Eine Firma in Österreich arbeitet von der Rechnung bis zur Voranmeldung: ebInterface für Rechnungen an den Bund, Zahlungen und
Auswertungen in ihrer Währung, die Seite „Steuer“ mit der U 30, Texte auf de-AT.

## Warum

X-04 hat das Profil `TaxProfiles.Austria` mit Quellen, die Fälle, die Kleinunternehmergrenze und den Druck gebaut. Alles, was ein noch nicht
fertiges Paket braucht, blieb liegen (X-04, Abschnitt „Österreich“, offener Punkt).

## Grober Umfang

- ebInterface (aktuelle Version am Original von e-rechnung.gv.at erheben) als weiteres `EInvoiceFormat` von V-08; Pflichtangaben für
  Rechnungen an den Bund (Auftragsreferenz, Lieferantennummer).
- Kennzahlen der U 30 ohne Lücke: KZ 000 neben den Satzfeldern, Kleinunternehmer, Bauleistungen (KZ 048/082), Schrott und UStBBKV
  (KZ 032/089), Erwerbe nach Satz (KZ 072/073/088); `TaxReportRule` kann bisher nur ein Basisfeld je Regel (S-01 entscheidet das Modell).
- Zahlungen (V-10) und Auswertungen (W-05) in der Währung der Firma; Seite „Steuer“ (S-01) nach dem Profil; DATEV-Export entfällt.
- Textkatalog de-AT, wo die Oberfläche vom deutschen Wort abweicht („UID-Nummer“, „Jänner“ nur wenn gewünscht).
- Sätze vor 2022: den befristeten Satz von 5 % der Jahre 2020 und 2021 am Original lesen; bis dahin beginnt das Profil am 1.1.2022.
- Die UID des Kunden über 10.000 EUR und die eigene UID sind Hinweise, keine Sperren; eine Steuerberatung entscheidet, ob sie sperren.
- Steuerprofil als Feld der Editionen (B-01 bis B-04); RKSV mit X-05.
- Prüfung aller `ToCheck` des Profils durch eine Steuerberatung in Österreich (wie S-04).

## Nicht im Umfang

Lohn, UGB-Buchhaltung, Übermittlung an FinanzOnline.
