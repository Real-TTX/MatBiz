# MatBiz, neu gebaut: der Überblick

MatBiz wird ein ERP aus Modulen: ein Server mit Weboberfläche, ein Client für Windows und macOS, anbindbar an MatCloud. Jedes Modul
lässt sich je Firma ein- und ausschalten, und eine **Branche** stellt die passende Auswahl zusammen. Gebaut wird mit dem Stack aller
Mat-Apps.

| | |
|---|---|
| [ARCHITECTURE.md](ARCHITECTURE.md) | die Entscheidungen, an die sich jedes Paket hält |
| [PLAN.md](PLAN.md) | 106 Arbeitspakete in 10 Abschnitten, mit Abhängigkeiten, Toren und Meilensteinen, dazu 12 Vorschläge |
| [packages/](packages/) | je Paket eine Datei, mit der ein Agent arbeiten kann (Tabellen, Dienste, Endpunkte, Vorlagen im alten Code, „Fertig, wenn") |
| [mockups/](mockups/) | elf Mockups als HTML und als Bild |
| [research/](research/) | neun Berichte: altes MatBiz, Mat-Stack, MatCloud, Desktop-Clients, MatBill, Nachbar-Apps, Markt und Recht |

## Was anders wird

| Generation 2 (heute im Repo) | Neubau |
|---|---|
| Razor-Seiten greifen auf die Datenbank zu | Seiten und API sprechen nur mit Diensten; der Compiler verhindert alles andere |
| nur Browser | Web, Windows, macOS; später iPhone und iPad |
| Module, alle gleich | Kernmodule und Erweiterungen, mit erklärten Abhängigkeiten |
| Handel mit HiFi prägt den Kern | Branchen als Vorlage: Handel, Handwerk, Dienstleistung, Produktion, Gastronomie, Großhandel |
| drei Steuersätze fest im Code | Steuerfälle als Daten: § 19, § 13b, innergemeinschaftlich, § 25a, OSS, Sätze mit Gültigkeit |
| Druckansicht im Browser | PDF und E-Rechnung (ZUGFeRD, XRechnung) aus einem Belegkern |
| keine Verbindung zu MatCloud | Mail und Sicherungen über MatCloud, später MatBiz als Modul in MatCloud |
| 18 Module in zwei Tagen, fünf davon geparkt | eine Kette vollständig, dann das nächste Modul |

Das Gute bleibt: Outbox und Ereignisse, lückenlose Nummern, festgeschriebene Rechnungen, Lagerjournal, DATEV-Export, eigene Felder,
Sicherung auf das NAS, Vertragstests, die Vertriebskanäle. Es wird mit seinen Tests übernommen
([research/01](research/01-matbiz-generation-2.md)).

## Aufbau

```
                    Web (Razor Pages, MatUi)        Windows · macOS (Avalonia, MatDesktop)
                               │                                   │
                               │                     /api/apps/v1  │  Anmelden im Browser, me, changes
                               ▼                                   ▼
        ┌───────────────────────────────────────────────────────────────────────────┐
        │  Module       Kontakte · Artikel · Angebote & Aufträge · Rechnungen ·      │
        │               Zahlungen · Steuer · Lager · Einkauf · Auswertungen · …      │
        │               + Erweiterungen (Vertriebskanäle, Projekte, Aufmaß, Kasse …) │
        ├───────────────────────────────────────────────────────────────────────────┤
        │  Kern         Firmen · Konten & Rechte · Modulregister & Branchen ·        │
        │               Belegkern · Steuer-Engine · Nummernkreise · Ereignisse ·     │
        │               eigene Felder · Suche · Dateien · Mail · Sicherung           │
        ├───────────────────────────────────────────────────────────────────────────┤
        │  MatBiz.Domain (Regeln) · MatBiz.Contracts (DTOs, Client)  → NuGet         │
        └───────────────────────────────────────────────────────────────────────────┘
                               │                                   │
                        PostgreSQL 17                 MatCloud · MatIdentity · MatAi ·
                     (ein Schema je Modul)            MatPaper · MatDo (alles freiwillig)
```

Ein Modul ist überall dasselbe Ding: ein Schema in der Datenbank, Dienste, Seiten, API, Rechte, Ereignisse, ein Eintrag im Menü, eine
Seite im Client. Ausgeschaltet ist es überall weg, die Daten bleiben.

## Module

**Kernmodule** (in jeder Branche vorgeschlagen, einzeln abschaltbar): Kontakte · Artikel & Leistungen · Angebote & Aufträge ·
Rechnungen · Zahlungen & Mahnwesen · Steuer · Lager & Bestand · Einkauf · Auswertungen · Dokumente.

**Erweiterungen** (aus, bis jemand einschaltet): Vertriebskanäle · Gebrauchtware · Serien & Chargen · Abos · Projekte & Zeiten · Bank ·
Aufmaß & Baustellen · Produktion · Service & Wartung · Kasse · Buchhaltung · Vermietung · Personal · Automatisierung ·
Preislisten & Großhandel · Assistent.

**Branchen** sind Vorlagen aus Modulen, Begriffen, Feldern, Belegvorlagen und Kacheln. Anwenden schaltet ein und legt an, es löscht nie.

![Module und Branche](mockups/png/02-module.png)

## Mockups

Die Mockups sind HTML-Seiten mit den Farben und Maßen von MatUi (Look `airy`, Akzent `#17b0a7`); `node mockups/render.mjs` macht daraus
die Bilder. Sie zeichnen auch vier Bausteine, die MatUi noch nicht hat: Diagramme, das Raster für Belegpositionen, die Liste mit Vorschau
und gespeicherte Ansichten (Pakete U-01 bis U-04). Wo sie von MatUi abweichen ("Neu" als Textknopf, Person oben rechts), baut der Code
nach MatUi.

| | |
|---|---|
| ![Heute](mockups/png/01-heute.png) Startseite „Heute" | ![Rechnungen](mockups/png/03-rechnungen.png) Rechnungen: Liste mit Vorschau |
| ![Beleg](mockups/png/04-beleg.png) Beleg-Editor mit Positionen-Raster | ![Lager](mockups/png/05-lager.png) Lager & Bestand |
| ![Steuer](mockups/png/06-steuer.png) Steuer: Voranmeldung, Steuerfälle, E-Rechnung | ![Verbindungen](mockups/png/07-verbindungen.png) Verbindungen: MatCloud, MatIdentity, Geräte |
| ![Windows](mockups/png/08-desktop-windows.png) Client unter Windows | ![macOS](mockups/png/09-desktop-mac.png) Client unter macOS, dunkel |
| ![Handwerk](mockups/png/11-branche-handwerk.png) Dieselbe Software in der Branche Handwerk | ![Telefon](mockups/png/10-phone.png) Auf dem Telefon |

## Clients für Windows und macOS

`MatBizDesktop` ist ein Client des Servers, gebaut wie MatBill für den Desktop (Avalonia, MatDesktop, eigenes Setup, MatLauncher). Er
meldet sich im Browser an, zeigt die Module, die der Server nennt, und hält einen lokalen Cache, damit Listen sofort da sind und die Daten
auch ohne Netz lesbar bleiben. Was eine Nummer vergibt oder Bestand bucht, entscheidet der Server. Der Client lohnt sich, wo der Browser
bremst: Positionen per Tastatur, Drucken, Etiketten, Scanner, mehrere Fenster.

## MatCloud

1. **Verbinden:** Mails und verschlüsselte Sicherungen gehen über MatCloud, wenn die Firma das will. Kein eigener Mailserver nötig.
2. **Geräte:** Der Client meldet sich über MatCloud an und findet seinen Server, auch still aus MatLauncher.
3. **Später:** MatBiz läuft als Modul in MatCloud, ohne eigenen Server. Der Aufbau ist vom ersten Tag an darauf ausgelegt.

MatBiz läuft auch ganz ohne MatCloud, MatIdentity und Mattiverse.

## Der Plan in Kürze

| Meilenstein | Ergebnis |
|---|---|
| M0 Gerüst | leere App im Container, CI, Architekturtests |
| M1 Kern | anmelden, Firma mit Branche, Module schalten, Menü, Client-API |
| M2 Erste Rechnung | Kontakt → Angebot → Auftrag → Rechnung mit PDF und E-Rechnung → Zahlung |
| M3 Ware und Steuer | Lager, Einkauf, Eingangsrechnungen, Auswertungen, Voranmeldung, DATEV, geprüfte Steuertabellen |
| M4 Client | Windows und macOS mit Kontakten, Artikeln, Belegen, Lager |
| M5 Verbunden | MatCloud, MatIdentity, Nachbar-Apps, Kataloge |
| M6 Branchen | Handel, Dienstleistung, Handwerk mit ihren Erweiterungen |

Mehrere Spuren laufen nebeneinander: Server, MatUi, MatDesktop, Client, MatCloud. Tore halten die Reihenfolge: Kern erst nach dem
Gerüst, Module erst nach dem Kern. `node docs/rebuild/plan.mjs` zeigt, welche Pakete
gerade beginnen können; `--waves` zeigt die Reihenfolge im Ganzen.

## Entscheidungen

Der Plan rechnet überall mit der Empfehlung. Wer anders entscheidet, ändert die genannten Pakete.

| | Frage | Empfehlung | Betrifft |
|---|---|---|---|
| 1 | Wo entsteht der Neubau? | Im Repo `MatBiz`: der heutige Stand bekommt das Tag `gen2-final` und bleibt als Branch `gen2`, der Neubau wächst auf `next`. Es gibt keine Installation im Betrieb und kein Release auf `main`, der Schnitt kostet nichts. | F-01 |
| 2 | MatBill und MatBiz | MatBiz baut seine Belege selbst, teilt aber die Rechenregeln (`MatBill.Domain`) und ein gemeinsames Paket für PDF und E-Rechnung. MatBill bleibt ein eigenes Produkt mit seinen Daten. Die Client-API von MatBiz hat dieselbe Form, damit MatBill später „MatBiz nur mit Rechnungen" werden kann. | V-04, V-07, V-08 |
| 3 | Client ohne Server? | Nein. Lager und Nummern brauchen eine Stelle, die entscheidet. Ohne eigenen Server geht es später über MatBiz in MatCloud. | D-02, D-03, X-01 |
| 4 | Mehrere Firmen in einer Installation? | Ja, Firmen sind von Anfang an im Datenmodell. Module und Branche hängen an der Firma. | K-02, K-05 |
| 5 | Neue Bausteine in MatUi | Ja: Diagramme, Positionen-Raster (als geschriebene Ausnahme von „kein Inline-Edit", nur für Belegpositionen), Liste mit Vorschau, gespeicherte Ansichten. Ohne sie bleibt MatBiz bei Tabelle und Detailseite. | U-01 bis U-04, V-05 |
| 6 | Buchhaltung | Erst als Erweiterung. Zum Kern gehören Steuerfälle, die Zahlen der Voranmeldung und der DATEV-Export für den Steuerberater. | S-01, S-02, E-11 |
| 7 | Welche Branchen zuerst? | Handel (bringt die Vertriebskanäle aus Generation 2 mit), Dienstleistung, Handwerk. | B-01 bis B-03 |
| 8 | Geräte-Anmeldung | Jetzt selbst bauen (`/api/apps/v1/device/*`, wie MatDo), auf MatDeviceSignIn umstellen, sobald MatPlatform 3.0 da ist. | K-16, U-07 |
| 9 | Akzent, Port, IDs | Akzent `#17b0a7` mit dunkler Schrift darauf (die Registry in MatDesign steht noch auf Blau), Port 2501, MatCloud-IDs `matbiz` und `biz`. | F-05, C-03, C-09 |
| 10 | Nummer für Angebote und Aufträge | Schon beim Anlegen (wie im Mockup „AN-2026-0193, Entwurf"); nur Rechnungen und Korrekturen bekommen ihre Nummer lückenlos beim Ausstellen. | V-04, V-06 |
| 11 | Wort für den Gegenbeleg | In der Oberfläche „Gutschrift", auf PDF und E-Rechnung „Rechnungskorrektur" (im Umsatzsteuerrecht ist eine Gutschrift die Abrechnung durch den Kunden). | V-09 |
| 12 | Rechte aus MatIdentity | Gelten in jeder Firma der Person, weil MatIdentity MatBiz nur als eine App kennt. Wer je Firma verschiedene Rechte braucht, pflegt sie in MatBiz. | K-04, C-02 |
| 13 | Verknüpfen mit MatIdentity | Bei bestätigter E-Mail ohne Kennwort, sonst mit dem lokalen Kennwort; `LOGIN.md` verlangt heute immer das Kennwort. | C-02 |
| 14 | Mahngebühren und Verzugszinsen | Einstellungen mit Vorgabe 0, bis die Steuerberatung (S-04) Werte nennt. | V-10 |
| 15 | Abschlagsrechnungen im Handwerk | Zunächst jede Rechnung mit ihrem Zuwachs; die kumulierte Form mit Abzug der vorigen ist ein Vorschlag (P-07). | E-07 |

## Was nur du erledigen kannst

| Wann | Aufgabe |
|---|---|
| vor M0 | Ja zum Schnitt im Repo (F-01) und dem GHCR-Paket `matbiz` Schreibzugriff für das Repo geben (Paket-Einstellung › Manage Actions access) |
| vor M4 | das Repo `MatBizDesktop` auf GitHub anlegen und Actions einschalten |
| vor M3 | eine Steuerberatung für S-04 finden: Kennzahlen, DATEV-Schlüssel, § 25a, Fristen und Konten prüfen lassen |
| bei U-02 | Ja oder Nein zur Ausnahme von LIST-01 (Positionen-Raster) |
| bei Releases | Ja zu jedem Push nach `main`, zur MatUi-Version mit den neuen Bausteinen und zur MatCloud-Vertragsversion mit `matbiz`/`biz` |

## Was bewusst fehlt

Plugins von Dritten, Marktplatz und Lizenzen; ein Client mit eigener Datenhaltung im Ordner oder auf dem NAS; Kasse mit TSE, ELSTER,
Österreich und Schweiz vor M6. Das sind die Pakete X-01 bis X-06 und die Erweiterungen am Ende des Plans.
