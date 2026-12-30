---
id: D-09
title: Entwürfe ohne Netz
phase: D
lane: desktop
repo: MatBizDesktop
size: M
depends: [D-06]
status: fertig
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

- [x] `OutboxTests.A_draft_written_offline_is_sent_once_when_the_server_is_back`.
- [x] `OutboxTests.A_lost_answer_is_retried_with_the_same_key_and_makes_one_document` (`FailNextAfterProcessing`).
- [x] `OutboxTests.Several_edits_before_sending_are_one_entry_with_a_new_key` und
      `OutboxTests.A_sent_entry_cannot_be_edited_until_its_outcome_is_known`.
- [x] `OutboxTests.A_draft_changed_on_the_server_meanwhile_is_a_conflict_and_both_versions_stay`.
- [x] `OutboxTests.A_refused_draft_keeps_the_reason_and_does_not_block_the_next_one`.
- [x] `OutboxTests.The_outbox_survives_a_restart_and_a_cache_rebuild`.
- [x] `OutboxTests.Issuing_confirming_converting_and_booking_are_never_queued` (jede dieser Aktionen wirft ohne Netz, die Tabelle bleibt leer).
- [x] UI-Test `A_draft_made_offline_waits_and_then_is_an_ordinary_draft` (Pille und Fußzeile erscheinen und verschwinden).
- [x] UI-Test `The_conflict_page_compares_both_versions_and_overwrites_nothing`; „Als neuen Entwurf anlegen" ergibt zwei Entwürfe am Fake.
- [x] UI-Test `Disconnecting_with_waiting_drafts_asks_first`.
- [x] Mit dem Schalter aus verhalten sich alle Tests aus D-06 unverändert; Build ohne Warnung, `--self-test` grün, Bilder in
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

## Umsetzung

Stand: Zweig `wp/D-09-offline` auf D-08.

### Was entstanden ist

- `Infrastructure/OutboxStore.cs`: eine SQLite-Datei je Verbindung und Firma, `outbox/<Verbindung>/<Firma>.db`, neben dem Cache und nie darin. Jede Änderung ist eine Transaktion (`journal_mode = TRUNCATE`, `synchronous = FULL`, auf macOS dazu `fullfsync`) und schreibt alle Einträge, die noch fehlen, auch in eine neue Datei.
- `Business/Outbox.cs`, `Outbox.Replay.cs`, `OfflineDrafts.cs`: Speichern, Übertragen, die Handlungen der Person und das Aussehen eines wartenden Entwurfs. Summen kommen aus `MatBiz.Domain`.
- `Pages/OutboxPage.cs` („Nicht übertragen“), `Pages/DocumentComparePage.cs` („Vergleichen“), `Controls/WaitingDraftBar.cs` (Hinweis im Formular), Zeile im Fuß der Seitenleiste (`SyncStateRows`), `EndingHint.cs` (Hinweis beim Beenden), Schalter unter Einstellungen › Erweitert.

### Entscheidungen

