---
id: D-09
title: Entwürfe ohne Netz
phase: D
lane: desktop
repo: MatBizDesktop
size: M
depends: [D-06]
status: offen
---

# D-09 · Entwürfe ohne Netz

## Ziel

Wer beim Kunden oder im Lager ohne Netz steht, kann einen Beleg als Entwurf schreiben und ändern. Der Client legt ihn in eine
Warteschlange und überträgt ihn, sobald der Server wieder da ist, genau einmal. Widerspricht der Server, bleiben beide Fassungen sichtbar.
Die Grenze ist fest: Ohne Server entsteht keine Nummer, wird nichts ausgestellt, bestätigt oder gebucht.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md` (Repo MatBiz), Abschnitte 5.2 (Festschreiben), 5.5 (`revision`, 409, `Idempotency-Key`) und 7 (Abgleich).
- Paket K-16 (wie lange der Server einen `Idempotency-Key` kennt und was er bei einer Wiederholung antwortet; `POST` nimmt eine vom
  Client gewählte `id` an und beantwortet eine Wiederholung mit dem vorhandenen Datensatz), Paket V-04 (welche Zustände eines Belegs
  „Entwurf" sind).
- Im eigenen Repo: `SyncService`, `Records`, `ConflictException`, `ApiErrors` (D-03), `DocumentService`, `DocumentKinds`, `DocumentForm`,
  `DocumentListPage` (D-06), `SyncStateRows` (D-03).
- MatBillDesktop (`origin/dev`, nur lesend): Eine Warteschlange für Schreibzugriffe auf einen Server gibt es dort nicht. Als Muster für
  „ausstehend, gesendet, wiederholen" dienen `src/MatBill.Core/Infrastructure/AppStore.cs` (`Pending`, `SetSynced`, `SetSyncState`),
  `src/MatBill.Core/Models/SyncState.cs` und die Sendeschleife in `src/MatBill.Core/Business/CloudSyncService.cs`.

## Umfang

1. **Was ohne Netz geht** steht an der Belegart (`DocumentKind.AllowsOfflineDraft`): Angebot, Auftrag und Rechnung als Entwurf, für einen
   Kontakt und mit Artikeln, die im Cache liegen. Erlaubt sind: neuen Entwurf anlegen, einen Entwurf ändern (auch einen, der schon am
   Server liegt), einen nur lokalen Entwurf verwerfen. Alles andere lehnt `DocumentService` ohne Netz weiter ab: ausstellen, stornieren,
   bestätigen, umwandeln, senden, jede Lagerbuchung, jeder Wareneingang, neue Kontakte und Artikel.
2. **Ablage der Warteschlange** in `Infrastructure/OutboxStore.cs`: eine eigene SQLite-Datei je Verbindung und Firma unter
   `<Datenordner>/outbox/<connectionId>/<companyId>.db`. Sie liegt bewusst **nicht** im Cache: „Cache neu aufbauen" und ein Wechsel des
   Cache-Schemas (D-03) dürfen sie nicht löschen.
3. **`Business/Outbox.cs`:** `SaveDraftAsync(draft)` schreibt online wie bisher über `Records`; ohne Netz legt es einen Eintrag an oder
   ersetzt den noch nicht gesendeten Eintrag desselben Belegs (mehrere Änderungen vor dem Senden sind ein Eintrag). Ein neuer Entwurf
   bekommt eine Id vom Client (`AppId`); K-16 nimmt sie beim `POST` an, so bleibt die Id vor und nach dem Senden dieselbe.
4. **Anzeige:** `DocumentService.List` und `Find` legen die wartenden Einträge über den Cache. In der Liste trägt ein solcher Beleg die
   Pille „Wartet auf Abgleich", im Formular steht eine `InfoBar`: „Ohne Netz gespeichert. Preise und Bestand können sich bis zum Abgleich
   ändern." Ein lokaler Entwurf heißt „Entwurf vom <Datum, Uhrzeit>" und hat keine Nummer. Die Summen rechnet `MatBiz.Domain` wie immer.
5. **Nachspielen** in `SyncService`: Wird der Server erreichbar, läuft erst der Abgleich, dann die Warteschlange in der Reihenfolge des
   Anlegens, ein Eintrag nach dem anderen.
   - Neu: `POST` mit dem `Idempotency-Key` des Eintrags. Ändern: `PUT` mit der `revision`, von der die Änderung ausging.
   - Erfolg: Der Eintrag ist erledigt, die Antwort geht in den Cache, der Beleg ist ein gewöhnlicher Entwurf.
   - Netzfehler oder Zeitüberlauf: Der Lauf hält an. Der Eintrag gilt als „gesendet, Ausgang offen" und wird mit **demselben** Schlüssel
     wiederholt; solange das offen ist, lässt er sich nicht ändern.
   - 409: Zustand „Konflikt"; der Stand des Servers (`current`) wird am Eintrag gespeichert. Nichts wird überschrieben.
   - Ablehnung (Fehler am Feld, Recht fehlt, Modul aus, Kontakt gelöscht): Zustand „Abgelehnt" mit dem Satz des Servers.
   Ein Eintrag im Zustand Konflikt oder Abgelehnt hält die folgenden Einträge anderer Belege nicht auf.
6. **Seite „Nicht übertragen"** (`Pages/OutboxPage.cs`): Liste aller Einträge, die warten, im Konflikt stehen oder abgelehnt sind (Beleg,
   Kunde, gespeichert am, Zustand, Grund). Aktionen: „Erneut senden", „Öffnen", bei Konflikt „Vergleichen" (beide Fassungen nebeneinander,
   nur lesen: Kopf, Positionen, Summen) und „Als neuen Entwurf anlegen" (die eigene Fassung wird ein zweiter Entwurf am Server), Lücke,
   „Verwerfen" (fragt nach). Erreichbar über eine Zeile im Fuß der Seitenleiste („3 Entwürfe warten", rot bei Konflikt), die nur
   erscheint, wenn es Einträge gibt.
7. **Schutz vor Verlust:** „Trennen" und der Wechsel des Kontos an einer Verbindung fragen bei offenen Einträgen nach und nennen ihre
   Zahl; erst nach „Verwerfen" werden sie gelöscht. Beim Beenden mit offenen Einträgen kommt ein Hinweis (`MatNotification`), kein Dialog,
   der das Beenden verhindert. Einträge überleben Neustart, Update und „Cache neu aufbauen".
8. **Schalter** „Entwürfe ohne Netz erlauben" unter Einstellungen › Erweitert (an). Aus heißt: Verhalten wie nach D-06.
9. `FakeMatBiz`: `GoOffline()`/`GoOnline()` aus D-03 nutzen; neu `FailNextAfterProcessing()` (der Server verarbeitet, die Antwort geht
   verloren) und das Gedächtnis für Schlüssel (derselbe Schlüssel liefert dieselbe Antwort und legt nichts zweimal an). `Snapshot`:
   Liste mit wartendem Entwurf, Seite „Nicht übertragen" mit je einem Eintrag je Zustand, „Vergleichen"; je hell und dunkel.

### Daten

Lokale SQLite-Datei, getrennt vom Cache.

| Tabelle | Spalten | Regel |
|---|---|---|
| `OutboxEntry` | `Id` (uuid, zugleich `Idempotency-Key`), `Module`, `Kind`, `RecordId`, `Operation` (Create, Update), `BaseRevision`, `Json`, `CreatedAt`, `ChangedAt`, `State` (Pending, Sent, Conflict, Refused), `Attempts`, `Error`, `ServerJson` | je `RecordId` höchstens ein Eintrag in `Pending` oder `Sent`; ein Eintrag in `Sent` ändert `Json` nie; erledigte Einträge werden gelöscht |

Ändert jemand einen wartenden Eintrag, der noch nie gesendet wurde, bekommt der Eintrag eine neue `Id`: Ein Schlüssel steht immer für
genau einen Inhalt.

### Dienste (Business)

- `Outbox`: `SaveDraftAsync(draft)`, `Entries(state?)`, `EntryOf(recordId)`, `ReplayAsync()`, `RetryAsync(entryId)`,
  `CreateAsNewAsync(entryId)`, `DiscardAsync(entryId)`, `Count`; Ereignis `Changed`.
- `SyncService`: neu `CanSaveDraft(kind)` neben `CanWrite`; `DocumentService.SaveDraftAsync` ruft ab jetzt `Outbox.SaveDraftAsync`.

## Nicht im Umfang

- Ausstellen, bestätigen, buchen ohne Netz: nie, in keinem Paket (ARCHITECTURE 7).
- Kontakte und Artikel ohne Netz anlegen oder ändern: nicht geplant, weil der Server ihre Nummern vergibt und Dubletten prüft.
- Entwürfe von Bestellungen und Lieferscheinen (D-07): Die Belegart kann `AllowsOfflineDraft` später setzen; hier bleibt sie aus.
- Zusammenführen zweier Fassungen Feld für Feld: nicht geplant; der Mensch wählt eine Fassung oder legt die eigene als neuen Entwurf an.
- Server-Seite von `Idempotency-Key` und 409: K-16.

## Fertig, wenn

- [ ] `OutboxTests.A_draft_written_offline_is_sent_once_when_the_server_is_back`.
- [ ] `OutboxTests.A_lost_answer_is_retried_with_the_same_key_and_makes_one_document` (`FailNextAfterProcessing`).
- [ ] `OutboxTests.Several_edits_before_sending_are_one_entry_with_a_new_key` und
      `OutboxTests.A_sent_entry_cannot_be_edited_until_its_outcome_is_known`.
- [ ] `OutboxTests.A_draft_changed_on_the_server_meanwhile_is_a_conflict_and_both_versions_stay`.
- [ ] `OutboxTests.A_refused_draft_keeps_the_reason_and_does_not_block_the_next_one`.
- [ ] `OutboxTests.The_outbox_survives_a_restart_and_a_cache_rebuild`.
- [ ] `OutboxTests.Issuing_confirming_converting_and_booking_are_never_queued` (jede dieser Aktionen wirft ohne Netz, die Tabelle bleibt leer).
- [ ] UI-Test `A_draft_made_offline_waits_and_then_is_an_ordinary_draft` (Pille und Fußzeile erscheinen und verschwinden).
- [ ] UI-Test `The_conflict_page_compares_both_versions_and_overwrites_nothing`; „Als neuen Entwurf anlegen" ergibt zwei Entwürfe am Fake.
- [ ] UI-Test `Disconnecting_with_waiting_drafts_asks_first`.
- [ ] Mit dem Schalter aus verhalten sich alle Tests aus D-06 unverändert; Build ohne Warnung, `--self-test` grün, Bilder in
      `docs/images`, `CLAUDE.md` nachgeführt (Regel „Nur Entwürfe warten, nie Nummern oder Bestand").

## Hinweise

- **Entscheidung des Inhabers** (README, Entscheidung 3, und ARCHITECTURE 7): Der Server entscheidet über Nummern und Bestand. Dieses
  Paket weitet das nicht aus. Wer hier „nur noch schnell ausstellen" ohne Netz möglich machen will, schreibt einen Vorschlag, keinen Code.
- Ein wartender Entwurf reserviert nichts: Bestand und Preise sind die des Caches. Der Server prüft beim Nachspielen und beim Ausstellen.
- K-16 löscht einen `Idempotency-Key` 24 Stunden nach dem ersten Eingang. Für das Anlegen ist das kein Risiko: Ein `POST` mit derselben
  vom Client gewählten Id liefert auch danach den vorhandenen Entwurf, statt einen zweiten anzulegen. Für ein `PUT` schützt die
  `revision`; ein älterer Eintrag endet höchstens als Konflikt.
- Die Warteschlange ist kein Protokoll: Erledigtes wird gelöscht. Wer wann gespeichert hat, steht im Verlauf des Belegs am Server.
- Das Nachspielen läuft im Hintergrund; Seiten hören auf `Outbox.Changed` und wechseln selbst auf den UI-Thread.
