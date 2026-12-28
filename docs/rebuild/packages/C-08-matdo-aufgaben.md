---
id: C-08
title: Aufgaben in MatDo
phase: C
lane: server
repo: MatBiz
size: S
depends: [K-17, C-04]
status: fertig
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

- [x] Test `MatBiz_signs_in_at_MatDo_like_a_device_and_keeps_only_the_token_as_a_secret` (Code, 428 bis „Erlauben", dann Schlüssel).
- [x] Test `A_todo_becomes_a_task_once_with_due_date_and_a_link_back`: der Fake sieht einen `POST tasks` mit `clientId`; dasselbe Ereignis
      ein zweites Mal legt nichts an.
- [x] Test `A_todo_that_changes_patches_its_task_and_one_that_is_closed_completes_it` (kein zweiter `POST tasks`).
- [x] Test `MatDo_down_keeps_the_todo_and_pushes_later` und `A_revoked_token_pauses_the_binding_and_says_reconnect` (401).
- [x] Test `Without_a_binding_no_call_leaves_the_app_and_the_todo_list_works` (der Fake sieht keine Anfrage).
- [x] Test `The_token_is_never_shown_logged_or_answered`.
- [x] Ende zu Ende (Playwright, Rahmen aus F-06, gegen einen kleinen Fake-Dienst des Testrahmens): Adresse eintragen, Code sehen,
      nach der Bestätigung im Fake steht „Verbunden"; die Seite ist bei 390 px bedienbar und nutzt die Wörter „Verbinden", „Prüfen",
      „Neu verbinden", „Trennen".
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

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

## Umsetzung

**Verbindung.** Je Firma, Recht `kernel.connections.manage`; die Seite ist gebaut wie die von MatPaper (C-07), Code und Warten wie bei MatCloud (C-04, dasselbe `cloud-link.js`).
Die Anmeldung läuft im Prozess weiter, auch wenn niemand auf der Seite bleibt (`TaskSignIns`); MatDo gibt den Schlüssel genau einmal heraus, deshalb laufen Abholen und Speichern bis
zum Ende. Adresse und Schlüssel werden zusammen gespeichert und zusammen gelesen. Solange eine Verbindung besteht, gilt nur ihre Adresse: „Neu verbinden" geht dorthin, für ein anderes
MatDo trennt man zuerst. Einer Umleitung folgt der Client nicht. Der Name des Geräts ist je Firma eigen („MatBiz · Firma · 3f2a"), weil MatDo bei gleichem Namen das ältere Gerät beendet.

**Wer was darf.** Hinaus geht die Sicht einer Person, auch ihre eigenen Punkte. Deshalb gehören zwei Dinge nur ihr, alles andere (Stand sehen, prüfen, Senden schalten, trennen) hängt am Recht.

- Code, Verweis und Ablauf sieht nur, wer „Verbinden" gedrückt hat. Alle anderen lesen „Anna Beispiel verbindet gerade." und können abbrechen; einen eigenen Code bekommen sie erst danach.
  Bestätigte sonst jemand anderes den Code, lägen Annas Punkte in einem fremden Konto.
- Die Projekte ihres Kontos sieht und wählt nur, wer verbunden hat. Die Seite nennt den Namen („Verbunden von"), und fehlt ein Projekt, sagt sie den anderen, wer wählen muss.
- „Verbunden" steht erst auf der Seite, wenn Konto und Projekt feststehen. Wer ein Projekt wählt, bevor MatDo das Konto genannt hat, dessen Wahl fragt zuerst danach und bleibt.
- Bevor der Schlüssel gespeichert wird, zählen Konto, Mitgliedschaft und Recht noch einmal, so wie sie jetzt sind; der Code war minutenlang gültig.

**Jede Aufgabe einmal.** Die Ereignisse wecken nur. Was zu tun ist, rechnet `TaskLink.Next` immer aus dem Punkt, wie er jetzt ist, und aus dem, was zuletzt gesendet wurde. Eine Zeile
je Punkt (eindeutig in der Datenbank); ein Arbeiter nimmt sie in einem Befehl für fünf Minuten an sich; vor `POST tasks` steht in der Zeile, dass die Aufgabe da sein kann, und nach
Absturz oder verlorener Antwort fragt MatBiz mit derselben `clientId`. Einmal in der Stunde vergleicht der Arbeiter alle Punkte (Dringlichkeit, Rechte und `publicUrl` melden kein Ereignis).
`PATCH` trägt nur Felder, die sich in MatBiz geändert haben: Was jemand in MatDo sortiert oder ergänzt, bleibt. MatDo ersetzt den Text einer Aufgabe im Ganzen; ändert sich der Verweis
(etwa die öffentliche Adresse), liest MatBiz den Text vorher und tauscht darin nur den alten Verweis oder stellt den neuen davor (`TaskNotes`). Passt er nicht mehr hinein, bleibt der Text, wie er ist.
Nennt MatDo auf `POST tasks` eine Aufgabe, die es schon gab, gilt nichts als gesendet, bevor sie wirklich auf dem neuen Stand ist. Ein Haken, dessen Antwort verloren ging, wird erst
nachgesehen und nicht blind wiederholt (`CompleteTriedAt`): MatDo rückt eine wiederholte Aufgabe mit jedem Aufruf weiter. Die Uhren dürfen dabei fünf Minuten auseinandergehen.

**Der Arbeiter** bedient wie bei MatPaper (C-07) vier Firmen nebeneinander, jede in ihrem eigenen Bereich und höchstens zwei Minuten lang; geprüft wird das vor jedem Punkt, nie mittendrin.
Eine Firma außer Betrieb wartet und holt danach nach. Zwei Anmeldungen halten einander nicht auf.

**Was als Problem gilt.** Das Ergebnis der letzten Prüfung ist vorbei, sobald MatDo wieder antwortet (der Arbeiter fragt nach einer misslungenen Prüfung selbst nach, auch bei
ausgeschaltetem Senden). Eine abgelaufene oder
abgelehnte Anmeldung zählt nur, solange nichts verbunden ist; der Fehler eines Punkts nur, solange gesendet wird, und „Prüfen" löscht ihn.

**Was hinausgeht (Regel zum Datenschutz).** Titel, Tag, Priorität und Verweis, sonst nichts: keine zweite Zeile, keine Notiz.

1. Nur Punkte, die die Person, die verbunden hat, selbst in „Aufgaben" sieht und die niemand anderem zugewiesen sind. Eigene Punkte anderer Personen gehen also nie hinaus.
2. Hängt ein Punkt an einem Datensatz über eine Person der Firma (`RecordType(…, personal: true)`: Mitarbeiter, Abwesenheit), geht nur die Art hinaus („Abwesenheit: in MatBiz ansehen"),
   auch wenn eine Regel (E-14) den Titel geschrieben hat. Eine Art, die niemand mehr angemeldet hat, wird ebenso behandelt.
3. Bei der Wahl des Projekts steht, dass in einem Team-Projekt alle Mitglieder die Aufgaben sehen.

Verliert die Person das Recht oder bekommt jemand anderes den Punkt, wird die Aufgabe abgehakt; der neue Titel geht nicht mehr hinaus.

**Was geschieht, wenn …**

| Fall | Verhalten |
|---|---|
| Trennen | Adresse und Schlüssel sind weg, die Aufgaben in MatDo bleiben. MatDo hat keinen Aufruf, der einen Schlüssel beendet; der Satz nach dem Trennen sagt, wo man es dort tut. Dasselbe Konto bekommt später nichts doppelt, ein anderes Konto beginnt von vorn, auch mit dem Projekt „MatBiz“. |
| Modul aus | Seine Aufgaben werden abgehakt, beim Einschalten wieder geöffnet. |
| anderes Projekt | Die offenen Aufgaben ziehen um (`PATCH projectId`). |
| Projekt gelöscht | Nichts geht mehr hinaus, die Seite fragt nach einem anderen. Aufgaben, die jemand vorher verschoben hat, leben weiter und ziehen dorthin um; die mit dem Projekt gelöschten entstehen dort neu. Wer inzwischen schon gewählt hat, dessen Wahl bleibt. |
| Aufgabe in MatDo gelöscht | Sie kommt für denselben Anlass nicht wieder; tritt er erledigt erneut ein, gibt es eine neue. |
| Schlüssel abgelehnt (401 von MatDo) | Kein Aufruf mehr, Seite und Karte sagen „Neu verbinden". Danach wird nachgeholt. |
| 429 | Die ganze Verbindung wartet, so lange `Retry-After` sagt (1 Sekunde bis 1 Stunde), sonst eine Minute; kein Versuch zählt. |
| nicht erreichbar, 5xx | Der Punkt wartet 1, 5, 15, dann je 30 Minuten; der erste Fehlschlag beendet den Durchlauf. Aufgegeben wird nie. |
| langsam, aber es antwortet | Nach zwei Minuten nimmt der Durchlauf keinen Punkt mehr, der Rest kommt mit dem nächsten. Die Seite wartet auf die Projekte höchstens 15 Sekunden und nie zweimal. |
| Firma außer Betrieb | Nichts geht hinaus; wieder in Betrieb, wird nachgeholt. |
| 422 | Der Punkt gilt als abgelehnt, mit den Worten von MatDo; ein neuer Versuch kommt mit der nächsten Änderung oder mit „Prüfen". |
| die Person arbeitet nicht mehr hier | Nichts geht hinaus, nichts wird abgehakt; jemand anderes verbindet neu. |

**Abweichungen vom Text oben.**

- `description` ist nur der Verweis, nicht die zweite Zeile: Sie nennt oft einen Kunden, und wer in MatDo mitliest, weiß MatBiz nicht.
- Eigene Punkte gehen nur für die Person hinaus, die verbunden hat (Regel 1), nicht „wie alle anderen".
- Projekte listet und wählt nur, wer verbunden hat, nicht jeder mit dem Recht.
- `TaskLink` hat mehr Spalten (`ClientId`, `MayExist`, `IsDoneThere`, `CompleteTriedAt`, `LeaseUntil`, was zuletzt gesendet wurde) und die Zustände `Gone` sowie die Schritte `Reopen` und `Delete`.
- `ITaskBoard` hat dazu `ProjectsAsync`, `HasProjectAsync`, `ReadTaskAsync` und `ReopenTaskAsync`; die Seite ein „Anderes Projekt" mit der Wahl „Neues Projekt".
- `FakeMatDo` ist ein kleiner Webserver im Testprozess statt eines `HttpMessageHandler`: So gelten auch die Regeln des echten Clients (Umleitung, Größe, Zeit).
- In der Oberfläche heißt es „Aufgaben", so wie der Menüeintrag, nicht „Zu erledigen".

**MatDo, wie es ist (`origin/main`, `docs/APP-API.md` und Code), und wo der Text oben anders klingt.**

- `429` kommt ohne `Retry-After`; nur ein Proxy davor könnte es schicken. MatBiz kann beides.
- `401` und `404` zählen nur mit dem Fehlerkörper von MatDo: Ein Proxy vor einem stehenden MatDo antwortet mit denselben Zahlen.
- `POST tasks` mit bekannter `clientId` antwortet `404`, wenn die Aufgabe inzwischen gelöscht wurde, nicht `200`.
- `POST tasks/{id}/reopen` nimmt bei einer offenen wiederholten Aufgabe das letzte Abhaken zurück und ist bei einer offenen einfachen `409`; MatBiz ruft es nur auf, wenn MatDo die Aufgabe als erledigt nennt.
- Macht jemand die Aufgabe in MatDo zu einer wiederholten, rückt „erledigt" nur ihr Datum weiter, und zwar mit jedem Aufruf; sie bleibt dort offen. `completions` nennt jeden Haken mit Zeit.
- Eine einzelne Aufgabe lesen kann man nur mit `PATCH tasks/{id}` ohne Feld: Es ändert nichts und antwortet die ganze Aufgabe.
- „Projekt löschen" löscht nur, was in diesem Augenblick darin liegt. `description` wird ohne Vergleich ersetzt und nach 10000 Zeichen abgeschnitten.
- `dueDate: null` löscht in MatDo auch Uhrzeit und Wiederholung. Namen von Projekten sind ohne Groß- und Kleinschreibung eindeutig, archivierte zählen mit.
- Eine Liste nur der Projekte gibt es nicht: `GET changes` bringt alle offenen Aufgaben mit. MatBiz fragt sie nur bei der Wahl des Projekts.

**Offen.** An einem echten MatDo ist nichts geprüft. Eine zurückgespielte Kopie der Datenbank hat denselben Schlüssel und ändert dieselben Aufgaben; wer eine Kopie zum Testen startet,
trennt MatDo dort zuerst. In MatDo Abgehaktes erledigt in MatBiz nichts (nicht im Umfang). Wird der Schlüssel aus MatDo geholt und das Speichern scheitert, ist er verloren: noch einmal verbinden.
Schreibt jemand in MatDo genau in dem Augenblick in den Text, in dem MatBiz den Verweis tauscht, geht dieses Wort verloren: MatDo kennt für den Text keinen Vergleich mit dem alten Stand.

**Beim Zusammenführen mit C-07.** Beide Pakete melden das Recht `kernel.connections.manage` an (Konstante in `KernelRights`, `AddKernelRight` in `ArchiveServices` und `TaskServices`): Eine
Anmeldung und eine Konstante fallen weg. `FormCompanyGuard.WithCompany` bekommt beide Seiten; `ConnectionCardTests` und Ablauf 48 zählen dann acht Karten (`matpaper`, `matdo` vor `matai`).
Die drei gemeinsamen Dateien `ConnectionChecks`, `ConnectionServices` und `StateSettings` sind hier Zeichen für Zeichen dieselben wie dort.

**Wunsch für CLAUDE.md.** „Eine Datensatzart über eine Person der Firma meldet sich mit `personal: true` an: Ihr Titel verlässt MatBiz nicht."
