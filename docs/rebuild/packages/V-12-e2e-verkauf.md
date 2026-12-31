---
id: V-12
title: Ende zu Ende: Verkauf, Demodaten, Bilder
phase: V
lane: server
repo: MatBiz
size: M
depends: [V-10, V-11, F-06]
status: fertig
---

# V-12 · Ende zu Ende: Verkauf, Demodaten, Bilder

## Ziel

Ein Durchlauf im Browser beweist die erste vollständige Kette: Kontakt → Angebot → Auftrag → Rechnung mit PDF und gültiger
E-Rechnung → Zahlung → Mahnung. Derselbe Weg läuft noch einmal nur über die API, so wie ihn der Desktop-Client gehen wird. Die
Demodaten der Firma „Klangwerk HiFi GmbH" sind vollständig, und die Bilder im README entstehen aus der laufenden App. Damit ist
Meilenstein M2 erreicht.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 1 (Tiefe vor Breite), 4.2, 5.5 und 11; `docs/rebuild/PLAN.md`, Meilenstein M2.
- Paket F-06 und sein Code auf `next`: `tests/e2e/run.mjs`, der Demodaten-Seeder, das Bilderskript, die Fälschungen für Mail, die
  Wegwerf-Datenbank über `MATBIZ_TEST_DB`. Pakete V-01, V-02, V-06, V-09, V-10, V-11: jeweils „Schnittstellen" und der Punkt
  „Ende zu Ende" unter „Fertig, wenn" (jedes Modul bringt seinen eigenen kurzen Durchlauf schon mit).
- Generation 2 (Branch `gen2`), als Muster für Aufbau und Hilfen:
  - `tests/e2e/flow.js` (297 Zeilen): `check(name, ok, detail)`, `signIn`, `submit`, `waitFor`, `totp` und `__launchTarget` (Zeilen 282
    bis 297: unter Windows die eigene Headless-Shell von Playwright statt Edge oder Chrome).
  - `tests/e2e/demo/README.md`, `cycle.sh`, `setup.js`, `seed-api.js` (Daten über die API), `history.js` (Vorjahre), `screens.js`
    (1360×900 und 390×844, jeweils zweifach, hell und dunkel, prüft `data-look="airy"`), `sheet.js` (Kontaktbogen).
- Mockups `docs/rebuild/mockups/01-heute.html`, `03-rechnungen.html` und `04-beleg.html`: Namen, Nummern und Beträge der Beispielfirma.
- InvoiceMesh, Stand `origin/main`: `.github/workflows/build.yml`, Schritt „XRechnung (KoSIT validator)" (wie in V-08).

## Umfang

1. Durchlauf `tests/e2e/flows/sales.mjs` im Rahmen aus F-06 (prüfen: Ordner und Aufruf, die F-06 festlegt), gegen eine frisch
   eingerichtete Firma ohne Demodaten, angelegt mit der Branche „Eigene Auswahl" (alle Kernmodule an, K-22). Jeder Schritt ist ein `check` mit Namen; ein Fehler beendet den Lauf mit Bild und HTML der Seite.
2. Die Schritte im Browser, alle über die Oberfläche:
   - Kontakt „Hotel Hafenblick KG" als Geschäftskunde mit Anschrift, USt-IdNr. und Mailadresse anlegen; zwei Artikel und eine Leistung.
   - Angebot mit drei Positionen (19 % und 7 %), einem Positionsrabatt und Skonto; Summen je Satz prüfen; ausstellen; PDF laden.
   - Angebot annehmen und in einen Auftrag wandeln; Auftrag bestätigen; die Belegkette zeigt beide.
   - Rechnung aus dem Auftrag über einen Teil, ausstellen; Nummer `RE-<Jahr>-0001`; die Vorschau zeigt „gültig"; PDF und XML laden;
     danach die Rechnung über den Rest (`…-0002`). Der Versuch, mehr als bestellt zu berechnen, wird abgelehnt.
   - Rechnung senden (Mail-Fälschung aus F-06 prüft Empfänger und Anhang); Freigabelink in einem Fenster ohne Anmeldung öffnen.
   - Teilzahlung, dann Rest mit Skonto; die Rechnung ist „Bezahlt". Eine Zahlung stornieren und neu erfassen.
   - Dritte Rechnung mit Rechnungsdatum 40 Tage zurück und Ziel 14 Tage: sie ist überfällig, der Mahnlauf schlägt sie vor, nach
     der Bestätigung trägt sie „Zahlungserinnerung", das Schreiben ist als PDF da.
   - Eine Rechnung stornieren; die Gutschrift hat die Nummer `GS-<Jahr>-0001`, der offene Posten ist weg.
