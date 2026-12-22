---
id: K-19
title: Sicherung und Wiederherstellung
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-02, K-03]
status: fertig
---

# K-19 · Sicherung und Wiederherstellung

## Ziel

Eine Installation sichert sich selbst: alle Schemas der Datenbank, die Dateien unter `/data/files` und den Schlüsselring in einem Archiv,
nach Plan, auf einen Ordner oder ein NAS, auf Wunsch verschlüsselt und mit Aufbewahrungsregeln. Die Wiederherstellung prüft das Archiv,
legt zuerst eine Sicherheitskopie des jetzigen Stands an und ersetzt die Datenbank in einer Transaktion. Der Code kommt mit seinen Tests
aus Generation 2; neu ist, dass er jedes Schema der Module mitnimmt und hinter einer Naht für weitere Ziele (MatCloud, C-05) steht.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3 (Host: Sicherung), 5.1 (Volume `/data`: Schlüssel, Dateien, Sicherungen, Verbindungsdaten)
  und 10 (wird übernommen: Sicherung auf das NAS).
- Branch `gen2`, alles unter `src/MatBiz.Web/Services/Backup/`: `BackupService.cs` (`CreateFileAsync`, `RunPlanAsync`, `RunDueAsync`,
  `ReadManifestAsync`, `StageAsync`, `RestoreAsync` mit Sicherheitskopie), `DatabaseArchive.cs` (binäres `COPY` aller Tabellen in einer
  Transaktion `RepeatableRead`, Zurückspielen in einer Transaktion, Zähler der Id-Spalten mit `setval` nachziehen, neueste Migration je
  Historie), `BackupStores.cs` (`IBackupStore`, `LocalBackupStore`, `SmbBackupStore`, `BackupNames`), `BackupCrypto.cs`, `BackupRetention.cs`,
  `BackupSchedule.cs`, `BackupScheduler.cs`.
- Branch `gen2`: `src/MatBiz.Web/Storage/SmbShare.cs` (SMBLibrary 1.5.7.1), `src/MatBiz.Web/Data/Entities/Backup.cs` (`BackupTarget`,
  `BackupPlan`, `BackupRun`), die Seiten unter `src/MatBiz.Web/Pages/Admin/Backup/` (nur als Vorlage für Felder und Texte: sie benutzen den
  `DbContext` direkt) und die Tests `tests/MatBiz.Tests/Platform/BackupTests.cs`.
- MatBill, Stand `origin/dev`: `tests/MatBill.Tests/Integration/BackupIntegrationTests.cs` und `SmbBackupTests.cs` (derselbe Code, aber mit
  Tests gegen Datenbank und Samba, die Generation 2 fehlen).

## Umfang

1. **Port der reinen Teile** nach `src/MatBiz/Backup/` (Host aus F-02): `BackupCrypto` (AES-GCM in Blöcken von 1 MiB,
   Schlüssel aus dem Kennwort mit PBKDF2, 310 000 Runden), `BackupRetention.ToDelete`, `BackupSchedule.Next` (stündlich, täglich,
   wöchentlich, monatlich, in der Zeitzone der Installation, mit Zeitumstellung), `BackupNames` (`matbiz-<name>-<yyyyMMdd-HHmmss>.mbbackup`,
   verschlüsselt `.mbbackup.enc`).
2. **`DatabaseArchive`:** exportiert jede Tabelle jedes Schemas außer den Schemas von PostgreSQL, also Kern, Konten und alle Module, auch
   ausgeschaltete, mit ihren Migrationshistorien. Keine Liste von Modulen im Code: Was in der Datenbank liegt, wird gesichert.
3. **Archiv und Manifest:** ein ZIP mit `manifest.json` (`format: 2`, `app`, `appVersion`, `createdUtc`, `scope`, neueste Migration je
   Historie, Tabellen mit Spalten und Zeilenzahl, Dateien mit Schlüssel, SHA-256 und Größe), `db/<schema>.<tabelle>.bin`, `keys/` (der
   Schlüsselring von Data Protection), `platform/` (Verbindungsdaten der Plattform unter `{data}/matplatform`) und `files/` (alles unter
   `{data}/files`, wenn der Umfang es sagt; K-15 schreibt Dateien nie neu, deshalb reicht die Kopie nach dem Export der Datenbank).
4. **Ziele** hinter `IBackupStore` (`ListAsync`, `WriteAsync`, `OpenReadAsync`, `DeleteAsync`, `CheckAsync`): `LocalBackupStore` (Ordner
   außerhalb von `{data}` oder `{data}/backups`) und `SmbBackupStore` mit `SmbShare`. `BackupStoreFactory` wählt nach `BackupTargetKind`;
   eine weitere Art meldet sich über `IBackupStoreProvider` an (so kommt MatCloud in C-05 dazu, ohne diese Dateien zu ändern).
