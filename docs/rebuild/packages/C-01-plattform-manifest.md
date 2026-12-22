---
id: C-01
title: Plattform-Manifest vollständig
phase: C
lane: server
repo: MatBiz
size: M
depends: [F-05, K-04, K-05, K-09, K-19]
status: fertig
---

# C-01 · Plattform-Manifest vollständig

## Ziel

MatBiz beschreibt sich der Mat-Plattform vollständig und wahrheitsgemäß: `GET /api` nennt Seiten, Kacheln, wenige Einstellungen, Aktionen,
Rollen, Rechte, Kontingente, was MatBiz verbraucht, und seine Beiträge zum Startbildschirm; Zustand, Einstellungen, Aktionen und Gesundheit
antworten mit echten Werten. Die Beschreibung entsteht aus den Modulen, die eingeschaltet sind, nicht aus einer festen Liste. Damit
erfüllt MatBiz die sieben Punkte „What an app has to do" und kann in Mattiverse und mit MatIdentity betrieben werden, läuft aber ohne
beides genauso.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 4.2 (ein ausgeschaltetes Modul fehlt auch im Plattform-Manifest), 5.4 (Rechte, `MatAccess`),
  5.5 (Plattform-Vertrag neben der Client-API), 8 und 9.
- MatDesign, Stand `origin/dev`: `docs/PLATFORM.md` (Abschnitte „`GET /api`", „Contributions", „The Connections area", „Without Mattiverse",
  „People, permissions and quotas", „What an app has to do"), `docs/ACCESS.md`, `src/MatPlatform/README.md`,
  `src/MatPlatform/MatPlatformBuilder.cs` (`App`, `Page`, `Tile`, `Field`, `LinkAction`, `PostAction`, `Role`, `Permission`, `Quota`, `Consumes`,
  `Launcher`, `Widget`, `QuickAction`), `MatPlatformValidator.cs`, `MatCapabilities.cs`.
- MatDo, Stand `origin/dev`: `src/MatDo/Platform/MatDoPlatform.cs` (eine Klasse für Beschreibung, Zustand, Einstellungen, Aktionen und
  Gesundheit; ohne `DbContext`, sie ruft Dienste) und die Tests `tests/MatDo.Tests/Platform/PlatformDefinitionTests.cs` und
  `PlatformApiTests.cs`. Sie sind die Vorlage für Aufbau und Tests.
- Branch `gen2`: `src/MatBiz.Web/Platform/MatBizPlatform.cs` (MatPlatform 1.1.0; als Liste, welche Kacheln und Einstellungen MatBiz schon
  hatte: Firmen, aktive Benutzer, Module, letzte Sicherung, wartende Ereignisse, gescheiterte Webhooks).
- F-05: die Kopie von MatPlatform 2.7.0 im Host (`src/MatBiz/MatPlatform/`), die minimale Beschreibung, `MapMatPlatform` und die Seite mit
  `<mat-connections />`.

## Umfang

1. **`AppPlatform`** im Host (`src/MatBiz/Platform/AppPlatform.cs` aus F-05) setzt `IMatPlatformState`,
   `IMatPlatformConfiguration`, `IMatPlatformActions`, `IMatPlatformHealth`, `IMatPlatformQuotas` und `IMatPlatformWidgets` um und ruft dafür
   nur Dienste des Kerns. `Describe` wird je Anfrage gerufen und fragt den Dienst `IPlatformCatalog` (unten).
2. **App und Verbrauch:** `o.App("matbiz", "MatBiz", …, Akzent "#17b0a7", Start "/")`; `o.Consumes` für `identity.oidc`, `mail.smtp` und
   `ai.openai`, alle `optional: true`, jeweils mit einem Satz, wofür (de, en). Nichts wird angeboten (`Provides`). `cloud.account` stand hier auch
   und ist mit C-04 herausgenommen: niemand in MatBiz liest diese Bindung.
