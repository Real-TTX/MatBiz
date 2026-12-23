---
id: U-07
title: MatDesktop: Geräte-Anmeldung und Schlüsselablage
phase: U
lane: matdesktop
repo: MatDesign
size: M
depends: [K-16]
status: fertig
---

# U-07 · MatDesktop: Geräte-Anmeldung und Schlüsselablage

## Ziel

Jedes Desktop-Programm der Familie meldet sich an seinem Server im Browser an und legt den Schlüssel des Geräts dort ab, wo nur
der Benutzer ihn lesen kann. Heute schreibt jedes Programm beides selbst. Dieses Paket macht daraus gemeinsamen Code in MatDesktop:
`MatDeviceClient` (starten, Browser öffnen, abfragen, abbrechen) und `MatTokenStore` (DPAPI unter Windows, Schlüsselbund unter
macOS). MatBizDesktop nutzt beides in „Server verbinden" (D-02); es ist die Client-Seite von Schritt 4 aus `LOGIN.md`.

## Vorher lesen

- Dieses Paket ändert das Repo **MatDesign** (`src/MatDesktop`, `tests/MatDesktop.Tests`, `tools/matdesktop-copy.js`). Der
  Hauptordner `Development/MatDesign` ist veraltet: eigener Worktree von `origin/dev` (Stand 13.12.2026: `631576c`, MatDesktop 0.5.3).
- `CLAUDE.md` von MatDesign (Absatz „MatDesktop", Karte, „Git"), `docs/DESKTOP.md` Abschnitt 1a und 5 (AGENT), `src/MatDesktop/README.md`,
  `tools/matdesktop-copy.js` ganz, `tests/MatDesktop.Tests/SourceTests.cs` und `CopyToolTests.cs`.
- Der Vertrag des Servers: MatBiz-Paket K-16 (`POST /api/apps/v1/device/start`, `POST /api/apps/v1/device/poll`, Schlüssel `mbz_…`,
  ARCHITECTURE 5.4 und 5.5). Dieselbe Form haben heute (Stand `origin/dev`): MatDo `src/MatDo/Api/DeviceSignInApi.cs` (Pfad
  `/api/apps/v1`), MatBill (`/api/app/v1`) und MatPaper (`/api/v1`).
- Die Vorlagen in MatBillDesktop (lokaler Ordner `Development/ThixBill`, veraltet; `git -C …/ThixBill show origin/dev:<Pfad>`,
  Stand `99c9638`): `src/MatBill.Core/Sources/MatBillClient.cs` (`StartDeviceSignInAsync`, `PollDeviceSignInAsync`,
  `MatBillDeviceStart`, `MatBillDeviceToken`, `PostDeviceAsync`) und `src/MatBill.Core/Infrastructure/TokenStore.cs` (`Save`,
  `Read`, `Delete`, `UseMemoryForTests`, alte Namen eines umbenannten Programms); Tests dazu `tests/MatBill.UiTests/LibrarySignInTests.cs`
  und `tests/MatBill.Tests/FakeMatBill.cs`.
- `Matthix.Apps/docs/LOGIN.md`, Abschnitt „Jede App" (MatDeviceSignIn in MatPlatform 3.0, „ein `MatDeviceClient` in MatDesktop")
  und die Tabelle „Reihenfolge", Schritt 4 (offen). Regeln `AGENT-02`, `AGENT-03`, `DESK-08` in `src/MatDesign.Core/RuleBook.cs`.

## Umfang

1. **`Client/MatDeviceClient.cs`** (Namensraum `MatDesktop`, nur `System`, `System.Net.Http`, `System.Text.Json`):
   `MatDeviceClientOptions(ServerUrl, ClientId, DeviceName)` mit `BasePath` (Vorgabe `/api/apps/v1`), `Handler` (für Tests) und
   `Delay` (für Tests: wie gewartet wird). `StartAsync` sendet `{ client, deviceName, platform }` (K-16: `platform` freiwillig,
   `windows`, `macos` oder `linux` vom laufenden System) an `device/start` und liefert
   `MatDeviceStart(DeviceCode, UserCode, VerificationUrl, Interval, ExpiresIn)`; `PollAsync(deviceCode)` sendet `{ deviceCode }` an
   `device/poll` und liefert `MatDevicePoll(State, Token, AccountName)` mit `Pending` (428), `Token` (200), `Denied` (400
   `access_denied`), `Expired` (400 `expired_token`).
