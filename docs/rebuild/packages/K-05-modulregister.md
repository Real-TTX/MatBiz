---
id: K-05
title: Modulregister: Manifest, Schalten, Sperre
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-02, F-06]
status: fertig
---

# K-05 · Modulregister: Manifest, Schalten, Sperre

## Ziel

Ein Modul erklärt sich in einem Manifest, das Register findet es beim Start, prüft es und weiß für jede Firma, ob es an ist. Ein
ausgeschaltetes Modul ist überall weg: Seiten und API antworten 404, seine Rechte, Menüeinträge, Kacheln, Suchtreffer und Features
gibt es nicht mehr; die Daten bleiben. Schalten prüft die Abhängigkeiten in beide Richtungen, und `OnEnabledAsync` holt nach, was ein
Modul nach dem Einschalten braucht. Auf diesem Paket stehen alle Module, die Seite „Module" und die Branchen.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.4; `docs/rebuild/research/01-matbiz-generation-2.md`, Abschnitt 2.
- Branch `gen2`: `src/MatBiz.Sdk/Modules/Module.cs` (`IMatBizModule`, `MatBizModule`, `ModuleBuilder` mit `IdPattern` und
  `RequirePrefix`), `src/MatBiz.Web/Platform/ModuleRegistry.cs` (`ReservedIds`, `DiscoverBuiltIn`, `Instantiate`, `Describe`, `Admit`,
  `Order`, `IsEnabled`, `SetEnabledAsync`, `ModulePageConvention`), `src/MatBiz.Web/Platform/PlatformMiddleware.cs`
  (`UsePlatformGuard`), `src/MatBiz.Sdk/Security/Security.cs` (`ModuleEndpointMetadata`), `src/MatBiz.Web/Data/Entities/Platform.cs`
  (`ModuleState`). Tests: `tests/MatBiz.Tests/Platform/RegistryTests.cs`, `tests/MatBiz.Tests/Integration/PlatformTests.cs`
  (`A_module_switched_off_answers_404_and_comes_back`).
- Auf `next`: Beispielmodul `MatBiz.Sample`, `MatBizWeb.AddMatBizWeb` und `MapMatBizWeb` (F-02); `AddBizDbContext`, `BizMigrator`,
  `KernelDbContext` (K-01); `ICompanySetupStep`, `KernelRights` (K-02); `ModuleTests` (F-04); `BizFactory.ClientAs` (F-06).

## Umfang

1. **Namen** in `src/MatBiz.Contracts/Modules/`: `ModuleIds` mit einer Konstante je Id aus ARCHITECTURE 4.4 (zehn Kernmodule, sechzehn
   Erweiterungen), `ModuleTier` (`Core`, `Extension`), `ModuleArea` (`Sales`, `Goods`, `Finance`, `Operations`) und die DTOs unten.
   `Requires` und `Uses` nennen nur diese Konstanten; so braucht kein Modul einen Verweis auf ein anderes.
2. **SDK** in `src/MatBiz.Kernel/Modules/`: `IBizModule` und die Basisklasse `BizModule` mit `Id`, `NameKey`, `DescriptionKey`, `Icon`,
   `Tier`, `Area`, `Order`, `Requires`, `Uses`, `Describe(ModuleBuilder)`, `ConfigureServices(IServiceCollection, ModuleContext)` und
   `OnEnabledAsync(ModuleEnableContext, ct)`. Ein `MapApi` gibt es nicht mehr: Der Kern kennt kein ASP.NET (Schritt 7).
