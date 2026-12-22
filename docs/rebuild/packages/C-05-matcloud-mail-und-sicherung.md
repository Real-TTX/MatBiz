---
id: C-05
title: Mail und Sicherungen über MatCloud
phase: C
lane: server
repo: MatBiz
size: M
depends: [C-04, K-19, K-20]
status: offen
---

# C-05 · Mail und Sicherungen über MatCloud

## Ziel

Eine mit MatCloud verbundene Installation braucht keinen eigenen Mailserver und kein NAS: Belege, Mahnungen und Benachrichtigungen gehen
über das Konto in MatCloud, und die Sicherung landet verschlüsselt dort. Der Mail-Dienst bekommt den Transport „MatCloud" als letzten in
der festen Reihenfolge (MatSMTP, eigener Mailserver, MatCloud), die Sicherung eine dritte Zielart hinter `IBackupStore`. Grenzen der
Cloud (Tageslimit 429, voller Speicher 507) erscheinen wörtlich und zerstören nichts.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 8 und 9; Mockup `docs/rebuild/mockups/07-verbindungen.html` (Karten MatCloud und Mail);
  `docs/rebuild/research/04-matcloud.md`, Abschnitte 1, 4 und 5.
- Repo `MatDesign`, Stand `origin/dev`: `docs/CLOUD.md`, Abschnitte 2 (Mail: Absender, Limits, Statuscodes), 3 (Reihenfolge der Wege)
  und 5 (Sicherungen); `src/MatPlatform/MatCloudConnection.cs` (`GetMailStatusAsync`, `SendMailAsync`, `MatCloudMail`,
  `MatCloudMailStatus`, `ListBackupsAsync`, `UploadBackupAsync`, `DownloadBackupAsync`, `DeleteBackupAsync`, `MatCloudBackup`,
  `MatCloudBackupList`, `MatCloudOptions.BackupTimeout`, die deutschen Sätze je Statuscode am Ende der Fehlerbehandlung).
- Repo `MatBill`, Stand `origin/dev` (Vorlage): `src/MatBill/Services/MailService.cs` (`ToCloud(MimeMessage)`, `Describe`),
  `src/MatBill/Services/Backup/BackupStores.cs` (`MatCloudBackupStore`, `BackupStoreFactory`, `BackupNames`),
  `tests/MatBill.Tests/Integration/MatCloudTests.cs` (sechs Tests), `tests/MatBill.Tests/Integration/FakeMatCloud.cs`.
- Paket K-20: `MailRoute`, `MailWay`, `MailWays.WayOf(route, matSmtpSet, smtpConfigured, cloudAvailable)`, `IMailTransport`
  (`Way`, `IsAvailable`, `SendAsync(MimeMessage, ct)`), `MailSender`, Tabelle `MailDelivery`, `IMail.StatusAsync`, Seite `/Settings/Mail`.
- Paket K-19: `IBackupStore`, `IBackupStoreProvider`, `BackupStoreFactory`, `BackupTargetKind`, `BackupCrypto`, `BackupNames`,
  Tabellen `BackupTarget`, `BackupPlan`, `BackupRun`, Seiten unter `/Settings/Backup`.
- Paket C-04 (`ICloudAccount`, `MatCloudAccount`, `IConnectionCard`, `MatCloudCard`, `FakeMatCloud`), K-02 (Name und Adresse der Firma).

## Umfang

1. **Naht erweitern.** `ICloudAccount` (Kernel, aus C-04) bekommt die Dienste der Cloud, wieder ohne MatPlatform-Typen:
   `MailStatusAsync()`, `SendMailAsync(CloudMailDto)`, `ListBackupsAsync()`, `UploadBackupAsync(name, content, keep, encrypted)`,
   `DownloadBackupAsync(id, destination)`, `DeleteBackupAsync(id)`. `MatCloudAccount` im Host übersetzt `MatCloudException` in
   `BizException` (F-02) mit festem `code` und **der Meldung von MatCloud im Wortlaut**: 401 `cloud_lost`, 403 `cloud_switched_off`
   (auch: Konto für Mail gesperrt), 413 `cloud_too_large`, 429 `cloud_mail_limit`, 502 `cloud_mail_refused`, 503
   `cloud_mail_unavailable`, 507 `cloud_storage_full`, nicht erreichbar `cloud_unreachable`.
