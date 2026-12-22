---
id: C-04
title: Mit MatCloud verbinden, Seite „Verbindungen"
phase: C
lane: server
repo: MatBiz
size: M
depends: [C-03, K-09]
status: fertig
---

# C-04 · Mit MatCloud verbinden, Seite „Verbindungen"

## Ziel

Ein Administrator verbindet die Installation mit einem Konto in MatCloud: Adresse eingeben, Code im Browser bestätigen, fertig. Die Seite
„Verbindungen" zeigt jede Anbindung als Karte mit Zustand und den festen Wörtern („Mit MatCloud verbinden", „Prüfen", „Neu verbinden",
„Trennen"). Dieses Paket baut die Seite, den Vertrag für die Karten und die Karte MatCloud samt der Zustände „Verbindung verloren" (401)
und „in MatCloud ausgeschaltet" (403). Was über die Verbindung läuft (Mail, Sicherungen), kommt mit C-05.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 5.1, 8 und 9; Mockup `docs/rebuild/mockups/07-verbindungen.html`;
  `docs/rebuild/research/04-matcloud.md`, Abschnitte 2 und 4.
- Repo `MatDesign`, Stand `origin/dev`: `src/MatPlatform/MatCloudConnection.cs` (`MatCloudOptions`, `MatCloudState`, `MatCloudStatus`,
  `MatCloudException`, `AddMatCloudConnection`), `docs/PLATFORM.md` („The Connections area", „Connected to MatCloud"), `docs/CLOUD.md`
  Abschnitt 4. In MatBiz liegt die Kopie nach F-05 im Host (prüfen: `src/MatBiz/MatPlatform/MatCloudConnection.cs`).
- Repo `MatBill`, Stand `origin/dev` (Vorlage, wird übernommen): `src/MatBill/Pages/Admin/MatCloud.cshtml` und `.cshtml.cs` (Ablauf
  Verbinden, Code, Abfragen, Abbrechen, Trennen), `src/MatBill/Program.cs` (Aufruf `AddMatCloudConnection`),
  `src/MatBill/Resources/Texts/Admin.json` (Schlüssel `Admin.MatCloud.*`), `tests/MatBill.Tests/Integration/FakeMatCloud.cs`,
  `tests/MatBill.Tests/Integration/MatCloudTests.cs`, `tests/MatBill.Tests/Integration/AppFixture.cs` (Einhängen des Fakes).
- Repo `Matthix.Apps`, Stand `origin/main`: `docs/CONNECTIONS.md` (Ebenen, feste Wörter, Verben).
- Pakete F-05 (Platzhalterseite mit `<mat-connections />`), K-09 (Einstellungen), K-04 (Rechte), F-06 (Testrahmen, Ordner für Fakes).

## Umfang

1. **Naht.** `ICloudAccount` in `MatBiz.Kernel` (Ordner `Connections/`), damit Kern und Module nie einen Typ aus MatPlatform sehen und
   X-01 die Naht später anders füllen kann. Die Umsetzung `MatCloudAccount` liegt im Host (`src/MatBiz/Connections/`) und ruft
   `MatCloudConnection`. Im Host `Program.cs` eine Zeile:
   `builder.Services.AddMatCloudConnection(o => { o.App = "matbiz"; o.AppName = "MatBiz"; o.AppVersion = …; o.DataDirectory = dataDir; o.PublicUrl = … })`
   (öffentliche Adresse: Einstellung `publicUrl` des Kerns aus K-09, die Variable `MAT_PUBLIC_URL` gewinnt; Version: prüfen, Name der
   Versionsquelle aus F-02).
2. **Zustände.** `CloudState` in `MatBiz.Contracts/Connections`: `NotConnected`, `Pending`, `Connected`, `Lost`, `SwitchedOff`. Die ersten
   vier kommen aus `MatCloudState`. `SwitchedOff` entsteht in `MatCloudAccount`: Antwortet MatCloud bei „Prüfen" mit 403
   (`MatCloudException.Status == Forbidden`), bleibt der Schlüssel erhalten, und die Karte sagt, dass die App in MatCloud ausgeschaltet
   ist. Bei 401 vergisst `MatCloudConnection` den Schlüssel selbst (`Lost` mit Satz); die Karte bietet „Neu verbinden" mit der alten Adresse.
