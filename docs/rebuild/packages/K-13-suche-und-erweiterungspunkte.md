---
id: K-13
title: Suche, Datensatz-Verweise, Erweiterungspunkte
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-11]
status: fertig
---

# K-13 · Suche, Datensatz-Verweise, Erweiterungspunkte

## Ziel

Module kennen einander nicht und müssen trotzdem aufeinander zeigen und sich auf den Seiten der anderen zeigen können. Dieses Paket
liefert dafür die Verträge des Kerns: Datensatzarten mit Verweis und Kurzbeschreibung, die Suche über alle Module, Aktionen und Reiter
auf dem Datensatz eines anderen Moduls und Zusatzfelder an Belegpositionen. Alles gilt nur für eingeschaltete Module und nur mit dem
Recht des Handelnden. Den Vertrag der Kacheln (`ITile`) baut K-18.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 (Suche und Kacheln im Manifest), 4.2, 4.3 Punkt 3 (`IRecordActions`, `IRecordTabs`,
  `ILineExtension`, `ITile`) und 6 (die Suche in der Kopfzeile ist eine Suche, keine Befehlspalette).
- Branch `gen2`: `src/MatBiz.Sdk/Contracts/Contracts.cs` (`ISearchProvider`, `SearchHit`, `IRecordLinks`, `IDashboardTile`),
  `src/MatBiz.Sdk/Modules/Module.cs` (`RecordPageDefinition`, `ModuleBuilder.RecordPage`), `src/MatBiz.Web/Pages/Search.cshtml.cs`
  (je Anbieter 10 Treffer, ab zwei Zeichen, ein Anbieter, der scheitert, wird übergangen), `src/MatBiz.Web/Platform/PlatformCoreModule.cs`
  (Endpunkt `/records`: liest die Id eines Treffers aus seiner Adresse; genau das wird abgelöst), `src/MatBiz.Sdk/Contracts/Media.cs`
  (`IProductStock`, `IProductChannels`: Beiträge eines Moduls zur Seite eines anderen, je Fall ein eigener Vertrag).
- Generation 1, Ordner `Matbiz-old` neben dem Repo (nur lesen): `src/Matbiz.Web/Shared/Actions/IEntityActionProvider.cs`
  (`EntityActionContext`, `EntityAction`: die Idee für `IRecordActions`).
- MatDesign, Stand `origin/dev`: `docs/ADOPTING.md` (Suche mit Vorschlägen `FORM-23`, Kopfzeile `SHELL-20`, `data-search-url`),
  `docs/RAZOR.md` (`<mat-tabs>`, `<mat-tab href active icon>`: Reiter eines Datensatzes sind Seiten).
- Pakete K-05 (Manifest mit `RecordTypeDefinition`), K-11 (Suchfeld in der Kopfzeile), F-02 (`RecordRef`), V-04.

## Umfang

1. **Datensatzarten:** Das Manifest erklärt je Art `RecordTypeDefinition(Type, LabelKey, Icon, HrefTemplate, Permission, ModuleId)`
   (Typ und `RecordType(…)` am `ModuleBuilder` hat K-05 angelegt; dieses Paket bringt das Verhalten), z. B. `contacts.contact` mit
   `/contacts/Details?id={id}`. `{id}` ist die `AppId`. `RecordRef(Type, Id)` liegt in `MatBiz.Contracts/Records/RecordRef.cs` (F-02).
2. **Quelle einer Art:** Das besitzende Modul meldet je Art `IRecordSource` an: `FindAsync(Guid id, ct)` → `RecordSummaryDto?` (Titel,
   Unterzeile, Symbol; `null`, wenn es den Datensatz in der Firma nicht gibt oder das Leserecht fehlt) und
   `SearchAsync(string text, int max, ct)` → Liste von `RecordSummaryDto`. Aus dieser einen Naht speisen sich die globale Suche, die
   Vorschläge für Verweis-Felder (K-10) und die Kopfzeile eines Reiters, den ein anderes Modul beisteuert.
3. **`IRecordLinks`** (Port, in `src/MatBiz.Kernel/Records/`): `HrefOf(RecordRef)` (`null`, wenn die Art unbekannt oder ihr Modul aus
   ist), `FindAsync(RecordRef)`, `Types()`. Dazu die Seite `/Open/{type}/{id}`: leitet auf die Seite des Datensatzes oder antwortet
   404; damit können Benachrichtigungen, Mails und der Desktop-Client auf einen Datensatz zeigen, ohne Adressen der Module zu kennen.
