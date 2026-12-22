---
id: K-14
title: Audit-Log und Verlauf am Datensatz
phase: K
lane: server
repo: MatBiz
size: S
depends: [K-01]
status: in-arbeit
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

- [ ] `AuditTests.A_change_is_audited_with_old_and_new_values` (anlegen, ändern, löschen an einer Testentität, gegen PostgreSQL); der
      Audit-Teil von `A_delete_is_soft_audited_and_published` aus Generation 2 ist darin übernommen.
- [ ] `A_property_marked_NoAudit_never_reaches_the_log` und `Values_longer_than_500_characters_are_cut`.
- [ ] `A_change_that_is_rolled_back_leaves_no_entry` (Änderung und Eintrag liegen in einer Transaktion).
- [ ] `The_history_of_a_record_includes_its_children` (Testentität mit `IAuditChild`).
- [ ] `The_log_cannot_be_changed_or_deleted` und `Another_company_never_sees_the_entries`.
- [ ] `/Settings/Audit` ohne `kernel.audit.read` antwortet 403; mit dem Recht sind Suche, Filter und Pager bedienbar, auch bei 390 px.
- [ ] Die Partial `_History` zeigt für einen Testdatensatz „alt → neu" mit den Feldnamen aus dem Textkatalog.
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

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
