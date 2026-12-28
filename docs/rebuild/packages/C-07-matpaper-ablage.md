---
id: C-07
title: Ablage in MatPaper
phase: C
lane: server
repo: MatBiz
size: M
depends: [K-09, K-15, V-09, V-13, C-04]
status: fertig
---

# C-07 · Ablage in MatPaper

## Ziel

Wer MatPaper betreibt, verbindet es unter „Verbindungen" mit Adresse und Schlüssel. Danach legt MatBiz jede ausgestellte Rechnung und
Gutschrift (PDF und E-Rechnung) als Kopie in MatPaper ab und holt Belege, die dort für MatBiz markiert sind, in eine eigene Liste. Die
Bindung ist freiwillig und von Hand eintragbar; ohne sie fehlt nichts. Das Paket schreibt außerdem den Vorschlag einer Plattform-Fähigkeit
auf, damit ein Broker die Bindung später ohne getippten Schlüssel herstellen kann.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.3, 5.2 (festgeschriebene Belege behalten PDF und XML) und 9; Mockup
  `docs/rebuild/mockups/07-verbindungen.html` (Karte MatPaper); `docs/rebuild/research/08-nachbar-apps.md`, Abschnitte 2 und 3.
- Repo `MatPaper`, Stand `origin/dev`: `docs/API.md`, Abschnitte „Keys" (`GET /api/v1/me`, `features`, `canWrite`), „Adding a document"
  (`POST /api/v1/documents`, multipart, Antwort mit `status` `created`, `duplicate`, `blocked`, `nostorage`), „Documents" (Filter `tag`,
  `type`, `changedSince`, Feld `invoice`), „Other endpoints" (`GET /documents/{id}/file`), „Keeping a copy in step" (zweites Rezept).
- Repo `MatBill`, Stand `origin/dev` (Vorlage, wird übernommen): `src/MatBill/Services/Paper/PaperClient.cs` (`IPaperSource`,
  `PaperDocument`, `PaperInvoice`, `PaperMe`, `PaperException`), `Services/Paper/PaperSyncService.cs` (`RunAsync`, `Version`,
  `PaperScheduler`), `Pages/Admin/Paper.cshtml(.cs)`, Tests `tests/MatBill.Tests/Integration/PaperSyncTests.cs` (fünf Tests).
- Repo `MatDesign`, Stand `origin/dev`: `docs/PLATFORM.md`, Abschnitt „Capabilities" (was eine Schlüssel-Fähigkeit ist: Variablen
  `MAT_<CAPABILITY>_URL`, `_INTERNAL_URL`, `_KEY`, Endpunkte unter `/api/provides/<capability>/`).
- Pakete K-15 (`IFiles`, `FileDto`), V-07 und V-08 (`IDocumentOutput.PdfAsync`, `XmlAsync`, `ArtifactsAsync`), V-09 (Ereignisse
  `invoicing.invoice.issued`, `invoicing.creditNote.issued`, Nutzlast `InvoiceEvent`), K-07 (Handler, Outbox), K-09 (Einstellungen und
  Geheimnisse), C-04 (`IConnectionCard`).

## Umfang

1. **Client.** `PaperClient` und `IPaperArchive` nach `src/MatBiz.Kernel/Archive/` (Port von `PaperClient`/`IPaperSource`, erweitert um
   das Hochladen): `MeAsync()`, `UploadAsync(PaperUpload)`, `DocumentsAsync(tags, type, changedSince)`, `FileAsync(id)`. Benannter
   `HttpClient` `MatBiz.Paper`, Kopfzeile `Authorization: Bearer mp_…`, Listen in Seiten zu 500, ein Fehler von MatPaper
   (`{"errors": {feld: meldung}}`) beendet den Lauf mit dessen Meldung. Der Schlüssel erscheint in keinem Log.