3. **Rollen, Rechte, Kontingente:** `o.Role("admin", …)`, `o.Role("user", …)` (mächtigste zuerst; die Rollen `Admin` und `User` der
   Installation aus K-03). Je Recht eines Moduls, das in mindestens einer Firma an ist, und je Recht des Kerns (`kernel.*`) ein
   `o.Permission(key, label, hint, roles)`; der Schlüssel ist der Name des Rechts mit `-` statt `.` über `PlatformKeys.ToPlatform` aus
   K-04 (siehe Hinweise), die Rollen sind die Standardrollen des Rechts aus dem Manifest des Moduls. Ein
   Kontingent `companies` (`count`, wie viele Firmen eine Person anlegen darf); `IMatPlatformQuotas` antwortet `/api/quotas/{subject}`.
4. **Seiten, Kacheln, Einstellungen, Aktionen:** Seite `overview` mit den Kacheln des Kerns (unten) und den Aktionen, Seite `settings` mit
   wenigen Feldern: `publicUrl` (Einstellung des Kerns aus K-09; fest, wenn `MAT_PUBLIC_URL` gesetzt ist), `sessionDays` und
   `requireTotp` (`Off`, `Admins`, `All`; Richtlinie `SessionDays`, `RequireTotp` aus K-03). Aktionen: `openApp` (`/`), `openConnections`
   (`/Settings/Connections`), `openModules` (`/Settings/Modules`), `runMaintenance` (Aufräumen: abgelaufene Sitzungen,
   Gerätecodes, Idempotenz-Schlüssel) und `backupNow` (Sicherung aus K-19; nur, wenn ein Plan existiert).
5. **Beiträge:** ein `o.Launcher("matbiz", "MatBiz", Logo, "/")`; je eingeschaltetem Modul mit einem Eintrag im Menü „Neu" eine
   `o.QuickAction` (höchstens sechs, in der Reihenfolge des Menüs; Quelle sind die `CreateEntry`-Beiträge der Manifeste aus K-05, wie
   `MenuService.CreateEntriesAsync` in K-11 sie liest); ein Widget `overview`
   (`tiles`, vier Werte, `audience: admin`) und ein Widget `todos` (`list`, `audience: admin`, offene fällige Punkte aller Firmen über
   `GET /api/widgets/todos`; nur, wenn K-17 vorhanden ist).
6. **Gesundheit:** `down`, wenn die Datenbank nicht antwortet oder eine Migration fehlt; `degraded` mit einem Satz je Grund, wenn die
   letzte geplante Sicherung scheiterte, Ereignisse seit über einer Stunde warten oder Mails endgültig gescheitert sind; sonst `ok`.
   `GET /api/health` bleibt ohne Schlüssel erreichbar und ist der `HEALTHCHECK` des Containers.
7. **Doku:** Tabelle der Variablen im `README.md` (`MAT_API_KEY`, `MATIDENTITY_*`, `MATSMTP_*`, `MAT_PUBLIC_URL`, `MAT_INTERNAL_URL`,
   `MAT_FRAME_ANCESTORS`, die Variablen der Bindungen) und dieselben als Kommentare in der Compose-Datei für die Auslieferung.
8. Texte der Beschreibung in `platform.de.json` und `platform.en.json` (prüfen: `o.T(de, en)` nimmt zwei Texte; sie kommen aus dem Katalog).

### Daten

Keine eigenen Tabellen. Bindungen und Verbindungsdaten hält MatPlatform unter `{data}/matplatform` (`options.DataDirectory`).

### Dienste (Business)

- `IPlatformCatalog` (in `MatBiz.Kernel`, ohne Typen aus MatPlatform): `PermissionsAsync(ct)` → Rechte aller Module, die in mindestens einer
  Firma an sind (`Name`, `LabelKey`, `HintKey`, `DefaultRoles`); `QuickActionsAsync(ct)`; `StateAsync(ct)` → `PlatformValue(Key, LabelKey,
  Kind, Icon, Value, WarnAbove?)`. Zwischenspeicher 30 Sekunden, geleert beim Schalten eines Moduls.
