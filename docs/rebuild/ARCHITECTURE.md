# MatBiz Neubau: Architektur

Verbindlich für jedes Arbeitspaket in [PLAN.md](PLAN.md). Der Überblick für Menschen steht in [README.md](README.md), die Grundlagen
(Berichte über das alte MatBiz, den Mat-Stack, MatCloud, die Desktop-Clients, MatBill und das Recht) in [research/](research/).

Stand 13.12.2026. Was hier „Entscheidung offen" heißt, steht mit Empfehlung in [README.md](README.md#entscheidungen); die Pakete rechnen mit
der Empfehlung.

## 1. Was MatBiz wird

Ein ERP aus Modulen für kleine und mittlere Betriebe: ein Server mit Weboberfläche, ein Client für Windows und macOS, optional mit MatCloud
verbunden. Jede fachliche Funktion ist ein Modul, das sich je Firma ein- und ausschalten lässt. Eine **Branche** ist eine Vorauswahl aus
Modulen, Begriffen, Feldern und Vorlagen, kein eigener Code-Zweig.

Drei Lehren aus den ersten beiden Anläufen ([research/02](research/02-matbiz-generation-1-und-lehren.md)) sind Regeln:

1. **Tiefe vor Breite.** Erst läuft eine Kette vollständig (Kontakt → Angebot → Auftrag → Rechnung → Zahlung, mit PDF, E-Rechnung und Test von
   Ende zu Ende), dann kommt das nächste Modul. Nichts wird gebaut, um es zu parken.
2. **Recht gehört in den Kern.** Lückenlose Nummern, festgeschriebene Belege, E-Rechnung, Steuerfälle und DATEV sind kein Zusatz.
3. **Die Besonderheit eines Kunden ist eine Erweiterung.** Vertriebskanäle und § 25a formen nicht mehr den Kern, sie sind das Paket „Handel".

## 2. Stack

Derselbe wie in allen Mat-Apps ([research/03](research/03-mat-plattform-und-matui.md), [research/07](research/07-vorlage-web-app.md)):

| | |
|---|---|
| Server | .NET 10, ASP.NET Core Razor Pages + Minimal APIs, kein Blazor, kein Build-Schritt für JS/CSS |
| Daten | EF Core 10, PostgreSQL 17, ein Schema je Modul |
| Oberfläche Web | MatUi als NuGet-Paket (ab 0.18.1), Look `airy`, `data-density="compact"`, Akzent `#17b0a7` mit dunkler Schrift darauf (`--mat-app-on-accent: #0b1020`, `--mat-app-accent-text: #0a7570`; Weiß erreicht auf dem Akzent nicht genug Kontrast) |
| Plattform | MatPlatform 2.7.0 als Kopie (`tools/matplatform-copy.js`), Vertrag 2 |
| Desktop | Avalonia 11.3.22, MatDesktop als Kopie (ab 0.5.3), Windows und macOS |
| PDF, E-Rechnung | QuestPDF, ZUGFeRD-csharp, PdfPig |
| Tests | xunit, `WebApplicationFactory` gegen echtes PostgreSQL, Playwright mit eigener Headless-Shell |
| Auslieferung | ein Container (Port **2501**) plus PostgreSQL; Image `ghcr.io/real-ttx/matbiz`; Desktop über eigenes Setup und MatLauncher |

Namen nach `Matthix.Apps/docs/NAMING.md`: Produkt **MatBiz**; Repos `MatBiz` (Server und Web), `MatBizDesktop` (Windows, macOS),
später `MatBizMobile`. „Desktop" steht nur unter „Über". MatCloud-App-IDs: `matbiz` (Server), `biz` (Desktop-Geräte).

## 3. Schichten

Der Grundsatz „Models + Businesslayer + Frontend, kein Datenzugriff im Frontend" wird nicht mehr per Absprache gehalten, sondern vom
Compiler und von Architekturtests:

