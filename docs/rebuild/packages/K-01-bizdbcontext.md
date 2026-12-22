---
id: K-01
title: `BizDbContext`: Firma, Audit, Revision, Änderungsprotokoll, Outbox
phase: K
lane: server
repo: MatBiz
size: M
depends: [F-02]
status: in-arbeit
---

# K-01 · `BizDbContext`: Firma, Audit, Revision, Änderungsprotokoll, Outbox

## Ziel

Jedes Modul bekommt seine Datenbank über eine Basisklasse, die die Regeln aus ARCHITECTURE 5.1 hält, ohne dass ein Modul sie vergessen
kann: eigenes Schema mit eigener Migrationshistorie, `AppId` und `Revision` an jedem Datensatz, Firmenfilter und Schreibschutz,
Soft-Delete, Audit-Spalten, ein Eintrag im Änderungsprotokoll `kernel.ChangeLog` und die Outbox, alles in einer Transaktion. Die
Konventionen kommen aus `ModuleDbContext` von Generation 2; neu sind `AppId`, `Revision`, das Änderungsprotokoll und die Firma statt
des Mandanten.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.3, 5.1 und 5.5.
- Branch `gen2`: `src/MatBiz.Sdk/Data/ModuleDbContext.cs` (420 Zeilen, die Vorlage: `AuditedEntity`, `ISoftDeletable`, `ITenantOwned`,
  `TenantEntity`, `INotAudited`, `NoAuditAttribute`, `OutboxMessage`, `AuditRecord`, `IAuditSink`, `ModuleDbDependencies`,
  `ApplyConventions`, `Publish`, `Stamp`, `GuardTenant`, `Changes`, `ModuleDesignTimeFactory`), `src/MatBiz.Sdk/Events/Events.cs`
  (`EventEnvelope.Json`), `tests/MatBiz.Tests/Integration/PlatformTests.cs` (`The_data_of_one_tenant_is_invisible_to_another`,
  `A_delete_is_soft_audited_and_published`).
- MatBill, Stand `origin/dev`: `src/MatBill/Data/AuditedEntity.cs` (`IAppRecord` mit `AppId`), `src/MatBill/Api/AppApi.cs`, Zeile mit
  `/changes` (dort ist die Revision noch `UpdateDate.Ticks`; hier wird sie eine eigene Spalte).
- Das Gerüst aus F-02: `IBizHost`, `BizActor`, `BizException`, Beispielmodul `MatBiz.Sample`, `tests/MatBiz.Tests/Support/TestDb.cs`.

## Umfang

1. **Basistypen** in `src/MatBiz.Kernel/Data/` (öffentlich, weil Module davon erben; in die Ausnahmeliste des Architekturtests aus F-04
   eintragen): `BizEntity` (`Id`, `AppId`, `Revision`, `CreateDate`, `CreateUserId`, `UpdateDate`, `UpdateUserId`), `CompanyEntity :
   BizEntity` (`CompanyId`, `UpdateState`; der Normalfall), die Schnittstellen `ICompanyOwned`, `ISoftDeletable`, die Marker
   `INotAudited` und `INotInChangeLog`, das Attribut `[NoAudit]` für Geheimnisse und große Texte, `UpdateState` (`Deleted = 0`,
   `Created = 1`, `Updated = 2`, als `smallint`).
2. **`BizDbContext`** (öffentliche abstrakte Basisklasse, Port von `ModuleDbContext`; alle Module und der Kern teilen sich **eine**
   Datenbank, jedes mit eigenem Schema): `abstract string Schema`, `OnModuleModelCreating`, versiegeltes
   `OnModelCreating` mit den Konventionen: Standardschema, Tabellenname = Klassenname (PascalCase, Singular), Enums als Text (Länge 40),
   `decimal` ohne Angabe als `numeric(18,2)`, eindeutiger Index auf `AppId`, Index auf `CompanyId`, `Revision` als Concurrency-Token,
   benannte Abfragefilter `SoftDelete` und `Company`. Der Konstruktor nimmt `DbContextOptions` und `BizDbDependencies` (`IBizHost`,
   `IAuditSink`); für `dotnet ef` gibt es `BizDbDependencies.DesignTime` und `BizDesignTimeFactory<TContext>(schema)`.