2. **Weg der Mail.** Die Regel `MailWays.WayOf` aus K-20 kennt MatCloud schon; dieses Paket liefert, was sie als `cloudAvailable`
   bekommt: verbunden (`ICloudAccount.IsConnected`), die Cloud meldet `Available`, und der Schalter `mail.useCloud` ist an. Ist
   `MATSMTP_HOST` gesetzt, gilt weiter immer MatSMTP. Die Einstellung „Senden über" (`mail.route`) bietet „MatCloud" nur an, solange
   die Installation verbunden ist; ein fest gewählter Weg MatCloud ohne Verbindung ergibt „kein Weg" mit Begründung.
3. **Senden über MatCloud.** `CloudMailTransport : IMailTransport` (`Way = MailWay.MatCloud`) im Kern, angemeldet über DI wie die
   Transporte aus K-20. Er wandelt die fertige `MimeMessage` um (Port von `MailService.ToCloud`): Empfänger, Betreff, Text, Anhänge
   als Bytes; `SenderName` und `ReplyTo` stehen schon in der Nachricht (K-20: `mail.fromName`, `mail.replyTo`, Vorgabe Name und
   Adresse der Firma). Absender ist die Adresse der Cloud; nie wird „von" der Adresse der Firma gesendet (SPF und DKIM würden
   scheitern). `IMail.StatusAsync` nennt als `FromAddress` dann die Adresse der Cloud. Vor dem Senden prüft der Transport gegen
   `MailStatusAsync()`: höchstens `MaxRecipients` (50) Empfänger, höchstens `MaxMessageBytes` (20 MB) samt Anhängen, höchstens 20
   Anhänge; was nicht passt, wird mit eigener deutscher und englischer Meldung abgelehnt, bevor MatCloud gefragt wird. Der Mailstatus
   wird fünf Minuten gehalten.
4. **Limit 429.** Neu in `MatBiz.Kernel/Mail`: `MailDeferredException(DateTimeOffset until, string message)`. Wirft ein Transport sie,
   zählt `MailSender` (K-20) keinen Fehlversuch, setzt `NextAttemptAt = until`, schreibt die Meldung in `Error` und schickt in diesem
   Lauf keine weitere Mail über diesen Weg. `CloudMailTransport` wirft sie bei 429 mit „jetzt plus eine Stunde" und merkt den Zeitpunkt
   in `mail.cloudPausedUntil`. Ein Mahnlauf mit 300 Mails endet so mit „200 gesendet, 100 warten", nicht mit 100 Fehlern. 403 und 503
   beenden den Lauf ebenso (Aufschub um eine Stunde); 502 ist ein gewöhnlicher Fehlversuch der einen Mail.
5. **Sagen, wohin die Mail geht.** Der Satz auf `/Settings/Mail` (K-20) bekommt die Fassungen „Mails gehen über MatCloud" und
   „Ein eigener Mailserver hat Vorrang vor MatCloud". Die Karte „Mail" (`MailCard`) auf der Seite „Verbindungen" gehört
   C-10; dieses Paket baut sie nicht. Es ergänzt in ihr nur die Zeilen zu MatCloud („Mails gehen über MatCloud", „Ein eigener
   Mailserver hat Vorrang vor MatCloud", Absender der Cloud) aus `IMail.StatusAsync`. Ist C-10 noch nicht zusammengeführt, liefert es
   diese Zeilen nur über `IMail.StatusAsync` und die Texte in `connections.*.json`; C-10 zeigt sie dann beim Bau der Karte.
6. **Sicherungsziel MatCloud.** `MatCloudBackupStore : IBackupStore` im Host neben `LocalBackupStore` und `SmbBackupStore`
   (`src/MatBiz/Backup/`), nach der Vorlage in MatBill, über `ICloudAccount`: `ListAsync` (nur Namen, die `BackupNames` erkennt),
   `WriteAsync` (`keep` = `KeepLast` des Plans, höchstens 10; `encrypted` aus der Endung `.mbbackup.enc`), `OpenReadAsync` (lädt in
   eine temporäre Datei mit `DeleteOnClose`), `DeleteAsync` (nur Sicherungen dieser Instanz, `OwnDevice`), `CheckAsync` (Adresse,
   Konto, freier Platz). Angemeldet über `IBackupStoreProvider` für `BackupTargetKind.MatCloud`; `BackupStoreFactory` wird nicht
   geändert. Das Ziel hat außer dem Namen keine Felder und lässt sich nur anlegen, solange die Installation verbunden ist
   (`/Settings/Backup/Targets/Edit` blendet die Art sonst aus).
7. **Verschlüsselung ist Pflicht.** Ein Plan mit Ziel MatCloud braucht ein Kennwort (`BackupPlan.PassphraseProtected`, `BackupCrypto`);
   ohne Kennwort lässt er sich nicht speichern (`backup_cloud_needs_password`). MatCloud sieht nur die verschlüsselten Bytes und nie das
   Kennwort. Eine Datei über 2 GB wird vor dem Hochladen abgelehnt, mit dem Hinweis auf das Ziel NAS.
8. **Speicher voll (507).** Der Lauf endet als `BackupRun.Status = Failed` mit der Meldung von MatCloud im Wortlaut in `Message`, alle
   älteren Sicherungen bleiben, niemand räumt von selbst auf. `/Settings/Backup` und die Karte MatCloud zeigen den Satz, bis ein Lauf
   wieder gelingt. Ist K-17 zusammengeführt, entsteht dazu ein Punkt unter „Zu erledigen" (`ITodoSink.RaiseAsync`, Schlüssel
   `backup.cloud.failed`), den der nächste gelungene Lauf schließt.