2. **Der ganze Ablauf:** `SignInAsync(openBrowser, progress, cancellationToken)` startet, öffnet `VerificationUrl` über den
   übergebenen Aufruf, fragt im Takt von `Interval` Sekunden ab (mindestens 2; nach `429` oder `slow_down` 5 Sekunden länger) und
   endet mit `MatDeviceSignInResult(Outcome, Token, AccountName, Detail)`: `SignedIn`, `Denied`, `Expired` (auch nach Ablauf von
   `ExpiresIn`), `Cancelled`, `Unreachable` (Netz, TLS, Zeitlimit), `NotSupported` (`404` auf `device/start`: der Server kennt die
   Anmeldung nicht), `Failed` (alles andere, mit Status). `progress` meldet `MatDeviceStart`, damit das Programm den Code zeigt und
   „Browser noch einmal öffnen" anbieten kann. Erwartete Ausgänge sind Ergebnisse, keine Ausnahmen.
3. **Fehler lesen:** der Code steht in `code` (Problem Details, MatBiz) oder in `error` (MatDo, MatBill, MatPaper); beides wird
   gelesen. JSON mit `JsonDocument` und `Utf8JsonWriter`, ohne Reflexion (die Programme werden gekürzt veröffentlicht).
4. **Sicherheit:** geöffnet wird nur eine `VerificationUrl` mit Schema `https`, oder `http` wenn auch `ServerUrl` `http` ist
   (Entwicklung, LAN); alles andere endet mit `Failed`. Der Schlüssel erscheint in keiner Meldung, keinem `ToString` und keinem
   Protokoll. `MatDeviceClient.DefaultDeviceName(product)` ergibt „<Produkt> · <Rechnername>" (höchstens 80 Zeichen).
   `MatBrowser.Open(url)` (nur `System`: `Process.Start` mit `UseShellExecute`) ist der Standard für `openBrowser`.