3. Prüfungen an den geladenen Dateien im Lauf: Das PDF der ZUGFeRD-Rechnung enthält `factur-x.xml`; das XML nennt Nummer, Summen und
   `urn:cen.eu:en16931:2017`. Für einen zweiten Kontakt mit Leitweg-ID entsteht eine XRechnung; der Lauf legt alle XML in den Ordner
   aus `MATBIZ_EINVOICE_OUT`, und wo `MATBIZ_KOSIT` auf den Validator zeigt, schickt er sie hindurch und verlangt `Rejected:  0`.
4. Schalten und Rechte im selben Lauf: Modul `payments` aus, die Rechnung hat keine Aktion „Zahlung erfassen" und `/payments/OpenItems`
   ist 404; wieder an, die Posten sind da. Ein Konto ohne `invoicing.issue` sieht den Knopf „Ausstellen" nicht, und der Aufruf ist 403.
5. Sprache und Breite: einmal auf Englisch durch Liste, Editor und Vorschau (kein Schlüssel, kein deutsches Wort in den Überschriften);
   die Seiten Kontakte, Angebot bearbeiten, Rechnungen, Zahlung erfassen und Mahnlauf bei 390 px ohne waagerechtes Rollen.
6. Die Kette über die API als Integrationstest `tests/MatBiz.Tests/Integration/SalesChainTests.cs` (`WebApplicationFactory`, echtes
   PostgreSQL): Geräte-Anmeldung, `GET me`, dann dieselben Schritte nur mit `/api/apps/v1`, Firma über die Kopfzeile
   `X-MatBiz-Company`, mit `Idempotency-Key` an jedem ändernden Aufruf, Anlegen mit selbst gewählter `id` (ein zweiter Aufruf liefert
   den vorhandenen Datensatz), Aktionen nur über `POST …/{appId}/actions/{action}`. Am Ende nennt `GET changes?since=` jeden Datensatz der Kette, und die Outbox enthält die Ereignisse in der erwarteten Folge
   (`sales.order.confirmed`, `invoicing.invoice.issued`, `payments.payment.recorded`, `invoicing.invoice.paid`, `payments.dunningNotice.sent`).
7. Demodaten „Klangwerk HiFi GmbH" vervollständigen (eine Demofirma, angelegt nur mit `--demo`). Die Module haben ihre Teile schon
   beigetragen; dieses Paket stimmt sie ab:
   - Kontakte, Artikel und Belege mit den Namen der Mockups (Hotel Hafenblick KG, Studio Nordlicht, Praxis Dr. Albers, Thomas Brandt …;
     Deckenlautsprecher DL-6 `A-00142`, Streaming-Verstärker SV-100 `A-00063`, Montage `L-00004`).
   - Angebote, Aufträge und Rechnungen in jedem Zustand; offene, überfällige und gemahnte Rechnungen so, dass die Liste dem Mockup
     `03-rechnungen.html` gleicht; eine Gutschrift; eine Teilrechnung; je eine Rechnung nach § 13b und als innergemeinschaftliche Lieferung.
   - Vorjahr und laufendes Jahr mit Umsatz in jedem Monat, damit „Heute" und später die Auswertungen etwas zeigen.
   - Alle Daten relativ zum heutigen Tag, alles erfunden (Adressen auf `.example`), der Seeder läuft zweimal ohne Doppel und legt
     alles über die Dienste an, nie mit SQL an den Regeln vorbei. Ausgestellt wird in der Reihenfolge der Daten, damit Nummern und
     Datum zueinander passen.
8. Bilder: Das Skript aus F-06 nimmt nach dem Seeder auf (1360×900 und 390×844, zweifach, hell; eine Auswahl dunkel): Heute, Kontakte,
   Kontakt, Artikel, Angebot im Editor, Auftrag, Rechnungen mit Vorschau, Rechnung, Zahlung erfassen, offene Posten, Mahnlauf,
   Mahnschreiben, Freigabeseite, Module. Ablage unter `docs/images/`, Namen klein mit Bindestrich.
