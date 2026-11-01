# MatBiz – Umsetzungsplan

Inkrementell, in kleinen lauffähigen Schritten. Jeder Schritt endet mit grünem Build, grünen Tests und einem lauffähigen Stack (`scripts/redeploy.ps1`).

Legende: ✅ fertig · 🟡 Grundlage vorhanden · ⬜ offen · ⏸ geparkt (Code in `parked/`, nicht im Build)

## Iteration 1 – Plattformkern, Referenzmodul, Plugin-Lebenszyklus

| # | Schritt | Status |
|---|---|---|
| 1.1 | Gerüst: Solution, Directory.Build.props (Versionierung release/nightly/local), Dockerfile, Compose dev/release (Port 2501), GitHub Action, `redeploy.ps1`, MatUi-Kopie, Logo | ✅ |
| 1.2 | SDK: Modulvertrag, `ModuleDbContext` (Audit-Spalten, Soft Delete, Mandant, Outbox), UI-Kit | ✅ |
| 1.3 | Identity & Access: Einrichtung des ersten Admins, Anmeldung, DB-Sessions, TOTP + Recovery-Codes, Benutzerverwaltung, Rollen + Rechte | ✅ |
| 1.4 | Organisation & Mandanten: Mandanten, Mitgliedschaften, Mandantenwechsel | ✅ |
| 1.5 | Modul- und Plugin-Management: Registry, Aktivierung pro Mandant, Plugin-Upload/Prüfung/Aktivierung/Update/Deinstallation | ✅ |
| 1.6 | API & Events: REST v1, OpenAPI, API-Schlüssel, Outbox-Dispatcher, Webhooks, MatPlatform `/api` | ✅ |
| 1.7 | Konfiguration: JSON-Konfiguration, deklarierte Moduleinstellungen (global/Mandant) | ✅ |
| 1.8 | Audit, Logging, Monitoring: Audit-Log, Korrelations-Id, Health-Checks, Systemseite | ✅ |
| 1.9 | Zentrale Administration | ✅ |
| 1.10 | Backup: Pläne mit Zeitplan, Ziele (Ordner, NAS/SMB), Retention, Verschlüsselung, Wiederherstellung | ✅ |
| 1.11 | Referenzmodul CRM: Kunden, Ansprechpartner, Notizen, Suche/Filter/Sortierung, Freigabelink, API, Events, Einstellungen, Kachel | ✅ |
| 1.12 | Beispiel-Plugin (Assembly) + Integrations-Plugin (Remote) | ✅ |
| 1.13 | Tests: Unit, Integration (Postgres), Vertragstests (OpenAPI, Events), End-to-End (Playwright) | ✅ |
| 1.14 | Anmeldung über MatIdentity (OIDC, MatPlatform `AddMatIdentitySignIn`) | ✅ |
| 1.15 | Mattiverse-Katalogeintrag, Eintrag in der MatDesign-Registry (Akzent, Port) | ⬜ |

## Modulliste

### Phase 1 – Plattform-Grundlage
| # | Modul | Status | Wo |
|---|---|---|---|
| 1 | Identity & Access Management | ✅ | Kern |
| 2 | Organisation & Mandantenverwaltung | ✅ | Kern |
| 3 | Modul- und Plugin-Management | ✅ | Kern |
| 4 | API- & Event-System | ✅ | Kern |
| 5 | Konfigurationsmanagement | ✅ | Kern |
| 6 | Audit, Logging & Monitoring | ✅ | Kern |
| 7 | Zentrale Administration | ✅ | Kern |

### Phase 2 – Erste Unternehmensmodule
| # | Modul | Status | Hinweis |
|---|---|---|---|
| 8 | CRM & Kundenverwaltung | ✅ | Referenzmodul `crm` |
| 9 | Artikel- & Produktverwaltung | ✅ | Modul `products`: Waren/Dienstleistungen, Kategorien, Preise, MwSt., Einheiten, EAN-Prüfung, Recht „Einkaufspreise“ |
| 10 | Lieferantenverwaltung | ✅ | Modul `suppliers`: Lieferanten, Sperre mit Grund, Zahlungsziel, Einkaufspreise je Artikel (Lesemodell aus den Artikel-Events), Recht „Einkaufskonditionen“ |
| 11 | Dokumentenmanagement | ✅ | Modul `documents`: Dateien mit Versionen (SHA-256), Arten, Schlagwörtern; Ablage im Datenordner des Moduls (in der Sicherung mit Dateien), Endungs-Whitelist, Download immer als Anhang |
| 12 | Workflow- & Aufgabenmanagement | ✅ | Modul `tasks`: Aufgaben mit Fälligkeit, Priorität, Zuständigkeit, Bezug und Kommentaren; Workflow-Regeln machen aus beliebigen Ereignissen Aufgaben (Vorlagen mit `{name}` …) |
| 13 | Benachrichtigungen | ✅ | Modul `notifications`: Abonnements je Ereignis, zugewiesene Aufgaben, Zähler im Menü, Link zum Datensatz; nie über eigene Änderungen oder nicht lesbare Module |
| 14 | Globale Suche | ✅ | Suchseite über `ISearchProvider`; Kunden, Artikel, Lieferanten, Dokumente und Aufgaben liefern Treffer |
| 15 | Import & Export | ✅ | Modul `transfer`: CSV-Import mit Spaltenzuordnung, Prüflauf und Fehlerliste, Export aller Quellen; Module bieten Ziele/Quellen über `IImportTarget`/`IExportSource` an |

