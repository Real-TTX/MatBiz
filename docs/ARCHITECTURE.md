# MatBiz – Architektur

Stand: 2026-10-17 · Plattform-API-Version **1.0** (`MatBiz.Sdk`, `PlatformInfo.ApiVersion`)

MatBiz ist ein modulares ERP als **modularer Monolith**: ein Container (`matbiz`, Port **2501**) und eine PostgreSQL-Datenbank. Module und Plugins
sind eigene Assemblies mit klaren Verträgen, eigener Datenhoheit (eigenes Datenbankschema, eigener `DbContext`, eigene Migrationen) und
werden über eine gemeinsame Plattform registriert. Microservices gibt es bewusst nicht: Es gibt (noch) keinen Bedarf, der den Betrieb mehrerer
Dienste rechtfertigt. Die Modulgrenzen sind so gezogen, dass ein Modul später herausgelöst werden könnte (Kommunikation nur über Verträge und Events).

## 1. Ausgangslage (Analyse)

Das Repository war leer (`MatBiz/` ohne Commit). Vorhanden und wiederverwendet wurde:

| Quelle | Was übernommen wurde |
|---|---|
| **MatDesign** (`../MatDesign`) | Das UI-Toolkit **MatUi** (CSS, Script, Icon-Sprite – kopiert, nicht verlinkt, Regel `CODE-03`), das Regelwerk (Menü links, Toolbar über Listen, Buttons positiv→negativ, Dialoge statt `confirm`, Mobile), der Plattform-Vertrag `/api` (**MatPlatform**, kopiert mit `tools/matplatform-copy.js`) |
| **NextProject** (`../NextProject`, jüngste App gleicher Bauart) | Projekt-Setup (Directory.Build.props mit Versionierung, Dockerfile, Compose dev/release, GitHub Action, `redeploy.ps1`), DB-Konventionen (PascalCase, `Id` BIGINT, Audit-Spalten, `UpdateState`, `Token`), DB-Sessions, **TOTP** mit Recovery-Codes, **Backup** (Pläne, NAS per SMB ohne OS-Mount, Retention, Verschlüsselung, Wiederherstellung), UI-Kit (Tabelle, Toolbar, Pager, Tabs, Formular-Controls) |
| **MatSplit** | Referenz für die Einbindung von MatPlatform (Definition, State, Configure, Health) |
| **Matthix.CICD** | geprüft; die Apps der Familie nutzen die GitHub-Action-Variante aus MatDesign/NextProject, die hier übernommen wurde |

Nicht übernommen: **Matbiz-old** (Juni 2026, ASP.NET Identity, Module als Ordner in einem Projekt, eigenes CSS ohne MatUi). Es erfüllt die neuen
Anforderungen (Datenhoheit pro Modul, Plugins von Drittanbietern, MatUi) nicht; die fachlichen Ideen (Vertrieb, Impersonation) bleiben als Roadmap-Punkte.

## 2. Lösungsstruktur

```
src/MatBiz.Core          Ohne Web-Typen: TOTP, Passwort-Hashing, SemVer, Backup-Retention/-Zeitplan, Event-Umschlag
src/MatBiz.Sdk           Das SDK für Module UND Plugins (Razor Class Library): Verträge (IMatBizModule, Rechte, Events, Einstellungen,
                         Navigation, Dashboard-Kacheln, Suche, Freigaben), ModuleDbContext (Audit-Spalten, Soft Delete, Mandant, Outbox),
                         UI-Kit (Tabelle, Toolbar, Pager, Tabs, Formular-Controls als Tag Helper und Partials)
src/MatBiz.Web           Host + Plattformkern: Anmeldung/TOTP/Sessions, Mandanten, Rechte, Konfiguration, Audit, Event-Bus + Webhooks,
                         REST-API v1 + OpenAPI, Modul- und Plugin-Verwaltung, Backup, Administration, MatPlatform-Vertrag (/api)
src/Modules/MatBiz.Modules.Crm   Referenzmodul CRM & Kundenverwaltung (eigenes Schema "crm")
plugins/MatBiz.Plugins.Sample    Beispiel-Plugin eines Drittanbieters (nur gegen MatBiz.Sdk gebaut, als ZIP installiert)
tests/MatBiz.Tests       Unit-, Integrations- (echtes Postgres) und Vertragstests (OpenAPI, Events)
```

Abhängigkeiten zeigen nur in eine Richtung: `Web → Sdk → Core`, `Module → Sdk`, `Plugin → Sdk`. Ein Modul kennt weder den Host noch ein anderes Modul.

