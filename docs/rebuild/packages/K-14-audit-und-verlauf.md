---
id: K-14
title: Audit-Log und Verlauf am Datensatz
phase: K
lane: server
repo: MatBiz
size: S
depends: [K-01]
status: fertig
---

# K-14 · Audit-Log und Verlauf am Datensatz

## Ziel

Jede Änderung an einem Datensatz hinterlässt einen Eintrag: wer, wann, in welcher Firma, welches Feld von welchem Wert auf welchen. Der
Eintrag entsteht in derselben Transaktion wie die Änderung und wird nie geändert. Daraus speisen sich die Seite „Audit-Log" und der Reiter
„Verlauf" an jedem Datensatz. Der Belegkern (V-04) und das GoBD-Paket (S-03) bauen darauf ihr Änderungsprotokoll.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3 und 5.1 (`BizDbContext` erledigt das Audit in `SaveChanges`, in derselben Transaktion).
- Branch `gen2`: `src/MatBiz.Sdk/Data/ModuleDbContext.cs` (`AuditRecord`, `IAuditSink`, `INotAudited`, `NoAuditAttribute`, die Methoden
  `Stamp` und `Changes`: welche Spalten ausgelassen werden, Kürzen auf 500 Zeichen).
- Branch `gen2`: `src/MatBiz.Web/Platform/PlatformServices.cs` (`AuditService`), `src/MatBiz.Web/Data/Entities/Platform.cs` (`AuditLog`),
  `src/MatBiz.Web/Pages/Admin/Audit.cshtml.cs` (Suche, Filter, `ActionText`), `src/MatBiz.Sdk/Contracts/Contracts.cs` (`IAuditLog`).
- Branch `gen2`, Test: `tests/MatBiz.Tests/Integration/PlatformTests.cs`, `A_delete_is_soft_audited_and_published`.
- Paket K-01: die Stelle, an der `BizDbContext` gesammelte Änderungen übergibt, und der Weg, auf dem es `kernel.ChangeLog` schreibt.

## Umfang

1. **Vertrag der Senke** in `src/MatBiz.Kernel/Audit/`: K-01 hat den Haken gebaut (`IAuditSink`, gesammelte `AuditRecord`s, in derselben
   Transaktion übergeben); dieses Paket erweitert ihn: `AuditRecord(Action, EntityType, RecordId, Root, Changes)` mit `RecordId` = `AppId` des Datensatzes, `Root` = optionaler
   `RecordRef` des Hauptdatensatzes und `Changes` = Liste aus `AuditChange(Field, Old, New)`. Neu gegenüber Generation 2: der **alte**
   Wert steht dabei (`entry.OriginalValues`), und Kinder nennen ihren Hauptdatensatz.
2. **Sammeln in `BizDbContext`** (das Sammeln selbst steht seit K-01; dieses Paket ergänzt alte Werte und Hauptdatensatz): je geänderter
   Entität ein `AuditRecord`.
   Ausgelassen werden die Spalten aus ARCHITECTURE 5.1 (`Id`, `AppId`, `CompanyId`, `Revision`, Audit-Spalten), Eigenschaften mit
   `[NoAudit]` und Entitäten mit `INotAudited`. Werte werden invariant formatiert und auf 500 Zeichen gekürzt. Bei `created` stehen alle
   gesetzten Felder, bei `updated` nur die geänderten, bei `deleted` (Soft-Delete) keine.
3. **Hauptdatensatz:** Eine Entität, die zu einem anderen Datensatz gehört (Anschrift eines Kontakts, Position eines Belegs), setzt
   `IAuditChild` um (`RecordRef AuditRoot { get; }`). Fehlt die Angabe, ist der Datensatz sein eigener Hauptdatensatz. Die Datensatzart
   ist `<schema>.<entität in Kleinbuchstaben>` (z. B. `contacts.contact`), wenn das Modul nichts anderes erklärt.
4. **Schreiben in derselben Transaktion:** Die Einträge landen in `kernel.AuditLog`, bevor die Transaktion von `SaveChanges` endet.
   Die Senke schreibt wie K-01 bei `kernel.ChangeLog` mit Roh-SQL auf der Verbindung und in der Transaktion, die
   `IAuditSink.WriteAsync(connection, transaction, …)` übergibt (mit dem Schema-Präfix aus K-01). Eine zurückgerollte Änderung
   hinterlässt keinen Eintrag.