3. **Letzte Prüfung.** Ergebnis und Zeitpunkt von „Prüfen" (`CheckAsync`) liegen als Einstellungen des Kerns in der Datenbank
   (K-09: `services.AddKernelSetting(…)`, `Scope = Global`, gelesen über `IKernelSettings`: `connections.matcloud.checkedAt`,
   `connections.matcloud.checkState`, `connections.matcloud.checkMessage`), damit die Seite beim Öffnen nicht jedes Mal MatCloud fragt.
   Sie sind Zustand, keine Wahl eines Menschen: prüfen, ob K-09 eine Einstellung ohne Feld im Formular kennt; sonst bekommen sie eine
   eigene Gruppe, die `/Settings/General` nicht zeichnet. Der Geräteschlüssel bleibt, wo MatPlatform ihn ablegt:
   `/data/matplatform/matcloud.json`, geschützt mit Data Protection; er steht nie in der Datenbank, in einem Log oder in einer Antwort.
4. **Karten als Daten.** `IConnectionCard` in `MatBiz.Kernel/Connections`: `Id`, `Order`, `Task<ConnectionCardDto> DescribeAsync()` und
   optional `Task<ConnectionCardDto> CheckAsync()`. `ConnectionCardDto` in `MatBiz.Contracts/Connections`: Titel- und Textschlüssel, Symbol,
   Zustand (`Connected`, `NotConnected`, `NotSetUp`, `Problem`), Zustandstext, bis zu vier Fakten (Symbol, Text), Verweis auf die Seite der
   Anbindung, Zeitpunkt der letzten Prüfung. Karten werden über DI gefunden; `ConnectionsService.ListAsync()` sortiert sie und zählt
   „3 von 6 verbunden". So trägt jedes spätere Paket seine Karte bei, ohne diese Seite anzufassen.
5. **Seite „Verbindungen".** Die Platzhalterseite aus F-05 (`src/MatBiz.Web/Pages/Settings/Connections.cshtml`) zieht nach
   `src/MatBiz.Web/Pages/Settings/Connections/Index.cshtml` um (die Adresse `/Settings/Connections` bleibt, Unterseiten werden möglich) und
   wird zur Seite nach dem Mockup: Kopf mit Zähler und „Alle prüfen" (ruft `CheckAsync` jeder Karte, die es kann),
   darunter das Raster der Karten (`mat-grid`, `mat-card`, `mat-pill`, `mat-kv`; die Klassen `mk-…` und `cc-…` des Mockups sind Zeichnung),
   darunter `<mat-connections />` unter der Überschrift „Weitere Anbindungen" mit dem, was die Plattform nutzt und anbietet. Bei 390 px
   stehen die Karten untereinander.
6. **Seite „MatCloud"** (`Connections/MatCloud.cshtml`), eigene Seite statt Dialog, nach `MatBill/Pages/Admin/MatCloud.cshtml`:
   - nicht verbunden: Feld „Server" (Vorgabe `https://matcloud.info`), Knopf „Mit MatCloud verbinden";
   - wartend: Code groß, „MatCloud öffnen" (neuer Tab auf `VerificationUrl`), „Jetzt prüfen", „Abbrechen", Ablaufzeit; die Seite fragt
     alle drei Sekunden neu (kleines Skript in `wwwroot/js`, kein Inline-Skript wegen der CSP; prüfen: ob MatUi dafür ein Attribut hat);
   - verbunden: Konto, Adresse, Gerätename, „Verbunden seit", „Prüfen", „Trennen" (mit Rückfrage: Sicherungen in MatCloud bleiben);
   - verloren und ausgeschaltet: Hinweis mit dem Satz aus MatCloud, „Neu verbinden" beziehungsweise „Prüfen", dazu „Trennen".
   Die Seite ruft nur `ICloudAccount`, nie `MatCloudConnection`. Fehler von MatCloud (`MatCloudException.Message`, deutsch) erscheinen
   wörtlich am Feld oder als Hinweis.
7. **Karte MatCloud** (`MatCloudCard : IConnectionCard`): Zustand, Konto und Adresse, „Verbunden seit", letzte Prüfung. Die Schalter
   „Mails über MatCloud senden" und „Sicherungen nach MatCloud" sowie die Speicheranzeige des Mockups ergänzt C-05.
8. **Zugang und Menü.** Die Verbindung zu MatCloud gilt je Installation (ein Konto für alle Firmen) und verlangt deshalb ein globales
   Recht: Zugang hat wie in F-05 nur, wer `IBizHost.Actor.IsAdmin` ist (Verwalter der Installation); ein Recht je Firma reicht nicht,
   alle anderen bekommen 403. Dieselbe Prüfung steht in `MatPlatformOptions.ConnectionsAccess`. Der Eintrag „Verbindungen" im Fuß des
   Menüs ist in K-11 angemeldet (`/Settings/Connections`, Symbol `plug`,
   wie im Mockup). Verbinden und Trennen schreiben über `IAuditLog.WriteAsync` (K-14) die Einträge `connections.matcloud.connected`
   und `connections.matcloud.disconnected`; ist K-14 noch nicht zusammengeführt, ins Protokoll der Anwendung.
