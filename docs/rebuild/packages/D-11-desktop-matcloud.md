---
id: D-11
title: Client an MatCloud anmelden
phase: D
lane: desktop
repo: MatBizDesktop
size: M
depends: [D-02, C-03]
status: offen
---

# D-11 · Client an MatCloud anmelden

## Ziel

Der Client meldet sich mit der App-ID `biz` an MatCloud an: im Browser oder still über MatLauncher, der ihn installiert hat. Über MatCloud
findet er seine Server wieder: Die Liste der Verbindungen (Adresse, Name, Firma, nie ein Schlüssel) liegt im allgemeinen Abgleich, und
ein zweiter Computer bietet sie an, statt dass jemand die Adresse noch einmal tippt. Die Daten bleiben beim MatBiz-Server; MatCloud ist
nur das Adressbuch.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md` (Repo MatBiz), Abschnitte 7 und 8 (Stufe 2: „Geräte"); `docs/rebuild/research/04-matcloud.md`,
  Abschnitte 2 („Desktop auth") und 4 („Desktop client"); `research/05-desktop-clients.md`, Abschnitte 1 bis 3.
- Pakete D-02 (`ConnectionService`, `Connection`, `AppStore`, Seite „Verbindungen", `FakeMatBiz`, `TokenStore`/`MatTokenStore`),
  C-03 (`CloudApps.Biz = "biz"`, Vertrag 1.33.0 oder die nächste freie Nummer; Beschreibung: „im allgemeinen Abgleich nur die Liste
  seiner Verbindungen, nie ein Schlüssel oder Kennwort").
- MatCloud, Stand `origin/dev` (nur lesen): `tools/contract-copy.js` (Kopf: Aufruf, `matcloud.version`), `src/MatCloud.Contract/Devices.cs`
  (`DeviceLinkRequest`, `DeviceLinkStart`, `DeviceLinkPollResponse`, `DeviceHandoffRequest`), `Handoff.cs` (`CloudHandoff.Find`, `Remove`,
  `Folder`), `Sync.cs`, `MatCloudClient.cs` (`StartLinkAsync`, `WaitForLinkAsync`, `RedeemHandoffAsync`, `LogoutAsync`).
- MatBillDesktop (Repo-Ordner `ThixBill`, `origin/dev`, lesen mit `git -C ../ThixBill show origin/dev:<Pfad>`): `CLAUDE.md` (Absatz
  „The MatCloud contract … is a COPY"), `src/MatBill.Core/Infrastructure/CloudClient.cs` (dünne Hülle, `UserAgent`),
  `src/MatBill.Core/Business/CloudSyncService.cs` (`ConnectInBrowserAsync`, `ConnectFromLauncherAsync`, `DisconnectAsync`,
  `NormalizeServerUrl`), `src/MatBill.Core/Business/CloudSyncItems.cs` (Sammlung `libraries` ohne Geheimnisse, `ToItem`, `Apply`),
  `src/MatBill/Pages/SettingsPage.axaml.cs` (Anmeldung im Browser, Code-Karte), Tests `tests/MatBill.Tests/FakeCloud.cs`
  (`LeaveHandoff`), `CloudSyncTests.cs` (`Libraries_reach_the_other_computer_without_their_secrets`,
  `A_removed_library_goes_on_every_computer_but_its_files_stay`), `TestData.cs` (`CloudHandoff.Folder` im Testordner).
- ThixBar, `origin/dev`: `tests/ThixBar.Tests/UiTests.cs`, Test `The_copy_of_the_MatCloud_contract_is_unchanged` (Vorlage des Tests).
- `Matthix.Apps/docs/CONNECTIONS.md` und `LOGIN.md` (Stand `origin/main`): feste Wörter, Anmelden im Browser.

## Umfang

1. **Vertragskopie:** einen losen Worktree von MatCloud auf dem Stand mit `biz` anlegen (`git -C ../MatCloud worktree add --detach <ordner>
   origin/dev`), `node <ordner>/tools/contract-copy.js src/MatBiz.Core` ausführen, Worktree entfernen. Ergebnis
   `src/MatBiz.Core/MatCloud/**.cs` und `matcloud.version`; nie von Hand geändert. `CLAUDE.md` bekommt den Absatz dazu.
2. **`Infrastructure/CloudClient.cs`** (Port): Anmeldung, Konto, allgemeiner Abgleich mit `CloudApps.Biz`; `User-Agent:
   MatBiz/<Build> (windows|macos)`. Mail und Sicherungen über MatCloud nutzt der Client nicht.
3. **`Business/CloudService.cs`** (statisch wie die Vorlage): `ConnectInBrowserAsync(serverUrl, deviceName, onCode, openAddress, ct)`
   (Vorgabe `https://matcloud.info`), `ConnectFromLauncherAsync()` (Port: Übergabe aus `CloudHandoff.Find("biz")` einlösen; abgelaufen
   oder benutzt: entfernen; MatCloud nicht erreichbar: liegen lassen, beim nächsten Start wieder), `CheckAsync()` (`GET account`),
   `DisconnectAsync()` (MatCloud vergisst das Gerät; die Server-Verbindungen dieses Computers bleiben). Zustände `Connected`, `Lost`
   (401: „Dieser Computer ist bei MatCloud nicht mehr angemeldet.", „Neu verbinden"), `SwitchedOff` (403: Satz von MatCloud wörtlich).
   Der Schlüssel liegt in `MatTokenStore("info.schmoldt.matbiz.desktop.cloud")` (oder `TokenStore` aus D-01), nie in `matbiz.db`.
4. **Server finden:** `Business/ServerDirectory.cs` hält die Sammlung `servers` im allgemeinen Abgleich: Schlüssel = `Connection.Id`,
   Daten `{ serverUrl, serverName, companyId, companyName, accountName }`, nie `mbz_…`. Verbindet D-02 einen Server, wird die Zeile
   geschrieben; „Trennen" einer Server-Verbindung schreibt einen Grabstein (sie verschwindet aus der Liste der anderen Computer, deren
   eigene Verbindung bleibt). Abgleich beim Start, nach der Anmeldung, nach „Prüfen" und nach jeder Änderung; kein Dauerlauf mit
   Long-Poll. Gewinnt der Neuere nach `updatedAt` (Regel von MatCloud).
5. **Seite „Verbindungen"** (D-02) bekommt den Abschnitt „MatCloud": „Mit MatCloud verbinden", Feld „Server", Karte „Dein Code" mit
   „Abbrechen", danach Konto, „Prüfen", „Trennen"; darunter „Server aus MatCloud": Einträge, die auf diesem Computer noch nicht
   verbunden sind, je mit „Anmelden im Browser" (startet den Ablauf von D-02 mit der Adresse; der Schlüssel `mbz_…` entsteht wie immer
   je Computer am Server). Startseite ohne Verbindung: Liegt genau ein Server aus MatCloud vor, steht er als Vorschlag da.
6. **Start:** `App` ruft beim Start `ConnectFromLauncherAsync()` und danach den Abgleich, ohne das Fenster aufzuhalten.
7. **`FakeCloud`** in `tests/MatBiz.Tests/FakeCloud.cs` nach der Vorlage (Anmeldung im Browser mit `Approve`/`Deny`, `LeaveHandoff`,
   Konto, allgemeiner Abgleich mit Grabsteinen, 401/403 schaltbar), in `MatBiz.UiTests` verlinkt. `TestData` setzt `CloudHandoff.Folder`
   in den Testordner.
8. `SelfTest`: Punkt „MatCloud contract (copy, JSON)". `Snapshot`: Abschnitt MatCloud verbunden und nicht verbunden, Karte mit Code,
   Liste „Server aus MatCloud", je hell und dunkel.

### Dienste (Business)

- `CloudService`: `Status`, `IsConnected`, `ConnectInBrowserAsync`, `ConnectFromLauncherAsync`, `CheckAsync`, `DisconnectAsync`; Ereignis
  `StatusChanged`.
- `ServerDirectory`: `ListOffered()` → Einträge ohne Verbindung auf diesem Computer, `SyncAsync()`, `Remember(Connection)`,
  `Forget(connectionId)`. `ConnectionService` (D-02) ruft `Remember` und `Forget`.

### Schnittstellen

| | |
|---|---|
| MatCloud (genutzt) | `POST /api/v1/devices/link`, `…/link/poll`, `…/handoff` (über `CloudHandoff`), `GET /api/v1/account`, `/api/v1/sync/changes`, `/sync/push`; App `biz` |
| Feste Wörter | Verbindungen · MatCloud · Server · Mit MatCloud verbinden · Anmelden im Browser · Prüfen · Neu verbinden · Trennen |

## Nicht im Umfang

- App-IDs in MatCloud: C-03. Server mit MatCloud verbinden, Mail und Sicherungen des Servers: C-04, C-05.
- `CloudApp = CloudApps.Biz` im Katalog von MatLauncher samt neuer Vertragskopie dort: D-10 (hängt an diesem Paket); bis dahin legt
  MatLauncher keine Übergabe ab, und der Client meldet sich im Browser an.
- Verbindungsart „MatCloud" mit MatBiz als Modul in MatCloud: X-01. Daten des ERP im allgemeinen Abgleich: nie.

## Fertig, wenn

- [ ] `CloudTests.The_copy_of_the_MatCloud_contract_is_unchanged` (nach ThixBar) und `…The_contract_knows_biz`.
- [ ] `CloudTests.This_computer_signs_in_in_the_browser_as_biz` (der Fake sieht `app = "biz"` und den User-Agent `MatBiz/…`).
- [ ] `CloudTests.A_sign_in_left_by_MatLauncher_connects_without_the_browser_once`, `…An_expired_hand_over_is_removed`,
      `…A_hand_over_stays_when_MatCloud_cannot_be_reached`.
- [ ] `CloudTests.A_removed_device_is_lost_and_a_switched_off_app_says_so` (401, 403).
- [ ] `ServerDirectoryTests.A_server_connected_here_is_offered_on_the_other_computer_without_its_key` (zwei Datenordner, ein Fake;
      `mbz_test` steht in keinem Element des Abgleichs).
- [ ] `ServerDirectoryTests.Disconnecting_a_server_removes_it_from_the_list_but_not_from_other_computers` und
      `…Signing_out_of_MatCloud_keeps_every_server_connection`.
- [ ] UI-Test `The_connections_page_offers_a_server_from_MatCloud_and_signs_in_there` (Karte mit Code, Browser abgefangen wie in D-02).
- [ ] Kein Test fasst Schlüsselbund, Registry, eine echte MatCloud oder den echten Ordner der Übergaben an.
- [ ] Build ohne Warnung auf Windows und macOS, `--self-test` grün, neue Bilder in `docs/images`, `CLAUDE.md` nachgeführt.

## Hinweise

- **Entscheidung des Inhabers** (README des Neubaus, Entscheidung 3): Der Client ist Client eines Servers. MatCloud trägt deshalb nur
  die Liste der Server; ein Ordner oder eine Cloud-Bibliothek wie in MatBillDesktop entsteht nicht.
- MatCloud kennt den Server von MatBiz (App `matbiz`, C-04) als eigenes Gerät, liefert dessen Adresse aber keiner anderen App. Eine
  Liste „Server dieses Kontos" ohne vorheriges Verbinden bräuchte eine Änderung am Vertrag: ein Vorschlag an MatCloud, nicht hier.
- Ohne veröffentlichten Vertrag mit `biz` (C-03 nach `main` von MatCloud, nur mit Ja des Inhabers) weist matcloud.info die Anmeldung
  ab; die Tests laufen gegen `FakeCloud`, und die Seite zeigt den Satz von MatCloud wörtlich.
- Wartet die Anmeldung, darf das Fenster nicht blockieren (D-02, Hinweise); `CloudHandoff.Folder` muss in Tests vor allem anderen gesetzt sein.
