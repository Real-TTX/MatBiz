---
id: K-24
title: Kennwort vergessen und Einladungen
phase: K
lane: server
repo: MatBiz
size: S
depends: [K-03, K-20]
status: fertig
---

# K-24 · Kennwort vergessen und Einladungen

## Ziel

Wer sein Kennwort vergessen hat, bekommt einen Link per Mail und setzt ein neues, ohne dass ein Verwalter eingreifen muss. Ein Verwalter
legt eine Person an, ohne ihr Kennwort zu kennen: Sie bekommt eine Einladung und wählt ihr Kennwort selbst. Beides funktioniert nur,
wenn Mail eingerichtet ist und MatBiz seine öffentliche Adresse kennt; sonst bleibt es beim Setzen durch den Verwalter (K-03).

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3 und 5.4; `Matthix.Apps/docs/LOGIN.md` (Stand `origin/main`, „Jede App": Anmeldung
  immer mit E-Mail).
- MatIdentity, Stand `origin/dev` (Vorlage, wird übernommen): `src/MatIdentity.Core/Entities/AccountToken.cs` (Zweck, nur der Hash,
  einmal gültig, ein neuer ersetzt den alten), `src/MatIdentity.Core/Users/AccountTokenService.cs` (`IssueAsync`, `FindAsync`,
  `UseAsync`, `RevokeAsync`, `CountSinceAsync`, Laufzeiten 30 Minuten und 7 Tage), `src/MatIdentity.Core/Users/AccountMailService.cs`
  (`RequestPasswordResetAsync` mit höchstens drei Mails je Stunde, `InviteAsync`, `SetPasswordAsync`),
  `src/MatIdentity.Web/Pages/Account/Forgot.cshtml(.cs)` (gleiche Antwort in jedem Fall, nur mit Mail und öffentlicher Adresse),
  `Reset.cshtml(.cs)`, Tests `tests/MatIdentity.Tests/AccountMailTests.cs` (die ersten drei Tests) und `RecordingMailTransport.cs`.
- K-03: `Account`, `HostDbContext`, `PasswordRules.Check`, `PasswordHasher`, `SignInService.EndAllSessionsAsync`, `UnlockAsync`, Grenze
  `signin`, Seiten `/Account/Login` und die Verwaltung der Konten (nach G6 `/Settings/Users`, `/Settings/Users/Edit`).
- K-20: `IMail.QueueAsync`, `IMail.StatusAsync`, `IMailTemplateSource`, `MailTemplateDefinition`, `DedupKey`. K-09: Einstellung
  `publicUrl` (die Variable `MAT_PUBLIC_URL` gewinnt). K-04: Seite „Personen", `PeopleService` (Hinzufügen über die genaue E-Mail).

## Umfang

1. **Schlüssel der Links** (Port von `AccountToken`/`AccountTokenService`) im Host: Entität `AccountLink` in `HostDbContext`,
   `AccountLinkService` mit `IssueAsync(accountId, purpose, email)`, `FindAsync(key, purposes)`, `UseAsync`, `RevokeAsync`,
   `CountSinceAsync`. Schlüssel: 32 Zufallsbytes, Base64-URL; gespeichert wird nur SHA-256; ein Link gilt einmal, ein neuer desselben
   Zwecks beendet den alten. Laufzeiten: `PasswordReset` 30 Minuten, `Invitation` 7 Tage.
2. **Kennwort vergessen** (`AccountMailService.RequestResetAsync(email)`): Mail nur an ein aktives Konto mit dieser E-Mail, nur wenn
   `IMail.StatusAsync().Available` und eine öffentliche Adresse da sind, höchstens drei Links je Stunde und Konto. Die Antwort ist in
   jedem Fall dieselbe und kommt ohne Zeitunterschied (die Mail wird nur eingereiht). Ein Konto, das mit MatIdentity verknüpft ist und
   kein lokales Kennwort hat (`IAccounts.IdentitySubjectAsync` nicht leer, C-02), bekommt keinen Link.
