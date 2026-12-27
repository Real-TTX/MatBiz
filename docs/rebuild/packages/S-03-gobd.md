---
id: S-03
title: GoBD: Festschreibung, Verfahrensdokumentation, Prüfer-Export
phase: S
lane: server
repo: MatBiz
size: M
depends: [S-01]
status: in-arbeit
---

# S-03 · GoBD: Festschreibung, Verfahrensdokumentation, Prüfer-Export

## Ziel

Der Belegkern schreibt jeden Beleg einzeln fest. Dieses Paket schließt darüber ganze Zeiträume ab, prüft Nummern und Hashes, erzeugt
die Verfahrensdokumentation aus dem tatsächlichen Stand der Installation und packt für eine Betriebsprüfung Daten und Belege in ein
Archiv. Aufbewahrungsfristen werden sichtbar: Was aufzubewahren ist, wird gesperrt und nie gelöscht.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 1 (Recht gehört in den Kern), 4.2, 5.1 und 5.2; `docs/rebuild/research/`
  `09-erp-markt-und-recht.md`, Abschnitt 2 („GoBD", „Retention", „DSGVO"; [V] geprüft, [K] nur Wissen des Berichts).
- Mockup `docs/rebuild/mockups/06-steuer.html`, Karte „Prüfung": „Nummernkreise lückenlos" mit den Bereichen, „0 Belege ohne
  Steuerfall", „November festgeschrieben: nein · Buchungen noch möglich" mit dem Knopf „Festschreiben".
- Pakete und ihr Code auf `next`: V-04 (`IDocuments.VerifyAsync`, `ContentHash`, `IDocumentValidator`, Wächter gegen Änderungen),
  V-07 und V-08 (`kernel.DocumentArtifact` mit `Sha256`, `IDocumentOutput.ArtifactsAsync`), V-09 (`IInvoiceReader`), K-08
  (Nummernkreise), K-14 (`kernel.AuditLog`, `AuditTrail.SearchAsync`, `IAuditLog.WriteAsync`), K-15 (Dateien), K-05 (Zustand der
  Module), K-04 (Rollen und Rechte), S-01 (Modul `tax`, Seite „Steuer").
- MatBill, Stand `origin/dev`, als Muster für ein Archiv aus Belegen und Listen: `src/MatBill/Services/ExportService.cs` und der Test
  `The_export_holds_the_invoices_the_receipts_and_the_lists` in `tests/MatBill.Tests/Integration/FinanceTests.cs`.
- Für Festschreibung von Zeiträumen und Verfahrensdokumentation gibt es keine Vorlage, weder in Generation 2 noch in MatBill.

## Umfang

1. Das Paket gehört zum Modul `tax` (`src/Modules/MatBiz.Tax`) aus S-01.
2. Prüfung `IntegrityService.CheckAsync(from, to)`, auch einzeln aufrufbar: (a) je Nummernkreis der festschreibenden Belegarten sind
   die Nummern des Zeitraums lückenlos und in der Reihenfolge des Ausstellens (prüfen: Abfrage dafür in K-08), (b) `VerifyAsync` jedes
   festgeschriebenen Belegs stimmt mit seinem `ContentHash`, (c) zu jeder Rechnung liegt das PDF und, bei einer E-Rechnung, das XML
   mit passendem `Sha256`, (d) kein festgeschriebener Beleg ohne Steuerfall, (e) keine Entwürfe mit Belegdatum im Zeitraum.
   Ergebnis je Punkt mit den betroffenen Belegen; der Lauf wird als `tax.IntegrityRun` notiert.
3. Zeitraum festschreiben (`PeriodLockService.LockAsync(year, month)`): nur der nächste offene Monat nach dem letzten
   festgeschriebenen, nur ohne Fund aus Schritt 2 (Punkt e ausgenommen: Entwürfe werden gemeldet, sperren aber nicht). Die Sperre
   trägt Zahl und Summen der Belege und eine Prüfsumme über die Hashes aller Belege des Monats und die Prüfsumme des Vormonats.
   Aufheben gibt es nicht. Ereignis `tax.period.locked`, Eintrag im Audit-Log.
4. Wirkung der Sperre: `PeriodLockValidator : IDocumentValidator` meldet an jedem Entwurf mit Belegdatum in einem gesperrten Monat
   das sperrende Problem `period_locked`; damit lässt sich dort nichts mehr ausstellen, auch kein Gegenbeleg (er bekommt ein Datum im
   offenen Zeitraum). `IPeriodLocks` in `MatBiz.Contracts/Tax` (`LockedUntilAsync()`, `IsLockedAsync(date)`) für Module, deren
   Buchungen keine Belege sind (Zahlungen in V-10); ist `tax` aus, liefert der Kern „nichts gesperrt". Hat V-10 den Vertrag und die
   leere Umsetzung schon angelegt, gelten sie; dieses Paket liefert die Umsetzung im Modul `tax`.
5. `PeriodLockService.VerifyAsync()` rechnet die Kette der Prüfsummen nach und meldet den ersten Monat, der nicht mehr stimmt.
6. Verfahrensdokumentation, erzeugt aus dem Stand der Installation: Firma und Version, eingeschaltete Module mit Datum,
   Belegarten mit Zuständen und dem Recht zum Ausstellen, Nummernkreise mit Muster, Rollen mit Rechten und Zahl der Konten, Steuerfälle
   in Gebrauch, Weg eines Belegs vom Entwurf zur Festschreibung (Nummer, Hash, PDF, XML), Umgang mit E-Rechnungen, Sicherung
   (prüfen: Angaben aus K-19 über einen Lese-Vertrag, sonst als Freitext), Verbindungen (Mailweg, MatCloud, MatIdentity),
   Aufbewahrung, festgeschriebene Zeiträume. Was nur der Betrieb kennt (Zuständigkeiten, Papier, Kontrollen), ist Freitext je Abschnitt.
7. Jede erzeugte Fassung wird mit Datum, Person und Hash im Dateidienst abgelegt und bleibt. Ausgabe als HTML-Seite zum Drucken und
   als Datei (prüfen: PDF über `ILetterOutput` aus V-10, wenn vorhanden). Die festen Textbausteine stehen im Textkatalog (de, en).
8. Prüfer-Export (`AuditExportService.CreateAsync(from, to)`): ein ZIP im Dateidienst, notiert in `tax.AuditExport` und im Audit-Log, mit
   - Daten als CSV: Belege, Positionen, Steuerzeilen, Belegkette, Nummernkreise, Sperren, Einträge des Audit-Logs zu diesen Belegen;
     Zahlungen und Eingangsrechnungen, wenn `payments` und `purchasing` an sind;
   - einer Beschreibung der Tabellen und Spalten (siehe Hinweise) und einer Liste aller Dateien mit SHA-256;
   - den abgelegten PDF und XML jedes Belegs und den Originaldateien der Eingangsrechnungen;
   - der zum Zeitraum gültigen Fassung der Verfahrensdokumentation und dem Ergebnis von Schritt 2.
9. Aufbewahrung: Fristen als Einstellungen (unten); Seite „Aufbewahrung" zeigt je Jahr Zahl der Belege und das Ende der Frist.
   `IRetention` in `MatBiz.Contracts/Tax` (`RetainedUntilAsync(RecordRef)`) sagt anderen Modulen, bis wann ein Datensatz bleiben
   muss; solange die Frist läuft, wird gesperrt statt gelöscht. Automatisch gelöscht wird nie, auch nicht nach Ablauf.
10. Oberfläche: Karte „Prüfung" auf der Seite „Steuer" (S-01) mit den Punkten aus Schritt 2 und „Festschreiben"; Seiten
    „Festschreibung", „Verfahrensdokumentation", „Prüfer-Export", „Aufbewahrung". Rollenvorlage „Prüfer" (nur lesen; prüfen: K-04).

### Daten

| Tabelle (Schema `tax`) | Wichtige Spalten | Regel |
|---|---|---|
| `PeriodLock` | `Year`, `Month`, `Documents`, `Net`, `Tax`, `Gross`, `Digest`, `PreviousDigest`, `LockedAt`, `LockedBy` | eindeutig (`Year`, `Month`); lückenlos aufsteigend; `Update` und `Delete` verboten |
| `IntegrityRun` | `From`, `To`, `RanAt`, `RanBy`, `Passed`, `Findings` (jsonb) | nie geändert |
| `ProcedureText` | `Section`, `Text` | Freitext des Betriebs je Abschnitt |
| `ProcedureVersion` | `Number`, `GeneratedAt`, `GeneratedBy`, `FileId`, `Sha256`, `ValidFrom` | nie geändert, nie gelöscht |
| `AuditExport` | `From`, `To`, `CreatedAt`, `CreatedBy`, `FileId`, `Sha256`, `Files` | nie geändert |

### Dienste (Business)

- `IntegrityService`: `CheckAsync(from, to)` → `IntegrityDto`, `RunsAsync(PageQuery)`.
- `PeriodLockService`: `ListAsync(year)`, `NextAsync()` → nächster Monat mit Vorprüfung, `LockAsync(year, month)`, `VerifyAsync()`.
- `ProcedureService`: `OutlineAsync()` → Abschnitte mit erzeugtem Inhalt und Freitext, `SaveTextAsync(section, text, revision)`,
  `GenerateAsync()` → `ProcedureVersionDto`, `VersionsAsync()`, `FileAsync(versionId)`.
- `AuditExportService`: `CreateAsync(from, to)`, `ListAsync(PageQuery)`, `FileAsync(id)`. `RetentionService`: `OverviewAsync()`.
- Verträge für andere Module: `IPeriodLocks`, `IRetention`. DTOs in `MatBiz.Contracts/Tax`: `PeriodLockDto`, `IntegrityDto`,
  `IntegrityFindingDto`, `ProcedureSectionDto`, `ProcedureVersionDto`, `AuditExportDto`, `RetentionYearDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/tax/Locks`, `/tax/Procedure`, `/tax/AuditExport`, `/tax/Retention`; Karte „Prüfung" auf `/tax` |
| API | unter `/api/apps/v1/tax`: `GET locks`, `POST locks`, `GET locks/verify`, `GET integrity?from=&to=`, `GET procedure`, `PUT procedure/texts/{section}`, `GET/POST procedure/versions`, `GET procedure/versions/{id}/file`, `GET/POST audit-exports`, `GET audit-exports/{id}/file`, `GET retention` |
| Rechte | `tax.read` (aus S-01), `tax.lock` (festschreiben), `tax.audit` (Prüfer-Export, Verfahrensdokumentation) |
| Ereignisse | veröffentlicht `tax.period.locked`; behandelt keine |
| Einstellungen | `tax.retention.documentYears` (8), `tax.retention.bookYears` (10), `tax.retention.letterYears` (6), `tax.lock.remindAfterDays` (40) |
| Erweiterungspunkte | `IPeriodLocks`, `IRetention`, `PeriodLockValidator` |

## Nicht im Umfang

- Festschreiben des einzelnen Belegs, Hash, Wächter im Kontext: V-04. Audit-Log und Verlauf: K-14. Lückenlose Vergabe: K-08.
- Zahlen der Voranmeldung: S-01. DATEV-Export: S-02. Sicherung und Wiederherstellung: K-19. Ablage in MatPaper: C-07.
- Zahlungen in gesperrten Monaten ablehnen (V-10) und Kontakte sperren statt löschen (V-01): Diese Module fragen `IPeriodLocks` und
  `IRetention` selbst; die Aufrufe dort gehören zu V-10 und V-01, nicht zu diesem Paket. Dieselben Fragen in den übrigen Modulen
  (Artikel, Lagerbuchungen, Dokumente, Anhänge, Wiederherstellen einer Sicherung) mit einheitlichen Codes: P-11.
- Kasse, TSE und DSFinV-K: X-05. Periodenabschluss der Buchhaltung: E-11. Ein Zertifikat oder Testat für die Software: nicht geplant.

## Fertig, wenn

- [ ] Test `A_locked_month_refuses_issuing_with_a_date_inside_and_a_counter_document_goes_to_the_open_month`.
- [ ] Test `Months_are_locked_in_order_and_there_is_no_way_back` (kein Dienst, kein Endpunkt, `Update` und `Delete` brechen ab).
- [ ] Test `A_lock_is_refused_while_a_number_is_missing_or_a_hash_is_broken` (eine Zeile per SQL geändert, eine Nummer übersprungen).
- [ ] Test `The_chain_of_digests_names_the_first_month_that_was_tampered_with`.
- [ ] Test `The_integrity_check_reports_each_point_with_its_documents` (fehlendes XML, Beleg ohne Steuerfall, Entwurf im Zeitraum).
- [ ] Test `The_procedure_documentation_names_the_modules_ranges_and_roles_of_this_installation` und `Every_generated_version_is_kept`.
- [ ] Test `The_auditor_export_holds_data_documents_description_and_a_manifest_whose_hashes_match` (übernimmt die Prüfweise aus
      `The_export_holds_the_invoices_the_receipts_and_the_lists`); `An_export_is_written_to_the_audit_log`.
- [ ] Test `A_record_inside_its_retention_period_reports_retained_until` und `With_the_module_off_nothing_is_locked`.
- [ ] API-Tests: ohne `tax.lock` oder `tax.audit` 403; Modul aus 404 `module_off`; fremde Firma sieht nichts; Vertragstest aktualisiert.
- [ ] Ende zu Ende (Playwright, Demodaten): Vormonat prüfen und festschreiben, eine Rechnung mit Datum im Vormonat lässt sich nicht
      ausstellen, Verfahrensdokumentation erzeugen, Prüfer-Export laden; Seiten bei 390 px bedienbar.
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Geprüft in research/09: Nach der zweiten Änderung der GoBD (BMF, 14.07.2025) ist bei E-Rechnungen das strukturierte XML der
  aufzubewahrende Datensatz; der PDF-Teil einer hybriden Rechnung nur, wenn er zusätzliche oder abweichende steuerlich bedeutsame
  Angaben trägt; die Regeln zum Datenzugriff (Z2, Z3, Datenüberlassung) wurden erweitert. Buchungsbelege einschließlich Rechnungen
  sind 8 statt 10 Jahre aufzubewahren, für alle Fristen, die Anfang 2025 noch liefen.
- Nur Wissen des Berichts, nicht nachgeprüft: Bücher, Inventare, Abschlüsse und die Verfahrensdokumentation 10 Jahre, Geschäftsbriefe
  6 Jahre; die Anforderungen an Software (Unveränderbarkeit mit Protokoll, lückenlose Nummern, zeitnahes Buchen,
  Verfahrensdokumentation, Export für die Prüfung); DSGVO: sperren statt löschen. Deshalb sind die Fristen Einstellungen.
- Nicht im Bericht und vor dem Bau zu prüfen: Wann eine Frist beginnt, welches Format die Finanzverwaltung für die Datenüberlassung
  erwartet (Beschreibung der Tabellen als `index.xml`) und bis wann ein Monat festzuschreiben ist. Bis dahin beschreibt eine
  `README.txt` im Archiv die Tabellen, und die Frist beginnt als markierte Annahme am Ende des Jahres, in dem der Beleg entstand.
  Fristen und Beginn stehen als Daten mit der Markierung „zu prüfen" und gehen in die Prüfung durch den Steuerberater (S-04, vor M3).
- Entscheidung des Inhabers: Aufheben einer Festschreibung gibt es nicht, auch nicht für Administratoren. Der Plan rechnet damit;
  wer es anders will, braucht ein eigenes Paket mit Begründung und Audit-Eintrag.
- Die Verfahrensdokumentation beschreibt, was die Software tut, nicht, ob der Betrieb ordnungsgemäß arbeitet; kein Wort „GoBD-konform".
- S-01 ist Voraussetzung: Die Karte „Prüfung" steht auf der Seite „Steuer" (`/tax`) aus S-01.
