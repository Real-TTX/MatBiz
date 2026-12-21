---
id: F-04
title: Architekturtests für Schichten, Module, Texte
phase: F
lane: server
repo: MatBiz
size: S
depends: [F-02]
status: in-arbeit
---

# F-04 · Architekturtests für Schichten, Module, Texte

## Ziel

Die Regeln aus ARCHITECTURE Abschnitt 3 werden zu Tests, die bei jedem `dotnet test` und damit in CI laufen: Wer in einer Seite auf die
Datenbank greift, ein Modul an ein anderes hängt, `IQueryable` aus einem Dienst herausgibt oder einen Text nur in einer Sprache schreibt,
bekommt einen roten Lauf mit Datei und Zeile. Generation 2 hat diese Regeln per Absprache gehalten und in 29 von 96 Seiten gebrochen.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1, 4.3 und 11; `docs/rebuild/research/01-matbiz-generation-2.md`, Abschnitt 7.
- MatDo, Stand `origin/dev` (lesen mit `git -C ../MatDo show origin/dev:<Pfad>`):
  `tests/MatDo.Tests/Product/ArchitectureTests.cs` (Verweise der Assemblies, Projektdateien als XML, Quelltext-Suche mit
  `SourceFiles` und `RequestRegex`, Konstruktor-Parameter der Dienste) und `tests/MatDo.Tests/TextCatalogTests.cs` (jede Sprache, ein
  Ort je Schlüssel, gleiche Platzhalter, jeder Schlüssel des Codes ist im Katalog).
- Das Gerüst aus F-02: `src/Modules/Directory.Build.props`, `src/MatBiz.Kernel/Texts/TextCatalog.cs`, das Beispielmodul `MatBiz.Sample`.

## Umfang

Alles liegt in `tests/MatBiz.Tests/Architecture/`. Die Prüfungen selbst sind kleine statische Funktionen in `ArchitectureRules.cs`
(Eingabe: Assemblies oder der Repo-Ordner, Ausgabe: Liste der Verstöße als Text), die Tests rufen sie auf und erwarten eine leere Liste.
So lässt sich jede Regel auch gegen ein absichtlich falsches Beispiel prüfen (Schritt 8).

1. **Hilfen:** `Repo.Root` (sucht `MatBiz.slnx` aufwärts), `Repo.SourceFiles(ordner, endungen)` ohne `bin` und `obj`,
   `Layers` mit den geladenen Assemblies: `Domain`, `Contracts`, `Kernel`, `Web`, `Host` und `Modules` (jedes `MatBiz.*.dll` im
   Ausgabeordner der Tests, das keines der fünf ist und nicht auf `.Tests` endet).
2. **Schichten** (`LayerTests`), gelesen aus `Assembly.GetReferencedAssemblies()` und aus den `.csproj` als XML:
   - `Domain_references_only_pure_domain_packages`: nur `System.*` und reine Domain-Pakete aus einer festen Liste, die mit
     `MatBill.Domain` beginnt; keine Projektverweise und keine anderen Paketverweise in der Projektdatei.
   - `Contracts_reference_only_the_domain`.
   - `Kernel_and_modules_know_no_web`: kein Verweis auf `Microsoft.AspNetCore.Http*`, `Microsoft.AspNetCore.Mvc*`,
     `Microsoft.AspNetCore.Razor*`, `MatBiz.Web`, `MatBiz` (erlaubt bleibt `Microsoft.AspNetCore.DataProtection.Abstractions`); dazu die Quelltext-Suche nach `HttpContext`, `IHttpContextAccessor`,
     `HttpRequest`, `HttpResponse` in `src/MatBiz.Kernel` und `src/Modules` (Muster aus MatDo, Kommentarzeilen ausgenommen).
   - `Web_uses_no_ef_core_and_no_data`: `MatBiz.Web` verweist auf kein `Microsoft.EntityFrameworkCore*` und kein `Npgsql*`; die
     Typverweise des Assemblies (`System.Reflection.Metadata`, `MetadataReader.TypeReferences`) nennen keinen Namensraum, der auf
     `.Data` oder `.Models` endet oder mit `Microsoft.EntityFrameworkCore` beginnt. Dasselbe für den Host, mit einer festen Liste
     erlaubter Ausnahmen, die leer beginnt.
   - `Nobody_opens_internals_for_the_web`: `InternalsVisibleTo` in Kern und Modulen nennt nur Testprojekte.
