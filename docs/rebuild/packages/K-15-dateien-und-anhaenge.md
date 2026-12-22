---
id: K-15
title: Dateien und Anhänge
phase: K
lane: server
repo: MatBiz
size: S
depends: [K-02]
status: fertig
---

# K-15 · Dateien und Anhänge

## Ziel

Der Kern bekommt eine Dateiablage unter `/data/files`, die jedes Modul benutzt, statt eigene Ordner anzulegen: Der Schlüssel einer Datei
entsteht im Server, die Art wird an den Bytes erkannt, die Größe ist begrenzt. Darauf sitzen Anhänge, die an jedem Datensatz hängen können
(Kontakt, Artikel, Beleg). Artikelbilder (V-02), gespeicherte Beleg-PDFs (V-07, V-09) und die Ablage in MatPaper (C-07) bauen darauf auf.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3 (Schichten), 5.1 (Daten, Volume `/data`) und 9 (Dokumente: MatPaper, sonst eigenes Modul).
- Branch `gen2`: `src/Modules/MatBiz.Modules.Documents/Services/DocumentStore.cs` (Schlüssel `{tenant}/{yyyy}/{guid}`, Schreiben über eine
  `.part`-Datei, Abbruch beim Überschreiten der Grenze, SHA-256, Prüfung des Schlüssels gegen ein Muster und gegen den Wurzelordner).
- Branch `gen2`: `src/Modules/MatBiz.Modules.Documents/Services/DocumentService.cs` (`CleanName`, `ContentTypeOf`, `Forbidden`,
  `DefaultExtensions`, Download immer als Anhang) und die Tests `tests/MatBiz.Tests/Platform/DocumentStoreTests.cs`.
- MatBill, Stand `origin/dev`: `src/MatBill/Storage/FileStoreService.cs` (`IFileStore`; der Schlüssel nennt seinen Speicher, `local:2026/10/…`,
  damit ein späterer Wechsel des Speichers keine Datei verliert) und `src/MatBill/Services/BrandingService.cs`, Methode `Sniff` (Art einer
  Datei an ihren ersten Bytes, nie am Namen).

## Umfang

1. **Erkennung der Art** als reine Funktion in `src/MatBiz.Domain/Files/FileTypes.cs`: `FileTypes.Detect(ReadOnlySpan<byte> head, string fileName)`
   liefert `FileKind` (Familie, Inhaltstyp, übliche Endung) oder eine Ablehnung. Erkannt werden an den ersten Bytes: PDF (`%PDF-`), PNG, JPEG,
   GIF, WebP (`RIFF…WEBP`), TIFF, ZIP-Behälter (`PK\x03\x04`: docx, xlsx, pptx, odt, ods, zip, nach Endung unterschieden), OLE-Behälter
   (`D0 CF 11 E0`: msg, doc, xls), XML (`<?xml` oder `<` nach einem BOM) und Text (gültiges UTF-8 ohne Steuerzeichen: txt, csv, eml).
   Regeln: Die Endung muss zur erkannten Familie passen (`type_mismatch`); HTML, SVG, Skripte und Programme sind nie erlaubt, auch nicht
   unter anderer Endung (`MZ`-Kopf, `<html`, `<svg`, `<script` im Anfang des Textes; Liste `Forbidden` aus Generation 2 übernehmen).
2. **Ablage** in `src/MatBiz.Kernel/Files/`: `IFileStore` (`SaveAsync`, `OpenAsync`, `DeleteAsync`, `ExistsAsync`) und `LocalFileStore` als
   Port von `DocumentStore` mit Wurzel `{data}/files`. Schlüssel: `local:{companyId}/{yyyy}/{guid:N}`; der Teil vor dem Doppelpunkt wählt den
   Speicher, der Rest wird gegen `^[0-9]+/[0-9]{4}/[0-9a-f]{32}$` geprüft. Ein Name, den ein Mensch gewählt hat, wird nie Teil eines Pfads.
3. **Daten und Dienste** wie unten, mit Migration im Kontext des Kerns.
4. **Oberfläche:** eine Partial `_Attachments.cshtml` in `src/MatBiz.Web/Pages/Shared/` (Liste mit Name, Größe, Datum, Person; Hochladen
   mit `mat-upload`; Entfernen mit Rückfrage), die Module später als Reiter in ihre Detailseite legen, und die Seiten unter
   `src/MatBiz.Web/Pages/Files/`: `/Files/Attachments` (nimmt das Formular entgegen und leitet auf eine lokale `returnUrl` zurück) und
   `/Files/{id}` (Download). Seiten des Kerns liegen nicht in einer Area.
