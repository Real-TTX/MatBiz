---
id: K-16
title: Client-API: Geräte-Anmeldung, `me`, `changes`, Vertrag
phase: K
lane: server
repo: MatBiz
size: L
depends: [K-03, K-04, K-05]
status: fertig
---

# K-16 · Client-API: Geräte-Anmeldung, `me`, `changes`, Vertrag

## Ziel

Unter `/api/apps/v1` entsteht die eine Tür für den Desktop-Client, das Telefon und fremde Programme: Ein Gerät meldet sich im Browser an
und bekommt einen eigenen Schlüssel `mbz_…`, `GET me` sagt ihm, was es zeigen darf, `GET changes` füllt seinen Cache. Dazu kommen die
Regeln, die danach jedes Modul benutzt: Fehlerform, `409` mit dem aktuellen Stand, `Idempotency-Key`, OpenAPI mit Vertragstest und der
Client `MatBizClient` in `MatBiz.Contracts`. U-07, D-02, D-03 und jede Modul-API (ab V-01) bauen darauf.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3 (Schichten), 4.2 (Schalten), 5.1 (`kernel.ChangeLog`), 5.4 (Geräte) und 5.5 (Client-API).
- MatDo, Stand `origin/dev` (Vorlage der Anmeldung: **jede Person bestätigt für ihr eigenes Konto**): `src/MatDo/Api/DeviceSignInApi.cs`,
  `src/MatDo/Services/Apps/AppDeviceService.cs` (mit `AppTokenHandler`), `src/MatDo/Pages/Account/Apps/Link.cshtml(.cs)` und `Index.cshtml(.cs)`,
  `src/MatDo.Web/Api/AppsApi.cs` (`AppsGroup`, `MapAppsApi(guard)`), `docs/APP-API.md`, Tests `tests/MatDo.Tests/Platform/AppSignInTests.cs`.
- MatBill, Stand `origin/dev`: `src/MatBill/Api/AppApi.cs` (Filter der Gruppe, `BodyAsync`, `Error` mit `current`, JSON-404) und `src/MatBill/Services/AppLibraryService.cs`
  (`ChangesAsync`, `SaveAsync` als Rahmen eines `PUT`). Nicht übernehmen: Dort bestätigt ein Administrator, der Schlüssel gehört keinem Menschen.
- Branch `gen2`: `tests/MatBiz.Tests/Contracts/ContractTests.cs` mit `tests/contracts/openapi-v1.json` (`MATBIZ_UPDATE_CONTRACTS=1`).

## Umfang

Sitzung 1 (Schritte 1 bis 4): Gruppe, Fehlerform, Geräte-Anmeldung, `me`. Sitzung 2 (5 bis 7): `changes`, Revision, Idempotenz.
Sitzung 3 (8 und 9): Vertrag und Client. Nach jeder Sitzung ist der Build grün und die Tests der Sitzung laufen.

1. `src/MatBiz.Web/Api/ClientApi.cs`: `ClientGroup(this IEndpointRouteBuilder)` bildet `/api/apps/v1` (kein Antiforgery, `Cache-Control: no-store`,
   Sprache aus dem Konto, sonst `Accept-Language`); `MapClientApi(this RouteGroupBuilder api, Func<RouteGroupBuilder, RouteGroupBuilder> guard)`
   hängt ein: jede Klasse unter `src/MatBiz.Web/Api/Kernel/` mit `Map(RouteGroupBuilder)` (auch `FilesApi` aus K-15), dann die API der Module
   über `MapModuleApis` aus K-05 (je Modul eine Gruppe `/<id>` aus den `IModuleApi`; `ModuleGuard` antwortet `404 module_off`), zuletzt
   `/{**rest}` als JSON-404. Der Cookie des Browsers gilt hier nie.
2. `Api/ApiProblems.cs`: ein Filter, der `BizException` (F-02) und `BizConflictException` (K-01) in die Fehlerform übersetzt; dazu
   `400 invalid_json` und `413 too_large` (Körper über 4 MB).
