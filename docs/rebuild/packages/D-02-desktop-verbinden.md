---
id: D-02
title: Server verbinden, Verbindungen, Firmenwahl
phase: D
lane: desktop
repo: MatBizDesktop
size: M
depends: [D-01, K-16]
status: fertig
---

# D-02 · Server verbinden, Verbindungen, Firmenwahl

## Ziel

Der Client verbindet sich mit einem MatBiz-Server: Adresse eingeben, im Browser bestätigen, fertig. Der Schlüssel des Computers liegt
geschützt auf dem Rechner, `GET me` sagt, wer angemeldet ist und welche Firmen es gibt, und in der Titelleiste wählt man die Firma. Die
Seite „Verbindungen" benutzt vom ersten Tag an die festen Wörter der Familie. Ohne dieses Paket hat keine spätere Seite Daten.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md` (Repo MatBiz), Abschnitte 5.4, 5.5 und 7; Paket K-16 ganz (Tabelle „Schnittstellen": `device/start`,
  `device/poll`, `me`, Kopfzeile `X-MatBiz-Company`, feste Fehlercodes; Schritt 9: `MatBizClient` in `MatBiz.Contracts/Client`).
- Paket U-07 (`MatDeviceClient`, `MatTokenStore`, Schalter `--client` des Kopierwerkzeugs), falls es fertig ist.
- Matthix.Apps (`origin/main`): `docs/CONNECTIONS.md` (Ebenen 1 und 2, „Verben"), `docs/LOGIN.md` (Abschnitt „Jede App").
- MatBillDesktop (`origin/dev`, nur lesend über `git -C ../ThixBill show origin/dev:<Pfad>`):
  - `src/MatBill.Core/Sources/MatBillClient.cs` (`StartDeviceSignInAsync`, `PollDeviceSignInAsync`, `HandlerForTests`, Sätze je Fehlercode),
  - `src/MatBill.Core/Business/LibraryService.cs` (`StartMatBillSignInAsync`, `WaitForMatBillSignInAsync`, `CheckMatBillAsync`),
  - `src/MatBill.Core/Infrastructure/AppStore.cs` (Tabelle in `matbill.db`, geschütztes Geheimnis je Zeile) und `TokenStore.cs`,
  - `src/MatBill/Pages/LibraryForm.cs` (Karte mit dem Code, „Abbrechen", `SignInAsync`), `Pages/LibraryPages.cs`,
  - `src/MatBill/MainWindow.axaml.cs` (Knopf in der Mitte der Titelleiste mit Zustandspunkt und `MenuFlyout`),
  - Tests `tests/MatBill.Tests/FakeMatBill.cs`, `MatBillTests.cs`, `tests/MatBill.UiTests/LibrarySignInTests.cs`.
- Mockups `docs/rebuild/mockups/08-desktop-windows.html` (Titelleiste, Fuß der Seitenleiste) und `07-verbindungen.html` (Karte „Geräte").

## Aus der Prüfung von D-01 (22.12.2026), hier mit erledigen

- macOS: Einen Eintrag im Schlüsselbund, den MatBiz selbst anlegt, liest nur dieselbe Signatur ohne Nachfrage. Das Paket ist ad hoc
  signiert, also fragt macOS womöglich nach jedem Update. Auf dem Mac mini prüfen, bevor der erste Geräteschlüssel dort liegt.
- `SettingsPage`: Während ein Update startet, wird „Nach Updates suchen“ wieder klickbar und meldet dann fälschlich einen gescheiterten Versuch.
- `App.axaml.cs`: Darf MatBiz sich nicht selbst ersetzen, verspricht die Meldung trotzdem eine Installation; sie muss den Weg zu GitHub nennen.

## Umfang

1. **Modell und Ablage** in `src/MatBiz.Core`: `Models/Connection.cs` (`Id`, `Kind` mit dem einen Wert `Server`, `ServerUrl`, `ServerName`,
   `AccountName` = E-Mail, `CompanyId`, `State`, `CheckedAt`) und `Infrastructure/AppStore.cs` nach der Vorlage: Tabelle `Connection` in
   `matbiz.db`. Der Schlüssel `mbz_…` geht durch die Schlüsselablage (Windows: DPAPI-Wert in der Zeile, macOS: Schlüsselbund) und steht
   nie in einem Log, einer Fehlermeldung oder einem Bild.
2. **Anmeldung** in `Business/ConnectionService.cs` (statische Klasse wie in der Vorlage): Adresse prüfen (https; `http` nur für
   `localhost` und private Netze; Pfad abschneiden), dann der Ablauf aus K-16: `POST /api/apps/v1/device/start` mit
   `{ client: "matbiz-desktop", deviceName, platform: "windows" | "macos" }`, Browser mit `verificationUrl` öffnen, `POST device/poll` im
   Takt von `interval` bis `expiresIn`: 428 heißt warten, 200 liefert genau einmal `{ token, accountName }`, 400 `access_denied` und
   `expired_token` werden deutsche Sätze. Ein Schlüssel ohne Vorsilbe `mbz_` wird abgelehnt.
   - Mit U-07 in der MatDesktop-Kopie: `MatDeviceClient` (`MatDeviceClientOptions(ServerUrl, "matbiz-desktop", DeviceName)`,
     `SignInAsync(openBrowser, progress, ct)`, Gerätename aus `MatDeviceClient.DefaultDeviceName("MatBiz")`) und
     `MatTokenStore("info.schmoldt.matbiz.desktop.server")`; kopiert wird mit `--client` nach `src/MatBiz.Core/MatDesktop/` und mit
     `--no-client` nach `src/MatBiz`. Die Ausgänge `Denied`, `Expired`, `Unreachable`, `NotSupported`, `Failed` bekommen hier ihre Sätze.
   - Ohne U-07: `MatBizClient.StartDeviceAsync` und `PollDeviceAsync` aus dem Paket `MatBiz.Contracts` und `TokenStore` aus D-01. Ein
     eigener HTTP-Client für die Anmeldung entsteht in keinem Fall.
3. **`me` und Sitzung:** nach der Anmeldung `MatBizClient.MeAsync` lesen und in `Business/Session.cs` halten: `person`, `device`, `server`
   (Name, Version), `companies`, `company`, `rights`, `modules` (`id`, `name`, `area`, `icon`, `order`), `features`. `Session.Has(feature)`,
   `Session.Can(right)`, `Session.HasModule(id)` und `Session.Company` sind die einzigen Stellen, an denen spätere Seiten fragen. `me`
   wird beim Start, nach „Prüfen", nach dem Wechsel der Firma und danach alle 15 Minuten neu gelesen; `Session.Changed` meldet es.
4. **Firmenwahl:** Knopf in der Mitte der Titelleiste (`MatTitleBar.Center`): Zustandspunkt, Name der Firma fett, Pfeil nur bei mehr als
   einer Firma. Die Wahl steht in `Connection.CompanyId` und geht mit jedem Aufruf als Kopfzeile `X-MatBiz-Company: <AppId der Firma>`
   (K-16; `MatBizClient` nimmt die Firma entgegen). `rights`, `modules` und `features` gelten je Firma: Nach dem Wechsel wird `me` neu
   gelesen. Antwortet der Server `403 company_forbidden`, fällt die Wahl auf die erste Firma aus `companies`. Ohne Verbindung steht
   an der Stelle „Server verbinden".
5. **Seite „Verbindungen"** (`Pages/ConnectionsPage.cs`, `Pages/ConnectionForm.cs`) nach `LibraryPages`/`LibraryForm`, als Eintrag unten
   in der Seitenleiste über „Einstellungen". Liste der Verbindungen (Name des Servers, Adresse, E-Mail, Zustand, „Geprüft heute 08:02")
   und ein Formular mit dem Feld „Adresse", dem Knopf „Anmelden im Browser", der Karte „Dein Code" mit „Abbrechen" und den Knöpfen
   „Prüfen", „Neu verbinden", „Trennen". Mehrere Verbindungen sind erlaubt, genau eine ist offen. Die Startseite bekommt „Server verbinden".
6. **Zustände:** `Connected`; `Lost` (der Server antwortet `401 unauthorized`: Das Gerät wurde dort getrennt oder das Konto gesperrt;
   Text „Dieser Computer ist am Server nicht mehr angemeldet.", Knopf „Neu verbinden"); `Refused` (404 auf `device/start`: „Dieser Server
   kennt die Anmeldung im Browser noch nicht."). „Nicht erreichbar" als eigener Zustand mit Lesen aus dem Cache kommt in D-03; hier
   erscheint der Netzfehler als Satz am Feld „Adresse".
7. **„Trennen"** fragt mit `ConfirmDialog` und löscht dann Schlüssel und Zeile auf diesem Computer. Die Daten am Server bleiben. K-16
   nennt keinen Aufruf, mit dem sich ein Gerät selbst abmeldet (prüfen: K-16 und `docs/API.md` des Servers); gibt es ihn nicht, sagt
   der Dialog: „Am Server bleibt dieser Computer unter ‚Verbundene Geräte' stehen, bis du ihn dort trennst.", mit einem Knopf, der
   `<Server>/Account/Devices` im Browser öffnet.
8. **`FakeMatBiz`** in `tests/MatBiz.Tests/FakeMatBiz.cs` nach `FakeMatBill` (ein `HttpMessageHandler`): `Key = "mbz_test"`, `Approve()`,
   `Deny()`, `Expire()`, `RemoveDevice()` (ab dann 401), `Calls`, `LastSignIn`, `LastCompanyHeader`, eine einstellbare `me`-Antwort je
   Firma mit „Klangwerk HiFi GmbH" und einer zweiten Firma, Fehler als Problem Details mit `code`. In `MatBiz.UiTests` wird die Datei
   verlinkt (`<Compile Include … Link>`), wie die Vorlage es tut. Spätere Pakete erweitern diese eine Klasse um ihre Endpunkte.
9. **Beispieldaten** in `src/MatBiz.Core/Business/SampleCompany.cs` (Rolle von `SampleLibrary` der Vorlage): die `me`-Antwort der Firma
   Klangwerk HiFi GmbH, später die Datensätze der Module. `FakeMatBiz` antwortet damit; `Snapshot` und `SelfTest` öffnen daraus eine
   Sitzung ohne HTTP (`Session.OpenSample()`), weil die Testklasse im Programm nicht zur Verfügung steht.
10. `SelfTest`: neuer Punkt „MatBiz client API (JSON, sign-in in the browser)". `Snapshot`: Bilder `connections`, `connection-sign-in`
    (Karte mit Code `WXYZ-1234`) und das Hauptfenster mit der Firma in der Titelleiste, je hell und dunkel.

### Dienste (Business)

- `ConnectionService`: `List()`, `Current`, `StartSignInAsync(serverUrl)`, `WaitForSignInAsync(serverUrl, start)`, `SaveAsync(input)`,
  `CheckAsync(id)`, `ReconnectAsync(id)`, `DisconnectAsync(id)`, `OpenAsync(id)`, `ChooseCompanyAsync(companyId)`; Ereignis `Changed`.
- `Session`: `Me`, `Company`, `Client` (der eine `MatBizClient` der offenen Verbindung), `Has(feature)`, `Can(right)`, `HasModule(id)`,
  `RefreshAsync()`; Ereignis `Changed`.
- Fehler, die ein Mensch beheben kann, sind `BusinessException(message, field)` mit dem Feld `ServerUrl`; die Oberfläche zeigt sie über
  `PageActions.RunAsync` am Feld.

### Schnittstellen

| | |
|---|---|
| Seiten | „Verbindungen" (Liste), Formular einer Verbindung, Firmenwahl in der Titelleiste |
| API (genutzt) | `POST /api/apps/v1/device/start`, `POST /api/apps/v1/device/poll`, `GET /api/apps/v1/me` |
| Kopfzeilen | `Authorization: Bearer mbz_…`, `X-MatBiz-Company`, `User-Agent: MatBiz/<Buildnummer> (windows\|macos)` |
| Feste Wörter | Verbindungen · Server · Server verbinden · Anmelden im Browser · Prüfen · Neu verbinden · Trennen · E-Mail |

## Nicht im Umfang

- Server-Seite der Anmeldung, Bestätigungsseite `/Account/Devices/Link`, Geräteliste `/Account/Devices`, `MatBizClient` selbst: K-16.
- `MatDeviceClient` und `MatTokenStore` in MatDesktop: U-07. Ohne U-07 bleibt der Code hier; die Umstellung ist dann ein Vorschlag.
- Cache, Abgleich, Zustand „ohne Netz": D-03. Seitenleiste aus den Modulen: D-04.
- Verbindungsart „MatCloud" (MatBiz als Modul in MatCloud): X-01. Anmeldung des Clients an MatCloud mit der App-ID `biz` (C-03 legt
  die Id an) samt stiller Übergabe aus MatLauncher: D-11; die Seite zeigt hier nur die Art „Server", D-11 ergänzt den Abschnitt „MatCloud".
- Anmeldung über MatIdentity geschieht im Browser auf dem Server (C-02); der Client merkt davon nichts.

## Fertig, wenn

- [ ] `ConnectionTests.This_computer_signs_in_in_the_browser_and_gets_its_own_key` (nach dem gleichnamigen Test der Vorlage): Start, Code,
      Bestätigung im `FakeMatBiz`, Schlüssel gespeichert, `me` gelesen.
- [ ] `ConnectionTests.A_denied_or_expired_sign_in_and_an_old_server_are_told_in_german` (nach dem Test der Vorlage zu `denied`).
- [ ] `ConnectionTests.The_key_never_appears_in_the_database_file_the_log_or_a_message` (Suche nach `mbz_test` in `matbiz.db` und Logs).
- [ ] `ConnectionTests.A_device_removed_on_the_server_is_lost_and_reconnecting_replaces_the_key`.
- [ ] `ConnectionTests.Disconnecting_removes_key_and_row_on_this_computer`.
- [ ] `ConnectionTests.The_chosen_company_is_kept_and_sent_as_header_with_every_call`; eine Firma, die fehlt, fällt auf die erste zurück.
- [ ] UI-Test `ConnectionSignInTests.The_form_signs_in_in_the_browser_without_a_key` (nach `LibrarySignInTests`): Karte mit Code
      sichtbar, Seite des Servers geöffnet, Knopf heißt danach „Neu verbinden".
- [ ] UI-Test `The_title_bar_names_the_company_and_switches_it`: zwei Firmen im `FakeMatBiz`, Wahl im Menü, `Session.Changed` kommt einmal.
- [ ] UI-Test `The_connections_page_uses_the_fixed_words`: die Wörter aus der Tabelle oben stehen da; „Entfernen", „Abmelden",
      „Benutzername" und „Bibliothek" kommen in keinem Text des Programms vor.
- [ ] Kein Test fasst Schlüsselbund oder Registry an (`TokenStore.UseMemoryForTests` bzw. `MatTokenStore.InMemory()`), geht ins Netz oder
      startet einen Browser.
- [ ] Build ohne Warnung, `--self-test` grün, neue Bilder in `docs/images`, `CLAUDE.md` nachgeführt.

## Hinweise

- **Entscheidung des Inhabers** (README des Neubaus, Entscheidung 3): Der Client ist nur Client eines Servers; Ordner, NAS und
  Cloud-Bibliotheken wie in MatBillDesktop gibt es nicht. Deshalb entfallen `LibraryKind`, `FolderSource` und das Wort „Bibliothek" ganz.
- **Entscheidung des Inhabers** (Entscheidung 8): Die Geräte-Anmeldung baut MatBiz jetzt selbst; `MatDeviceSignIn` aus MatPlatform 3.0
  löst sie später ab. Der Client hängt deshalb nur an den zwei Endpunkten, nicht an einer Umsetzung.
- U-07 beschreibt `StartAsync` mit `{ client, deviceName }`, K-16 nennt zusätzlich `platform`. Gilt K-16; kann `MatDeviceClient` das
  Feld nicht senden, bleibt es weg (prüfen: ob K-16 es verlangt), und die Abweichung wird als Vorschlag für U-07 angelegt.
- `start` und `poll` sind am Server zusammen auf 30 Aufrufe je Minute begrenzt: nie schneller abfragen als `interval`, nach `429` länger.
- Der UI-Test der Vorlage fängt das Öffnen des Browsers ab (prüfen: `LibraryForm.SignInAsync`, `LibrarySignInTests`); denselben Weg nehmen.
- Avalonia: Die Karte mit dem Code und die Aktionszeile einmal im Konstruktor bauen und die Sichtbarkeit schalten, nie neu einhängen.
- Wartet die Anmeldung, darf das Fenster nicht blockieren: `CancellationTokenSource` je Versuch, „Abbrechen" und das Schließen der Seite
  brechen ab. Statische Sperren nie über den UI-Kontext hinweg abwarten (hängende Headless-Tests, research/05 Abschnitt 7).

**Umsetzung (23.12.2026):**

- MatDesktop 0.8.0 liegt in zwei Kopien (`src/MatBiz.Core --client`, `src/MatBiz --no-client`); `MatTokenStore` ersetzt den eigenen `TokenStore`.
- Die Anmeldung ist ein Aufruf (`ConnectionService.ConnectAsync`/`ReconnectAsync`), weil `MatDeviceClient` den ganzen Ablauf führt.
- „Trennen" meldet das Gerät zuerst am Server ab (`DELETE device`). Bestätigt er es nicht, fragt MatBiz, ob nur hier getrennt wird, mit Knopf zu `/Account/Devices`.
- Späte Antworten einer alten Firma oder Verbindung werden verworfen (`Session.IsCurrent`).
- Die Firma steht in der Mitte des Fensters statt in `MatTitleBar.Center`: Dort wäre sie auf jedem System woanders.
- Gegen einen echten Server geprüft (`LiveServerTests`, 5 von 5, nur mit Umgebungsvariablen). Punkte 2 und 3 aus der Prüfung von D-01 sind erledigt.
- Tests auf Windows und auf einem Mac grün (Mac von Hand, weil GitHub die CI des privaten Repos am 23.12. nicht startete). Offen: Schlüsselbund auf einem echten Mac, voller CI-Lauf samt Nightly-Paketen.
