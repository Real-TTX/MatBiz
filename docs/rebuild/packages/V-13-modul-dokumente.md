---
id: V-13
title: Modul Dokumente
phase: V
lane: server
repo: MatBiz
size: M
depends: [K-15]
status: in-arbeit
---

# V-13 · Modul Dokumente

## Ziel

Das zehnte Kernmodul `documents` (ARCHITECTURE 4.4) entsteht: eine Ablage für Dateien, die zu keinem einzelnen Datensatz gehören
(Verträge, Policen, Nachweise, Schriftverkehr), mit Titel, Art, Schlagwörtern, eigenen Feldern und Versionen. Die Dateien liegen in der
Dateiablage des Kerns (K-15), nicht in einem eigenen Ordner. Wer MatPaper verbindet (C-07), kann das Modul ausschalten; seine Daten
bleiben.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1, 4.2 (Schalten: Daten bleiben), 4.4 (Kernmodul „Dokumente (oder MatPaper
  verbinden)") und 9 (Nachbarn: Dokumente).
- Branch `gen2` (Vorlage, wird übernommen): `src/Modules/MatBiz.Modules.Documents/DocumentsModule.cs` (Rechte, Ereignisse, Menü,
  Datensatzseite), `Data/DocumentsDbContext.cs` (`Document`, `DocumentVersion`, Indizes), `Services/DocumentService.cs` (`CreateAsync`
  mit Titel aus dem Dateinamen, `AddVersionAsync` lehnt denselben Inhalt ab, `UpdateAsync`, `DeleteAsync` weich mit allen Versionen,
  `OpenAsync`, `Payload`), `Services/Providers.cs` (`DocumentTile`, `DocumentSearch`), `Api/DocumentsApi.cs` (Endpunkte, multipart mit
  Feld `file`), `Areas/documents/Pages/` (`Index`, `Upload`, `Details`, `Edit`), Tests `tests/MatBiz.Tests/Integration/DocumentsTests.cs`
  (drei Tests). `DocumentStore.cs` und `DocumentStoreTests.cs` sind schon in K-15 aufgegangen und kommen hier nicht noch einmal.
- Pakete K-15 (`IFiles.SaveAsync(upload, purpose)`, `OpenAsync`, `FileTypes`, Fehlercodes `too_large`, `type_not_allowed`,
  `type_mismatch`, `empty`), K-05 (Manifest, `IModuleApi`), K-10 (`CustomFields(…)`, `Lookup(…)`), K-12 (`ListRequest`, `PageResult`),
  K-13 (`RecordTypeDefinition`, `IRecordSource`), K-16 (`IChangeRecords`, Idempotenz, `id` beim Anlegen nach G15), K-18 (`ITile`).

## Umfang

1. **Modul** `src/Modules/MatBiz.Documents` mit `DocumentsModule : BizModule`: Id `documents`, `Tier.Core`, `Area.Operations`,
   keine `Requires`, Symbol `file-text`. Manifest: drei Rechte, Menü „Dokumente" (`/documents`), „Neu" → „Dokument hochladen",
   Datensatzart `documents.document` (`/documents/Details?id={id}`), eigene Felder für diese Art, Werteliste `documents.kind`, Ereignisse,
   Kachel, Feature `documents`.
2. **Daten** (unten) mit `DocumentsDbContext : BizDbContext` (`internal`), Schema `documents`, erste Migration.
3. **Dienst** `DocumentService` (Port, auf DTOs umgestellt): Die Datei geht über `IFiles.SaveAsync(upload, "document")`; Größe, Endungen
   und Erkennung der Art regelt K-15 (die Einstellungen `files.maxSizeMb` und `files.extensions` gelten auch hier; die Modul-Einstellungen
   `maxSizeMb` und `extensions` aus Generation 2 entfallen). Eine neue Version mit demselben SHA-256 wie die aktuelle wird mit
   `same_content` abgelehnt. Ohne Titel gilt der Dateiname ohne Endung. Löschen ist weich, samt Versionen; die Dateien bleiben.
4. **Lesen für andere:** `IRecordSource` für `documents.document` (Suche über Titel, Dateiname, Beschreibung, Schlagwort; Port von
   `DocumentSearch`), `IChangeRecords` für `GET changes`, Kachel `documents.overview` (Zahl, belegter Platz, neu in 30 Tagen; Port von
   `DocumentTile`).
5. **Seiten** in `src/MatBiz.Web/Areas/documents/Pages/` mit `Layout = "_BizLayout"`: `Index` (Liste aus K-12 mit Suche, Filter Art und
   Schlagwort, Spalten Titel, Art, Datei, Größe, Version, geändert), `Upload` (eigene Seite, `mat-upload`, Felder Titel, Art,
   Schlagwörter, Beschreibung, eigene Felder), `Details` (Fakten, Versionen mit Kommentar, Person und Datum, „Neue Version hochladen",
   „Herunterladen" je Version, Verlauf aus K-14), `Edit` (Beschreibung ändern, Löschen mit Rückfrage). Herunterladen über einen Handler
   der Seite `Details` mit `documents.read`, immer `Content-Disposition: attachment` und `nosniff`.
6. **API** `DocumentsApi : IModuleApi` in `src/MatBiz.Web/Api/documents/`, Vertragstest in `tests/contracts` ergänzt.
7. **Ohne das Modul:** Ausschalten ist eine Entscheidung eines Menschen auf `/Settings/Modules` (K-06); kein Modul nennt `documents` in
   `Requires`. Den Hinweis „Modul Dokumente kannst du ausschalten" auf der Seite der MatPaper-Bindung und die Zeile „Ersetzt das Modul
   Dokumente" auf der Karte „MatPaper" baut C-07 (hängt von diesem Paket ab); hier ändert sich daran nichts.
8. **Demodaten** `DocumentsDemo : IDemoData`: drei Dokumente für Klangwerk (Mietvertrag Außenlager, Versicherungspolice, CE-Konformität
   eines Verstärkers) als kleine Textdateien, eines mit zwei Versionen. Texte `documents.de.json` und `documents.en.json`.

### Daten

| Tabelle (Schema `documents`) | Wichtige Spalten | Regel |
|---|---|---|
| `Document` | `Title` (200), `KindKey` (Werteliste `documents.kind`), `Description`, `Tags` (text[]), `CustomValues` (jsonb), `CurrentVersion`, `FileName` (255), `ContentType` (150), `Size` | Index (`CompanyId`, `Title`); GIN-Index auf `Tags` |
| `DocumentVersion` | `DocumentId`, `Number`, `FileId` (uuid der Datei aus K-15), `FileName`, `ContentType`, `Size`, `Sha256` (64), `Comment` (300) | eindeutig (`DocumentId`, `Number`) unter nicht gelöschten Zeilen; Index (`CompanyId`, `Sha256`) |

Werteliste `documents.kind` mit den Werten aus `DocumentKind` (Generation 2): `contract` Vertrag, `offer` Angebot, `invoice` Rechnung,
`certificate` Nachweis, `correspondence` Schriftverkehr, `image` Bild, `other` Sonstiges (de/en).

### Dienste (Business)

- `DocumentService`: `ListAsync(ListRequest)` → `PageResult<DocumentListItemDto>`, `GetAsync(appId)` → `DocumentDto` (mit Versionen),
  `CreateAsync(DocumentInput, FileUpload, comment)`, `AddVersionAsync(appId, FileUpload, comment)`, `SaveAsync(appId, DocumentInput,
  revision)`, `DeleteAsync(appId)`, `OpenAsync(appId, version?)` → `FileContent?`. Fehler als `BizException` mit Feld.
- DTOs in `src/MatBiz.Contracts/Documents/`: `DocumentDto`, `DocumentListItemDto`, `DocumentVersionDto`, `DocumentInput`,
  `DocumentEventPayload(Id, Title, Kind, FileName, ContentType, Size, Version)` (nie Inhalt oder Speicherschlüssel).

### Schnittstellen

| | |
|---|---|
| Seiten | `/documents`, `/documents/Upload`, `/documents/Details`, `/documents/Edit` |
| API | unter `/api/apps/v1/documents`: `GET /`, `GET {id}`, `GET {id}/versions`, `GET {id}/content?version=`, `POST /` (multipart `file`, `title`, `kind`, `tags`, `description`, optional `id`), `POST {id}/versions`, `PUT {id}` (mit `revision`), `DELETE {id}` |
| Rechte | `documents.read` (Stufe Viewer), `documents.write` (Staff), `documents.delete` (Manager) |
| Ereignisse | `documents.document.created`, `documents.document.changed`, `documents.document.deleted`, `documents.version.added` |
| Erweiterungspunkte | Datensatzart `documents.document`, `IRecordSource`, Kachel `documents.overview`, eigene Felder |

## Nicht im Umfang

- Dateiablage, Erkennung der Art, Anhänge an fremden Datensätzen: K-15. Ablage der Belege in MatPaper: C-07.
- Dokumente mit Datensätzen verknüpfen (Reiter „Dokumente" an Kontakt oder Beleg), Dokumente nach MatPaper übertragen, Volltext und
  Texterkennung: kein Paket (je ein Vorschlag, wenn gebraucht).
- Aufbewahrungsfristen je Dokument und Sperren statt Löschen: S-03 und P-11.
- Seite im Desktop-Client: keine; Einträge ohne Client-Seite öffnen die Web-Seite (D-04).

## Fertig, wenn

- [ ] `DocumentsTests.A_document_is_uploaded_versioned_and_downloaded` (Port) und `…The_same_content_is_not_a_new_version`.
- [ ] `DocumentsTests.Files_a_browser_could_run_are_refused_whatever_the_settings_say` (Port, Fehler kommt aus K-15).
- [ ] `DocumentsTests.Reading_is_not_uploading` (Port: ohne `documents.write` 403) und `…Deleting_needs_its_own_right_and_keeps_the_files`.
- [ ] `DocumentsTests.Another_company_never_sees_a_document_or_its_file`.
- [ ] `DocumentsTests.Switched_off_the_module_answers_404_module_off_and_on_again_everything_is_back`.
- [ ] Suche, `GET changes` und Kachel liefern das neue Dokument; ein Ereignis je Änderung mit der Nutzlast ohne Inhalt.
- [ ] API-Tests für jeden Endpunkt inklusive `409` bei alter `revision` und Wiederholung eines `POST` mit gleicher `id`; Vertragstest grün.
- [ ] Ende zu Ende (Rahmen aus F-06): Dokument hochladen, neue Version, alte Version herunterladen, Modul aus- und einschalten; alle
      Seiten bei 390 px bedienbar.
- [ ] Texte deutsch und englisch, Architekturtests grün (kein `DbContext` in `MatBiz.Web`), Build ohne Warnung.

## Hinweise

- Die Branche Handel (B-01) nennt `documents` nicht in `modules.on`; deshalb zeigt die Seite „Module" dort „9 von 10" wie im Mockup.
  „Eigene Auswahl" (K-22) schaltet es ein.
- Der Satz auf der Bindungsseite und die Zeile der Karte „MatPaper" gehören C-07 (Schritt 7 verweist nur darauf).
- MatPaper ersetzt das Modul nur für Menschen, die dort ablegen. MatBiz kopiert nichts von selbst dorthin und löscht hier nie etwas.