3. Geräte im Host unter `src/MatBiz/Devices/` (Tabellen im `HostDbContext` aus K-03, Schema `host`): Entitäten, `DeviceService` hinter `IDevices`,
   `DeviceSignInApi.MapDeviceSignIn(RouteGroupBuilder)` und das Schema `MatBizDevice` (`DeviceTokenHandler`). Der Handler sucht den Hash,
   verlangt ein aktives Konto und setzt denselben Handelnden wie eine Sitzung (`IBizHost.Actor`), dazu das Gerät. Zwischenspeicher 20 Sekunden;
   „Trennen" und jede Änderung an einem Konto leeren ihn. Schlüssel fremder Programme aus K-04 gehen durch dieselbe Tür: Beginnt der
   Schlüssel mit `mbk_`, fragt das Schema `ApiKeyService.AuthenticateAsync` (K-04) und setzt einen Akteur ohne Person mit `Channel = Key`.
4. Seiten im Host: `/Account/Devices/Link?code=WXYZ-1234` (hinter der Anmeldung, die mit dem Code zurückkommt; zeigt Client, Gerät und Code;
   „Erlauben", „Ablehnen"; ohne gültigen Code fragt sie danach, Schreibweise und Strich sind egal) und `/Account/Devices` („Verbundene
   Geräte": Client, Gerät, angelegt, zuletzt benutzt, „Trennen" mit Rückfrage). `MeApi` in `src/MatBiz.Web/Api/Kernel/` über `IClientSession`.
5. `ChangesApi` über `IChangeFeed`: liest `IChangeLog.ReadAsync` aus K-01 (Cursor `Seq`) und füllt `record` über `IChangeRecords` der Module.
6. `ApiRevision`, ein Helfer für jedes `PUT` und `DELETE` der Module: Der Körper trägt `revision`; weicht sie ab, antwortet die API
   `409 conflict` mit `current` (dem DTO, wie `GET` es liefert). Angelegt wird mit `POST …`; der Körper darf eine vom Client gewählte
   `id` (die `AppId`, eine uuid) tragen. Kommt dieselbe `id` noch einmal, antwortet die API mit dem schon angelegten Datensatz statt
   eines Fehlers: Anlegen ist so auch nach den 24 Stunden des `Idempotency-Key` wiederholbar.
7. `IdempotencyFilter` für `POST`, `PUT` und `DELETE` der Gruppe mit der Tabelle unten.
7a. **Aktionen an Belegen** (Regel für die Module, ab V-04): `POST /api/apps/v1/<modul>/<art>/{appId}/actions/{action}`; welche
   Aktionen gerade erlaubt sind, steht in `DocumentDto.Actions`. Eigene Wege wie `/issue` gibt es nicht. `docs/API.md` nennt die Regel.
8. OpenAPI unter `/openapi/v1.json` (Microsoft.AspNetCore.OpenApi; jede Route mit Namen, Schlagwort = Modul, Typen aus `MatBiz.Contracts`).
   Vertragstest als Port nach `tests/MatBiz.Tests/Contracts/ContractTests.cs`: Pfade, Operationen und Felder kommen dazu, nie weg.
9. `src/MatBiz.Contracts/Client/`: `MatBizClient` (nimmt `HttpClient`, Adresse, Schlüssel, optional Firma), `MatBizApiException(Status, Code,
   Message, Field, Current)`, `MatBizJson` (Quellgenerator, camelCase, Enums als Text), ohne ASP.NET, trimmbar. Methoden: `StartDeviceAsync`,
   `PollDeviceAsync`, `DisconnectAsync`, `MeAsync`, `ChangesAsync` und `GetAsync<T>`, `PutAsync<T>`, `PostAsync<T>`, `DeleteAsync`,
   `GetFileAsync` für die Module. Dazu `docs/API.md` (deutsch): Anmeldung, Kopfzeilen, Fehler, `me`, `changes`, Regeln der Modul-Endpunkte.
10. In jeder Sitzung: Texte in `src/MatBiz.Web/Resources/Texts/api.de.json` und `api.en.json`, die der beiden Seiten in `host.*.json`.

### Daten

Im Kontext der Konten (`HostDbContext`, Schema `host`, aus K-03), `internal`. `DeviceCode` und `Device` gehören einer Person und tragen keine `CompanyId`.

- `DeviceCode`: `DeviceCodeHash` (64, eindeutig), `UserCode` (9), `Client` (40), `DeviceName` (120), `Platform` (20), `State` (`Pending`,
  `Allowed`, `Denied`), `AccountId?`, `ExpiresAt`, `FetchedAt?`. `StartAsync` räumt Zeilen weg, die seit einem Tag abgelaufen sind.