3. **`ModuleBuilder`** (Port, Texte als Schlüssel): fest eingebaut sind `Right(key, labelKey, level, hintKey)` mit `RightLevel`
   (`Viewer`, `Staff`, `Manager`: die kleinste Standardrolle, die das Recht hat), `Menu(params MenuEntry[])` (`TitleKey`, `Href`,
   `Icon`, `Right`, `Order`, `Children`), `Feature(name)` und `Feature<TCondition>(name)` (`IFeatureCondition.IsAvailableAsync`),
   `Database<TContext>()` (Schema = Id), `Provides<TContract, TImplementation>()` und `Job<TJob>(TimeSpan every)`.
   **Alle Definitionstypen des Manifests legt dieses Paket als Typen an**, samt der Methode am `ModuleBuilder`, damit kein späteres
   Paket das Manifest umbaut: `EventDefinition` und `Event(…)`, `IEventHandler` und `On<THandler>(type)` (Zustellung: K-07),
   `SettingDefinition` (mit `SettingType`, `SettingScope`, `SettingOption`) und `Setting(…)` (Speichern und Formular: K-09),
   `NumberRangeDefinition` und `NumberRange(…)` (Vergabe: K-08), `CreateEntry` und `Create(…)` für die Einträge unter „Neu"
   (Zeichnen: K-11), `RecordTypeDefinition` und `RecordType(…)` (Suche und Verweise: K-13), `FeatureDefinition`, dazu der Schritt
   einer Branche `IEditionStep` (`string Section`, `PreviewAsync(section, ct)` → Liste von `EditionChangeDto`, `ApplyAsync(section,
   ct)`) mit `services.AddEditionStep<T>()` (Ausführen: K-06). Jeder Typ liegt schon
   in dem Ordner, in dem das spätere Paket arbeitet (`MatBiz.Kernel/Events/`, `EventEnvelope` in `MatBiz.Contracts/Events/`, `MatBiz.Contracts/Settings/`,
   `MatBiz.Kernel/Numbers/`, `MatBiz.Kernel/Records/`, `IEditionStep` in `MatBiz.Kernel/Editions/`, `EditionChangeDto` in
   `MatBiz.Contracts/Editions/`, sonst `MatBiz.Contracts/Modules/`). Die späteren Pakete bringen nur das Verhalten. Was darüber hinaus kommt, läuft über `Add<T>(T contribution)` mit einer Erweiterungsmethode **in einer
   eigenen Datei** des jeweiligen Pakets (`Lookup` und `CustomFields` K-10, `Tile` K-18, `MailTemplate` K-20, `DocumentType` V-04),
   ohne `ModuleBuilder.cs` zu ändern.
   **Manifest des Kerns:** Der Kern ist kein schaltbares Modul, erklärt sich aber mit demselben Builder in einem eigenen Manifest mit
   der Id `kernel` (`KernelManifest`); seine Rechte heißen `kernel.*`. Eine Modulklasse ist öffentlich, damit sie als generisches
   Argument taugt (etwa `IModuleSettings<TModule>`).
4. **Prüfen** (Port von `Describe` und `Admit`), in `ModuleRules.Problems(modules)` als reine Funktion: Id nach `IdPattern` und nicht
   reserviert (`kernel`, `host`, `api`, `admin`, `account`, `company`, `settings`, `search`, `error`, `health`, `openapi`); Id und Schema
   einmalig; Rechte und Features tragen das Präfix `<id>.` und sind einmalig; ein Recht ist klein geschrieben, höchstens 64 Zeichen
   lang und hat keinen Bindestrich (`^[a-z0-9][a-z0-9_.]{0,63}$`, weil C-01 jeden Punkt zum Bindestrich des Plattform-Vertrags macht);
   Menüeinträge zeigen unter `/<id>`; jede Id in `Requires`
   und `Uses` steht in `ModuleIds`; was `Requires` nennt, ist installiert; kein Kreis; ein Modul nennt sich nicht selbst. Ein Fehler
   hält den Start an, mit Modul und Grund im Satz. Reihenfolge überall: zuerst, was andere brauchen (Port von `Order`).
5. **Finden:** `ModuleDiscovery.Find(directory)` lädt jedes `MatBiz.*.dll` neben der App außer Domain, Contracts, Kernel, Web und Host
   und nimmt die öffentlichen, nicht abstrakten `IBizModule` mit parameterlosem Konstruktor. Ein Modul mit `[DevelopmentModule]` (das
   Beispielmodul) zählt nur mit `Modules:Sample`. `AddMatBizKernel` meldet `IModules` an, ruft `ConfigureServices` jedes Moduls, meldet
   seinen Kontext an, und `BizMigrator` migriert in der Reihenfolge der Abhängigkeiten **alle** Schemas, auch die ausgeschalteter Module.