3. **Einladung** (`InviteAsync(accountAppId)`, nur Verwalter): Ein Konto entsteht ohne Kennwort (`PasswordHash` leer, wie bei C-02) und
   bekommt den Link „Kennwort wählen". Scheitert das Einreihen, wird der Link zurückgezogen und der Grund am Formular genannt. Eine
   offene Einladung erkennt die Liste der Konten („Eingeladen", „Einladung erneut senden").
4. **Kennwort setzen** (`SetPasswordAsync(key, password)`): prüft den Link und `PasswordRules.Check`, setzt den Hash, hebt eine Sperre
   auf (`FailedSignIns = 0`), verbraucht den Link, beendet alle Sitzungen des Kontos und meldet die Person an. Der zweite Schritt (TOTP)
   bleibt, wie er ist: ein eingerichteter Code wird danach bei der Anmeldung verlangt.
5. **Mails:** zwei Vorlagen des Kerns über `IMailTemplateSource`: `kernel.account.reset` und `kernel.account.invitation` mit den
   Platzhaltern `{Name}`, `{Link}`, `{ValidUntil}`, `{Company}`, `{InvitedBy}`; Standardtexte im Textkatalog. Eingereiht mit
   `DedupKey = "account-link:<Id des Links>"`. Absender ist die Firma, in der die Person zuletzt gearbeitet hat
   (`CompanyMember.LastUsedDate`), sonst die erste aktive Firma; dafür läuft `QueueAsync` als `BizActor.System(companyId)`.
