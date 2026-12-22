---
id: C-02
title: Anmeldung über MatIdentity
phase: C
lane: server
repo: MatBiz
size: M
depends: [K-03]
status: in-arbeit
---

# C-02 · Anmeldung über MatIdentity

## Ziel

Ist MatIdentity eingetragen, melden sich Menschen dort an und landen mit einer gewöhnlichen Sitzung in MatBiz: Ein Konto wird über `sub`
wiedergefunden, sonst über die bestätigte E-Mail verknüpft, sonst neu angelegt; Rolle, Rechte und Kontingente aus MatIdentity gelten bei
jeder Anmeldung; meldet MatIdentity eine Person ab, enden ihre Sitzungen. Das lokale Formular bleibt unter `?local=1` der Weg hinein,
wenn MatIdentity nicht erreichbar ist. Ohne MatIdentity ändert sich an MatBiz nichts.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 5.4 (Konten hinter `IAccounts`, optional MatIdentity mit Back-Channel-Logout, `MatAccess`),
  8 (MatBiz läuft ohne MatIdentity) und 9.
- MatDesign, Stand `origin/dev`: `docs/PLATFORM.md` („Sign-in with MatIdentity", „People, permissions and quotas"), `docs/ACCESS.md` und
  `src/MatPlatform/MatIdentitySignIn.cs`: `AddMatIdentitySignIn<TUsers>`, `MatIdentityPerson` (`Subject`, `Email`, `EmailVerified`, `Name`,
  `PreferredUserName`, `Role`, `IdToken`, `Permissions`, `Quotas`), `MatIdentitySignInResult` (`Success`, `Refused`, `LinkRequired`),
  `IMatIdentityUsers`, `IMatIdentityAccountLinks` (seit 2.6.0), `IMatIdentitySessions`, dazu `MatIdentityPendingLink.cs`,
  `MatIdentityBackchannelHandler.cs` und `MatAccess.cs`.
- `Matthix.Apps/docs/LOGIN.md`, Abschnitt „Jede App", Punkte 1 und 2 (Konto = E-Mail; Verknüpfung über `sub`, sonst bestätigte E-Mail).
- Branch `gen2`: `src/MatBiz.Web/Platform/MatBizIdentityUsers.cs`, `src/MatBiz.Web/Services/Auth/UserService.cs` (`SignInExternalAsync`),
  `src/MatBiz.Web/Pages/Account/Login.cshtml(.cs)` (`?local=1`, `?signedOut=1`, `?ssoError=1`, `?link=1`) und die 22 Tests in
  `tests/MatBiz.Tests/Integration/IdentitySignInTests.cs` mit ihrem Helfer `SignInThroughIdentityAsync`.
- MatDo, Stand `origin/dev`: `src/MatDo/Platform/MatDoIdentityUsers.cs` (Stand 2.6.0 mit `EndSessionsAsync`, `sid` an der Sitzung) und die
  Tests `tests/MatDo.Tests/Platform/BackchannelLogoutTests.cs` und `PendingLinkTests.cs`.

## Umfang

1. **Einhängen** im Host: `AddMatIdentitySignIn<MatBizIdentityUsers>(…)` in `src/MatBiz/Program.cs` neben der lokalen Anmeldung aus K-03
   (Cookie-Schema `SessionCookie.Scheme`, `"matbiz"`). Eingeschaltet ist MatIdentity durch `MATIDENTITY_AUTHORITY`, `MATIDENTITY_CLIENT_ID` (Standard
   `matbiz`), `MATIDENTITY_CLIENT_SECRET`, optional `MATIDENTITY_INTERNAL_URL`, oder durch eine von Hand eingetragene Bindung
   `identity.oidc` auf der Seite „Verbindungen" (prüfen: liest MatPlatform 2.7.0 die Bindung selbst).
2. **`MatBizIdentityUsers`** in `src/MatBiz/Platform/` (neben `AppPlatform` aus F-05) setzt `IMatIdentityUsers`, `IMatIdentityAccountLinks` und
   `IMatIdentitySessions` um und ruft nur `IExternalSignIn` (unten). Ablauf von `SignInAsync`: Konto mit diesem `sub` → anmelden; sonst
   Konto mit dieser E-Mail → `LinkRequired`; sonst neues Konto. Die Sitzung beginnt ohne den lokalen zweiten Schritt (MatIdentity hat die
   Person geprüft) und merkt sich ID-Token und `sid`.