- `Device`: `AppId`, `AccountId`, `Client`, `DeviceName`, `Platform`, `TokenHash` (64, eindeutig), `LastUsedAt`, `LastIpAddress`; eindeutig
  je `(AccountId, Client, DeviceName)`: Wer sich am selben Rechner neu anmeldet, ersetzt das alte Gerät.
- `kernel.IdempotencyKey`: `ActorKey`, `Key` (höchstens 100), `Method`, `Path`, `BodyHash`, `Status`, `Response` (jsonb), `CreatedAt`;
  eindeutig je `(ActorKey, Key)`; nach 24 Stunden gelöscht.

### Dienste (Business)

- `IDevices` (Host): `StartAsync(client, deviceName, platform, baseUrl, ct)`, `PollAsync(deviceCode, ct)` → `Pending`, `Token`, `Denied`
  oder `Expired`, `FindAsync(userCode, ct)`, `DecideAsync(userCode, allow, ct)`, `ListMineAsync(ct)`, `ListAllAsync(ct)` (für die Karte „Geräte", C-10),
  `RevokeAsync(deviceId, ct)` (nur eigene Geräte), `RevokeAnyAsync(deviceId, ct)` (nur Verwalter der Installation, jedes Gerät, mit
  Audit-Eintrag `connections.device.revoked` über K-14; C-10 trennt damit Geräte anderer Personen). Schlüssel: `mbz_` + 32 Zufallsbytes als Base64-URL. Gespeichert wird nur SHA-256 (hex, klein), auch vom
  `deviceCode`. Ausgegeben wird genau einmal: `FetchedAt` per `ExecuteUpdate`, eine zweite gleichzeitige Abfrage geht leer aus.
- `IClientSession.MeAsync(ct)` → `MeDto` aus Person, Firmen, Rechten (K-04) und eingeschalteten Modulen mit `Features` (K-05). Ein Modul
  kann ein Feature an eine Bedingung knüpfen: Naht `IFeatureCheck` (`Module`, `IsAvailableAsync(feature, ct)`), gebraucht von C-06.
- `IChangeFeed.ReadAsync(string? since, ct)` → `ChangesDto`. `IChangeRecords` (in `MatBiz.Kernel`): `RecordType`, `ReadPermission`,
  `ReadAsync(IReadOnlyList<Guid> ids, ct)`; ein Modul meldet je Datensatzart eine Umsetzung an, die dasselbe DTO liefert wie sein `GET`.

### Schnittstellen

Wege relativ zu `/api/apps/v1`. Kopfzeilen: `Authorization: Bearer mbz_…`; `X-MatBiz-Company: <AppId der Firma>` (fehlt sie, gilt die einzige
Firma der Person, bei mehreren die zuletzt im Web gewählte); `Idempotency-Key` (am besten eine uuid).

| | |
|---|---|
| `POST device/start` (ohne Schlüssel) | `{ client: "matbiz-desktop" \| "matbiz-ios", deviceName: "ANNA-PC", platform?: "windows" }` → `200 { deviceCode, userCode: "WXYZ-1234", verificationUrl: "<Adresse>/Account/Devices/Link?code=WXYZ-1234", interval: 3, expiresIn: 600 }`. Adresse: `MAT_PUBLIC_URL`, sonst die der Anfrage. Code: vier Buchstaben ohne `O`, `I`, `L`, Strich, vier Ziffern. |
| `POST device/poll` (ohne Schlüssel) | `{ deviceCode }` → `428 authorization_pending`, solange niemand entschieden hat; `200 { token, accountName }` genau einmal; `400 access_denied`; `400 expired_token` (abgelaufen, unbekannt, schon abgeholt, Konto gesperrt). |
| `DELETE device` | Das Gerät meldet sich selbst ab („Trennen" im Client, D-02): `204`, der Schlüssel gilt sofort nicht mehr. |
| `GET me` | `{ person: { id, name, email, language, timeZone }, device: { id, client, name }, server: { name, version, time }, companies: [ { id, name } ], company: { id, name, country, currency }, rights: [ "contacts.read", … ], modules: [ { id, name, area, icon, order } ], features: [ "contacts.groups", … ] }`. `rights`, `modules`, `features` gelten für die Firma der Anfrage; ein Modul, das aus ist oder für das die Person kein Recht hat, kommt nicht vor. |
| `GET changes?since=<cursor>` | `{ cursor, hasMore, full, changes: [ { module, type, id, revision, deleted, changedAt, record } ] }`, höchstens 2000 Einträge, je Datensatz nur der neueste; `record` fehlt bei `deleted: true`. Ohne oder mit unbrauchbarem Cursor `full: true`: Der Client verwirft seinen Cache dieser Firma. Der Cursor ist undurchsichtig und gilt für eine Firma. |
| Fehler | `application/problem+json`: `{ type, title, status, detail, code, field?, problems?, current? }`; `code` fest und englisch, `detail` in der Sprache der Person. Die beiden `device`-Aufrufe tragen zusätzlich `error` (= `code`) und `message` (= `detail`), weil MatKit und `MatDeviceClient` (U-07) diese Felder lesen. |
| Feste Codes | `400 invalid_json`, `401 unauthorized` (mit `WWW-Authenticate: Bearer`), `403 forbidden`, `403 company_forbidden`, `404 not_found`, `404 module_off`, `409 conflict` (mit `current`), `409 idempotency_in_progress`, `413 too_large`, `422 invalid` (mit `field`), `422 idempotency_mismatch`, `429 rate_limited` |
| Rechte, Grenzen | Keine eigenen Rechte: Ein Gerät hat die Rechte seiner Person; jede Person erlaubt und trennt Geräte für sich selbst, ein Verwalter der Installation über `RevokeAnyAsync` auch fremde. `start` und `poll` zusammen 30 je Minute und Adresse, alle anderen Aufrufe 600 je Minute und Schlüssel. |
| Erweiterungspunkte | `IChangeRecords` (Module), `guard` von `MapClientApi` (Host, später MatCloud in X-01) |

## Nicht im Umfang

- Die Endpunkte der Module (ab V-01, V-02): Jedes Modulpaket baut seine API, seine `IChangeRecords` und seine Datei in `MatBizClient`.
- `kernel.ChangeLog`, `IChangeLog` und die Spalte `Revision` (K-01); Rollen, Rechte und Schlüssel fremder Programme (K-04); der Wächter
  für ausgeschaltete Module (K-05); Webhooks und der Ereigniskatalog mit `tests/contracts/events.json` (K-07).
- `MatDeviceClient` und die Schlüsselablage auf dem Gerät (U-07); „Verbindungen" im Client (D-02); Cache und Abgleichschleife (D-03);
  Entwürfe ohne Netz (D-09); Anmeldung über MatIdentity (C-02); der Plattform-Vertrag unter `/api` (F-05, C-01); SSE.

## Fertig, wenn

- [x] `DeviceSignInTests` (Port von `AppSignInTests` aus MatDo): `A_device_waits_is_allowed_gets_its_token_once_and_the_token_works`,
      `A_denied_device_gets_access_denied`, `An_expired_or_unknown_code_is_expired_and_the_page_asks_for_the_code`,
      `The_same_device_signing_in_again_replaces_the_old_one_and_disconnecting_ends_it`, `The_link_page_comes_back_after_the_sign_in`,
      `No_token_a_wrong_token_a_cookie_or_a_locked_account_answer_401`; neu: `A_device_disconnects_itself`,
      `Neither_a_token_nor_a_device_code_is_stored_in_plain_text`.
- [x] `MeTests`: `Me_names_only_modules_that_are_on_and_allowed`, `Switching_a_module_off_removes_it_and_its_features`,
      `Rights_follow_the_company_of_the_request`, `A_company_of_somebody_else_is_forbidden`, `A_feature_follows_its_check`.
- [x] `ChangesTests` mit einem Testmodul: `The_feed_names_what_changed_and_what_was_deleted`, `The_feed_pages_at_2000_and_loses_no_entry`,
      `A_transaction_that_commits_late_is_not_skipped`, `A_cursor_of_another_company_answers_full`,
      `Records_the_person_may_not_read_do_not_appear`, `Entries_of_a_module_that_is_off_are_left_out`.
- [x] `RevisionTests`: Ein `PUT` mit alter `revision` antwortet `409` mit `current`, nichts ist gespeichert. `IdempotencyTests`: Derselbe
      Schlüssel mit demselben Körper liefert dieselbe Antwort und legt nichts doppelt an, mit anderem Körper `422 idempotency_mismatch`.
      `A_create_with_a_known_client_id_answers_the_existing_record` (auch ohne `Idempotency-Key` und nach 24 Stunden).
- [x] Jeder Fehler unter `/api/apps/v1` hat die feste Form und ist nie eine HTML-Seite oder die Anmeldeseite (Test über 401, 404, 413, 429).
- [x] `/openapi/v1.json` ist gültig, `ContractTests.The_client_API_stays_backward_compatible` ist grün, `tests/contracts/openapi-v1.json` ist
      eingecheckt; `FilesApi` aus K-15 ist eingehängt und hat einen API-Test.
- [x] `MatBizClientTests` fahren Anmeldung, `me` und `changes` mit `MatBizClient` gegen die `WebApplicationFactory`; unbekannte Felder und
      Enum-Werte lassen den Client nicht scheitern; `MatBiz.Contracts` hängt weder an ASP.NET noch an EF Core (Architekturtest).
- [x] Ende zu Ende (`tests/e2e`): Gerät starten, im Browser als `admin@example.com` den Code erlauben, `me` mit dem Schlüssel lesen, unter
      „Verbundene Geräte" trennen, danach `401`. Beide Seiten sind bei 390 px bedienbar.
- [x] Test `An_administrator_revokes_a_device_of_another_person_with_an_audit_entry`: danach `401`; ohne Verwalterrolle wird
      `RevokeAnyAsync` abgelehnt, `RevokeAsync` trennt kein fremdes Gerät.
- [x] Texte deutsch und englisch, Build ohne Warnung, Architekturtests grün und um zwei Regeln ergänzt (F-04): kein `HttpContext` unterhalb
      von `Api/` und den Seiten; jeder Endpunkt unter `/api/apps/v1/<id>` gehört einem Modul, alle übrigen liegen in `Api/Kernel/`.

## Hinweise

- **Entscheidung des Inhabers** (README, Entscheidung 8): Die Geräte-Anmeldung wird jetzt selbst gebaut und mit MatPlatform 3.0 auf
  `MatDeviceSignIn` umgestellt. Wege, Felder und Statuscodes bleiben deshalb genau wie in MatDo und `Matthix.Apps/docs/LOGIN.md`, Schritt 4.
- **Cursor und späte Transaktionen:** `IChangeLog` liest nur Zeilen, deren Vorgang abgeschlossen ist (`Txid`, K-01); der Strom liest nie
  daran vorbei. Das Protokoll wird hier nicht gekürzt: Eine volle Antwort beginnt bei null und liefert jeden Datensatz einmal in seinem
  heutigen Stand. Hat eine Datensatzart keine `IChangeRecords`, kommt ihr Eintrag ohne `record`, und der Client holt ihn über das Modul.
- Die Firma steht in einer Kopfzeile, damit die Wege der Module überall gleich bleiben und der Client die Firma im Titel wechseln kann
  (D-02). Eine Änderung des Passworts trennt keine Geräte (wie in MatDo); „Trennen" und ein gesperrtes Konto beenden den Schlüssel sofort.
- Die Karte „Geräte" auf der Seite „Verbindungen" baut C-10 mit `IConnectionCard` aus C-04 und `IDevices.ListAllAsync`; dieses Paket
  liefert nur die Dienste (`ListAllAsync`, `RevokeAnyAsync`) und keine eigene Karte. Der Katalog (`Matthix.Apps/data/inventory/MatBiz.json`) gehört C-09.

### Umsetzung (K-16)

- **Gruppe und Rand:** `ClientApi.ClientGroup()` / `MapClientApi(guard)` in `src/MatBiz.Web/Api/ClientApi.cs`, vom Host über
  `MapMatBizWeb(ClientApiGuard.Require, api => api.MapDeviceSignIn())` eingehängt. Jede statische Klasse in `Api/Kernel` mit
  `Map(RouteGroupBuilder)` hängt sich selbst ein (auch `MailApi`, `MenuApi`, `FilesApi`), danach `MapModuleApis`. Die alte vorläufige Gruppe in
  `MatBizWeb` ist weg; die Tests hängen keine Kern-API mehr per `IStartupFilter` ein (nur `FieldsFactory` für seine Test-API `things`).
  `UseClientApi()` (nach `UseRouting`) ist der Rand: `no-store`, 4 MB (`BodyLimit` für größere, `FilesApi` hat sie), `400 invalid_json`,
  `413 too_large`, jeder Fehler ohne Körper wird zur Problemform, eine Ausnahme `500 error` als JSON.
- **Abweichung `/{**rest}`:** Es gibt keinen Fang-alles-Weg: Er hätte jedem falschen Verb eines bestehenden Wegs `404` statt `405` gegeben.
  Den JSON-404 für unbekannte Wege liefert der Rand.
- **Abweichung Fehlercodes:** Eine Regel, die nein sagt, ist jetzt `422` mit ihrem eigenen `code` (`required`, `invalid_iban` …), nicht mehr
  `400`; `CompanyApi.Run` und `FilesApi.Run` nutzen `ApiProblems`, `SettingsApi` antwortet `422 invalid`. Die Tests von K-02 bis K-20 sind
  angepasst. Konflikte (`conflict`, `type_fixed`, `key_taken`, `role_*`, `module_requires`, `module_required_by`) sind `409`.
- **Enums als Text** in jeder JSON-Antwort (`ConfigureHttpJsonOptions` mit `JsonStringEnumConverter`), wie `MatBizJson` sie liest;
  `PageKit.Json` der Tests liest sie genauso.
- **Anmeldung im Host:** Standard-Schema ist `matbiz.select`: Wege unter `/api/apps/v1` gehen an `MatBizDevice` (`DeviceTokenHandler`,
  `mbz_…` und `mbk_…`), alles andere an den Cookie. `StandaloneBizHost` macht in der Client-API den Handelnden nur aus dem Schlüssel
  (Kanal `Device` bzw. `Key`), die Firma kommt aus `X-MatBiz-Company`; eine verbotene Firma antwortet vor allem anderen
  `403 company_forbidden` (`ClientApiGate`). Der Zwischenspeicher der Geräte ist ein `IDatabaseCache` (K-19) und folgt den Epochen von
  `SessionCache` (jede Änderung am Konto).
- **Abweichung `IFeatureCheck`:** Die Bedingung eines Features ist die Naht `IFeatureCondition` aus K-05 (`Feature<TCondition>`), die auch
  C-06 nennt; eine zweite Naht gibt es nicht. `me` fragt sie über `IModules.FeaturesAsync`.
- **`changes`:** `IChangeFeed` (Kern) liest `IChangeLog`; der Cursor trägt Firma, Position und einen Fingerabdruck aus eingeschalteten
  Modulen und Rechten: Ändert sich das, kommt `full: true` (so fehlt nach dem Wiedereinschalten nichts). Auch die Datensätze des Kerns
  (Firma, Rollen, Zustand der Module …) stehen im Strom, ohne `record`. Fehlt ein Datensatz in der Antwort seines `IChangeRecords`, gilt er
  als gelöscht.
- **Für Module (ab V-01):** `IChangeRecords` je Datensatzart mit `services.AddChangeRecords<T>()`; `ApiRevision.ChangeAsync` für `PUT`/`DELETE`
  (Konflikt → `409` mit `current`), `ApiRevision.CreateAsync` für `POST` mit `id` des Clients; `IdempotencyFilter` sitzt schon auf der Gruppe.
  Ein Testmodul dafür steht in `tests/MatBiz.Tests/Client/ClientFactory.cs`. `MatBizClient.GetAsync/PostAsync/PutAsync` nehmen eine
  `JsonTypeInfo<T>` aus dem Quellgenerator des Clients (trimmbar); `MatBizClient.Json(body, typeInfo)` macht den Körper.
- **Contracts:** `MatBiz.Contracts` ist trimmbar (`IsTrimmable`); `BizJson` und die JSON-Methoden von `EventEnvelope` tragen deshalb
  `RequiresUnreferencedCode` (nur der Server nutzt sie). Version 0.17.0.
- **Vertrag:** `tests/contracts/openapi-v1.json` ohne das Beispielmodul `sample` (nur Entwicklung und Tests). Jede Operation hat einen
  Namen (`kernel.getCompanyBankAccountsById`, `sample.getSampleNotes`) und ihr Modul als Schlagwort.
- **Nachtrag aus D-03:** Der Cursor trägt auch einen Stempel der Zeile, an der er steht (`IChangeLog.StampAsync`). Gibt es sie nicht mehr
  oder steht unter ihrer Nummer etwas anderes (Sicherung zurückgespielt, Datenbank auf einem früheren Stand), kommt `full: true`. Eine
  Rücksicherung setzt `Txid` aller Zeilen auf 1: Die Nummern stammen vom alten Server und könnten hier noch in der Zukunft liegen. Ein
  `Idempotency-Key` ohne Antwort ist nach zehn Minuten wieder frei (`IdempotencyStore.LongestCall`), nicht erst nach 24 Stunden.