5. **Einträge ohne Datenänderung:** `IAuditLog.WriteAsync(action, record, summary)` für Anmeldung, Export, Ausstellen eines Belegs,
   Schalten eines Moduls. Solche Einträge nutzen einen eigenen Kontext und dürfen den Aufrufer nie scheitern lassen (Fehler ins Log).
6. **Lesen:** `AuditTrail` (Dienst) mit Abfrage-Objekt und DTOs; Namen der Felder für die Anzeige kommen aus dem Textkatalog unter
   `<modul>.fields.<Entität>.<Eigenschaft>`, fehlt der Schlüssel, steht der Name der Eigenschaft da.
7. **Seite „Audit-Log"** (`/Settings/Audit`, Liste mit Toolbar, Suche nach Person, Aktion, Datensatz und Korrelations-Id; Filter Modul,
   Art, Zeitraum; Pager; die geänderten Felder klappen unter dem Eintrag auf) und **Partial `_History.cshtml`** in `src/MatBiz.Web`
   (`mat-timeline`: Zeit, Person, Aktion, Felder „alt → neu"), die Module als Reiter „Verlauf" in ihre Detailseite legen.
8. API-Abbildung `AuditApi.Map(RouteGroupBuilder)` in `src/MatBiz.Web/Api/Kernel/AuditApi.cs`; Texte `audit.de.json`, `audit.en.json`.

### Daten

Schema `kernel`, Entität `internal`. `AuditLog` ist ein Protokoll und damit die Ausnahme von ARCHITECTURE 5.1: keine `AppId`, keine
`Revision`, kein `UpdateState`, kein Eintrag im Änderungsprotokoll, kein Audit über sich selbst.

| Spalte | Inhalt |
|---|---|
| `Id`, `OccurredDate` | bigint, Zeit in UTC |
| `CompanyId` | Firma, leer bei Einträgen der ganzen Instanz (Anmeldung) |
| `ActorId`, `ActorName` | Person oder Gerät; der Name als Momentaufnahme |
| `Source`, `Action` | Modul-Id oder `kernel`; `created`, `updated`, `deleted` oder ein Name wie `issued`, `signin`, `export` |
| `RecordType`, `RecordId` | Art und `AppId` des geänderten Datensatzes |
| `RootType`, `RootId` | Hauptdatensatz (gleich dem Datensatz, wenn es keinen gibt) |
| `Summary`, `Changes` | Satz für Menschen (höchstens 1000 Zeichen); jsonb `[{field, old, new}]` |
| `CorrelationId` | aus `IBizHost.Actor`; `BizActor` kennt keine IP-Adresse, eine Spalte `IpAddress` gibt es nicht |

Indizes: (`CompanyId`, `RootType`, `RootId`, `Id`), (`CompanyId`, `OccurredDate`), (`CorrelationId`). Der Kontext verbietet `Update`
und `Delete` auf `AuditLog`; gelöscht wird in diesem Paket nichts (die Aufbewahrung regelt S-03).

### Dienste (Business)

- `IAuditSink` (aus K-01): `WriteAsync(DbConnection, DbTransaction, string source, IReadOnlyList<AuditRecord>, ct)` (innerhalb von
  `SaveChanges`); dieses Paket liefert die echte Umsetzung statt der leeren.
- `IAuditLog`: `WriteAsync(string action, RecordRef? record = null, string? summary = null, ct)`.
- `AuditTrail`: `SearchAsync(AuditQuery)` → Seite von `AuditEntryDto`; `HistoryAsync(RecordRef record, PageQuery)` → Einträge, deren
  Hauptdatensatz `record` ist, neueste zuerst; `CountAsync(RecordRef record)`.
- DTOs in `src/MatBiz.Contracts/Audit/`: `AuditEntryDto(Id, OccurredUtc, ActorName, Source, Action, Record, Root, Summary, Changes)`,
  `AuditChangeDto(Field, Label, Old, New)`, `AuditQuery`. `RecordRef(Type, Id)` und `PageQuery` kommen aus `MatBiz.Contracts`
  (`Records/`, `Lists/`, F-02).

### Schnittstellen

| | |
|---|---|
| Seiten | `/Settings/Audit`; Partial `_History` für die Detailseiten der Module |
| API | `GET /api/apps/v1/audit` (Suche, Filter, Seiten), `GET /api/apps/v1/audit/records/{type}/{id}` (Verlauf eines Datensatzes) |
| Rechte | `kernel.audit.read` für Seite und API (Konstante in `src/MatBiz.Contracts/Rights/KernelRights.cs` wie in K-02, geprüft mit `Actor.Has(…)`; die Zuteilung an Rollen folgt mit K-04); der Reiter „Verlauf" gilt mit dem Leserecht des Datensatzes, das die Seite des Moduls schon geprüft hat |
| Ereignisse | keine |
| Erweiterungspunkte | `IAuditChild`, `[NoAudit]`, `INotAudited`, `IAuditLog` |

## Nicht im Umfang

- Audit-Spalten, `Revision`, `kernel.ChangeLog` und die Stelle in `SaveChanges`: K-01.
- Festschreibung von Belegen, Hash, Verfahrensdokumentation, Prüfer-Export und Aufbewahrungsfristen: S-03.
- Der Reiter „Verlauf" in den einzelnen Detailseiten: das jeweilige Modulpaket (z. B. V-01), über `IRecordTabs` aus K-13.
- Rollen und die Erklärung des Rechts: K-04. Einbau der API-Gruppe: K-16.

## Fertig, wenn

- [x] `AuditTests.A_change_is_audited_with_old_and_new_values` (anlegen, ändern, löschen an einer Testentität, gegen PostgreSQL); der
      Audit-Teil von `A_delete_is_soft_audited_and_published` aus Generation 2 ist darin übernommen.
- [x] `A_property_marked_NoAudit_never_reaches_the_log` und `Values_longer_than_500_characters_are_cut`.
- [x] `A_change_that_is_rolled_back_leaves_no_entry` (Änderung und Eintrag liegen in einer Transaktion).
- [x] `The_history_of_a_record_includes_its_children` (Testentität mit `IAuditChild`).
- [x] `The_log_cannot_be_changed_or_deleted` und `Another_company_never_sees_the_entries`.
- [x] `/Settings/Audit` ohne `kernel.audit.read` antwortet 403; mit dem Recht sind Suche, Filter und Pager bedienbar, auch bei 390 px.
- [x] Die Partial `_History` zeigt für einen Testdatensatz „alt → neu" mit den Feldnamen aus dem Textkatalog.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- **Schnitt zu K-01:** K-01 baut den Haken (`IAuditSink`, gesammelte `AuditRecord`s in derselben Transaktion); dieses Paket besitzt die
  Tabelle `kernel.AuditLog`, die echte Senke, alte Werte, Hauptdatensatz, das Lesen und den Reiter „Verlauf" (`_History`). Ist die Naht
  in K-01 anders geschnitten, als hier steht, gilt K-01; die Regeln dieses Pakets bleiben.
- In Generation 2 schrieb `AuditService` nach dem Speichern in einem eigenen Kontext und verschluckte Fehler. Für Datenänderungen gilt
  das nicht mehr: ohne Eintrag keine Änderung. Nur `IAuditLog` (Punkt 5) bleibt nachsichtig.
- jsonb-Spalten lassen sich in LINQ nicht mit `Contains` durchsuchen; die Suche geht über die eigenen Spalten, nicht über `Changes`.
- Die Seite braucht das Layout aus F-05 (M0) und eine Anmeldung (K-03, nicht in `depends`). Ist K-03 noch nicht in `next`, liefert
  das Paket Senke, Dienst, Partial und Tests und vermerkt die fehlende Seite hier.
- Belege werden nach dem Ausstellen nicht geändert (ARCHITECTURE 5.2); ihr Verlauf zeigt deshalb Aktionen (`issued`, `cancelled`,
  `sent`), die der Belegkern über `IAuditLog` oder als `AuditRecord` mit eigener Aktion schreibt.

### Umsetzung (22.12.2026)

- **`RecordRef.Id` ist jetzt eine `Guid`** (die `AppId`), nicht mehr `long`: F-02 hatte `long` angelegt, benutzt hat es niemand, und
  K-13/K-15 rechnen ebenfalls mit der `AppId`. `MatBiz.Contracts` ist deshalb auf 0.3.0 gehoben (neue Typen unter `Audit/` und
  `Rights/`, geänderter `RecordRef`).
- `AuditRecord(Action, EntityType, RecordId, Root, Changes)` mit `AuditChange(Field, Old, New)`, dazu `CompanyId` als `init`-Eigenschaft
  (die Firma des Datensatzes, bei einer Firma ihre eigene Id, `ChangeLogCompanyId`); die Senke nimmt sie, nicht die Firma des Akteurs.
  `AuditRecord.NewValue(field)` für Tests. Ausgelassen werden zusätzlich **Fremdschlüssel** (innere Ids, die den Server nie verlassen;
  den Bezug nennt `IAuditChild`) und bei `updated` Felder, deren Wert gleich blieb. Der Hauptdatensatz wird nach dem Stempeln aller
  Einträge bestimmt: eine Position, die mit ihrem neuen Beleg gespeichert wird, nennt schon dessen neue `AppId`.
- `IAuditChild.AuditRoot` liest typischerweise die Navigation zum Hauptdatensatz: wer eine Position allein ändert, lädt sie mit
  (`Include`). `BizDbContext` ignoriert `RecordRef` im Modell, die Eigenschaft wird keine Spalte.
- `IAuditChild`, `IAuditLog`, `AuditTrail` liegen in `MatBiz.Kernel.Audit` (kein Eintrag in den Ausnahmelisten der Architekturtests nötig).
  Die Tabelle ist `kernel.AuditLog` (Migration `AuditLog`); `AuditLog` setzt das interne `IAppendOnly` um, `SaveChanges` jedes Kontexts
  wirft `InvalidOperationException` bei Änderung oder Löschen. Ein Trigger in der Datenbank fehlt (Roh-SQL einer Migration nennt kein
  Schema); `ExecuteUpdate`/`ExecuteDelete` gehen am Kontext vorbei.
- `IAuditLog.WriteAsync` nimmt als Quelle das Modul aus der Art des Datensatzes (`sales.invoice` → `sales`), ohne Datensatz `kernel`.
- `AuditTrail.SearchAsync` prüft `kernel.audit.read` selbst (`BizException` `forbidden`); `HistoryAsync`/`CountAsync` nicht (das Recht
  des Datensatzes prüft die Seite des Moduls). Sichtbar ist nur die Firma des Akteurs; ein Verwalter ohne Firma sieht die Einträge der
  ganzen Installation. `SourcesAsync` liefert die Module für den Filter, bis K-05 Namen hat. `AuditEntryDto` hat zusätzlich `CorrelationId`.
- Feldnamen: Schlüssel `<modul>.fields.<art>.<Eigenschaft>`, `<art>` wie in der Datensatzart (`sample.fields.note.Title`).
- Seite `/Settings/Audit`: Toolbar mit Suche (Person, Aktion, Art, Zusammenfassung, Korrelations-Id; eine Guid sucht Datensatz,
  Hauptdatensatz oder Korrelation), Filter Modul, Art (`created`, `updated`, `deleted`, `other`) und Zeitraum (24 Stunden, 7, 30, 365 Tage),
  Pager mit 50 Einträgen; „Was" ist auf dem Telefon der Titel der Karte. Ohne K-03 erreicht man die Seite im Browser nur mit
  `kernel.audit.read`, also noch gar nicht; getestet über `ClientAs`, 1360 px und 390 px einmalig mit Playwrights Headless-Shell gegen
  die Test-App über Kestrel geprüft (Suche, Filter-Dialog, Pager, Aufklappen, Verlauf passen und gehen). Ein Menüeintrag fehlt (K-11).
- Partial `_History` (Modell `PageResult<AuditEntryDto>`) und `_AuditChanges` liegen in `src/MatBiz.Web/Pages/Shared`; das Beispielmodul
  zeigt den Verlauf einer Notiz unter dem Formular (`/sample/Edit?id=…`).
- `AuditApi.Map(RouteGroupBuilder)` ist nicht eingehängt (K-16); die Tests hängen es über einen `IStartupFilter` ein (`AuditFactory`).
- Tests: `tests/MatBiz.Tests/Audit/AuditTests.cs` mit dem Testmodul `audittest` (`AuditFactory`, Tabellen per `CreateTablesAsync` ohne
  Migration), dazu `An_entry_without_a_change_of_data_never_fails_the_caller`, `The_page_answers_403_without_the_right`,
  `The_page_searches_filters_and_pages`, `The_history_shows_old_and_new_with_the_names_of_the_fields`, `Keys_built_at_run_time_exist`.
  `DataFactory` der K-01-Tests behält seine aufzeichnende Senke.
- **Geschützte Felder (R-03):** `[AuditRight("…")]` an einer Eigenschaft: Der Wert steht im Protokoll, gelesen wird er nur mit diesem Recht;
  `[NoAudit]` schreibt ihn nie und blendet ihn auch in älteren Einträgen aus. Beides prüft `AuditTrail` (`AuditFields`), also Seite, Reiter
  „Verlauf“ und API gleich.