6. **Seiten** im Host (`_LayoutAuth`): `/Account/Forgot` (Feld „E-Mail", danach ein Satz „Wenn es ein Konto mit dieser Adresse gibt …"),
   `/Account/Reset?token=…` (für beide Zwecke; Überschrift „Neues Kennwort" oder „Willkommen, wähle dein Kennwort"; abgelaufener Link:
   Satz und Weg zu „Kennwort vergessen"). Die Anmeldeseite zeigt „Kennwort vergessen?" nur, wenn Mail und Adresse da sind.
   `/Settings/Users/Edit`: beim Anlegen „Einladung per Mail senden" statt der Kennwortfelder. K-04 „Personen": Ein Verwalter, der eine
   unbekannte E-Mail einträgt, bekommt „Einladen" (Konto, Mitgliedschaft und Rollen in dieser Firma, dann die Einladung).
7. **Audit** über `IAuditLog.WriteAsync` (K-14): `account.reset-requested` (nur bei bekanntem Konto), `account.invited`,
   `account.password-set`. Texte in `account.*.json` und `mail.*.json`.

### Daten

| Tabelle (Schema `host`, `internal`, `INotInChangeLog`) | Wichtige Spalten | Regel |
|---|---|---|
| `AccountLink` | `AccountId`, `Purpose` (`PasswordReset`, `Invitation`), `TokenHash` (64, `[NoAudit]`), `Email`, `ExpiresAt`, `UsedAt` | `TokenHash` eindeutig; ein offener Link je Konto und Zweck |

### Dienste (Business)

- `AccountMailService` (Host): `IsAvailableAsync()`, `RequestResetAsync(email, ct)`, `InviteAsync(accountAppId, ct)` → Fehlertext oder
  nichts, `FindLinkAsync(key, ct)` → `AccountLinkDto(Purpose, Name, Email, ExpiresAt)?`, `SetPasswordAsync(key, password, ct)`.
- `IAccounts.CreateAsync(AccountInput)` nimmt `Invite = true` ohne Kennwort; `AccountListItemDto` bekommt `IsInvited`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Account/Forgot`, `/Account/Reset`; Ergänzungen in `/Account/Login`, `/Settings/Users`, `/Settings/Users/Edit`, „Personen" (K-04) |
| API | `POST /api/apps/v1/accounts/{id}/invite` (nur Verwalter; sendet die Einladung erneut). Kennwörter gehen nie über die API. |
| Grenzen | `/Account/Forgot` und `/Account/Reset` unter der Grenze `signin` (K-03) |
| Ereignisse | `host.account.invited` (veröffentlicht) |

## Nicht im Umfang

- Mail-Dienst und Vorlagen-Seite: K-20. Anmeldung über MatIdentity und dessen eigenes „Kennwort vergessen": C-02, MatIdentity.
- Bestätigen einer geänderten E-Mail-Adresse, Anmeldecode per Mail: kein Paket (Vorschlag, wenn gebraucht).
- Passkeys und MatAccounts: MatPlatform 3.0.

## Fertig, wenn

- [x] `AccountMailTests.A_forgotten_password_is_set_again_with_a_link_that_works_once` (Port, mit einem Test-Transport aus K-20).
- [x] `AccountMailTests.An_unknown_address_gets_the_same_answer_and_no_mail` (Port) und `…A_fourth_link_within_an_hour_is_not_sent`.
- [x] `AccountMailTests.An_invited_person_chooses_the_password_and_is_signed_in` (Port) und `…An_expired_or_used_link_does_nothing`.
- [x] `AccountMailTests.A_new_password_ends_every_session_and_lifts_the_lock` und `…Only_the_hash_of_a_link_is_stored`.
- [x] `AccountMailTests.Without_mail_or_public_address_there_is_no_forgot_link_and_inviting_says_why`.
- [x] `AccountMailTests.An_account_linked_to_MatIdentity_without_password_gets_no_reset_link` (mit gesetztem Subjekt in der Fixture).
- [x] Ende zu Ende (Rahmen aus F-06, Mail über den Test-Empfänger): Verwalter lädt eine Person ein, sie öffnet den Link, wählt ihr
      Kennwort und landet angemeldet auf „Heute"; „Kennwort vergessen" mit `admin@example.com`. Alle Seiten bei 390 px bedienbar.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Der Link muss auf die öffentliche Adresse zeigen (`publicUrl` aus K-09 oder `MAT_PUBLIC_URL`), nie auf den Host, den eine Anfrage
  nennt; sonst ließe sich ein Link auf eine fremde Seite umbiegen. Ohne Adresse wird beides nicht angeboten.
- Die Antwort von „Kennwort vergessen" verrät nie, ob es ein Konto gibt; dasselbe gilt für ihre Laufzeit.
- Mails eines Kontos gehören keiner Firma. Die Wahl der Firma als Absender (Schritt 5) ist eine Annahme des Plans: **Entscheidung des
  Inhabers**, ob stattdessen ein Absender der Installation (`mail.fromAddress` mit dem Namen „MatBiz") gelten soll.

### Stand nach dem Bau (22.12.2026)

- **Host:** `Accounts/Models/AccountLink.cs` (Zweck als Text gespeichert, eindeutiger `TokenHash`, ein offener Link je Konto und Zweck über
  einen gefilterten Index `"UsedAt" IS NULL`), `AccountLinkService` (Schlüssel 32 Bytes Base64-URL, SHA-256 hex klein; ein beendeter Link
  wird nicht gelöscht, sondern bekommt `UsedAt`, damit `CountSinceAsync` ihn für die Grenze von drei je Stunde zählt),
  `AccountMailService` (Port von MatIdentity). Eine Host-Migration `AccountLinks` auf `Devices` (K-16).
- **Absender:** wie im Plan angenommen: die Firma der letzten Arbeit (`CompanyResolver`), sonst die erste eigene (nach Name), sonst die erste
  aktive der Installation; `QueueAsync` läuft als `BizActor.System(firma)`. Die Entscheidung des Inhabers (Absender der Installation)
  steht weiter aus; sie wäre eine Änderung in `AccountMailService.SenderAsync`.
- **Naht für `MatBiz.Web`:** neue Schnittstelle `MatBiz.Kernel.Accounts.IAccountInvitations` (`IsAvailableAsync`, `InviteAsync(accountAppId)`
  → Grund in Worten oder null), weil Seiten und API in `MatBiz.Web` den Dienst des Hosts nicht sehen. Der Host registriert
  `AccountMailService` dafür. `IAccounts.CreateAsync` mit `AccountInput.Invite = true` legt das Konto nur an, wenn Einladungen gehen
  (sonst `invite_unavailable` am Feld `Invite`); die Einladung selbst geht mit `InviteAsync`, nachdem die Firmen gesetzt sind (die Seite
  `/Settings/Users/Edit` und „Personen" tun beides; `POST accounts` mit `invite: true` auch und antwortet bei einem Fehler 422
  `invite_failed` mit dem Grund und `account`, das Konto bleibt). `POST accounts/{id}/invite` antwortet 200 mit dem Konto oder 422 `invite_failed` (`ApiProblems`, K-16).
- **Contracts 0.18.0** (nach K-16): `AccountInput.Invite`, `AccountListItemDto.IsInvited` (letzter Parameter mit Standardwert), `AccountDto.IsInvited`,
  `AccountEvents.Invited` (`host.account.invited`, über die Outbox des Hosts wie `host.account.created`).
- **Kennwort setzen:** gilt nur, solange das Konto aktiv ist und die E-Mail des Kontos noch die des Links ist; eine Einladung nur, solange
  das Konto kein Kennwort hat. Danach sind alle offenen Links beider Zwecke beendet, alle Sitzungen beendet (`SessionCache` über
  `EndAllSessionsAsync`), Sperre aufgehoben. Mit eingerichtetem TOTP geht es über `/Account/TwoFactor` weiter (Ticket), sonst direkt
  angemeldet auf `/`. Die Rechte hängen nicht am Kennwort, `RightsCache` bleibt unberührt.
- **Konten mit MatIdentity:** ohne lokales Kennwort kein Link bei „Kennwort vergessen" und keine Einladung (`invalid`); mit lokalem
  Kennwort bekommen sie einen Link wie jedes Konto.
- **Audit:** `account.reset-requested` (nur wenn ein Link eingereiht wurde), `account.invited`, `account.password-set` (Zusammenfassung:
  über Einladung oder „Kennwort vergessen"); die Aktionen haben keine Texte im Katalog (wie die übrigen `account.*`-Aktionen von K-03).
- **Vorlagen:** `kernel.account.reset` (Name, Link, ValidUntil, Company) und `kernel.account.invitation` (dazu InvitedBy), Texte in
  `mail.*.json`; `ValidUntil` in Zone und Sprache des Kontos. Achtung: Der gerenderte Text mit dem Link liegt wie jede Mail in
  `kernel.MailContent`, bis K-20 ihn nach dem Versand entfernt; der Link gilt dann aber nur 30 Minuten bzw. 7 Tage und einmal.
- **Tests:** `tests/MatBiz.Tests/Accounts/AccountMailTests.cs` (12 Tests, eigene Fixture `AccountMailFactory` mit dem Test-Weg
  `TestMailTransport` aus K-20 und `publicUrl` = `https://biz.example.test`). Ende zu Ende `tests/e2e/flows/12-invite.mjs` mit einem
  SMTP-Empfänger im Node-Prozess (127.0.0.1, freier Port): Mail-Server und `publicUrl` werden über die Seiten gesetzt, Einladung über
  „Personen", Link im eigenen Browser, „Kennwort vergessen" mit dem Testkonto (setzt dasselbe Kennwort wieder und meldet die folgenden
  Flows neu an). Die Mail kommt mit dem Takt von `MailSender` (bis 30 s); der Flow wartet höchstens 90 s.
- **Letzter Lauf (auf `next` mit C-01):** Build ohne Warnung, `MatBiz.Tests` 561 grün (2 SMB-Tests übersprungen), Domain 260 grün;
  `serve.mjs` 590 von 591 Prüfungen grün, alle 44 von `12-invite.mjs` (beide Ansichten). Die eine rote ist `00-smoke.mjs` in der
  zweiten Ansicht: `/api/health` sagt `degraded`, weil `45-mail.mjs` in der ersten Ansicht absichtlich eine Testmail scheitern lässt und
  C-01 eine am letzten Tag aufgegebene Mail als `degraded` meldet. Das hängt nicht an K-24 (die Mails dieses Flows gehen alle hinaus);
  es braucht einen kleinen Vorschlag für `next` (Smoke-Prüfung in der zweiten Ansicht `ok` oder `degraded` zulassen, oder die
  Testmail von `45-mail.mjs` nicht als aufgegeben zählen).
