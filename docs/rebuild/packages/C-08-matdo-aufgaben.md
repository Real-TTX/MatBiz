---
id: C-08
title: Aufgaben in MatDo
phase: C
lane: server
repo: MatBiz
size: S
depends: [K-17, C-04]
status: in-arbeit
---

# C-08 · Aufgaben in MatDo

## Ziel

Wer seine Arbeit in MatDo plant, bekommt die Einträge aus „Zu erledigen" (überfällige Rechnung, ablaufendes Angebot, E-Rechnung im
Eingang) dort als Aufgaben, mit Fälligkeit und einem Verweis zurück auf den Datensatz in MatBiz. Erledigt sich der Anlass in MatBiz, wird
die Aufgabe in MatDo abgehakt. Die Bindung ist freiwillig; ohne sie bleibt „Zu erledigen" im Kern die eine Liste, und sie bleibt es auch
mit Bindung.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.3 und 9 (Aufgaben: MatDo, sonst „Zu erledigen" im Kern);
  `docs/rebuild/research/08-nachbar-apps.md`, Abschnitt 2 (Zeile „Tasks").
- Repo `MatDo`, Stand `origin/dev`: `docs/APP-API.md`, Abschnitte „Signing in a device" (`POST device/start`, `POST device/poll`,
  Schlüssel `mdo_…`, 401 nach „Trennen"), „Errors", „Calls" (`GET me`, `POST projects`, `POST tasks` mit `clientId`,
  `PATCH tasks/{id}`, `POST tasks/{id}/complete`, `DELETE tasks/{id}`) und „Task fields"; `src/MatDo.Web/Api/WebhookApi.cs`
  (`POST /api/v1/webhook/{token}`: legt nur an und liest den Text wie die Schnelleingabe).
- Paket K-17 (Tabelle `Todo`, `ITodos`, Ereignisse `kernel.todo.created`, `.changed`, `.done`, `.removed`), K-05 und K-07 (Handler im
  Manifest `kernel`, Zustellung), K-09
  (Einstellungen, Geheimnisse, `publicUrl`), C-04 (`IConnectionCard`), K-16 (die eigene Geräte-Anmeldung als Muster für Code und
  Abfrage, hier in der Rolle des Clients).

## Umfang

1. **Client.** `MatDoClient` und `ITaskBoard` in `src/MatBiz.Kernel/Tasks/`: `StartSignInAsync(url)`, `PollAsync(deviceCode)`,
   `MeAsync()`, `EnsureProjectAsync(name)`, `CreateTaskAsync(TaskPush)`, `UpdateTaskAsync(id, TaskPush)`, `CompleteTaskAsync(id)`,
   `DeleteTaskAsync(id)`. Benannter `HttpClient` `MatBiz.Do`, Basis `{url}/api/apps/v1`, `Authorization: Bearer mdo_…`; Fehler von MatDo
   (`{ error, message, field }`) werden zu `BizException` (F-02) mit `code` `tasks_unauthorized` (401), `tasks_rate_limited` (429),
   `tasks_refused` (sonst) und der Meldung von MatDo.
2. **Verbinden.** Seite `/Settings/Connections/MatDo` (eigene Seite, in `src/MatBiz.Web/Pages/Settings/Connections/`): Adresse eingeben, „Verbinden" ruft `device/start` mit
   `client: "matbiz"` und dem Namen der Installation als `deviceName`, zeigt den Code und öffnet `verificationUrl`; die Seite fragt
   `device/poll` im angegebenen Abstand (428 heißt warten). Wer in MatDo „Erlauben" wählt, bestimmt das Konto, in dem die Aufgaben
   landen. Der Schlüssel wird als Geheimnis je Firma gespeichert und nie gezeigt. „Prüfen" ruft `GET me`, „Trennen" vergisst den
   Schlüssel (in MatDo beendet ihn die Person unter „Verbundene Apps"). Antwortet `device/start` mit 404, sagt die Seite, dass dieses
   MatDo die Schnittstelle nicht hat.
3. **Zielprojekt.** Nach dem Verbinden legt MatBiz einmal ein Projekt an (`POST projects`, Name aus `tasks.project`, Vorgabe „MatBiz"),
   merkt dessen Id und nutzt es weiter; gibt es den Namen schon (422 `name`), wählt die Person auf der Seite ein vorhandenes Projekt aus
   der Liste von `GET changes` (nur `projects` lesen). Ein Projekt eines Teams ist erlaubt, dann sehen es alle Mitglieder.
4. **Schieben.** Handler des Kerns auf die vier Ereignisse aus K-17, angemeldet im Manifest `kernel` (`On<…>(eventType)`, K-05/K-07):
   `kernel.todo.created` und `kernel.todo.changed` (ein Punkt entsteht oder ändert sich; zusammen hier „raised"; Nutzlast: Id,
   Schlüssel, Art, Titel in der Sprache der Firma, Fällig, Datensatz, Zuständig), `kernel.todo.done` („closed") und
   `kernel.todo.removed`. Je Punkt gibt es eine Zeile `kernel.TaskLink`. `raised` ohne Zeile → `POST tasks`
   mit `content` (Titel), `description` (zweite Zeile und die Adresse des Datensatzes in MatBiz, aus der Einstellung `publicUrl` und
   dem `ActionHref` des Punkts), `dueDate`, `priority` (MatDo kennt 1 bis 4; `Severity` `Urgent` = 1, `Warn` = 2, sonst
   4), `projectId`, `clientId` = Id des Punkts. `raised` mit Zeile → `PATCH tasks/{id}`. `closed` → `POST tasks/{id}/complete`.
   `clientId` macht das Anlegen idempotent (derselbe Wert antwortet 200 mit derselben Aufgabe). Eigene Punkte einer Person (leerer
   `Key`) werden wie alle anderen geschoben; einen gelöschten eigenen Punkt meldet K-17 als `kernel.todo.removed`, seine Aufgabe wird
   dann in MatDo gelöscht (`DELETE tasks/{id}`).
5. **Nachholen und Wiederholen.** Nach dem Verbinden werden die offenen Einträge einmal geschoben. Was MatDo nicht annimmt (nicht
   erreichbar, 429), bleibt in `TaskLink` als offen und wird mit wachsendem Abstand erneut versucht; nach 401 ruht die Bindung, die Seite
   und die Karte sagen „Neu verbinden". Der Eintrag in „Zu erledigen" entsteht immer, unabhängig von MatDo.
6. **Karte „MatDo"** über `IConnectionCard` aus C-04: verbunden mit Konto und Projekt, Zahl
   der offenen Aufgaben, letzter Fehler. Texte `Resources/Texts/tasks.de.json` und `.en.json`; Tests mit einem `FakeMatDo`
   (`HttpMessageHandler` für `MatBiz.Do`).

### Daten

`kernel.TaskLink` (internal, Spalten nach ARCHITECTURE 5.1): `TodoId` (uuid), `RemoteTaskId`, `Status` (Pending, Pushed, Completed,
Failed), `PendingAction` (Create, Update, Complete), `Attempts`, `NextAttempt`, `Error`; eindeutig (`CompanyId`, `TodoId`).

### Dienste (Business)

- `TaskBoardService`: `StatusAsync()`, `StartConnectAsync(url)`, `PollAsync()`, `CheckAsync()`, `DisconnectAsync()`, `ProjectsAsync()`,
  `SetProjectAsync(projectId)`, `PushOpenAsync()`, `RunDueAsync()`. DTOs in `MatBiz.Contracts/Tasks`: `TaskBoardStatusDto`,
  `TaskBoardProjectDto`, `TaskPush`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Settings/Connections/MatDo` |
| API | keine neuen Endpunkte; „Zu erledigen" bleibt unter den Endpunkten aus K-17 |
| Rechte | `kernel.connections.manage` (Bindung je Firma; Konstante in `KernelRights`, Form nach K-04) |
| Ereignisse | behandelt `kernel.todo.created`, `kernel.todo.changed`, `kernel.todo.done`, `kernel.todo.removed`; veröffentlicht keine |
| Einstellungen | je Firma: `tasks.url`, `tasks.key` (Geheimnis), `tasks.project` („MatBiz"), `tasks.projectId`, `tasks.push` (an) |
| Erweiterungspunkte | `ITaskBoard`, `IConnectionCard` „MatDo" |

## Nicht im Umfang

- Die Liste „Zu erledigen", ihre Quellen in den Modulen und die Benachrichtigungen: K-17. Regeln, die Aufgaben erzeugen: E-14.
- Der Rückweg: Eine in MatDo abgehakte Aufgabe erledigt in MatBiz nichts. Der Anlass ist eine Tatsache (die Rechnung ist offen, bis sie
  bezahlt ist); Abgleich über den Änderungsstrom von MatDo wäre ein eigenes Paket (`status: vorschlag`).
- Aufgaben je Person in deren eigenem MatDo-Konto, Zuweisung an Mitglieder eines Teams (`assigneeId`): nicht in diesem Paket.
- Der Webhook von MatDo als zweiter Weg: nicht gebaut (siehe Hinweise). Projekte und Zeiten: E-05.
- Eine Plattform-Fähigkeit für Aufgaben in PLATFORM.md: gibt es nicht; ein Vorschlag dafür gehört nach MatDesign.

## Fertig, wenn

- [ ] Test `MatBiz_signs_in_at_MatDo_like_a_device_and_keeps_only_the_token_as_a_secret` (Code, 428 bis „Erlauben", dann Schlüssel).
- [ ] Test `A_todo_becomes_a_task_once_with_due_date_and_a_link_back`: der Fake sieht einen `POST tasks` mit `clientId`; dasselbe Ereignis
      ein zweites Mal legt nichts an.
- [ ] Test `A_todo_that_changes_patches_its_task_and_one_that_is_closed_completes_it` (kein zweiter `POST tasks`).
- [ ] Test `MatDo_down_keeps_the_todo_and_pushes_later` und `A_revoked_token_pauses_the_binding_and_says_reconnect` (401).
- [ ] Test `Without_a_binding_no_call_leaves_the_app_and_the_todo_list_works` (der Fake sieht keine Anfrage).
- [ ] Test `The_token_is_never_shown_logged_or_answered`.
- [ ] Ende zu Ende (Playwright, Rahmen aus F-06, gegen einen kleinen Fake-Dienst des Testrahmens): Adresse eintragen, Code sehen,
      nach der Bestätigung im Fake steht „Verbunden"; die Seite ist bei 390 px bedienbar und nutzt die Wörter „Verbinden", „Prüfen",
      „Neu verbinden", „Trennen".
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Warum nicht der Webhook: `POST /api/v1/webhook/{token}` legt nur an, kann nichts abhaken oder ändern, und er liest den Text wie die
  Schnelleingabe (ein „#" oder „p1" im Titel einer Rechnung würde als Projekt oder Priorität verstanden). Die App-API nimmt Felder und
  hat `clientId`; deshalb baut das Paket nur diesen Weg.
- MatDo nimmt jeden Client-Namen an und zeigt einen unbekannten so, wie er kam (`src/MatDo/Services/Apps/AppDeviceService.cs`:
  `StartAsync` kürzt auf 40 Zeichen, `ClientName` kennt nur `thixdo` und `matdo-ios`). Unter „Verbundene Apps" steht deshalb
  „matbiz"; ein schönerer Name wäre ein Vorschlag an MatDo, kein Teil dieses Pakets.
- Die Aufgaben gehören dem MatDo-Konto, das bestätigt hat. Für mehrere Personen empfiehlt die Seite ein Team-Projekt.
- Grenzen von MatDo: 600 Aufrufe je Minute und Schlüssel, 30 je Minute für die Anmeldung. Das Nachholen schiebt deshalb höchstens
  100 Aufgaben je Durchlauf.
- MatDo läuft in der Sprache seiner Person; MatBiz schickt Titel und Satz in der Sprache der Firma.