```
MatBiz.Domain        reine Regeln ohne Abhängigkeiten: Belegrechnung, Steuerfälle, Nummernmuster, Preisfindung, Lagerregeln
MatBiz.Contracts     DTOs, Namen von Modulen/Rechten/Features, Ereignisse, Lese-Verträge zwischen Modulen, der API-Client
MatBiz.Kernel        Modul-SDK und Kerndienste: IBizModule, BizDbContext, IBizHost, Nummernkreise, Einstellungen, eigene Felder …
MatBiz.<Modul>       je Modul: Models/, Data/ (internal), Business/ (öffentliche Dienste, sprechen nur DTOs)
MatBiz.Web           Razor-Klassenbibliothek: Areas/<Modul>/Pages und Api/<Modul>; kennt nur Business und Contracts
MatBiz               Host: Program, Konten, Sitzungen, MatPlatform-Kopie, Verbindungen, Sicherung, PWA
```

- `DbContext`, Entitäten und Migrationen eines Moduls sind **`internal`**. Seiten und API können sie nicht sehen. Ein Dienst gibt nie
  `IQueryable` oder eine Entität heraus, immer DTOs aus `MatBiz.Contracts`.
- Seiten und API rufen dieselben Dienste. Was die Weboberfläche kann, kann die API, und damit der Desktop-Client.
- Unterhalb der Seiten gibt es kein `HttpContext`. Wer handelt, sagt `IBizHost` (`Actor`: Person, Firma, Rechte, Sprache, Uhr).
  Damit lässt sich `MatBiz.Web` später unverändert als Modul in MatCloud einhängen.
- `MatBiz.Domain` und `MatBiz.Contracts` werden als NuGet-Pakete veröffentlicht (GitHub Packages, `MatDesign/docs/DOMAIN-PACKAGES.md`).
  Der Desktop-Client bindet sie ein, niemand kopiert Logik. `MatBiz.Domain` hängt an nichts außer reinen Domain-Paketen
  (`MatBill.Domain` 1.0.0, unverändert genutzt; neue Regeln entstehen in `MatBiz.Domain`, nicht im Repo MatBill).
- `MatBiz.Kernel` kennt kein ASP.NET Core, darf aber die Abstraktionen `Microsoft.Extensions.Hosting.Abstractions`,
  `Microsoft.Extensions.Http` und `Microsoft.AspNetCore.DataProtection.Abstractions` nutzen; der Host registriert die Umsetzungen.
- Gemeinsame Typen, die viele Pakete brauchen, legt F-02 in `MatBiz.Contracts` an: `Records/RecordRef`, `Lists/PageQuery`,
  `Lists/PageResult<T>`. Die Typen des Manifests (Ereignis-, Einstellungs-, Nummernkreis-, Menü-, Datensatz-Definitionen) legt K-05 an;
  spätere Pakete fügen nur Verhalten hinzu.
- Texte liegen in `src/MatBiz.Web/Resources/Texts/<datei>.de.json` und `.en.json` (Schlüssel beginnen mit dem Dateinamen), die des
  Hosts in `src/MatBiz/Resources/Texts/host.*.json`.
- `MatBiz.Web` bindet die Modulprojekte per Muster ein (`src/Modules/**/*.csproj`); ein neues Modul ändert keine Liste im Code.
- Architekturtests (Paket F-04) brechen den Build, wenn `MatBiz.Web` EF Core oder einen `Data`-Namensraum benutzt, wenn ein Modul ein
  anderes Modul referenziert oder wenn ein Text nicht in beiden Sprachen vorliegt.

## 4. Module

### 4.1 Manifest

Ein Modul ist ein Projekt `src/Modules/MatBiz.<Name>` mit einer Klasse, die `IBizModule` umsetzt, und einem Bereich in `MatBiz.Web`.
Seine Id ist zugleich Razor-Area, API-Segment (`/api/apps/v1/<id>`), Schema und Präfix von Rechten und Ereignissen.

Das Manifest erklärt als Daten:

| Feld | Bedeutung |
|---|---|
| `Id`, Name, Beschreibung, Symbol | Texte als Schlüssel im Textkatalog (de, en) |
| `Tier` | `Core` (in jeder Branche vorgeschlagen) oder `Extension` (aus, bis jemand einschaltet) |
| `Area` | Bereich im Menü: Verkauf, Ware, Finanzen, Betrieb |
| `Requires` | Module, ohne die es nicht läuft (wird beim Schalten in beide Richtungen geprüft) |
| `Uses` | Module, die es nutzt, wenn sie an sind (sonst blendet es die Funktion aus) |
| Rechte, Menü, Einstellungen, Nummernkreise | wie in Generation 2 deklariert, nichts davon im Code der Plattform; Rechte heißen `modul.recht`, klein, ohne Bindestrich, höchstens 64 Zeichen (der Plattform-Vertrag bekommt sie mit `-` statt `.`) |
| Belegarten, Ereignisse, Kacheln, Suche | Beiträge zu Belegkern, Ereigniskatalog, Startseite „Heute", globaler Suche |
| `Features` | Namen, die der Client in `GET me` sieht |

Der Kern hat ein eigenes Manifest mit der Id `kernel` (Rechte `kernel.*`, Ereignisse `kernel.*`). Die Klasse eines Moduls ist öffentlich,
damit sie als Typargument taugt (`IModuleSettings<TModule>`).

Es gibt keine Plugins von Dritten, keinen Marktplatz und keine Lizenzen. Das kommt erst in Frage, wenn der Kern im Einsatz ist.

### 4.2 Schalten

Der Zustand liegt je Firma in `kernel.ModuleState`. Ein ausgeschaltetes Modul ist überall weg: Menü, Seiten (404), API
(404 `module_off`), Rechte, Kacheln, Suche, `features` für den Client und Plattform-Manifest. **Die Daten bleiben** (Aufbewahrungspflicht);
Einschalten bringt sie zurück. Ereignis-Handler eines ausgeschalteten Moduls laufen nicht; beim Einschalten holt `OnEnabledAsync` nach,
was das Modul braucht.

Nicht schaltbar ist nur der Kern selbst (Abschnitt 5). Ein Kernmodul wie „Lager" lässt sich ausschalten, solange kein eingeschaltetes
Modul es in `Requires` führt.

### 4.3 Wie Module miteinander reden

1. **Lese-Verträge** in `MatBiz.Contracts` (z. B. `IContactReader`, `IItemReader`, `IStockReader`): das besitzende Modul setzt sie um, andere
   fragen darüber. Ist das Modul aus, liefert der Kern eine leere Umsetzung, und der Aufrufer blendet die Funktion aus. Das ersetzt
   die vervielfachten Lesemodelle (`CustomerRef`, `ProductRef` …) und das „Einlesen" aus Generation 2.
2. **Ereignisse** über die Outbox für Reaktionen: ein bestätigter Auftrag reserviert im Lager, eine ausgestellte Rechnung landet in den
   Kennzahlen. Zustellung mindestens einmal, Handler idempotent, derselbe Umschlag wie bisher, Webhooks mit HMAC.
3. **Schreib-Verträge** in `MatBiz.Contracts`, wo ein Modul im Auftrag eines anderen etwas buchen muss, immer mit einem Schlüssel, der
   eine Wiederholung erkennt: `IStockBooking` (Lager, W-01), `IPaymentBooking` (Zahlungen, V-10), `IPriceSource` (Preisfindung,
   V-05). Ist das besitzende Modul aus, gibt es keine Umsetzung, und der Aufrufer bietet die Funktion nicht an.
4. **Erweiterungspunkte der Oberfläche**: Aktionen und Reiter auf dem Datensatz eines anderen Moduls (`IRecordActions`, `IRecordTabs`),
   Zusatzfelder an Belegpositionen (`ILineExtension`, geprüft beim Speichern und beim Ausstellen), Kacheln (`ITile`, K-18), Karten auf
   „Verbindungen" (`IConnectionCard`, C-04).