5. **API** als `FilesApi.Map(RouteGroupBuilder api)` in `src/MatBiz.Web/Api/Kernel/FilesApi.cs` (siehe Hinweise zur Reihenfolge mit K-16).
6. Texte in `src/MatBiz.Web/Resources/Texts/files.de.json` und `files.en.json`; jeder Schlüssel beginnt mit `files.` (Format aus F-02).

### Daten

Schema `kernel`, im `KernelDbContext` aus K-01 (je Entität eine `IEntityTypeConfiguration` in `src/MatBiz.Kernel/Files/`, die Datei des
Kontexts bleibt unberührt), beide Entitäten `internal` und von `CompanyEntity` abgeleitet (`AppId`, `CompanyId`, `Revision`, Audit,
`UpdateState`).

- `StoredFile`: `FileName` (bereinigt, höchstens 255), `ContentType` (aus der Erkennung, nie vom Browser), `Size`, `Sha256` (64 Zeichen, klein),
  `StorageKey` (höchstens 200, eindeutig), `Purpose` (Text: `attachment`, später `image`, `document-pdf` …). Index auf `(CompanyId, Sha256)`.
- `Attachment`: `RecordType` (z. B. `contacts.contact`), `RecordId` (uuid, die `AppId` des Datensatzes), `StoredFileId`, `Note` (höchstens 300),
  `SortOrder`. Index auf `(CompanyId, RecordType, RecordId)`. Kein Fremdschlüssel in das Schema eines Moduls.
- Löschen ist Soft-Delete; die Datei bleibt liegen (Aufbewahrung). Von der Platte entfernt wird nur ein Upload, dessen Zeile nicht
  gespeichert werden konnte.

### Dienste (Business)

DTOs in `src/MatBiz.Contracts/Files/`: `FileDto(Id, FileName, ContentType, Size, Sha256, CreatedAt, CreatedBy)`, `AttachmentDto(Id, File, Note,
SortOrder)`, `FileUpload(FileName, Length, Content)`, `FileContent(Content, FileName, ContentType)`. Der Verweis auf einen Datensatz ist
`RecordRef(Type, Id)` aus `src/MatBiz.Contracts/Records/RecordRef.cs` (F-02, nicht aus `Contracts/Files`); K-13 und K-14 benutzen
denselben Typ. `Type` ist der Name der Datensatzart aus K-01 (`<schema>.<name>`), `Id` die `AppId`.

- `IFiles`: `SaveAsync(FileUpload upload, string purpose, ct)` → `FileDto`, sonst `BizException` mit `Code` `too_large`,
  `type_not_allowed`, `type_mismatch` oder `empty` und dem Feld `file`; `FindAsync(Guid id, ct)`; `OpenAsync(Guid id, ct)` → `FileContent?`.
  Speichert erst die Datei, dann die Zeile; scheitert die Zeile, wird die Datei wieder entfernt.
- `IAttachments`: `ListAsync(RecordRef record, ct)`, `CountAsync(RecordRef record, ct)`, `AddAsync(RecordRef record, FileUpload upload, string? note, ct)`,
  `RemoveAsync(Guid attachmentId, ct)`.
- `IAttachmentAccess` (Naht für Module, in `MatBiz.Kernel`): `string RecordType`, `Task<AttachmentRights> ForAsync(Guid recordId, ct)` mit
  `CanRead`/`CanWrite`. Das Modul, dem die Datensatzart gehört, meldet eine Umsetzung an und prüft darin Existenz und Rechte des Handelnden
  (`IBizHost.Actor`). Gibt es für eine Art keine Umsetzung, lehnt `IAttachments` ab: ohne Antwort des Besitzers kein Zugriff.