3. **`SaveChangesAsync`** in dieser Reihenfolge, in **einer** Transaktion (eine eigene, wenn der Aufrufer keine offen hat):
   - Firma: Ein neuer Datensatz bekommt `Actor.CompanyId`; ohne Firma scheitert das Anlegen (`BizException`, Code `no_company`). Ein
     Datensatz einer anderen Firma wird nie geändert oder gelöscht (`wrong_company`). Die Ausnahme für Verwalter aus Generation 2
     entfällt: Wer über Firmen hinweg arbeitet, tut es Firma für Firma mit `IBizHost.RunAs`.
   - `AppId`: beim Anlegen `Guid.CreateVersion7()`, wenn leer; danach unveränderlich (`IsModified = false`).
   - Audit-Spalten und `UpdateState` wie in `Stamp()`; `Delete` auf `ISoftDeletable` wird zur Zustandsänderung.
   - `Revision`: 1 beim Anlegen, +1 bei jeder Änderung und beim Löschen.
   - Änderungsprotokoll: je betroffenem Datensatz (außer `INotInChangeLog`) eine Zeile in `kernel.ChangeLog`, geschrieben über
     dieselbe Verbindung und Transaktion (Roh-SQL, damit kein Modul den Kontext des Kerns braucht).
   - Outbox: was `Publish` gesammelt hat, wird mitgespeichert.
   - Audit: die gesammelten `AuditRecord` (Aktion, Datensatzart, `AppId`, Feldänderungen ohne `[NoAudit]`, gekürzt auf 500 Zeichen)
     gehen an `IAuditSink.WriteAsync(connection, transaction, …)`. Bis K-14 ist die Senke leer.
4. **Revision prüfen:** `ExpectRevision(entity, long? revision)` wirft `BizConflictException` (Code `conflict`, trägt die aktuelle
   Revision), wenn der Aufrufer eine andere nennt; eine `DbUpdateConcurrencyException` wird in dieselbe Ausnahme übersetzt.
5. **Roh-SQL im Modul:** `LogChangeAsync<TEntity>(Guid appId, long revision, ChangeKind kind)` für Stellen, die ohne Change-Tracker
   schreiben (atomarer Bestand in W-01). Wer Roh-SQL schreibt, erhöht `Revision` in seinem Befehl und ruft diese Methode in derselben
   Transaktion.
6. **Outbox:** Tabelle `OutboxMessage` in jedem Modulschema (Port, `CompanyId` und `PersonId` statt `TenantId` und `UserId`) und
   `Publish(string type, int version, object payload)`; serialisiert wird mit `BizJson.Options` (Port von `EventEnvelope.Json`, nach
   `MatBiz.Contracts`).
7. **Kontext des Kerns:** `KernelDbContext : BizDbContext` (`internal`, Schema `kernel`) mit `ChangeLog`. Er sammelt seine Tabellen
   über `ApplyConfigurationsFromAssembly`; spätere Kernpakete legen je eine `IEntityTypeConfiguration` in ihren Ordner und ändern
   `KernelDbContext.cs` nicht.
8. **Anmelden und Migrieren:** `services.AddBizDbContext<TContext>()` (Verbindung aus `IBizHost.ConnectionString`,
   `MigrationsHistoryTable("__EFMigrationsHistory", schema)`) und `BizMigrator.MigrateAllAsync()`, das beim Start erst `kernel`, dann
   jedes angemeldete Modul migriert. Der Host ruft es nach dem Anlegen der Datenbank auf.
   **Schema-Präfix:** Der Host kann über `BizDataOptions.SchemaPrefix` ein Präfix für alle Schemas mitgeben (Vorgabe: keines; MatCloud
   später `matbiz_`, also `matbiz_kernel`, `matbiz_sample`). Das Präfix gilt für Tabellen, Migrationshistorie und das Roh-SQL in
   `kernel.ChangeLog`; Module nennen ihr Schema immer ohne Präfix.
9. **Beispielmodul:** `SampleDbContext` (Schema `sample`) mit `Note : CompanyEntity` (`Title`, `Body` mit `[NoAudit]`), erste Migration;
   `SampleService` bekommt `ListAsync`, `GetAsync(appId)`, `SaveAsync(SampleNoteInput, revision)`, `DeleteAsync(appId)` und
   veröffentlicht `sample.note.saved`. `SampleNoteDto` trägt `Id` (= `AppId`) und `Revision`.

