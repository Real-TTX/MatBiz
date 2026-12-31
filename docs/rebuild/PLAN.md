# MatBiz Neubau: der Plan

106 Arbeitspakete, jedes so geschnitten, dass ein Agent es in einer bis drei Sitzungen abschließt, dazu Vorschläge für später. Jedes Paket
ist eine Datei unter [packages/](packages/) mit Ziel, Umfang, Vorlagen im alten Code und einer Liste „Fertig, wenn". Die Architektur
dahinter steht in [ARCHITECTURE.md](ARCHITECTURE.md), der Überblick in [README.md](README.md).

```powershell
node docs/rebuild/plan.mjs            # Stand: was ist fertig, was läuft, was kann jetzt beginnen
node docs/rebuild/plan.mjs --check    # prüft Köpfe, Abhängigkeiten, Tore, Kreise und diese Tabelle
node docs/rebuild/plan.mjs --waves    # die Reihenfolge im Ganzen, Welle für Welle
```

## So arbeitet ein Agent ein Paket ab

1. `node docs/rebuild/plan.mjs` zeigt unter „Bereit" die Pakete, deren Voraussetzungen und Tor fertig sind. Eines nehmen.
2. Lesen: `CLAUDE.md` des Repos, [ARCHITECTURE.md](ARCHITECTURE.md), das Paket und alles, was es unter „Vorher lesen" nennt.
3. Eigener Branch `wp/<id>-<kurzname>` in einem eigenen Worktree. Im Repo MatBiz geht er von `next` aus. Pakete in anderen Repos
   (Spuren `matui`, `matdesktop`, `desktop`, `mobile`, `matcloud`, `katalog`) gehen vom `dev` dieses Repos aus (Matthix.Apps: `main`);
   ihr Status wird als eigener kleiner Commit in MatBiz `next` gesetzt. Im ersten Commit den Kopf auf `status: in-arbeit` setzen.
4. Nur den Umfang des Pakets bauen. Fällt etwas anderes auf, kommt es als neue Datei mit `status: vorschlag` nach `packages/`, nicht in
   diesen Branch.
5. Fertig ist das Paket, wenn jeder Punkt unter „Fertig, wenn" stimmt, der Build keine Warnung hat und alle Tests grün sind. Dann
   `status: fertig`, vorher auf den neuesten Stand der Basis bringen, zusammenführen.
6. Ein Paket, das nicht weiterkommt, bekommt `status: blockiert` und unter „Hinweise" einen Satz, woran es hängt.

Regeln, die für jedes Paket gelten:

- **Tore.** K- und C-Pakete beginnen erst, wenn M0 erreicht ist (alle F-Pakete). V-, W-, S-, E-, B- und X-Pakete beginnen erst, wenn M1
  erreicht ist (alle F- und K-Pakete). Ausnahmen ohne Tor: U-Pakete, D-Pakete (eigene Abhängigkeiten), C-03, V-03 (reine Steuer-Engine)
  und S-04 (ihre Prüfung). `plan.mjs` prüft das.
- **Gemeinsame Dateien meiden.** Module werden nicht in einer Liste eingetragen: `MatBiz.Web` bindet `src/Modules/**/*.csproj` per Muster
  ein, nur die Lösung `MatBiz.slnx` bekommt je Modul eine Zeile. Texte liegen je Datei (`src/MatBiz.Web/Resources/Texts/<datei>.de.json`,
  `.en.json`). Wer `Program.cs`, die Lösung oder `Directory.Build.props` anfassen muss, hält die Änderung klein.
- **Migrationen des Kerns.** Mehrere K-Pakete ändern den einen `KernelDbContext`. Stoßen zwei Modell-Snapshots zusammen, erzeugt der
  später zusammengeführte Branch seine Migration neu; nie von Hand mischen.
- **Schichten:** Seiten und API sprechen nur mit Diensten aus `Business/`, Dienste sprechen DTOs. Die Architekturtests (F-04) entscheiden.
- **Übernehmen statt neu erfinden:** Nennt das Paket eine Vorlage in Generation 2 (Branch `gen2`) oder in einem anderen Repo, wird sie mit
  ihren Tests übernommen und an die neuen Schichten angepasst.