### Phase 3 – ERP-Kernfunktionen
| # | Modul | Status |
|---|---|---|
| 16 | Vertrieb & Auftragsmanagement | ✅ |
| 17 | Einkauf & Bestellmanagement | ✅ |
| 18 | Lager & Warenwirtschaft | ✅ |
| 19 | Rechnungsmanagement | ✅ |
| 20 | Finanzen & Buchhaltung | ⏸ geparkt |
| 21 | Reporting & Business Intelligence | ✅ |

### Phase 4 – Erweiterte Unternehmensmodule
| # | Modul | Status |
|---|---|---|
| 22 | Projektmanagement | ⏸ geparkt |
| 23 | Personal & Zeiterfassung | ⏸ geparkt |
| 24 | Service & Wartung | ⏸ geparkt |
| 25 | Produktion & Produktionsplanung | ⏸ geparkt |
| 26 | Kunden- und Lieferantenportale | ⬜ |
| 27 | E-Commerce | ⬜ |

### Phase 4b – Vertiefung der Module

Die Module der Phasen 2–4 sind funktionierende Grundgerüste. Vor Portalen und E-Commerce werden sie in die Tiefe gebaut – zuerst das Fundament,
das alle Module nutzen, dann CRM und Artikel, danach die übrigen nach demselben Muster.

| # | Thema | Status | Inhalt |
|---|---|---|---|
| V1 | Wertelisten (Custom Lookups) | ✅ | Plattform: Listen je Mandant (Schlüssel, Bezeichnung, Reihenfolge, aktiv/inaktiv, Farbe); Module bringen Listen mit Startwerten mit (`crm.industry`, `products.unit` …), die Administration erweitert sie; gespeichert wird der Schlüssel, Werte in Benutzung werden deaktiviert statt gelöscht; Ereignisse/API liefern Schlüssel und Bezeichnung |
| V2 | Eigene Felder | ✅ | Plattform: Module melden Datensatzarten an, die Administration legt Felder an (Text, langer Text, Zahl, Datum, Ja/Nein, Auswahl/Mehrfachauswahl aus Werteliste, Verweis auf Datensatz) in Abschnitten, Pflicht und Reihenfolge; Werte als jsonb im Datensatz des Moduls (Datenhoheit), in Formular, Details, API, Ereignissen, Export |
| V3 | Verweise auf Datensätze | ✅ | Feldtyp, der auf Kunde/Person/Artikel/Lieferant/Benutzer/Projekt zeigt: Suche über die globale Suche, Link über die Datensatzseiten, Name zum Zeitpunkt der Auswahl gemerkt |
| V4 | CRM vertieft | ✅ | Firmen und Personen als eigene Datensätze; Person ↔ Firma mehrfach mit Rolle/Funktion und Hauptkontakt; Mutter-/Tochterfirmen; **mehrere Adressen** (Rechnung, Lieferung, sonstige, Standard je Art); Anrede, Titel, Branche, Kundengruppe aus Wertelisten; eigene Felder; Übernahme der vorhandenen Kunden und Ansprechpartner, API v1 nur erweitert |
| V5 | Artikel vertieft | 🟡 | **Bilder** (Hauptbild, Galerie) für Artikel und Kategorien, formatierte Beschreibung (Kurz-/Langtext), **Kategoriebaum**, **Varianten** (Merkmale wie Größe/Farbe, je Variante Nummer, EAN, Preis, Bestand), Hersteller/Marke, Maße, Verpackungseinheiten, Zolltarifnummer, Zubehör/Alternativen/Sets, Anhänge (Datenblätter) über Dokumente, Staffel- und Kundenpreise, Preislisten |
| V6 | Kunde/Lieferant als Rolle | 🟡 | Lieferanten verweisen auf eine Firma des CRM statt eigene Stammdaten zu führen (Übergang ohne Bruch) |
| V7 | Übrige Module vertieft | 🟡 | Vertrieb, Einkauf, Lager, Rechnungen, Buchhaltung, Projekte, Personal, Service, Produktion nach demselben Muster (eigene Felder, Wertelisten, fehlende Fachfunktionen) |

### Phase 4c – Fokus Handel: der Fall Topas-Hifi (ab 2026-11-01, hat Vorrang)

Topas-Hifi pflegt Artikel heute doppelt (Shopify und WISO Mein Büro) und stellt sie von Hand bei eBay, Kleinanzeigen und Audio-Markt ein. Ziel: Artikel und
Bestand werden **nur in MatBiz** gepflegt, die Kanäle bekommen sie von dort, ein Verkauf auf einem Kanal nimmt das Stück überall heraus.
Buchhaltung, Projekte, Personal, Service und Produktion sind dafür geparkt (`parked/`).

