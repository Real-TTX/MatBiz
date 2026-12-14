---
id: P-03
title: Import aktualisiert vorhandene Datensätze
phase: P
lane: server
repo: MatBiz
size: M
depends: [K-21, V-02]
status: vorschlag
---

# P-03 · Import aktualisiert vorhandene Datensätze

## Ziel

Der CSV-Import aus K-21 kann vorhandene Datensätze über einen Schlüssel ändern statt nur neue anzulegen: Artikel über Artikelnummer
oder GTIN, Kontakte über die Kontaktnummer, Preislisten über Liste und Artikel. Der Probelauf zeigt je Zeile „neu", „ändert" oder
„unverändert" und welche Felder sich ändern.

## Warum

K-21 legt nur an („wie in Generation 2") und schließt das Aktualisieren aus. Ein Händler pflegt Preise seiner Lieferanten aber
monatlich per Tabelle; ohne Aktualisieren müsste er Artikel neu anlegen und verlöre Bezüge, Bilder und Bestand. E-15 baut „legt Zeilen
an und ändert vorhandene" für Preislisten allein; V-02 bräuchte dasselbe für Artikel.

## Grober Umfang

- `IImportTarget` bekommt optional `Keys` (Felder, die einen Datensatz finden) und `UpdateAsync(id, row, revision, ct)`; der erste
  Schritt des Imports wählt „nur anlegen", „anlegen und ändern" oder „nur ändern".
- Leere Zellen ändern nichts; Felder, die das Ziel nicht ändern lässt (Nummer), werden abgelehnt. Je Zeile eine Transaktion mit
  `revision`; das Audit zeigt alte Werte (K-14).
- Ziele: Artikel (V-02), Kontakte (V-01, mit P-04); E-15 stellt seine Preislisten auf die Naht um.

## Abhängigkeiten

K-21 (Import), V-02 (Artikel als erstes Ziel); danach V-01 und E-15.

## Offene Fragen

- Welches Zeichen löscht einen Wert (`""`, `-`, eigene Spalte)? Soll ein Lauf rückgängig zu machen sein, oder genügt das Audit?