- **Tests** laufen gegen ein eigenes PostgreSQL über `MATBIZ_TEST_DB` (F-06), nicht gegen Docker Desktop auf dem Entwicklungsrechner.
  Playwright nur mit der eigenen Headless-Shell.
- **MatDesign** (Spuren `matui`, `matdesktop`): Pakete derselben Spur werden nacheinander zusammengeführt, jedes vorher auf den neuesten
  `dev` gebracht. Regelnummern (`LIST-…`, `DESK-…`) werden beim Zusammenführen vergeben. Die U-Pakete schreiben nur unter „Unreleased";
  die MatUi-Version mit den neuen Bausteinen veröffentlicht nach U-01 bis U-04 ein einziger `node tools/bump.js minor` mit Push, mit dem Ja
  des Inhabers. Das erste Paket in MatBiz, das einen Baustein nutzt, hebt dort `MatUiVersion`.
- **Kataloge:** Wer von C-09 und D-10 zuerst läuft, legt in Matthix.Apps die Familie `biz` an; das andere ergänzt nur seine Variante.
- **CI auf `next`:** baut wie `dev` (nightly), veröffentlicht aber nur `:<version>` und `:next`, solange `:latest` das alte Image ist. Dazu
  muss das GHCR-Paket `matbiz` Schreibzugriff für das Repo haben (Aufgabe des Inhabers vor M0).
- Andere Repos haben ihre eigenen Regeln (`CLAUDE.md`, RuleBook, Changelog, Versionsnummer).
- Commits unter dem Namen des Inhabers, ohne Zusatzzeilen. Ein Push nach `main`, eine Veröffentlichung oder ein neues Repo braucht ein Ja
  des Inhabers.

Größen: **S** eine kurze Sitzung · **M** eine Sitzung · **L** zwei bis drei Sitzungen (das Paket nennt die Schnitte). Ein Paket darf
länger als die Vorlage sein, wenn das Modell oder die Testtabellen es verlangen.

## Meilensteine

| | Meilenstein | Erreicht, wenn | Pakete |
|---|---|---|---|
| M0 | Gerüst steht | leere App läuft im Container, CI baut Image und Pakete, Architekturtests greifen | F-01 bis F-06 |
| M1 | Kern | anmelden, Firma mit Branche anlegen, Module schalten, Menü folgt den Modulen, Client bekommt `me` und `changes` | K-01 bis K-24 |
| M2 | Erste Rechnung | Kontakt → Angebot → Auftrag → Rechnung mit PDF und E-Rechnung → Zahlung, von Ende zu Ende getestet | V-01 bis V-13 |
| M3 | Ware und Steuer | Lager, Einkauf, Eingangsrechnungen, Auswertungen, Voranmeldung, DATEV, GoBD, geprüfte Steuertabellen | W-01 bis W-05, S-01 bis S-04 |
| M4 | Client | Windows und macOS: verbinden, Kontakte, Artikel, Belege, Lager, MatCloud | U-05 bis U-07, D-01 bis D-11 |
| M5 | Verbunden | MatCloud, MatIdentity, Nachbar-Apps, Kataloge; erste echte Installation | C-01 bis C-10 |
| M6 | Branchen | Handel, Dienstleistung, Handwerk mit ihren Erweiterungen | E-01 bis E-15, B-01 bis B-04 |
| später | | MatBiz in MatCloud, Mobile, ELSTER, AT/CH, TSE, Datenübernahme, mehrere Fenster | X-01 bis X-07 |

M4 beginnt nicht erst nach M3: D-01 kann nach F-03 starten, D-02 nach K-16, und jede Client-Seite folgt ihrem Server-Modul. Ebenso laufen
die MatUi-Pakete (U-01 bis U-04) und die MatCloud-App-IDs (C-03) von Anfang an nebenher. S-04 braucht eine Steuerberatung und sollte
früh angestoßen werden, sobald V-03 steht.

## Spuren

| Spur | Repo | Pakete |
|---|---|---|
| `server` | MatBiz | F, K, V, W, S, E, B, R, C-01, C-02, C-04 bis C-08, C-10 |
| `matui` | MatDesign (`src/MatUi`) | U-01 bis U-04 |
| `matdesktop` | MatDesign (`src/MatDesktop`) | U-05 bis U-07 |
| `desktop` | MatBizDesktop | D-01 bis D-09, D-11, X-07 |
| `mobile` | MatBizMobile | X-02 |
| `matcloud` | MatCloud | C-03, X-01 |
| `katalog` | Matthix.Apps, Mattiverse, MatDesign, MatLauncher | C-09, D-10 |