4. **Suche:** `ISearch.SearchAsync(text, perType)` fragt die Quellen aller eingeschalteten Module, für deren Art der Handelnde das
   Leserecht hat, und liefert Gruppen je Art. Unter zwei Zeichen kommt nichts zurück; eine Quelle, die scheitert, wird protokolliert
   und übergangen. `SuggestAsync(text)` liefert höchstens acht Treffer für die Kopfzeile. Seite `/Search` (Feld `q`, Gruppen mit
   Titel der Art, je Treffer Symbol, Titel, Unterzeile, Link; leerer Zustand mit `_MatEmpty`) und der Handler `?handler=Suggest` für
   `data-search-url` am Feld der Kopfzeile (prüfen: Antwortform der Vorschläge in `docs/ADOPTING.md`, Abschnitt zur Suche).
5. **Aktionen und Reiter auf fremden Datensätzen:** `IRecordActions` und `IRecordTabs` (je `string RecordType` und
   `ForAsync(RecordRef record, ct)`). Eine Aktion ist `RecordActionDto(Key, Title, Icon, Href, IsPost, ConfirmText, Tone)`, ein Reiter
   `RecordTabDto(Key, Title, Icon, Href, Count)`. Ein Reiter ist eine Seite im Bereich des beisteuernden Moduls (Reiter sind Seiten,
   kein nachgeladenes Stück). `IRecordContributions.ActionsAsync(record)` und `.TabsAsync(record)` sammeln die Beiträge der
   eingeschalteten Module in der Reihenfolge ihres `Order`; ein Beitrag, der scheitert, fehlt. Jeder Beitrag prüft sein eigenes Recht.
6. **Partials** in `src/MatBiz.Web/Pages/Shared/`: `_RecordActions.cshtml` (Knöpfe für den Kopf einer Detailseite; `IsPost` als
   Formular mit Fälschungsschutz, Rückfrage über `data-confirm`) und `_RecordTabs.cshtml` (`<mat-tabs>` aus den eigenen Reitern des
   Moduls plus den beigesteuerten, der aktive markiert). Die Seite eines beigesteuerten Reiters zeichnet mit `_RecordHead.cshtml`
   Titel und Reiterleiste des Datensatzes, den sie über `IRecordLinks.FindAsync` erfragt; fehlt er, antwortet sie 404.
