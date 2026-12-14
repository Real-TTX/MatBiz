---
id: X-03
title: Voranmeldung über ELSTER senden
phase: X
lane: server
repo: MatBiz
size: M
depends: [S-01]
status: offen
---

# X-03 · Voranmeldung über ELSTER senden

## Ziel

Die Umsatzsteuer-Voranmeldung und die Zusammenfassende Meldung gehen aus MatBiz direkt an das Finanzamt, statt aus der Seite „Steuer“
abgetippt oder dem Steuerberater übergeben zu werden. Die Zahlen rechnet weiter S-01; dieses Paket sendet nur, was dort festgestellt
ist, und legt die Antwort ab. Dies ist ein Ausblick; vor dem Start steht eine Machbarkeitsprüfung.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitt 5.3; Mockup `docs/rebuild/mockups/06-steuer.html`; `research/09`, Abschnitt 2 „Interfaces“:
  ELSTER über ERiC, eine native C-Bibliothek (dort „[K]“, nicht nachgeprüft), und die offene Frage „senden oder nur exportieren“.
- Paket S-01: `VatReturnService` (`ComputeAsync`, `CheckAsync`, `FinalizeAsync`, `MarkSubmittedAsync`), Tabelle `Return` mit den
  Zuständen `Final` und `Submitted`, `VatReturnForm` (Kennzahlen als Daten), `TaxReportService.RecapitulativeAsync`.

## Umfang

Warum später: Senden ist die letzte Meile. Erst müssen die Zahlen in mehreren echten Zeiträumen gegen den Steuerberater gestimmt
haben; ein falsch gesendeter Wert ist eine abgegebene Steuererklärung.

1. Machbarkeit (eigenes Paket, nur Dokument): Bedingungen für ERiC, Testbetrieb, Plattformen (Linux x64/arm64, Windows, macOS), Pflege.
2. Naht `ITaxSubmitter` in `MatBiz.Contracts/Tax` (`SubmitAsync(TaxSubmission)` → `TaxSubmissionResult` mit Transferticket,
   Protokoll als PDF, Fehlern je Kennzahl); leere Umsetzung im Kern, dann ist „Senden“ ausgeblendet.
3. Adapter mit ERiC: Abbildung `VatReturnDto` → Datensatz der Voranmeldung für das Jahr des Vordrucks, Plausibilitätsprüfung durch
   ERiC vor dem Senden, Senden, Ablage von Protokoll und Ticket als Anhang am `Return` (K-15), danach `MarkSubmittedAsync`.
4. Zertifikat: Die Datei bleibt bei der Person. Sie wird für einen Sendevorgang hochgeladen oder liegt verschlüsselt in den
   Einstellungen der Firma (K-09); die PIN wird nie gespeichert und steht in keinem Protokoll.
5. Seite: Knopf „An das Finanzamt senden“ am festgestellten Zeitraum, erst „Prüfen“ (ohne Senden), dann Bestätigung mit Zahllast,
   Zeitraum und Steuernummer; Berichtigungen als neue Folge (`Sequence`). Danach dasselbe für die Zusammenfassende Meldung.

## Nicht im Umfang

Die Zahlen selbst (S-01); DATEV (S-02); Festschreiben (S-03); Meldung der Kasse (X-05); Jahreserklärung, E-Bilanz, Lohnsteuer; OSS.

## Fertig, wenn

- [ ] Das Dokument zur Machbarkeit liegt vor, und der Inhaber hat entschieden, ob und wo gesendet wird.
- [ ] `TaxSubmitterTests`: Abbildung jeder Kennzahl des Vordrucks, geprüft gegen feste Beispieldateien; ohne Adapter kein Knopf.
- [ ] Ein Sendevorgang im Testbetrieb (prüfen: Schritt 1) liefert ein Protokoll am Zeitraum; ein Fehler ändert den Zustand nicht.
- [ ] Zweimal Senden desselben Zeitraums ist nur als Berichtigung möglich; PIN und Zertifikat stehen in keinem Log und keinem Audit.
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung; das Image baut für amd64 und arm64.

## Hinweise

- Entscheidung des Inhabers: senden vom Server oder vom Desktop-Client. Der Plan nimmt den Server an; der Client ist die
  Ausweichlösung, wenn ERiC im Container nicht läuft oder das Zertifikat den Rechner nicht verlassen soll.
- Der Recherchebericht belegt zu ELSTER nichts aus einer Quelle; Bedingungen, Datensatz und Fristen erhebt Schritt 1 am Original.
- Offene Fragen: Darf ERiC mit dem Image verteilt werden, oder lädt der Betreiber es nach `/data`? Wer hält die jährlichen Fassungen
  des Vordrucks aktuell (`FormYear` in S-01)? Reicht zuerst eine Datei zum Hochladen im Portal? Läuft ERiC in einem Hilfsprozess?
