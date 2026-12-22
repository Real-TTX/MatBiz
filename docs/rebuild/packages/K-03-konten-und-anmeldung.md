---
id: K-03
title: Konten, Sitzungen, TOTP, Ersteinrichtung
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-01, K-02, F-05, F-06]
status: in-arbeit
---

# K-03 · Konten, Sitzungen, TOTP, Ersteinrichtung

## Ziel

Menschen melden sich mit E-Mail und Kennwort an, auf Wunsch mit einem zweiten Schritt (TOTP, Wiederherstellungscodes). Eine Sitzung ist
eine Zeile in der Datenbank, der Cookie nennt sie nur. Der erste Start führt durch die Ersteinrichtung: erste Firma, erster Verwalter.
Ab diesem Paket trägt `IBizHost.Actor` eine Person und ihre Firma. Die Anmeldung aus Generation 2 wird übernommen, aber hinter die Naht
`IAccounts` gelegt, damit MatAccounts aus MatPlatform 3.0 sie später ersetzen kann.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 5.4 und 11. `Matthix.Apps/docs/LOGIN.md` (Stand `origin/main`, das Repo hat kein `dev`),
  Abschnitt „Jede App" und die Schritte 4 und 7 der Reihenfolge.
- Branch `gen2`, reine Teile: `src/MatBiz.Core/Security/PasswordHasher.cs` (PBKDF2-SHA512, 210 000 Runden, Text `v1.<Runden>.<Salt>.<Schlüssel>`,
  `NeedsRehash`, `HashToken`, `RandomCode`), `Totp.cs` (`NewSecret`, `Verify` mit `lastUsedStep`, `Uri`).
- Branch `gen2`, Dienste: `src/MatBiz.Web/Services/Auth/SignInService.cs`, `TwoFactorService.cs`, `TwoFactorTicket.cs`, `SessionCache.cs`,
  `SessionCookieEvents.cs`, `UserService.cs` (`CheckPassword`), `src/MatBiz.Web/Services/Support.cs` (`SetupState`),
  `src/MatBiz.Web/Data/Entities/Identity.cs` (`User`, `UserTotp`, `UserRecoveryCode`, `UserSession`), `src/MatBiz.Web/Program.cs`
  (Grenze `signin` in `AddRateLimiter`, Umleitung auf die Einrichtung).
- Branch `gen2`, Seiten: `src/MatBiz.Web/Pages/Account/` (`Login`, `TwoFactor`, `Logout`, `Setup`, `Profile`, `Security`),
  `Pages/Admin/Users/`, `Pages/Admin/Security.cshtml(.cs)`. Tests: `tests/MatBiz.Tests/Core/TotpTests.cs`, `VersioningTests.cs`
  (`A_password_hash_verifies_only_its_password`), `Integration/PlatformTests.cs` (`A_user_does_not_reach_the_administration`,
  `Every_page_answers_for_an_administrator`), `Integration/IdentitySignInTests.cs` (nur die zwei Tests des lokalen Formulars).
- MatDo, Stand `origin/dev`: `src/MatDo/Platform/StandaloneDoHost.cs` (Akteur aus `HttpContext.Items`), `src/MatDo/Services/Auth/SessionService.cs`,
  `src/MatDo/Infrastructure.cs` (`SeedAdminAsync`, `MATDO_ADMIN_PASSWORD`), `tests/MatDo.Tests/Platform/SignInTests.cs`, `HeadlessInstallTests.cs`.
- Auf `next`: `_LayoutAuth` und `StandaloneBizHost` (F-05, F-02), `BizDbContext` und `BizEntity` (K-01), `CompanyService`, `CompanyResolver`,
  `CompanyMemberService` (K-02), `BizFactory` und `IDemoData` (F-06).

## Umfang

1. **Reine Teile** nach `src/MatBiz/Accounts/Security/` (`internal`, für `MatBiz.Tests` sichtbar): `PasswordHasher` und `Totp` unverändert
   mit ihren Tests; `PasswordRules.Check(password, email)` (mindestens 10 Zeichen, nicht die E-Mail) liefert einen Textschlüssel statt
   eines deutschen Satzes; `EmailAddress.Normalize` (getrimmt, klein).