6. **Zustand je Firma:** Tabelle unten. `IsOn(id, companyId)`: Die Zeile entscheidet; ohne Zeile ist ein Modul mit `Tier.Core` an und
   eine Erweiterung aus; ein Modul ist nur an, wenn alles in `Requires` an ist. Der Zustand liegt je Firma im Speicher und wird nach
   jedem Schalten ersetzt. `ModuleDefaults : ICompanySetupStep` schreibt für eine neue Firma die Zeilen der Kernmodule und ruft ihr
   `OnEnabledAsync`; beim Start geschieht dasselbe für jedes Modul, das einer aktiven Firma noch fehlt (neu nach einem Update).
   K-22 ändert `ModuleDefaults` später so, dass eine neue Firma keine Module hat, bis die beim Anlegen gewählte Branche sie einschaltet
   („Eigene Auswahl" = alle Kernmodule); dieses Paket baut den Ausgangsstand.
7. **Sperre** in `src/MatBiz.Web/Hosting/`: `ModulePageConvention` hängt an jede Seite unter `Areas/<id>` die
   `ModuleEndpointMetadata(id)`; die API eines Moduls ist eine Klasse mit `IModuleApi` (`ModuleId`, `Map(RouteGroupBuilder)`) unter
   `Api/<id>`, `MapModuleApis(this RouteGroupBuilder api)` bildet je Modul die Gruppe `/<id>` mit denselben Metadaten. `ModuleGuard`
   (Middleware nach der Anmeldung) antwortet für ein Modul, das in der Firma des Akteurs aus ist, bei Seiten mit 404 und bei der API
   mit 404 und `code: "module_off"` als Problem Details. `SampleApi` wird ein `IModuleApi`.
8. **Was sonst verschwindet:** `IModules.Contributions<T>(companyId)`, `RightsOf(companyId)` und `FeaturesAsync(companyId)` liefern nur,
   was eingeschaltete Module erklärt haben; Menü (K-11), Rechte (K-04), Kacheln, Suche und `GET me` lesen ausschließlich dort. Ein
   Lese-Vertrag aus `Provides` löst sich je Anfrage zur Umsetzung des Moduls auf, wenn es an ist, sonst zur leeren Umsetzung, die mit
   `services.AddContractFallback<TContract, TEmpty>()` angemeldet ist; fehlt sie, hält das den Start an. `ModuleJobs` (Hintergrunddienst)
   ruft `IModuleJob.RunAsync(ct)` im Takt je aktiver Firma, in der das Modul an ist, als `BizActor.System(companyId)`; ein Fehler steht
   im Protokoll und hält die anderen Läufe nicht auf.
9. **Schalten** (`ModuleSwitchService`): Einschalten nennt, was fehlt, und nimmt es auf Wunsch mit; Ausschalten wird abgelehnt, solange
   ein eingeschaltetes Modul es braucht, und nennt dieses. Einschalten schreibt die Zeile und ruft `OnEnabledAsync` als die handelnde
   Person in ihrer Firma; scheitert es, steht das Modul wieder auf aus, und der Fehler kommt zurück. Beides verlangt
   `kernel.modules.manage`, veröffentlicht ein Ereignis und löscht nie Daten.
10. **Ereignisse:** Dieses Paket liefert die Beiträge (`EventDefinition`, `On<THandler>`); K-07 baut darauf `ModuleEventTopology`
    (`IsEnabled` aus dem Register, `Events` und `Subscriptions` aus den Beiträgen) und die Zustellung.
11. **API** `ModulesApi.Map(RouteGroupBuilder)` in `src/MatBiz.Web/Api/Kernel/ModulesApi.cs`. Texte in `modules.de.json` und
    `modules.en.json` (Fehler des Schaltens; die Seite ergänzt K-06). Das Beispielmodul bekommt `SampleModule` mit einem Recht, einem
    Menüeintrag und einem Feature. Der Architekturtest `Every_area_and_api_folder_belongs_to_a_module` vergleicht ab jetzt mit `IBizModule.Id`.

### Daten

Schema `kernel`, Entität `internal`.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `ModuleState` (`CompanyEntity`) | `ModuleId` (höchstens 40), `IsEnabled`, `EnabledDate`, `DisabledDate` | eindeutig (`CompanyId`, `ModuleId`); eine Zeile wird nie gelöscht |

### Dienste (Business)

- `IModules` (Kern, ein Objekt für die App): `All`, `Find(id)`, `IsOn(id, companyId)`, `On(companyId)`, `Contributions<T>(companyId)`,
  `AllContributions<T>()` (für Kataloge und Migrationen), `RightsOf(companyId)`, `FeaturesAsync(companyId, ct)`.
- `ModuleSwitchService`: `ListAsync()` → Liste von `ModuleDto`; `PlanAsync(id, enable)` → `ModuleSwitchPlanDto` (`AlsoEnable`,
  `BlockedBy`, `CanSwitch`); `EnableAsync(id, withRequirements)`; `DisableAsync(id)`. Fehler als `BizException` mit den Codes
  `module_unknown`, `module_requires`, `module_required_by`, `module_enable_failed`.
- `ModuleEnableContext`: `CompanyId`, `Services` (der Scope des Aufrufs), `IsFirstTime`. `OnEnabledAsync` muss sich wiederholen lassen.
- DTOs in `MatBiz.Contracts/Modules/`: `ModuleDto` (`Id`, `Name`, `Description`, `Icon`, `Tier`, `Area`, `Order`, `Requires`, `Uses`,
  `IsOn`, `RequiredBy`, `Missing`), `ModuleSwitchPlanDto`, `RightDefinition`, `MenuEntry`, `CreateEntry`, `FeatureDefinition`,
  `ModuleEventPayload` (`ModuleId`); die übrigen Definitionstypen aus Schritt 3 in ihren Ordnern.
- `IEditionStep` und `services.AddEditionStep<T>()` (Kern, `MatBiz.Kernel/Editions/`) samt `EditionChangeDto`: nur Typ und Anmeldung;
  ausgeführt werden die Schritte von K-06, angemeldet von K-08, K-18, V-07, S-01 und F-06.

### Schnittstellen

| | |
|---|---|
| Seiten | keine (die Seite „Module" baut K-06) |
| API | unter `/api/apps/v1`: `GET modules`, `POST modules/{id}/enable` (Körper `{ withRequirements }`), `POST modules/{id}/disable` |
| Rechte | `kernel.modules.manage` (Konstante in `KernelRights`); die Liste liest jedes Mitglied der Firma |
| Ereignisse | `kernel.module.enabled`, `kernel.module.disabled` (veröffentlicht über die Outbox des Kerns) |
| Einstellungen | `Modules:Sample` (nur Entwicklung und Tests) |
| Erweiterungspunkte | `IBizModule`, `ModuleBuilder.Add<T>`, `IModuleApi`, `IFeatureCondition`, `IModuleJob`, `AddContractFallback`, `OnEnabledAsync`, `IEditionStep`, `AddEditionStep<T>` |

## Nicht im Umfang

- Die Seite „Module", Branchen und `ModuleCatalogService`: K-06 (ruft `ModuleSwitchService`).
- Rollen, die Zuteilung von Rechten und die Prüfung eines Rechts an Seite und API (403): K-04 (liest `RightsOf`).
- Menü zeichnen: K-11. Einstellungen: K-09. Eigene Felder und Wertelisten: K-10. Nummernkreise: K-08. Zustellung von Ereignissen: K-07.
  Suche und Datensatzarten: K-13. Kacheln: K-18. Belegarten: V-04. Sie bringen das Verhalten zu den Definitionstypen aus Schritt 3;
  nur Wertelisten, eigene Felder, Kacheln, Mailvorlagen und Belegarten bringen auch ihre Methode (über `Add<T>`) selbst mit.
- `GET me` mit Modulen und Features, die Gruppe `/api/apps/v1` mit Schlüsselprüfung und die endgültige Fehlerform: K-16.
- Plattform-Manifest nur aus eingeschalteten Modulen: C-01. Die fachlichen Module selbst: ab V-01.
- Module von Dritten, Marktplatz, Lizenzen, Nachladen zur Laufzeit: bewusst nicht (ARCHITECTURE 4.1).

## Fertig, wenn

- [x] `ManifestTests` (Port aus `RegistryTests`): `A_module_with_a_wrong_or_reserved_id_stops_the_start`,
      `A_right_or_feature_must_carry_the_prefix_of_its_module`, `A_menu_entry_must_point_into_the_area_of_its_module`,
      `Modules_come_after_the_modules_they_require_and_a_missing_or_circular_requirement_is_refused`,
      `A_duplicate_id_schema_or_right_is_refused`.
- [x] `StateTests.A_core_module_is_on_and_an_extension_is_off_until_somebody_switches`,
      `…A_module_whose_requirement_is_off_is_off_too` (Port), `…The_state_of_one_company_does_not_touch_another`.
- [x] `SwitchTests.Switching_off_is_refused_while_a_module_that_is_on_requires_it`, `…Switching_on_names_what_is_missing_and_takes_it_along`,
      `…OnEnabledAsync_runs_at_every_switch_on_and_a_failure_leaves_the_module_off`, `…Switching_needs_the_right_and_publishes_its_event`,
      `…Switching_off_keeps_the_data_and_switching_on_brings_it_back`.
- [x] `GuardTests.A_module_switched_off_answers_404_and_comes_back` (Port): Seite 404, API 404 mit `module_off`, nach dem Einschalten 200.
- [x] `VisibilityTests.Menu_rights_and_features_of_a_module_that_is_off_are_gone`,
      `…A_read_contract_falls_back_to_the_empty_implementation`, `…A_job_runs_only_where_its_module_is_on`.
- [x] `DefaultsTests.A_new_company_gets_its_core_modules_and_their_OnEnabledAsync`, `…A_module_that_arrives_with_an_update_is_prepared_at_start`
      (K-22 benennt den ersten später um).
- [x] `MigrationTests.Every_schema_is_migrated_in_the_order_of_requirements_also_for_a_module_that_is_off`.
- [x] Architekturtests: `Every_module_id_is_in_ModuleIds_and_its_text_keys_exist` ist neu und grün; kein Modul verweist auf ein anderes.
- [x] Die Testmodule (`alpha` Kern, `beta` Erweiterung mit `Requires = [alpha]`, `gamma` mit `Uses = [alpha]`) liegen im Testprojekt
      und kommen über `BizFactory` ins Register, nicht ins Produkt.
- [x] Texte deutsch und englisch, Build ohne Warnung. Einen Ablauf im Browser hat dieses Paket nicht, weil es keine Seite baut; der
      Ablauf „Modul aus- und einschalten" gehört zu K-06.

## Hinweise

- **Entscheidung des Inhabers** (README, Entscheidung 4): Module und Branche hängen an der Firma, nicht an der Installation. Der Plan
  rechnet mit „ja"; bei nur einer Firma je Installation bliebe alles gleich, nur mit einer einzigen Spalte von Zuständen.
- Der Kern ist nicht schaltbar, hat aber sein Manifest mit der Id `kernel`. Seine Rechte heißen `kernel.<bereich>.<verb>` und stehen
  in `KernelRights`; ihre Anmeldung als Rechte mit Bezeichnung bringt K-04 (`AddKernelRight`). Bis dahin prüft dieses Paket mit
  `Actor.Has`.
- `Uses` wird beim Schalten nicht geprüft. Ein Modul fragt zur Laufzeit `IModules.IsOn` oder bekommt die leere Umsetzung des
  Lese-Vertrags und blendet die Funktion aus.
- Ausschalten hält keine Ereignisse an, die schon in der Outbox liegen; K-07 überspringt die Handler eines ausgeschalteten Moduls.
  Was in der Pause geschah, holt `OnEnabledAsync` über Lese-Verträge nach (ARCHITECTURE 4.2).
- Der Zustand liegt im Speicher eines Prozesses. MatBiz läuft als ein Container; mehrere Instanzen sind nicht vorgesehen.
- `F-02` meldet das Beispielmodul noch von Hand an. Dieses Paket ersetzt das durch das Finden; `Modules:Sample` bleibt der Schalter.
- Die Tests brauchen `BizFactory` und `ClientAs` aus F-06; F-06 steht im Kopf.
- `ModuleDefaults` schaltet hier für eine neue Firma die Kernmodule ein; K-22 ändert das (eine neue Firma bekommt ihre Module aus der
  beim Anlegen gewählten Branche) und benennt den Test `DefaultsTests.A_new_company_gets_its_core_modules_and_their_OnEnabledAsync` um.

## Stand nach K-05

- Ohne Firma (Besucher vor der Anmeldung) lässt `ModuleGuard` die Seiten eines installierten Moduls durch; gesperrt wird, was nicht
  installiert oder in der Firma des Akteurs aus ist. `IModules.IsOn(id, null)` ist `false`. K-04 verlangt die Anmeldung davor.
- `Requires`/`Uses` dürfen außer `ModuleIds` auch installierte Module nennen (die Testmodule `alpha`, `beta`, `gamma`, `delta`).
  Modul-Ids haben keinen Bindestrich (`^[a-z][a-z0-9]{0,39}$`), weil die Id das Präfix der Rechte ist.
- Teile des Kern-Manifests aus anderen Paketen: `services.DescribeKernel(b => …)` statt `KernelManifest.cs` zu ändern (K-07, K-17).
  Das Manifest des Kerns erklärt bisher nur `kernel.module.enabled`/`disabled`; die Rechte des Kerns meldet K-04 an.
- `ModulesApi` und die Gruppe `/api/apps/v1` hängt K-16 ein; bis dahin bildet `MapMatBizWeb` die Gruppe nur für `MapModuleApis`.
- `ModuleStartup.PrepareAsync` läuft im Host nach den Migrationen (lädt den Zustand aller Firmen); `ModuleJobs.RunDueAsync` ist für Tests offen.