- `FileOptions`: `MaxSizeMb` (Standard 20, erlaubt 1 bis 95), `Extensions` (Standard: die Liste `DefaultExtensions` aus Generation 2).
  Die Werte sind die Einstellungen des Kerns `files.maxSizeMb` und `files.extensions` aus K-09, gelesen über `IKernelSettings`; ist K-09
  noch nicht in `next`, gelten die Standards als Konstanten, und K-09 stellt `FileOptions` um.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Files/Attachments` (POST: hinzufügen, entfernen), `/Files/{id}` (Download, immer `Content-Disposition: attachment`, `X-Content-Type-Options: nosniff`) |
| API | `GET /api/apps/v1/attachments?recordType=&recordId=`, `POST /api/apps/v1/attachments?recordType=&recordId=` (multipart, Feld `file`, optional `note`), `DELETE /api/apps/v1/attachments/{id}`, `GET /api/apps/v1/files/{id}`, `GET /api/apps/v1/files/{id}/content` |
| Rechte | keine eigenen: es gelten die Rechte des Datensatzes über `IAttachmentAccess` |
| Ereignisse | `kernel.attachment.added`, `kernel.attachment.removed` (veröffentlicht über `Publish` des Kontexts; Nutzlast: Anhang, Datensatz, Dateiname, Größe, nie Inhalt oder Speicherschlüssel) |
| Einstellungen | `files.maxSizeMb`, `files.extensions` (Einstellungen des Kerns, erklärt in K-09) |
| Erweiterungspunkte | `IAttachmentAccess` (Module), `IFileStore` (weitere Speicher) |

## Nicht im Umfang

- Modul „Dokumente" (`documents`: Versionen, Arten, Schlagwörter, eigene Liste): V-13; hier entsteht nur die Grundlage.
- Ablage in MatPaper (C-07). MatDrive als Speicher kommt erst in Frage, wenn die Plattform eine Fähigkeit für Dateien kennt; die Naht dafür
  ist `IFileStore` mit dem Präfix im Schlüssel.
- Artikelbilder und Vorschaubilder (V-02), gespeicherte PDF und XML der Belege (V-07, V-08, V-09); das Logo der Firma bleibt in
  `kernel.CompanyLogo` (K-02).
- Sicherung und Wiederherstellung des Ordners `/data/files` (K-19); Einstellungen in der Oberfläche (K-09).
- Reiter „Anhänge" in den Detailseiten der Module (jeweils das Modulpaket, z. B. V-01) und der Eingangsordner des Desktop-Clients (D-08).
- Speicher auf dem NAS, Virenprüfung, Texterkennung.

## Fertig, wenn

- [x] `FileStoreTests` (Port von `DocumentStoreTests`): `A_file_is_stored_under_a_made_up_key_with_its_hash`,
      `A_file_beyond_the_limit_leaves_nothing_behind`, `A_key_that_is_not_one_of_the_store_is_refused`,
      `File_names_lose_their_folders_and_bad_characters`.
- [x] `FileTypesTests` (in den Domain-Tests): je erkannter Familie ein Fall; `A_program_renamed_to_pdf_is_refused`,
      `Html_or_svg_is_refused_under_any_name`, `The_content_type_comes_from_the_bytes_not_from_the_browser`.
- [x] `AttachmentTests` (gegen PostgreSQL): anhängen, auflisten, herunterladen, entfernen über einen Testbesitzer von `IAttachmentAccess`;
      `Without_an_owner_of_the_record_type_nothing_is_readable`; `Another_company_never_sees_the_file`; die Zeile ist weg, die Datei liegt noch.
- [x] Eine zu große Datei antwortet in der Seite mit einer Meldung am Feld und in der API mit `413` und `code: too_large`; es bleibt keine
      `.part`-Datei zurück.
- [x] Der Download kommt immer als Anhang mit `nosniff`, der Dateiname ist bereinigt; ein Test prüft beide Kopfzeilen.
- [x] Alle Dateien liegen unter `{data}/files`; ein Test stellt sicher, dass kein Dienst dieses Pakets außerhalb davon schreibt.
- [x] Die Partial `_Attachments` ist bei 390 px bedienbar (Tabelle mit `data-label`, Knöpfe erreichbar).
- [x] Texte deutsch und englisch, Architekturtests grün (keine Entität und kein `DbContext` in `MatBiz.Web`), Build ohne Warnung.

## Hinweise

- **Reihenfolge mit K-16:** Die Gruppe `/api/apps/v1` mit Token-Prüfung und Fehlerform baut K-16. Ist K-16 schon zusammengeführt, wird
  `FilesApi.Map` dort eingehängt und bekommt einen API-Test. Wenn nicht, liefert dieses Paket die Methode und die Diensttests; K-16 hängt
  alle Dateien unter `src/MatBiz.Web/Api/Kernel/` ein und prüft sie in seiner Liste „Fertig, wenn".
- `IAttachmentAccess` hält den Kern frei von Wissen über Module. Die Alternative, das Leserecht aus dem Manifest zu lesen (K-05), wäre eine
  zusätzliche Voraussetzung; ein Modul braucht ohnehin die Prüfung, ob der Datensatz in der Firma existiert.
- Der Inhaltstyp, den der Browser mitschickt, wird nie gespeichert. Beim Erkennen reichen die ersten 4 KiB; der Strom wird danach von vorn
  in die Ablage geschrieben (den gelesenen Anfang puffern, nicht zurückspulen).
- Größen über 95 MB bleiben gesperrt, weil die Grenze des Webservers für Anfragen darunter liegen soll (Wert aus Generation 2 übernommen).
- Zwei gleiche Dateien (gleicher SHA-256) werden zweimal gespeichert; Zusammenlegen ist bewusst kein Ziel dieses Pakets.

## Umsetzung (Stand Abschluss)

- **Domain** (`MatBiz.Domain` 0.3.0): `Files/FileTypes.cs` mit `FileTypes.Detect`, `FileKind`, `FileDetection` (`Code`: `empty`,
  `type_not_allowed`, `type_mismatch`), `FileFamily`, `Forbidden`, `DefaultExtensions` und `FileNames.Clean` (Port von `CleanName`, fester
  Zeichensatz statt `Path.GetInvalidFileNameChars`, damit Windows und Linux gleich bereinigen; höchstens 255 Zeichen, das Ende bleibt;
  leer → `datei`). Text heißt gültiges UTF-8: eine CSV in Windows-1252 wird abgelehnt (`type_not_allowed`). Markup (`<html`, `<svg`,
  `<script`, `<!doctype html`, `<body`, `<iframe`, `<?php`, XHTML-/SVG-Namensraum) wird in XML im ganzen Kopf, in Text nur in den ersten
  256 Zeichen gesucht (eine `.eml` mit HTML-Teil bleibt erlaubt). Programme: `MZ`, ELF, Mach-O, `#!`. `rtf` gehört zur Familie Text.
