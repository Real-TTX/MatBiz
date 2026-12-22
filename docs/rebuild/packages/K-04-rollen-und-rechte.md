---
id: K-04
title: Rollen und Rechte
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-03, K-05]
status: fertig
---

# K-04 · Rollen und Rechte

## Ziel

Was eine Person in einer Firma darf, steht an einer Stelle: Module und Kern erklären ihre Rechte, Rollen je Firma bündeln sie, eine
Person hat in jeder Firma ihre Rollen. Seiten und API prüfen ein Recht einheitlich und antworten ohne es mit 403. Fremde Programme
bekommen Schlüssel mit genau den Rechten, die jemand ihnen gibt. Ist MatIdentity verbunden und legt es die Rechte einer Person fest,
gilt dessen Antwort; ohne MatIdentity gilt dieselbe Prüfung mit den eigenen Rollen.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.2 und 5.4. MatDesign, Stand `origin/dev`: `docs/ACCESS.md` (Abschnitte „The model in
  one paragraph" und 2) und `src/MatPlatform/MatAccess.cs` (`HasAsync(subject, permission, fallback)`, `IsDecidedAsync`, `Describe`).
- Branch `gen2`: `src/MatBiz.Web/Platform/PermissionService.cs` (`RoleHas`, `Matrix`, `SetAsync`), `src/MatBiz.Web/Platform/ApiKeys.cs`
  (`ApiKeyService`; der Handler schreibt `LastUsedDate` höchstens einmal je Minute), `src/MatBiz.Sdk/Security/Security.cs`
  (`RequirePermissionAttribute`), `src/MatBiz.Web/Data/Entities/Platform.cs` (`RolePermission`, `ApiKey`), die Seiten
  `src/MatBiz.Web/Pages/Admin/Permissions.cshtml(.cs)` und `Pages/Admin/ApiKeys/`; `tests/MatBiz.Tests/Integration/PlatformTests.cs`.
- Auf `next`: `IRightsResolver` (leere Umsetzung), `IAccounts`, `SessionCache.InvalidateUser` (K-03); `ModuleBuilder.Right`,
  `RightLevel`, `RightDefinition`, `IModules.RightsOf`, `ModuleGuard`, `ModulePageConvention` (K-05); `KernelRights`,
  `ICompanySetupStep`, `CompanyMemberService` (K-02); `BizActor` (F-02); `BizFactory`, `ClientAs`, `IDemoData` (F-06).

## Umfang

0. **Form eines Rechts:** Schlüssel klein, `modul.recht` (Präfix = Id des Moduls, beim Kern `kernel`), höchstens 64 Zeichen, nur
   `a-z`, `0-9`, `_` und Punkte, **kein Bindestrich**: Der Validator des Plattform-Vertrags erlaubt `^[a-z0-9][a-z0-9_-]{0,63}$`, und
   C-01 macht aus jedem Punkt einen Bindestrich. `RightKey.IsValid` prüft das beim Anmelden jedes Rechts.
1. **Rechte des Kerns:** `services.AddKernelRight(key, labelKey, level, hintKey)` meldet ein Recht des Kerns an (immer da, nicht
   schaltbar). Dieses Paket meldet jede Konstante an, die bis dahin in `KernelRights` steht (aus K-02, K-05 und, soweit schon in `next`,
   K-07, K-08, K-10, K-14), und ergänzt `kernel.roles.manage` und `kernel.apikeys.manage`. `IRightCatalog.For(companyId)` liefert die
   Rechte des Kerns und der eingeschalteten Module (`IModules.RightsOf`), gruppiert nach Modul, mit Bezeichnung in der Sprache des Akteurs.
2. **Rollen je Firma** (Daten unten). Drei Standardrollen entstehen mit jeder Firma (`RoleDefaults : ICompanySetupStep` und beim Start
   für Firmen, denen sie fehlen): `viewer` „Lesen", `staff` „Mitarbeit", `manager` „Leitung". Eine Standardrolle hat jedes Recht, dessen
   `RightLevel` höchstens ihrer Stufe entspricht; das Recht eines später eingeschalteten Moduls gilt damit von selbst. Abweichungen
   sind Zeilen in `RoleRight`; gleicht der Wunsch wieder dem Standard, verschwindet die Zeile (Port von `SetAsync`). Eigene Rollen
   haben genau die Rechte, die ihnen gegeben sind. Standardrollen und Rollen mit Mitgliedern lassen sich nicht löschen.
3. **`RightsResolver`** ersetzt die leere `IRightsResolver` aus K-03: Verwalter der Installation haben jedes Recht des Katalogs;
   sonst die Vereinigung der Rechte aller Rollen der Person in dieser Firma, geschnitten mit dem Katalog (das Recht eines
   ausgeschalteten Moduls gibt es nicht). Danach fragt er je Recht die Naht `IExternalAccess.HasAsync(personId, right, fallback)`.
   Ergebnis je Person und Firma im Speicher; geleert bei jeder Änderung an Rollen, Mitgliedern, Modulzustand und Konto.
4. **Naht zu MatIdentity:** `IExternalAccess` im Kern (Vorgabe: gibt `fallback` zurück). Der Host meldet `PlatformAccess` an: Hat das
   Konto ein Subjekt (`IAccounts.IdentitySubjectAsync`, bis C-02 immer `null`), antwortet `MatAccess.HasAsync(subject, key, fallback)`
   mit dem Plattform-Schlüssel des Rechts. Die Abbildung `PlatformKeys.ToPlatform`/`FromPlatform` (Punkt wird Bindestrich und zurück)
   legt dieses Paket im Kern an; C-01 benutzt dieselbe für das Manifest.
   `IsDecidedAsync(personId)` sagt der Oberfläche, dass MatIdentity die Rechte dieser Person festlegt.
5. **Prüfen an einer Stelle:** `BizActor.Has(right)` (Verwalter: immer) und `BizActor.Demand(right)` (wirft `BizException`, Code
   `forbidden`). In `MatBiz.Web`: `[RequireRight("…")]` für Seitenmodelle und `.RequireRight("…")` für Endpunkte (Port von
   `RequirePermission`), dazu `RightGuard` als Middleware nach `ModuleGuard`: ohne Anmeldung zur Anmeldeseite (API: 401), ohne Recht
   Seite 403 mit einem Satz und einem Weg zurück, API 403 als Problem Details mit `code: "forbidden"`. Schreibende Handler einer Seite
   teilen deren Endpunkt; ihr Schreibrecht verlangt der Dienst mit `Demand`. Kernseiten aus K-02 und Nachbarn bekommen das Attribut.
6. **Personen der Firma:** `PeopleService` verbindet Mitgliedschaft (K-02), Konto (`IAccounts`) und Rollen. Hinzugefügt wird ein
   bestehendes Konto über seine genaue E-Mail (`FindByEmailAsync`); alle Konten der Installation listet nur ein Verwalter. Wer die
   Firma verlässt, verliert dort seine Rollen. `IPeopleReader` in `MatBiz.Contracts/People/` ist der Lese-Vertrag für Module.
7. **Schlüssel fremder Programme** (`ApiKeyService`, Port): `mbk_` und 32 zufällige Zeichen, gespeichert wird nur der SHA-256-Hash
   und der Anfang zum Wiedererkennen, gezeigt wird der Schlüssel einmal. Ein Schlüssel gehört einer Firma, trägt eine Liste von
   Rechten (höchstens die des Anlegenden), optional ein Ablaufdatum, ist nie Verwalter und hat keine Rolle. `AuthenticateAsync(key)`
   liefert Firma, Namen und die Rechte, geschnitten mit dem Katalog; K-16 ruft es in seinem Schema für alles, was mit `mbk_` beginnt.
8. **Seiten** in `src/MatBiz.Web/Pages/Company/`: „Personen" (Liste mit Rollen; Bearbeiten-Seite mit Rollen und wirksamen Rechten;
   von MatIdentity festgelegte Rechte als fest mit dem Satz aus `MatAccess.Describe`), „Rollen" (Liste, eigene Seite je Rolle),
   „Rechte" als Matrix (Zeilen: Rechte je Modul, Spalten: Rollen; ein Formular mit Speichern darunter; Abweichungen markiert, „Auf
   Standard zurücksetzen" je Rolle; bei 390 px eine Rolle je Abschnitt), „Schlüssel" (Liste, „Widerrufen" mit Rückfrage, eigene Seite).
9. **API** `RightsApi.Map(RouteGroupBuilder)` in `src/MatBiz.Web/Api/Kernel/RightsApi.cs` (K-16 hängt sie ein); Texte `rights.*.json`.
10. **Demodaten und Fixture:** `RoleDemo : IDemoData` (`Order = 30`) legt ein zweites Konto `lena.brandt@klangwerk.example` (Rolle
    `User`) als Mitglied von Klangwerk mit der Rolle „Mitarbeit" an; `BizFactory.CreatePersonAsync(companyId, params string[] roles)`.

### Daten

Schema `kernel`, Entitäten `internal`, alle `CompanyEntity`.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `Role` | `Key` (60), `Name`, `Description`, `Level` (`Viewer`, `Staff`, `Manager` oder leer), `IsStandard`, `SortOrder` | `Key` eindeutig je Firma |
| `RoleRight` | `RoleId`, `Right` (64), `IsGranted` | eindeutig (`RoleId`, `Right`); bei Standardrollen nur Abweichungen |
| `RoleMember` | `RoleId`, `PersonId` | eindeutig (`RoleId`, `PersonId`); `PersonId` ohne Fremdschlüssel (Konten liegen im Host) |
| `ApiKey` | `Name`, `Prefix` (12), `KeyHash` (`[NoAudit]`), `Rights` (jsonb), `ExpiresDate`, `RevokedDate`, `LastUsedDate` | `KeyHash` eindeutig; nie gelöscht, nur widerrufen |

### Dienste (Business)

- `IRightCatalog`: `For(companyId)` → Liste von `RightGroupDto` (Modul, Rechte mit `Key`, `Label`, `Hint`, `Level`); `Exists(key)`.
- `RoleService`: `ListAsync()`, `GetAsync(appId)`, `SaveAsync(RoleInput, revision)`, `DeleteAsync(appId)`, `MatrixAsync()` →
  `RightMatrixDto`, `SetRightsAsync(appId, rights, revision)`, `ResetAsync(appId)`.
- `PeopleService`: `ListAsync(PeopleQuery)`, `GetAsync(personId)` → `CompanyPersonDto` (Name, E-Mail, Rollen, wirksame Rechte,
  `IsDecidedElsewhere`), `AddByEmailAsync(email, roleIds)`, `SetRolesAsync(personId, roleIds)`, `RemoveAsync(personId)`.
- `ApiKeyService`: `ListAsync()`, `CreateAsync(ApiKeyInput)` → `ApiKeyCreatedDto` (einmal mit Klartext), `RevokeAsync(appId)`,
  `AuthenticateAsync(key)` → `ApiKeyIdentity?`.
- `IRightsResolver.ResolveAsync(personId, companyId, isAdmin)`; `IExternalAccess`; `IPeopleReader`: `MembersAsync()`, `FindAsync(ids)`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Company/People`, `/Company/People/Edit`, `/Company/Roles`, `/Company/Roles/Edit`, `/Company/Rights`, `/Company/ApiKeys`, `/Company/ApiKeys/Create` |
| API | unter `/api/apps/v1`: `GET rights`, `GET/POST roles`, `GET/PUT/DELETE roles/{id}`, `PUT roles/{id}/rights`, `GET people`, `PUT people/{personId}/roles`. Schlüssel entstehen nie über die API. |
| Rechte | `kernel.roles.manage` (Rollen, Matrix, Personen der Firma), `kernel.apikeys.manage`; beide Stufe `Manager` |
| Ereignisse | `kernel.role.saved`, `kernel.role.deleted`, `kernel.person.roles-changed`, `kernel.apikey.created`, `kernel.apikey.revoked` |
| Erweiterungspunkte | `AddKernelRight`, `[RequireRight]`, `.RequireRight`, `IExternalAccess`, `IPeopleReader`, `IRightCatalog` |

## Nicht im Umfang

- Konten, Rolle `Admin`/`User` der Installation, Anmeldung, `/Settings/Users` und `/Settings/Security`: K-03. Mitgliedschaft als
  Daten: K-02.
- Rechte erklären (`ModuleBuilder.Right`) und 404 für ausgeschaltete Module: K-05. Menüeinträge nach Recht ausblenden: K-11.
- Authentifizierungsschema der API, Geräte-Schlüssel `mbz_…`, `GET me` mit den Rechten, Fehlerform: K-16.
- Rechte und Kontingente im Plattform-Manifest (`o.Permission`, `o.Quota`): C-01. Subjekt, Ansprüche und Back-Channel-Logout: C-02.

## Fertig, wenn

- [x] `RoleTests.A_new_company_has_the_three_standard_roles`, `…A_standard_role_has_every_right_up_to_its_level`,
      `…A_change_that_equals_the_default_leaves_no_row`, `…A_role_with_members_and_a_standard_role_cannot_be_deleted`.
- [x] `ResolverTests.A_person_has_the_union_of_their_roles_in_this_company_only`, `…An_administrator_has_every_right_in_every_company`,
      `…The_rights_of_a_module_that_is_off_are_gone_and_come_back`, `…A_change_of_a_role_reaches_the_next_request`.
- [x] `ExternalAccessTests.Without_MatIdentity_the_own_roles_decide`, `…When_MatIdentity_decides_its_answer_wins` (Test-Umsetzung
      von `IExternalAccess`), `…A_right_maps_to_its_platform_key_and_back` (`contacts.read` und `contacts-read`),
      `RightKeyTests.A_key_with_a_hyphen_capitals_or_more_than_64_characters_is_refused`.
- [x] `GuardTests.Without_the_right_a_page_and_an_endpoint_answer_403_and_a_module_that_is_off_404`, `…A_write_handler_demands_its_right`.
- [x] `ApiKeyTests.A_key_has_exactly_its_rights_and_a_revoked_key_nothing` (Port), `…A_key_never_gets_more_than_its_creator`,
      `…Only_the_hash_is_stored_and_the_key_is_shown_once`, `…An_expired_key_and_a_key_of_a_deactivated_company_are_refused`.
- [x] `PeopleTests.A_person_is_added_by_their_exact_address_and_nobody_lists_all_accounts`, `…Leaving_the_company_takes_the_roles`.
- [x] Architekturtests, neu: `Every_kernel_right_is_registered_and_has_texts`, `Every_page_and_endpoint_of_a_module_names_a_right`
      (Ausnahmen als benannte Liste, die leer beginnt).
- [x] Ende zu Ende `tests/e2e/flows/15-rights.mjs`: als Verwalter der Rolle „Mitarbeit" ein Recht des Beispielmoduls nehmen; Lena
      Brandt sieht die Seite nicht mehr (403) und nach dem Zurücksetzen wieder. Die Matrix ist bei 390 px bedienbar.
- [x] Texte deutsch und englisch, Build ohne Warnung.

## Hinweise

- **Zwei Ebenen, nicht mischen:** Die Rolle der Installation (`Admin`, `User`, K-03) entscheidet über Konten, Firmen, Sicherung und
  Verbindungen. Die Rollen dieses Pakets gelten je Firma für die Arbeit in den Modulen. Weil es immer einen aktiven Verwalter gibt
  (K-03) und Verwalter jedes Recht haben, kann sich keine Firma aussperren.
- **Grenze von MatIdentity:** MatAccess kennt keine Firma; es vergibt Rechte je App. Legt MatIdentity die Rechte einer Person fest,
  gelten sie deshalb in **jeder** Firma, in der sie Mitglied ist, und ihre eigenen Rollen ruhen dort. Rechte nur in einer Firma zu
  geben geht dann nicht; die Seite „Personen" sagt das bei solchen Personen. Rechte kommen dort nur dazu (ACCESS.md): Ändern und
  Löschen ist nie Stufe `Viewer`.
- Ohne Recht 403, ausgeschaltetes Modul 404 (`module_off`), ohne Anmeldung Anmeldeseite oder 401. Die Verwaltungsseiten der
  Installation unter `/Settings` antworten Nicht-Verwaltern mit 403 (K-03).
- Der Akteur eines Schlüssels hat keine Person (`PersonId` leer, Name „API-Schlüssel <Name>", `Channel = Key` aus F-02).
- Die Tests brauchen `BizFactory` aus F-06; F-06 ist als Teil von M0 fertig.

### Stand nach dem Bau (fertig)

- Die Matrix (`/Company/Rights`) zeigt bei 390 px jedes Recht als Karte mit einer beschrifteten Checkbox je Rolle (MatUi-Tabelle), nicht
  einen Abschnitt je Rolle: Es gibt kein „nur schmal zeigen" in MatUi, `app.css` darf nur die Akzentzeile tragen. Eine Rolle je Seite
  bietet `/Company/Roles/Edit`. Nachzug als Vorschlag `P-13`.
- Ein neues Mitglied bekommt die Rolle „Mitarbeit" (`RoleRules.MemberRole`). Wer geht, verliert seine Rollen über
  `ICompanyMemberStep.LeftAsync` (neu, mit leerer Vorgabe), auch beim Setzen der Mitglieder über K-02.
- `ApiKey` steht nicht im Änderungsprotokoll (Clients gleichen Schlüssel nie ab); die letzte Nutzung schreibt rohes SQL ohne Revision
  und ohne Audit (keine Änderung des Schlüssels). Die Firma eines Schlüssels findet eine rohe Abfrage über den eindeutigen Hash; alles
  Weitere läuft im Filter der Firma.
- C-02 muss beim Anmelden über MatIdentity `RightsCache.Forget(personId)` rufen (MatAccess ändert sich dann), K-16 ruft
  `ApiKeyService.AuthenticateAsync` und baut den Akteur mit `ApiKeyIdentity.ToActor`; jedes neue Recht des Kerns braucht
  `services.AddKernelRight(…)` mit Texten (`RightTests.Every_kernel_right_is_registered_and_has_texts`).
