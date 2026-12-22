---
id: K-07
title: Ereignisse, Outbox-Zustellung, Webhooks
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-05]
status: fertig
---

# K-07 · Ereignisse, Outbox-Zustellung, Webhooks

## Ziel

Was `BizDbContext` in die Outbox eines Moduls schreibt (K-01), kommt nach diesem Paket an: bei den Ereignis-Handlern der Module, die in der
Firma des Ereignisses eingeschaltet sind, und bei den Webhooks dieser Firma, signiert mit HMAC. Zugestellt wird mindestens einmal, mit
wachsender Pause nach einem Fehler. Der Ereigniskatalog ist ein Vertrag mit Test. Darauf bauen Lager (W-01), Benachrichtigungen (K-17) und
Automatisierung (E-14).

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.2 (Handler eines ausgeschalteten Moduls laufen nicht), 4.3 Punkt 2 und 5.1.
- Branch `gen2`: `src/MatBiz.Web/Platform/Events.cs` (`EventDispatcher`, `WebhookSender`, `WebhookSignature`; `EventReplay` wird nicht
  übernommen), `src/MatBiz.Sdk/Events/Events.cs` (`EventEnvelope`, `IEventHandler`, `IEventPublisher`),
  `src/MatBiz.Web/Platform/EventCatalog.cs` (`EventCatalog.Describe`, `Fields`, `Sample`).
- Branch `gen2`: `src/MatBiz.Web/Data/Entities/Platform.cs` (`WebhookSubscription`, `WebhookDelivery`, `DeliveryState`),
  `src/MatBiz.Web/Pages/Admin/Webhooks/Edit.cshtml.cs` (Geheimnis einmal zeigen, erneuern, Test senden), `Pages/Admin/Events.cshtml.cs`,
  `src/MatBiz.Web/Services/MaintenanceService.cs` (Aufräumen nach 14 Tagen); Tests `tests/MatBiz.Tests/Integration/PlatformTests.cs`,
  `tests/MatBiz.Tests/Platform/SettingsAndPluginTests.cs`, `tests/MatBiz.Tests/Contracts/ContractTests.cs`, `tests/contracts/events.json`.
- Paket K-01 (`OutboxMessage` je Schema, `Publish`, `BizJson`, `KernelDbContext`), K-05 (Manifest: Ereignisse, Handler, Zustand je Firma).

## Umfang

1. **Umschlag und Verträge.** `EventEnvelope` (als Typ von K-05 angelegt, in `src/MatBiz.Contracts/Events/EventEnvelope.cs`) bekommt
   hier sein Verhalten: `Id`, `Type`, `Version`,
   `OccurredUtc`, `CompanyId`, `PersonId`, `Source`, `CorrelationId`, `Data` (`JsonElement`), dazu `DataAs<T>()` und `ToJson()` mit
   `BizJson.Options` aus K-01 (Web, Enums als Text, `null` wird geschrieben). Gegenüber Generation 2 heißen `tenantId` und `userId`
   jetzt `companyId` und `personId` und sind die `AppId` (uuid) von Firma und Person, nicht mehr die bigint-Id (siehe Hinweise).
   `IEventHandler` (`HandleAsync(EventEnvelope, ct)`) und `IEventPublisher` (für Ereignisse des Kerns ohne eigene Änderung, schreibt in
   `kernel.OutboxMessage`) liegen in `src/MatBiz.Kernel/Events/`; `IEventHandler` und `EventDefinition` hat K-05 als Typen angelegt,
   dieses Paket legt `IEventPublisher` an und bringt das Verhalten.
2. **Naht zum Modulregister.** `IEventTopology` in `MatBiz.Kernel/Events`: `Outboxes` (Kontexttyp und Quelle), `Events`
   (`EventDefinition`: Typ, Version, Beschreibungsschlüssel, Nutzlasttyp, Modul), `Subscriptions` (`EventSubscription`: Handlertyp,
   Ereignistyp oder `*`, Modul) und `IsEnabled(moduleId, companyId)`. Dieses Paket liefert `ModuleEventTopology`, das alles aus dem
   Register von K-05 liest (`Event(…)` und `On<THandler>(…)` im Manifest, `IModules.IsOn`); der Kern meldet seine Outbox und seine
   Ereignisse über sein Manifest `kernel`. Die Tests setzen eine eigene Umsetzung von `IEventTopology` ein.
