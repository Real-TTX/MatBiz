---
id: P-20
title: Beispieldaten in den ersten Tagen des Jahres
phase: P
lane: server
repo: MatBiz
size: S
depends: [V-12]
status: fertig
---

# P-20 · Beispieldaten in den ersten Tagen des Jahres

## Ziel

Die Firma „Klangwerk HiFi GmbH" sieht am 2. Januar genauso voll aus wie im Juni, auch bei Angeboten, Aufträgen, Einkauf und Gebrauchtware.

## Warum

Diese Seeder schieben jedes Datum, das ins alte Jahr fiele, auf den 1. Januar (`Ago(int days)` in `SalesDemo`, `PurchasingDemo`, `SupplierInvoiceDemo` und
`UsedDemo`). Anfang Januar tragen deshalb viele Belege denselben Tag, und was seit Wochen fällig sein soll, ist es nicht. Bei Rechnungen und Mahnungen hat V-12
das behoben (`InvoicingDemo`, `PaymentsDemo`), dort prüft es `DemoDataTests.In_the_first_days_of_a_year_the_demo_is_as_full_as_in_june`.

## Grober Umfang

- `Ago` ohne die Grenze am 1. Januar; ausgestellt wird weiter in der Reihenfolge der Daten, damit Nummern und Datum zueinander passen.
- Die festen Nummern der Mockups (`AN-<Jahr>-…`, `AU-<Jahr>-…`) bleiben beim letzten Beleg des laufenden Jahres, wie bei `RE-<Jahr>-0431`.
- Der Test für den Januar prüft auch diese vier Seeder; die Abläufe in `tests/e2e/flows`, die Beispieldaten lesen, laufen einmal mit einem Januartag.

## Umsetzung

- **`DemoContext`** hat jetzt `Ago`, `AgoThisYear` und `FirstNumber`; alle Seeder mit festen Nummern rechnen damit, auch `InvoicingDemo`. Die Grenze am 1. Januar gilt nur
  noch für den letzten Beleg einer Art, dessen Nummer im Mockup steht.
- **Reihenfolge:** Aufträge und Eingangsrechnungen entstehen jetzt nach ihrem Datum. Deshalb hat der teilweise gelieferte Auftrag `AU-<Jahr>-0112`, und `ER-<Jahr>-0043` ist die
  Rechnung, die bald fällig ist. `AN-…-0193`, `AU-…-0113`, `LS-…-0204`, `B-…-0073` und `RE-…-0431` bleiben.
- **`PaymentsDemo`:** Die letzte Zahlung liegt immer im laufenden Jahr, sonst hätte der Jahresbericht am 1. Januar keinen Zahlungseingang.
- **Wareneingänge** tragen immer das Datum von heute (der Tag der Ware ist der Liefertag), sie zählen deshalb immer im laufenden Jahr.
- **Andere Seeder** (Buchhaltung, Steuer, DATEV, Kasse, Vermietung, Service, Projekte, Personal, Branchen) haben die Grenze nicht und blieben, wie sie sind.
- **Test:** `DemoDataTests.Around_the_turn_of_the_year_the_demo_is_as_full_as_in_june` für den 31. Dezember und den 1., 2. und 15. Januar: Daten und Nummern je Jahr, eine späte
  Eingangsrechnung, keine leere Zahl im Jahresbericht, der Vormonat ohne Lücke für DATEV.
- **`84-gobd.mjs`:** Seit V-12 beginnen die Belege im Januar des Vorjahrs, der Teil über Lücken in den Nummern lief deshalb nicht mehr. Der Durchlauf schreibt jetzt zuerst das
  Vorjahr fest. Im Januar und Februar lässt er diesen Teil aus, weil andere Durchläufe dann noch ins alte Jahr schreiben.

### Grenzen

- Die App hat keinen Schalter für den Tag, die Durchläufe im Browser liefen deshalb nicht mit einem Januartag.