7. **Zusatzfelder an Belegpositionen:** Vertrag `ILineExtension` in `src/MatBiz.Kernel/Extensions/`: `Id` (`<modul>.<name>`, zugleich
   der Schlüssel, unter dem die Daten an der Position liegen), `AppliesTo(LineScope scope)` (Belegart und „bewegt Ware"),
   `FieldsAsync(LineContext line, ct)` → Felder der Position (Schlüssel, Titel, Art, Wert, Optionen),
   `ValidateAsync(LineContext line, JsonElement? data, LineStage stage, ct)` → bereinigte Daten oder Fehler je Feld, und
   `PrintTextAsync(LineContext line, JsonElement? data, ct)` → Zeile unter dem Positionstext. `LineStage` ist `Draft` oder `Commit`:
   Beim Festschreiben oder Buchen darf eine Erweiterung ablehnen, was sie im Entwurf noch durchlässt. `ILineExtensions.For(scope)`
   liefert die Erweiterungen der eingeschalteten Module. Speichern, Zeichnen im Editor und Druck gehören V-04, V-05 und V-07.
8. API wie unten; Texte `search.de.json`, `search.en.json`, `records.de.json`, `records.en.json` in `src/MatBiz.Web/Resources/Texts/`.

### Dienste (Business)

- `IRecordLinks`: `HrefOf(RecordRef)`, `FindAsync(RecordRef, ct)` → `RecordSummaryDto?`, `Types()` → `RecordTypeDto` der eingeschalteten Module.
- `IRecordSource` (Naht je Art): `RecordType`, `FindAsync(id, ct)`, `SearchAsync(text, max, ct)`.
- `ISearch`: `SearchAsync(text, perType = 10, ct)` → `SearchResultDto(Groups)`, `SuggestAsync(text, ct)`,
  `InTypeAsync(type, text, max, ct)` (für Verweis-Felder).
- `IRecordContributions`: `ActionsAsync(RecordRef, ct)`, `TabsAsync(RecordRef, ct)`.
- `ILineExtensions`: `For(LineScope scope)`; `ValidateAllAsync(line, data, stage, ct)` → Daten je Erweiterung oder Fehler mit dem
  Feldnamen `ext.<Id>.<Schlüssel>`.
- DTOs in `src/MatBiz.Contracts/Records/` (neben `RecordRef` aus F-02) und `src/MatBiz.Contracts/Extensions/`: `RecordTypeDto`, `RecordSummaryDto(Record,
  Title, Subtitle, Icon, Href)`, `SearchGroupDto`, `RecordActionDto`, `RecordTabDto`, `LineScope(DocumentType, MovesGoods)`,
  `LineContext(DocumentType, DocumentId, LineId, ItemId, Quantity)`, `LineFieldDto`, `LineExtensionResult`.
- Dieses Paket legt keine Tabelle an.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Search`, `/Search?handler=Suggest`, `/Open/{type}/{id}`; Partials `_RecordActions`, `_RecordTabs`, `_RecordHead` |
| API | `GET /api/apps/v1/search?q=`, `GET /api/apps/v1/records` (Arten), `GET /api/apps/v1/records/{type}?q=` (Vorschläge), `GET /api/apps/v1/records/{type}/{id}` (Kurzbeschreibung), `GET /api/apps/v1/records/{type}/{id}/actions`, `…/tabs` (als `RecordsApi.Map(RouteGroupBuilder)` in `src/MatBiz.Web/Api/Kernel/RecordsApi.cs`) |
| Rechte | keine eigenen: jede Quelle und jeder Beitrag prüft das Recht seines Moduls. Das Recht `platform.search` aus Generation 2 entfällt |
| Ereignisse | keine |
| Erweiterungspunkte | `IRecordSource`, `IRecordActions`, `IRecordTabs`, `ILineExtension`, Datensatzart im Manifest (`ITile`: K-18) |

## Nicht im Umfang

- Das Suchfeld in der Kopfzeile selbst: K-11 (dieses Paket ergänzt dort nur `data-search-url`).
- Quellen, Aktionen und Reiter der Module: jedes Modulpaket (V-01 und folgende; z. B. „Bestand" am Artikel in W-01).
- Ablage der Zusatzdaten an der Position, Editor, Druck: V-04, V-05, V-07. Der Vertrag `ITile`, die Kacheln und die Seite „Heute":
  K-18 (hängt an diesem Paket).
- Volltextsuche mit eigenem Index, Suche in Anhängen und in eigenen Feldern: kein Paket.
- Anhänge (`IAttachmentAccess`, K-15) und Verlauf (K-14) bleiben eigene Verträge.

## Fertig, wenn

- [x] `SearchTests` (zwei Testmodule mit je einer Quelle): `Search_asks_only_modules_that_are_on_and_types_the_person_may_read`,
      `A_text_shorter_than_two_characters_finds_nothing`, `A_source_that_fails_is_skipped_and_the_rest_answers`.
- [x] `RecordLinkTests`: `The_address_of_a_record_comes_from_its_type`, `A_type_of_a_module_that_is_off_has_no_address`,
      `Open_redirects_to_the_record_or_answers_404`, `A_record_of_another_company_is_not_found`.
- [x] `ContributionTests`: `A_tab_or_action_of_a_module_that_is_off_is_not_shown`, `Contributions_come_in_the_order_of_their_modules`,
      `A_contribution_that_fails_is_left_out`.
- [x] `LineExtensionTests`: `Extensions_apply_by_document_type_and_by_moving_goods`, `Errors_come_back_by_field_name`,
      `An_extension_may_refuse_on_commit_what_it_lets_pass_in_a_draft`.
- [x] Das Beispielmodul `sample` (aus F-02) meldet eine Datensatzart mit Quelle an; ein zweites Testmodul steuert dort einen Reiter und
      eine Aktion bei. Ein Seitentest prüft Reiterleiste, Knopf und die Kopfzeile auf der Seite des beigesteuerten Reiters.
- [x] Die Endpunkte stehen in `tests/contracts`; `GET search` ohne Anmeldung antwortet `401`.
- [x] Ende zu Ende (Rahmen aus F-06): in der Kopfzeile tippen, Vorschlag wählen, Ergebnisseite öffnen; bei 390 px ist die Suche über
      den Symbolknopf erreichbar. Kein Tastenkürzel mit Strg oder Cmd.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Diese Verträge lösen drei Dinge aus den alten Anläufen ab: `IProductStock` und `IProductChannels` (je Fall ein eigener Vertrag im
  SDK), das Ablesen einer Id aus der Adresse eines Suchtreffers und `IEntityActionProvider` mit Bootstrap-Klassen im Vertrag. Ein
  Beitrag nennt Bedeutung (`Tone`), nie CSS-Klassen.
- Wie ein Modul sucht, ist seine Sache (`ILIKE` über wenige Spalten, `SqlLike` aus K-12, wenn vorhanden). Die Suche läuft je Anfrage
  über alle Quellen nacheinander; eine Quelle soll mit einem Index auskommen und höchstens `max` Zeilen lesen.
- `ILineExtension` beantwortet die offenen Fragen aus E-01 und E-02: Es gibt eine Prüfung vor dem Speichern, und mit `LineStage.Commit`
  kann eine Erweiterung das Festschreiben oder Buchen ablehnen. V-04 ruft `ValidateAllAsync` an beiden Stellen.
- `LineContext` ist bewusst schmal. Braucht V-04 mehr (Preis, Einheit, Lagerort), ergänzt es Felder am Record; bestehende bleiben.
- Der Kern (`MatBiz.Kernel`) hat keinen Verweis auf ASP.NET Core: Die Verträge kennen keine `IHtmlContent`, keine `HttpRequest`.

### Umsetzung (K-13)

- **Anmeldung im Manifest statt im Container:** `RecordType(…)` (K-05) plus `RecordSource<T>()`, `RecordTabs<T>()`, `RecordActions<T>()`
  (`Kernel/Records/RecordSeams.cs`) und `LineExtension<T>()` (`Kernel/Extensions/LineExtensions.cs`). Der Kern baut die Klassen je Aufruf
  im Scope (`ActivatorUtilities.GetServiceOrCreateInstance`: registriert ein Modul sie selbst, gilt seine Registrierung) und fragt nur
  Module, die in der Firma an sind, geordnet nach `Order` des Moduls. Eine Quelle gilt für die Art, die ihr Modul erklärt hat
  (`IRecordSource.RecordType`); `ModuleBuilder` und `AddBizModule` sind unverändert.
- **Rechte:** Die Suche und `IRecordLinks.FindAsync` prüfen das Recht der Art (`RecordTypeDefinition.Right`), bevor sie die Quelle fragen;
  die Quelle prüft es noch einmal (Beispiel `NoteSource`). `HrefOf` prüft kein Recht (die Seite tut es).
- **Grenzen** stehen öffentlich in `RecordSearch` (10 je Art, 8 Vorschläge, 2 bis 100 Zeichen, höchstens 50 je Art); die Vorschläge
  der Kopfzeile werden reihum auf die Arten verteilt. `InTypeAsync` gilt auch erst ab zwei Zeichen (der Picker zeigt beim Öffnen nichts).
- **Abweichungen:** `ILineExtension.FieldsAsync(line, data, ct)` bekommt die Daten der Position (sonst gäbe es keinen „Wert");
  `ILineExtensions.ValidateAllAsync(scope, line, data, stage, ct)` bekommt den `LineScope` (`LineContext` kennt „bewegt Ware" nicht);
  Daten nicht zutreffender oder ausgeschalteter Erweiterungen bleiben, wie sie kamen. Eine Erweiterung, die wirft, bricht die Prüfung
  ab (anders als Reiter und Aktionen, die dann fehlen). `RecordSummaryDto.Icon` darf `null` sein (dann das Symbol der Art).
- **Web:** `/Search` (`?handler=Suggest` für `data-search-url`, `?handler=Records&type=` als `data-source-url` des Pickers, MatUi FORM-25);
  die Client-API bekommt der Browser nicht (K-16: nur Schlüssel), darum fragt das Verweis-Feld von K-10 die Seite, nicht
  `/api/apps/v1/records`. Ein Verweis, der ohne Beschriftung kommt, bekommt in `ICustomFields.ValidateAsync` den Titel seines Datensatzes;
  `CustomFields` holt die Adresse über `IRecordLinks`. `RecordView` (`MatBiz.Web/Records`) baut Reiterleiste und Kopf; die eigene Seite
  eines Datensatzes ist im Kopf eines beigesteuerten Reiters der Reiter `record`. Razor schreibt ein `data-`-Attribut auch mit `null`:
  darum hat eine Aktion ohne Rückfrage zwei Zweige.
- **Tests:** `tests/MatBiz.Tests` nutzt jetzt das Razor-SDK, damit ein Testmodul eine Seite haben kann (`Areas/findone/Pages/Tab.cshtml`,
  per `AddApplicationPart` nur in `RecordsFactory`). `tests/contracts/openapi-v1.json` ist mit `MATBIZ_UPDATE_CONTRACTS=1` neu geschrieben
  und danach mit `JSON.stringify(…, null, 2)` in die Form von K-16 gebracht (der Test schreibt Umlaute als `\u…`).
- **Für später:** V-01 und folgende melden je Art `RecordSource<T>()` an und zeichnen auf ihrer Detailseite `_RecordActions` und
  `_RecordTabs` (eigene Reiter zuerst); W-01 „Bestand" am Artikel ist ein `IRecordTabs` mit einer Seite, die `RecordView.HeadAsync` nutzt.
  K-18 (`ITile`) kann `RecordParts` nachbauen oder die Kacheln ebenso im Manifest erklären.
- **Stand bei Abschluss:** alle 570 Tests grün (2 übersprungen wie auf `next`), Build ohne Warnung, Ende zu Ende `13-search.mjs` in 1360 px
  und 390 px grün. Im ganzen Lauf scheitert nur `00-smoke.mjs` an `/api/health` = `degraded` (die Gesundheitsquellen von C-01 melden
  eine frische Demo-Installation als eingeschränkt); das gehört nicht zu K-13.
