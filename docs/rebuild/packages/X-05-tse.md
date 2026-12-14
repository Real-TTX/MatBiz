---
id: X-05
title: TSE und DSFinV-K für die Kasse
phase: X
lane: server
repo: MatBiz
size: L
depends: [E-10]
status: offen
---

# X-05 · TSE und DSFinV-K für die Kasse

## Ziel

Die Kasse aus E-10 darf in Deutschland im echten Betrieb laufen: Jeder Bon wird von einer technischen Sicherheitseinrichtung (TSE)
signiert, die Kassendaten lassen sich im Format DSFinV-K für eine Prüfung ausgeben, und die Kasse ist beim Finanzamt gemeldet. Bis
dahin läuft `pos` im Länderprofil DE nur im Übungsbetrieb. Dies ist ein Ausblick; vor dem Start steht die Wahl des Anbieters.

## Vorher lesen

- `research/09-erp-markt-und-recht.md`, Abschnitt 2 „Interfaces“: KassenSichV mit TSE, DSFinV-K und Belegausgabe (dort „[K]“, nicht
  nachgeprüft); Meldung der Kasse über ELSTER nach § 146a Abs. 4 AO seit 2025, binnen eines Monats, Bußgeld bis 25.000 EUR (geprüft).
- Paket E-10: `IReceiptSigner.SignAsync(ReceiptToSign)` → `ReceiptSignature?`, `Sale.SignatureData`, Belegart `pos.receipt`,
  Schichten und Tagesabschluss, Feature `pos.signed`. Paket S-03 (Prüfer-Export), K-09 (Geheimnisse), K-15 (Dateien).

## Umfang

Warum später: Die TSE ist ein zugekauftes, zertifiziertes Teil mit laufenden Kosten, und eine gemeldete Kasse bindet den Betrieb an
Pflichten. Das lohnt erst, wenn eine Branche (Handel am Tresen, Gastronomie) die Kasse wirklich einsetzen will.

1. Anbieter wählen (eigenes Paket, nur Dokument): Cloud-TSE oder Hardware am Kassenplatz, Kosten, Verhalten ohne Netz, Testzugang.
2. Adapter: Umsetzung von `IReceiptSigner` für den gewählten Anbieter (Transaktion beginnen und beenden, Signatur, Zähler,
   Seriennummer, Zeiten), Zugangsdaten verschlüsselt je Kasse, Selbsttest und Zustand der TSE auf der Seite der Kasse.
3. Bon: die Angaben der Signatur auf dem Bon (V-07, Belegart `pos.receipt`). Prüfen: welche Vorgänge signiert werden (Storno,
   Training, Abbruch), welche Angaben Pflicht sind und was bei einem Ausfall der TSE gilt; der Ausfall steht im Protokoll.
4. DSFinV-K: Export für einen Zeitraum aus Verkäufen, Zahlarten, Schichten und Tagesabschlüssen (prüfen: Aufbau der Dateien), dazu
   der Export der TSE-Daten. Eigenes Recht `pos.export`, Verweis aus dem Prüfer-Export (S-03).
5. Meldung der Kasse: Stammdaten je Kasse und TSE (Seriennummer, Art, Datum der Anschaffung und Außerbetriebnahme), eine Liste zum
   Abtippen oder eine Datei für das Portal; „Zu erledigen“ bei neuer oder stillgelegter Kasse. Direktes Senden hängt an X-03.
6. Feature `pos.signed` ist an, wenn eine TSE eingerichtet ist; erst dann verlässt die Kasse im Profil DE den Übungsbetrieb.

## Nicht im Umfang

Die Kasse selbst (E-10); Registrierkasse in Österreich (RKSV, mit X-04); Kartenzahlung über ein Terminal; Kassenhardware und Schublade.

## Fertig, wenn

- [ ] Die Empfehlung zum Anbieter liegt vor, und der Inhaber hat entschieden; die Zerlegung in Pakete steht.
- [ ] `ReceiptSignerTests` gegen den Testzugang des Anbieters: Verkauf, Storno und Abbruch tragen eine Signatur; zwei Kassen zugleich.
- [ ] `TseOutageTests`: Ausfall und Wiederkehr sind protokolliert, kein Verkauf geht verloren, kein Bon behauptet eine Signatur.
- [ ] Der DSFinV-K-Export einer Woche Demodaten besteht die Prüfung mit einem Prüfwerkzeug (prüfen: welches es gibt).
- [ ] Ohne eingerichtete TSE bleibt `pos` im Profil DE im Übungsbetrieb und sagt das auf jedem Bon.

## Hinweise

- Entscheidung des Inhabers: ob eine Kasse mit TSE überhaupt gewollt ist und mit welchem Anbieter. Der Plan nimmt an: später, nur
  wenn Handel oder Gastronomie sie brauchen, und dann eine Cloud-TSE, weil der Server im Container keinen USB-Anschluss hat.
- Rechtliches: Außer der Meldepflicht belegt der Bericht nichts aus einer Quelle; alles Weitere wird vor dem Bau am Original erhoben.
- Offene Fragen: Signiert der Server oder das Gerät am Tresen? Braucht die Kasse ohne Netz eine TSE im Desktop-Client? Kosten je Kasse?
