---
id: K-09
title: Einstellungen in der Datenbank
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-05]
status: fertig
---

# K-09 · Einstellungen in der Datenbank

## Ziel

Module und Kern erklären ihre Einstellungen als Daten (Art, Vorgabe, Grenzen, abhängige Felder, Geltung für die ganze Installation oder
je Firma). Der Kern zeichnet daraus das Formular, prüft auf dem Server, speichert in der Datenbank und verschlüsselt Geheimnisse. Die
JSON-Dateien unter `/data/config` aus Generation 2 entfallen. Dazu kommt die Seite „Einstellungen", von der aus alle Verwaltungsseiten
des Kerns erreichbar sind.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 (Einstellungen im Manifest), 5.1 (Einstellungen in der Datenbank, Geheimnisse mit
  Data Protection) und 10 (nicht übernommen: die Konfiguration als JSON-Datei).
- Branch `gen2`: `src/MatBiz.Sdk/Contracts/Contracts.cs` (`SettingDefinition`, `SettingType`, `SettingScope`, `SettingOption`, `ISettings`),
  `src/MatBiz.Web/Platform/SettingsService.cs` (`Resolve`, `FormValues`, `SaveAsync`, `Validate`, `Normalize`; `Load`/`Write` entfallen),
  `src/MatBiz.Web/Pages/Admin/Modules/Settings.cshtml.cs` und `.cshtml` (Formular mit zwei Ebenen, Präfixe `s_` und `c_`),
  `src/MatBiz.Web/Configuration/ConfigStore.cs` (`SecretProtector`), `Configuration/AppConfig.cs` (was bisher in `app.json` stand).
- Branch `gen2`, Tests: `tests/MatBiz.Tests/Platform/SettingsAndPluginTests.cs`, Klasse `SettingsTests` (vier Tests).
- Paket K-05 (Manifest mit `Setting(…)`), K-01 (`KernelDbContext`, `BizEntity`, `INotAudited`, `INotInChangeLog`), F-05 (`_BizLayout`);
  Mockup `docs/rebuild/mockups/02-module.html` (Fuß des Menüs: Module, Verbindungen, Einstellungen).

## Umfang

1. **Erklärung:** `SettingDefinition` in `src/MatBiz.Contracts/Settings/` (als Typ samt `Setting(…)` am `ModuleBuilder` von K-05
   angelegt; dieses Paket bringt das Verhalten): `Key`, `LabelKey`, `HintKey`, `Type` (`Text`, `Textarea`, `Number`, `Bool`, `Select`, `Url`, `Email`, `Secret`),
   `Default`, `Required`, `Options`, `ShowIf`/`ShowValue`, `Min`, `Max`, `Pattern`, `Group`, `Scope` (`Global` oder `Company`, Vorgabe
   `Company`), `ModuleId`. Beschriftungen sind Schlüssel des Textkatalogs, keine deutschen Sätze im Code.
2. **Prüfung** als reine Klasse `SettingRules` in `src/MatBiz.Kernel/Settings/` (Port von `Validate`, `Normalize`, `CheckNumber`,
   `CheckLength`): Pflichtfeld nur, wenn das Feld sichtbar ist; auf der Ebene einer Firma heißt ein leerer Wert „der Wert der
   Installation"; ein leeres Geheimnis behält, was es hatte. Fehler sind Textschlüssel mit Werten (`settings.error.min`, `{0}`), deutsch und englisch.
3. **Ablage und Auflösung:** `SettingsService` liest in der Reihenfolge Wert der Firma, Wert der Installation, Vorgabe der Erklärung.
   Geheimnisse schützt `ISecretProtector` in `src/MatBiz.Kernel/Security/` (Port von `SecretProtector`, Data Protection mit dem Zweck
   `MatBiz.Secrets.v1`, Schlüsselring in `{data}/keys`, eingerichtet vom Host aus F-02; von K-07 und K-09 legt ihn an, wer zuerst
   zusammengeführt wird, der andere nimmt ihn). Sie kommen nie in ein Formular
   oder eine API-Antwort zurück, nur „gesetzt" oder „nicht gesetzt". Ein Wert, der sich nicht mehr entschlüsseln lässt, gilt als
   leer. Gelesene Werte hält ein Zwischenspeicher je Firma und Modul, der beim Speichern geleert wird.