## 3. Architekturentscheidungen (ADR-Kurzform)

### ADR-01 Modularer Monolith statt Microservices
Ein Prozess, eine Datenbank, mehrere Schemas. Begründung: geringe Betriebskomplexität (ein Container + Postgres), Transaktionen innerhalb eines Moduls,
einfache Backups. Die Grenzen werden technisch erzwungen (eigene Assemblies, eigene Schemas, keine Fremdschlüssel über Schemagrenzen, Kommunikation über
SDK-Verträge und Events), damit ein späteres Herauslösen möglich bleibt.

### ADR-02 Modul = Assembly mit `IMatBizModule`
Ein Modul beschreibt sich selbst: Id, Name, Version, Abhängigkeiten, Rechte, Events, Einstellungen, Menüeinträge, Dashboard-Kacheln, Suchanbieter,
Freigabe-Typen, API-Endpunkte (`/api/v1/{modul}/...`) und Razor Pages (`/m/{modul}/...`). Der Host findet eingebaute Module über die Referenz,
Plugins über das Plugin-Verzeichnis. **Ein neues Modul ändert kein bestehendes**: Projekt anlegen, im Host referenzieren (bzw. als Plugin hochladen) – fertig.
Module können pro Mandant aktiviert/deaktiviert werden; ein deaktiviertes Modul hat keine Menüeinträge, seine Seiten und API-Endpunkte antworten 404.

### ADR-03 Datenhoheit: ein Schema und ein `DbContext` pro Modul
`platform` (Kern), `crm`, … Jedes Modul hat eigene EF-Core-Migrationen und eine eigene Migrationshistorie (`<schema>.__EFMigrationsHistory`).
Beim Start migriert der Host alle aktiven Module in Abhängigkeitsreihenfolge. Konventionen (aus dem Pflichtenheft): Tabellen PascalCase,
`Id` BIGINT, `CreateDate/CreateUserId/UpdateDate/UpdateUserId` auf jedem Datensatz, `UpdateState` (0 gelöscht, 1 angelegt, 2 geändert) für Soft Delete,
`Token` (uuid) für alles, was als Schlüssel nach außen geht. Der `ModuleDbContext` des SDK füllt das automatisch.

Braucht ein Modul Daten eines anderen, liest es nie dessen Schema, sondern hält ein **Lesemodell**, das es aus dessen Events schreibt. Beispiel:
`suppliers.ProductRef` aus `products.product.created/updated/deleted` (Version 1; ein älteres, verspätetes Event ändert nichts, ein wiederholtes
schreibt dasselbe). Fremdschlüssel gibt es nur innerhalb eines Schemas; über Modulgrenzen hinweg steht nur die Id.

### ADR-04 Mandantenfähigkeit per `TenantId` (Shared Schema)
Mandantenbezogene Datensätze erben von `TenantEntity`; ein globaler Query-Filter blendet fremde Mandanten aus, beim Speichern wird die `TenantId`
gesetzt und ein Schreiben in einen fremden Mandanten verweigert. Benutzer gehören über `TenantMember` zu Mandanten; der aktive Mandant hängt an der
Session (Mandantenwechsel im Menü-Umschalter, `SHELL-15`). Eigene Datenbanken pro Mandant wären teurer im Betrieb und sind ohne konkreten Bedarf nicht gerechtfertigt.

### ADR-05 Rollen + modulare Rechte
Das Pflichtenheft verlangt ein **einfaches Rollensystem**: *Admin*, *User*, *Anonym* (Link-Freigabe). Module deklarieren feingranulare Rechte
(`crm.customers.read`, `crm.customers.write`, …) mit Standardrollen. Admin hat alles; was ein *User* darf, ist der Standard des Moduls und kann in der
Administration pro Recht geändert werden (`RolePermission`). *Anonym* ist kein Konto, sondern ein Freigabelink (`ShareLink`, Token, Ablauf, optional Passwort,
widerrufbar) auf genau eine Ressource. API-Schlüssel tragen eine explizite Rechteliste und gehören zu einem Mandanten.