Innerhalb der Spur `server` laufen Pakete verschiedener Module nebeneinander, sobald ihre Voraussetzungen fertig sind.

## Pakete

### F · Fundament

| Id | Paket | Größe | Braucht |
|---|---|---|---|
| [F-01](packages/F-01-repo-schnitt.md) | Schnitt im Repo: Generation 2 archivieren, Branch `next` | S | – |
| [F-02](packages/F-02-loesungsgeruest.md) | Lösungsgerüst, Container, Port 2501 | M | F-01 |
| [F-03](packages/F-03-ci-und-pakete.md) | CI: Image, Tests, NuGet-Pakete Domain und Contracts | S | F-02 |
| [F-04](packages/F-04-architekturtests.md) | Architekturtests für Schichten, Module, Texte | S | F-02 |
| [F-05](packages/F-05-matui-und-matplatform.md) | MatUi als Paket, Shell-Layout, MatPlatform 2.7.0 | M | F-02 |
| [F-06](packages/F-06-testgrundlage-und-demodaten.md) | Testgrundlage, End-to-End-Rahmen, Demodaten „Klangwerk" | M | F-02 |

### K · Kern

| Id | Paket | Größe | Braucht |
|---|---|---|---|
| [K-01](packages/K-01-bizdbcontext.md) | `BizDbContext`: Firma, Audit, Revision, Änderungsprotokoll, Outbox | M | F-02 |
| [K-02](packages/K-02-firmen.md) | Firmen und ihre Stammdaten | M | K-01 |
| [K-03](packages/K-03-konten-und-anmeldung.md) | Konten, Sitzungen, TOTP, Ersteinrichtung | M | K-01, K-02, F-05, F-06 |
| [K-04](packages/K-04-rollen-und-rechte.md) | Rollen und Rechte | M | K-03, K-05 |
| [K-05](packages/K-05-modulregister.md) | Modulregister: Manifest, Schalten, Sperre | M | K-02, F-06 |
| [K-06](packages/K-06-branchen.md) | Branchen und die Seite „Module" | M | K-05, K-08, K-09, K-10, K-11 |
| [K-07](packages/K-07-ereignisse-und-webhooks.md) | Ereignisse, Outbox-Zustellung, Webhooks | M | K-05 |
| [K-08](packages/K-08-nummernkreise.md) | Nummernkreise | S | K-05 |
| [K-09](packages/K-09-einstellungen.md) | Einstellungen in der Datenbank | M | K-05 |
| [K-10](packages/K-10-eigene-felder-und-wertelisten.md) | Eigene Felder und Wertelisten | M | K-05 |
| [K-11](packages/K-11-shell-und-menue.md) | Shell und Menü aus den Modulen | M | F-05, K-04, K-05 |
| [K-12](packages/K-12-listen-und-ansichten.md) | Listen-Baukasten und gespeicherte Ansichten | M | K-11 |
| [K-13](packages/K-13-suche-und-erweiterungspunkte.md) | Suche, Datensatz-Verweise, Erweiterungspunkte | M | K-11 |
| [K-14](packages/K-14-audit-und-verlauf.md) | Audit-Log und Verlauf am Datensatz | S | K-01 |
| [K-15](packages/K-15-dateien-und-anhaenge.md) | Dateien und Anhänge | S | K-02 |
| [K-16](packages/K-16-client-api.md) | Client-API: Geräte-Anmeldung, `me`, `changes`, Vertrag | L | K-03, K-04, K-05 |
| [K-17](packages/K-17-benachrichtigungen-und-zu-erledigen.md) | Benachrichtigungen und „Zu erledigen" | M | K-07, K-11 |
| [K-18](packages/K-18-startseite-heute.md) | Startseite „Heute" | M | K-11, K-13, K-17 |
| [K-19](packages/K-19-sicherung.md) | Sicherung und Wiederherstellung | M | K-02, K-03 |
| [K-20](packages/K-20-mail.md) | Mail-Dienst und Vorlagen | M | K-09 |
| [K-21](packages/K-21-import-und-export.md) | Import und Export | M | K-12 |
| [K-22](packages/K-22-branche-bei-der-einrichtung.md) | Branche bei der Einrichtung wählen | S | K-03, K-06 |
| [K-23](packages/K-23-pwa.md) | PWA: Manifest und Service Worker | S | K-11 |
| [K-24](packages/K-24-kennwort-und-einladungen.md) | Kennwort vergessen und Einladungen | S | K-03, K-20 |