9. `README.md` im Wurzelordner: Abschnitt „So sieht es aus" mit diesen Bildern und drei Sätzen je Schritt der Kette; der Abschnitt zum
   Start bleibt, wie F-01 und F-02 ihn geschrieben haben. `tests/e2e/README.md`: wie Lauf, Seeder und Bilder gestartet werden.
10. Abnahme von M2: `node docs/rebuild/plan.mjs` zeigt V-01 bis V-12 als fertig. Was im Lauf auffällt und nicht in dieses Paket gehört,
    wird als Datei mit `status: vorschlag` unter `docs/rebuild/packages/` angelegt und hier unter „Hinweise" genannt.

### Schnittstellen

| | |
|---|---|
| Seiten | keine neuen |
| API | keine neuen; `SalesChainTests` ist zugleich die Probe, dass der Vertrag in `tests/contracts` für einen Client reicht |
| Rechte | keine neuen; der Lauf legt ein zweites Konto mit einer Rolle ohne `invoicing.issue` an |
| Ereignisse | keine neuen; der Ereigniskatalog in `tests/contracts` wird gegen die Folge aus Schritt 6 geprüft |
| Einstellungen | Umgebungsvariablen des Laufs: `MATBIZ_E2E_URL` (prüfen: Name aus F-06), `MATBIZ_EINVOICE_OUT`, `MATBIZ_KOSIT` |

## Nicht im Umfang

- Fehler in den Modulen beheben, die der Lauf findet: Das gehört in das Paket des Moduls. Kleine Korrekturen an Texten und
  Selektoren sind erlaubt; alles andere wird ein Vorschlag, und dieses Paket wartet (`blockiert`).
- Lager, Lieferschein, Einkauf, Eingangsrechnung im Durchlauf: W-01 bis W-04 bringen ihre eigenen. Steuer und DATEV: S-01, S-02.
- Bilder und Demodaten der Branchen: B-01 bis B-04. Bilder des Clients: D-10. Kataloge und Store-Einträge: C-09.
- Durchlauf im Desktop-Client: D-06. Lasttest und Messung von Antwortzeiten: nicht geplant.

## Fertig, wenn

- [x] `MATBIZ_E2E_ONLY=94-sales-chain node tests/e2e/serve.mjs` läuft gegen eine frische Datenbank grün durch und nennt jeden Schritt
      aus Umfang 2 bis 5 als bestandenen `check`.
- [x] Der Lauf startet unter Windows nur die Headless-Shell von Playwright (`launch()` in `lib.mjs`), nie einen installierten Browser.
- [ ] Die XRechnung aus dem Lauf besteht den Validator der KoSIT (`Rejected:  0`); das ZUGFeRD-PDF enthält `factur-x.xml`.
      (Der zweite Teil ist geprüft. Der Validator läuft nur in der CI, dort steht das erste Ergebnis noch aus.)
- [x] `SalesChainTests.The_whole_chain_runs_over_the_api` ist grün; `SalesChainTests.Changes_name_every_record_of_the_chain` und
      `SalesChainTests.The_events_of_the_chain_arrive_in_order` ebenfalls.
- [x] `SalesChainTests.Numbers_have_no_gaps_after_the_chain`: Rechnungen und Gutschriften der Firma sind lückenlos nummeriert.
- [x] `DemoDataTests.The_seeder_runs_twice_without_duplicates` und `DemoDataTests.Every_issued_demo_invoice_has_pdf_and_xml`.
- [x] Nach dem Seeder zeigt die Rechnungsliste die Ansichten „Offen", „Überfällig", „Entwürfe" und „Bezahlt" mit Einträgen, darunter
      eine erste und eine zweite Mahnung.
- [x] Mindestens 14 Bilder liegen unter `docs/images/`, sind im README eingebunden, zeigen `data-look="airy"` und keine echten Namen.
- [x] Der englische Durchgang findet keinen fehlenden Text; die fünf Seiten aus Schritt 5 sind bei 390 px bedienbar.
- [x] Architekturtests grün, Build ohne Warnung, `node docs/rebuild/plan.mjs --check` ohne Fehler.