**Stand 2026-11-01:** Modul `channels` (Angebote je Artikel und Kanal, Seiten *Angebote*, *Bestellungen*, *Aus Shopify übernehmen*), Shopify- und
eBay-Adapter als Hintergrundabgleich alle 2 Minuten (Bestellungen alle 10), Bestellungen aus Kanälen werden im Vertrieb zu bestätigten Aufträgen
(Einstellung „Kunde für Bestellungen aus Kanälen“), DATEV-Export unter *Finanzen › DATEV-Export*, Browser-Erweiterung in `browser-extension/`.
**Vor dem Echtbetrieb:** Shopify mit einem Entwicklungs-Shop und eBay in der Sandbox einmal durchspielen, die Erweiterung auf Kleinanzeigen,
Audio-Markt und im HiFi-Forum ausprobieren (Selektoren), DATEV-Datei vom Steuerberater probeweise einlesen lassen.

| # | Thema | Status | Inhalt |
|---|---|---|---|
| H1 | Artikel für den Handel | ✅ | Zustand (neu, gebraucht, B-Ware, Vorführgerät) als Werteliste, **Einzelstück** mit Seriennummer (Menge 1), Zustandsbeschreibung, Ankaufpreis, **Differenzbesteuerung (§ 25a UStG)** in Beleg und Rechnung, Fotos in Kanal-Reihenfolge |
| H2 | Vertriebskanäle (Kern) | ✅ | Neues Modul `channels`: Kanäle je Mandant, **Angebot je Artikel × Kanal** (Status, externe Id/URL, Preis je Kanal, Titel/Text-Vorlagen), Bestandsabgleich: Verkauf/Reservierung → Angebote auf den anderen Kanälen beenden; Kanal-Adapter als Schnittstelle im SDK |
| H3 | Shopify (Übergang) | 🟡 gebaut, nicht gegen einen echten Shop geprüft | Admin-GraphQL: einmaliger **Import** der vorhandenen Produkte nach MatBiz, danach MatBiz führend (Produkt, Bilder, Preis, Bestand nach Shopify), **Bestellungen** aus Shopify als Aufträge (Webhook); Adapter aus `../Matbiz-old` übernehmen |
| H4 | eBay | 🟡 gebaut, nicht gegen echtes eBay (Sandbox) geprüft | Offizielle Sell-APIs (Inventory, Offer, Fulfillment, OAuth): Angebot einstellen/ändern/beenden, Bestand, verkaufte Artikel als Aufträge abholen |
| H5 | Browser-Erweiterung „MatBiz“ (Chrome) | 🟡 gebaut (`browser-extension/`), auf den echten Seiten noch nicht ausprobiert | Für Kanäle ohne API (**Kleinanzeigen, Audio-Markt**, HiFi-Forum): Manifest V3, API-Schlüssel des Mandanten, Artikel suchen, das Formular der Seite **ausfüllen** (Titel, Text, Preis, Kategorie, Bilder), der Mensch schickt ab; Anzeigen-Id/URL zurück an MatBiz, „verkauft/beendet“ melden. Kein Bot, kein Captcha-Problem |
| H6 | Ablösung WISO Mein Büro | ✅ DATEV-Konten mit dem Steuerberater abstimmen | Angebote/Rechnungen aus MatBiz (vorhanden), Übergabe an den Steuerberater (DATEV-Export) statt eigener Buchhaltung; Import der Kunden/Artikel aus WISO per CSV |
| H7 | Shop über MatCMS | 🟡 Brücke: CSV für den Produktimport des Shops; Kanal mit API, sobald der Shop eine hat | Später: Shop-Plugin von MatCMS als weiterer Kanal über dieselbe Schnittstelle; ersetzt Shopify |

### Phase 5 – Erweiterungen & Ökosystem
| # | Modul | Status | Hinweis |
|---|---|---|---|
| 28 | Integrations-Hub für Drittanbieter | 🟡 | Webhooks, API-Schlüssel, Integrations-Plugins |
| 29 | Plugin-Marktplatz | ⬜ | Upload/Lebenszyklus vorhanden, Katalog offen |
| 30 | KI & Automatisierung | ⬜ | |
| 31 | Lizenzierung & Abrechnung | ⬜ | |

## Ein neues Modul anlegen (Kurzfassung)

1. `src/Modules/MatBiz.Modules.<Name>/` als Razor Class Library, Referenz nur auf `MatBiz.Sdk`.
2. Eine Klasse `: MatBizModule` mit Id, Name, Version, Rechten, Events, Menü, Einstellungen; ein `DbContext : ModuleDbContext` mit eigenem Schema.
3. Migration: `dotnet ef migrations add Initial -p src/Modules/MatBiz.Modules.<Name> -s src/MatBiz.Web -c <Name>DbContext -o Data/Migrations`.
4. Im Host `MatBiz.Web.csproj` referenzieren – bestehende Module bleiben unverändert.
5. Vertragstests aktualisieren (`tests/contracts`), README-Tabelle ergänzen.