4. **Zugriff für Module:** `IModuleSettings<TModule>` mit `TModule : IBizModule` liefert nur die Einstellungen dieses Moduls
   (`Get`, `GetBool`, `GetInt`, `GetDecimal`). Weil kein Modul ein anderes referenziert (Architekturtest aus F-04), kann es dessen
   Einstellungen nicht anfragen. Der Kern erklärt seine eigenen unter der Id `kernel` und liest sie über `IKernelSettings`.
5. **Einstellungen des Kerns** (Erklärung in `src/MatBiz.Kernel/Settings/KernelSettings.cs`, erweiterbar über
   `services.AddKernelSetting(…)`): `publicUrl` (`Global`, `Url`; die Variable
   `MAT_PUBLIC_URL` gewinnt, wenn sie gesetzt ist), `files.maxSizeMb` (`Global`, 1 bis 95, Vorgabe 20) und `files.extensions`
   (`Global`); die beiden ersetzen die Konfiguration `Files:MaxSizeMb` und `Files:Extensions`, und die Dateiablage aus K-15 liest sie
   über `IKernelSettings`.
6. **Formular aus der Erklärung:** Partial `_SettingsForm.cshtml` in `src/MatBiz.Web` mit den Helfern aus `MatUi.Razor` (`<mat-field>`,
   `<mat-buttons>`): Gruppen als Karten, abhängige Felder über `data-show-if`, `Select` als `mat-select`, `Bool` als `mat-switch`,
   Geheimnis als leeres Feld mit dem Hinweis „gesetzt" und einem Schalter „entfernen". Zwei Ebenen als Reiter „Diese Firma" und „Alle
   Firmen"; auf der Ebene der Firma steht die Vorgabe der Installation als Platzhalter im Feld.
7. **Seite „Einstellungen"** (`/Settings`): eine Liste der Verwaltungsseiten in Gruppen (Firma, Module, Daten, Technik). Einträge sind
   Daten: `SettingsEntry(Key, TitleKey, DescriptionKey, Icon, Href, Permission, Group, Order)`, angemeldet über
   `services.AddSettingsEntry(…)`. Dieses Paket trägt ein: „Allgemein" (`/Settings/General`), je eingeschaltetem Modul mit Einstellungen
   einen Eintrag (`/Settings/Module?id=<modul>`) und je eine Zeile für die Kernseiten, die es in `next` schon gibt (`/Company` und
   `/Settings/Companies` aus K-02, `/Settings/Users` und `/Settings/Security` aus K-03, `/Settings/Numbers` aus K-08,
   `/Settings/Events` und `/Settings/Webhooks` aus K-07, `/Settings/Audit` aus K-14, `/Settings/Fields` und `/Settings/Lookups` aus
   K-10, `/Settings/Connections` aus F-05). Spätere Pakete (K-19, K-20) tragen ihre Zeile selbst ein. Ein Eintrag ohne das Recht des
   Handelnden oder ohne vorhandene Seite erscheint nicht. Alle Verwaltungsseiten des Kerns liegen unter `/Settings/…` in
   `src/MatBiz.Web/Pages/Settings/`; `/Admin` gibt es nicht.
8. API wie unten; Texte `settings.de.json` und `settings.en.json`.

### Daten

Schema `kernel`, Entität `internal` als `IEntityTypeConfiguration` in `src/MatBiz.Kernel/Settings/`, eine Migration von `KernelDbContext`.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `Setting` | `CompanyId` (leer = ganze Installation), `ModuleId` (höchstens 40), `Key` (höchstens 80), `Value` (text), `IsSecret` | eindeutig (`CompanyId`, `ModuleId`, `Key`), auch bei leerer Firma (`NULLS NOT DISTINCT`); `Revision` und Audit-Spalten wie in ARCHITECTURE 5.1 |