9. **Wiederherstellen.** `IBackups.ListFilesAsync(targetId)` zeigt für MatCloud auch Sicherungen anderer Instanzen desselben Kontos
   (mit Gerätename), damit ein neuer Server den alten zurückholen kann. Der Ablauf (`StageFromTargetAsync`) bleibt der von K-19.
10. **Karte MatCloud vervollständigen** (`MatCloudCard` aus C-04): Schalter „Mails über MatCloud senden" (`mail.useCloud`) mit „Heute
    14 von 200" aus `SentToday` und `DailyLimit`; Zeile „Sicherungen nach MatCloud" mit letzter Sicherung, Größe und „verschlüsselt"
    (führt zum Plan; gibt es keinen, zu `/Settings/Backup/Plans/Edit` mit vorbelegtem Ziel); Speicheranzeige aus `ListBackupsAsync`
    (`UsedBytes` von `QuotaBytes`, davon die Sicherungen von MatBiz) mit dem Satz „Ein Speicher für alle Apps und ihre Sicherungen".
    Die Aufteilung „Dateien" und der Name des Tarifs aus dem Mockup entfallen, solange `MatCloudConnection` sie nicht liefert.
11. **Fake erweitern.** `FakeMatCloud` (aus C-04) bekommt `MailLimitReached` (429), `StorageFull` (507 mit `field: "quota"`),
    `MailStopped` (403) und zählt Uploads samt `keep` und `encrypted`. Texte in `connections.*.json`, `mail.*.json`, `backup.*.json`.

### Dienste (Business)

- `ICloudAccount` (erweitert, siehe 1); DTOs in `MatBiz.Contracts/Connections`: `CloudMailStatusDto` (verfügbar, Absenderadresse,
  Höchstwerte, Tageslimit, heute gesendet, Hinweis), `CloudMailDto`, `CloudBackupDto`, `CloudStorageDto` (belegt, Kontingent,
  eigene Sicherungen).
- `CloudMailTransport : IMailTransport` und `MailDeferredException` (Kernel/Mail); `IMail` bekommt keine neue Methode.
- `MatCloudBackupStore` und sein `IBackupStoreProvider` (Host, internal); keine neuen öffentlichen Methoden an `IBackups`.

### Schnittstellen

| | |
|---|---|
| Seiten | keine neuen; ergänzt `/Settings/Mail` (K-20), `/Settings/Backup/Targets`, `/Settings/Backup/Plans/Edit` und `/Settings/Backup/Restore` (K-19), `/Settings/Connections` und `/Settings/Connections/MatCloud` (C-04) |
| API | keine neuen Endpunkte; `GET /api/apps/v1/mail` (K-20) nennt als `way` jetzt auch `MatCloud` |
| Einstellungen | global, über `AddKernelSetting`: `mail.useCloud` (Vorgabe an; aus heißt: `Auto` überspringt MatCloud), `mail.cloudPausedUntil` (vom Dienst gesetzt, ohne Feld) |
| Fehlercodes | `cloud_mail_limit`, `cloud_mail_unavailable`, `cloud_mail_refused`, `cloud_storage_full`, `cloud_too_large`, `backup_cloud_needs_password` |

## Nicht im Umfang