5. **`Client/MatTokenStore.cs`** (nur `System`): `new MatTokenStore(service)` – `service` ist der Name des Programms für diese
   Ablage (z. B. `info.schmoldt.matbiz.desktop.server`). `Save(account, secret)` gibt den Wert zurück, den das Programm in seine
   Einstellungen schreibt (Windows: Base64 des DPAPI-Blocks, `CurrentUser`, Entropie aus `service`; macOS: leer, das Geheimnis
   liegt im Schlüsselbund als „generic password" mit `service` und `account`); `Read(account, protectedValue)` liefert das Geheimnis
   oder `null`; `Delete(account)`. `MatTokenStore.InMemory()` für Tests. `LegacyServices` (alte Namen) für umbenannte Programme:
   lesen mit dem alten Namen, speichern unter dem neuen, den alten Eintrag entfernen – wie die Vorlage.
6. **Windows ohne neues NuGet-Paket:** DPAPI über `crypt32.dll` (`CryptProtectData`, `CryptUnprotectData`) per P/Invoke statt über
   das Paket `System.Security.Cryptography.ProtectedData`, das die Vorlage nimmt. Grund: `CopyToolTests` baut die Kopie mit
   `--winforms` in einem Projekt ganz ohne Pakete, und jede Datei ohne Avalonia gehört in diese Kopie.
7. **macOS:** wie die Vorlage über `/usr/bin/security` (`add-generic-password -U`, `find-generic-password -w`,
   `delete-generic-password`); das Geheimnis dabei nicht als Argument übergeben (prüfen: `-w` als letztes Argument ohne Wert liest
   es von der Eingabe; sonst `SecItemAdd` aus Security.framework per P/Invoke), damit es nicht in der Prozessliste steht.
   **Linux:** kein geschützter Speicher; `IsProtected` ist falsch und der Wert nur Base64 – das Programm sagt es dem Benutzer.
8. **Kopierwerkzeug** `tools/matdesktop-copy.js`: die neuen Dateien kommen in `PLAIN` (und in `SourceTests.AvaloniaFree`). Neu sind
   zwei Schalter für Programme aus zwei Projekten: `--client` kopiert nur `Client/*.cs` samt `MatDesktopInfo.cs` in das Projekt der
   Geschäftslogik (`<App>.Core/MatDesktop/`, eigenes `matdesktop.version`), `--no-client` kopiert alles andere in das Projekt der
   Oberfläche. Ohne Schalter bleibt alles wie bisher. (Sonst läge derselbe Typ in zwei Assemblies, und der Build warnt.)
9. **Niederschrift:** neue Regel im Bereich DESK (nächste freie Nummer; je nach Stand von U-05 und U-06 `DESK-12` bis `DESK-16`,
   Quelle `Design`, Stufe Should): „Ein Programm meldet sich an seinem Server im Browser an, tippt kein Kennwort und kopiert keinen
   Schlüssel; der Schlüssel des Geräts liegt im Speicher des Benutzers (DPAPI, Schlüsselbund), nie im Klartext in einer Datei."
   Zeile in `RuleChangeEntries.cs`; `docs/DESKTOP.md` (1a, neuer Absatz „Signing in to a server"), `src/MatDesktop/README.md`
   (Tabelle, Beispielcode, Abschnitt der Version), Karte in `CLAUDE.md`.
10. **Version:** `MatDesktopVersion` und `MatDesktopInfo.Version` auf die nächste Minor-Nummer zum Zeitpunkt des Zusammenführens.

### Schnittstellen

| | |
|---|---|
| Neue Dateien | `Client/MatDeviceClient.cs` (mit `MatDeviceClientOptions`, `MatDeviceStart`, `MatDevicePoll`, `MatDevicePollState`, `MatDeviceSignInResult`, `MatDeviceOutcome`, `MatBrowser`), `Client/MatTokenStore.cs` |
| Aufrufe am Server | `POST {ServerUrl}{BasePath}/device/start` mit `{ client, deviceName, platform? }` → `{ deviceCode, userCode, verificationUrl, interval, expiresIn }`; `POST …/device/poll` mit `{ deviceCode }` → `428` (wartet), `200 { token, accountName }`, `400` mit `access_denied` oder `expired_token` |
| Danach | das Programm sendet `Authorization: Bearer <token>`; das ist nicht mehr Sache dieses Bausteins |
| Kopierwerkzeug | neue Schalter `--client`, `--no-client`; `PLAIN` um die beiden Dateien erweitert |
| Regel | eine neue im Bereich DESK |

## Nicht im Umfang

- Die Endpunkte am Server, die Bestätigungsseite, die Geräteliste, der Hash des Schlüssels: K-16 (MatBiz). MatDeviceSignIn in
  MatPlatform 3.0 (Server-Seite für alle Apps): Schritt 4 in `LOGIN.md`, kein Paket dieses Plans.
- Die Seite „Verbindungen" mit den festen Wörtern („Server verbinden", „Anmelden im Browser", „Prüfen", „Neu verbinden",
  „Trennen"), Firmenwahl, `FakeMatBiz`: D-02. Dieser Baustein hat keine Oberfläche und keine Texte.
- Anmeldung an MatCloud (`/api/v1/devices/link`, Kopie des MatCloud-Vertrags) und an MatIdentity (Device-Flow nach RFC 8628): bleiben, wo sie sind.
- MatBillDesktop, MatPaperDesktop und die anderen auf den gemeinsamen Code umstellen: je Programm ein eigener Schritt (als Vorschlag anlegen).
- Der HTTP-Client für die übrige API (`me`, `changes`, `409`): `MatBiz.Contracts` und D-02, D-03.

## Fertig, wenn

- [ ] Neuer Test `DeviceClientTests` (xunit, gefälschter `HttpMessageHandler`, kein Netz, keine echte Wartezeit über `Delay`):
      zweimal 428, dann 200 ergibt `SignedIn` mit Schlüssel und Kontoname und genau drei Abfragen im Abstand von `interval`;
      `access_denied` ergibt `Denied`; `expired_token` und der Ablauf von `expiresIn` ergeben `Expired`; 404 beim Start ergibt
      `NotSupported`; ein Netzfehler `Unreachable`; Abbruch `Cancelled` ohne weitere Abfrage; `429` verlängert den Takt.
- [ ] Der Fehlercode wird aus `code` **und** aus `error` gelesen (je ein Test); `BasePath` `/api/app/v1` und `/api/v1` treffen die richtigen Adressen.
- [ ] Eine `VerificationUrl` mit `file:`, `javascript:` oder einem eigenen Schema wird nicht geöffnet (`Failed`); `http` nur bei `http`-Server.
- [ ] Der Schlüssel steht in keinem `ToString`, keiner `Detail`-Meldung und keiner Ausnahme (Test sucht den Wert in allen Texten).
- [ ] Neuer Test `TokenStoreTests`: `InMemory` speichert, liest, löscht; unter Windows schützt und liest DPAPI einen Wert, ein
      veränderter Wert ergibt `null` statt einer Ausnahme, ein unter einem alten Namen geschützter Wert wird gelesen (läuft nur
      unter Windows, sonst übersprungen); unter Linux ist `IsProtected` falsch.
- [ ] `SourceTests` grün: beide Dateien stehen in `AvaloniaFree`, liegen im Namensraum `MatDesktop`, nennen kein Programm der
      Familie (auch nicht `mbz_` oder „MatBiz"); Version in Projekt und Code gleich.
- [ ] `CopyToolTests` grün und erweitert: `--client` schreibt nur `Client/` und `MatDesktopInfo.cs`, `--no-client` alles andere,
      beide zusammen ergeben die volle Kopie; die Kopie mit `--winforms` baut weiter ohne jedes Paket.
- [ ] `RuleChangesTests` grün; README und `docs/DESKTOP.md` zeigen den Ablauf in zehn Zeilen Code.
- [ ] `dotnet build MatDesign.slnx` ohne Warnung, `dotnet test` grün.

## Hinweise

- **Entscheidung des Inhabers** (README des Neubaus, Entscheidung 8): Geräte-Anmeldung jetzt selbst bauen, auf MatDeviceSignIn
  umstellen, sobald MatPlatform 3.0 da ist. Der Plan rechnet damit; `BasePath` und die doppelte Fehlerform halten den Client
  dafür offen. Kommt MatPlatform 3.0 früher, richtet sich dieses Paket nach dessen Vertrag.
- Hängt an K-16 nur wegen des Vertrags (Feldnamen, Statuscodes, Fehlercodes): weicht K-16 von der Form oben ab, gilt K-16
  (prüfen: dessen Vertragsdatei unter `tests/contracts` in MatBiz), und der Test hier wird angepasst.
- Der Schlüsselbund lässt sich in der CI nicht prüfen (die Tests von MatDesign laufen ohne Mac). Einmal von Hand auf dem Mac mini
  prüfen (Speichern, Lesen, Löschen) und das Ergebnis im README vermerken; ohne diese Probe gilt der Punkt als offen.
- Die Vorlage protokolliert über `Log` und wirft `StorageException` mit deutschen Sätzen; beides kennt MatDesktop nicht. Hier
  gibt es Ergebnisse (`Outcome`) und einen englischen technischen `Detail`-Text für das Protokoll; was der Mensch liest, schreibt das Programm.
- `ClientId` ist die Kennung, unter der der Server das Programm führt (MatBillDesktop sendet aus Altersgründen `thixbill`):
  sie kommt vom Programm, nie aus MatDesktop.
- Nach diesem Paket den Stand in `Matthix.Apps/docs/LOGIN.md` (Schritt 4, Client-Seite) nachführen: anderes Repo, als Vorschlag anlegen.
- Branch `wp/U-07-matdesktop-geraeteanmeldung` von `origin/dev`, zusammenführen nach `dev`. Den `status` im Kopf führt das Repo
  MatBiz (Branch `next`). Commits unter dem Namen des Inhabers, ohne Zusatzzeilen.
