---
id: K-18
title: Startseite „Heute"
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-11, K-13, K-17]
status: in-arbeit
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

- [ ] `HomeTests` (gegen PostgreSQL, mit Testkacheln): `Only_tiles_of_modules_that_are_on_are_loaded`,
      `A_tile_needs_its_permission`, `A_failing_tile_does_not_take_the_page_down`, `Tiles_follow_the_layout_of_the_company_then_their_order`,
      `A_layout_row_of_an_unknown_tile_is_ignored`, `Another_company_has_its_own_layout`.
- [ ] `HomePeriodTests` (reine Tests): Grenzen von Woche (Montag bis Sonntag), Monat, Quartal und Jahr in der Zeitzone der Firma, auch
      über den Jahreswechsel; die Begrüßung wechselt um 11 und um 18 Uhr.
- [ ] Seitentest: `/` zeigt Begrüßung, Umschalter, Kacheln aller vier Arten und die Karte „Zu erledigen" mit Zähler; `?period=year`
      erreicht die Kacheln; ein unbekannter Wert fällt auf `month` zurück.
- [ ] Ohne `mat-chart` zeigt `_TileChart` die Reihen als Tabelle; ein Test prüft beide Wege über einen Schalter im Testaufbau.
- [ ] Ohne Kachel und ohne Punkt erscheint der leere Zustand, kein leeres Raster.
- [ ] `GET /api/apps/v1/home` liefert dieselben Kacheln wie die Seite (Test vergleicht Ids und Reihenfolge), sobald K-16 zusammengeführt ist.
- [ ] Bei 390 px stehen die Kacheln untereinander, Tabellen tragen `data-label`, nichts läuft seitlich über (Bild aus `tests/e2e`).
- [ ] Die Seite hat keine Inline-Styles und keine festen Farben; die CSP des Layouts bleibt unverändert.
- [ ] Texte deutsch und englisch, Architekturtests grün (die Seite kennt nur `IHome` und DTOs), Build ohne Warnung.

## Hinweise

- **`ITile` gehört K-18:** Dieses Paket hängt an K-13 (Verweise, Datensatzarten), K-13 legt keine Kacheln an. Der Ort ist `MatBiz.Kernel`.
- Kacheln laden nacheinander in der Anfrage der Person. Jede Kachel soll mit einer Abfrage auskommen; eine Kachel, die länger als zwei
  Sekunden braucht, gilt als gescheitert (Abbruch über ein eigenes `CancellationToken`). Ein Zwischenspeicher ist bewusst kein Teil
  dieses Pakets.
- Zahlen zum Zeitraum (Umsatz im Monat) rechnet das Modul, nicht die Seite. Die Seite reicht nur `From` und `To` durch.
- Der Vergleich im Diagramm des Mockups (2026 gegen 2025) ist eine zweite Reihe mit `IsComparison = true`; ohne `mat-chart` wird sie
  als zweite Spalte der Tabelle gezeigt.
- Regeln aus MatUi, die hier leicht brechen: Satzschreibung in Titeln, Auswahl im Umschalter als Tönung, keine Karte in einer Karte.