- `IPlatformStateSource` (Naht, in `MatBiz.Kernel`): `string Module` (leer für den Kern), `Task<IReadOnlyList<PlatformValue>> ReadAsync(ct)`.
  Kernwerte dieses Pakets: `companies`, `activeUsers`, `modulesOn`, `devices` (K-16), `pendingEvents`, `failedWebhooks` (K-07), `lastBackup`
  (K-19), `failedMails` (K-20), `openTodos` (K-17); ein Wert erscheint nur, wenn sein Dienst vorhanden ist. Module können später eigene
  Werte beitragen; Werte eines Moduls, das nirgends an ist, fehlen.
- `IMaintenance.RunAsync(ct)` → Zahl der entfernten Zeilen je Art; für Sitzungen ruft es `SignInService.CleanUpAsync` aus K-03.

### Schnittstellen

| | |
|---|---|
| Plattform | `GET /api` (ohne Schlüssel, mit ETag), `GET /api/health`, `GET /api/state` und `/api/state/{key}`, `GET` und `PUT /api/configure`, `POST /api/actions/{id}`, `GET /api/connections`, `GET /api/bindings` und `PUT`/`DELETE /api/bindings/{capability}/{consumer}`, `GET /api/widgets/{id}`, `GET /api/quotas/{subject}` |
| Zugriff | `X-Api-Key` = `MAT_API_KEY` oder ein Token von MatIdentity; ohne gesetzten Schlüssel sind die geschützten Wege aus (`401`) |
| Seiten | die Seite „Verbindungen" mit `<mat-connections />` bleibt, wie F-05 sie angelegt hat; Zugriff nur für Administratoren (`options.ConnectionsAccess`) |
| Rechte | keine neuen; alle Rechte der Module werden der Plattform erklärt |
| Ereignisse | keine |
| Erweiterungspunkte | `IPlatformStateSource` (Kern und Module) |

## Nicht im Umfang

- Anmeldung über MatIdentity, Back-Channel-Logout, Verknüpfung der Konten (C-02); `MatAccess.HasAsync` in der Rechteprüfung (K-04).
- Mit MatCloud verbinden und die Gestaltung der Seite „Verbindungen" nach dem Mockup (C-04); Mail und Sicherung über MatCloud (C-05).
- Der Assistent und sein Kontingent für Tokens (C-06); Bindungen an MatPaper und MatDo (C-07, C-08).
- Katalogeinträge in Mattiverse, Matthix.Apps und der Registry von MatDesign (C-09).
- Die Kacheln der Startseite „Heute" (K-18): Sie zeigen Zahlen einer Firma für eine Person; die Kacheln hier zählen über die Installation.
- Personen vorab über `people.scim` lesen und MatBiz in einem Rahmen zeigen (`shell.embed`): kein Paket im Plan.

## Fertig, wenn

- [x] `PlatformDefinitionTests` (Port aus MatDo): `The_description_is_valid` für `de` und `en` mit `MatPlatformValidator` (jeder Schlüssel
      einer Seite existiert, jedes Symbol ist im Sprite von MatUi, Beiträge gültig), `The_texts_follow_the_language`,
      `MAT_PUBLIC_URL_fixes_the_public_address`, `MatBiz_consumes_four_capabilities_all_optional_and_provides_none`.
- [x] Neu: `A_module_that_is_off_everywhere_contributes_no_permission_quick_action_or_value`, `Switching_a_module_on_shows_its_permissions_at_the_next_call`,
      `Every_permission_key_fits_the_contract_and_maps_back_to_one_right`.
