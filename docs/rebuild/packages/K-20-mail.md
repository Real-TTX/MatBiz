---
id: K-20
title: Mail-Dienst und Vorlagen
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-09]
status: in-arbeit
---

# K-20 · Mail-Dienst und Vorlagen

## Ziel

Der Kern bekommt einen Mail-Dienst, den jedes Modul benutzt: Eine Mail wird eingereiht, über den Weg verschickt, der eingerichtet ist
(MatSMTP, eigener Server, später MatCloud), bei einem Fehler wiederholt und mit ihrem Ausgang protokolliert. Dazu kommen Vorlagen je
Belegart und Sprache mit Platzhaltern. Rechnungsversand (V-11), Mahnungen (V-10) und die Mail über MatCloud (C-05) bauen darauf auf.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3 (Schichten), 8 Punkt 1 (Reihenfolge MatSMTP, eigenes SMTP, MatCloud) und 9 (Nachbarn: Mail).
- MatBill, Stand `origin/dev`: `src/MatBill/Services/MailService.cs`: `MailWay` und `WayOf` (welcher Weg gilt gerade), `NewMessage` (Absendername,
  Antwortadresse der Firma, Blindkopie), `DeliverAsync` (MailKit, `SecureSocketOptions`), `Describe` (Fehler in Worten statt Ausnahmetext),
  `SendPendingAsync` mit `Backoff` (drei Versuche: nach 10 Minuten, einer Stunde, sechs Stunden), `ToCloud` (zeigt, was der Weg MatCloud
  später braucht). Dazu `src/MatBill/Configuration/AppConfig.cs`: `MailRoute`, `MailSecurity`, `MailConfig` (Platzhalter `{Number}`,
  `{Customer}`, `{Amount}`, `{DueDate}`, `{Company}`) und `src/MatBill/Pages/Admin/Mail.cshtml(.cs)` (Felder, „Testmail senden").
- MatDesign, Stand `origin/dev`: `src/MatPlatform/MatSmtpSettings.cs` und `src/MatPlatform/README.md`, Abschnitt „Mail through MatSMTP":
  Ist `MATSMTP_HOST` gesetzt, geht **alle** Mail über MatSMTP, und die eigenen Servereinstellungen werden als fest angezeigt.
- K-09: wie ein Kernbereich Einstellungen erklärt (Typen, `Secret`, Geltung global oder je Firma) und liest.

## Umfang

1. **Platzhalter** als reine Funktion in `src/MatBiz.Domain/Mail/MailText.cs`: `MailText.Render(string template, IReadOnlyDictionary<string, string> values)`
   ersetzt `{Name}` ohne Rücksicht auf Groß- und Kleinschreibung, lässt Unbekanntes stehen und meldet es (`MailText.Unknown(template, names)`),
   damit die Seite der Vorlagen davor warnen kann. Nur Text, kein HTML.
2. **Weg** in `src/MatBiz.Kernel/Mail/`: `MailRoute` (`Auto`, `MatSmtp`, `Smtp`, `MatCloud`), `MailWay` (`None`, `MatSmtp`, `Smtp`, `MatCloud`) und
   `MailWays.WayOf(route, matSmtpSet, smtpConfigured, cloudAvailable)`: `Auto` nimmt MatSMTP, sonst den eigenen Server, sonst MatCloud;
   ist `MATSMTP_HOST` gesetzt, gilt immer MatSMTP. Transporte hinter `IMailTransport` (`MailWay Way`, `bool IsAvailable`,
   `Task SendAsync(MimeMessage, ct)`): `MatSmtpTransport` (liest `MatSmtpSettings`) und `SmtpTransport` (MailKit 4, Einstellungen aus K-09).
   Den Transport für MatCloud meldet C-05 an; solange er fehlt, ist dieser Weg in der Oberfläche nicht wählbar.
3. **Einreihen und Senden:** `IMail.QueueAsync` schreibt `MailDelivery` und den fertigen Inhalt; der Hintergrunddienst `MailSender` holt alle
   30 Sekunden fällige Zeilen (höchstens 20), sendet, schreibt den Ausgang und plant bei einem Fehler den nächsten Versuch. Nach dem dritten
   Fehlschlag bleibt die Zeile `Failed` und lässt sich von Hand erneut senden. Fehler stehen in Worten da (Port von `Describe`).
4. **Vorlagen:** Module erklären ihre Vorlagen mit der Erweiterungsmethode `MailTemplate(…)`, die dieses Paket in einer eigenen Datei über
   `ModuleBuilder.Add<T>` (K-05) mitbringt und die die Naht `IMailTemplateSource` speist, mit Schlüssel,
   Namen, Platzhaltern und Standardtexten aus dem Textkatalog; die Firma überschreibt Betreff und Text je Sprache.
5. **Seiten** in `src/MatBiz.Web/Pages/Settings/Mail/` (Verwaltungsseiten des Kerns, mit eigener Zeile auf `/Settings`, K-09):
   `/Settings/Mail` (Weg, Server, Absender, „Testmail senden", ein Satz, über welchen Weg Mails gerade gehen), `/Settings/Mail/Templates`
   mit `Edit` (Reiter je Sprache, Liste der Platzhalter, Vorschau mit Beispielwerten, „Auf Standard zurücksetzen") und `/Settings/Mail/Log`
   (Empfänger, Betreff, Weg, Zustand, Fehler, „Erneut senden").
6. **API** `MailApi.Map(RouteGroupBuilder api)` in `src/MatBiz.Web/Api/Kernel/MailApi.cs`; Texte in `mail.de.json` und `mail.en.json`.

### Daten

Schema `kernel`, `internal`, Spalten aus ARCHITECTURE 5.1.

- `MailDelivery`: `TemplateKey?`, `RecordType?`, `RecordId?` (uuid), `To`, `Cc`, `Bcc` (Text, Adressen mit Komma), `Subject` (höchstens 300),
  `Way`, `State` (`Pending`, `Sent`, `Failed`), `Attempts`, `NextAttemptAt?`, `SentAt?`, `Error` (höchstens 500), `DedupKey?` (höchstens 200),
  `AttachmentNames` (Text), `Size`. Eindeutig je `(CompanyId, DedupKey)` für nicht leere Schlüssel; Index auf `(State, NextAttemptAt)`.
- `MailContent`: `MailDeliveryId` (eindeutig), `Mime` (bytea, die fertige Nachricht). Gelöscht, sobald die Mail raus ist, sonst 30 Tage nach
  dem letzten Versuch. Kein Audit, kein Eintrag im Änderungsprotokoll (`INotAudited`, `INotInChangeLog` aus K-01).
- `MailTemplate`: `Key` (z. B. `invoicing.invoice`), `Language` (`de`, `en`), `Subject`, `Body`; eindeutig je `(CompanyId, Key, Language)`.
  Es gibt nur Zeilen für Überschriebenes.

### Dienste (Business)

DTOs in `src/MatBiz.Contracts/Mail/`.

- `IMail`: `StatusAsync(ct)` → `MailStatusDto(Available, Way, FromAddress, FixedByPlatform)`; `QueueAsync(MailRequest request, ct)` →
  `MailDeliveryDto` oder Fehler (`mail_not_configured`, `mail_no_recipient`, `mail_bad_address`, `mail_too_large`); `SendTestAsync(string to, ct)`
  → Fehlertext oder nichts; `RetryAsync(Guid deliveryId, ct)`; `ListAsync(MailLogQuery q, ct)`; `ForRecordAsync(RecordRef record, ct)`.
  `MailRequest(To, Cc, Subject, Body, Attachments, TemplateKey?, Record?, DedupKey?, Language?)` mit `MailAttachment(FileName, ContentType, Content)`.
- `IMailTemplates`: `ListAsync(ct)` → erklärte Vorlagen mit dem Vermerk „angepasst"; `GetAsync(string key, string language, ct)`;
  `SaveAsync(string key, string language, string subject, string body, long revision, ct)`; `ResetAsync(key, language, ct)`;
  `RenderAsync(string key, string language, IReadOnlyDictionary<string, string> values, ct)` → `RenderedMail(Subject, Body)`.
- `IMailTemplateSource` (Naht, in `MatBiz.Kernel`): `IEnumerable<MailTemplateDefinition> Templates` mit `MailTemplateDefinition(Key, Module,
  NameKey, Placeholders, DefaultSubjectKey, DefaultBodyKey)`. Vorlagen eines ausgeschalteten Moduls erscheinen nicht.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Settings/Mail`, `/Settings/Mail/Templates`, `/Settings/Mail/Templates/Edit`, `/Settings/Mail/Log` |
| API | `GET /api/apps/v1/mail` (Zustand: `available`, `way`, `fromAddress`), `GET /api/apps/v1/mail/deliveries?recordType=&recordId=`, `POST /api/apps/v1/mail/deliveries/{id}/retry` |
| Rechte | `kernel.mail.manage` („Mail einrichten": Server, Vorlagen) und `kernel.mail.read` („Mail-Protokoll lesen"), Konstanten in `KernelRights`; die Einstellungen der ganzen Installation (Server) nur für Verwalter |
| Ereignisse | `kernel.mail.sent`, `kernel.mail.failed` (veröffentlicht; Nutzlast: Zustellung, Vorlage, Datensatz, Empfänger, Versuch, Fehler in Worten; nie Text oder Anhang) |
| Einstellungen | global: `mail.route`, `mail.host`, `mail.port` (587), `mail.security` (`Auto`, `StartTls`, `SslOnConnect`, `None`), `mail.userName`, `mail.password` (Secret), `mail.fromAddress`; je Firma: `mail.fromName` (Standard: Name der Firma), `mail.replyTo` (Standard: E-Mail der Firma), `mail.bcc`, `mail.signature` |
| Erweiterungspunkte | `IMailTransport` (weitere Wege), `IMailTemplateSource` (Module) |

## Nicht im Umfang

- Der Weg MatCloud: Transport, Grenze von 200 Mails am Tag, `429` (C-05). Hier entsteht nur der Wert `MailRoute.MatCloud` und die Naht.
- Belege mit PDF und XML versenden, Zustellstatus am Beleg, Freigabe-Link (V-11); Mahnschreiben und ihre Vorlagen (V-10). Dieses Paket
  liefert im Testprojekt eine Beispielvorlage, keine fachliche.
- Die Verbindung `mail.smtp` im Plattform-Manifest und auf der Seite „Verbindungen" (C-01, C-04).
- Mails empfangen, Postfächer, Serienbriefe und Mails in HTML mit eigenem Layout.
- Benachrichtigungen per Mail: P-02 (K-17 und dieses Paket sind die Grundlage).

## Fertig, wenn

- [ ] `MailTextTests` (Domain): Platzhalter werden ersetzt, Schreibweise egal, Unbekanntes bleibt stehen und wird gemeldet, geschweifte
      Klammern im Wert werden nicht noch einmal ersetzt.
- [ ] `MailWayTests`: `Auto_prefers_matsmtp_then_the_own_server_then_matcloud`, `With_matsmtp_set_every_route_goes_through_matsmtp`,
      `A_fixed_route_that_is_not_set_up_sends_nothing`.
- [ ] `MailDeliveryTests` (gegen PostgreSQL, mit einem Test-Transport): `A_queued_mail_is_sent_and_its_content_is_removed`,
      `A_failed_mail_is_tried_three_times_with_growing_gaps_and_then_stays_failed`, `The_same_dedup_key_is_sent_once`,
      `Without_a_way_a_mail_is_refused_in_words`, `Reply_to_and_sender_name_come_from_the_company`, `Another_company_never_sees_the_log`.
- [ ] `SmtpTransportTests` gegen einen SMTP-Empfänger im Testprozess (prüfen: Paket `SmtpServer`, nur im Testprojekt): Text, Umlaute im
      Betreff, ein Anhang, Blindkopie; ein falsches Kennwort wird in Worten gemeldet.
- [ ] `MailTemplateTests`: Standardtext aus dem Textkatalog in der gewünschten Sprache, Überschreiben je Firma, Zurücksetzen; die Vorlage
      eines ausgeschalteten Moduls fehlt in der Liste.
- [ ] Grenzen gelten auf jedem Weg: höchstens 50 Empfänger, 20 Anhänge, 20 MB; darüber `mail_too_large` vor dem Einreihen.
- [ ] Das Kennwort des Servers steht verschlüsselt in der Datenbank und erscheint weder auf der Seite noch im Audit oder im Protokoll (Test).
- [ ] Seitentest und `tests/e2e`: Server eintragen, Testmail senden, Vorlage ändern und in der Vorschau sehen, Eintrag im Protokoll
      öffnen; mit `MATSMTP_HOST` sind die Serverfelder fest. Alle Seiten sind bei 390 px bedienbar.
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Die Grenzen (50, 20, 20 MB) sind die von MatCloud (`research/04-matcloud.md`, Abschnitt 1). Sie gelten hier für alle Wege, damit ein
  Wechsel des Wegs nie eine Mail scheitern lässt, die vorher ging.
- Der fertige Inhalt liegt in der Datenbank und nicht im Volume, weil ein neuer Versuch die Anhänge braucht und K-15 keine Voraussetzung
  ist. Er wird nach dem Versand gelöscht; das Protokoll behält nur Namen und Größe der Anhänge.
- `QueueAsync` läuft im Kontext des Kerns, nicht in der Transaktion des aufrufenden Moduls. Wer eine Mail aus einem Ereignis-Handler
  einreiht, setzt `DedupKey` (z. B. die Id des Ereignisses), damit eine zweite Zustellung des Ereignisses keine zweite Mail auslöst.
- Absender: Über MatSMTP und den eigenen Server gilt `mail.fromAddress`, der Name ist der der Firma, Antworten gehen an `mail.replyTo`.
  Über MatCloud ist die Absenderadresse die der Cloud (C-05); die Seite sagt deshalb immer in einem Satz, welcher Weg gerade gilt.
- Der Hintergrunddienst handelt ohne Person über `IBizHost.RunAs(BizActor.System(companyId))` (F-02, `Channel = System`) und geht
  Firma für Firma vor. Einen gemeinsamen Planer für Hintergrundläufe je Firma baut später P-01; bis dahin bleibt `MailSender` ein eigener
  Hintergrunddienst.

### Stand nach dem Bau (22.12.2026)

- **Domain** (0.5.0): `Mail/MailText` (`Render`, `Unknown`, `Names`; ein Durchgang, Werte werden nie noch einmal ersetzt) und
  `Mail/MailLimits` (50 Empfänger, 20 Anhänge, 20 MB, Betreff 300; `Split` für Adressfelder mit Komma oder Semikolon).
- **Contracts** (0.14.0): `Mail/MailDtos.cs` mit den Enums `MailRoute`, `MailWay`, `MailSecurity`, `MailDeliveryState` (als Text in JSON),
  `MailStatusDto`, `MailRequest`, `MailAttachment`, `MailDeliveryDto`, `MailLogQuery`, Vorlagen-DTOs, `MailSettingsDto` (Server/Firma),
  `MailEvents` und `MailEvent`; `KernelRights.MailManage`/`MailRead`. Abweichung: `MailRoute` und `MailWay` liegen in den Contracts statt
  in `MatBiz.Kernel/Mail`, weil die DTOs sie tragen; `MailWays.WayOf` liegt im Kern.
- **Kern** (`src/MatBiz.Kernel/Mail/`): `MailWays`, `IMailTransport` (zusätzlich `FromAddress`: MatSMTP nennt seine Absenderadresse,
  MatCloud keine), `MatSmtpTransport`, `SmtpTransport`, `SmtpDelivery` (MailKit 4.18.2, 30 s), `MailErrors.Describe` (Port, Texte
  `mail.Error.*`; ein anderer Weg wirft `MailTransportException` mit seinem Satz), `MailService : IMail`, `MailSender`,
  `MailTemplateDefinition`/`MailTemplateBuilder.MailTemplate(…)`/`IMailTemplateSource`/`IMailTemplates`, `MailSettings`,
  `MailSettingsService` (Seite „E-Mail"), `MailServices.AddMail` (eine Zeile in `KernelServices`). Migration `Mail` (nach K-04/K-10/K-19
  neu erzeugt).
- **MatSMTP:** Der Kern sieht den Host nicht; `MatSmtpTransport` liest deshalb `PlatformSmtp` (Kern), das der Host aus MatPlatforms
  `MatSmtpSettings` füllt (`src/MatBiz/Platform/PlatformMail.cs`, eine Zeile in `Program.cs`). Ohne `MATSMTP_HOST` ist es `PlatformSmtp.None`.
- **Einstellungen:** Die Schlüssel `mail.*` sind Einstellungen des Kerns (K-09, `IKernelSettings`, Passwort als `Secret` über
  `ISecretProtector`), erscheinen aber nicht auf „Allgemein" (`SettingsFormPageModel.Shows`, `GeneralModel` lässt `mail.` aus). Die Seite
  „E-Mail" speichert über `MailSettingsService` mit den Regeln von K-09 (`SettingRules`, `SettingsStore`, Cache, Audit `settings.changed`
  nur mit Schlüsselnamen), aber mit eigenen Rechten: Server nur Verwalter (und gesperrt mit MatSMTP, `fixed`), Absender der Firma mit
  `kernel.mail.manage`. Über `GET/PUT /api/apps/v1/settings/kernel` (K-09) sind die Schlüssel weiter erreichbar (Firmenebene dort mit
  `kernel.settings.manage`). Der Weg MatCloud ist nur wählbar, solange ein `IMailTransport` mit `MailWay.MatCloud` angemeldet ist (C-05).
- **Daten:** `MailDelivery` hat zusätzlich `LastAttemptAt` (für „30 Tage nach dem letzten Versuch") und einen Index auf
  `(CompanyId, RecordType, RecordId)`; `MailDelivery` und `MailContent` sind `INotAudited, INotInChangeLog`; `MailTemplate` ist eine
  `CompanyEntity` mit eindeutigem Index nur über nicht gelöschte Zeilen („Zurücksetzen" löscht weich, danach geht ein neuer Text).
- **Versuche:** erster Versuch beim nächsten Lauf, nach Fehlern 10 Minuten und eine Stunde, der dritte Fehlschlag bleibt `Failed`
  (`MailService.Backoff`; die sechs Stunden aus MatBill kommen bei drei Versuchen auch dort nie dran). „Erneut senden" sendet sofort, ist
  ein Versuch mehr und braucht `kernel.mail.manage`. Der Inhalt einer fehlgeschlagenen Mail wird 30 Tage nach dem letzten Versuch im
  Lauf des Senders gelöscht; danach ist „Erneut senden" nicht mehr möglich.
- **Testmail:** ist die Vorlage `kernel.test` des Kerns (Platzhalter `{Company}`, in der Firma änderbar), geht sofort hinaus, steht im
  Protokoll und wird bei einem Fehler nicht automatisch wiederholt. Fehler stehen im Protokoll in der Sprache der Firma.
- **Ereignisse:** `kernel.mail.sent` bei Erfolg, `kernel.mail.failed`, wenn eine Mail endgültig scheitert (nach dem dritten Versuch oder
  einem Versuch von Hand); Nutzlast `MailEvent` (Empfänger = An und Kopie). Vertrag `tests/contracts/events.json` ergänzt.
- **Seiten:** `/Settings/Mail` (Satz zum Weg, Server, Absender, Testmail), `/Settings/Mail/Templates`, `/Settings/Mail/Templates/Edit`
  (Reiter je Sprache, Platzhalter, „Vorschau zeigen" rendert das Formular mit Beispielwerten ohne Speichern), `/Settings/Mail/Log`
  (Liste mit Zustand und Suche, `?id=` öffnet einen Eintrag mit „Erneut senden"); `[RequireRight]` wie K-04 verlangt, Einträge in
  `/Settings` („E-Mail" in Firma, „Mail-Protokoll" in Daten). Rechte über `AddKernelRight` mit Texten `mail.Right.*`.
- **API** `MailApi.Map` ist nicht eingehängt (K-16); die Tests hängen sie über einen `IStartupFilter` ein (`MailFactory`). `GET mail`
  liefert zusätzlich `fixedByPlatform`; `GET mail/deliveries` nimmt außerdem `state`, `q`, `page`, `pageSize`.
- **Tests:** `tests/MatBiz.Tests/Mail/` (`MailFactory` mit Test-Weg im Speicher, Testmodul `mailtest` mit der Beispielvorlage
  `mailtest.notice`, MatSMTP per `MailFactory.WithPlatform()`), `SmtpTransportTests` gegen `SmtpServer` 11.1.0 im Testprozess,
  `tests/MatBiz.Domain.Tests/Mail/MailTextTests.cs`. Ende zu Ende: `tests/e2e/flows/45-mail.mjs` (Server `smtp.invalid`: die Testmail
  scheitert in Worten, es verlässt keine Mail den Rechner).
- **Für spätere Pakete:** C-05 meldet einen `IMailTransport` mit `MailWay.MatCloud` an (scoped, `IsAvailable` = verbunden, `FromAddress`
  null, Fehler wie 429 als `MailTransportException` mit Satz). V-10/V-11 erklären Vorlagen mit `module.MailTemplate(…)`, rendern mit
  `IMailTemplates.RenderAsync` und reihen mit `IMail.QueueAsync` (mit `Record` und, aus Ereignissen, `DedupKey`) ein; den Stand am Beleg
  liefert `IMail.ForRecordAsync`. P-01 übernimmt `MailSender`, P-02 kann auf `kernel.mail.failed` hören.
