---
id: K-18
title: Startseite „Heute"
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-11, K-13, K-17]
status: fertig
---

# K-18 · Startseite „Heute"

## Ziel

Die Startseite zeigt einer Person, was heute zählt: eine Begrüßung mit Datum, Kacheln der eingeschalteten Module (Kennzahl, Diagramm,
kurze Liste), die Karte „Zu erledigen" und einen Umschalter für den Zeitraum. Der Kern liefert Seite, Rahmen und Vertrag; den Inhalt
bringen die Module mit. Dieselben Daten gehen über die API an den Client (D-04) und später an das Telefon (X-02).

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 4.1 (Manifest: Kacheln), 4.2 (Schalten), 4.5 (Branche: Kacheln der Startseite) und 6
  (Bausteine: `mat-chart`, bis dahin `mat-stat` und `mat-meter`).
- `docs/rebuild/mockups/01-heute.html` und `mockups/png/01-heute.png`: Kopf mit Begrüßung und Umschalter, vier Kennzahlen in einer Reihe,
  darunter zweispaltige Karten (Diagramm, „Zu erledigen", „Letzte Belege", „Unter Meldebestand"). Die Klassen `mk-…` sind Zeichnung;
  gebaut wird mit MatUi.
- Branch `gen2`: `src/MatBiz.Web/Pages/Index.cshtml` und `Index.cshtml.cs` (Kacheln aller eingeschalteten Module, Recht je Kachel, eine
  Kachel, die scheitert, reißt die Seite nicht mit) und `src/MatBiz.Sdk/Contracts/Contracts.cs`, `IDashboardTile` und `DashboardTileValue`.
- K-17: `ITodos.ListAsync`, `OpenCountAsync` und die Partial `_TodoList.cshtml`.
- MatDesign, Stand `origin/dev`: `docs/RAZOR.md` (Helfer aus `MatUi.Razor`) und im Changelog von MatUi, ob `mat-chart` (Paket U-01) in
  der eingebundenen Version schon enthalten ist.

## Umfang

1. **Vertrag der Kacheln** in `MatBiz.Kernel` und `MatBiz.Contracts` (unten). `ITile` gehört diesem Paket: Es legt den Vertrag samt
   `TileContext`, `TileDto` und den Arten an; K-13 legt nichts dazu an. Die Erweiterungsmethode `Tile(…)` am Manifest bringt es in einer
   eigenen Datei über `ModuleBuilder.Add<T>` (K-05) mit.
2. **Dienst `IHome`** im Kern: sammelt die Kacheln der Module, die in der Firma an sind, prüft das Recht je Kachel, lädt sie nacheinander
   mit dem Zeitraum und fängt Fehler je Kachel ab (Protokoll, Kachel mit „Konnte nicht geladen werden").
3. **Seite `/`** in `src/MatBiz.Web` (prüfen: Ordner der Kernseiten aus K-11) mit dem Titel „Heute": Kopf „Guten Morgen, <Vorname>" (nach
   Tageszeit: Morgen bis 11 Uhr, Tag bis 18 Uhr, Abend), darunter Datum und „<n> Dinge brauchen dich heute" (offene, fällige Punkte aus
   K-17); rechts der Umschalter als `mat-seg` mit Woche, Monat, Quartal, Jahr (`?period=week|month|quarter|year`, Standard `month`; die
   Wahl merkt sich die Seite je Person über `IPersonPreferences` aus K-03).
4. **Raster:** `mat-grid mat-grid--4`; eine Kachel belegt eine oder zwei Spalten (`TileSize.Small`, `TileSize.Wide`). Je Art eine Partial in
   `Pages/Shared/Home/`: `_TileKpi` (`mat-stat` mit Wert, Veränderung, Zeile darunter, optional `mat-pill`), `_TileChart`, `_TileList`
   (`mat-table` kompakt, höchstens fünf Zeilen, Link „Alle …"), `_TileMeter` (Zeilen mit `mat-meter`), dazu die Karte „Zu erledigen"
   mit `_TodoList` aus K-17, Zähler und Link auf `/todos`.
5. **Diagramm:** `_TileChart` rendert mit `mat-chart`, wenn die eingebundene MatUi-Version den Baustein hat. Sonst zeigt sie dieselben
   Reihen als Tabelle mit `mat-meter` je Wert. Kein eigenes SVG und kein CSS dafür in `app.css`.
6. **Leerer Zustand:** Ohne Kachel zeigt die Seite `mat-empty` mit einem Satz und dem Link zur Seite „Module" (K-06; fehlt sie noch,
   ohne Link).
7. **Anordnung je Firma:** Tabelle `HomeTile` und `IHomeLayout`, damit eine Branche (K-06, B-01 bis B-04) Reihenfolge und Auswahl
   vorgeben kann. Ohne Zeilen gilt die Reihenfolge aus `ITile.Order`. Den `IEditionStep` für den Abschnitt `home` einer Branche meldet
   dieses Paket an (`AddEditionStep<HomeEditionStep>()`); ist K-06 noch nicht in `next`, trägt K-06 den Schritt nach.
8. **API** `HomeApi.Map(RouteGroupBuilder api)` in `src/MatBiz.Web/Api/Kernel/HomeApi.cs` (K-16 hängt den Ordner ein). Texte in
   `home.de.json` und `home.en.json`.

### Daten

Schema `kernel`, `internal`: `HomeTile` mit `TileId` (höchstens 100, z. B. `invoicing.receivables`), `SortOrder`, `Hidden`; eindeutig je
`(CompanyId, TileId)`. Eine Zeile zu einer Kachel, die es nicht mehr gibt oder deren Modul aus ist, wird übergangen, nicht gelöscht.

### Dienste (Business)

DTOs in `src/MatBiz.Contracts/Home/`.

- `ITile` (Naht für Module, in `MatBiz.Kernel`): `string Id` (`<modul>.<name>`), `string? Permission`, `TileSize Size`, `int Order`,
  `Task<TileDto?> LoadAsync(TileContext context, ct)`; `null` heißt: nichts zu zeigen. `TileContext(Period, From, To, Today)` mit Grenzen
  in der Zeitzone der Firma (prüfen: Zeitzone und Uhr aus `IBizHost`).
- `TileDto` mit `Id`, `Kind`, `Title`, `Icon`, `Href`, `MoreText` und je Art: `KpiTile(Value, Delta?, DeltaTone, Note, Pill?, PillTone)`,
  `ChartTile(ChartType, Labels, Series)` mit `ChartSeries(Name, Values, IsComparison)`, `ListTile(Columns, Rows)` mit `ListRow(Cells, Href,
  Pill?, PillTone)`, `MeterTile(Rows)` mit `MeterRow(Title, Sub, Value, Max, Tone, Text)`. Werte kommen fertig formatiert (Sprache und
  Währung der Firma) und zusätzlich roh (`decimal`), damit der Client selbst zeichnen kann. Texte sind schon übersetzt.
- `IHome.LoadAsync(HomePeriod period, ct)` → `HomeDto(Greeting, Date, DueCount, Period, From, To, Tiles, Todos)`; `Todos` sind die ersten
  fünf offenen Punkte aus `ITodos`.
- `IHomeLayout`: `GetAsync(ct)`, `SetAsync(IReadOnlyList<HomeTileSetting> tiles, ct)` (nur mit dem Recht, Einstellungen der Firma zu
  ändern: `kernel.settings.manage` aus K-09).

### Schnittstellen

| | |
|---|---|
| Seiten | `/` („Heute") |
| API | `GET /api/apps/v1/home?period=month` → `HomeDto` |
| Rechte | keine eigenen: Jede Kachel nennt ihr Recht; „Heute" sieht jede angemeldete Person |
| Ereignisse | keine |
| Einstellungen | keine; die Anordnung liegt in `kernel.HomeTile` |
| Erweiterungspunkte | `ITile` (Module), `IHomeLayout` (Branchen) |

## Nicht im Umfang

- Die Kacheln selbst: Umsatz und Vergleich zum Vorjahr (W-05), offene Forderungen (V-10), offene Angebote (V-06), letzte Belege (V-09),
  Lagerwert und „Unter Meldebestand" (W-01). Dieses Paket liefert nur eine Testkachel je Art im Testprojekt.
- `mat-chart` in MatUi (U-01) und jede andere Änderung an MatDesign.
- Die Quellen für „Zu erledigen" und die Seite `/todos` (K-17 und die Modulpakete).
- Kacheln einer Branche vorbelegen (K-06, B-01 bis B-04) und eine Seite, auf der eine Person ihre Startseite selbst umstellt (im Plan
  noch kein Paket).
- Die Seite „Heute" im Client (D-04) und die Kacheln des Plattform-Manifests für Mattiverse (C-01).
- Das Menü „Neu", die Suche und die Glocke in der Kopfzeile (K-11, K-17).

## Fertig, wenn

- [x] `HomeTests` (gegen PostgreSQL, mit Testkacheln): `Only_tiles_of_modules_that_are_on_are_loaded`,
      `A_tile_needs_its_permission`, `A_failing_tile_does_not_take_the_page_down`, `Tiles_follow_the_layout_of_the_company_then_their_order`,
      `A_layout_row_of_an_unknown_tile_is_ignored`, `Another_company_has_its_own_layout`.
- [x] `HomePeriodTests` (reine Tests): Grenzen von Woche (Montag bis Sonntag), Monat, Quartal und Jahr in der Zeitzone der Firma, auch
      über den Jahreswechsel; die Begrüßung wechselt um 11 und um 18 Uhr.
- [x] Seitentest: `/` zeigt Begrüßung, Umschalter, Kacheln aller vier Arten und die Karte „Zu erledigen" mit Zähler; `?period=year`
      erreicht die Kacheln; ein unbekannter Wert fällt auf `month` zurück.
- [x] Ohne `mat-chart` zeigt `_TileChart` die Reihen als Tabelle; ein Test prüft beide Wege über einen Schalter im Testaufbau.
- [x] Ohne Kachel und ohne Punkt erscheint der leere Zustand, kein leeres Raster.
- [x] `GET /api/apps/v1/home` liefert dieselben Kacheln wie die Seite (Test vergleicht Ids und Reihenfolge), sobald K-16 zusammengeführt ist.
- [x] Bei 390 px stehen die Kacheln untereinander, Tabellen tragen `data-label`, nichts läuft seitlich über (Bild aus `tests/e2e`).
- [x] Die Seite hat keine Inline-Styles und keine festen Farben; die CSP des Layouts bleibt unverändert.
- [x] Texte deutsch und englisch, Architekturtests grün (die Seite kennt nur `IHome` und DTOs), Build ohne Warnung.

## Hinweise

- **`ITile` gehört K-18:** Dieses Paket hängt an K-13 (Verweise, Datensatzarten), K-13 legt keine Kacheln an. Der Ort ist `MatBiz.Kernel`.
- Kacheln laden nacheinander in der Anfrage der Person. Jede Kachel soll mit einer Abfrage auskommen; eine Kachel, die länger als zwei
  Sekunden braucht, gilt als gescheitert (Abbruch über ein eigenes `CancellationToken`). Ein Zwischenspeicher ist bewusst kein Teil
  dieses Pakets.
- Zahlen zum Zeitraum (Umsatz im Monat) rechnet das Modul, nicht die Seite. Die Seite reicht nur `From` und `To` durch.
- Der Vergleich im Diagramm des Mockups (2026 gegen 2025) ist eine zweite Reihe mit `IsComparison = true`; ohne `mat-chart` wird sie
  als zweite Spalte der Tabelle gezeigt.
- Regeln aus MatUi, die hier leicht brechen: Satzschreibung in Titeln, Auswahl im Umschalter als Tönung, keine Karte in einer Karte.

### Stand nach dem Bau (fertig)

- **Vertrag:** `ITile`, `TileContext`, `TileDefinition` und `Tile<T>()` (`HomeManifest`) in `src/MatBiz.Kernel/Home/`, DTOs in
  `src/MatBiz.Contracts/Home/HomeDtos.cs` (Contracts 0.25.0). Über die Vorgabe hinaus: `TileContext` trägt Zeitzone, Sprache und Währung der
  Firma, die Sprache der Person, `StartUtc`/`EndUtc` (Grenzen als Zeitpunkte) und die Helfer `Money`, `Number`, `Text`; `TileDto` hat `Size`
  (setzt der Kern) und `Failed`; `ListTile.Columns` sind `ListColumn(Title, IsNumber)`; `ChartSeries` hat neben `Values` (roh) die
  formatierten `Texts`, `ChartTile.Partial` markiert den laufenden Zeitraum; `HomeDto.Today`.
- **„Zu erledigen" ist eine Kachel:** Der Kern meldet in seinem Manifest die Kachel `kernel.todos` (breit, `Order` 200, Art `Todos` mit
  `TodoTile(Open)`); ihre Punkte stehen in `HomeDto.Todos`. So können Anordnung und Branche (B-01: „dann `reports.revenueByMonth`,
  ‚Zu erledigen', …") die Karte stellen oder ausblenden. Ohne Kachel eines Moduls und ohne offenen Punkt ist `Tiles` leer (leerer Zustand).
- **Zeitraum:** `IHome.LoadAsync(HomePeriod? period)`; `null` nimmt die zuletzt gewählte Zeitspanne der Person (`IPersonPreferences`,
  Schlüssel `home.period`), eine gegebene wird gemerkt. Seite und API machen aus einem unbekannten Wert `month`. Grenzen und „heute" in der
  Zeitzone aus den Stammdaten der Firma (`Company.TimeZone`), die Begrüßung nach der Stunde dort (`HomeClock`, reine Funktionen).
- **Robust:** Jede Kachel bekommt zwei Sekunden über ein eigenes Token an `IBizHost.Clock` (in Tests die `FakeTimeProvider`), Fehler und
  Zeitüberschreitung werden protokolliert und als Kachel „Konnte nicht geladen werden." mit dem Namen des Moduls gezeigt. Die Lesungen des
  Rahmens (Firma, gemerkter Zeitraum, Anordnung, Punkte) scheitern still: ohne Datenbank zeichnet sich die Seite trotzdem (Smoke-Tests mit
  `TestApp(db: null)`).
- **Anordnung:** `kernel.HomeTile` (Migration `HomeTiles` auf `ImportJobs`), `IHomeLayout` (`GetAsync`, `SetAsync` mit
  `kernel.settings.manage`, ersetzt alle Zeilen; leere Liste = Reihenfolge der Kacheln). Kacheln mit Zeile zuerst nach `SortOrder`, dann die
  übrigen nach `Order`, Modulreihenfolge, Deklaration.
- **Branche:** `HomeEditionStep` (Abschnitt `home`: Liste von Kachel-Ids) setzt die Anordnung 10, 20, … nur, wenn die Firma keine eigene hat
  (sonst `Skip`; seit B-04 weicht die unveränderte Anordnung der bisherigen Branche, eine eigene bleibt als `Keep`); eine Kachel, die kein installiertes Modul meldet, ist `Unavailable`. Die Testbranche `probe` hat dafür `shop.tile` und
  `nothere.tile` und für „wird noch nicht angewendet" jetzt den Abschnitt `tax`.
- **Seite:** `src/MatBiz.Web/Pages/Index.cshtml` (die Seite des Hosts und die Texte `host.Index.*` sind weg), eigener Kopf (`OwnHead`),
  Umschalter `mat-seg` als Links, `mat-grid mat-grid--4`, Partials `Pages/Shared/Home/_TileKpi|_TileChart|_TileList|_TileMeter|_TileTodos`
  und `_TileHead`. Eine breite Kachel ist `mat-col-sm-2` (unter 600 px volle Breite); die Kennzahl steht als `mat-stat` im Körper der Karte,
  damit MatUis Zwei-Spalten-Regel für Kennzahlen auf dem Telefon nicht greift (Vorgabe: untereinander).
- **Diagramm:** MatUi 0.18.1 hat kein `mat-chart`. `HomeViewOptions.MatChart` (Konfiguration `Home:MatChart`, Vorgabe aus) schaltet auf das
  Markup aus U-01 (`figure.mat-chart` mit `table.mat-chart__data`, `data-value`, `data-partial`); sonst Tabelle mit `mat-meter` je Wert.
  Wer `MatUiVersion` auf die Version mit `mat-chart` hebt, setzt die Vorgabe auf an.
- **Beispielmodul:** zwei Kacheln (`sample.notes`, Kennzahl; `sample.latest`, Liste) als Vorlage für Module und damit der E2E-Lauf etwas
  zeigt (`tests/e2e/flows/18-home.mjs`, Bilder `today`, `today-phone`).
- **API:** `GET /api/apps/v1/home?period=` (`HomeApi`), Vertrag `tests/contracts/openapi-v1.json` und `docs/API.md` ergänzt.
- **Für spätere Pakete:** Kacheln der Module (W-05, V-06, V-09, V-10, W-01) melden sich mit `.Tile<T>()` und registrieren ihre Klasse, wenn
  sie interne Typen braucht (Vorlage `MatBiz.Sample/Business/SampleTiles.cs`). Die Leere-Zustand-Verknüpfung zu „Module" sieht nur, wer
  `kernel.modules.manage` hat. Eine Seite, auf der man die Anordnung umstellt, gibt es noch nicht (`IHomeLayout` ist bereit).
