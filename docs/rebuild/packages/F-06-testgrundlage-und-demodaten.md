---
id: F-06
title: Testgrundlage, End-to-End-Rahmen, Demodaten „Klangwerk"
phase: F
lane: server
repo: MatBiz
size: M
depends: [F-02]
status: fertig
---

# F-06 · Testgrundlage, End-to-End-Rahmen, Demodaten „Klangwerk"

## Ziel

Jedes spätere Paket schreibt seine Tests, seinen Durchlauf von Ende zu Ende und seine Beispieldaten in einen fertigen Rahmen: eine
Fixture, die die ganze App gegen ein echtes PostgreSQL startet, ein Playwright-Lauf mit eigener Headless-Shell, in den jedes Modul
eine Datei legt, und ein Seeder für die Beispielfirma „Klangwerk HiFi GmbH", den jedes Modul um seine Daten erweitert. Nichts davon
braucht Docker Desktop auf dem Entwicklungsrechner.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3 und 11; `docs/rebuild/PLAN.md`, Regeln „Tests" und „Gemeinsame Dateien meiden".
- Branch `gen2`: `tests/MatBiz.Tests/Integration/AppFixture.cs` (eigene Datenbank und eigener Datenordner je Lauf, `WithScopeAsync`,
  `AsAdminInAsync`, `TokenAsync`, `PostFormAsync`, `TextAsync`, `DatabaseFactAttribute`), `tests/e2e/flow.js` (`check`, `submit`,
  `__launchTarget`), `tests/e2e/demo/README.md`, `demo/screens.js` (Größen 1360×900 und 390×844 bei 2×, Prüfung des Looks), `demo/lib.js`.
- MatDo, Stand `origin/dev`: `tests/MatDo.Tests/Platform/MatDoFactory.cs` (Umgebungsvariablen vor dem Start, Hintergrunddienste
  entfernt, Tests laufen nacheinander), `tests/e2e/run.mjs` und `package.json` (ES-Module, `playwright-core`, Konsolenfehler und
  Antworten ab 400 sammeln, zwei Breiten, hell und dunkel).
- Die Mockups unter `docs/rebuild/mockups/`: Sie zeigen die Beispielfirma, an deren Namen und Nummern sich die Demodaten halten.

## Umfang

1. **Fixture `BizFactory`** in `tests/MatBiz.Tests/Support/` (`WebApplicationFactory<Program>`, baut auf `TestDb` aus F-02 auf): eigene
   Datenbank und eigener Datenordner je Fixture, beides am Ende entfernt; setzt `MATBIZ__Database__*`, `MATBIZ_DATA` und
   `Modules:Sample=true`, leert alle Plattform-Variablen (`MAT_*`, `MATIDENTITY_*`, `MATSMTP_*`), Umgebung `Development`, entfernt
   Hintergrunddienste (`IHostedService`). Eine Sammlung `[Collection("app")]` mit `ICollectionFixture<BizFactory>`; die Tests laufen
   nacheinander (`DisableTestParallelization`), weil `Program` die Umgebung beim Start liest.
2. **Handeln als jemand:** `factory.AsAsync(actor, sp => …)` öffnet einen Scope und setzt den Akteur über `IBizHost.RunAs`.
   `TestActors` liefert fertige Akteure: `Admin(companyId)`, `Person(companyId, params string[] rights)`, `System(companyId)`,
   `Nobody`. Fürs Erste ohne Firmen in der Datenbank (`companyId` ist eine Zahl, die der Test wählt); K-02 ergänzt
   `factory.CreateCompanyAsync(name)`, K-03 `LoginAsync`. Für Seiten und API vor K-03 liefert `factory.ClientAs(actor)` einen
   `HttpClient`, dessen Anfragen als dieser Akteur laufen: Die Fixture stellt einen `TestBizHost` vor den des Hosts, der den Akteur zu
   einem Zufallswert in einer Kopfzeile nachschlägt. Diese Tür gibt es nur im Testprojekt (Test `The_product_has_no_test_door`).