### ADR-06 Anmeldung lokal, Sessions in der Datenbank, TOTP
Lokale Konten (PBKDF2-SHA512), Sperre nach 5 Fehlversuchen, Sessions als Zeile `UserSession` (Cookie trägt nur das Token), DataProtection-Schlüssel im
Volume → eine Anmeldung überlebt jeden Container-Neustart. TOTP (RFC 6238) mit QR-Code und 10 Recovery-Codes; per Einstellung für Admins oder alle Pflicht.
Optional (MatPlatform `AddMatIdentitySignIn`, `Platform/MatBizIdentityUsers.cs`): Anmeldung über MatIdentity per OIDC, wenn `MATIDENTITY_AUTHORITY` gesetzt
ist. Die Anmeldeseite leitet dann direkt weiter (lokal weiter unter `?local=1`); der Benutzer wird über `User.ExternalSubject` gefunden, sonst angelegt, die
Rolle folgt dem Claim `role` (der letzte aktive Admin wird nie herabgestuft). Ein Konto mit gleicher E-Mail wird **nicht** über die Adresse verknüpft: erst
nach seiner lokalen Anmeldung (mit zweitem Faktor, falls eingerichtet) bekommt es das `sub` (`MatIdentityPendingLink`, Audit `user.link.matidentity`).
Die Sitzung behält das ID-Token (`UserSession.IdToken`); die Abmeldung beendet sie auch bei MatIdentity.

### ADR-07 API-first: versionierte REST-API, Events, Webhooks
- REST unter `/api/v1/...`, OpenAPI unter `/openapi/v1.json`, Fehler als RFC-7807-ProblemDetails mit Korrelations-Id.
- **Rückwärtskompatibilität** wird automatisch geprüft: der Vertragstest vergleicht das erzeugte OpenAPI-Dokument mit `tests/contracts/openapi-v1.json`;
  Entfernen oder Umbenennen eines Pfads, einer Operation oder eines Antwortfelds bricht den Build, Hinzufügen nicht. Ein Bruch heißt `/api/v2`.
- Events (`crm.customer.created`, Version 1) werden in der **Outbox** des jeweiligen Moduls in derselben Transaktion wie die Daten gespeichert und vom
  Dispatcher an In-Process-Abonnenten (andere Module, Plugins) und an **Webhooks** (HMAC-SHA256-Signatur, Wiederholung mit Backoff) zugestellt.
  Der Event-Katalog ist ebenfalls Teil des Vertragstests (`tests/contracts/events.json`).
- Der Mat-Plattform-Vertrag (`/api`, `/api/health`, `/api/state`, `/api/configure`, `/api/actions`) liegt daneben und nie unter einer Version.

### ADR-08 Konfiguration: JSON, Logik: Postgres
Nach Pflichtenheft. `/data/config/app.json` (Server, Datenbank, Sicherheit, Backup – Datenbank/Server per Umgebungsvariable überschreibbar) und
`/data/config/modules/<modul>.json` (Einstellungen der Module, global und pro Mandant). Einstellungen sind deklariert (Typ, Standard, Pflicht, `showIf`),
werden serverseitig geprüft, Geheimnisse werden mit DataProtection verschlüsselt und nie zurückgegeben; jede Änderung landet im Audit-Log.

### ADR-09 Plugins: drei Arten, ein Lebenszyklus
| Art | Läuft | Kann | Isolation |
|---|---|---|---|
| **Backend/UI-Plugin** (Assembly) | im Prozess, eigener `AssemblyLoadContext` | alles, was ein Modul kann (Seiten, API, Events, Kacheln, eigenes Schema) | statische Prüfung vor der Installation (nur erlaubte Referenzen, keine P/Invoke, kein `Process`, kein `Reflection.Emit`), Hash-Prüfung bei jedem Start, Rechte nur nach Freigabe durch einen Admin, Fehler beim Laden deaktivieren nur das Plugin |
| **Integrations-Plugin** (Remote) | außerhalb (eigener Dienst) | Events per Webhook empfangen, REST-API mit eigenem API-Schlüssel aufrufen, Menüeintrag auf eigene Oberfläche | echte Sandbox: nur HTTP, nur die freigegebenen Rechte |

Lebenszyklus: **Hochladen** (ZIP mit `plugin.json`) → **Prüfen** (Manifest, SemVer-Kompatibilität `platform: ">=1.0 <2.0"`, Signatur/Hash, Referenzen,
Rechte) → **Installiert** → **Aktivieren** (Admin bestätigt die Rechte; Assembly-Plugins werden beim nächsten Start geladen – die Oberfläche bietet den
Neustart an) → **Aktualisieren** (höhere Version hochladen, die alte bleibt für ein Zurücksetzen erhalten) → **Deaktivieren** → **Deinstallieren**
(Dateien weg, optional die Daten). In-Process-Code ist in .NET nicht sicher sandboxbar (keine CAS mehr) – das ist dokumentiert: nicht vertrauenswürdige
Erweiterungen gehören als Integrations-Plugin installiert.