### Daten

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| jede Tabelle eines Moduls | `Id` bigint, `AppId` uuid, `CompanyId` bigint, `Revision` bigint, `CreateDate`, `CreateUserId`, `UpdateDate`, `UpdateUserId`, `UpdateState` smallint | `AppId` eindeutig; kein Fremdschlüssel in ein anderes Schema |
| `kernel.ChangeLog` | `Seq` bigint (Identität, der Cursor), `Txid` xid8 (Vorgabe `pg_current_xact_id()`), `CompanyId`, `RecordType` (`<schema>.<name>`, z. B. `sample.note`), `AppId`, `Revision`, `Kind` (`created`, `updated`, `deleted`), `ChangedAt`, `PersonId` | nur Einfügen; Index (`CompanyId`, `Seq`) |
| `<schema>.OutboxMessage` | `EventId` uuid (eindeutig), `Type`, `Version`, `Payload` jsonb, `CompanyId`, `PersonId`, `CorrelationId`, `OccurredDate`, `ProcessedDate`, `Attempts`, `NextAttemptDate`, `LastError` | Index (`ProcessedDate`, `NextAttemptDate`) |

`RecordType` ist der Name einer Datensatzart nach außen: Schema, Punkt, Klassenname mit kleinem Anfangsbuchstaben; ein Attribut
`[RecordType("…")]` überschreibt ihn. Derselbe Name steht später in Anhängen, Suche und Ereignissen.

### Dienste (Business)

- `BizDbContext`: `Publish`, `ExpectRevision`, `LogChangeAsync`, `CurrentCompanyId`.
- `IAuditSink` (Kern, öffentlich): `WriteAsync(DbConnection, DbTransaction, string source, IReadOnlyList<AuditRecord>, ct)`.
- `IChangeLog` (Kern, öffentlich, für K-16): `ReadAsync(companyId, long since, int limit, ct)` → `ChangePage` (`Items`, `Next`,
  `HasMore`) aus `MatBiz.Contracts`; liest nur Zeilen, deren `Txid` vor dem ältesten noch laufenden Vorgang liegt (siehe Hinweise).
- `BizMigrator.MigrateAllAsync(ct)`; `BizJson.Options`; DTOs `ChangeDto`, `ChangePage`, `SampleNoteInput` in `MatBiz.Contracts`.

## Nicht im Umfang

- Tabelle `kernel.Company`, Mitgliedschaft und die Firma im Akteur der Anfrage: K-02. Bis dahin ist `CompanyId` eine Zahl ohne Tabelle.
- Zustellung der Outbox, Umschlag, Ereigniskatalog, Webhooks: K-07. Dieses Paket schreibt nur in die Outbox.
- Audit-Tabelle `kernel.AuditLog`, alte Werte, Lesen, Verlauf am Datensatz und die echte Senke: K-14. Dieses Paket baut nur den Haken
  (`IAuditSink`, gesammelte `AuditRecord`s in derselben Transaktion); `BizActor` kennt keine IP-Adresse, ein `AuditRecord` auch nicht.
- Endpunkt `GET /api/apps/v1/changes`, Antwort `409` mit dem aktuellen Stand: K-16 (nutzt `IChangeLog` und `BizConflictException`).
- Reihenfolge der Migrationen nach `Requires` (auch ausgeschalteter Module): K-05. Nummern in der Transaktion des Aufrufers: K-08.

## Fertig, wenn

- [ ] `BizDbContextTests.The_data_of_one_company_is_invisible_to_another` (Port) und `…A_record_of_another_company_is_never_changed`
      (Änderung und Löschung mit gefälschter Id scheitern mit `wrong_company`), `…Without_a_company_nothing_is_created`.
- [ ] `…A_delete_is_soft_audited_and_published` (Port): Die Zeile bleibt mit `UpdateState = 0`, die Liste zeigt sie nicht mehr, die
      Test-Senke hat einen Eintrag `deleted`, in `sample.OutboxMessage` liegt das Ereignis.
- [ ] `…Every_change_raises_the_revision_and_writes_one_line_to_the_change_log`: anlegen, ändern, löschen ergibt die Revisionen 1, 2, 3
      und drei Zeilen mit `sample.note`; `AppId` bleibt gleich und lässt sich nicht überschreiben.