Beispiel für den Schnitt: Der Zahlungsstand einer Rechnung gehört dem Modul `payments`. Es führt die offenen Posten aus den Ereignissen der
Rechnungen und meldet `payments.item.changed`; ein Handler im Modul `invoicing` übernimmt den Stand in die Rechnung.

Kein Modul liest das Schema eines anderen, es gibt keine Fremdschlüssel über Schemas hinweg. Belege kopieren, was sie brauchen
(Anschrift, Artikeltext, Preis, Steuerfall), als Momentaufnahme.

### 4.4 Katalog

**Kern (nicht schaltbar):** Firmen, Konten und Rechte, Modulregister und Branchen, Belegkern, Steuer-Engine, Nummernkreise, Einstellungen,
eigene Felder und Wertelisten, Audit, Suche, Dateien, Benachrichtigungen, Mail, Sicherung, Verbindungen, Client-API.

**Kernmodule (Tier `Core`):**

| Id | Name | Braucht |
|---|---|---|
| `contacts` | Kontakte (Kunden, Lieferanten, Personen) | – |
| `items` | Artikel & Leistungen | – |
| `sales` | Angebote & Aufträge | contacts, items |
| `invoicing` | Rechnungen (E-Rechnung, Gutschriften) | contacts |
| `payments` | Zahlungen & Mahnwesen | invoicing |
| `tax` | Steuer (Sätze, Voranmeldung, DATEV, GoBD) | invoicing |
| `stock` | Lager & Bestand | items |
| `purchasing` | Einkauf (Bestellungen, Wareneingang, Eingangsrechnungen) | contacts, items |
| `reports` | Auswertungen | – |
| `documents` | Dokumente (oder MatPaper verbinden, V-13) | – |

**Erweiterungen (Tier `Extension`):** `channels` Vertriebskanäle · `used` Gebrauchtware (§ 25a) · `tracking` Serien & Chargen ·
`subscriptions` Abos · `projects` Projekte & Zeiten · `bank` Bank · `site` Aufmaß & Baustellen · `production` Produktion ·
`service` Service & Wartung · `pos` Kasse · `accounting` Buchhaltung · `rental` Vermietung · `staff` Personal ·
`automation` Automatisierung · `pricelists` Preislisten & Großhandel · `assistant` Assistent (MatAi).

### 4.5 Branchen

Eine Branche ist eine Datei `src/MatBiz.Kernel/Editions/<id>.json`: Module (an/empfohlen), Begriffe (z. B. „Kunden" → „Gäste"),
Reihenfolge und Namen der Bereiche im Menü (z. B. „Betrieb" heißt im Handwerk „Baustellen"), eigene Felder, Wertelisten, Nummernmuster,
Belegvorlagen, Kacheln der Startseite, Vorgaben zur Steuer (über Einstellungen) und eine Beispielfirma für `--demo`. Jedes Paket, das einen
dieser Teile besitzt, meldet einen `IEditionStep` an (K-08, K-18, V-07, S-01); den Typ legt K-05 an, ausgeführt werden die Schritte von
K-06.