3. **Module** (`ModuleTests`):
   - `No_module_references_another_module`: weder im Assembly noch in der Projektdatei; erlaubt sind `MatBiz.Kernel`,
     `MatBiz.Contracts`, `MatBiz.Domain` und Pakete. Der Kern verweist auf kein Modul.
   - `A_module_has_the_three_folders_and_no_pages`: `Models/`, `Data/`, `Business/`; keine `.cshtml`, kein `wwwroot`.
   - `Every_area_and_api_folder_belongs_to_a_module`: jeder Ordner `src/MatBiz.Web/Areas/<id>` und `src/MatBiz.Web/Api/<id>` (außer
     `Api/Kernel`) hat ein Modulprojekt, dessen Namensraum-Ende klein geschrieben `<id>` ergibt (prüfen: sobald K-05 `IBizModule.Id`
     liefert, vergleicht der Test mit der Id statt mit dem Namen), und die Textdateien `<id>.de.json` und `<id>.en.json`.
4. **Daten bleiben innen** (`DataTests`):
   - `DbContexts_entities_and_migrations_are_internal`: In Kern und Modulen ist kein Typ öffentlich, der von `DbContext` oder
     `Migration` erbt, in einem Namensraum `*.Data` oder `*.Models` liegt oder als `DbSet<T>` vorkommt. Erlaubte Ausnahmen stehen als
     benannte Liste im Test und beginnen leer; K-01 trägt dort `BizDbContext` und die Basisklassen der Entitäten ein.
   - `Services_return_no_queryable_and_no_entities`: Für jeden öffentlichen Typ in einem Namensraum `*.Business` (Module) und für die
     öffentlichen Dienste des Kerns werden Rückgabe- und Parametertypen aller öffentlichen Methoden und Eigenschaften aufgefaltet
     (`Task<>`, `ValueTask<>`, `IAsyncEnumerable<>`, Listen, Arrays, `Nullable<>`, generische Argumente). Verboten: `IQueryable`,
     `IQueryable<>`, `DbSet<>`, `Expression<>`, alles aus `Microsoft.EntityFrameworkCore`, alles aus `*.Data` und `*.Models`.
   - `Services_take_the_host_not_the_request`: Konstruktor-Parameter der Dienste kommen aus `MatBiz.*` (ohne Web und Host),
     `System.*`, `Microsoft.Extensions.*` oder `Microsoft.AspNetCore.DataProtection` (nur die Abstraktionen, die der Kern nach
     ARCHITECTURE nehmen darf).
5. **Seiten** (`PageTests`): Konstruktor-Parameter jedes `PageModel` in `MatBiz.Web` und im Host sind keine `DbContext`; jede Seite
   liegt unter `Areas/<id>/Pages` oder `Pages`; keine `.cshtml` enthält `style="` oder einen `<script>`-Block mit Inhalt (die
   Sicherheitskopfzeile aus F-05 verbietet beides; der Test nennt Datei und Zeile).
6. **Texte** (`TextCatalogTests`, nach MatDo, für das Format aus F-02):
   - `Every_key_has_german_and_english`, `Placeholders_are_the_same_in_both_languages`, `Every_key_lives_in_one_file`,
     `A_key_starts_with_the_name_of_its_file`, `No_text_is_empty_or_only_the_key`.
   - `Every_key_of_the_code_is_in_the_catalog`: sucht in `.cs` und `.cshtml` unter `src` nach `L["…"]`, `Text.T("…")`,
     `Text.In(…, "…")` und nach Zeichenketten der Form `<datei>.<Teil>…`, deren erster Teil der Name einer Textdatei ist.
   - `No_german_sentence_hides_in_the_code`: keine Zeichenkette mit Umlaut oder „ß" in `.cs` unter `src` außerhalb von Kommentaren
     und außerhalb von `Resources/` (Generation 2 hatte feste deutsche Fehlersätze in den Diensten).
7. **Ohne Plattform** (`StandaloneTests`, `[DatabaseFact]`): `The_app_starts_without_any_platform_variable` startet die App über
   `WebApplicationFactory<Program>`, nachdem `MAT_API_KEY`, `MAT_PUBLIC_URL`, `MAT_INTERNAL_URL`, `MAT_FRAME_ANCESTORS`, alle
   `MATIDENTITY_*` und alle `MATSMTP_*` aus der Umgebung des Tests entfernt sind; `/api/health` antwortet `200`, die Startseite
   antwortet ohne Fehler. `The_app_starts_with_an_empty_data_folder` legt einen leeren Ordner als `MATBIZ_DATA` an.