### V · Verkauf: vom Kontakt zur bezahlten Rechnung

| Id | Paket | Größe | Braucht |
|---|---|---|---|
| [V-01](packages/V-01-kontakte.md) | Modul Kontakte | L | K-10, K-12, K-13, K-16 |
| [V-02](packages/V-02-artikel-und-leistungen.md) | Modul Artikel & Leistungen | L | K-10, K-12, K-15, K-16, V-03 |
| [V-03](packages/V-03-steuer-engine.md) | Steuer-Engine | M | F-02 |
| [V-04](packages/V-04-belegkern.md) | Belegkern | L | V-03, K-08, K-14 |
| [V-05](packages/V-05-beleg-editor.md) | Beleg-Editor im Web | L | V-01, V-02, V-04 |
| [V-06](packages/V-06-angebote-und-auftraege.md) | Modul Angebote & Aufträge | M | V-01, V-02, V-05 |
| [V-07](packages/V-07-pdf.md) | PDF der Belege | M | V-04, K-02 |
| [V-08](packages/V-08-e-rechnung-schreiben.md) | E-Rechnung schreiben | M | V-07 |
| [V-09](packages/V-09-rechnungen.md) | Modul Rechnungen | L | V-06, V-08 |
| [V-10](packages/V-10-zahlungen-und-mahnwesen.md) | Modul Zahlungen & Mahnwesen | L | V-09, K-20 |
| [V-11](packages/V-11-belegversand.md) | Belege versenden und freigeben | M | V-09, K-20 |
| [V-12](packages/V-12-e2e-verkauf.md) | Ende zu Ende: Verkauf, Demodaten, Bilder | M | V-10, V-11, F-06 |
| [V-13](packages/V-13-modul-dokumente.md) | Modul Dokumente | M | K-15 |

### W · Ware

| Id | Paket | Größe | Braucht |
|---|---|---|---|
| [W-01](packages/W-01-lager-und-bestand.md) | Modul Lager & Bestand | L | V-02, V-06, K-07 |
| [W-02](packages/W-02-lieferscheine.md) | Lieferscheine und Teillieferung | M | W-01 |
| [W-03](packages/W-03-einkauf.md) | Modul Einkauf | L | W-01, V-01, V-05 |
| [W-04](packages/W-04-eingangsrechnungen.md) | Eingangsrechnungen, E-Rechnung lesen | L | W-03, V-08 |
| [W-05](packages/W-05-auswertungen.md) | Modul Auswertungen | M | V-09, K-18 |

### S · Steuer und Finanzen

| Id | Paket | Größe | Braucht |
|---|---|---|---|
| [S-01](packages/S-01-steuer-modul.md) | Modul Steuer: Sätze, Voranmeldung, Meldungen | M | V-09, W-04 |
| [S-02](packages/S-02-datev-export.md) | DATEV-Export | M | S-01, V-10, W-04 |
| [S-03](packages/S-03-gobd.md) | GoBD: Festschreibung, Verfahrensdokumentation, Prüfer-Export | M | S-01 |
| [S-04](packages/S-04-steuertabellen-pruefen.md) | Steuertabellen fachlich prüfen | S | V-03 |

### U · Bausteine der Oberfläche (MatDesign)

| Id | Paket | Größe | Braucht |
|---|---|---|---|
| [U-01](packages/U-01-matui-chart.md) | MatUi: Diagramme `mat-chart` | M | – |
| [U-02](packages/U-02-matui-lines.md) | entfallen: Belegpositionen `mat-lines` (Entscheidung 5) | L | – |
| [U-03](packages/U-03-matui-split-und-druck.md) | MatUi: Liste mit Vorschau `mat-split`, Druck | M | – |
| [U-04](packages/U-04-matui-views.md) | MatUi: gespeicherte Ansichten `mat-views` | M | – |
| [U-05](packages/U-05-matdesktop-bausteine.md) | MatDesktop: Navigation mit Gruppen, Seitenrahmen, Tabelle, Formular | L | – |
| [U-06](packages/U-06-matdesktop-positionen.md) | MatDesktop: Liste mit Detail | S | U-05 |
| [U-07](packages/U-07-matdesktop-geraeteanmeldung.md) | MatDesktop: Geräte-Anmeldung und Schlüsselablage | M | K-16 |