- **Ein Eintrag je Beleg**, in jedem Zustand (die Tabelle erzwingt es). Der `Idempotency-Key` ist die Kennung des Eintrags und steht für genau einen Wortlaut: andere Worte bekommen einen neuen Schlüssel, ein gesendeter Eintrag ändert sich nicht, bis der Server geantwortet hat.
- **Vor dem Senden steht „gesendet“ auf der Platte.** Endet das Programm dazwischen, sendet der nächste Start dieselben Worte mit demselben Schlüssel. Hat der Server den Schlüssel nach 24 Stunden vergessen, erkennt er einen neuen Beleg an der Kennung; bei einer Änderung vergleicht der Client den Stand des Servers mit seinen Worten und wertet Gleiches als angekommen, sonst ist es ein Konflikt.
- **Auch ein Speichern mit Netz, dessen Antwort verloren ging, wird ein Eintrag** (mit Schlüssel und Worten jenes Aufrufs). Die Person muss nicht noch einmal speichern.
- **Übertragen wird im Lauf des Abgleichs**, nur für die offene Firma und mit deren Client. Eine Antwort landet deshalb nie in einer anderen Firma. Einträge anderer Firmen warten, bis diese geöffnet werden; „Trennen“ und „Beenden“ zählen sie mit.
- **Eine Antwort über einen Beleg nimmt den Server nicht weg:** 5xx, 413 und Ähnliches zu einem Eintrag lassen die anderen weitergehen, der Eintrag wird beim nächsten Abgleich wieder gesendet. Nur Netzfehler, Zeitüberschreitung, 401 und 429 beenden den Lauf.
- **Konflikt:** Listen und Formular zeigen den Stand des Servers, die eigenen Worte stehen unter „Vergleichen“. „Als neuen Entwurf anlegen“ gibt es auch bei „Nicht angenommen“; zweimal gedrückt entsteht ein Entwurf. Wurde der Beleg am Server gelöscht, bleiben nur „Als neuen Entwurf anlegen“ und „Verwerfen“.
- **Rechte weg oder Modul aus:** ein noch nie gesendeter Entwurf wird „Nicht angenommen“ mit dem Grund. Einer mit offener Antwort bleibt offen, denn er kann schon am Server sein.
- **Offenes Formular:** wird der Eintrag ein gewöhnlicher Entwurf, folgt das Formular, Getipptes bleibt und geht auf den neuen Stand. Während der Aufruf unterwegs ist, ist „Speichern“ aus.
- **Preise ohne Netz:** es gilt der Grundpreis des Artikels aus dem Cache, die Seite sagt „Grundpreis: Preise für Mengen und Kunden kennt nur der Server.“ Ohne bekannten Preis wird die Position erst gespeichert, wenn jemand ihn eintippt. Das gilt auch, wenn die Menge einer Position geändert wird und ihr Preis nicht der Grundpreis ist: „Den Preis für diese Menge kennt nur der Server, trag ihn ein.“
- **Neuer Entwurf ohne Netz:** er beginnt mit der letzten Antwort des Servers auf `…/prepare` (je Belegart im Cache, Daten auf heute verschoben). Hat dieser Computer sie nie bekommen, sagt die Seite in einem Satz, dass es einmal den Server braucht.
- **Dateien:** eine beschädigte Datei und eine eines anderen Kontos werden beiseitegelegt, eine neuere bleibt unberührt; die Seite nennt beides und öffnet den Ordner. „Trennen“ zählt auch solche Dateien und fragt.
- **Anderes Konto an einer Verbindung:** gefragt wird erst nach der Anmeldung, denn erst dann ist das Konto bekannt. Bei „Nein“ wird der neue Schlüssel zurückgegeben und es bleibt beim bisherigen Konto. Dasselbe Konto fragt nichts.
- **Was dieser Computer nicht weiß, bleibt offen.** Währung, Sprache, Steuerfall, E-Rechnung und Belegdatum, die niemand gewählt hat, zeigt die Seite als Vermutung (Währung der Firma) oder als „wie üblich“; gesendet werden sie nie, auch nicht nach der nächsten Änderung. Wechselt der Kunde, gilt nichts mehr, was der Server für den vorigen gesagt hat.
- **Kleinunternehmer:** die Firma sagt es selbst, deshalb zeigen Entwürfe ohne Netz keine Umsatzsteuer. Der Steuerfall bleibt offen, der Server setzt ihn.
- **Ein Konflikt beim Speichern ist kein Speichern.** Das Formular behält Eingabe und Stand, die Worte stehen unter „Vergleichen“, und das nächste Speichern kann nichts überschreiben.
- **„Erneut senden“** gibt dieselben Worte mit neuem Schlüssel ab. Ein offenes Formular gehört weiter dazu.
- **500 nach dem Speichern:** ein neuer Entwurf, der schon einmal unterwegs war, wird vor dem nächsten Senden am Server gesucht. Steht er dort mit denselben Worten, ist er angekommen; mit anderen ist es ein Konflikt. Verglichen wird, was der Server speichert: Rabatte mit zwei Stellen, eine Textposition nur mit ihren Worten.
- **„Verwerfen“ und „Löschen“** meinen den Entwurf, nach dem gefragt wurde. Ist er inzwischen angekommen oder geändert, wird nichts gelöscht und die Seite sagt es.
- **Nicht mehr angemeldet:** Fußzeile und Seite zählen die wartenden Entwürfe weiter und führen zur Anmeldung. Eine Datei, die sich nicht lesen lässt, wird auch dann genannt.
- **Aus einer Firma entfernt:** ihre Entwürfe zählen beim Beenden nicht mehr. Die Seite der Verbindung nennt sie und bietet „Verwerfen“ an; von selbst wird nichts gelöscht, „Trennen“ fragt weiter.
- **„Trennen“** löscht die Entwürfe sofort. Hält etwas die Dateien fest, bleibt eine Marke neben dem Ordner, und der nächste Zugriff oder Start löscht zu Ende, bevor dort etwas Neues entsteht.
- **Bekannt ohne Netz:** Zahlungsbedingungen und Preise werden dann in den Formularen nicht noch einmal angefragt. Öffnet sich eine Firma, holt der Abgleich der Listen die Zahlungsbedingungen immer neu.
- **Schalter aus:** es entstehen keine neuen Einträge, vorhandene werden weiter gezeigt und übertragen.