3. **`EventDispatcher`** (`BackgroundService` in `MatBiz.Kernel/Events`, Port): je Durchlauf alle Outboxen leeren, je Outbox 50 fällige
   Zeilen nach `Id`; ein Durchlauf zur selben Zeit (`SemaphoreSlim`); `DispatchOnceAsync(ct)` ist öffentlich und wird von den Tests
   aufgerufen. Je Ereignis: mit `IBizHost.RunAs(BizActor)` (F-02; Kanal `System`, Firma, Person und Korrelation aus der Outbox-Zeile,
   in Generation 2 `IPlatformContext.RunAs`) die Handler der eingeschalteten Module rufen, dann die Webhooks einreihen. Ein Fehler
   erhöht `Attempts`, setzt `NextAttemptDate` nach `Backoff(n) = min(3600 s, 15 s · 2^(n−1))` und schreibt `LastError` (höchstens 2000
   Zeichen); nach `MaxAttempts = 8` gilt das Ereignis als aufgegeben (`ProcessedDate` gesetzt, `LastError` bleibt).
4. **Zustellung je Handler merken** (neu): Tabelle `EventReceipt` hält, welcher Handler ein Ereignis schon erfolgreich bekommen hat. Bei
   einem erneuten Versuch laufen nur die Handler, die noch fehlen. Handler bleiben trotzdem idempotent, weil ihr eigenes Speichern und
   der Eintrag hier nicht in einer Transaktion liegen.
5. **Ausgeschaltete Module:** Ihre Handler werden übersprungen, das Ereignis gilt für sie als erledigt und wird nicht nachgeliefert
   (Nachholen ist Sache von `OnEnabledAsync`, K-05). Webhooks bekommen das Ereignis trotzdem, solange das veröffentlichende Modul an ist.
6. **Webhooks:** Daten wie unten; `WebhookSender` (Port) sendet je Durchlauf 20 fällige Zustellungen als `POST` mit dem Umschlag als JSON
   und den Kopfzeilen `X-MatBiz-Event`, `X-MatBiz-Delivery`, `X-MatBiz-Timestamp` und
   `X-MatBiz-Signature: sha256=HEX(HMAC-SHA256(secret, timestamp + "." + body))`. Pausen nach Fehlern 1, 5, 30 Minuten, 2 und 12
   Stunden, danach `Failed`. HTTP-Client `webhooks` mit 10 Sekunden Zeitgrenze und `User-Agent: MatBiz-Webhooks/<Version>`.
   `WebhookSignature` (`Sign`, `Verify`, `NewSecret` mit Präfix `whsec_`) wird eine reine Klasse in `src/MatBiz.Domain/Events/`. Das
   Geheimnis liegt geschützt in der Datenbank (`ISecretProtector` in `src/MatBiz.Kernel/Security/`, Port von `SecretProtector` aus
   `src/MatBiz.Web/Configuration/ConfigStore.cs`, Schlüsselring in `{data}/keys`; von K-07 und K-09 legt ihn an, wer zuerst
   zusammengeführt wird, der andere nimmt ihn) und wird genau einmal gezeigt.
7. **Ereigniskatalog:** `EventCatalog` nach `MatBiz.Kernel/Events` (Port); `IEventCatalog` (Ereignisse der eingeschalteten Module mit
   Feldern und Beispiel) für K-17 und E-14. Der Vertragstest schreibt und vergleicht `tests/contracts/events.json`
   (`MATBIZ_UPDATE_CONTRACTS=1` nimmt eine gewollte, verträgliche Änderung an).
8. **Aufräumen:** `EventCleanup.RunAsync` löscht erledigte Outbox-Zeilen, ihre `EventReceipt` und abgeschlossene Zustellungen nach 14
   Tagen; aufgegebene Ereignisse bleiben 90 Tage sichtbar. Der Aufruf läuft einmal am Tag im Dispatcher.
9. **Seiten, API, Texte** wie unten; Seiten in `src/MatBiz.Web/Pages/Settings/` mit `Layout = "_BizLayout"`, Texte in
   `src/MatBiz.Web/Resources/Texts/events.de.json` und `events.en.json` (Schlüssel beginnen mit `events.`).