### ADR-9b Verträge zwischen Modulen statt Ereignissen (Ausnahme, 2026-11)
Module reden über Ereignisse. Zwei Fälle brauchen eine Antwort sofort und sind deshalb Verträge im SDK, die das besitzende Modul registriert:
`IProductImages` (die Kanäle laden die Bytes der Artikelbilder zu Shopify/eBay hoch) und `IProductCatalog` (die Kanäle legen beim Übernehmen
aus Shopify Artikel an – mit allen Regeln des Artikel-Moduls, das auch die Ereignisse schreibt). Beide antworten nur im aktiven Mandanten; ist das
Artikel-Modul aus, fehlt der Dienst, und der Aufrufer fragt nach `IEnumerable<…>`. Der Rest der Kanäle läuft über Ereignisse (Artikel als
Lesemodell, `sales.order.confirmed`, `channels.order.received`).

### ADR-10 Betrieb, Observability, Fehlerbehandlung
Strukturierte Logs (JSON in Produktion) mit Korrelations-Id je Request, Health-Checks (`/api/health`: Datenbank, Speicher, Backup-Alter, Outbox-Rückstau,
fehlgeschlagene Webhooks), optional OpenTelemetry (Traces/Metriken per OTLP, wenn `OTEL_EXPORTER_OTLP_ENDPOINT` gesetzt ist), eine Systemseite mit
den letzten Warnungen/Fehlern. Sicherheits-Header inkl. CSP `default-src 'self'` (keine Inline-Skripte/Styles), Rate-Limits auf Anmeldung und anonyme Endpunkte.

### ADR-11 UI
MatUi (MatDesign) als einziges Design: Menü links, Logo oben, Benutzer + 3-Zustands-Theme unten, Breadcrumb, Toolbar über jeder Liste (Suche, Filter,
Sortierung), Pagination direkt unter der Tabelle, Listenaktionen darunter links, CRUD = Liste + eigene Bearbeitungsseite, Buttons in einer Zeile von
positiv nach negativ mit Abstand vor *Löschen*, abhängige Felder nur bei Bedarf (`show-if`), jede Seite mobil geprüft. Alle Controls haben eine
Code-Basis im SDK (`_Table`, `_Toolbar`, `_Pager`, `mb-tabs`, `mb-input`, `mb-select`, `mb-buttons` …) und funktionieren mehrfach auf einer Seite
(jede Id wird aus der Id des Controls abgeleitet). Akzent **Türkis `#17b0a7`** mit dunkler Schrift auf Akzentflächen (AA: 7,0:1), Linkfarbe `#0a7570` (5,5:1).

## 4. Annahmen und Abweichungen vom Pflichtenheft