5. **Dienst `IBackups`** (unten) mit `BackupScheduler` als Hintergrunddienst: prüft jede Minute fällige Pläne, lässt nie zwei Läufe oder
   einen Lauf und eine Wiederherstellung zugleich zu, schreibt je Lauf eine Zeile `BackupRun` und räumt danach nach den Regeln des Plans auf.
6. **Wiederherstellung** in drei Schritten: hochladen oder aus einem Ziel wählen (`StageAsync` legt die Datei in `{data}/tmp`, entschlüsselt
   und liest das Manifest), prüfen und bestätigen (Seite zeigt Datum, Version, Umfang, Tabellen, Dateien; die Person tippt das Wort
   `WIEDERHERSTELLEN`), ausführen (`RestoreAsync`: Sicherheitskopie nach `{data}/backups/safety`, Datenbank in einer Transaktion, Dateien,
   danach alle Sitzungen und Geräte-Zwischenspeicher verwerfen).
7. **Seiten** im Host unter `src/MatBiz/Pages/Settings/Backup/` (wie die Kontoseiten aus K-03: Adresse `/Settings/…`, `/Admin` gibt es
   nicht; Nicht-Verwalter bekommen 403): `/Settings/Backup` (Stand, letzte Läufe, „Jetzt sichern"),
   `/Settings/Backup/Targets` mit `Edit` (Name, Art, Ordner oder Server, Freigabe, Benutzer, Kennwort; Knopf „Prüfen"), `/Settings/Backup/Plans`
   mit `Edit` (Ziel, Umfang, Zeitplan, Aufbewahrung, Verschlüsselung), `/Settings/Backup/Restore` und `Restore/Confirm`. Liste und eigene
   Seite, Knöpfe unter dem Formular, Wörter nach `Matthix.Apps/docs/CONNECTIONS.md`: „NAS", Feld „Freigabe".
8. Texte in `backup.de.json` und `backup.en.json`; die Meldungen der Vorlage (deutsch im Code) wandern in den Textkatalog.

### Daten

Im Kontext des Hosts (`HostDbContext`, Schema `host`, aus K-03), `internal`. Eine Sicherung gilt für die ganze Installation: keine `CompanyId`.

- `BackupTarget`: `Name`, `Kind` (`Local`, `Smb`, später `MatCloud`), `Path`, `Host`, `Port` (445), `Share`, `Domain`, `UserName`,
  `PasswordProtected` (Data Protection, nie im Audit).
- `BackupPlan`: `Name`, `TargetId`, `Scope` (`Database`, `DatabaseAndFiles`), `Schedule` (`Hourly`, `Daily`, `Weekly`, `Monthly`) mit Uhrzeit,
  Wochentag, Tag und Abstand, `KeepLast`, `KeepDaily`, `KeepWeekly`, `KeepMonthly`, `PassphraseProtected`, `IsEnabled`, `NextRunAt`.
- `BackupRun`: `PlanId?`, `TargetName`, `FileName`, `Size`, `Status` (`Running`, `Ok`, `Failed`), `Message`, `StartedAt`, `FinishedAt`,
  `Manual`; kein Audit, nach 90 Tagen gelöscht.

### Dienste (Business)

DTOs in `src/MatBiz.Contracts/Backup/`.

- `IBackups`: `StatusAsync(ct)` → `BackupStatusDto(LastOk, LastFailed, NextRun, IsBusy)`; `RunsAsync(PageQuery, ct)` → `PageResult<…>` (F-02); `RunNowAsync(Guid planId, ct)`;
  `CreateDownloadAsync(BackupScope scope, string? passphrase, ct)` (eine Datei zum Herunterladen, ohne Ziel); `ListFilesAsync(Guid targetId, ct)`;
  `StageAsync(Stream file, string? passphrase, ct)` und `StageFromTargetAsync(Guid targetId, string fileName, string? passphrase, ct)` →
  `StagedBackupDto(Token, Manifest)`; `RestoreAsync(string token, RestoreOptions options, ct)` → `RestoreResultDto(Tables, Rows, Files,
  SafetyCopy, Notes)`.
- `IBackupTargets` und `IBackupPlans`: `ListAsync`, `FindAsync`, `SaveAsync` (mit `revision`), `DeleteAsync`; `IBackupTargets.CheckAsync(id, ct)`
  → `(Ok, Message)` in Worten („Die Freigabe wurde nicht gefunden", „Das Kennwort stimmt nicht").
- Fehler als feste Codes: `backup_busy`, `backup_invalid`, `backup_newer_version`, `backup_wrong_passphrase`, `backup_target_unreachable`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Settings/Backup`, `/Settings/Backup/Targets`, `/Settings/Backup/Targets/Edit`, `/Settings/Backup/Plans`, `/Settings/Backup/Plans/Edit`, `/Settings/Backup/Restore`, `/Settings/Backup/Restore/Confirm` |
| API | keine in der Client-API: Sichern und Wiederherstellen ist Sache der Verwaltung im Web; die Aktion für die Plattform kommt mit C-01 |
| Rechte | nur Verwalter der Installation (Rolle `Admin` aus K-03, `Actor.IsAdmin`), nicht je Firma vergebbar |
| Ereignisse | keine (ein Lauf steht in `BackupRun` und im Audit) |
| Einstellungen | `Backup:TempDirectory` (Konfiguration, Standard `{data}/tmp`) |
| Erweiterungspunkte | `IBackupStore`, `IBackupStoreProvider` |

## Nicht im Umfang

- MatCloud als Ziel, die Meldung bei vollem Speicher (507) und „höchstens 10 behalten" (C-05).
- Zustand der Sicherung in `/api/health` und `/api/state`, die Aktion „Jetzt sichern" der Plattform (C-01).
- Die Dateiablage selbst (K-15); die Datenübernahme aus Generation 2 oder MatBill (X-06): Archive im Format 1 werden abgelehnt.
- Eine einzelne Firma sichern oder zurückspielen; Export für den Prüfer (S-03); Benachrichtigung bei einem gescheiterten Lauf (hat im
  Plan noch kein Paket, K-17 liefert die Grundlage).
- Einstellungen in der Oberfläche über K-09: Ziele und Pläne sind eigene Datensätze, keine erklärten Einstellungen.

## Fertig, wenn

- [x] `BackupTests` (Port aus Generation 2, 15 Tests): Zeitplan (`A_daily_plan_runs_at_its_time_in_the_clock_of_the_installation`,
      `A_plan_follows_the_change_to_winter_time`, `A_monthly_plan_on_the_31st_runs_on_the_last_day_of_a_shorter_month` …), Aufbewahrung
      (`The_rules_add_up_the_newest_and_one_per_week_and_month` …), Namen und Verschlüsselung (`A_wrong_passphrase_is_refused`,
      `A_damaged_or_cut_off_backup_is_refused`).
- [x] `BackupIntegrationTests` (gegen PostgreSQL, Namen wie in MatBill): `A_plan_writes_to_its_target_and_removes_the_backups_it_no_longer_keeps`,
      `A_plan_that_is_due_runs_by_itself_and_is_planned_again`, `A_restore_brings_back_data_and_files_and_the_numbers_go_on`,
      `A_backup_from_a_newer_version_or_a_damaged_file_is_refused_and_changes_nothing`.
- [x] Neu: `Every_schema_in_the_database_is_in_the_backup` (ein Testmodul mit eigenem Schema kommt zurück, auch ausgeschaltet),
      `A_restore_first_writes_a_safety_copy`, `Two_runs_never_overlap`, `The_key_ring_comes_back_and_secrets_stay_readable`.
- [x] `SmbBackupTests` gegen einen Samba-Server über `MATBIZ_TEST_SMB` (`host;share=…;user=…;password=…`), ohne die Variable übersprungen:
      schreiben, auflisten, lesen, löschen; ein falsches Kennwort wird in Worten gemeldet.
- [x] Kein Kennwort und kein Schlüsselsatz steht im Klartext in der Datenbank, im Audit, im Protokoll oder im Manifest (Test).
- [x] Seitentests: Ziel anlegen und prüfen, Plan anlegen, „Jetzt sichern", Datei herunterladen, hochladen, bestätigen, wiederherstellen;
      ohne das Wort der Bestätigung passiert nichts; wer kein Verwalter ist, bekommt 403.
- [x] Alle Seiten sind bei 390 px bedienbar; Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Die Seiten brauchen Anmeldung und die Rolle `Admin` (K-03, im Kopf) und das Layout (F-05, M0).
- Der Schlüsselring liegt im Archiv, damit verschlüsselte Einstellungen nach einer Wiederherstellung lesbar bleiben. Ein unverschlüsseltes
  Archiv ist deshalb so vertraulich wie die Installation selbst; die Seite „Plan" sagt das in einem Satz und empfiehlt das Kennwort.
- Ein vergessenes Kennwort macht das Archiv wertlos. Es gibt keinen Weg daran vorbei und keinen Hinweis im Dateinamen.
- Abgelehnt wird ein Archiv, dessen neueste Migration irgendeiner Historie neuer ist als die der laufenden Version. Ein älteres wird
  zurückgespielt; die fehlenden Migrationen laufen danach wie beim Start (`BizMigrator.MigrateAllAsync` aus K-01).
- Die Datenbank kommt ganz oder gar nicht zurück (eine Transaktion). Dateien werden danach ergänzt, nie gelöscht; was im Manifest steht
  und fehlt, landet in `Notes`.
- Getestet wird gegen das eigene PostgreSQL aus `MATBIZ_TEST_DB`. Jeder Test, der wiederherstellt, braucht eine eigene Datenbank
  (eine eigene `BizFactory` aus F-06, die je Fixture eine eigene Datenbank anlegt), sonst zieht er anderen Tests den Boden weg.

### Umsetzung (22.12.2026)

- **Wo:** alles im Host unter `src/MatBiz/Backup/` (Namensraum `MatBiz.Host.Backup`), die Entitäten in `Backup/Models/` im `HostDbContext`
  (Host-Migration `Backup`). Die Architekturregel der Host-Daten nennt dafür `MatBiz.Host.Backup.Models` (mit ihr den Namensraum der Dienste,
  die auch Npgsql für das binäre `COPY` brauchen); die Seiten unter `src/MatBiz/Pages/Settings/Backup/` kennen nur `IBackups`,
  `IBackupTargets`, `IBackupPlans` und die DTOs aus `MatBiz.Contracts.Backup` (Contracts 0.13.0). Eintrag „Sicherung" auf `/Settings`
  (Gruppe Technik, nur Verwalter).
- **Archiv (Format 2):** `manifest.json`, `db/<schema>.<tabelle>.bin` (alle Tabellen aller Schemas außer denen von PostgreSQL, die Historien
  der Migrationen eingeschlossen), `keys/`, `platform/` (`{data}/matplatform`), `files/` (`{data}/files`, ohne `.part`). Mit einem Präfix
  der Schemas (`BizDataOptions.SchemaPrefix`) zählen nur die Schemas mit dem Präfix; das Manifest nennt sie ohne Präfix (`kernel`, `host`,
  `sample`), damit ein Archiv auch in eine Installation mit anderem Präfix zurückgeht.
- **Wiederherstellung:** Die Historien der Migrationen bleiben, wie die laufende Version sie hat (die Struktur kommt nicht aus dem Archiv,
  nur die Daten); danach laufen `BizMigrator.MigrateAllAsync` und `ModuleStartup.PrepareAsync` wie beim Start. Eine Datenmigration einer
  neueren Version läuft auf zurückgespielten älteren Daten also nicht noch einmal. Alle Zähler (Identity und Serial, auch `Seq` des
  Änderungsprotokolls) folgen dem höchsten Wert. Danach sind alle Sitzungen gelöscht. Schlüssel werden nur ergänzt, `platform/` ersetzt;
  dann sagt eine Notiz „neu starten" (der Schlüsselring wird beim Start gelesen).
- **Neue Naht im Kern:** `IDatabaseCache` (`MatBiz.Kernel.Hosting`, `AddDatabaseCache<T>()`): jeder Zwischenspeicher von Datenbankzeilen
  vergisst bei einer Wiederherstellung (heute `SettingsCache`, `EventParties`, `ModuleRegistry`, `RightsCache`, `SessionCache`). **Wer später einen
  solchen Speicher anlegt (K-16 Geräte, …), meldet ihn so an.**
- **Ziele:** `BackupTargetKind` kennt `MatCloud` schon; `BackupStoreFactory` baut Ordner und NAS selbst, jede andere Art über
  `IBackupStoreProvider` (C-05). Ein lokales Ziel liegt außerhalb von `{data}` oder unter `{data}/backups` (relativ = darunter), nie in
  `{data}/backups/safety`. SMBLibrary spricht nur Port 445: `Port` wird gespeichert, ein anderer Wert wird beim Verbinden in Worten abgelehnt;
  die Seite zeigt das Feld deshalb nicht.
- **Seiten:** „Prüfen" speichert das Ziel und prüft es. Die Wiederherstellung kann auch eine Sicherheitskopie wählen. Das Wort der
  Bestätigung ist `WIEDERHERSTELLEN` (englisch `RESTORE`). Das Ergebnis steht in der Antwort selbst, denn danach ist niemand mehr angemeldet.
- **Tests:** `tests/MatBiz.Tests/Backup/` (38 Tests; SMB gegen einen Wegwerf-Samba `dockurr/samba` auf Port 445), Ende zu Ende
  `tests/e2e/flows/19-backup.mjs` (beide Ansichten grün). `tests/e2e/shots.mjs` beginnt auf `next` mit einem kaputten Rest
  (`l === 'airy'`) und bricht ab; Bilder gibt es deshalb noch keine (nicht Teil dieses Pakets).