- [x] `PlatformApiTests` (Port aus MatDo): `Health_answers_without_a_key`, `The_served_definition_is_valid_has_an_etag_and_no_secret`,
      `State_configure_and_actions_need_the_key`, `State_answers_every_tile_with_the_real_numbers_and_one_value_by_key`,
      `Configure_answers_every_field_and_saves_a_change_where_the_admin_page_reads_it`, `A_wrong_value_or_an_unknown_key_is_400_and_saves_nothing`,
      `The_clean_up_runs_and_an_unknown_or_link_action_is_404`, `The_Connections_area_is_for_administrators_and_says_what_MatBiz_uses`.
- [x] `Quotas_answer_the_companies_of_a_person_and_404_for_an_unknown_subject`; `The_todo_widget_lists_at_most_eight_rows`.
- [x] Ohne jede Plattform-Variable startet die App, meldet an, und `GET /api` ist gültig (der Test aus F-04 bleibt grün); mit einer von
      Hand eingetragenen Bindung `mail.smtp` zeigt `GET /api/connections` sie als verbunden, das Kennwort nur als `{ "isSet": true }`.
- [x] `HealthTests`: `ok`, `degraded` mit Grund (gescheiterte Sicherung, wartende Ereignisse) und `down` (Datenbank weg) mit Status 503.
- [x] README und Compose-Datei nennen die Variablen; die Client-API unter `/api/apps/v1` ist unverändert (der Vertragstest aus K-16 bleibt grün).
- [x] Texte deutsch und englisch, Architekturtests grün (`AppPlatform` benutzt keinen `DbContext`), Build ohne Warnung.

## Hinweise

- **Schlüssel der Rechte:** `MatPlatformValidator` lässt für Rechte und Kontingente nur `^[a-z0-9][a-z0-9_-]{0,63}$` zu, also keinen Punkt.
  Ein Recht `contacts.read` heißt in der Plattform `contacts-read`. Die Abbildung steht an einer Stelle (`PlatformKeys.ToPlatform`,
  `FromPlatform`, aus K-04) und ist eindeutig, weil jedes Recht klein geschrieben, höchstens 64 Zeichen lang und ohne Bindestrich ist
  (geprüft von K-04 und K-05); der dritte neue Test hält das fest. Schlüssel von Kacheln und Feldern sind camelCase ohne Punkt (`^[a-z][A-Za-z0-9]*$`).
- **Rechte je Firma, Zuteilung je App:** MatIdentity kennt MatBiz als eine App und keine Firmen. Was MatIdentity einer Person gibt, gilt
  deshalb in jeder Firma, der sie in MatBiz angehört; die Zugehörigkeit zu einer Firma bleibt Sache von MatBiz (K-02). Rechte kommen nur
  dazu, nie weg: Die Standardrollen eines Rechts im Manifest müssen sparsam sein.
- Die Beschreibung gilt für die Installation, nicht für eine Firma: „eingeschaltet" heißt hier „in mindestens einer Firma an".
- Die Kopie von MatPlatform wird nicht von Hand geändert. Fehlt etwas, kommt es als Änderung in MatDesign (dort gelten RuleBook, Changelog
  und Versionsnummer) und wird mit `node tools/matplatform-copy.js` neu kopiert.
- Ein Widget mit `audience: person` zeigt Mattiverse noch nicht; deshalb sind beide Widgets für Administratoren und zählen über alle Firmen.
- Kein Wert der Plattform darf Namen von Kunden, Beträge einzelner Belege oder Adressen tragen: Der Schlüssel der Plattform ist ein
  Schlüssel für den Betrieb, nicht für die Daten der Firmen. Die Liste `todos` nennt deshalb nur die Art und die Zahl je Art.

## Umsetzung

- **Beschreibung je Anfrage:** MatPlatform 2.7.0 ruft `Describe` synchron und ohne Dienste. `Program.cs` reicht deshalb nach dem Bauen
  `PlatformDescription` (Host, Singleton) hinein; sie liest `PlatformFacts` (Rechte, Einträge „Neu", Kacheln, Listen, ob ein Sicherungsplan
  existiert, `MAT_PUBLIC_URL`) über Zwischenspeicher. Vor dem Bauen (Prüfung beim Start) und in Tests ohne App beschreibt sich nur der Host
  (`PlatformFacts.None`). `AppPlatform` ist `internal` (es nimmt die internen Dienste des Hosts: `SecurityPolicyService`, `AccountService`).