2. **`HostDbContext : BizDbContext`** (`internal`, Schema `host`, in `src/MatBiz/Data/`), angemeldet mit `AddBizDbContext<HostDbContext>()`
   und von `BizMigrator` nach `kernel` migriert. Der Host bekommt dafür die EF-Core-Pakete. Die Ausnahmeliste des Architekturtests für den
   Host (F-04) nennt genau die Namensräume `MatBiz.Host.Data` und `MatBiz.Host.Accounts.Models`, mit Begründung. K-16 (Geräte) und K-19
   (Sicherung) legen ihre Tabellen später in denselben Kontext.
3. **Naht `IAccounts`** in `src/MatBiz.Kernel/Accounts/`, DTOs in `src/MatBiz.Contracts/Accounts/`; umgesetzt von `AccountService` im Host.
   Der Kern und `MatBiz.Web` kennen nur die Naht. Dazu `IPersonPreferences` (Vorlieben der handelnden Person) und `IRightsResolver`
   (`ResolveAsync(personId, companyId, isAdmin)` → Menge von Rechten); dieses Paket liefert für die zweite eine leere Umsetzung, K-04 die echte.
4. **Anmelden** (`SignInService` im Host, Port ohne `HttpContext`: Adresse und Browser kommen als `SessionOrigin` herein):
   Unbekannte E-Mail kostet so viel Zeit wie ein falsches Kennwort (Vergleich mit einem Blind-Hash), die Meldung nennt nie, was falsch
   war. Fünf Fehlversuche in Folge sperren das Konto für 15 Minuten; ein falscher Code zählt wie ein falsches Kennwort. Ein alter Hash
   wird beim nächsten Erfolg neu gerechnet. 30 Anmeldeversuche je Minute und Adresse (Grenze `signin`).
5. **Sitzungen:** Cookie-Schema `SessionCookie.Scheme` (`"matbiz"`), Cookie `.MatBiz.Session` (`HttpOnly`, `SameSite=Lax`, `Secure` unter
   HTTPS) mit nichts als dem Token. `SessionCookieEvents.ValidatePrincipal` fragt `SignInService.ValidateAsync(token)` (Zwischenspeicher
   15 Sekunden, Port von `SessionCache` mit `InvalidateUser`) und legt das Ergebnis in `HttpContext.Items`. Kennwort geändert: alle anderen
   Sitzungen enden. Konto abgeschaltet: alle enden. `CleanUpAsync` löscht Sitzungen, die seit 30 Tagen abgelaufen oder beendet sind.
6. **Akteur der Anfrage:** `StandaloneBizHost` baut ihn einmal je Anfrage aus der Sitzung: `PersonId` (= `Account.Id`), Name, Verwalter
   (Rolle `Admin`), Sprache, Zeitzone, `Channel = Browser`, Firma über `CompanyResolver` (Wunsch aus dem Cookie `matbiz.company`, K-02),
   Rechte über `IRightsResolver`. Nur diese Klasse und die Cookie-Ereignisse kennen die Anfrage.
7. **Zweiter Schritt** (`TwoFactorService`, Port): Einrichten mit QR-Code (Paket `QRCoder` 1.\*, als SVG in der Seite), gültig erst nach
   dem ersten richtigen Code; ein Code gilt einmal (`LastUsedStep`); zehn Wiederherstellungscodes, einmal gezeigt, als Hash gespeichert;
   das Geheimnis liegt mit Data Protection geschützt (Zweck `MatBiz.Accounts.Totp.v1`). Zwischen Kennwort und Code trägt ein geschützter
   Cookie `.MatBiz.TwoFactor` fünf Minuten lang die Person (Port von `TwoFactorTicket`). Verlangt die Richtlinie einen zweiten Schritt,
   führt jede Seite die Person auf `/Account/Security`, bis er eingerichtet ist.