| Punkt | Entscheidung | Grund |
|---|---|---|
| „Services: msbi, mssql-server“ | Services `matbiz` und `postgres` (+ `pgadmin` im Dev-Stack) | Copy-&-Paste aus der msBi-Vorlage; gleichzeitig ist Postgres vorgegeben |
| Port 2501 | Web `2501` (Host und Container), Dev: pgAdmin `2502`, Postgres `12501` | Pflichtenheft |
| Sitzungen | DB-Sessions + Schlüssel im Volume | „Session bleibt nach Container-Neustart“ |
| Backup auf NAS | SMB direkt aus der App (SMBLibrary, kein OS-Mount nötig) **oder** ein beliebiges gemountetes Verzeichnis | Container läuft ohne Privilegien; SMB-Mounts bräuchten `CAP_SYS_ADMIN` |
| Datenbank-Backup | Binäres `COPY` aller Modul-Schemas in einer Repeatable-Read-Transaktion statt `pg_dump` | kein Client-Paket im Image nötig, unabhängig von der Postgres-Version, bewährt in NextProject |
| MatDesign-Registry | MatBiz ist dort noch mit Blau `#1b6ec2` und Port 8040 eingetragen | Änderung gehört ins Repo MatDesign (siehe „Offene Punkte“) |
| Lesemodelle (Lieferanten, Vertrieb) | aus den Events der besitzenden Module; was vor dem Einschalten eines Moduls geschah, liest es über `IEventReplay` nach (Knopf „einlesen“): die gespeicherten Events gehen noch einmal **nur** an seine Handler, nur im aktiven Mandanten, ohne Webhooks | Datenhoheit (ADR-03); die Outbox bewahrt verarbeitete Events auf, die Handler vertragen ein Event doppelt |
| Belege im Vertrieb | Kunde (Name, Anschrift, USt-IdNr.) und Artikel (Nummer, Text, Einheit, Preis, MwSt.) werden beim Anlegen in den Beleg kopiert; MwSt. je Satz einmal gerundet; Druck als HTML-Seite (Browser „als PDF speichern“), kein serverseitiges PDF | ein gesendetes Angebot bleibt, was es war, auch wenn sich Kunde oder Preis später ändern |
| Dateien der Dokumente | im Datenordner des Moduls (`/data/modules/documents/files`), nicht in der Datenbank; ein gelöschtes Dokument behält seine Dateien (Soft Delete), endgültiges Aufräumen ist noch offen | große Dateien gehören nicht in Postgres; die Sicherung „mit Dateien“ nimmt den Ordner mit |
| Bezüge zwischen Modulen (Aufgaben, Benachrichtigungen) | Typ + Id + Bezeichnung zum Zeitpunkt des Eintrags; den Link liefert das besitzende Modul selbst (`ModuleBuilder.RecordPage` → `IRecordLinks`), nur wenn es im Mandanten an ist | lose Kopplung; ein unbekannter Typ wird als Text gezeigt |
| Benachrichtigungen | nur in der Anwendung (Liste + Menü-Zähler); E-Mail und Push fehlen noch (SMTP-Konfiguration nötig); gelesene Hinweise werden nach N Tagen endgültig gelöscht (sie sind keine Geschäftsdaten) | erst der Kanal, der ohne weitere Infrastruktur geht |
| Wer ein Ereignis sehen darf | Administrator oder jemand mit einem `….read`-Recht des Moduls (Konvention) | Ereignisse tragen kein eigenes Recht; die Konvention gilt für alle eingebauten Module |
| Workflow-Regeln | einfache Regeln „Ereignis → Aufgabe“ mit Textvorlagen; keine Bedingungen, keine mehrstufigen Abläufe | der häufigste Fall zuerst; Bedingungen und Ketten sind der nächste Schritt (eigener Abschnitt in der Roadmap) |
| Import | legt nur **neue** Datensätze an (kein Abgleich/Update über Nummern), Zeile für Zeile; was schon importiert ist, bleibt auch wenn spätere Zeilen scheitern; höchstens 10.000 Zeilen / 10 MB je Datei, synchron | der Prüflauf zeigt vorher alle Fehler; ein Update-Import braucht pro Ziel eine eindeutige Zuordnung (nächster Schritt) |
| Lagerbestand | Journal (`StockMovement`, nie geändert) + Bestand je Artikel/Lager, atomar per `INSERT … ON CONFLICT DO UPDATE … RETURNING` fortgeschrieben; Abgänge aus abgeschlossenen Aufträgen dürfen ins Minus, Buchungen von Hand nicht; Zu- und Abgänge immer im Standardlager; keine Chargen/Seriennummern | der Lieferschein ist längst draußen, wenn der Auftrag abgeschlossen wird – der Fehlbestand muss sichtbar sein, nicht die Buchung verhindern |
| Rechnungen | Nummer erst beim Ausstellen (lückenlos, in der Reihenfolge der Ausstellung), danach unveränderlich; Storno nur ganz und nur unbezahlt per Gutschrift; keine Teil-/Abschlagsrechnungen, keine E-Rechnung (XRechnung/ZUGFeRD) und kein serverseitiges PDF | GoBD-nahe Grundregeln zuerst; die E-Rechnung ist der nächste Schritt (eigener Eintrag in der Roadmap) |
| Buchhaltung | doppelte Buchführung mit SKR03-Grundkonten; automatisch gebucht werden nur Ausgangsrechnungen, Gutschriften und Zahlungseingänge (Eingangsrechnungen, Bankabgleich, Anlagen, Abschluss/Bilanz, DATEV-Format und ELSTER fehlen); Journalnummern lückenlos per Advisory-Lock je Mandant | ein belastbarer Kern, den Steuerberater und spätere Module (Eingangsrechnungen) erweitern |
| Service & Wartung | Kunde als Name (plus CRM-Id über die API), Anlagen ohne Stückliste/Ersatzteilkatalog; Material als freie Position ohne Lagerbuchung; abgerechnet wird von Hand (das Ereignis `service.ticket.completed` trägt alle Positionen für ein späteres Rechnungs-Abo) | der Kreislauf Anlage → fällige Wartung → Auftrag → erledigt zuerst; Lager- und Rechnungskopplung sind der nächste Schritt |
| Produktion | eine Stückliste je Artikel ohne Varianten, Arbeitspläne, Maschinen oder Kapazitäten; verbraucht wird beim Abschluss die geplante Menge (kein Ausschuss, keine Teilmeldung), alles im Standardlager | der Kreislauf Stückliste → Auftrag → Lager zuerst; Planung mit Kapazitäten und Rückmeldungen ist der nächste Schritt |
| Eigene Felder | Definitionen und Wertelisten in der Plattform (je Mandant), Werte als jsonb im Datensatz des Moduls; Verweise merken Id und Namen zum Zeitpunkt der Auswahl (kein Nachziehen bei Umbenennung); Auswahl- und Ja/Nein-Felder sind Filter der Listen (jsonb @>, in allen Listen mit eigenen Feldern); gesucht wird bei Kunden, Personen, Artikeln und Lieferanten in einer berechneten Textspalte (CustomValues::text) – sie findet Texte, Zahlen und Auswahl-Schlüssel, nicht die Bezeichnungen der Werte | Datenhoheit der Module bleibt, Plugins und Webhooks sehen die Werte; Suche über eigene Felder der übrigen Datensätze und über Bezeichnungen ist der nächste Schritt |
| Personen im CRM | Die Zuordnung Person ↔ Firma ist die bisherige Tabelle der Ansprechpartner (mit Kopie der Namen, von der Person nachgeführt); der Vertrieb übernimmt Standard-Rechnungs- und Lieferadresse in Angebote und Aufträge, neue Rechnungen die Standard-Rechnungsadresse | API v1 und alle Listen blieben unverändert; die Übernahme von Rechnungs-/Lieferadresse in Belege gehört zu V7 |
| Artikelbilder | Im Datenordner des Moduls (`/data/modules/products/images`), Typ an den ersten Bytes erkannt (JPEG, PNG, WebP, GIF; nie SVG), höchstens 5 MB, ohne Verkleinerung/Vorschaubilder; ausgeliefert über die API mit den Leserechten des Artikels; gelöschte Bilder behalten ihre Datei (Wiederherstellung) | sicher und ohne Bildbibliothek; Vorschaugrößen und ein öffentlicher Shop-Zugang kommen mit E-Commerce |
| Zustellung der Ereignisse | Ein Durchlauf des Dispatchers zur Zeit (im Prozess serialisiert); mehrere Container gleichzeitig bräuchten eine Sperre in der Datenbank (`FOR UPDATE SKIP LOCKED`) | MatBiz läuft als ein Container; Handler sind ohnehin idempotent |
| Unabhängige Modul-Deployments | Eingebaute Module werden mit dem Image ausgeliefert; unabhängig deploybar sind Module/Erweiterungen als **Plugin-Paket** | ein Monolith-Image ist die einfachste deploybare Einheit |