- Verbinden, Trennen, Zustände 401 und 403 an der Verbindung selbst: C-04. App-IDs: C-03.
- Mail-Dienst, Vorlagen, Zustellprotokoll, eigener Mailserver, MatSMTP: K-20. Sicherungsarchiv, Pläne, Aufbewahrung, NAS: K-19.
- Belege und Mahnungen versenden: V-11 und V-10. Sie rufen `IMail` und merken von diesem Paket nichts.
- Sicherungen des Desktop-Clients (App-ID `biz`): nicht vorgesehen, der Client hält nur einen Cache (D-03).
- Dokumente in den Drive von MatCloud legen: nicht vorgesehen (kein Zugriff für `matbiz`); Belege nach MatPaper legt C-07.

## Fertig, wenn

- [ ] `MailWayTests` (aus K-20) um den Tabellentest `The_way_follows_the_route_matsmtp_the_own_server_and_the_cloud` erweitert (nach
      `The_way_of_a_mail_follows_the_route_and_what_is_set_up` in MatBill): alle Kombinationen aus Weg, MatSMTP gesetzt, eigener Server
      eingerichtet, Cloud verbunden, Cloud verfügbar und `mail.useCloud`.
- [ ] Test `A_mail_through_MatCloud_carries_the_company_as_sender_name_and_reply_to` (der Fake sieht `senderName`, `replyTo`, Anhang).
- [ ] Test `The_daily_limit_defers_the_rest_and_counts_no_failed_attempt`: nach 429 steht die Meldung der Cloud in `MailDelivery.Error`,
      `Attempts` ist unverändert, die übrigen Mails warten, eine Stunde später (gestellte Uhr) gehen sie hinaus.
- [ ] Test `A_mail_too_large_or_with_too_many_recipients_is_refused_before_MatCloud_is_asked`.
- [ ] Test `A_plan_backs_up_to_MatCloud_encrypted_and_the_backup_comes_back` (übernommen aus MatBill): hochladen, auflisten,
      wiederherstellen; der Fake hat nur verschlüsselte Bytes gesehen und `keep` höchstens 10.
- [ ] Tests `A_plan_for_MatCloud_without_a_password_cannot_be_saved`, `Only_backups_of_this_instance_are_deleted` und
      `A_full_storage_fails_the_run_with_the_words_of_MatCloud_and_deletes_nothing` (507).
- [ ] Test `A_device_removed_in_MatCloud_stops_mail_through_it` (übernommen): der Weg wird „kein Weg" mit Begründung, `Auto` fällt nicht
      still auf nichts zurück.
- [ ] Ende zu Ende (Playwright, `tests/e2e/flows/`): ohne Verbindung fehlt „MatCloud" in „Senden über" und bei den Zielarten; die Karte
      MatCloud zeigt keine Schalter. Mit Verbindung laufen Versand und Sicherung in den Integrationstests gegen den Fake.
- [ ] Texte deutsch und englisch (die Sätze von MatCloud bleiben deutsch und unverändert), Architekturtests grün (kein
      MatPlatform-Typ außerhalb des Hosts), Build ohne Warnung.

## Hinweise

- MatCloud zählt Mails je Konto: 200 in 24 Stunden als Vorgabe, dazu Grenzen der ganzen Cloud. Mehrere Firmen einer Installation teilen
  sich das Konto und damit das Limit (siehe C-04). Newsletter gehören nicht über diesen Weg.
- **Eine zurückgespielte Kopie der Installation ist dasselbe Gerät** (C-04): „Trennen" oder „Neu verbinden" dort beendet die Verbindung des Originals.
- Der Tarif Free hat 1 GB für alle Apps und Sicherungen eines Kontos. Eine echte Sicherung mit Belegen wächst darüber hinaus; mehr Platz
  vergibt nur die Administration der Cloud. Der Text an der Karte sagt das, bevor der erste Lauf scheitert (belegt und Kontingent sind bekannt).
- MatCloud behält die letzten 10 Sicherungen je App und Gerät. `KeepDaily`, `KeepWeekly` und `KeepMonthly` eines Plans gelten dort
  nicht; die Seite des Plans sagt das beim Ziel MatCloud. Hochladen darf zwei Stunden dauern (`MatCloudOptions.BackupTimeout`).
- Die Meldungen von MatCloud sind deutsch (`ApiError.message`). In der englischen Oberfläche stehen sie als Zitat hinter einem englischen
  Einleitungssatz. `MailSender` gehört K-20; dieses Paket ändert dort nur die Behandlung von `MailDeferredException`.