- [ ] `…A_failed_save_leaves_nothing_behind`: Scheitert das Speichern (verletzter Index), gibt es weder Zeile im Änderungsprotokoll noch
      Ereignis noch Audit-Eintrag.
- [ ] `…A_stale_revision_is_a_conflict`: `SaveAsync` mit alter `revision` wirft `BizConflictException` mit der aktuellen Revision; zwei
      gleichzeitige Änderungen desselben Datensatzes ergeben genau einen Erfolg.
- [ ] `ChangeLogTests.A_reader_never_skips_a_change_that_commits_late`: Ein Vorgang schreibt und bleibt offen, ein zweiter schreibt und
      schließt; `ReadAsync` liefert vor dem Abschluss des ersten keine der beiden Zeilen und danach beide in der Reihenfolge von `Seq`.
- [ ] `…A_secret_never_reaches_the_audit_record`: Ein Feld mit `[NoAudit]` fehlt in den Feldänderungen.
- [ ] `MigrationTests.Every_schema_has_its_own_history`: nach dem Start gibt es `kernel.__EFMigrationsHistory` und
      `sample.__EFMigrationsHistory`; ein zweiter Start ändert nichts; `dotnet ef migrations has-pending-model-changes` meldet für
      beide Kontexte keine offene Änderung.
- [ ] `…A_schema_prefix_moves_every_schema`: mit `SchemaPrefix = "matbiz_"` liegen Tabellen, Migrationshistorie und Änderungsprotokoll
      in `matbiz_kernel` und `matbiz_sample`; ohne Präfix in `kernel` und `sample`.
- [ ] `/sample` legt eine Notiz an, ändert und löscht sie (Seite und `GET /api/apps/v1/sample/notes`); Texte deutsch und englisch.
- [ ] Architekturtests grün (soweit F-04 da ist; die Ausnahmeliste nennt `BizDbContext`, `BizEntity`, `CompanyEntity`), Build ohne Warnung.

## Hinweise

- **Reihenfolge im Änderungsprotokoll:** `Seq` wird beim Einfügen vergeben, sichtbar wird die Zeile erst beim Abschluss. Ein Leser,
  der nur „`Seq` größer als mein Cursor" fragt, kann eine Zeile für immer verpassen. Deshalb trägt jede Zeile ihre Vorgangsnummer, und
  `ReadAsync` liest nur `Txid < pg_snapshot_xmin(pg_current_snapshot())`. Ein Client sieht eine Änderung dadurch höchstens so viel
  später, wie der längste offene Vorgang dauert.
- `Revision` ist zugleich Concurrency-Token: Hintergrundarbeit rechnet mit `BizConflictException` und liest neu, statt zu überschreiben.
- Die Abfragefilter heißen `SoftDelete` und `Company` und lassen sich einzeln abschalten (`IgnoreQueryFilters(["SoftDelete"])`), etwa
  für den Verlauf gelöschter Datensätze. Den Filter `Company` schaltet kein Modul ab; dieses Paket ergänzt dafür in
  `tests/MatBiz.Tests/Architecture` den Test `No_module_switches_the_company_filter_off` (Suche im Quelltext von `src/Modules`).
- Tabellen ohne Firma erben von `BizEntity`, nicht von `CompanyEntity`: im Kern die Firmen (K-02), im Host Konten und Sitzungen
  (K-03, eigener Kontext `HostDbContext : BizDbContext` mit dem Schema `host`). Module haben solche Tabellen nicht.
- **Ein Kontext für den Kern heißt eine Datei `KernelDbContextModelSnapshot.cs`.** Laufen zwei Kernpakete nebeneinander, erzeugt das
  später zusammengeführte seine Migration neu (`dotnet ef migrations remove`, dann `add`); nie von Hand zusammenführen.
- Zeitstempel sind UTC (`timestamp with time zone`); „jetzt" kommt aus `IBizHost.Clock`, nie aus `DateTime.UtcNow`.
- Migration anlegen: `dotnet ef migrations add <Name> --project src/Modules/MatBiz.Sample --startup-project src/MatBiz` (prüfen: mit
  `PrivateAssets="compile"` aus F-02 findet das Werkzeug die Fabrik des Moduls trotzdem).