Die Branche wird gewählt, **wenn eine Firma entsteht** (Ersteinrichtung oder „Firma anlegen", K-22); vorher hat die Firma keine Module.
Die Branche schaltet ihre Module ein, „Eigene Auswahl" alle Kernmodule. Später erneut anwenden ist ein **Vorschlag**: Es schaltet ein und
legt an, es schaltet nie aus und löscht nie. Die ersten Branchen: Handel, Dienstleistung, Handwerk; danach Produktion, Gastronomie,
Großhandel.

## 5. Kern

### 5.1 Daten

- Ein Schema, ein `DbContext` (abgeleitet von der öffentlichen Basisklasse `BizDbContext`) und eine Migrationshistorie je Modul, alle in
  einer Datenbank; Migrationen laufen beim Start. Der Host kann den Schemas ein Präfix geben (für MatCloud später `matbiz_`).
- Jede Tabelle: `Id` (bigint), `AppId` (uuid, die Id nach außen), `CompanyId`, `Revision` (bigint, +1 je Änderung), Audit-Spalten,
  `UpdateState` (Soft-Delete). Tabellen PascalCase im Singular, Enums als Text.
- `BizDbContext` erledigt in `SaveChanges`: Firmenfilter und Schreibschutz über Firmengrenzen, Audit (K-01 sammelt über `IAuditSink`,
  K-14 besitzt die Tabelle), Revision, Eintrag im Änderungsprotokoll `kernel.ChangeLog` (die eine Reihe, aus der `GET changes` liest; mit
  der Transaktionsnummer, damit spät bestätigte Transaktionen nicht übersprungen werden) und die Outbox, alles in derselben Transaktion.
- **Firmen (Mandanten)** sind erstklassig: eine Instanz kann mehrere Firmen führen; Module, Branche, Nummernkreise, Stammdaten und Rechte
  hängen an der Firma.
- Einstellungen liegen in der Datenbank (global und je Firma), Geheimnisse verschlüsselt (Data Protection). Im Volume `/data` liegen
  nur Schlüssel, Dateien, Sicherungen und die Verbindungsdaten der Plattform.

### 5.2 Belegkern

Angebot, Auftrag, Lieferschein, Rechnung, Gutschrift, Bestellung und Eingangsrechnung sind **Belegarten auf einem gemeinsamen Belegkern**
(Regeln in `MatBiz.Domain`, Ablage im Kern). Ein Modul meldet seine Belegarten an und liefert Zustände, Übergänge und Seiten.

Der Belegkern garantiert:

- Positionen netto oder brutto, Rabatt je Position und je Beleg, Skonto; Steuer je Satz **einmal** auf die Summe gerundet.
- Momentaufnahme von Kontakt, Anschriften, Artikeltext, Preis und Steuerfall.
- **Festschreiben:** Bei steuerlichen Belegen (Rechnung, Rechnungskorrektur) entsteht die Nummer beim Ausstellen in derselben
  Transaktion, lückenlos je Nummernkreis. Angebote und Aufträge dürfen ihre Nummer schon beim Anlegen bekommen (`NumberAt` je Belegart).
  Nach dem Ausstellen ändert sich der Beleg nie, nur Zustandsfelder (bezahlt, versendet); korrigiert wird durch einen Gegenbeleg. Das
  gespeicherte PDF und die E-Rechnung (XML) bleiben, der Beleg trägt einen Hash.
- **Belegkette:** Vorgänger und Nachfolger (Angebot → Auftrag → Lieferschein → Rechnung → Zahlung), auch in Teilen.
- Eine Darstellung für alle: PDF (QuestPDF, DIN 5008) und E-Rechnung (ZUGFeRD und XRechnung, EN 16931) aus demselben Belegmodell.

`MatBill.Domain` (Summen, Beträge, Nummernmuster, Wiederholung) wird unverändert als Paket genutzt; Rabatte, Bruttomodus, Steuerfälle und
Skonto entstehen in `MatBiz.Domain`. PDF und E-Rechnung baut MatBiz nach dem Vorbild von MatBill selbst (V-07, V-08); ein gemeinsames Paket
mit MatBill ist ein späterer Schritt (README, Entscheidung 2).

### 5.3 Steuer

Die Steuer-Engine in `MatBiz.Domain` kennt ein Länderprofil (zuerst DE; AT und CH sind im Modell vorgesehen), Steuersätze mit
Gültigkeitszeitraum, **Satzklassen** (Regelsatz, ermäßigt, null) und **Steuerfälle** als Daten: steuerpflichtig, steuerfrei,
Kleinunternehmer (§ 19), Steuerschuld des Empfängers (§ 13b), innergemeinschaftliche Lieferung, sonstige Leistung im EU-Ausland, Ausfuhr,
Differenzbesteuerung (§ 25a), Fernverkauf (OSS), nicht steuerbar, und die Fälle der Eingangsseite (Vorsteuer, innergemeinschaftlicher
Erwerb, § 13b als Empfänger). Steuerfall und Satzklasse bestimmen zusammen Satz, Pflichthinweis auf dem Beleg, Kategorie-Code der
E-Rechnung (S, Z, E, AE, K, G, O), Kennzahl der Voranmeldung und DATEV-Schlüssel. Kein Modul rechnet Steuer selbst. Die Tabellen prüft vor
M3 eine Steuerberatung (S-04).

### 5.4 Konten, Rechte, Anmeldung

- Konto = E-Mail (`Matthix.Apps/docs/LOGIN.md`), lokale Konten mit TOTP, optional MatIdentity (OIDC, Back-Channel-Logout). Alles
  hinter einer Naht (`IAccounts`), damit MatAccounts aus MatPlatform 3.0 es später ersetzen kann.
- Rechte deklariert das Modul; Rollen je Firma; Zuteilung über MatIdentity, wenn verbunden (`MatAccess`), sonst in MatBiz selbst.
  MatIdentity kennt MatBiz nur als eine App: Was es zuteilt, gilt in jeder Firma, der die Person angehört. Eine Person, die über MatIdentity
  neu kommt, wird bei genau einer Firma dort Mitglied mit der Standardrolle, bei mehreren in keiner (Hinweisseite).
- Ohne Recht antwortet MatBiz mit 403, ein ausgeschaltetes Modul mit 404 (`module_off`).
- Geräte (Desktop, später Mobile) melden sich im Browser an: `POST device/start`, `POST device/poll`, ein Schlüssel `mbz_…` je Gerät,
  gespeichert wird nur der Hash.

### 5.5 Client-API

`/api/apps/v1` ist die eine Tür für Clients und fremde Programme. Die Weboberfläche nutzt dieselben Dienste, nicht diese API.

- `GET me`: Person, Firmen, Rechte, eingeschaltete Module, `features`. Der Client zeigt, was dort steht.
- Die Kopfzeile `X-MatBiz-Company` wählt die Firma; ein Geräteschlüssel gehört einer Person, nicht einer Firma.
- `GET changes?since=<cursor>`: ein Strom für alle Module (`kernel.ChangeLog`), je Firma, bis 2000 Einträge, `hasMore`.
- Je Modul vollständige Endpunkte: lesen, anlegen, ändern (`PUT` mit `revision`, sonst `409` mit dem aktuellen Stand), löschen,
  Aktionen als `POST …/{appId}/actions/{action}` (welche erlaubt sind, steht im Datensatz), PDF und XML. Nummern vergibt immer der Server.
- Fehler als Problem Details mit `code`; die Geräte-Anmeldung antwortet zusätzlich mit `error` und `message`, wie es die Clients der
  Familie lesen. Ändernde Aufrufe nehmen einen `Idempotency-Key`; `POST` darf die `id` selbst wählen, eine Wiederholung bekommt den
  vorhandenen Datensatz.
- OpenAPI unter `/openapi/v1.json`; ein Vertragstest vergleicht mit `tests/contracts` (v1 wird nur erweitert).
- Daneben der Mat-Plattform-Vertrag (`/api`, `/api/health`, `/api/state`, `/api/configure`, `/api/actions`, `/api/connections` …).

## 6. Oberfläche im Web

MatUi-Regeln gelten unverändert: Liste und eigene Seite statt Dialog, Toolbar über jeder Liste, Pager unter der Tabelle, Knöpfe unter
dem Formular, Auswahl als Tönung, Satzschreibung, keine Inline-Styles, Prüfung bei 390 px. Die Suche in der Kopfzeile ist eine Suche,
keine Befehlspalette. Die Shell folgt MatUi auch dort, wo die Mockups abweichen: „Neu" als Symbolknopf (SHELL-17), der Personenblock
unten im Menü (SHELL-03).

Die Seiten der Verwaltung liegen unter der Adresse `/Settings/…` (Nummernkreise, Ereignisse, Webhooks, Audit, Felder, Wertelisten,
Module, Verbindungen unter `/Settings/Connections`; in `MatBiz.Web`, Konten und Sicherung im Host, weil ihre Dienste dem Host gehören).
Seiten für die ganze Installation verlangen die Verwaltungsrolle, Seiten je Firma ihr Recht; sonst 403.

Ein ERP braucht vier Bausteine, die MatUi noch nicht hat. Sie entstehen in MatDesign (Pakete U-01 bis U-04), nicht in `app.css`:

| Baustein | Wofür | Anmerkung |
|---|---|---|
| `mat-chart` | Balken, Linie, Ring als SVG | in MatFramework schon beschlossen |
| `mat-lines` | entfällt | Entscheidung des Inhabers (22.12.2026): Positionen werden nicht in der Tabelle bearbeitet, `LIST-01` gilt ohne Ausnahme; jede Position hat ihre eigene Seite (V-05, D-06) |
| `mat-split` | Liste links, Vorschau rechts; dazu Druck-CSS | Bearbeiten bleibt eine eigene Seite |
| `mat-views` | gespeicherte Ansichten, Spaltenwahl | |

Bis ein Baustein da ist, nimmt die Seite, was MatUi hat (`mat-stat`, `mat-meter`, Tabelle mit eigener Detailseite).

Die Mockups in [mockups/](mockups/) zeichnen diese Bausteine schon; ihre Klassen (`mk-…`) sind Zeichnung, keine MatUi-Klassen.

## 7. Desktop-Client

`MatBizDesktop` entsteht aus dem Gerüst von MatBillDesktop ([research/05](research/05-desktop-clients.md)): zwei Projekte (`MatBiz` für
die Oberfläche, `MatBiz.Core` für Geschäftslogik, Abgleich und Cache), MatDesktop als Kopie, eigenes Setup, Update-Kanäle, SelfTest,
Snapshot-Bilder, Tests mit Avalonia.Headless und einem `FakeMatBiz`.

- **Client des Servers.** Lager, Nummern und mehrere Benutzer brauchen eine Stelle, die entscheidet. Eine Bibliothek im Ordner oder auf dem
  NAS wie bei MatBill gibt es für das ERP nicht. Verbindungsarten: „Server" und später „MatCloud" (MatBiz als Modul in MatCloud).
- **Die Seitenleiste kommt vom Server.** `GET me` nennt Module und Features; ein ausgeschaltetes Modul hat im Client keinen Eintrag. Ein
  Modul ohne eigene Client-Seite öffnet seine Seite auf dem Server im Browser.
- Listen im Client haben Auswahlfelder in der Werkzeugleiste (neue Regel DESK-12, U-05) statt Filter-Dialoge wie im Web.
- MatDesktop wird in beide Projekte kopiert: die Oberfläche in `MatBiz`, Geräte-Anmeldung und Schlüsselablage in `MatBiz.Core`
  (`matdesktop-copy.js --client`, U-07).
- **Abgleich:** lokaler Cache (SQLite) über `GET changes`, damit Listen sofort da sind und die Daten auch ohne Netz lesbar bleiben.
  Schreiben geht online; Entwürfe ohne Netz kommen als eigener Schritt (D-09). Nichts, was eine Nummer vergibt oder Bestand bucht,
  passiert ohne den Server.
- **Was der Client besser kann als der Browser:** Positionen per Scanner und Tastatur auf der Positionsseite erfassen, drucken ohne Dialog, Etiketten, Scanner,
  mehrere Fenster, Hinweise in der Taskleiste, ein Ordner, der Eingangsrechnungen annimmt.
- Gemeinsame Bausteine (Seitenrahmen, Tabelle, Formularfelder, Navigation mit Gruppen, Liste mit Detail, Geräte-Anmeldung) wandern nach
  MatDesktop (U-05 bis U-07), bevor MatBiz sie für zehn Module vervielfacht.

## 8. MatCloud

„An MatCloud anbindbar" hat drei Stufen ([research/04](research/04-matcloud.md)):

1. **Verbinden (Server):** `AddMatCloudConnection` mit App-ID `matbiz`, einmal je Installation: Alle Firmen teilen Konto, Mail-Grenze und
   Speicher; Verbinden und Trennen braucht ein Recht für die ganze Installation. Danach gehen Mails über MatCloud, wenn kein eigener Mailserver da
   ist (Reihenfolge MatSMTP, eigenes SMTP, MatCloud), und Sicherungen verschlüsselt nach MatCloud. Die Seite heißt „Verbindungen", die
   Wörter sind fest: „Mit MatCloud verbinden", „Prüfen", „Trennen".
2. **Geräte:** Der Desktop-Client meldet sich mit App-ID `biz` an (auch still aus MatLauncher) und findet darüber seinen Server (D-11).
3. **MatBiz in MatCloud:** `MatBiz.CloudModule` hängt `MatBiz.Web` als Modul in MatCloud ein, mit eigenem Schema und dem Speicher des
   Kontos. Das ist ein eigener, später Schritt (X-01); die Naht `IBizHost` ist vom ersten Tag an da, damit er kein Umbau wird.

MatBiz läuft vollständig ohne MatCloud, ohne MatIdentity und ohne Mattiverse.

## 9. Nachbarn statt Nachbau

| Aufgabe | Wer | Wie |
|---|---|---|
| Anmeldung, Personen | MatIdentity | `identity.oidc`, `people.scim` |
| Mail | MatSMTP, eigenes SMTP, MatCloud | `mail.smtp`, `MatCloudConnection` |
| KI | MatAi | `ai.openai`; immer nur Vorschlag, ein Mensch bestätigt |
| Dokumente | MatPaper, sonst eigenes Modul `documents` | API von MatPaper mit Schlüssel |
| Aufgaben | MatDo, sonst „Zu erledigen" im Kern | API von MatDo |
| Eingehende E-Rechnungen | eigener Leser (ZUGFeRD-csharp), optional InvoiceMesh | |
| Rechnungslogik | `MatBill.Domain` und das gemeinsame Belegpaket | NuGet, feste Version |

Jede Bindung ist freiwillig und von Hand eintragbar; MatBiz kennt keine einzelne App im Code.

## 10. Was aus Generation 2 mitkommt

Übernommen wird mit seinen Tests, nicht neu erfunden ([research/01](research/01-matbiz-generation-2.md), Abschnitt 6): Konventionen von
`ModuleDbContext`, Outbox und Webhooks, Regeln für Rechnungen und Nummern, Steuer je Satz, DATEV-Export, Lagerjournal mit atomarem
Bestand, Preisstaffeln, eigene Felder und Wertelisten, CSV-Import und -Export, Sicherung auf das NAS, Vertragstests, Vertriebskanäle
samt Browser-Erweiterung, Anmeldung mit TOTP. Nicht übernommen: Razor-Seiten mit `DbContext`, Lesemodelle je Modul, Plugins,
die Konfiguration als JSON-Datei.

## 11. Regeln für jede Änderung

- Texte der Oberfläche deutsch und englisch im Textkatalog; Code und Kommentare englisch; Doku deutsch.
- Jede Regel hat einen Test. Ein Modul ist fertig, wenn Seiten, API, Rechte, Ereignisse, Texte, Tests und ein Durchlauf von Ende zu Ende
  stehen.
- Getestet wird gegen ein eigenes PostgreSQL (`MATBIZ_TEST_DB`), nicht gegen Docker Desktop auf dem Entwicklungsrechner.
- Playwright nur mit der eigenen Headless-Shell, nie Edge oder Chrome.
- Commits unter dem Namen des Inhabers, ohne Zusatzzeilen.
