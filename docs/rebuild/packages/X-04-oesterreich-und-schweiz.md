---
id: X-04
title: Österreich und Schweiz
phase: X
lane: server
repo: MatBiz
size: L
depends: [V-03]
status: in-arbeit
---

# X-04 · Österreich und Schweiz

## Ziel

Eine Firma mit Sitz in Österreich oder der Schweiz arbeitet mit MatBiz: eigene Steuersätze und Steuerfälle, die Pflichtangaben und
Formate des Landes, Schweizer Franken mit Rundung auf fünf Rappen. Das Modell sieht beide Länder seit V-03 vor; hier bekommen sie
ihre Daten und ihre Formate. Dies ist ein Ausblick; vor dem Start wird je Land ein Paket geschnitten.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitt 5.3; `research/09-erp-markt-und-recht.md`, Abschnitt 2 „Austria and Switzerland“.
- Paket V-03: `TaxProfile(Country, Currency, CashRounding, Rates, Cases, SmallBusinessLimits)`, `TaxProfiles.Find`, `TaxProfile.With`,
  Satzklassen als Schlüssel. Pakete V-04 (`ITaxProfileSource`, `Currency` am Beleg), K-02 (`Company.Country`), V-07, V-08, S-01, E-10.

## Umfang

Warum später: Deutschland muss vollständig sein (M3 und M6), und jedes Land braucht jemanden vor Ort, der Belege und Meldungen prüft.

1. Österreich, Daten: `TaxProfiles.Austria` mit den Sätzen 20, 13 und 10 % (im Bericht „[K]“) und 4,9 % auf ausgewählte
   Grundnahrungsmittel seit 1.7.2026 (BGBl. I 37/2026, im Bericht geprüft), Kleinunternehmergrenze 55.000 EUR mit 10 % Toleranz
   (geprüft), Steuerfälle mit Hinweistexten und Kennzahlen der österreichischen Voranmeldung (U30; prüfen, nicht im Bericht).
2. Österreich, Formate: ebInterface für Rechnungen an den Bund („[K]“) als weiteres `EInvoiceFormat` in V-08; landesübliche Kennungen
   der Firma (prüfen). Die Registrierkasse (RKSV, „[K]“) gehört zur Kasse und wird mit X-05 zusammen geschnitten.
3. Schweiz, Daten: `TaxProfiles.Switzerland` mit 8,1, 2,6 und 3,8 %, `CHF`, `CashRounding = 0.05`, kein OSS (alles „[K]“); Steuerfälle (prüfen).
4. Schweiz, Formate: QR-Rechnung als Zahlteil im PDF (V-07) mit strukturierter Anschrift, Typ S, seit 21.11.2025 allein zulässig
   (im Bericht geprüft); QR-IBAN und Referenz in den Bankdaten der Firma; eBill später.
5. Querschnitt: Währung der Firma statt fest EUR in Belegkern, Zahlungen, Auswertungen und DATEV-Export (der entfällt außerhalb DE);
   Rundung des Zahlbetrags nach `CashRounding`; Texte de-AT und de-CH (kein „ß“, „Mehrwertsteuer“); Seite „Steuer“ nach Länderprofil.
6. Branchen und Demodaten: je Land eine Beispielfirma; die Editionen aus B-01 bis B-04 tragen das Steuerprofil als Feld.

## Nicht im Umfang

Lohn, Buchhaltung nach UGB oder OR, Meldung an FinanzOnline oder die ESTV, Liechtenstein, Französisch und Italienisch, Fremdwährung je Beleg.

## Fertig, wenn

- [ ] Je Land ein Paket mit eigenem „Fertig, wenn“; jede Zahl des Profils trägt ihre Quelle und das Datum der Prüfung.
- [ ] Tabellentests der Steuer-Engine je Land (Sätze mit Gültigkeit, jeder Steuerfall, Kleinunternehmergrenze) in den Domain-Tests.
- [ ] Ein Beleg in CHF rundet den Zahlbetrag auf 0,05; die QR-Rechnung besteht die Prüfung eines Validators (prüfen: welcher).
- [ ] Eine Firma in Wien und eine in Zürich durchlaufen Kontakt bis Zahlung von Ende zu Ende; die deutsche Firma daneben bleibt gleich.
- [ ] Kein Modul enthält ein `if (country == …)`: Ein Architekturtest sucht danach; alles Landesspezifische steht im Profil.

## Hinweise

- Voraussetzungen außer `depends`: V-04, V-07, V-08, V-10, S-01 und K-02 fertig; für die Kasse E-10 und X-05.
- Der Recherchebericht prüft nur drei Angaben an einer Quelle (4,9 %, 55.000 EUR, QR-Rechnung Typ S). Alle anderen Sätze,
  Kennzahlen, Pflichtangaben und Hinweistexte sind dort Wissen ohne Quelle oder fehlen; sie werden vor dem Bau am Original erhoben.
- Offene Fragen: Gibt es einen ersten echten Anwender je Land? Welche Formate sind Pflicht, welche Kür (eBill, Peppol)?
- Entscheidung des Inhabers: ob AT und CH überhaupt kommen. Der Plan nimmt an: nur vorbereitet im Modell, gebaut nach M6 bei Bedarf.