8. **Gegenprobe** (`ArchitectureRulesTests`): Im Testprojekt liegen im Namensraum `MatBiz.Tests.Architecture.Bad.Business` und
   `…Bad.Data` vier absichtlich falsche Typen (Dienst mit `IQueryable<T>`, Dienst, der eine Entität zurückgibt, öffentlicher
   `DbContext`, Dienst mit `IHttpContextAccessor` im Konstruktor). Je ein Test zeigt, dass die Funktion aus `ArchitectureRules` genau
   diesen Typ meldet. Die echten Tests schließen den Namensraum `…Bad` aus.
9. **`CLAUDE.md`**, Abschnitt „Layers": ein Satz je Regel und der Hinweis „enforced by `tests/MatBiz.Tests/Architecture`; an exception
   is a named entry in the list of that test, with a comment why".

## Nicht im Umfang

- Vertragstest der API gegen `tests/contracts` (OpenAPI, Ereigniskatalog): K-16 und K-07.
- Prüfung des Plattform-Manifests mit `MatPlatformValidator` in beiden Sprachen: F-05 (klein) und C-01 (vollständig).
- Regeln für das Manifest eines Moduls (Abhängigkeiten ohne Kreis, Rechte mit Präfix der Id): K-05.
- Prüfung bei 390 px und andere Regeln der Oberfläche von MatUi: jeweils das Paket der Seite, Rahmen in F-06.
- Analyzer oder Quellgeneratoren zur Übersetzungszeit: bewusst nicht; die Tests reichen, und `internal` erledigt den Rest.

## Fertig, wenn

- [ ] Alle Tests aus den Schritten 2 bis 7 sind auf dem Stand von F-02 grün (`dotnet test MatBiz.slnx`), mit dem Beispielmodul als
      einzigem Modul.
- [ ] Die vier Gegenproben aus Schritt 8 sind grün, das heißt: jede Regel meldet ihr falsches Beispiel mit Typnamen.
- [ ] Probe von Hand, jeweils wieder zurückgenommen und im Commit-Text vermerkt: (a) `SampleService` bekommt eine öffentliche Methode
      mit `IQueryable<SampleNoteDto>` → `Services_return_no_queryable_and_no_entities` ist rot; (b) in `sample.en.json` fehlt ein
      Schlüssel → `Every_key_has_german_and_english` ist rot und nennt Datei und Schlüssel; (c) ein zweites Modulprojekt verweist auf
      `MatBiz.Sample` → `No_module_references_another_module` ist rot.
- [ ] Jede Meldung eines roten Tests nennt den Verstoß so, dass er ohne Suchen zu finden ist (Typ oder `Pfad:Zeile`).
- [ ] Die Listen erlaubter Ausnahmen sind benannte Felder am Anfang der Testklasse und leer.
- [ ] Die Tests laufen ohne `MATBIZ_TEST_DB` (außer Schritt 7) und zusammen in unter zehn Sekunden.
- [ ] `CLAUDE.md` nennt die Regeln und den Ort der Tests; Build ohne Warnung.

## Hinweise

- Die erste Linie ist der Compiler: Entitäten und `DbContext` sind `internal`, `MatBiz.Kernel` und die Module haben keinen Verweis auf
  ASP.NET Core, `MatBiz.Web` sieht EF Core nicht (F-02, `PrivateAssets="compile"`). Die Tests fangen, was der Compiler durchlässt:
  `InternalsVisibleTo`, ein nachträglich ergänzter Verweis, `IQueryable<Dto>`, Texte.
- Eine öffentliche Methode kann keinen `internal`-Typ zurückgeben; die Regel in Schritt 4 zielt deshalb vor allem auf `IQueryable`,
  auf versehentlich öffentliche Typen in `Models/` und auf Typen von EF Core in Signaturen.
- Die Suche nach benutzten Textschlüsseln arbeitet mit Mustern und übersieht Schlüssel, die zur Laufzeit zusammengesetzt werden
  (`"sample.Kind." + kind`). Solche Familien bekommen einen `[Theory]`-Test mit ihren Werten, wie `Keys_built_at_run_time_exist` in MatDo.
- F-05 und F-06 laufen parallel zu diesem Paket. Bringt eines davon eine Seite mit einem Skript-Block oder einen Typ mit, der eine
  Regel verletzt, wird dort der Code geändert, nicht hier die Regel.
- Spätere Pakete ergänzen Regeln in denselben Dateien: K-01 (Basisklassen als Ausnahme), K-05 (Id statt Projektname), K-16 (jeder
  Endpunkt unter `/api/apps/v1/<id>` gehört einem Modul).