9. **Texte** in `Resources/Texts/connections.de.json` und `connections.en.json`; die deutschen Sätze aus `Admin.MatCloud.*` von MatBill
   (33 Schlüssel) übernehmen, „MatBill" durch „MatBiz" ersetzen und auf „du" umstellen (das Mockup duzt: „Mails und Sicherungen über
   dein Konto").
10. **Tests.** `FakeMatCloud` aus MatBill nach `tests/MatBiz.Tests/Support/` übernehmen (dort liegt `BizFactory` aus F-06) und über
    `services.AddHttpClient(MatCloudConnection.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Cloud)` einhängen
    (`HttpClientName` ist `MatPlatform.MatCloud`). Der Fake bekommt einen Schalter `AppSwitchedOff` (jede Route außer der Anmeldung
    antwortet 403 mit deutscher Meldung). Der Ende-zu-Ende-Schritt liegt in `tests/e2e/flows/` (Rahmen aus F-06).

### Dienste (Business)

- `ICloudAccount` (Kernel): `StatusAsync()`, `StartConnectAsync(server)`, `PollAsync()`, `CancelConnect()`, `DisconnectAsync()`,
  `CheckAsync()`; alle liefern `CloudStatusDto` (Zustand, Adresse, Konto, Anzeigename, Gerätename, seit, Code, Bestätigungsadresse,
  Ablauf, Meldung, zuletzt geprüft). `IsConnected` für Kerndienste, die nur wissen wollen, ob der Weg offen ist.