- **Kern:** `IPlatformCatalog` (`MatBiz.Kernel.Platform`) hält die Ids der aktiven Firmen und die Kacheln 30 Sekunden; jede Änderung des
  Modulzustands (`ModuleRegistry.Version`, Schalten, neue Firma, Wiederherstellen) liest neu. Die Rechte, Einträge und Modulwerte selbst
  kommen aus dem Register im Speicher. Ohne Datenbank: nur die Rechte des Kerns, keine Kacheln. `companies` und `modulesOn` zählt der
  Katalog selbst (eine Quelle darf den Katalog nicht fragen, er liest die Quellen, während er seinen Schnappschuss macht).
- **Nähte über die Spezifikation hinaus:** neben `IPlatformStateSource` (mit optionalem `Level`/`TextKey`) gibt es `IPlatformHealthSource`
  (Gründe für `degraded`), `IPlatformListSource` (Listen-Widgets, `todos` erscheint, sobald K-17 eine Quelle mit der Id `todos` anmeldet)
  und `IMaintenanceStep` (Schritte von `IMaintenance`). Registriert mit `AddPlatformStateSource<T>()`, `AddPlatformHealthSource<T>()`,
  `AddPlatformListSource<T>()`, `AddMaintenanceStep<T>()`.
- **Mail (K-20):** `failedMails` zählt alle aufgegebenen Mails; `degraded` nur, solange eine Mail am letzten Tag aufgegeben wurde (sonst hielte
  ein alter Fehler, den niemand erneut sendet, die Installation für immer `degraded`).
- **Geräte (K-16):** Kachel `devices`; „Aufräumen" entfernt abgelaufene Gerätecodes und Idempotenz-Schlüssel älter als 24 Stunden
  (`IdempotencyStore.PurgeAsync`) neben den Sitzungen.
- **Noch nicht da, weil die Pakete fehlen:** `openTodos` und das Widget `todos` (K-17), die Seite `/Settings/Modules` (K-06; die Aktion
  `openModules` zeigt schon dorthin). Jedes dieser Pakete meldet seine Quelle bzw. seinen Schritt mit den Methoden oben an.
- **Rollen der Rechte:** `admin` hat jedes Recht, `user` die bis zur Stufe der Rolle eines neuen Mitglieds (`RoleRules.MemberRole`,
  „Mitarbeit"); Rechte der Stufe „Leitung" nur `admin`.
- **Kontingent `companies`:** gezählt werden die Firmen, die die Person angelegt hat (`CompanyService.CountCreatedByAsync`); MatBiz setzt
  keine eigene Grenze und erzwingt die von MatIdentity noch nicht (nur Firmenanlage durch Administratoren).
- **Gesundheit:** `down` ohne Datenbank oder mit fehlender Migration (`BizMigrator.PendingAsync`), `degraded` bei gescheiterter letzter
  geplanter Sicherung oder Ereignissen, die über eine Stunde warten; die Prüfungen sind Abfragen ohne Zwischenspeicher.
- **Bindung von Hand:** Was MatBiz nutzt, ist in MatPlatform 2.7.0 `ByHand: false`; der Test trägt `mail.smtp` und `ai.openai` daher über die
  Variablen `MATSMTP_*` und `MATAI_*` ein (wie in der Compose-Datei). Beide erscheinen in `GET /api/connections` als verbunden, Geheimnisse nur als
  `{ "isSet": true }`. `cloud.account` steht seit C-04 nicht mehr im Manifest.
- Texte: `platform.de.json`/`platform.en.json` im Host; die alten Schlüssel `host.Platform.*` sind entfernt.