## 5. Offene Punkte / fehlende Voraussetzungen

- **MatDesign-Registry** (`AppRegistry.cs`, `matui.apps.css`): Akzent auf `#17b0a7` (+ `on-accent #0b1020`, `accent-text #0a7570`) und Port 2501 ändern.
  Bis dahin setzt MatBiz die Farbe in `wwwroot/css/app.css` selbst.
- **GitHub**: Das Remote `Real-TTX/MatBiz` ist eingetragen; Pushen braucht eine Anmeldung an GitHub auf diesem Rechner (`gh auth login` ist nicht erfolgt).
- **Mattiverse-Katalogeintrag** (`src/Mattiverse.Core/Catalog/apps/matbiz.yml`) fehlt noch (Plattform-Vertrag, Definition of Done Punkt 5).
- **Signierte Plugins**: geprüft werden Hash (bei jedem Start), Referenzen und verbotene APIs; eine Signatur mit Zertifikat setzt eine PKI voraus.
- **Remote-Plugins**: die Ziel-Adresse von Webhooks ist frei wählbar (auch interne Adressen); wer Webhooks anlegt, ist Administrator. Eine Sperrliste
  für interne Netze wäre der nächste Schritt, falls Mandanten-Administratoren eingeführt werden.
- **Unabhängiges Deployment** eines eingebauten Moduls ist heute „neues Image“; als Plugin-Paket ist ein Modul einzeln installier-, aktualisier- und
  entfernbar.