8. **Ersteinrichtung** (`SetupService`): Solange es keinen Verwalter gibt, führt jede Seite auf `/Account/Setup` (Firma, Name, E-Mail,
   Kennwort zweimal). Sie legt als System-Akteur die Firma über `CompanyService.CreateAsync`, das Konto mit der Rolle `Admin` und die
   Mitgliedschaft an und meldet an. Danach gibt es die Seite nicht mehr. **Ohne Bildschirm** (nach MatDo): Sind beim Start
   `MATBIZ_ADMIN_PASSWORD` und kein Konto vorhanden, entsteht der Verwalter `MATBIZ_ADMIN_EMAIL` (Vorgabe `admin@matbiz.local`); ein
   Verwalter ohne Firma landet auf `/Settings/Companies/Edit` (K-02).
9. **Seiten** im Host unter `src/MatBiz/Pages/`: `Account/Login`, `TwoFactor`, `Setup` im `_LayoutAuth`; `Account/Profile` (Name, Sprache,
   Zeitzone, Darstellung), `Account/Security` (Kennwort, zweiter Schritt, Codes, „Andere Sitzungen beenden"), `Settings/Users` (Liste mit
   Toolbar und Pager), `Settings/Users/Edit` (Name, E-Mail, Rolle, aktiv, Kennwort setzen, Sperre aufheben, zweiten Schritt zurücksetzen,
   Firmen des Kontos über `CompanyMemberService.SetCompaniesAsync`), `Settings/Security` (Richtlinie). Diese drei liegen im Host, weil
   Konten zum Host gehören, aber unter derselben Adresse `/Settings/…` wie die Verwaltungsseiten des Kerns (`/Admin` gibt es nicht).
   Sie antworten allen außer Verwaltern mit 403 (eine Seitenkonvention für die Ordner `Settings/Users` und `Settings/Security`, kein
   Attribut je Seite). `returnUrl` wird nur befolgt, wenn sie lokal ist.
10. **API** `AccountsApi.Map(RouteGroupBuilder)` in `src/MatBiz.Web/Api/Kernel/AccountsApi.cs` über `IAccounts` (K-16 hängt sie ein).
11. **Testkonto und Fixture:** `AccountDemo : IDemoData` (`Order = 20`) legt `admin@example.com` als Verwalter und Mitglied von Klangwerk
    an; `BizFactory.LoginAsync(email)` liefert einen angemeldeten `HttpClient`. Texte in `src/MatBiz/Resources/Texts/account.de.json`
    und `account.en.json`; das Feld der Anmeldung heißt „E-Mail".

### Daten

Schema `host`, alle Entitäten `internal`, von `BizEntity` (ohne Firma), nicht im Änderungsprotokoll (`INotInChangeLog`).

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `Account` | `Email` (höchstens 254, klein), `DisplayName`, `PasswordHash` (`[NoAudit]`), `Role` (`Admin`, `User`), `IsActive`, `Language`, `TimeZone`, `Theme` (`system`, `light`, `dark`), `FailedSignIns`, `LockoutEndDate`, `LastSignInDate`, `PasswordChangedDate`, `UpdateState` | `Email` eindeutig; der letzte aktive Verwalter bleibt Verwalter und aktiv |
| `AccountTotp` | `AccountId`, `Secret` (geschützt, `[NoAudit]`), `IsConfirmed`, `LastUsedStep` | eine Zeile je Konto |
| `AccountRecoveryCode` (`INotAudited`) | `AccountTotpId`, `CodeHash`, `UsedDate` | |
| `AccountSession` (`INotAudited`) | `Token` uuid, `AccountId`, `ExpiresDate`, `LastSeenDate`, `IpAddress`, `UserAgent` (300), `RevokedDate` | `Token` eindeutig |
| `AccountPreference` (`INotAudited`) | `AccountId`, `Key` (80), `Value` (2000) | eindeutig (`AccountId`, `Key`) |
| `SecurityPolicy` | `SessionDays` (1 bis 90, Vorgabe 14), `RequireTotp` (`Off`, `Admins`, `All`) | genau eine Zeile |

`Account.PasswordHash` ist nullable: C-02 (Person aus MatIdentity) und K-24 (Einladung) legen Konten ohne Kennwort an; ein Konto ohne
Kennwort kann sich lokal nicht anmelden, bis ein Kennwort gesetzt ist.

### Dienste (Business)