### D · Desktop-Client (MatBizDesktop)

| Id | Paket | Größe | Braucht |
|---|---|---|---|
| [D-01](packages/D-01-desktop-geruest.md) | Repo und Gerüst für Windows und macOS | L | F-03 |
| [D-02](packages/D-02-desktop-verbinden.md) | Server verbinden, Verbindungen, Firmenwahl | M | D-01, K-16 |
| [D-03](packages/D-03-desktop-abgleich-und-cache.md) | Abgleich und lokaler Cache | L | D-02 |
| [D-04](packages/D-04-desktop-shell.md) | Shell aus den Modulen des Servers, „Heute" | M | D-02, K-13, K-18 |
| [D-05](packages/D-05-desktop-kontakte-und-artikel.md) | Kontakte und Artikel | M | D-03, D-04, V-01, V-02 |
| [D-06](packages/D-06-desktop-belege.md) | Belege: Angebote, Aufträge, Rechnungen | L | D-05, V-09 |
| [D-07](packages/D-07-desktop-lager-und-einkauf.md) | Lager, Lieferscheine und Einkauf | M | D-06, W-01, W-02, W-03 |
| [D-08](packages/D-08-desktop-extras.md) | Drucken, Etiketten, Scanner, Eingangsordner | M | D-07, W-04 |
| [D-09](packages/D-09-desktop-offline-entwuerfe.md) | Entwürfe ohne Netz | M | D-06 |
| [D-10](packages/D-10-desktop-auslieferung.md) | Auslieferung: Kanäle, MatLauncher, Katalog | S | D-04, D-11 |
| [D-11](packages/D-11-desktop-matcloud.md) | Client an MatCloud anmelden | M | D-02, C-03 |

### C · MatCloud und Plattform

| Id | Paket | Größe | Braucht |
|---|---|---|---|
| [C-01](packages/C-01-plattform-manifest.md) | Plattform-Manifest vollständig | M | F-05, K-04, K-05, K-09, K-19 |
| [C-02](packages/C-02-matidentity.md) | Anmeldung über MatIdentity | M | K-03 |
| [C-03](packages/C-03-matcloud-app-ids.md) | MatCloud: App-IDs `matbiz` und `biz` | S | – |
| [C-04](packages/C-04-matcloud-verbinden.md) | Mit MatCloud verbinden, Seite „Verbindungen" | M | C-03, K-09 |
| [C-05](packages/C-05-matcloud-mail-und-sicherung.md) | Mail und Sicherungen über MatCloud | M | C-04, K-19, K-20 |
| [C-06](packages/C-06-assistent-matai.md) | Assistent über MatAi | M | K-09, V-05, W-04, C-04 |
| [C-07](packages/C-07-matpaper-ablage.md) | Ablage in MatPaper | M | K-09, K-15, V-09, V-13, C-04 |
| [C-08](packages/C-08-matdo-aufgaben.md) | Aufgaben in MatDo | S | K-17, C-04 |
| [C-09](packages/C-09-kataloge.md) | Kataloge: Matthix.Apps, Mattiverse, MatDesign | S | F-05 |
| [C-10](packages/C-10-karten-auf-verbindungen.md) | Karten auf „Verbindungen" | S | C-02, C-04, K-16, K-19, K-20 |

### E · Erweiterungen