- `ConnectionsService` (Kernel): `ListAsync()`, `CheckAllAsync()`; liefert `ConnectionsOverviewDto` (Karten, verbunden, gesamt).
- Fehler: `BizException` (F-02) mit `code` `cloud_unreachable`, `cloud_refused`, `cloud_no_data_folder` und der Meldung von MatCloud.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Settings/Connections`, `/Settings/Connections/MatCloud` (in `src/MatBiz.Web/Pages/Settings/Connections/`; die Seiten rufen nur `ICloudAccount`, die Umsetzung liegt im Host) |
| API | keine unter `/api/apps/v1`; `GET /api/connections` des Plattform-Vertrags kommt unverändert aus MatPlatform |
| Rechte | globales Recht: Verwalter der Installation (`Actor.IsAdmin`); kein Recht je Firma |
| Einstellungen | global: `connections.matcloud.checkedAt`, `.checkState`, `.checkMessage` |
| Erweiterungspunkte | `IConnectionCard` (Karte auf der Seite „Verbindungen"), `ICloudAccount` (Naht zu MatCloud) |

## Nicht im Umfang

- App-IDs in MatCloud: C-03. Ohne veröffentlichtes C-03 weist eine echte MatCloud die Anmeldung ab; die Tests laufen gegen den Fake.
- Mail über MatCloud, Sicherungsziel MatCloud, Schalter und Speicheranzeige auf der Karte, 429 und 507: C-05.
- Karten der anderen Anbindungen: das neue Paket C-10 (MatIdentity, Mail, NAS, Geräte); MatAi C-06, MatPaper C-07 und MatDo C-08
  bringen ihre Karte selbst über `IConnectionCard` mit.
- Zustand in `/api/state`: C-01. `cloud.account` steht nicht im Plattform-Manifest (siehe Umsetzung).
- Anmeldung des Desktop-Clients mit der App-ID `biz`: D-02. MatBiz als Modul in MatCloud: X-01.

## Fertig, wenn

- [x] Test `MatBiz_signs_in_as_matbiz_on_a_server` (nach `MatBill_signs_in_as_its_own_app_on_a_server`): der Fake sieht `app = "matbiz"`
      und `platform = "server"`; nach `Approve()` ist der Zustand `Connected`, die Seite zeigt Konto und Adresse.
- [x] Test `A_device_removed_in_MatCloud_makes_the_connection_lost`: nach 401 ist der Zustand `Lost`, die Seite zeigt „Neu verbinden".
- [x] Test `An_app_switched_off_in_MatCloud_keeps_the_token_and_says_so`: 403 bei „Prüfen" ergibt `SwitchedOff`; nach dem Wiedereinschalten
      genügt „Prüfen", kein neues Verbinden.
- [x] Test `Disconnect_signs_the_device_out_and_forgets_the_token` und `An_expired_code_says_so_and_offers_to_connect_again`.
- [x] Test `The_token_is_never_in_the_database_a_page_or_an_answer` (Seite, `GET /api/connections`, Einstellungen).
- [x] Test `The_connections_page_lists_cards_from_the_registered_services` mit einer Testkarte; der Zähler stimmt.
- [x] Test `Without_any_platform_variable_the_page_says_not_connected` (kein Aufruf nach außen beim Öffnen der Seite).
- [x] Die festen Wörter stehen genau so auf der Seite: „Verbindungen", „Mit MatCloud verbinden", „Prüfen", „Neu verbinden", „Trennen";
      nirgends „ThixCloud", „Cloud" als Abschnittsname oder „Entfernen".
- [x] Ende zu Ende (Playwright, Rahmen aus F-06): Seite öffnen, „Nicht verbunden" lesen, eine unerreichbare Adresse eingeben, die Meldung
      steht am Feld; Bild bei 1440 px und 390 px ohne Querscrollen.
- [x] Texte deutsch und englisch, Architekturtests grün (kein MatPlatform-Typ in `MatBiz.Kernel`, `MatBiz.Web` oder einem Modul),
      Build ohne Warnung.

## Hinweise

- **Eine Verbindung je Installation, nicht je Firma.** `MatCloudConnection` ist ein Singleton mit einer Datei; MatCloud kennt je
  verbundener Instanz ein Konto. Führt die Installation mehrere Firmen, teilen sie sich Konto, Mail-Limit und Speicher. Deshalb darf nur
  verbinden, wer das globale Recht hat. Eine Verbindung je Firma wäre eine Änderung in MatPlatform und ist nicht Teil dieses Pakets.
- `ConnectAsync` fragt im Hintergrund weiter (`pollInBackground: true`); die Tests rufen `PollAsync` selbst, wie in MatBill.
  `MatCloudConnection.Enabled` ist falsch, wenn es keinen Datenordner gibt; die Seite sagt das und sperrt den Knopf.
- Die MatPlatform-Kopie wird nie von Hand geändert. Fehlt dort etwas (etwa ein eigener Zustand für 403), ist das ein Vorschlag an
  MatDesign. Im Mockup stehen sieben Karten; dieses Paket liefert eine (MatCloud) und den Vertrag, die übrigen kommen aus C-10, C-06,
  C-07 und C-08 und werden hier nicht mitgebaut.

## Umsetzung (22.12.2026)

- **Contracts** 0.36.0, Ordner `Connections`: `CloudState`, `CloudStatusDto`, `ConnectionState`, `ConnectionCardDto` (höchstens vier Fakten),
  `ConnectionFactDto`, `ConnectionsOverviewDto`, `ConnectionCheckDto`. `SettingDefinition.IsState` ist neu: ein Wert, den MatBiz sich selbst
  merkt. Er steht auf keinem Formular und in keiner Antwort der Einstellungen, lässt sich nicht speichern und zählt nicht zur Revision der Ebene
  (eine Prüfung ist kein Konflikt für den, der gerade das Formular offen hat).
- **Kern**, Ordner `Connections`: `ICloudAccount`, `IConnectionCard`, `ConnectionsService` (`ListAsync`, `CheckAllAsync`), `ConnectionChecks` (die
  letzte Prüfung je Anbindung). **So kommt eine Karte dazu:** `services.AddConnectionCard<T>()` und, wenn sie etwas zu prüfen hat,
  `services.AddConnectionCheck("<id>")` (erklärt `connections.<id>.checkedAt`, `.checkState`, `.checkMessage`) und `ConnectionChecks.SaveAsync`.
  `checkMessage` ist ein Textschlüssel, nie ein Satz der Gegenseite. Die Seite wird dafür nicht angefasst.
- **Host**, Ordner `Connections`: `MatCloudAccount` (die Naht), `CloudSignIn` (fragt alle drei Sekunden, auch wenn niemand auf der Seite ist, und
  schreibt „verbunden" genau einmal ins Protokoll), `CloudAddress`, `CloudAnswers`, `CloudAnswer` (der Status der letzten Antwort für den, der über
  MatPlatform gefragt hat), `MatCloudCard`; eine Zeile in `Program.cs`.
- **Was begonnen hat, läuft zu Ende:** Wer die Seite verlässt, bricht nur das Warten auf die Reihe ab (`CloudSignIn.InTurnAsync`). MatCloud gibt den
  Schlüssel genau einmal heraus, deshalb laufen Abfragen, Ablegen, Trennen und der Eintrag im Protokoll danach ohne den Abbruch der Seite, begrenzt durch
  die 10 Sekunden des Clients. Läuft ein Code ab, wird vorher noch einmal gefragt.
- **Eine laufende Anmeldung bleibt:** Ein zweiter Versuch zeigt ihren Code. Wer eine andere Adresse will, bricht zuerst ab; eine Seite, die noch den
  alten Code zeigt, öffnet sich neu (`?handler=State` nennt den gültigen).
- **Trennen ohne Bestätigung** (403, Fehler, keine Antwort): Der Schlüssel wird hier trotzdem gelöscht. Die Seite nennt das Gerät, das in MatCloud noch zu
  entfernen ist (`CloudStatusDto.LeftDevice`), und im Protokoll steht, dass es dort noch angemeldet ist. 401 gilt als abgemeldet.
- **Protokoll:** Die beiden Einträge stehen bei der Firma, in der der Administrator gerade arbeitet, und nennen weder Konto noch Adresse: Das Protokoll
  lesen auch andere als Administratoren.
- **Regeln für die eingegebene Adresse:** nur `http://` und `https://`, kein Benutzer, keine Abfrage, kein Anker, höchstens 200 Zeichen. Keine
  Weiterleitung wird verfolgt, 10 Sekunden je Frage (5 für den Aufbau), höchstens 1 MB Antwort.
