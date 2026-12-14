---
id: D-06
title: Belege: Angebote, Aufträge, Rechnungen
phase: D
lane: desktop
repo: MatBizDesktop
size: L
depends: [D-05, V-09]
status: offen
---

# D-06 · Belege: Angebote, Aufträge, Rechnungen

## Ziel

Angebote, Aufträge und Rechnungen lassen sich im Client schreiben, ansehen, ausstellen und stornieren. Positionen werden per Tastatur
erfasst, die Summen rechnet dasselbe Paket wie der Server, und Nummer, PDF und E-Rechnung kommen immer vom Server. Hier zeigt der Client,
warum es ihn gibt: ein Auftrag mit zehn Positionen ohne Maus.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md` (Repo MatBiz), Abschnitte 5.2, 5.3, 5.5 und 7.
- Pakete V-04 (Belegmodell, Zustände, Rechenregeln in `MatBiz.Domain`), V-06 und V-09 (Endpunkte, Aktionen, Rechte), V-07 (PDF und
  Vorschau: `GET /api/apps/v1/{modul}/{belegart}/{appId}/pdf` und `…/preview?page=1`, PNG, Kopfzeile `X-Page-Count`), V-03 (Steuerfälle).
- Mockups `docs/rebuild/mockups/08-desktop-windows.html` (Liste der Rechnungen mit Detailspalte: Vorschau, Fakten, Belegkette) und
  `09-desktop-mac.html` (Auftrag: Reiter, Positionen-Raster, Summen, Karte „Kunde", Aktionszeile).
- MatBillDesktop (`origin/dev`, nur lesend über `git -C ../ThixBill show origin/dev:<Pfad>`):
  - `src/MatBill/Pages/DocumentPages.cs` (Liste), `Pages/DocumentForm.cs` (Reiter, **eine** Aktionszeile, deren Knöpfe je Zustand
    sichtbar sind), `Controls/LineEditor.cs` (`SetLines`, `AddLine`, `Lines`, `Changed`, `ProductsRequested`, `IsReadOnly`, `LineRow`),
    `Controls/PaperView.cs` (`ShowAsync` nimmt Seitenbilder), `Controls/PageActions.cs` (`OpenBytesAsync`), `Dialogs/AskTextDialog.cs`,
  - `src/MatBill.Core/Business/DocumentService.cs` (`New`, `CopyOf`, `SaveDraftAsync`, `ProblemsOf`, `IssueAsync`, `CancelAsync`,
    `PdfAsync`, `PreviewAsync`), `Sources/MatBillSource.cs` (`IssueAsync`, `CancelAsync`, `ReadPdfAsync` gegen den Server),
  - Tests `tests/MatBill.UiTests/WindowTests.cs` (`An_invoice_is_written_in_its_form_previewed_issued_and_paid`,
    `Cancelling_asks_for_a_reason_and_the_list_shows_the_cancellation`), `tests/MatBill.Tests/MatBillTests.cs`
    (`MatBill_gives_numbers_and_pdfs_and_its_company_is_read_only`).

## Umfang

**Sitzung 1: Belegarten, Liste, PDF.**

1. `Business/DocumentKinds.cs`: Eine Belegart im Client ist eine Beschreibung (`Module`, API-Segment, Name in Einzahl und Mehrzahl,
   Zustände mit Pille und Ton, Aktionen je Zustand, Reiter). Angemeldet werden Angebot und Auftrag (`sales`) und Rechnung samt Gutschrift
   und Storno (`invoicing`). Liste und Formular gibt es **einmal** für alle; D-07 meldet später Bestellung und Lieferschein nur an.
2. `Business/DocumentService.cs` (statisch, über `Cache` und `Records`): lesen, Entwurf anlegen und speichern, Aktionen, PDF, Vorschau.
   `CacheKinds.Register` für die Belege. Rechte und Schreibbarkeit prüft der Dienst.
3. `Pages/DocumentListPage.cs` nach `DocumentPages.cs` und Mockup 08: Suche, Auswahl Zustand, Zeitraum, Sortierung; Spalten Nummer (mit
   Betreff darunter), Kunde, Datum, Brutto fett rechts, Status als Pille. Aktionen „Neue Rechnung" (bzw. Angebot, Auftrag), „PDF öffnen",
   „Drucken", „Senden" (nur mit dem Feature des Versands, prüfen: Name in V-11); Pager rechts.
4. Detailspalte rechts (340 breit, ab 1180 px Fensterbreite, sonst weg): Art und Nummer, „Öffnen", Vorschaubild der ersten Seite, Fakten
   (Kunde, Datum, fällig, Brutto mit Netto, Status, E-Rechnung) und die Belegkette mit Sprung zum Vorgänger und Nachfolger. Sie ist nur
   Lesen; bearbeitet wird auf der eigenen Seite. Enthält die MatDesktop-Kopie „Liste mit Detail" (U-06 fertig), wird das genommen.
5. PDF und Vorschau: `DocumentService.PdfAsync(id)` und `PreviewAsync(id, page)` rufen die Endpunkte aus V-07. Für ausgestellte Belege
   liegen PDF und Seitenbilder danach unter `<Datenordner>/cache/<connectionId>/files/` (Schlüssel: Id und Revision) und sind ohne Netz
   da; Entwürfe werden nie zwischengespeichert. „PDF öffnen" übergibt die Datei dem Programm des Systems (`PageActions.OpenBytesAsync`).

**Sitzung 2: Formular und Positionen.**

6. `Controls/LineEditor.cs` aus der Vorlage übernehmen und auf das Raster des Mockups bringen: Pos, Artikel (mit Nummer darunter), Menge,
   Einheit, Einzelpreis, Rabatt, USt, Gesamt; unten die Zeile „Artikel suchen oder scannen …". Tab springt zur nächsten Zelle, Eingabe in
   der letzten Zelle legt eine neue Position an, Strg/⌘+Entf löscht die Zeile, Alt+↑/↓ verschiebt sie. Die Artikelzelle sucht beim Tippen
   in `ItemService.List`; die Wahl füllt Text, Einheit, Steuerfall und Preis (`ItemService.PriceFor` mit Menge und Gruppe des Kunden).
   Freitext ohne Artikel bleibt erlaubt. Enthält die MatDesktop-Kopie das Positionen-Raster (U-06 fertig), wird das genommen.
7. Summen: netto, je Steuersatz, brutto; Umschalter Netto/Brutto. Gerechnet wird ausschließlich mit den Belegregeln aus `MatBiz.Domain`
   (`DocumentMath.Totals` und `CashDiscount.Of` aus V-04; Steuer je Satz einmal auf die Summe gerundet). Die Spalte USt entfällt, wenn der Steuerfall keine Steuer
   ausweist (§ 19, § 13b …); dann steht der Pflichthinweis des Steuerfalls unter den Summen. Nach dem Speichern gelten die Zahlen des Servers.
8. `Pages/DocumentForm.cs` nach der Vorlage und Mockup 09: Kopf mit Art, Nummer und Pille, darunter „an <Kunde> · vom <Datum>". Reiter
   Positionen, Kopf (Kunde, Anschriften, Datum, Steuerfall, Zahlungsziel, Skonto, Texte), Lieferung (nur Auftrag), Vorschau (`PaperView`
   mit den Seitenbildern des Servers), Verlauf. Rechts die Karte „Kunde". Ein ausgestellter Beleg ist ganz gesperrt (`IsReadOnly`).
9. Speichern eines Entwurfs: `PUT` mit `revision`; 409 und Fehler am Feld wie in D-05. Was der Client an einem Beleg oder einer Position
   nicht kennt (Zusatzfelder von Erweiterungen), schickt er unverändert zurück (V-04: `Fields` am Beleg und an der Position,
   `Extensions` an der Position als JSON je Erweiterungs-Id).

**Sitzung 3: Aktionen, Drucken, Anschluss.**

10. Aktionen über `Records.ActionAsync` (`POST …/{appId}/actions/{action}`), nie ohne Netz: „Ausstellen" (Rückfrage: „Danach lässt sich der Beleg nicht mehr ändern."),
    „Stornieren" bzw. „Gutschrift" (fragt mit `AskTextDialog` nach dem Grund; der Gegenbeleg erscheint in der Liste), Angebot „Annehmen",
    „Ablehnen", „Auftrag anlegen"; Auftrag „Bestätigen", „Rechnung" (auch über einen Teil: Auswahl der offenen Mengen), „Duplizieren".
    Welche Aktion ein Beleg erlaubt, sagt der Server in `DocumentDto.Actions` (V-04); der Client zeigt nur diese Knöpfe.
11. „Drucken": `Platform/Printing.cs` druckt den gespeicherten Beleg auf dem Standarddrucker, nach einer Rückfrage, die den Drucker nennt.
    Windows: Seitenbilder des Servers in 300 dpi über `System.Drawing.Printing` (`preview` liefert 72 bis 300 dpi, V-07; prüfen: ob
    das Paket das Trimmen übersteht; der Selbsttest deckt es ab). macOS: das PDF an `/usr/bin/lpr`.
12. Anschluss: Zähler an „Angebote" (offene) und „Rechnungen" (überfällige, rot) über `NavEntry.Badge`; am Kontakt der Reiter „Belege"
    und die Aktionen „Neues Angebot", „Neue Rechnung"; `PageRegistry.Register` für die drei Listen.
13. `SampleCompany` und `FakeMatBiz`: die Belege der Mockups (RE-2026-0423 bis 0431, AU-2026-0297, AN-2026-0176), Endpunkte samt
    `actions/{action}` (`issue` vergibt bei Rechnungen die nächste Nummer, `cancel`), `pdf`, `preview`; der Fake rechnet mit demselben Domain-Paket. `Snapshot`: drei Listen,
    Formular Entwurf, Formular ausgestellt, Vorschau; je hell und dunkel.

### Dienste (Business)

- `DocumentService`: `List(kind, DocumentFilter)`, `Find(id)`, `New(kind, contactId?)`, `CopyOf(id)`, `TotalsOf(draft)`, `ProblemsOf(draft)`,
  `SaveDraftAsync(draft)`, `DeleteDraftAsync(id)`, `IssueAsync(id)`, `CancelAsync(id, reason)`, `ConvertAsync(id, target, lines?)`,
  `PdfAsync(id)`, `PreviewAsync(id, page)`, `ChainOf(id)`, `WebUrlOf(id)`.
- `Printing`: `DefaultPrinter`, `PrintDocumentAsync(id)`.

### Schnittstellen

| | |
|---|---|
| Seiten | „Angebote", „Aufträge", „Rechnungen" (je Liste mit Detailspalte und Formular) |
| API (genutzt) | `/api/apps/v1/sales/quotes`, `…/sales/orders` (V-06), `/api/apps/v1/invoicing/invoices` (V-09), je `GET/POST`, `GET/PUT/DELETE {id}`, `POST {id}/actions/{action}` (erlaubte Aktionen in `DocumentDto.Actions`), `POST {id}/counter`, `POST from`, `GET {id}/chain`; `GET …/{id}/pdf`, `GET …/{id}/preview?page=` (V-07) |
| Tasten | Tab/Umschalt+Tab Zelle · Eingabe neue Position · Strg/⌘+Entf Zeile löschen · Alt+↑/↓ verschieben · Strg/⌘+S speichern · Strg/⌘+P drucken |

## Nicht im Umfang

- Zahlung erfassen, offene Posten, Mahnungen (V-10) und Versand mit Vorlage (V-11): Der Client zeigt den Zustand; die Seiten öffnen im Browser.
- Lieferscheine und Bestellungen als Belegarten, Karte „Lager" neben den Positionen: D-07.
- Drucker je Belegart, Druck gleich beim Ausstellen, Etiketten, Scanner in der Positionszeile („Scanner bereit"): D-08.
- Entwürfe ohne Netz: D-09. Positionen-Raster und „Liste mit Detail" als Bausteine von MatDesktop: U-06.
- PDF oder E-Rechnung im Client erzeugen: nie. QuestPDF und ZUGFeRD-csharp kommen nicht in dieses Repo.

## Fertig, wenn

- [ ] `DocumentTests.The_client_totals_equal_the_servers_for_every_sample_document` (auch brutto erfasst, mit Rabatt, zwei Sätzen, § 19).
- [ ] `DocumentTests.The_server_gives_the_number_and_the_pdf` (nach dem Test der Vorlage): Vor dem Ausstellen hat eine Rechnung keine
      Nummer; Angebot und Auftrag tragen sie schon als Entwurf (`NumberAt.Created`, V-04).
- [ ] `DocumentTests.An_issued_document_cannot_be_changed_here` und `DocumentTests.Unknown_extension_data_survives_a_save`.
- [ ] `DocumentTests.Issuing_and_cancelling_are_refused_offline` und `DocumentTests.An_issued_pdf_is_readable_offline_a_draft_is_not`.
- [ ] UI-Test `An_order_with_four_lines_is_typed_without_the_mouse` (Tastenfolge wie im Hinweis des Mockups, Summen stimmen).
- [ ] UI-Test `An_invoice_is_written_in_its_form_previewed_and_issued` (nach dem Test der Vorlage, ohne Zahlung).
- [ ] UI-Test `Cancelling_asks_for_a_reason_and_the_list_shows_the_counter_document`.
- [ ] UI-Test `An_order_becomes_an_invoice_in_parts_and_the_chain_shows_both`.
- [ ] UI-Test `The_detail_pane_follows_the_selection_and_hides_on_a_narrow_window`.
- [ ] `PrintingTests.The_print_job_names_the_default_printer_and_has_one_page_per_preview` (Drucker als Attrappe, kein echter Druck).
- [ ] Alle neuen Seiten in `Every_page_opens_in_light_and_dark` und „keine eigene Farbe"; Bilder in `docs/images`.
- [ ] Build ohne Warnung auf Windows und macOS, `--self-test` grün (mit Druckweg), `CLAUDE.md` nachgeführt.

## Hinweise

- **Eine Rechenregel.** Weicht eine Summe im Client von der des Servers ab, ist das ein Fehler im Domain-Paket oder in seiner Version,
  nie ein Anlass, im Client zu runden. `MatBizDomainVersion` und der Server müssen dieselbe Hauptversion haben; `me` nennt die Version
  des Servers (prüfen: K-16), und bei einem Unterschied warnt der Client unter „Verbindungen".
- Der Kunde steht im Entwurf als Verweis; die Momentaufnahme (Anschrift, Texte, Preise) schreibt der Server beim Speichern und Ausstellen.
- `LineEditor` hat in der Vorlage 370 Zeilen und eine Zeile je `LineRow`; bei vielen Positionen zählt, dass Zeilen einmal gebaut werden.
- Die Karte „Kunde" zeigt offene Posten nur mit dem Feature der Zahlungen; ohne es entfällt die Zeile, statt „0,00 €" zu behaupten.
- Ein Beleg gehört zu genau einer Firma. Wechselt die Firma, schließt ein offenes Formular nach Rückfrage.