3. **Verknüpfen:** Bei bestätigter E-Mail (`EmailVerified`) ruft MatPlatform `IMatIdentityAccountLinks`, und das Konto wird ohne Kennwort
   verknüpft. Ist die E-Mail nicht bestätigt, landet die Person auf dem lokalen Formular (`?local=1&link=1`) und verknüpft mit ihrem
   Kennwort und, falls eingerichtet, dem TOTP-Code (`MatIdentityPendingLink`; „Abbrechen" verwirft den Vorgang). Nie verknüpft wird ein
   gesperrtes oder gelöschtes Konto oder eines, das schon ein anderes `sub` trägt.
4. **Rolle und Rechte:** Kommt der Anspruch `role`, setzt er bei jeder Anmeldung die Rolle der Installation (`Admin` oder `User` aus
   K-03); ohne ihn bleibt die lokale Rolle. Der letzte Administrator wird nie herabgestuft. `Permissions` und `Quotas` der Person übernimmt
   `MatAccess`; K-04 fragt es über `IExternalAccess` (`PlatformAccess`), die Schlüssel der Plattform werden mit `PlatformKeys` aus K-04
   zu Rechten. MatAccess kennt keine Firma: Was MatIdentity festlegt, gilt in jeder Firma, der die Person angehört (K-04).
5. **Anmeldeseite** (Port aus Generation 2 auf die Seite aus K-03): Mit MatIdentity geht sie sofort dorthin (Code-Flow mit PKCE);
   `?local=1` zeigt das lokale Formular mit einem Link „Mit MatIdentity anmelden"; `?signedOut=1` und `?ssoError=1` verhindern die
   automatische Anmeldung; `returnUrl` bleibt über den Umweg erhalten (auch für die Seite der Geräte-Anmeldung aus K-16). Eine
   abgelehnte Person landet auf einer Seite „Kein Zugang" mit einem Satz und dem Link zum lokalen Formular.
6. **Abmelden:** Die lokale Sitzung endet; trägt sie ein ID-Token, geht es weiter zur Abmeldung bei MatIdentity
   (`MatIdentitySignIn.SignOutAtIdentity`). **Back-Channel:** `POST /signout-backchannel` mit gültigem Logout-Token beendet die Sitzung mit
   dieser `sid`, bei einem Token nur mit `sub` alle Sitzungen des verknüpften Kontos.
7. **Anzeige:** Das eigene Konto (`/Account/Profile`) und die Benutzerseite der Verwaltung (`/Settings/Users/Edit`, beide K-03) zeigen „Mit MatIdentity verknüpft seit …"
   und Rolle, Rechte und Kontingente, die MatIdentity gesetzt hat, als fest (`MatAccess.IsFixed`). „Verknüpfung lösen" gibt es nur für
   Administratoren und nur, wenn das Konto ein lokales Kennwort hat.
8. Texte in `identity.de.json` und `identity.en.json`; das Feld der Anmeldung heißt „E-Mail".

### Daten

Migration im Kontext der Konten (`HostDbContext`, Schema `host`, aus K-03): am Konto `IdentitySubject` (höchstens 200, eindeutig, wenn gesetzt) und
`IdentityLinkedAt`; an der Sitzung `IdentitySessionId` (höchstens 200, Index) und `IdToken` (verschlüsselt mit Data Protection, nie im Audit).

### Dienste (Business)

- `IExternalSignIn` (Host, neben `IAccounts`): `ResolveAsync(ExternalPerson person, ct)` → `ExternalSignInResult` (`SignedIn(account)`,
  `LinkRequired(accountId)`, `Created(account)`, `Refused(reason)`); `LinkAsync(Guid accountId, ExternalPerson person, ct)`;
  `UnlinkAsync(Guid accountId, ct)`; `EndSessionsAsync(string? subject, string? sessionId, ct)` → Zahl der beendeten Sitzungen.
  `ExternalPerson(Subject, Email, EmailVerified, Name, PreferredUserName, Role)` in `MatBiz.Contracts`, ohne Typen aus MatPlatform.
- Regeln in `ResolveAsync`: Ohne E-Mail wird kein Konto angelegt (`Refused`), weil ein Konto eine E-Mail ist. Ein neues Konto bekommt die
  Rolle des Anspruchs, sonst „Benutzer", und kein Kennwort. Für die Firma gilt die Regel aus K-02 (`CompanyMemberService.JoinNewPersonAsync`):
  Gibt es genau eine Firma, wird die Person dort Mitglied mit der Standardrolle; gibt es mehrere, wird sie keiner zugeordnet und sieht
  die Hinweisseite aus K-02, dass ein Administrator sie einer Firma zuordnen muss.
- Jede Anmeldung, Verknüpfung und gelöste Verknüpfung schreibt einen Eintrag ins Audit (`signin.matidentity`, `account.linked`, `account.unlinked`).

### Schnittstellen

| | |
|---|---|
| Seiten | die Anmeldeseite aus K-03 mit `?local=1`, `?link=1`, `?signedOut=1`, `?ssoError=1`; „Kein Zugang"; die Zeile „Mit MatIdentity verknüpft" auf den Kontoseiten |
| Plattform | die Wege von MatPlatform für die Anmeldung und `POST /signout-backchannel` (ohne MatIdentity: 404) |
| API | keine in `/api/apps/v1`: Geräte melden sich über den Browser an (K-16) und kommen so auch über MatIdentity |
| Rechte | keine eigenen; „Verknüpfung lösen" verlangt die Rolle `Admin` der Installation, die Konten verwaltet (K-03) |
| Ereignisse | keine |
| Einstellungen | `MATIDENTITY_AUTHORITY`, `MATIDENTITY_CLIENT_ID`, `MATIDENTITY_CLIENT_SECRET`, `MATIDENTITY_INTERNAL_URL` oder die Bindung `identity.oidc` |

## Nicht im Umfang

- Rechte und Kontingente der Plattform erklären (`o.Permission`, `o.Quota`) und `/api/quotas/{subject}` (C-01); die Rechteprüfung selbst
  mit `MatAccess.HasAsync` (K-04).
- Lokale Konten, Sitzungen, TOTP, Sperre und Ersteinrichtung (K-03); die Geräte-Anmeldung (K-16).
- Personen vorab aus MatIdentity lesen (`people.scim`), damit man jemanden zuordnen kann, der sich noch nie angemeldet hat: kein Paket
  im Plan.
- Die Anmeldung des Clients mit der App-ID `biz` über MatCloud (D-02, C-03) und der Umstieg auf MatAccounts aus MatPlatform 3.0.
- Der Katalogeintrag für Mattiverse mit `consumes: identity.oidc` (C-09).

## Fertig, wenn

- [ ] `IdentitySignInTests` (Port der 22 Tests aus Generation 2), darunter `The_sign_in_page_goes_straight_to_matidentity_with_code_and_pkce`,
      `The_local_form_stays_reachable_and_works`, `After_the_sign_out_there_is_no_automatic_sign_in`,
      `A_new_person_becomes_a_user_with_the_role_of_the_claim`, `The_role_claim_wins_at_every_sign_in_and_without_it_the_local_role_stays`,
      `The_last_administrator_is_not_demoted_by_a_claim`, `A_switched_off_or_deleted_user_stays_out_and_no_subject_is_refused`,
      `With_a_second_factor_the_account_is_linked_only_after_the_code`, `An_expired_or_forged_pending_link_is_ignored`.
- [ ] Neu für die bestätigte E-Mail: `A_confirmed_address_links_the_account_without_its_password`,
      `An_unconfirmed_address_asks_for_the_password_once`, `A_person_without_an_address_gets_no_account`.
- [ ] `BackchannelLogoutTests` (Port aus MatDo): `A_valid_token_ends_the_session_it_names_and_its_next_request_is_signed_out`,
      `A_token_with_the_subject_alone_ends_every_session_of_the_linked_account`, `An_unknown_subject_or_session_ends_nothing_and_is_no_error`,
      `A_token_of_another_key_or_one_used_twice_is_400_and_ends_nothing`, `Without_matidentity_there_is_no_endpoint`.
- [ ] `With_one_company_a_new_person_becomes_its_member_and_with_several_none`; `A_role_set_by_matidentity_is_shown_as_fixed`.
- [ ] Ist K-16 zusammengeführt: `The_link_page_works_after_a_sign_in_through_matidentity` (Port aus MatDo, `AppSignInTests`).
- [ ] Ohne jede `MATIDENTITY_*`-Variable sind alle Tests der lokalen Anmeldung aus K-03 unverändert grün; das ID-Token steht nirgends im
      Klartext (Datenbank, Audit, Protokoll).
- [ ] Ende zu Ende gegen ein gestelltes MatIdentity im Testprozess (wie der Helfer der Vorlage): anmelden, abmelden, lokal anmelden mit
      `?local=1`. Die Anmeldeseite und „Kein Zugang" sind bei 390 px bedienbar.
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- **Verknüpfen ohne Kennwort:** `LOGIN.md` nennt die bestätigte E-Mail als zweiten Weg und zugleich die einmalige lokale Anmeldung;
  MatPlatform kann seit 2.6.0 ein Konto mit bestätigter E-Mail direkt verknüpfen. Der Plan rechnet mit beidem wie in Schritt 3: bestätigt
  ohne Kennwort, unbestätigt mit Kennwort. Wer das enger will, lässt `IMatIdentityAccountLinks` weg; mehr ist nicht zu ändern.
- Ein Konto, das über MatIdentity entstand, hat kein Kennwort und kann sich lokal nicht anmelden, bis ein Administrator eines setzt.
  Mindestens ein Administrator muss deshalb ein lokales Kennwort behalten; die Seite der Verwaltung warnt, wenn das nicht mehr so ist.
- Eine geänderte Zuteilung in MatIdentity (Rolle, Recht, Kontingent, Zugang) kommt als Back-Channel-Logout nur mit `sub`: Die Sitzungen
  enden, die nächste Anfrage meldet ohne Kennwort neu an und bringt die neuen Werte. Deshalb nie Rechte in der Sitzung zwischenspeichern,
  ohne sie beim Beenden zu verwerfen.
- Geräte (K-16) bleiben nach einem Back-Channel-Logout verbunden: Eine Abmeldung ist kein Entzug. Ihr Schlüssel endet, wenn das Konto
  gesperrt oder gelöscht wird oder jemand „Trennen" wählt. Dass ein in MatIdentity entzogener Zugang ein Gerät nicht erreicht, ist eine
  bekannte Lücke; sie gehört in einen Vorschlag, nicht in dieses Paket.
- Rechte kommen aus MatIdentity je App, nicht je Firma (MatAccess kennt keine Firma): Sie gelten in jeder Firma, der die Person in
  MatBiz angehört, und ihre eigenen Rollen ruhen dort; Rechte nur für eine Firma lassen sich so nicht geben (K-04, C-01).
- Die Kopie von MatPlatform wird nicht geändert; fehlt dort etwas, ist das eine Änderung in MatDesign.

## Umsetzung

- **Bindung `identity.oidc`:** MatPlatform 2.7.0 liest sie nicht selbst. Eingeschaltet wird MatIdentity nur über `MATIDENTITY_*` (ein
  Vermittler wie Mattiverse setzt sie); von Hand eintragen lässt sich die Fähigkeit nicht (`ByHand: false` in `MatCapabilities`).
- **Unbestätigte E-Mail:** MatPlatform 2.7.0 verknüpft dann gar nichts, auch nicht nach dem Kennwort (`CompleteSignInAsync` schickt nach
  `?local=1&ssoError=1&unverified=1` und verwirft den Vorgang). Die Seite sagt das, das lokale Formular bleibt. Der Weg über das Kennwort
  (`MatIdentityPendingLink`, auch mit TOTP) bleibt für eine Installation ohne `IMatIdentityAccountLinks` (Tests mit `PasswordLinkFactory`).
  Der Test heißt deshalb `An_unconfirmed_address_links_nothing_and_leaves_the_password_sign_in` statt `…_asks_for_the_password_once`;
  wer es wie im Plan will, braucht eine Änderung in MatDesign.
- `IExternalSignIn` liegt im Host (`MatBiz.Host.Accounts`), `ExternalPerson` und `ExternalSignInResult` in `MatBiz.Contracts` (0.13.0).
  Sitzungen über MatIdentity starten ohne den lokalen zweiten Schritt und werden auch von der Regel „zweiter Schritt Pflicht" nicht auf
  `/Account/Security` geschickt. Jede Anmeldung, Verknüpfung und jedes Ende über MatIdentity vergisst die Rechte der Person (`RightsCache`).
- Offen: `The_link_page_works_after_a_sign_in_through_matidentity` (K-16 ist noch nicht zusammengeführt); die Warnung der Verwaltung, wenn
  kein Administrator mehr ein lokales Kennwort hat (nur Hinweis, nicht gebaut).
