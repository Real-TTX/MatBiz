---
id: K-17
title: Benachrichtigungen und „Zu erledigen"
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-07, K-11]
status: fertig
---

# K-17 · Benachrichtigungen und „Zu erledigen"

## Ziel

Der Kern sagt Menschen, was sie betrifft, auf zwei Wegen: **Benachrichtigungen** entstehen aus Ereignissen, die eine Person abonniert hat
(Glocke mit Zähler, Liste, „gelesen"), und **„Zu erledigen"** ist eine leichte Liste offener Punkte, die Module melden (überfällige
Rechnung, ablaufendes Angebot) oder die eine Person sich selbst notiert. Die Startseite „Heute" (K-18), die Automatisierung (E-14) und
die Bindung an MatDo (C-08) bauen darauf auf.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3 (Schichten), 4.2 (ausgeschaltete Module), 4.3 (Ereignisse) und 9 (Aufgaben: MatDo, sonst
  „Zu erledigen" im Kern).
- Branch `gen2`: `src/Modules/MatBiz.Modules.Notifications/Services/NotificationDispatcher.cs` (aus jedem Ereignis werden Benachrichtigungen:
  je Abonnent einmal, nie für den Handelnden selbst, nie für ein Modul, das die Person nicht lesen darf, ein doppelt zugestelltes Ereignis
  benachrichtigt nicht doppelt; `CleanUpAsync`), `Services/NotificationService.cs` (`UnreadCountAsync`, `ReadAsync`, `ReadAllAsync`,
  `SubscribableAsync`, `SetSubscriptionsAsync`, `UnreadBadge`), `Data/NotificationsDbContext.cs`, `Api/NotificationsApi.cs`, die Seiten
  `Areas/notifications/Pages/Index` und `Settings`.
- Branch `gen2`: `tests/MatBiz.Tests/Integration/NotificationsTests.cs` (drei Tests, werden übernommen).
- Branch `gen2`: `src/Modules/MatBiz.Modules.Tasks/Data/TasksDbContext.cs` (`TaskItem` mit `ReferenceType`, `ReferenceId`, `ReferenceLabel`)
  nur als Anregung für den Verweis auf einen Datensatz; das Modul „Aufgaben" selbst wird nicht übernommen.
- `docs/rebuild/mockups/01-heute.html`, Karte „Zu erledigen" (Symbol, Titel, zweite Zeile, ein Knopf je Punkt, Zähler, „Alle Aufgaben").

## Umfang

1. **Daten** im `KernelDbContext` (unten) mit Migration; je Entität eine `IEntityTypeConfiguration` in `src/MatBiz.Kernel/Notifications/`
   und `src/MatBiz.Kernel/Todos/`.
2. **Benachrichtigungen:** `NotificationDispatcher` als Port aus Generation 2, angemeldet als Handler für alle Ereignisse
   (im Manifest `kernel` des Kerns: `On<NotificationDispatcher>("*")`, Umschlag `EventEnvelope`; Typen aus K-05, Zustellung K-07). Der Titel kommt aus `IEventCatalog`
   (Textschlüssel, in der Sprache der Person beim Anzeigen), die zweite Zeile aus `name`, `title` oder `number` der Nutzlast. Regeln wie
   in der Vorlage; neu: Ein Ereignis eines Moduls, das in der Firma aus ist, benachrichtigt niemanden, und abonnieren lässt sich nur, was
   an ist und was die Person lesen darf.
3. **„Zu erledigen":** Dienst `ITodos` und die Naht `ITodoSource`, über die ein Modul seine Punkte meldet. Ein Hintergrunddienst
   `TodoRefresher` ruft stündlich und einmal nach dem Start je Firma die Quellen der eingeschalteten Module auf, als Handelnder ohne
   Person (`IBizHost.RunAs` mit `BizChannel.System`). Ein Modul darf Punkte auch direkt in einem Ereignis-Handler melden und schließen.
4. **Oberfläche** in `src/MatBiz.Web/Pages/Notifications/` und `Pages/Todos/` (Seiten des Kerns, keine Area): `/Notifications` (Liste,
   ungelesene zuerst, Klick öffnet den Datensatz und markiert als gelesen, „Alle als gelesen markieren"), `/Notifications/Settings`
   (Ereignisse je Modul mit Schaltern), `/Todos` (Titel „Aufgaben"; Toolbar mit „Neu", Filter offen/erledigt/meine, Tabelle, Pager) und
   `/Todos/Edit` (eigene Punkte: Titel, Fällig, Notiz, Zuständig). Die Partial `_TodoList.cshtml` (Symbol, Titel, zweite Zeile, Knopf)
   nutzt K-18 für die Karte „Zu erledigen" auf „Heute".
5. **Menü** (Nähte aus K-11): der Eintrag „Aufgaben" nach „Heute" über `AddKernelMenuEntry` (`Place = Top`) mit einem `IMenuBadge` für die
   offenen, fälligen Punkte; die Glocke mit dem Zähler der ungelesenen Benachrichtigungen kommt in die Partial `_Topbar.cshtml` des Hosts.
6. **API** in `src/MatBiz.Web/Api/Kernel/NotificationsApi.cs` und `TodosApi.cs`, je mit `Map(RouteGroupBuilder api)`; K-16 hängt alle
   Klassen dieses Ordners ein.
7. Texte in `notifications.de.json`, `notifications.en.json`, `todos.de.json`, `todos.en.json` unter `src/MatBiz.Web/Resources/Texts/`.

### Daten

Schema `kernel`, Entitäten `internal`, Spalten aus ARCHITECTURE 5.1.

- `Notification`: `AccountId`, `EventId` (uuid), `EventType`, `Module`, `Reason` (`subscription`, `assigned`), `TitleKey`, `Body` (höchstens 500),
  `RecordType`, `RecordId` (uuid), `Icon`, `ReadAt?`. Eindeutig je `(AccountId, EventId)`: Das hält die Zustellung idempotent. Kein Eintrag
  im Änderungsprotokoll und kein Audit (`INotInChangeLog`, `INotAudited` aus K-01); ein Client fragt `GET notifications`.
- `NotificationSubscription`: `AccountId`, `EventType`; eindeutig je `(CompanyId, AccountId, EventType)`.
- `Todo`: `Key` (höchstens 200, leer bei eigenen Punkten), `Module` (leer bei eigenen), `Kind` (z. B. `invoice.overdue`), `TitleKey`, `Args`
  (jsonb, Werte für Titel und zweite Zeile), `Title` und `Note` (nur eigene Punkte), `RecordType`, `RecordId`, `ActionKey` (Text des Knopfs),
  `ActionHref` (lokaler Pfad), `Icon`, `Severity` (`Info`, `Warn`, `Urgent`), `DueDate?`, `Permission` (Recht, das den Punkt sichtbar macht),
  `AssigneeAccountId?`, `State` (`Open`, `Done`), `ClosedAt?`, `ClosedBy` (`Person`, `Module`). Eindeutig je `(CompanyId, Key)` für nicht
  leere Schlüssel; Index auf `(CompanyId, State, DueDate)`.

### Dienste (Business)

DTOs in `src/MatBiz.Contracts/Notifications/` und `…/Todos/`; alle Dienste handeln für `IBizHost.Actor`.

- `INotifications`: `ListAsync(NotificationQuery q, ct)` → Seite von `NotificationDto`; `UnreadCountAsync(ct)`; `ReadAsync(Guid id, ct)`;
  `ReadAllAsync(ct)`; `SubscribableAsync(ct)` → `SubscribableEventDto(Type, Description, Module, ModuleName, Subscribed)`;
  `SetSubscriptionsAsync(IReadOnlyCollection<string> types, ct)`.
- `ITodos`: `ListAsync(TodoQuery q, ct)` (nur Punkte, deren `Permission` die Person hat, eigene und ihr zugewiesene; ausgeschaltete Module
  fehlen); `OpenCountAsync(ct)`; `CreateAsync(TodoInput, ct)`, `UpdateAsync(Guid id, TodoInput, long revision, ct)` und `DeleteAsync` nur für
  eigene Punkte; `CloseAsync(Guid id, ct)`; `ReopenAsync(Guid id, ct)`.
- `ITodoSink` (für Module, in `MatBiz.Kernel`): `RaiseAsync(TodoSignal signal, ct)` legt den Punkt zu `signal.Key` an oder aktualisiert ihn;
  `ResolveAsync(string key, ct)` schließt ihn (`ClosedBy = Module`); `ResolveMissingAsync(string module, string kind,
  IReadOnlyCollection<string> liveKeys, ct)` schließt alle Punkte einer Art, die die Quelle nicht mehr nennt.
- `ITodoSource` (Naht, in `MatBiz.Kernel`): `string Module`, `Task RefreshAsync(ITodoSink sink, ct)`. Der Kern ruft nur Quellen
  eingeschalteter Module auf.
- `NotificationOptions` (Abschnitt `Notifications`): `KeepDays` (Standard 30, 1 bis 365) für gelesene Benachrichtigungen; als Einstellung
  in der Oberfläche erst mit K-09.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Notifications`, `/Notifications/Settings`, `/Todos`, `/Todos/Edit` |
| API | `GET /api/apps/v1/notifications?unread=`, `POST …/notifications/{id}/read`, `POST …/notifications/read-all`, `GET` und `PUT …/notifications/subscriptions`, `GET …/todos?state=&mine=`, `PUT …/todos/{id}` (eigene, mit `revision`), `DELETE …/todos/{id}`, `POST …/todos/{id}/close`, `POST …/todos/{id}/reopen` |
| Rechte | keine eigenen: Benachrichtigungen bekommt jede angemeldete Person; einen Punkt sieht, wer sein `Permission` hat und die Datensatzart lesen darf (seit V-06, wie bei den Benachrichtigungen; Ausnahme: `decideRight` der Datensatzart), oder wem er zugewiesen ist |
| Ereignisse | veröffentlicht: `kernel.todo.created`, `kernel.todo.changed` (Titel, Fällig, Zuständig, wieder geöffnet), `kernel.todo.done` (mit `closedBy`), `kernel.todo.removed`; Nutzlast: Id, Schlüssel, Art, Titel in der Sprache der Firma, Fällig, Datensatz, Zuständig. Behandelt: alle Ereignisse (für Benachrichtigungen) |
| Einstellungen | `Notifications:KeepDays` (Konfiguration) |
| Erweiterungspunkte | `ITodoSource`, `ITodoSink` (Module) |

## Nicht im Umfang

- Die Karte „Zu erledigen" und die Kacheln auf „Heute" (K-18, nutzt `ITodos` und `_TodoList`).
- Die Quellen der Module: überfällige Rechnung und Mahnvorschlag (V-10), ablaufendes Angebot (V-06), erwarteter Wareneingang (W-03),
  Voranmeldung (S-01), E-Rechnungen im Eingang (W-04). Dieses Paket liefert nur die Naht und eine Testquelle.
- Punkte nach MatDo schieben (C-08, hört auf die vier Ereignisse `kernel.todo.…`); Regeln „Ereignis → Punkt" (E-14).
- Benachrichtigungen per Mail (K-20 liefert den Mail-Dienst; den Versand von Benachrichtigungen baut P-02), Push auf
  Geräte und Hinweise in der Taskleiste (D-08).
- Ein Aufgabenmodul mit Kommentaren, Prioritäten und Arbeitsabläufen wie in Generation 2: Dafür ist MatDo da.

## Fertig, wenn

- [x] `NotificationsTests` (Port): `Subscribers_and_assignees_are_told_once_with_a_link_to_the_record`,
      `Nobody_is_told_about_what_they_did_themselves_nor_about_another_persons_messages`, `A_key_belongs_to_no_person`.
- [x] Neu: `An_event_delivered_twice_tells_nobody_twice`, `Events_of_a_module_that_is_off_tell_nobody`,
      `Only_events_of_modules_the_person_may_read_can_be_subscribed`, `Read_notifications_older_than_the_limit_are_removed`.
- [x] `TodoTests` (gegen PostgreSQL): `Raising_the_same_key_twice_keeps_one_item_and_updates_it`, `Resolving_closes_it_as_the_module`,
      `What_a_source_no_longer_names_is_closed`, `An_item_a_person_closed_is_not_reopened_by_the_next_refresh`,
      `A_person_without_the_right_does_not_see_the_item`, `Items_of_a_module_that_is_off_are_hidden_and_come_back`,
      `Another_company_never_sees_the_item`.
- [x] `TodoRefresherTests`: Der Dienst ruft eine Testquelle je Firma auf, überspringt ausgeschaltete Module, und ein Fehler einer Quelle
      hält die anderen nicht auf (er steht im Protokoll).
- [x] Die Glocke zeigt die Zahl der ungelesenen Benachrichtigungen, der Menüeintrag die Zahl der offenen, fälligen Punkte; ein Seitentest
      prüft beide Zähler.
- [x] Ende zu Ende (`tests/e2e`): Ereignis abonnieren, Ereignis auslösen, Benachrichtigung öffnen (gelesen); eigenen Punkt anlegen und
      abhaken. Alle vier Seiten sind bei 390 px bedienbar.
- [x] Die vier Ereignisse `kernel.todo.…` stehen im Ereigniskatalog; der Vertragstest der Ereignisse ist grün (`tests/contracts/events.json`).
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Titel werden nicht als fertiger Satz gespeichert, sondern als Textschlüssel mit Werten (`TitleKey`, `Args`): Jede Person liest sie in
  ihrer Sprache, und eine Branche kann Begriffe tauschen (K-06). Nur eigene Punkte tragen freien Text.
- Der Schlüssel eines gemeldeten Punkts ist stabil und sprechend, z. B. `invoicing.invoice.overdue:<AppId>`. Hat eine Person ihn von Hand
  geschlossen, bleibt er zu, bis das Modul ihn auflöst; erst ein neuer Anlass (neuer Schlüssel oder erneutes Melden nach `ResolveAsync`)
  öffnet wieder einen Punkt. So kommt Abgehaktes nicht stündlich zurück.
- `ActionHref` nimmt nur lokale Pfade (beginnt mit `/`, kein `//`). Der Sprung zum Datensatz einer Benachrichtigung wird beim Anzeigen
  über die Verweise aus K-13 aufgelöst; ist K-13 noch nicht da, bleibt die Zeile ohne Sprungziel.
- Der stündliche Lauf ist bewusst einfach. Einen gemeinsamen Planer für Hintergrundläufe je Firma baut P-01;
  bis dahin wird der `TodoRefresher` nicht ausgebaut.
- Ob ein Punkt im Änderungsstrom für Clients erscheint, entscheidet K-16 (`IChangeRecords` für `kernel.todo`); ist K-16 zusammengeführt,
  wird die Umsetzung hier mitgeliefert.

### Umsetzung (K-17)

- **Lesen eines Moduls:** Eine Person darf ein Modul lesen, wenn sie Verwalter ist, das Modul in der Firma kein Recht erklärt oder sie eines
  seiner Rechte hat (`NotificationRules.MayRead`); für den Kern heißt das: eines der Rechte `kernel.*`. Erklärt die Datensatzart des
  Ereignisses (`RecordType(…)`) ein Recht, braucht der Empfänger auch das. Abonnieren lässt sich nur, was `IEventCatalog` für die Firma
  zeigt (Kern und eingeschaltete Module) und die Person lesen darf; der Dispatcher prüft beim Zustellen dasselbe noch einmal. Über eine
  Aufgabe (`kernel.todo.*`) hört ein Abonnent nur, wenn er sie sieht (`TodoService.SeesAsync`); die Ereignisse des Kerns abonnieren also nur
  Personen mit einem Recht `kernel.*` (Verwaltung), alle anderen erfahren von Aufgaben über die Zuweisung.
- **Zuweisung:** `assigned` kommt aus `kernel.todo.created` und `kernel.todo.changed` mit `assigneePersonId` (statt der Aufgaben aus
  Generation 2), einmal je Punkt und Person.
- **Zweite Zeile eines Punkts:** der Textschlüssel des Titels mit `.Line` dahinter, wenn der Katalog ihn hat, mit denselben Werten (`Args`
  ist eine JSON-Liste von Texten für `{0}`, `{1}` …). Passen die Werte nicht zum Text, steht der Text ohne sie da.
- **Sprung zum Datensatz:** `/Notifications?handler=Open` markiert gelesen und leitet über `IRecordLinks.HrefOf` (K-13) auf die Seite des
  Datensatzes; ohne Datensatz oder bei ausgeschaltetem Modul zurück zur Liste. Der Kern erklärt die Datensatzart `kernel.todo` mit
  `/Todos/Edit?id={id}`, damit Verweise und `/Open` auch Aufgaben finden. K-18 bekommt `ITodos` und die Partial `Pages/Shared/_TodoList.cshtml` (Modell `IReadOnlyList<TodoDto>`).
- **Abweichungen:** zusätzlich `ITodos.GetAsync`/`DueCountAsync` (Zähler am Menü), `GET todos/{id}` und `POST todos` (eigene Punkte über
  die API, mit wählbarer `id` wie `ApiRevision.CreateAsync`); `TodoInput.Revision` für `PUT`. Ein Schlüssel ohne Person bekommt bei
  den Benachrichtigungen `422 no_person` (Generation 2: 400). Die Testquelle ist `SampleTodos` im Beispielmodul (Notiz ohne Text); dafür
  erklärt das Beispielmodul seine Ereignisse `sample.note.saved` und `sample.note.deleted` jetzt im Manifest.
- **Plattform (C-01):** Kachel `openTodos` (offene Punkte aller aktiven Firmen) und Liste `todos` (je Modul eine Zeile mit der Zahl, eigene
  Punkte zusammen), nur Arten und Zahlen.
- P-02 (Benachrichtigungen per Mail) kann auf `kernel.Notification` aufsetzen; der Dispatcher legt die Zeilen an, Mail gehört P-02.