2. **Bindung von Hand.** Seite `/Settings/Connections/MatPaper` (eigene Seite, kein Dialog, in `src/MatBiz.Web/Pages/Settings/Connections/`): Adresse, Schlüssel (Geheimnis, nach dem
   Speichern nur „gesetzt"), „Prüfen" ruft `GET /api/v1/me` und zeigt Person und Schlüsselnamen; ein Schlüssel ohne Schreibrecht
   (`canWrite: false`) wird angenommen, aber die Ablage bleibt aus und die Seite sagt warum. „Trennen" löscht Adresse und Schlüssel, die
   Dokumente in MatPaper bleiben. Nach einem erfolgreichen „Prüfen" steht auf der Seite „Dokumente können jetzt in MatPaper liegen.
   Das Modul Dokumente kannst du ausschalten; seine Dateien bleiben." mit Verweis auf `/Settings/Modules` (Modul aus V-13). Karte
   „MatPaper" über `IConnectionCard` aus C-04; ihre dritte Zeile heißt „Ersetzt das Modul Dokumente".
3. **Ablegen.** Ein Handler des Kerns auf `invoicing.invoice.issued` und `invoicing.creditNote.issued`, angemeldet im Manifest `kernel`
   des Kerns (`On<ArchiveOnIssued>(eventType)`, Typen aus K-05, Zustellung K-07), legt je Beleg einen Auftrag `kernel.ArchiveJob` an. Der
   Auftrag ist die Idempotenz: eindeutig je Beleg und Art, ein zweites Ereignis ändert nichts.
4. **Zusteller.** Ein Hintergrunddienst arbeitet offene Aufträge ab: Datei über `IDocumentOutput` holen (die abgelegten Bytes, nie neu
   gezeichnet), `POST /api/v1/documents` mit `file`, `title` („Rechnung RE-2026-0042 · Klangwerk Kundenname"), `correspondent` (Name des
   Kontakts), `type` und `tag` aus den Einstellungen, `storageLocation`, `isCommon`, `createNames=true`. Abgelegt wird bei ZUGFeRD die
   PDF (sie trägt das XML in sich), bei XRechnung XML **und** PDF als zwei Dokumente. `created` und `duplicate` schließen den Auftrag mit
   der Id aus MatPaper; `blocked` und `nostorage` enden als Fehler mit Satz; ein Netzfehler wird mit wachsendem Abstand bis zu zehnmal
   versucht. Der Beleg zeigt in seinem Verlauf „In MatPaper abgelegt" (`IAuditLog.WriteAsync("archive.filed", record, summary)`, K-14).
5. **Nachholen.** Knopf „Bisherige Belege ablegen" auf der Seite der Bindung: legt Aufträge für alle festgeschriebenen Rechnungen und
   Gutschriften eines Zeitraums an (`IInvoiceReader.IssuedAsync`), die noch keinen erledigten Auftrag haben.
6. **Belege holen.** `PaperReceiptService.PullAsync()` nach `PaperSyncService.RunAsync`: alle Dokumente mit dem eingestellten
   Schlagwort (und optional der Art), nur bestätigte; eine neue Id wird geholt (`GET /documents/{id}/file`), über `IFiles.SaveAsync`
   mit dem Zweck `receipt` abgelegt und als `kernel.PaperReceipt` mit den Fakten aus `invoice` (Nummer, Netto, Steuer, Brutto, Währung,
   Fälligkeit, IBAN und USt-IdNr. des Verkäufers) gemerkt. Eine bekannte Id mit neuerem `modified` wird als „geändert" markiert, eine
   fehlende als „in MatPaper nicht mehr da"; gelöscht wird nie. Ein Lauf, der die Liste nicht vollständig lesen kann, ändert nichts.
   Zeitplan nach `paper.pullHours` (0 = nur per Knopf), Muster `PaperScheduler`.
7. **Liste „Belege aus MatPaper"** (`/Settings/Connections/MatPaper/Receipts`, Baukasten aus K-12): Titel, Korrespondent, Datum, Betrag,
   Zustand; Aktionen „Datei öffnen", „Erledigt", „Zurückstellen". Die Aktion „Als Eingangsrechnung erfassen" erscheint, wenn ein Modul
   den Vertrag `IReceiptTaker` (`MatBiz.Contracts/Archive`: `CanTake`, `TakeAsync(fileId, facts)` → Verweis auf den Entwurf) umsetzt.
   Das Modul `purchasing` setzt ihn in diesem Paket um, wenn W-04 fertig ist (drei Zeilen über `IncomingInvoiceService.ImportAsync`);
   sonst bleibt der Vertrag leer und die Umsetzung wird als Vorschlag notiert.
8. **Vorschlag der Fähigkeit.** Datei `docs/proposals/capability-documents-archive.md` im Repo MatBiz: Name `documents.archive`,
   Version 1, Schlüssel-Fähigkeit (`MAT_DOCUMENTS_ARCHIVE_URL`, `_INTERNAL_URL`, `_KEY`), Anbieter MatPaper, was eine Bindung ist (ein
   Schlüssel mit Schreibrecht für den Verbraucher), welche Aufrufe sie deckt (ablegen, markierte Dokumente lesen, Datei holen) und was
   in MatPaper und MatPlatform dafür zu tun wäre. Nichts davon wird in MatDesign oder MatPaper geändert.
9. Texte `Resources/Texts/archive.de.json` und `.en.json`; Tests mit einem `FakePaper` (`HttpMessageHandler` für `MatBiz.Paper`).

### Daten

Schema `kernel`, beide Entitäten `internal`, Spalten nach ARCHITECTURE 5.1.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `ArchiveJob` | `DocumentId` (uuid), `DocumentType`, `Number`, `Artifact` (Pdf, Xml), `Status` (Pending, Done, Failed), `Attempts`, `NextAttempt`, `RemoteId`, `RemoteStatus`, `Error` | eindeutig (`CompanyId`, `DocumentId`, `Artifact`) |
| `PaperReceipt` | `RemoteId`, `RemoteModified`, `Title`, `Correspondent`, `DocumentDate`, `FileId`, `ContentHash`, `Facts` (jsonb), `Status` (New, Taken, Done, Postponed, Changed, Gone), `TakenRecord` | eindeutig (`CompanyId`, `RemoteId`) |

### Dienste (Business)

- `PaperConnectionService`: `StatusAsync()`, `SaveAsync(PaperConnectionInput)`, `CheckAsync()`, `DisconnectAsync()`.
- `ArchiveService`: `JobsAsync(ArchiveJobQuery)`, `RetryAsync(jobId)`, `BackfillAsync(from, to)`, `RunDueAsync()`.
- `PaperReceiptService`: `ListAsync(ReceiptQuery)`, `PullAsync()`, `OpenFileAsync(id)`, `SetStatusAsync(id, status)`, `TakeAsync(id)`.
- DTOs in `MatBiz.Contracts/Archive`: `PaperConnectionDto`, `ArchiveJobDto`, `PaperReceiptDto`, `ReceiptFactsDto`, `PullResultDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Settings/Connections/MatPaper`, `/Settings/Connections/MatPaper/Jobs`, `/Settings/Connections/MatPaper/Receipts` |
| API | unter `/api/apps/v1/archive`: `GET status`, `GET jobs`, `POST jobs/{id}/retry`, `GET receipts`, `GET receipts/{id}/file`, `POST receipts/pull`, `PUT receipts/{id}/status`, `POST receipts/{id}/take` |
| Rechte | `kernel.connections.manage` (Bindung je Firma), `kernel.archive.read`, `kernel.archive.manage` (Konstanten in `KernelRights`, Form nach K-04: klein, `modul.recht`, ohne Bindestrich) |
| Ereignisse | behandelt `invoicing.invoice.issued`, `invoicing.creditNote.issued`; veröffentlicht `kernel.archive.filed`, `kernel.archive.receipt.received` |
| Einstellungen | je Firma: `paper.url`, `paper.key` (Geheimnis), `paper.file` (an), `paper.type` („Rechnung"), `paper.tag` („MatBiz"), `paper.storageLocation`, `paper.common` (aus), `paper.pullTag` („MatBiz"), `paper.pullType`, `paper.pullHours` (0) |
| Erweiterungspunkte | `IPaperArchive`, `IReceiptTaker`, `IConnectionCard` „MatPaper" |

## Nicht im Umfang

- Die eigene Ablage von PDF und XML am Beleg: V-07, V-08, V-09. Sie bleibt das Archiv; MatPaper bekommt eine Kopie.
- Eingangsrechnungen erfassen und prüfen: W-04. Erkennung über MatAi: C-06. Eingangsordner am Desktop: D-08.
- Angebote, Aufträge, Lieferscheine und Bestellungen ablegen: erst, wenn der Belegkern ein gemeinsames Ereignis „ausgestellt" hat
  (prüfen in V-04); dann genügt ein Eintrag in der Liste der Belegarten, bis dahin `status: vorschlag`.
- Das Kernmodul „Dokumente" (`documents`) selbst: V-13 (Abhängigkeit dieses Pakets); hier nur der Hinweis und die Zeile der Karte
  (Schritt 2). Ausschalten bleibt eine Entscheidung eines Menschen auf `/Settings/Modules`. MatDrive als Speicher: wartet auf eine Fähigkeit der Plattform (K-15).
- Geräte-Anmeldung bei MatPaper (`device/start`) statt Schlüssel und die Fähigkeit in PLATFORM.md selbst: Sache von MatDesign und MatPaper.

## Fertig, wenn

- [x] Test `An_issued_invoice_is_filed_once_with_title_correspondent_type_and_tag`: der Fake sieht genau einen Upload je Artefakt; ein
      zweimal zugestelltes Ereignis und ein `duplicate` von MatPaper legen nichts doppelt ab.
- [x] Test `A_zugferd_invoice_files_the_pdf_and_an_xrechnung_files_xml_and_pdf`; die Bytes sind die abgelegten (gleicher Hash wie
      `ArtifactsAsync`).
- [x] Test `MatPaper_down_keeps_the_job_and_tries_again_and_the_invoice_is_issued_anyway` (Ausstellen hängt nie an MatPaper).
- [x] Test `A_read_only_key_connects_but_files_nothing_and_says_so` und `The_key_is_never_shown_logged_or_answered`.
- [x] Übernommen aus MatBill (`PaperSyncTests`), auf `PaperReceipt` umgeschrieben: `A_new_document_becomes_a_receipt_with_its_file_once`,
      `A_change_marks_the_receipt_again`, `A_document_that_loses_its_tag_is_marked_gone_and_nothing_is_deleted`,
      `A_run_that_cannot_read_the_list_changes_nothing`, `The_settings_page_shows_and_saves_the_connection`.
- [x] Test `Without_a_binding_no_handler_runs_no_page_links_and_the_api_says_not_connected` (`409`, `code` `archive_not_connected`);
      Vertragstest: die Endpunkte unter `/api/apps/v1/archive` stehen in `tests/contracts`.
- [x] Ende zu Ende (Playwright, Rahmen aus F-06, gegen einen kleinen Fake-Dienst des Testrahmens): Bindung eintragen, „Prüfen", Rechnung
      ausstellen, der Auftrag steht auf „abgelegt"; die Seiten sind bei 390 px bedienbar.
- [x] `docs/proposals/capability-documents-archive.md` liegt vor. Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- MatPaper kennt kein Überspringen seines Eingangs: Jeder Upload landet dort im Eingang der Person, der der Schlüssel gehört, und wird
  von ihr bestätigt. Deshalb empfiehlt die Seite einen eigenen Benutzer „MatBiz" in MatPaper und `paper.common`, wenn alle die Belege
  sehen sollen. Dokumentarten legt in MatPaper nur ein Administrator an; fehlt die Art, meldet MatPaper `403` oder `400`, und der Auftrag
  sagt das im Wortlaut. Ein Schlüssel wirkt als eine Person; MatBiz hält ihn je Firma.
- Im Mockup steht auf der Karte „Ersetzt das Modul Dokumente"; so heißt die Zeile auch hier (V-13 liefert das Modul). Ersetzt wird nur
  für Menschen, die in MatPaper ablegen: Anhänge (K-15) und die Dateien der Belege bleiben in MatBiz, MatBiz schaltet nichts von selbst aus.
- Rechtliches: Nach Bericht 09 ist bei einer E-Rechnung das XML der aufzubewahrende Beleg. Die Aufbewahrung erfüllt MatBiz selbst
  (Festschreibung, S-03); eine Kopie in MatPaper ändert daran nichts und wird nirgends als Archiv im rechtlichen Sinn bezeichnet.
- Wörter: `Matthix.Apps/docs/CONNECTIONS.md` führt „Ablage" nicht mehr als Namen für einen Ort. In der Oberfläche steht das Verb
  („In MatPaper ablegen", „abgelegt"), die Karte heißt „MatPaper", die Knöpfe „Verbinden", „Prüfen", „Trennen".

## Umsetzung

**Verbindung.** Je Firma, Recht `kernel.connections.manage`; die Karte zeigt die Firma, in der der Administrator gerade arbeitet, und dieselbe Seite steht für alle mit dem Recht
unter den Einstellungen der Firma. Adresse und Schlüssel werden aus einem Lesevorgang genommen, ein Schlüssel trifft also nie eine andere Adresse. Eine andere Adresse verlangt den
Schlüssel neu; einer Umleitung folgt der Client nicht. „Prüfen" merkt sich Person, Schlüsselname, Schreibrecht, Dokumentarten und Speicherorte; eine neue Adresse oder ein neuer
Schlüssel vergisst das und versucht wartende und an der Verbindung gescheiterte Aufträge gleich, auch was der alte Schlüssel nicht durfte; eine andere Dokumentart nur Letzteres. `AddConnectionCheck(id, perCompany: true)` hält das Ergebnis einer Prüfung je Firma.
`FormCompanyGuard.WithCompany` nimmt die Seiten von MatPaper von der Regel aus, dass Verbindungen zu keiner Firma gehören.

**Einmal ablegen.** Ein Auftrag je Beleg und Datei (eindeutig in der Datenbank). Ein Arbeiter nimmt ihn in einem Befehl für zehn Minuten an sich (`LeaseUntil`), ein Upload dauert
höchstens drei. Ging die Antwort verloren oder starb der Prozess, schickt der nächste Versuch dieselben Bytes; MatPaper erkennt sie am Hash und nennt die Nummer (`duplicate`).
Modul aus, Verbindung getrennt, Ablegen aus: Der Auftrag wartet, ohne dass ein Versuch zählt. Was vorübergehen kann, wird zehnmal mit wachsender Pause versucht; was MatPaper mit
eigenen Worten ablehnt, endet gleich mit diesen Worten. Vor dem Senden wird der Hash der abgelegten Datei nachgerechnet. Weckt jemand einen Auftrag, während seine Datei
unterwegs ist, zählt ein Erfolg, ein Fehler nicht mehr.

**Eine MatPaper, die hängt.** Firmen laufen nebeneinander (höchstens vier). Je Firma und Durchgang gibt es fünf Minuten für die Dateien, geprüft zwischen zwei Dateien
(`PaperPatience`). Schluss ist sofort bei abgelehntem Schlüssel, Zertifikat und zu vielen Anfragen, sonst nach drei Fehlern hintereinander. Der nächste Durchgang macht weiter:
Beim Ablegen rückt nach hinten, was scheiterte, beim Holen kommen gescheiterte Dokumente zuletzt, das am längsten wartende zuerst (nur im Speicher). Ein Lauf, der früher aufhört,
markiert nichts als „nicht mehr da" und wird automatisch nach höchstens einer Stunde wiederholt; ebenso einer, in dem eine Datei zum ersten Mal scheiterte (`Again`). Für eine ausgeschaltete Firma geht hinaus, was wartet; geholt wird nichts.

**Belege holen.** Erst die ganze Liste, dann die Dateien; passt die Liste nicht zusammen, wird sie noch einmal gelesen, danach ändert der Lauf nichts. Was MatBiz selbst abgelegt hat,
trägt dasselbe Schlagwort und kommt nie als Beleg zurück: Nummer (wenn der Hash passt oder einer fehlt) oder Hash, auch von anderen Firmen dieser MatBiz an derselben Adresse
(`OwnAsync` liest dafür nur Nummern und Hashes). Bekam die MatPaper eine neue Adresse, zählt ein alter Auftrag nur mit Nummer und Hash zusammen und nur, wenn seine Firma jetzt mit
der neuen verbunden ist. Von einer XRechnung kommt das XML, denn die Datei in MatPaper ist nur ein Bild davon; fehlt es dort, sagt der Lauf das und
versucht es weiter, das Bild kommt nie an seiner Stelle. Was MatPaper noch nicht gelesen hat (kein Hash, `queued` oder `running`), nimmt erst ein späterer Lauf. „Geändert" wird
ein Beleg nur, wenn schon entschieden war und sich Datei oder Fakten geändert haben; nur ein neuer Titel wird still übernommen. Ein anderer Hash unter derselben Nummer ist ein anderes Dokument (MatPaper
tauscht keine Datei aus): immer „Geändert", und der Verweis auf die Eingangsrechnung fällt weg. „Nicht mehr da" merkt sich den Zustand davor.
Erfasstes lässt sich wieder öffnen und noch einmal erfassen; wird der Entwurf gelöscht, wartet der Beleg wieder (`ReceiptOnDeleted`).

**Abweichungen vom Text oben.**

- `PaperReceipt` ist eindeutig je `CompanyId`, `Server`, `RemoteId`: Eine andere MatPaper zählt von vorn. Dieselbe MatPaper unter neuer Adresse behält ihre Belege (Nummer und Hash gleich).
- Kein `changedSince`: Nur die ganze Liste sagt, was nicht mehr da ist.
- „Bisherige Belege ablegen" hat eine kleine eigene Seite (`…/MatPaper/Backfill`) für den Zeitraum, höchstens ein Jahr auf einmal.
- Der Test-MatPaper ist ein kleiner Webserver im Testprozess statt eines `HttpMessageHandler`: So gelten auch die Regeln des echten Clients (Umleitung, Zeit, Größe).
- `purchasing` setzt `IReceiptTaker` um (`ReceiptTaker`, über `IncomingInvoiceService.ImportAsync`). Die Fakten aus MatPaper gehen nicht in den Entwurf, der eigene Leser entscheidet.
- „Jetzt holen" bleibt auch über der leeren Liste oben an der Seite: Es ist eine Aktion, und die leere Liste kann nur einen Link anbieten.
- Fehlt die Dokumentart und ist der Schlüssel nicht der eines Administrators, sagt das die Seite schon nach „Prüfen".

**Geprüft.** 51 Tests unter `tests/MatBiz.Tests/Archive`, Architektur, Verträge und die berührten Seiten grün, Seitenablauf `86-matpaper` in beiden Breiten. Gegenprobe: ohne Belegung
eines Auftrags, ohne Nachrechnen des Hashes, mit Umleitung, ohne Blick auf die Verbindung während des Laufs und ohne den Hash der eigenen Dateien fällt jeweils der zugehörige Test.

**Nach der Durchsicht (28.12.2026).** 19 Befunde behoben, dazu `PaperTroubleTests` und neue Tests in `PaperReceiptTests`. Der Test-MatPaper kann jetzt auch, was die echte
kann: Dokumente ohne Hash, verlorenes XML, Nummern, die noch einmal vergeben werden, und ihre eigenen Sätze.
Ein zweiter Blick fand drei weitere Punkte (neue Adresse einer geteilten MatPaper, Reihenfolge gescheiterter Dateien, Pause nach einem kurzen Ausfall), ebenfalls behoben.
Gegenprobe: Jede Regel wurde einzeln oder in Runden aus dem Code genommen, der zugehörige Test fiel.

**Bleibt so.** Stellt Firma A der Firma B eine Rechnung aus und teilen sich beide eine MatPaper, liegt dort nur die Kopie von A. Lädt B dieselbe Datei hoch, nennt MatPaper sie
`duplicate`; als Beleg kommt sie bei B nicht an. B erfasst sie dann unter den Eingangsrechnungen von Hand. Mit einer MatPaper je Firma kommt sie an. Erkannt werden fremde Kopien
nur, wenn beide Firmen dieselbe Adresse eingetragen haben; zieht A in eine eigene MatPaper um, kommen ihre alten Kopien bei B als Belege an.

**Offen.** MatPaper legt jeden Upload in den Eingang der Person des Schlüssels; das lässt sich nur dort ändern (`docs/proposals/capability-documents-archive.md`). An einer echten
MatPaper ist nichts geprüft. Der Eintrag im Verlauf wird nach dem Abschluss des Auftrags geschrieben (`IAuditLog` hat eine eigene Verbindung): Stirbt der Prozess genau dazwischen, fehlt er.

**Wunsch für CLAUDE.md.** „Eine Verbindung je Firma: `AddConnectionCheck(id, perCompany: true)`, eigene Seite mit `[RequireRight]`, Eintrag in `FormCompanyGuard.WithCompany`." und
„Eine Zahl am Menü (`IMenuBadge`) nimmt keinen Dienst, der beim Anlegen Einstellungen liest: Sie entsteht auf jeder Seite, auch ohne Datenbank."
