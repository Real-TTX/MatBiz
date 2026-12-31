---
id: P-20
title: Beispieldaten in den ersten Tagen des Jahres
phase: P
lane: server
repo: MatBiz
size: S
depends: [V-12]
status: vorschlag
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
