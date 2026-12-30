---
id: S-04
title: Steuertabellen fachlich prüfen
phase: S
lane: server
repo: MatBiz
size: S
depends: [V-03]
status: blockiert
---

# S-04 · Steuertabellen fachlich prüfen

## Ziel

Alle Steuerdaten, die der Plan nur als Annahme kennt (Kennzahlen der Voranmeldung, DATEV-Schlüssel und Konten, Codes der E-Rechnung,
Hinweistexte, Regeln des § 25a), prüft vor M3 eine Steuerberatung. Dieses Paket stellt die Liste zusammen, legt sie vor, trägt die
Antworten in die Daten ein und hält das Ergebnis in einem Protokoll fest. Danach steht in keinem Steuerprofil mehr „prüfen".

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitt 5.3 (Steuerfall bestimmt Satz, Hinweis, Kategorie-Code, Kennzahl, DATEV-Schlüssel).
- `docs/rebuild/research/09-erp-markt-und-recht.md`, Abschnitt 2 (was dort mit [V] belegt und was mit [K] nur Wissen ist).
- Die Pakete, deren Daten geprüft werden, je mit ihren Stellen „prüfen" (Stand 14.12.2026):
  - V-03: Tabelle „Sätze des Profils DE" (Beginn von `restaurant-food` 19 % ab 2024-01-01), Tabelle „Steuerfälle" (Spalten
    „Kennzahl" und „DATEV" aller vierzehn Fälle, Kategorie und Befreiungscode bei `margin`, Wortlaut der Hinweise auf dem Beleg).
  - S-01: Zuordnung der Kennzahlen zum Vordruck des Jahres (81, 86, 87, 35/36, 41, 43, 45, 48, 21, 60, 84/85, 89, 93, 66, 61, 67, 83),
    Zusammenfassende Meldung, Rundung der Bemessungsgrundlagen, Abgabefrist, Dauerfristverlängerung, Schwelle für Fernverkäufe.
  - S-02: Konten der Vorlage SKR03 (8400, 8300, 8100, 8200, Sammeldebitor 10000), Vorlage SKR04 und alle weiteren Konten
    (Aufwand, Geld, Skonto, Sammelkreditor; je mit Quelle, als „zu prüfen" markiert), BU-Schlüssel, Belegfeld 2 bei Gutschriften, Wert „Festschreibung" im EXTF-Kopf.
  - S-03: Fristen der Aufbewahrung (8 Jahre für Buchungsbelege [V], 10 Jahre für Bücher und Verfahrensdokumentation, 6 Jahre für
    Geschäftsbriefe [K]), Beginn der Frist, Format der Datenüberlassung.
  - E-01: Rechenregel der Differenzbesteuerung (Einzeldifferenz, keine Verrechnung negativer Margen), Pflichthinweis, Ankaufbeleg.
  - B-01, B-03, B-04: Steuerabschnitte der Branchen (`margin` nur je Position; § 13b je Baustelle mit Bescheinigung nach § 48b;
    Speisen `restaurant-food`, Getränke `standard`).
  - E-07: je ein Beispiel der Abschlags- und Schlussrechnung (§ 13b, Lohnanteil nach § 35a, Einbehalt). E-11: Kontenlisten SKR03
    und SKR04 der Buchhaltung.
- Die Liste entsteht neu mit `git grep -n "prüfen" -- docs/rebuild/packages/{V-03,S-01,S-02,S-03,E-01,E-07,E-11,B-01,B-03,B-04}-*.md`; übernommen
  wird nur, was eine Steuerfrage ist (nicht „prüfen: Name im Symbolsatz").
- Im Code, soweit schon in `next`: `src/MatBiz.Domain/Tax/` (Profil DE, V-03), die Vordruck-Zuordnung (S-01), die Kontenvorlagen (S-02).

## Umfang

1. **Prüfliste** `docs/rebuild/research/10-steuertabellen-geprueft.md` anlegen: je Eintrag eine Zeile mit Nummer, Paket, Gegenstand,
   heutiger Wert (aus dem Code, wenn in `next`, sonst aus dem Paket), Quelle des heutigen Werts ([V], [K] oder Annahme des Plans),
   Spalte „Ergebnis" (leer) und Spalte „Anmerkung der Beratung" (leer). Gruppiert nach Sätzen, Steuerfällen, Voranmeldung, DATEV,
   Aufbewahrung, Differenzbesteuerung, Branchen. Oben: Zweck, Stand, wer prüft, Datum, Vordruck welchen Jahres.
2. **Vorlegen:** Die Liste geht als PDF oder als Datei an den Inhaber. Das Paket steht danach auf `status: blockiert` mit dem Satz
   „wartet auf die Steuerberatung" unter „Hinweise", bis die Antworten da sind. Kein Agent schreibt an die Beratung.
3. **Eintragen:** Je Antwort die Daten ändern, wo sie leben: im Code (`TaxProfiles.De`, Zuordnung der Kennzahlen, Kontenvorlagen,
   Hinweistexte im Textkatalog) mit einem Test je geändertem Wert, oder, wenn das besitzende Paket noch nicht gebaut ist, in seiner
   Paketdatei (Tabelle und Wortlaut; das Wort „prüfen" fällt dort weg). Die Markierung „zu prüfen" im Profil (V-03; prüfen: Name des
   Feldes im Code) fällt für jeden geprüften Wert.
4. **Protokoll:** In derselben Datei je Zeile das Ergebnis („bestätigt", „geändert: neuer Wert", „offen: Grund") und am Ende eine
   Zusammenfassung: was geändert wurde, was offen bleibt und welches Paket deshalb was tun muss. Das Protokoll nennt die Beratung nur
   mit dem Namen, den der Inhaber freigibt.

### Daten

Keine Tabelle. Geändert werden Daten im Code des Steuerprofils, der Voranmeldung und der DATEV-Vorlagen, Texte im Textkatalog und
Tabellen in Paketdateien, die noch `offen` sind.

## Nicht im Umfang

- Neue Steuerregeln, neue Fälle, neue Kennzahlen: Wer sie braucht, legt einen Vorschlag an. Dieses Paket ändert nur Werte.
- Österreich und Schweiz: X-04. ELSTER: X-03. Buchhaltung mit eigenem Kontenrahmen: E-11.
- Rechtsrat an Kunden der Software: Die Texte der Oberfläche bleiben Hinweise, keine Auskunft.

## Fertig, wenn

- [ ] `docs/rebuild/research/10-steuertabellen-geprueft.md` liegt vor, jede Zeile hat ein Ergebnis oder steht ausdrücklich als „offen"
      mit Grund und zuständigem Paket.
- [ ] Im Profil DE ist kein Wert mehr als „zu prüfen" markiert; `TaxProfileTests.No_case_of_the_profile_is_marked_to_review`
      (neu) ist grün, oder er nennt genau die offenen Zeilen des Protokolls.
- [ ] Jeder geänderte Wert hat einen Test (Kennzahl eines Falls, DATEV-Schlüssel, Konto der Vorlage, Wortlaut eines Hinweises).
- [ ] Die Paketdateien V-03, S-01, S-02, S-03, E-01, E-07, E-11, B-01, B-03 und B-04 tragen bei Steuerdaten kein „prüfen" mehr, wo die Beratung
      geantwortet hat.
- [ ] Alle Tests grün, Build ohne Warnung; das Protokoll ist deutsch, mit Datum und dem Jahr des Vordrucks.

## Hinweise

- **Stand 30.12.2026:** Das Paket wartet auf die Steuerberatung. Der Inhaber legt ihr die Liste vor; kein Agent schreibt an sie.
- **Entscheidung des Inhabers:** Wer prüft, organisiert der Inhaber (G22). Der Plan rechnet mit einer Steuerberatung und mit der
  Prüfung vor M3. Ohne Antwort bleibt das Paket `blockiert`; die Pakete der Phase S laufen weiter mit den markierten Werten.
- Der Agent erfindet keine Werte und schlägt keine vor. Er schreibt nur auf, was heute dasteht und woher es kommt.
- Gilt ein Wert ab einem Stichtag anders (Vordruck eines neuen Jahres), ist das eine neue Zeile mit Gültigkeit, kein Überschreiben:
  Belege eines Jahres werden immer mit den Werten dieses Jahres gemeldet.
- Die Liste unter „Vorher lesen" ist der Stand beim Schreiben dieses Pakets. Maßgeblich ist der Stand des Grep beim Bau.

## Umsetzung

Schritte 1 und 2 sind erledigt, 3 und 4 folgen mit den Antworten.

- **Prüfliste:** `docs/rebuild/research/10-steuertabellen-geprueft.md`, 267 Zeilen in 16 Gruppen, davor zehn Punkte „Zuerst klären“, am Ende 13 Widersprüche. „Ergebnis“ und „Anmerkung der Beratung“ sind leer.
- **Zum Weitergeben:** `docs/rebuild/research/10-steuertabellen-pruefliste.html`, derselbe Inhalt ohne Dateinamen, zum Drucken (A4 quer, 33 Seiten). Aus der Prüfliste erzeugt: Wer eine Zeile ändert, ändert beide Dateien.
- **Werte aus dem Code** von `next` (Stand 42e9f5d0), dazu die nicht zusammengeführten Zweige `wp/E-11-buchhaltung` und `wp/B-03-handwerk`. B-01 und B-04 sind nicht gebaut; ihre Zeilen stehen nach der Paketdatei.
- **Mehr als der Umfang nennt:** Buchhaltung, Einkauf, Vermietung, Mahnwesen und als eigene Gruppen Österreich und Schweiz (X-04).
- **Gegen den Code geprüft:** alle Konten beider Vorlagen und der Buchhaltung, 18 Bezeichnungen der Kennzahlen, die zitierten Texte und eine Stichprobe der Regeln.
- Am Code ist nichts geändert, kein Wert bewertet.