- `IAccounts` (Naht im Kern): `FindAsync(ids)` und `FindByEmailAsync(email)` → `PersonDto` (`Id`, `AppId`, `Name`, `Email`, `IsActive`,
  `IsAdmin`); `ListAsync(AccountQuery)` → Seite von `AccountListItemDto`; `GetAsync(appId)` → `AccountDto`; `CreateAsync(AccountInput)`;
  `SaveAsync(appId, AccountInput, revision)`; `SetActiveAsync(appId, bool)`; `SetPasswordAsync(appId, password)`; `UnlockAsync(appId)`;
  `SaveOwnProfileAsync(ProfileInput)`; `ChangeOwnPasswordAsync(current, next)`; `AnyAdministratorAsync()`;
  `IdentitySubjectAsync(personId)` (liefert `null`, bis C-02 die Spalte bringt).
- `SignInService` (Host): `CheckPasswordAsync(email, password)` → `SignInResult` (`Success`, `SecondFactor`, `Invalid`, `LockedOut`,
  `Inactive`); `VerifySecondFactorAsync(personId, code)`; `StartSessionAsync(personId, SessionOrigin)` → Token; `ValidateAsync(token)` →
  `SessionSnapshot?`; `EndSessionAsync(token)`; `EndAllSessionsAsync(personId, exceptToken)`; `CleanUpAsync()` → Zahl der Zeilen.
- `TwoFactorService` (Host): `BeginEnrollmentAsync()`, `PendingAsync()`, `ConfirmEnrollmentAsync(code)` → Codes, `DisableAsync()`,
  `ResetAsync(appId)` (Verwalter), `NewRecoveryCodesAsync()`, `RemainingRecoveryCodesAsync()`.