- **Seiten** `/Settings/Connections` und `/Settings/Connections/MatCloud`; beide öffnen ohne Aufruf nach außen und, solange nichts verbunden ist,
  ohne Frage an die Datenbank. Seite, jeder Handler und jeder Dienst verlangen `Actor.IsAdmin`.
- **Menü:** Der Eintrag „Verbindungen" nennt jetzt die Seite `/Settings/Connections/Index` (die Adresse bleibt). Eine Seite, die in einen Ordner
  umzieht, verschwindet sonst still aus dem Menü (`IMenuPages`).
- **Ende zu Ende:** `tests/e2e/flows/46-connections.mjs` bringt eine kleine MatCloud auf 127.0.0.1 mit und geht durch alle Zustände, bei 1360 px und
  390 px (die beiden Breiten von `run.mjs`, nicht 1440 px).

Abweichungen:

- **Sätze von MatCloud erscheinen nicht wörtlich** (Umfang 6). Die Seite sagt es in eigenen Worten nach dem Status der Antwort, deutsch und
  englisch; der Text einer Ablehnung erreicht weder Seite noch Protokoll noch Ausnahme (Konto und Gerätename schon, bereinigt und auf 100 Zeichen
  gekürzt). Die Adresse tippt ein Mensch, sie kann überallhin führen, und MatPlatform hat die Sätze nur auf Deutsch.
- **Eigene Abfrage statt `pollInBackground`:** die von MatPlatform hört beim ersten Fehler auf und meldet das Ergebnis niemandem.
- `CancelConnectAsync()` statt `CancelConnect()`, weil auch sie den Zustand liefert. Zusätzlicher Code `cloud_address` (keine gültige Adresse).
- Die Karte hat **einen** Knopf zu ihrer Seite; „Prüfen" und „Trennen" stehen nur dort, oben auf der Übersicht steht „Alle prüfen".
- **`cloud.account` ist aus dem Manifest genommen** (stand seit C-01 darin), samt `platform.Consumes.Cloud` und den Variablen `MAT_CLOUD_ACCOUNT_*` in
  README und Compose-Datei: Niemand in MatBiz liest diese Bindung, `<mat-connections />` zeigte dafür aber „Nicht verbunden" und ein Formular ohne
  Wirkung, auch wenn MatBiz verbunden war. Sie kommt mit dem Paket zurück, das sie wirklich liest.
- Was MatPlatform dafür fehlt, steht im Vorschlag **P-19**.
- Die Datei `matcloud.json` liegt im Datenordner und kommt damit in jede Sicherung (K-19), geschützt mit den Schlüsseln, die auch darin liegen. **Eine
  zurückgespielte Kopie ist deshalb dasselbe Gerät:** „Trennen" oder „Neu verbinden" dort beendet die Verbindung des Originals (dessen nächste
  Prüfung sagt „Verbindung verloren", dann „Neu verbinden"). Mehr dazu in C-05.