### Grenzen

- Kopieren, Umwandeln, Preisart mit Positionen umstellen, Scannen in den Beleg, Vorschau, PDF, Drucken und Senden brauchen den Server.
- Ohne Netz kommen Rechnungs- und Lieferanschrift und der Steuerfall eines Kontakts nur so weit mit, wie der Cache sie kennt; das Formular weist darauf hin. Ein Steuerfall, den der Kontakt als Lieferant hat, gilt nicht für den Verkauf. Ohne bekannte Zahlungsbedingungen ist das Skonto 0, denn das Feld kennt kein „offen“.
- Der Grundpreis einer ohne Netz geschriebenen Position bleibt nach dem Übertragen stehen; der Server rechnet Preise eines Entwurfs nicht neu.
- Die Suche findet neue wartende Entwürfe nicht, die Belegliste schon.
- Dass jemand nicht mehr in einer Firma ist, weiß das Programm nur von der offenen Verbindung.
- Beim Herunterfahren des Systems und beim Beenden über das Dock von macOS erscheint der Hinweis nicht. Die Einträge bleiben.

### Abweichungen vom Paket

- Das Übertragen steht in `Outbox.Replay.cs` und wird von `SyncRun` gerufen (seit D-03 gibt es einen Lauf je Firma), nicht in `SyncService` selbst.
- `DocumentService.SaveDraftAsync` bekam den gezeigten Beleg als weiteren Parameter: nur so ist ein anderswo geänderter wartender Entwurf ein Konflikt.
- `Entries` und `Changed` wie beschrieben; dazu kamen `CountOf`, `CountAll`, `Trouble`, `Folder` und `IsOnTheWay` für die Seiten.
- Die Zeile im Fuß ist auch da, wenn eine Datei nicht lesbar ist.
- Der Name ist „Entwurf vom 14.12., 09:41“, das Jahr steht nur dabei, wenn es nicht das laufende ist. In der Liste stehen Tag und Uhrzeit in zwei Zeilen, und die Spalte „Status“ aller Beleglisten ist 16 Punkte breiter, damit „Wartet auf Abgleich“ hineinpasst.
- „Im Browser öffnen“ fehlt bei einem neuen wartenden Entwurf, denn der Server kennt ihn noch nicht.

### Dateien und Bilder

- Tests: `tests/MatBiz.Tests/OutboxTests.cs` und `OutboxTests.Unsaid.cs`, `tests/MatBiz.UiTests/OutboxPageTests.cs` und `OutboxPageTests.Unsaid.cs`; am Fake neu: `FailNextAfterProcessing()`, `ForgetKeys()` (die 24 Stunden sind um), `FaultsAfterProcessing` (500 nach dem Speichern) und `CompanyCurrency`.
- Bilder: `docs/images/quotes-waiting-*.png`, `quote-waiting-*.png`, `outbox-*.png`, `outbox-compare-*.png`, je hell und dunkel.
- Der Selbsttest prüft zusätzlich das Schreiben, Lesen und Löschen wartender Entwürfe.