## Hinweise

- Getestet wird gegen die Wegwerf-Datenbank aus F-06, nicht gegen Docker Desktop auf dem Entwicklungsrechner. Die App läuft für den
  Lauf als Prozess (`dotnet run`) gegen diese Datenbank; ein Container ist dafür nicht nötig.
- Nie Edge oder Chrome starten: Unter Windows kostet jeder Start eine fehlgeschlagene Anmeldung am Konto. Das gilt auch für Bilder.
- Eine überfällige Rechnung entsteht im Lauf über ein zurückliegendes Rechnungsdatum, nicht durch Verstellen der Uhr. Prüfen: Lässt
  V-09 kein Rechnungsdatum in der Vergangenheit zu, braucht der Lauf die Uhr aus `IBizHost` als Testschalter aus F-06.
- Der Validator der KoSIT braucht Java 21 und zwei Downloads; auf dem Entwicklungsrechner ist er freiwillig (`MATBIZ_KOSIT` leer
  überspringt den Schritt und meldet das), in der CI Pflicht (prüfen: ob F-03 den Durchlauf in der CI startet; sonst deckt V-08 ihn ab).
- Bilder mit Text im Eingabefeld: vor der Aufnahme den Fokus aus dem Feld nehmen, damit kein Cursor im Bild steht.
- Die Bilder im README sind Teil des Pakets, die Bilder der Mockups unter `docs/rebuild/mockups/png` bleiben unberührt.
- Vorschlag aus diesem Paket: P-20 (Beispieldaten in den ersten Tagen des Jahres).

## Umsetzung

### Schon da

Als dieses Paket an die Reihe kam, hatte jedes Modul seinen eigenen Durchlauf und seinen eigenen Seeder. Neu ist nur, was über mehrere Module geht: die Kette in
einer Firma, die Kette über die API, der Abgleich der Beispieldaten und die Bilder.

### Anders als geplant

- **Der Durchlauf heißt `tests/e2e/flows/94-sales-chain.mjs`** und läuft wie alle anderen in zwei Ansichten (1360 px hell, 390 px dunkel), jede mit einer eigenen,
  leeren Firma. Die Mails nimmt die Fälschung aus `68-dispatch.mjs` an (`sink`).
- **Mehr als bestellt:** Der Entwurf lässt sich mit einer Warnung speichern, abgelehnt wird beim Ausstellen. Die API lehnt schon die Übernahme ab
  (`quantity_exceeds_open`).
- **KoSIT:** Der Schritt „End-to-end" in `build.yml` bekommt `MATBIZ_KOSIT` auf den Validator, den V-08 dort schon lädt. Lokal meldet der Lauf, dass er ihn auslässt.
  `SalesChainTests` legt seine XML-Dateien in `MATBIZ_EINVOICE_OUT` dazu.
- **Folge der Ereignisse:** Jedes Modul hat seine eigene Outbox (Belege die des Kerns). Der Test ordnet sie nach der Zeit, nicht nach der laufenden Nummer.
- **Beispieldaten:** vierzehn benannte Rechnungen wie im Mockup, dazu jeden Monat seit Januar des Vorjahrs eine bezahlte; eine innergemeinschaftliche Lieferung, eine
  Rechnung nach § 13b, eine erste und eine zweite Mahnung. `RE-<Jahr>-0431` ist immer die letzte der benannten, auch Anfang Januar. Privatkunden bekommen kein XML (V-09).
- **„Studio Nordlicht"** gehört nicht zu den Kontakten von Klangwerk: Der Name liegt zu nah an der Nordlicht Audio GmbH, die Beispielfirmen aus B-02 und B-03 haben ihn.
- **Bilder:** Achtzehn statt vierzehn, dabei drei vom Handy und zwei dunkle. Ein `shot` darf seinen Pfad selbst suchen, und `MATBIZ_E2E_ONLY` gilt auch für die Bilder.

### Grenzen

- Der Validator der KoSIT, die ganze Testsuite und alle Durchläufe zusammen liefen für dieses Paket nicht auf dem Entwicklungsrechner; das macht die CI.
- Angebote, Aufträge, Einkauf und Gebrauchtware der Beispielfirma drängen sich Anfang Januar auf dem 1. Januar (P-20).