### Daten

Schema `kernel`, Entitäten `internal` als `IEntityTypeConfiguration` in `src/MatBiz.Kernel/Events/`, eine Migration von
`KernelDbContext` (K-01). Die Outbox-Tabellen selbst gehören K-01.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `WebhookSubscription` | `Name`, `Url`, `SecretProtected` (nie im Audit), `EventTypes` (text[], leer = alle), `IsActive`, `LastDeliveryDate`, `LastStatusCode`, `FailedInRow` | je Firma; Soft-Delete; nur `http` und `https` |
| `WebhookDelivery` | `SubscriptionId`, `EventId`, `EventType`, `Payload` (jsonb), `State` (Pending, Delivered, Failed), `Attempts`, `NextAttemptDate`, `DeliveredDate`, `LastStatusCode`, `LastError` | eindeutig (`SubscriptionId`, `EventId`); `INotAudited`, `INotInChangeLog` |
| `EventReceipt` | `EventId`, `Handler` (Modul und Typname, höchstens 200), `HandledDate` | eindeutig (`EventId`, `Handler`); `INotAudited`, `INotInChangeLog` |

### Dienste (Business)

- `EventDispatcher`: `DispatchOnceAsync(ct)` → Anzahl; `static Backoff(int attempt)`; `static ToEnvelope(...)`.
- `EventLogService`: `SummaryAsync()` → `EventSummaryDto` (wartend, aufgegeben, fehlgeschlagene Webhook-Zustellungen),
  `FailedAsync(PageQuery)` → Seite von `FailedEventDto`, `RetryAsync(source, eventId)` (setzt ein aufgegebenes Ereignis wieder auf fällig).
- `WebhookService`: `ListAsync()`, `GetAsync(id)`, `SaveAsync(WebhookInput)` → `WebhookDto` und beim Anlegen das Geheimnis,
  `RenewSecretAsync(id)`, `SendTestAsync(id)` (Ereignis `kernel.webhook.test`, nur an diesen Webhook), `DeleteAsync(id)`,
  `DeliveriesAsync(id, PageQuery)`.
- `IEventCatalog`: `Events`, `Describe()` → `EventContractDto` (Typ, Version, Modul, Felder), `Sample(type)`.
- DTOs in `src/MatBiz.Contracts/Events/`; `PageQuery(Page, PageSize)` und `PageResult<T>` aus `src/MatBiz.Contracts/Lists/` (F-02).

### Schnittstellen