- `SetupService`: `IsNeededAsync()`, `RunAsync(SetupInput)`, `SeedAdministratorAsync(email, password)`. `SecurityPolicyService`:
  `GetAsync()`, `SaveAsync(SecurityPolicyInput)`. `IPersonPreferences`: `GetAsync(key)`, `SetAsync(key, value)`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Account/Login`, `/Account/TwoFactor`, `/Account/Setup`, `POST /Account/Logout`, `/Account/Profile` („Mein Konto"), `/Account/Security` („Sicherheit"), `POST /Account/Theme`; `/Settings/Users`, `/Settings/Users/Edit`, `/Settings/Security` |
| API | unter `/api/apps/v1`: `GET account`, `PUT account` (eigenes Profil); `GET accounts`, `POST accounts`, `PUT accounts/{id}`, `POST accounts/{id}/activate`, `POST accounts/{id}/deactivate` (nur Verwalter). Kennwort und zweiter Schritt gehen nie über die API. |
| Rechte | keine: Konten verwaltet die Rolle `Admin` der Installation; die zweite Rolle heißt `User` |
| Ereignisse | `host.account.created`, `host.account.deactivated` (veröffentlicht über die Outbox von `HostDbContext`) |
| Einstellungen | `MATBIZ_ADMIN_EMAIL`, `MATBIZ_ADMIN_PASSWORD` (nur für den ersten Start ohne Bildschirm); Richtlinie `SessionDays`, `RequireTotp` |
| Erweiterungspunkte | `IAccounts`, `IRightsResolver`, `IPersonPreferences`, `SessionCookie.Scheme`, `HostDbContext` |

## Nicht im Umfang

- Rollen je Firma, Rechte, die Seite „Personen und Rechte", Schlüssel fremder Programme: K-04 (ersetzt die leere `IRightsResolver`).
- Anmeldung über MatIdentity, `?local=1`, Verknüpfen, Back-Channel-Logout, die Spalten `IdentitySubject` und `IdToken`: C-02.
- Geräte-Anmeldung (`device/start`, `device/poll`), „Verbundene Geräte", `GET me`, Einhängen der API-Gruppe: K-16.
- Kontoblock, Firmenwahl und Abmelde-Knopf in der Shell: K-11. Stammdaten und Mitgliedschaft der Firma: K-02.
- „Kennwort vergessen" per Mail und Einladungen: K-24 (braucht K-20); bis dahin setzt ein Verwalter das Kennwort.
- Passkeys und Sicherheitsschlüssel: kommen mit MatAccounts (MatPlatform 3.0), nicht hier.

## Fertig, wenn

- [ ] `TotpTests` (Port, drei Tests), `PasswordHasherTests.A_password_hash_verifies_only_its_password` (Port) und
      `…An_older_cost_asks_for_a_new_hash`, `PasswordRulesTests` sind grün.
- [ ] `SignInTests.The_local_sign_in_and_sign_out_work`, `…A_wrong_password_and_an_unknown_address_look_the_same`,
      `…Five_wrong_passwords_lock_the_account_and_the_clock_opens_it_again` (Uhr der Fixture), `…A_deactivated_account_stays_out`,
      `…A_return_address_outside_the_app_is_ignored`.
- [ ] `SessionTests.The_cookie_carries_only_a_token_and_a_revoked_session_is_worthless`, `…A_new_password_ends_every_other_session`,
      `…A_session_ends_after_the_days_of_the_policy`.
- [ ] `TwoFactorTests.The_second_step_counts_only_after_the_first_code`, `…A_code_works_once`,
      `…A_recovery_code_works_once_and_new_codes_replace_the_old_ones`, `…A_wrong_code_counts_for_the_lock`,
      `…The_policy_leads_a_person_without_a_second_step_to_the_security_page`.
- [ ] `SetupTests.The_first_start_leads_to_the_setup_and_makes_company_administrator_and_membership`,
      `…The_setup_is_gone_once_there_is_an_administrator`, `HeadlessTests.The_administrator_is_seeded_once_from_the_variables` (Port).
- [ ] `ActorTests.A_request_with_a_session_acts_as_its_person_in_its_company`, `…A_user_does_not_reach_the_administration` (Port, jetzt 403),
      `…The_last_administrator_cannot_be_demoted_or_deactivated`, `Every_page_answers_for_an_administrator` (Port, Seiten dieses Pakets).
- [ ] `SecretTests.No_hash_secret_or_code_is_in_a_DTO_or_in_the_audit_record` (Spiegelung über `MatBiz.Contracts.Accounts`, Test-Senke).
- [ ] Ende zu Ende `tests/e2e/flows/10-account.mjs`: als `admin@example.com` anmelden, Namen im Profil ändern, abmelden, die
      geschützte Seite führt wieder zur Anmeldung; alle Seiten sind bei 390 px bedienbar, keine Meldung der CSP.
- [ ] Texte deutsch und englisch, Architekturtests grün (zwei benannte Ausnahmen für den Host), Build ohne Warnung.

## Hinweise

- Dieses Paket ruft `CompanyService`, `CompanyResolver` und `CompanyMemberService` aus K-02 und nutzt `BizFactory` aus F-06; beide
  stehen im Kopf.
- **Der zweite Schritt wird nur von den Anmeldeseiten erzwungen.** `StartSessionAsync` prüft ihn nicht. Jeder neue Weg zu einer
  Sitzung (MatIdentity in C-02, Geräte in K-16) entscheidet ausdrücklich, ob er ihn verlangt.
- Konten liegen im Host, nicht im Kern (ARCHITECTURE 3): In MatCloud (X-01) kommt die Person von dort, und `MatBiz.Web` kennt deshalb nur
  `IAccounts`. `PersonId` ist überall die `Id` des Kontos; Tabellen des Kerns und der Module tragen sie ohne Fremdschlüssel.
- `Matthix.Apps/docs/LOGIN.md`, Schritt 7, stellt MatBiz später auf MatAccounts um. Die Tabellen bleiben dabei (`IMatAccountStore`);
  deshalb keine Abkürzungen an der Naht und kein Zugriff auf `HostDbContext` aus Seiten.
- Das Testkonto aller Mat-Apps ist `admin@example.com`. Sein Kennwort steht nicht in diesem Paket: `AccountDemo` liest
  `MATBIZ_E2E_PASSWORD`, die Vorgabe ist das Testkennwort aus `docs/DEVELOPMENT.md` (Branch `gen2`, Absatz „Test-Zugang").
- Anmeldungen, Sperren und Kennwortwechsel gehören ins Audit-Log; `IAuditLog` kommt mit K-14. Ist es schon da, schreibt dieses Paket
  die Einträge `account.signed-in`, `account.locked`, `account.password-changed`; sonst steht das als Vorschlag in `packages/`.