`Setting` erbt von `BizEntity` (nicht `CompanyEntity`, weil die Firma leer sein darf) und trägt `INotAudited` und `INotInChangeLog`:
Der Wert eines Geheimnisses darf nicht ins Audit-Log, und Clients gleichen Einstellungen nicht ab. Stattdessen schreibt der Dienst je
Speichern einen Eintrag `settings.changed` mit Modul, Ebene und den Namen der geänderten Schlüssel, ohne Werte (`IAuditLog`, prüfen:
aus K-14 vorhanden). Der Firmenfilter von `BizDbContext` greift hier nicht von selbst; der Dienst filtert ausdrücklich (Test).

### Dienste (Business)

- `SettingsService`: `DefinitionsAsync(moduleId)`, `FormAsync(moduleId, SettingScope level)` → `SettingsFormDto` (Erklärungen, Werte der
  Ebene, Vorgaben der Installation, Geheimnisse als `IsSet`), `SaveAsync(moduleId, level, SettingsInput)` → Fehler je Schlüssel oder
  Erfolg, `ResolveAsync(moduleId, key)`.
- `IModuleSettings<TModule>`, `IKernelSettings`: `Get(key)`, `GetBool(key)`, `GetInt(key, fallback)`, `GetDecimal(key, fallback)`.
- `SettingRules.Validate(definitions, posted, companyLevel)` → Fehler je Schlüssel.
- `SettingsDirectory.EntriesAsync()` → die sichtbaren `SettingsEntryDto` in ihren Gruppen.
- DTOs in `src/MatBiz.Contracts/Settings/`: `SettingsFormDto`, `SettingValueDto(Key, Value, IsSet, IsOwn)`, `SettingsInput(Values, Clear, Revision)`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Settings`, `/Settings/General`, `/Settings/Module` (`id`, `level`) |
| API | `GET /api/apps/v1/settings` (Module mit Einstellungen), `GET /api/apps/v1/settings/{module}?level=company\|global`, `PUT /api/apps/v1/settings/{module}?level=…` (als `SettingsApi.Map(RouteGroupBuilder)` in `src/MatBiz.Web/Api/Kernel/SettingsApi.cs`) |
| Rechte | `kernel.settings.manage` für die Ebene der Firma; die Ebene der Installation nur für Verwalter der Installation (`IBizHost.Actor.IsAdmin`) |
| Ereignisse | keine |
| Erweiterungspunkte | `Setting(…)` im Manifest, `AddKernelSetting`, `AddSettingsEntry`, `IModuleSettings<TModule>` |

## Nicht im Umfang

- Stammdaten der Firma (Anschrift, Bank, Steuernummer, Logo): K-02. Sitzungsdauer und TOTP-Pflicht: K-03.
- Die Seite „Module" und das Anwenden einer Branche, die Einstellungen vorschlägt: K-06.
- Der Eintrag „Einstellungen" im Menü und die Shell: K-11. Mail-Einstellungen: K-20. Sicherungsziele: K-19.
- `/api/configure` des Plattform-Vertrags: C-01. Die Seite „Verbindungen" und Bindungen zu Nachbar-Apps: C-04, F-05.
- Verbindung zur Datenbank und Port: bleiben Umgebungsvariablen des Containers (F-02).

## Fertig, wenn

- [x] Die vier Tests aus `SettingsTests` sind übernommen: `Valid_values_pass`, `Each_rule_of_a_definition_is_checked_on_the_server`,
      `A_dependent_field_is_required_only_when_it_is_shown`, `On_the_level_of_a_company_an_empty_value_means_the_global_one`
      (in Generation 2 `…_of_a_tenant_…`).
- [x] `SettingsStoreTests.The_value_of_the_company_wins_over_the_global_one_and_the_default` (gegen PostgreSQL, zwei Firmen).
- [x] `A_secret_is_stored_encrypted_and_never_given_back` (Zeile in der Datenbank enthält den Klartext nicht; Formular und API liefern nur `isSet`).
- [x] `A_change_is_audited_with_the_names_of_the_keys_and_without_values`.
- [x] `A_module_gets_only_its_own_settings` (`IModuleSettings<TModule>` kennt nur die Schlüssel von `TModule`).
- [x] `Nothing_is_written_below_data_config` (nach Speichern gibt es keinen Ordner `config` im Datenverzeichnis).
- [x] `PUT /api/apps/v1/settings/{module}` mit altem `revision` antwortet `409`; ohne Recht `403`; für ein ausgeschaltetes Modul `404 module_off`.
- [x] Ende zu Ende (Rahmen aus F-06): Einstellung des Beispielmoduls auf der Ebene der Firma ändern, abhängiges Feld erscheint, Geheimnis
      setzen und entfernen; `/Settings` zeigt nur Einträge, für die das Recht da ist; bei 390 px bedienbar.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- In Generation 2 las die Rechnung `settings.Get("products", "currency")`. Das gibt es nicht mehr: Was ein Modul von einem anderen
  braucht, kommt über einen Lese-Vertrag (ARCHITECTURE 4.3) oder steht in den Stammdaten der Firma (K-02).
- Eine Einstellung ist für wenige Schalter und Vorgaben gedacht. Listen, die Menschen pflegen (Zahlungsbedingungen, Mahnstufen,
  Steuersätze), sind Datensätze des Moduls mit eigener Seite, keine Einstellungen.
- Der Zwischenspeicher gilt je Prozess. MatBiz läuft in einem Container; mehrere Instanzen sind kein Ziel dieses Pakets.
- **Eine Wurzel für Adressen:** Alles liegt unter `/Settings/…`. Seiten für die Firma des Handelnden verlangen ihr Recht (ohne: 403);
  Seiten für die ganze Installation (Firmen, Konten, Sicherheit, Verbindungen, Sicherung) nur `Actor.IsAdmin` und antworten allen
  anderen mit 403. Die Seite `/Settings` führt beide auf, die zweite Gruppe unter „Technik"; wer weder Verwalter ist noch ein Recht zu
  einem Eintrag hat, bekommt auf `/Settings` 403.
- Die Seiten brauchen das Layout aus F-05 (M0) und eine Anmeldung (K-03, nicht in `depends`). Ist K-03 noch nicht in `next`, liefert
  das Paket Dienste, API-Abbildung und Tests und vermerkt die fehlenden Seiten hier.
- `MatBiz.Kernel` hat keinen Verweis auf ASP.NET Core; `IDataProtectionProvider` kommt aus dem Paket
  `Microsoft.AspNetCore.DataProtection.Abstractions`, den Schlüsselring richtet der Host ein (F-02).
- Die Gruppen der Seite `/Settings` sind fest (Firma, Module, Daten, Technik); die Reihenfolge darin bestimmt `Order`. Die Seite ist
  eine Liste mit Verweisen, kein Formular.
- Die Vorgabe `Scope = Company` ist Absicht: Fast alles hängt an der Firma (ARCHITECTURE 5.1). `Global` ist die Ausnahme für das, was
  die Installation betrifft (öffentliche Adresse, Grenzen).

## Umsetzung (Stand Abschluss)

- **Contracts** (0.9.0): `Settings/SettingsDtos.cs` mit `SettingValueDto`, `SettingsFormDto(ModuleId, Level, Definitions, Values,
  Installation, Revision)`, `SettingsInput(Values, Clear, Revision)`, `SettingErrorDto(TextKey, Args)`, `SettingsSaveResult(Errors, Form)`,
  `SettingsModuleDto`, `SettingsGroup` (Company, Modules, Data, Technical), `SettingsEntryDto`, `SettingsGroupDto`;
  `KernelRights.SettingsManage = "kernel.settings.manage"`.
- **Kern** (`src/MatBiz.Kernel/Settings/`): Entität `Setting` (Migration `Settings`, Index `NULLS NOT DISTINCT`), `SettingRules`,
  `SettingsService` (zusätzlich `ModulesAsync` für `GET settings`, `MayChange(level)`, `ParseLevel`), `SettingsStore` mit `SettingsCache`
  (je Ebene und Modul, beim Speichern geleert), `ISettingValues` als gemeinsame Basis von `IModuleSettings<TModule>` und `IKernelSettings`
  (zusätzlich `Keys`; ein fremder Schlüssel wirft `ArgumentException`), `KernelSettings` mit `AddKernelSetting`, `SettingsDirectory` mit
  `SettingsEntry` und `services.AddSettingsEntry(…)`. `ISecretProtector`/`SecretProtector` liegen in `src/MatBiz.Kernel/Security/`
  (Zweck `MatBiz.Secrets.v1`; K-07 nimmt ihn). `FileOptions` kommt je Anfrage aus `IKernelSettings` (`FileOptions.From`).
- **Revision einer Ebene** ist die Summe der Revisionen ihrer Zeilen: Zeilen werden nie gelöscht (zurückgenommen heißt `Value = null`),
  also wächst sie mit jeder Änderung.
- **Fehlertexte** heißen `settings.Error.Min` usw. (Großschreibung wie im übrigen Katalog, statt `settings.error.min`).
- **Pflichtfeld:** Ein Feld mit Vorgabe ist nie Pflicht (leer heißt „die Vorgabe"); sonst nur auf der Ebene der Installation und nur, wenn
  es sichtbar ist.
- **Rechte:** Ebene der Firma: Firma, `kernel.settings.manage` und das Modul an. Ebene der Installation: Verwalter; arbeitet er in einer
  Firma, muss das Modul dort an sein (sonst `404 module_off`). Seiten antworten ohne Recht 403, ein unbekanntes Modul oder eines ohne
  Einstellungen 404; `/Settings/Module?id=kernel` ist 404 (das ist `/Settings/General`).
- **`MAT_PUBLIC_URL`** gewinnt über `publicUrl` (gelesen aus der Konfiguration des Hosts); das Formular nennt es im Hinweis.
- **Formular:** Ja/Nein und Auswahl auf der Ebene der Firma als Auswahl mit „Wie alle Firmen (…)"; ein Feld, das von einem anderen
  abhängt, bekommt auf der Ebene der Firma auch den leeren Wert in `show-value`, wenn der Wert aller Firmen es zeigt. Ein verborgenes Feld
  schickt nichts und bleibt, wie es ist (ein Schlüssel, der nicht in `Values` steht, bleibt unverändert).
- **`/Settings`:** die Einträge des Kerns stehen in `SettingsEntries.Kernel`; die Rechte von K-07 und K-10 dort als Text
  (`kernel.events.read` …), damit kein Paket auf das andere wartet. Ein Eintrag erscheint nur, wenn es seine Razor-Seite gibt
  (`SettingsPages.Existing`): Felder, Wertelisten, Ereignisse und Webhooks zeigen sich, sobald ihre Pakete zusammengeführt sind.
- Das Beispielmodul erklärt fünf Einstellungen (`sample.forward`, `sample.forwardTo`, `sample.layout`, `sample.apiKey`, `sample.maxNotes`).
- **API** `SettingsApi.Map` ist nicht eingehängt (K-16); die Tests hängen sie über einen `IStartupFilter` ein (`SettingsFactory`).
- Ende zu Ende: `tests/e2e/flows/20-settings.mjs` (angemeldet über `flows/10-account.mjs`).
- **Zeitzone (R-01, 22.12.2026):** Die Einstellung `timeZone` ist wieder weg; es gilt allein die Zeitzone der Firma (K-02, `/Company`),
  gelesen über `ICompanyClock`. „Allgemein" zeigt sich ohne Verwalterrecht nur, wenn ein Paket dort eine Einstellung der Firma hat.