| | |
|---|---|
| Seiten | `/Settings/Events` (Katalog mit Feldern und Beispiel, Zähler, aufgegebene Ereignisse mit „Erneut zustellen"), `/Settings/Webhooks`, `/Settings/Webhooks/Edit` |
| API | unter `/api/apps/v1`: `GET events`, `GET webhooks`, `POST webhooks`, `GET/PUT/DELETE webhooks/{id}`, `POST webhooks/{id}/secret`, `POST webhooks/{id}/test`, `GET webhooks/{id}/deliveries` (als `EventsApi.Map(RouteGroupBuilder)` in `src/MatBiz.Web/Api/Kernel/EventsApi.cs`) |
| Rechte | `kernel.events.read`, `kernel.webhooks.manage` (Konstante in `src/MatBiz.Contracts/Rights/KernelRights.cs` wie in K-02, geprüft mit `Actor.Has(…)`; die Zuteilung an Rollen folgt mit K-04) |
| Ereignisse | `kernel.webhook.test` (veröffentlicht). Präfix und Quelle aller Kernereignisse ist `kernel` |
| Erweiterungspunkte | `IEventHandler`, `IEventPublisher`, `IEventCatalog`, `IEventTopology`; Einstellungen gibt es keine, die Grenzen (`MaxAttempts`, Pausen, 14 Tage) sind Konstanten |

## Nicht im Umfang

- Tabelle `OutboxMessage`, `Publish` und das Schreiben in derselben Transaktion: K-01.
- Definitionstypen im Manifest (`EventDefinition`, `IEventHandler`, `EventEnvelope`), Zustand je Firma, `OnEnabledAsync`: K-05.
- Benachrichtigungen und Abos auf Ereignisse: K-17. Regeln „wenn Ereignis, dann Aktion": E-14.
- Erneutes Einlesen alter Ereignisse (`IEventReplay` aus Generation 2): entfällt, Lese-Verträge und `OnEnabledAsync` ersetzen es.
  Rollen und die Erklärung der Rechte: K-04. Einbau der API-Gruppe mit Token-Prüfung: K-16.

## Fertig, wenn

- [x] `EventDispatchTests.An_event_reaches_its_handlers_once_and_is_marked_processed` (zwei Testmodule mit eigener Outbox, gegen PostgreSQL).
- [x] `A_failing_handler_is_retried_with_a_growing_pause_and_given_up_after_eight_attempts` (mit `FakeTimeProvider`); `Backoff` als reiner Test.
- [x] `A_retry_runs_only_the_handlers_that_have_not_succeeded` (prüft `EventReceipt`) und
      `A_handler_of_a_module_that_is_off_does_not_run` (über eine Test-Umsetzung von `IEventTopology`).
- [x] `An_event_reaches_the_webhooks_of_its_company_only` ist übernommen (Generation 2: `…_of_its_tenant_only`); der Umschlag trägt `type`, `version`, `companyId`.
- [x] `A_webhook_signature_verifies_only_its_body_and_secret` ist übernommen (Domain-Tests); ein Test mit einem falschen Empfänger prüft
      die Kopfzeilen, die Pausen und den Zustand `Failed` nach dem sechsten Versuch.
- [x] `The_event_catalogue_stays_backward_compatible` ist übernommen und vergleicht mit `tests/contracts/events.json`.
- [x] Das Geheimnis steht nie im Audit-Log, nie in einer API-Antwort außer direkt nach Anlegen oder Erneuern, nie im Klartext in der Datenbank.
- [x] Ende zu Ende (Rahmen aus F-06): Webhook anlegen, Geheimnis erscheint einmal, „Test senden" zeigt eine Zustellung; bei 390 px bedienbar.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Welches Modul an ist und wem ein Handler gehört, weiß das Register aus K-05 (im Kopf); die Naht `IEventTopology` hält die Tests davon
  frei. Die Seiten brauchen F-05 (M0) und K-03; fehlt K-03 in `next`, liefert das Paket Dienste, API-Abbildung und Tests und vermerkt es hier.
- **`AppId` im Umschlag:** Die Outbox-Zeile aus K-01 trägt `CompanyId` und `PersonId` als bigint; damit läuft `RunAs`. Für den Umschlag
  übersetzt `EventParties` (im Kern, mit Zwischenspeicher) in die `AppId`: die Firma aus `kernel.Company` (K-02, über K-05 schon da),
  die Person über `IAccounts` (K-03). Gibt es K-03 noch nicht, bleibt `personId` `null`; das Paket vermerkt es hier, und K-03 holt es nach.
- `MatBiz.Kernel` hat keinen Verweis auf ASP.NET Core: `BackgroundService`, `IHttpClientFactory` und `IDataProtectionProvider` kommen aus
  `Microsoft.Extensions.Hosting.Abstractions`, `Microsoft.Extensions.Http` und `Microsoft.AspNetCore.DataProtection.Abstractions`.
- Die Tests rufen `DispatchOnceAsync` und `SendDueAsync` direkt auf; die Uhr ist `IBizHost.Clock` (im Test `FakeTimeProvider`).
- Schlägt ein Handler fehl, wird das ganze Ereignis erneut versucht; die Webhooks werden dabei nicht doppelt eingereiht (eindeutiger Index).
- Die Adresse eines Webhooks wird nur auf das Schema geprüft, wie in Generation 2. Adressen im eigenen Netz bleiben erlaubt, weil
  Nachbar-Apps dort stehen; die Zeitgrenze von 10 Sekunden und keine Weiterleitungen (`AllowAutoRedirect = false`) begrenzen den Schaden.
- Die Reihenfolge der Ereignisse gilt je Outbox, nicht über Module hinweg. Nutzlasten nennen Datensätze mit ihrer `AppId` und tragen,
  was ein Empfänger ohne Rückfrage braucht (Nummer, Name, Betrag), nie Geheimnisse.

### Stand nach dem Bau (22.12.2026)

- **Kern** (`src/MatBiz.Kernel/Events/`): `EventRecords.cs` (`WebhookSubscription` als `CompanyEntity`, `WebhookDelivery` als
  `BizEntity, ICompanyOwned, INotAudited, INotInChangeLog`, `EventReceipt` ohne Firma), Migration `Events` (nach K-08/K-09 neu erzeugt),
  `IEventTopology`/`ModuleEventTopology`, `EventDispatcher`, `WebhookSender`, `EventCleanup`, `EventCatalog`/`IEventCatalog`,
  `IEventPublisher`, `EventLogService`, `WebhookService`, `EventParties`, `EventServices.AddEvents` (eine Zeile in `KernelServices`).
- **Outboxen:** nicht nur die der Manifeste. `ModuleEventTopology` nimmt jede registrierte Datenbank in der Reihenfolge des Migrators: den
  Kern (Quelle `kernel`), dann Datenbanken ohne Modul mit ihrem Schema als Quelle (heute `host` aus K-03 mit `host.account.*`), dann die
  Module. Eine Quelle, die kein Modul ist, gilt immer als an. Die Ereignisse `host.account.*` stehen noch in keinem Manifest, also nicht im
  Katalog (Webhooks „alle Ereignisse" bekommen sie trotzdem); das kann K-16 oder ein späteres Paket nachtragen.
- **Ereignisse des Kerns im Manifest** (über `DescribeKernel`): zusätzlich zu K-05 `kernel.company.created/changed/deactivated` (K-02 hatte
  sie veröffentlicht, aber nicht erklärt) und `kernel.webhook.test`. Texte `events.Event.*`.
- **`personId`** im Umschlag kommt über `IAccounts.FindAsync` (K-03 war beim Abschluss schon in `next`); ohne Konto bleibt er `null`.
- **Ein Ereignis ohne Firma** (Konten) geht an jeden Handler und an keinen Webhook.
- **Webhook-Zustand:** Letzte Zustellung, Status und Fehler in Folge schreibt der Sender mit `ExecuteUpdate` (keine Revision, kein Audit,
  kein Änderungsprotokoll), damit eine offene Bearbeitung nicht in einen Konflikt läuft. Sender und Aufräumen arbeiten Firma für Firma
  (`RunAs`), der Firmenfilter bleibt an; nur der Soft-Delete-Filter wird beim Senden abgeschaltet (gelöschte Webhooks beenden ihre Zustellungen
  als `Failed`).
- **Geheimnis:** `ISecretProtector` von K-09 (Zweck `MatBiz.Secrets.v1`); `SecretProtected` ist `[NoAudit]`, die Felder der letzten
  Zustellung auch. API: nur `POST webhooks` und `POST webhooks/{id}/secret` liefern es (`WebhookSecretDto`).
- **Seiten:** `/Settings/Events`, `/Settings/Webhooks`, `/Settings/Webhooks/Edit` (Feld der Adresse heißt im Formular `Address`, weil `Url`
  der Helfer der Seite ist). Ohne Firma 404, ohne Recht 403. Die Einträge in `/Settings` (K-09) nehmen jetzt `KernelRights.EventsRead` und
  `KernelRights.WebhooksManage`.
- **API:** `EventsApi.Map` ist nicht eingehängt (K-16); die Tests hängen sie über einen `IStartupFilter` ein (`EventsFactory`).
- **Tests:** `tests/MatBiz.Tests/Events/` (`EventsFactory` mit den Testmodulen `alpha`/`beta` auf den Datenbanken der Modultests, einer
  schaltbaren Test-Topologie und einem Empfänger im Speicher), `tests/MatBiz.Domain.Tests/Events/WebhookSignatureTests.cs`, Vertrag
  `tests/contracts/events.json`. Ende zu Ende: `tests/e2e/flows/30-events.mjs` (1360 px hell und 390 px dunkel grün).
- Versionen: `MatBiz.Contracts` 0.10.0 (`Events/`, `KernelRights.EventsRead/WebhooksManage`), `MatBiz.Domain` 0.4.0 (`Events/WebhookSignature`).