| Id | Paket | Größe | Braucht |
|---|---|---|---|
| [E-01](packages/E-01-gebrauchtware.md) | Gebrauchtware und Differenzbesteuerung | M | V-02, V-09 |
| [E-02](packages/E-02-serien-und-chargen.md) | Serien & Chargen | M | W-01 |
| [E-03](packages/E-03-vertriebskanaele.md) | Vertriebskanäle | L | W-01, V-06 |
| [E-04](packages/E-04-abos.md) | Abos und wiederkehrende Rechnungen | M | V-09 |
| [E-05](packages/E-05-projekte-und-zeiten.md) | Projekte & Zeiten | L | V-09 |
| [E-06](packages/E-06-bank.md) | Bank: Umsätze lesen und zuordnen | M | V-10 |
| [E-07](packages/E-07-aufmass-und-baustellen.md) | Aufmaß & Baustellen | L | V-06, V-09 |
| [E-08](packages/E-08-produktion.md) | Produktion | M | W-01 |
| [E-09](packages/E-09-service-und-wartung.md) | Service & Wartung | M | V-09 |
| [E-10](packages/E-10-kasse.md) | Kasse | L | W-01, V-10 |
| [E-11](packages/E-11-buchhaltung.md) | Buchhaltung | L | S-02 |
| [E-12](packages/E-12-vermietung.md) | Vermietung | M | W-01, V-09 |
| [E-13](packages/E-13-personal.md) | Personal | M | K-04 |
| [E-14](packages/E-14-automatisierung.md) | Automatisierung | M | K-07, K-17 |
| [E-15](packages/E-15-preislisten-und-grosshandel.md) | Preislisten & Großhandel | M | V-02, V-10, W-01 |

### B · Branchen

| Id | Paket | Größe | Braucht |
|---|---|---|---|
| [B-01](packages/B-01-branche-handel.md) | Branche Handel | S | K-06, E-01, E-02, E-03 |
| [B-02](packages/B-02-branche-dienstleistung.md) | Branche Dienstleistung | S | K-06, E-04, E-05 |
| [B-03](packages/B-03-branche-handwerk.md) | Branche Handwerk | S | K-06, E-05, E-07 |
| [B-04](packages/B-04-weitere-branchen.md) | Produktion, Gastronomie, Großhandel | M | K-06, E-02, E-08, E-10, E-15 |

### X · Später

| Id | Paket | Größe | Braucht |
|---|---|---|---|
| [X-01](packages/X-01-matbiz-in-matcloud.md) | MatBiz als Modul in MatCloud | L | C-04, V-12, W-05 |
| [X-02](packages/X-02-mobile.md) | MatBizMobile | L | K-16 |
| [X-03](packages/X-03-elster.md) | Voranmeldung über ELSTER senden | M | S-01 |
| [X-04](packages/X-04-oesterreich-und-schweiz.md) | Österreich und Schweiz | L | V-03 |
| [X-05](packages/X-05-tse.md) | TSE und DSFinV-K für die Kasse | L | E-10 |
| [X-06](packages/X-06-datenuebernahme.md) | Datenübernahme aus MatBill und Generation 2 | M | V-12 |
| [X-07](packages/X-07-mehrere-fenster-und-diagramme.md) | Client: mehrere Fenster und Diagramme | M | D-06 |

### R · Nachbesserungen

Was die Prüfung fertiger Pakete gefunden hat und ein eigenes kleines Paket braucht. R-01 bis R-05 stehen bei den Paketen, die sie verbessern.

| Id | Paket | Größe | Braucht |
|---|---|---|---|
| [R-06](packages/R-06-belegkern-nachtrag.md) | Belegkern: falsche Entwürfe und Sperre der ganzen Kette | S | V-04 |
| [R-07](packages/R-07-belegkern-steuer-und-nummern.md) | Belegkern: Preise des Kleinunternehmers, Satz, Zähler und Hinweistext | M | S-01, E-01 |
| [P-20](packages/P-20-beispieldaten-im-januar.md) | Beispieldaten in den ersten Tagen des Jahres | S | V-12 |

## Vorschläge

Dateien `packages/P-…` mit `status: vorschlag`: Arbeit, die beim Schreiben der Pakete aufgefallen ist und noch keinen Platz im Plan hat
(Hintergrundläufe je Firma, Mail-Benachrichtigungen, Import mit Aktualisieren, CSV für Kontakte und Artikel, Artikelbeziehungen,
Bestand je Lagerplatz, kumulierte Abschlagsrechnung, Einsatzplan und § 48b, Geräteschlüssel nach Entzug, Altbelege, Aufbewahrung in allen
Modulen, Lager-Karte im Beleg-Editor). Der Inhaber entscheidet, welcher Vorschlag ein Paket wird; dann bekommt er eine Id, eine Zeile hier
und `status: offen`. `plan.mjs` listet sie unter „Vorschläge".