3. **Uhr:** `FakeTimeProvider` (Paket `Microsoft.Extensions.TimeProvider.Testing`) ersetzt in der Fixture `TimeProvider`;
   `factory.Clock.SetUtcNow(…)`. Kein Test liest `DateTime.Now`.
4. **Seiten bedienen** (`PageKit`, nach `AppFixture`): `NewClient(followRedirects)`, `TokenAsync` (Antiforgery-Feld aus der Seite),
   `PostFormAsync`, `TextAsync` (HTML ohne Entitäten), `AssertPageAsync(client, url)` (Status 200, Titel, kein Text „Exception").
   API: `ApiClient()` mit JSON-Hilfen `GetJsonAsync<T>`, `PostJsonAsync`; den Schlüssel im Kopf ergänzt K-16.
5. **Test-Datenbank auf dem Server:** `scripts/test-db.sh` und `test-db.ps1` mit `up`, `down` und `env`. `up` startet per SSH auf dem
   Rechner aus `MATBIZ_TEST_SSH` einen Wegwerf-Container `postgres:17` (Name `matbiz-test-pg`, Daten in `tmpfs`, Zufallspasswort, Port
   aus `MATBIZ_TEST_PORT`), `env` gibt die Zeile `MATBIZ_TEST_DB=Host=…;Port=…;Username=postgres;Password=…` aus, `down` entfernt ihn.
   Kein Rechnername, keine Adresse und kein Passwort stehen im Repo.
6. **End-to-End-Rahmen** in `tests/e2e/` (ES-Module, `playwright-core`):
   - `lib.mjs`: `launch()` mit `__launchTarget()` aus `gen2`, aber strenger: unter Windows wird ausschließlich die Headless-Shell unter
     `%LOCALAPPDATA%\ms-playwright\chromium_headless_shell-*` gestartet; fehlt sie, bricht der Lauf mit einem Hinweis ab und fällt nie
     auf `channel: 'msedge'` oder `'chrome'` zurück. Dazu `check(ok, text)`, `eachView(fn)` (1360 px hell, 390 px dunkel, `locale:
     'de-DE'`), Sammeln von Konsolenfehlern und Antworten ab 400, `noOverflow(page)` (`scrollWidth <= innerWidth`), `shot(page, name)`.
   - `run.mjs <adresse>`: lädt alle Dateien `flows/*.mjs` in der Reihenfolge ihrer Namen, ruft je Ansicht ihre Standardfunktion mit
     `{ page, base, check, shot }` auf, endet mit Code 1 bei einem Fehlschlag. Jedes Modul legt später **eine eigene Datei** dazu
     (`flows/40-stock.mjs`); `run.mjs` ändert dafür niemand.
   - `flows/00-smoke.mjs`: Startseite, `/sample`, `/api/health`; jede Seite antwortet 200, trägt `data-look="airy"` (sobald F-05 da
     ist, sonst übersprungen und gemeldet), läuft bei 390 px nicht über und schreibt keinen Fehler in die Konsole.
   - `serve.mjs`: startet die App nativ (`dotnet run --project src/MatBiz --no-launch-profile` auf einem freien Port, Datenbank aus
     `MATBIZ_TEST_DB` mit eigenem Namen), wartet auf `/api/health`, führt `--demo` aus, ruft `run.mjs` und beendet danach den ganzen
     Prozessbaum (unter Windows `taskkill /T /F`, ein bloßes Beenden des Elternprozesses lässt `dotnet` laufen).
7. **Demodaten:** in `src/MatBiz.Kernel/Demo/` der Vertrag `IDemoData` (`int Order`, `string Key`, `Task SeedAsync(DemoContext context,
   CancellationToken ct)`), `DemoContext` (`Klangwerk` mit den festen Stammdaten unten, `Today` aus der Uhr, `Remember(key, appId)` und
   `Find(key)` für Verweise zwischen den Seedern) und `DemoSeeder.RunAsync()`, der alle angemeldeten `IDemoData` nach `Order` als
   System-Akteur ausführt. Jeder Seeder legt nur an, was fehlt (erkennbar an festen Nummern oder Namen), und arbeitet **über die
   öffentlichen Dienste seines Moduls**, nie am `DbContext` vorbei. Aufruf: `dotnet MatBiz.dll --demo` (Datenbank anlegen, Migrationen,
   Seeder, Ende mit Code 0). Ohne diesen Schalter entstehen nie Demodaten. Erster Seeder: `SampleDemo` im Beispielmodul.
8. **Stammdaten der Beispielfirma** als Konstanten (`DemoContext.Klangwerk`), alles erfunden: Klangwerk HiFi GmbH, Speicherstraße 12,
   20457 Hamburg, Deutschland; `klangwerk.example`; HRB 148221; USt-IdNr. DE318204667; IBAN DE34 2005 0550 1234 5678 90; Lagerorte
   Hauptlager, Außenlager, Werkstatt; Artikelnummern `A-00009`, Belegnummern `RE-2026-0412`; erster Kunde „Hotel Hafenblick KG". Beträge
   und Daten der Belege hängen an `Today`, damit „Heute" auch in einem Jahr nicht leer ist.
9. **Bilder:** `tests/e2e/shots.mjs <adresse> <zielordner>` nimmt die Liste `shots` aus jeder Flow-Datei (`{ name, path, width }`),
   prüft `data-look`, schreibt PNG bei 1360×900 und 390×844, jeweils 2×, Zielordner in der Regel `docs/images`.
10. **`CLAUDE.md`**, Abschnitt „Commands": Test-Datenbank starten, `dotnet test`, `node tests/e2e/serve.mjs`, `node tests/e2e/shots.mjs`;
    dazu die drei Sätze „eigener Flow je Modul", „eigener Seeder je Modul", „nie Edge oder Chrome".
11. **CI:** in `build.yml` (aus F-03) nach den Tests ein Schritt, der `serve.mjs` gegen den Dienst `postgres` laufen lässt (prüfen:
    Browser auf dem Runner über `npx playwright install chromium-headless-shell`; unter Linux darf `launch()` den Kanal `chromium` nehmen).

### Schnittstellen

| | |
|---|---|
| Befehle | `dotnet MatBiz.dll --demo`, `node tests/e2e/run.mjs <adresse>`, `node tests/e2e/serve.mjs`, `node tests/e2e/shots.mjs` |
| Einstellungen | `MATBIZ_TEST_DB` (Tests, `serve.mjs`), `MATBIZ_TEST_SSH`, `MATBIZ_TEST_PORT` (nur die Skripte) |
| Erweiterungspunkte | `IDemoData` (je Modul), `tests/e2e/flows/<nn>-<modul>.mjs` mit Standardfunktion und `shots`, `TestActors` |

## Nicht im Umfang

- `TestDb`, `DatabaseFactAttribute` und der erste Health-Test: F-02. Architekturtests: F-04.
- Firma „Klangwerk" in der Datenbank (`CompanyDemo`): K-02. Konto `admin@example.com` und `LoginAsync`: K-03.
- Kontakte, Artikel, Belege, Bestände der Beispielfirma: das jeweilige Modulpaket (V-01, V-02, V-06, V-09, W-01 …).
- Vollständiger Durchlauf Verkauf und die Bilder der README: V-12. Fakes für Mail, MatCloud und MatIdentity: K-20, C-04, C-02.
- Vertragstest der API (`tests/contracts`): K-16. Tests des Desktop-Clients mit `FakeMatBiz`: D-02.

## Fertig, wenn

- [x] `BizFactoryTests.Two_fixtures_never_share_a_database_or_a_data_folder` und `…The_database_and_the_folder_are_gone_afterwards`.
- [x] `ActorTests.A_service_sees_the_actor_of_the_scope`: `SampleService` (oder ein Testdienst) liest über `IBizHost` Person, Firma
      und Rechte, die `AsAsync` gesetzt hat; außerhalb gilt wieder `Nobody`. `…A_request_of_ClientAs_runs_as_its_actor`.
- [x] `ClockTests.The_fixture_sets_the_time`: Ein Dienst, der `IBizHost.Clock` fragt, sieht die gestellte Zeit.
- [x] `DemoTests.The_seeder_runs_twice_and_changes_nothing_the_second_time` und `…Seeders_run_in_their_order`.
- [x] Ohne `MATBIZ_TEST_DB` sind alle Tests dieses Pakets übersprungen, mit einer Meldung, die die Variable nennt; keiner ist rot.
- [x] `node tests/e2e/serve.mjs` läuft auf dem Entwicklungsrechner gegen die Test-Datenbank auf dem Server durch: 0 Fehlschläge in
      beiden Ansichten, kein `dotnet`-Prozess bleibt zurück (nachgesehen), die Datenbank des Laufs ist entfernt.
- [x] Probe: Ist die Headless-Shell nicht zu finden, endet `run.mjs` unter Windows mit Code 1 und dem Hinweis, wie sie installiert wird;
      im Quelltext von `tests/e2e` kommt `msedge` nicht vor und `chrome` nur im Namen der Shell (Test `No_script_starts_edge_or_chrome`).
- [x] `node tests/e2e/shots.mjs` schreibt zwei Bilder der Startseite; sie sind angesehen und zeigen die Seite ganz.
- [x] `scripts/test-db.sh up`, `env`, `down` arbeiten gegen den Server; im Repo steht weder Rechnername noch Passwort (Suche im Diff).
- [x] `CLAUDE.md` nennt die Befehle; Architekturtests grün (soweit F-04 da ist), Build ohne Warnung.

## Hinweise

- **Nie Docker Desktop auf dem Entwicklungsrechner** für Tests, Messungen oder parallele Agenten: Dort hängen viele andere Arbeiten
  daran. PostgreSQL läuft als Wegwerf-Container auf dem Server (üblich: `ve-docker-2`, gesetzt in `MATBIZ_TEST_SSH`), die App selbst
  nativ mit `dotnet`. Mehrere Agenten teilen sich einen Container; jede Fixture und jeder Lauf nimmt eine eigene Datenbank darin.
- **Nie Edge oder Chrome starten.** Unter Windows prüft jeder Start mit frischem Profil eine Anmeldung ohne Passwort; zehn solche
  Fehlversuche sperren das Windows-Konto. Deshalb der strenge `launch()` ohne Rückfall auf einen Kanal.
- Testkonto in jeder Mat-App ist `admin@example.com` mit dem bekannten Testpasswort; es entsteht mit K-03 über den Seeder und steht
  nur dort, nicht in den Skripten dieses Pakets (die lesen `MATBIZ_E2E_EMAIL` und `MATBIZ_E2E_PASSWORD` mit dieser Vorgabe).
- Die Namen der Beispielfirma kommen aus den Mockups; Generation 2 hieß in ihren Bildern „Nordwind Handel GmbH". Der Neubau benutzt
  nur „Klangwerk". Alle Namen, Nummern und Adressen sind erfunden; als Domain nur `.example`.
- Seeder über Dienste zu führen kostet etwas Laufzeit, prüft aber bei jedem Lauf die Regeln der Module mit. Ein Seeder, der dafür am
  Dienst vorbei schreiben müsste, zeigt eine Lücke im Dienst.
- F-04 und F-05 laufen parallel. Der Rauchtest prüft `data-look` erst, wenn das Layout da ist; die Prüfung wird dann fest.
- Umsetzung (22.12.2026): Ohne `MATBIZ_TEST_DB` laufen nur die Tests ohne Datenbank (Quelltext-Prüfungen in `DoorTests`, die Stammdaten
  von Klangwerk) und sind grün; alle anderen sind übersprungen. `SampleDemo` legt seine Notiz bis K-01 nur im Speicher an (das
  Beispielmodul hat noch keine Tabelle); `--demo` läuft also durch, hinterlässt aber noch nichts in der Datenbank. Demodaten dürfen
  Umlaute im Code tragen (`TextCatalogTests`: `src/MatBiz.Kernel/Demo/` und `*Demo.cs` ausgenommen). Der Schritt „End to end" in
  `build.yml` ist noch in keinem CI-Lauf gelaufen.
