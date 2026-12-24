---
id: D-03
title: Abgleich und lokaler Cache
phase: D
lane: desktop
repo: MatBizDesktop
size: L
depends: [D-02]
status: fertig
---

# D-03 · Abgleich und lokaler Cache

## Ziel

Der Client hält je Verbindung und Firma einen lokalen Cache (SQLite), den eine Schleife über `GET changes` aktuell hält. Listen sind damit
sofort da, und ohne Netz bleibt alles lesbar. Geschrieben wird nur online, über einen gemeinsamen Schreibweg mit `revision`, `409` und
`Idempotency-Key`. Jede fachliche Seite (D-05 bis D-07) liest und schreibt ausschließlich über das, was dieses Paket baut.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md` (Repo MatBiz), Abschnitte 5.1 (`AppId`, `Revision`, `kernel.ChangeLog`), 5.5 und 7.
- Paket K-16: Zeile `GET changes` der Tabelle „Schnittstellen", „Fehler" und „Feste Codes", Schritte 6 (`ApiRevision`) und 7
  (`IdempotencyFilter`), Tabelle `kernel.IdempotencyKey` (24 Stunden), `MatBizClient` und `MatBizApiException` (Schritt 9).
- MatBillDesktop (`origin/dev`, nur lesend über `git -C ../ThixBill show origin/dev:<Pfad>`):
  - `src/MatBill.Core/Sources/MatBillSource.cs`: `ScanAsync`, `PollAsync`, `TakeChangesAsync` (Schleife mit Cursor, `Full`, `HasMore`,
    höchstens 50 Runden), `SaveAsync` (die Revision, von der die Änderung ausging),
  - `src/MatBill.Core/Sources/MatBillClient.cs`: `MatBillChanges`, `MatBillError` mit `Current`, deutsche Sätze je Fehlercode,
  - `src/MatBill.Core/Infrastructure/LibraryIndex.cs` (Datensätze im Speicher plus Datei je Bibliothek, `GetState`/`SetState`),
  - `src/MatBill.Core/Business/LibraryService.cs`: `WatchAsync` (Takt, Zustand `Offline`, Wiederanlauf), `LibraryStatus`,
  - Tests `tests/MatBill.Tests/MatBillTests.cs` (`A_change_in_matbill_comes_with_the_feed_and_an_older_save_is_refused`),
    `FakeMatBill.cs` (`ChangeOnServer`, `Find`).
- Mockups `08-desktop-windows.html` (Fuß der Seitenleiste: „Verbunden mit …", „Abgeglichen vor 12 Sekunden") und `09-desktop-mac.html`
  (Hinweis „Offline lesbar – Schreiben braucht den Server").

## Umfang

**Sitzung 1: Cache und erster Abgleich.**

1. `Infrastructure/CacheStore.cs`: eine SQLite-Datei je Verbindung und Firma unter `<Datenordner>/cache/<connectionId>/<companyId>.db`
   (WAL, ein Schreiber). Der Cache ist wegwerfbar: Passt `State.schema` nicht zur Version im Code, wird die Datei gelöscht und neu gefüllt.
2. `Business/CacheKinds.cs`: Register der Datensatzarten. Eine Art ist `Module` + `Type` (wie im Strom) + DTO-Typ aus `MatBiz.Contracts` +
   zwei Funktionen (`TitleOf`, `SearchTextOf`). Die Module des Clients melden ihre Arten beim Start an (D-05 als erstes). Eine Art, die
   der Client nicht kennt, wird trotzdem als JSON abgelegt: Ein neuerer Server bricht nichts.
3. `Business/SyncService.cs`, erster Lauf: `MatBizClient.ChangesAsync(cursor)` wiederholen, bis `hasMore` falsch ist (höchstens 200
   Runden). Je Antwort eine Transaktion: Einträge `{ module, type, id, revision, deleted, changedAt, record }` ablegen, bei
   `deleted: true` entfernen, zuletzt `cursor` in `State` schreiben. Bei `full: true` wird der Cache dieser Firma vorher geleert. Fehlt
   `record` an einem nicht gelöschten Eintrag (die Art hat am Server keine `IChangeRecords`), holt der Dienst den Datensatz über den
   `GET` seines Moduls nach; kennt der Client die Art nicht, bleibt nur der Verweis liegen.
4. `Business/Cache.cs` (lesen): `All<T>()`, `Find<T>(id)`, `Count<T>()`, `Search(text)`; je Art eine Liste im Speicher, beim ersten Zugriff
   aus SQLite geladen und vom Abgleich nachgeführt. Listen filtern und sortieren im Speicher, wie `EntryList<T>` der Vorlage es erwartet.
   Ereignis `Changed(types)`; es kommt vom Hintergrund, Seiten wechseln selbst auf den UI-Thread.

**Sitzung 2: Schleife, Zustände, Anzeige.**

5. Schleife: nach dem Öffnen einer Verbindung und danach alle `SyncIntervalSeconds` (Standard 10, mindestens 3; `AppSettings`), sofort nach
   jedem eigenen Schreiben und beim Wechsel der Firma (anderer Cache, eigener Cursor: Der Cursor gilt laut K-16 für eine Firma). Sie
   läuft außerhalb des UI-Threads und endet mit der Sitzung (`CancellationToken`).
6. Zustände in `SyncStatus`: `Syncing`, `Online` (mit Zeitpunkt des letzten Abgleichs), `Offline` (Server nicht erreichbar, 5xx oder
   `429 rate_limited`: Wiederholung nach 5, 10, 20, höchstens 60 Sekunden; die Verbindung bleibt offen und zeigt den Cache), `Lost`
   (`401`, an D-02 übergeben). Antwortet ein Aufruf `404 module_off` oder `403 company_forbidden`, liest der Dienst `me` neu
   (`Session.RefreshAsync`), statt einen Fehler zu zeigen.
7. Anzeige: Der Zustandspunkt in der Titelleiste ist grün (online), grau (ohne Netz) oder rot (`Lost`). `Controls/SyncStateRows.cs` zeigt
   im Fuß der Seitenleiste „Verbunden mit <Host>" bzw. „Ohne Verbindung zu <Host>" und „Abgeglichen vor 12 Sekunden" (läuft mit,
   `AppClock`). Einstellungen › Erweitert bekommt „Cache neu aufbauen" mit der Größe des Caches.
8. Aufräumen: „Trennen" (D-02) löscht den Ordner `cache/<connectionId>`; meldet sich an derselben Verbindung ein anderes Konto an, auch
   (andere Rechte). Datensätze eines ausgeschalteten Moduls bleiben liegen, sind aber über `Cache` nicht erreichbar (`Session.HasModule`).

**Sitzung 3: Schreibweg online.**

9. `Business/Records.cs`: `CreateAsync<T>(input)`, `SaveAsync<T>(id, input, expectedRevision)` (`PUT` mit `revision` im Körper),
   `DeleteAsync<T>(id, revision)`, `ActionAsync<T>(id, action, body)` (`POST …/{id}/actions/{action}`; erlaubte Aktionen nennt
   `DocumentDto.Actions`). Die Wege stehen je Art in `CacheKinds` (Liste, Datensatz, Aktionen),
   weil die Modulpakete sie festlegen. Jede Antwort geht sofort in den Cache. Jeder ändernde Aufruf trägt einen `Idempotency-Key` (uuid):
   einen je Handlung des Menschen, derselbe bei der Wiederholung nach einem Zeitüberlauf. `409 idempotency_in_progress` heißt kurz warten
   und wiederholen, `422 idempotency_mismatch` ist ein Programmfehler und geht in den Problembericht.
10. Anlegen: `POST` auf die Liste der Art mit einer vom Client gewählten `id` (uuid, `AppId`). Ein zweiter `POST` mit derselben `id`
    antwortet mit dem vorhandenen Datensatz, auch nach den 24 Stunden des `Idempotency-Key` (K-16). `Records.CreateAsync` wählt die Id
    deshalb immer selbst und wiederholt nach einem Zeitüberlauf mit derselben Id.
11. `409 conflict`: `ConflictException` mit dem Stand des Servers (`current`, das DTO wie bei `GET`); der Cache nimmt ihn sofort. Die
    Seite zeigt „Dieser Datensatz wurde inzwischen geändert." mit „Neu laden" (nennt das DTO, wer geändert hat, steht der Name im Satz).
    Nichts wird überschrieben.
12. `Infrastructure/ApiErrors.cs`: `MatBizApiException(Status, Code, Message, Field, Current)` → `BusinessException(message, field)`. Der
    Satz ist `detail` des Servers (er kommt in der Sprache der Person); `code` entscheidet nur über das Verhalten. `403 forbidden` heißt
    „Dafür fehlt dir das Recht." und löst ein neues `me` aus; `422 invalid` trägt `field` und, bei mehreren, `problems`.
13. Ohne Netz lehnt `Records` jede Änderung **vor** dem Aufruf ab („Ohne Verbindung zum Server lässt sich nichts speichern."). Seiten
    fragen `SyncService.CanWrite`, schalten ihre Knöpfe ab und zeigen den Hinweis aus dem Mockup. Es gibt keine Warteschlange (D-09).
14. `FakeMatBiz` erweitern: Änderungsstrom mit Seiten (`PageSize` einstellbar), `ChangeOnServer(id, change)`, `DeleteOnServer(id)`,
    `Find(id)`, `GoOffline()`/`GoOnline()`, gemerkte `Idempotency-Key`s, 409 bei alter Revision, `full` bei unbekanntem Cursor. Die Tests
    nutzen eine Probe-Art (`sample`/`note` mit einem DTO im Testprojekt), weil die echten Arten erst mit D-05 kommen.

### Daten

Lokale SQLite-Datei, kein Schema des Servers. Ids sind die `AppId` (uuid) des Servers.

| Tabelle | Spalten | Regel |
|---|---|---|
| `Record` | `Module`, `Type`, `Id`, `Revision`, `Title`, `SearchText`, `Json`, `ChangedAt` | Schlüssel (`Module`,`Type`,`Id`); eine höhere oder gleiche Revision wird nie durch eine kleinere ersetzt |
| `State` | `Key`, `Value` | `schema`, `cursor`, `last-sync`, `account`, `server-version` |

### Dienste (Business)

- `SyncService`: `StartAsync(connection, companyId)`, `Stop()`, `SyncNowAsync()`, `RebuildAsync()`, `Status`, `CanWrite`; Ereignis `StatusChanged`.
- `Cache`: `All<T>()`, `Find<T>(id)`, `Count<T>()`, `Search(text)`; Ereignis `Changed`.
- `Records`: `CreateAsync`, `SaveAsync`, `DeleteAsync`, `ActionAsync`; `CacheKinds.Register<T>(module, type, paths, titleOf, searchTextOf)`.
- Genutzt wird `GET /api/apps/v1/changes?since=<cursor>` und über `MatBizClient` jeder Weg der Module; Kopfzeilen `X-MatBiz-Company`
  und, an jedem `POST`, `PUT`, `DELETE`, `Idempotency-Key`.

## Nicht im Umfang

- Die echten Arten (Kontakte, Artikel, Belege, Bestand) und ihre Seiten: D-05, D-06, D-07.
- Entwürfe ohne Netz, Warteschlange, Anzeige von Konflikten nach dem Nachspielen: D-09.
- PDF und andere Dateien zwischenspeichern: D-06. Suche in der Seitenleiste: D-04 (nutzt `Cache.Search`).
- `kernel.ChangeLog`, `GET changes`, Rechteprüfung im Strom, `IdempotencyFilter`: K-01 und K-16 (Server).

## Fertig, wenn

- [ ] `SyncTests.The_first_sync_fills_the_cache_page_by_page`, `SyncTests.The_cursor_survives_a_restart_and_nothing_is_fetched_twice`.
- [ ] `SyncTests.A_change_on_the_server_arrives_and_a_deleted_record_leaves` (nach dem Feed-Test der Vorlage),
      `SyncTests.A_full_answer_replaces_the_cache` und `SyncTests.An_entry_without_a_record_is_fetched_from_its_module`.
- [ ] `SyncTests.Without_the_server_the_cache_is_readable_and_every_write_is_refused` und `SyncTests.Coming_back_online_catches_up`.
- [ ] `SyncTests.Each_connection_and_company_has_its_own_cache_file` und `SyncTests.Disconnecting_deletes_the_cache`.
- [ ] `SyncTests.An_unknown_type_is_kept_and_breaks_nothing` und `SyncTests.A_cache_of_another_schema_is_rebuilt`.
- [ ] `RecordTests.A_save_with_an_old_revision_is_a_conflict_and_the_cache_takes_the_current_record`.
- [ ] `RecordTests.A_retry_after_a_timeout_sends_the_same_idempotency_key`, `RecordTests.Problem_details_become_a_message_at_the_field`.
- [ ] UI-Test `The_state_dot_and_the_foot_follow_the_sync_status`: online, ohne Netz, wieder online; der Text zählt mit der festen Uhr.
- [ ] Kein Test wartet auf echte Zeit: Takt und Wiederholung sind für Tests einstellbar (wie `SignInPollInterval` in der Vorlage).
- [ ] `--self-test` öffnet einen Cache, legt ab und liest (beweist SQLite im getrimmten Programm); Bilder `main-offline` hell und dunkel.
- [ ] Build ohne Warnung, alle Tests grün auf Windows und macOS (CI), `CLAUDE.md` nachgeführt (Regel „Der Cache ist nie die Wahrheit").

## Hinweise

- **Der Server entscheidet.** Der Cache ist eine Kopie zum Lesen. Der Client vergibt keine Nummer, bucht keinen Bestand und rechnet keinen
  Zustand eines Belegs selbst weiter; nach jeder Aktion gilt die Antwort des Servers. Das gilt auch für D-09.
- Der Strom enthält nur, was die Person lesen darf, und nichts aus ausgeschalteten Modulen (Tests in K-16). Der Cache liegt
  unverschlüsselt im Benutzerprofil wie der Index der Vorlage; Schlüssel und Passwörter stehen nie darin.
- Der Server erlaubt 600 Aufrufe je Minute und Schlüssel: fehlende Datensätze nacheinander nachladen, nie parallel. Ein Eintrag kann
  laut K-16 zweimal kommen (der Cursor bleibt notfalls hinter der Uhr); die Regel an `Record.Revision` fängt das ab.
- Eine statische Sperre nie über den UI-Kontext hinweg abwarten (hängende Headless-Tests): den gesperrten Teil in `Task.Run` legen.
- Listen im Speicher reichen für einige zehntausend Datensätze je Art. Wird eine Art deutlich größer, bekommt sie eine eigene Abfrage
  in SQLite; das ist dann ein eigener Vorschlag. Zeitstempel als ISO-Text in UTC, Beträge bleiben im JSON der DTOs (kein `REAL`).

## Umsetzung

- **Ein Cache je Verbindung und Firma:** eine SQLite-Datei, Datensätze und Cursor in einer Transaktion. Eine ältere `revision` ersetzt nie
  eine neuere. Verlässt die Person eine Firma oder trennt sie die Verbindung, geht die Datei mit.
- **Abgleich:** `SyncService` folgt der `Session` und fragt alle zehn Sekunden `GET changes`. Ein Datensatz, der sich nicht lesen lässt, hält
  den Abgleich nicht auf. „Ohne Netz“ ist ein eigener Zustand, keine verlorene Anmeldung.
- **Schreiben nur mit Verbindung und nur über `Records`:** Jeder Aufruf braucht einen `WriteAttempt`. Ein Formular macht ihn beim Öffnen und
  behält ihn bis zum Ende; er gehört zu Verbindung und Firma dieses Moments, in einer anderen Firma wird nichts gesendet.
- **`Records.DeleteAsync`** gibt den Datensatz zurück, wenn der Server ihn behält (ein gesperrter Kontakt).
- **Für D-05:** Die Arten werden mit `CacheKinds.Register` vor `SyncService.Start()` angemeldet. Kontakte liegen unter `contacts/{id}`; die
  Kommentare von `RecordPaths` und der Selbsttest sagen noch `contacts/contacts`. Der Titel eines Treffers kann leer sein.
- **Geprüft** mit `LiveServerTests` gegen einen echten Server mit Beispieldaten (5 von 5), dazu die CI auf Windows und macOS.