- **Contracts** (0.5.0): `Files/FileDto.cs` mit `FileDto`, `AttachmentDto`, `FileUpload`, `FileContent`, `AttachmentEvents`,
  `AttachmentEvent(Attachment, Record, File, FileName, Size)`.
- **Kern** (`src/MatBiz.Kernel/Files/`): `IFileStore` hat zusätzlich `Scheme`; `SaveAsync(companyId, content, maxBytes)` liefert
  `SavedFile(Key, Size, Sha256)` oder null (zu groß). `LocalFileStore` unter `{IBizHost.DataDirectory}/files`. `FileOptions` (Name wie
  im Paket; kollidiert mit `System.IO.FileOptions`, außerhalb des Namensraums per Alias nutzen) mit `MaxSizeMb`, `Extensions`, `Allowed`,
  `Accept`, `RequestLimitBytes` (100 MB) und `Parse` für K-09. Entitäten `StoredFile` (zusätzlich `CreatedByName`: der Name der Person für
  „Person" in der Liste und `FileDto.CreatedBy`, wie im Audit-Log so, wie er damals war; `StorageKey` ist `[NoAudit]`) und `Attachment`
  (ein `IAuditChild` seines Datensatzes: Anhängen und Entfernen stehen im Verlauf des Datensatzes), Migration `Files`.
- `IAttachments` hat über das Paket hinaus `RightsAsync(record)` (für die Partial) sowie `FileAsync(fileId)`/`OpenFileAsync(fileId)`: der
  Download über `/Files/{id}` und die API geht nur, wenn die Datei an einem Datensatz hängt, den der Handelnde lesen darf. `IFiles.FindAsync`
  und `OpenAsync` prüfen nur die Firma; ein Modul, das eigene Dateien ablegt (V-02, V-07), prüft seine Rechte selbst.
  Fehlercodes: `no_company`, `forbidden` (auch: kein Besitzer der Art), `not_found`, am Feld `file` die vier Codes, am Feld `note` `too_long`.
- Module melden ihren Besitzer mit `services.AddAttachmentAccess<T>()` an (scoped).
- **Web:** Partial `_Attachments` (Modell `MatBiz.Web.Files.AttachmentsView`, `AttachmentsView.LoadAsync(attachments, options, record,
  returnUrl)`), Seite `/Files/Attachments` (GET zeigt die Anhänge eines Datensatzes auf eigener Seite, POST fügt hinzu, `?handler=Remove`
  entfernt, Rücksprung nur auf lokale Adressen, sonst `/`), `/Files/{id}` (Download), `FileDownload` (Kopfzeilen für Seite und API:
  `attachment` mit bereinigtem Namen, `nosniff`, `CSP sandbox`, `no-store`), `FilesApi.Map` (nicht eingehängt, K-16; die Tests hängen
  sie über einen `IStartupFilter` ein, `FilesFactory`). Seite und `FilesApi` heben die Grenze des Servers für die Anfrage auf 100 MB.
- 390 px: einmalig mit Playwrights Headless-Shell gegen die Test-App über Kestrel geprüft (390 px dunkel, 1360 px hell): Karten mit
  Beschriftung, kein waagrechtes Scrollen, Entfernen-Knopf erreichbar und fragt nach, Hochladen sichtbar; im Test prüft
  `The_pages_and_the_api_add_and_remove_and_go_back_only_to_local_addresses` das `data-label` jeder Zelle.
