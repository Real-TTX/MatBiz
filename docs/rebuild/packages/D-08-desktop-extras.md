---
id: D-08
title: Drucken, Etiketten, Scanner, Eingangsordner
phase: D
lane: desktop
repo: MatBizDesktop
size: M
depends: [D-07, W-04]
status: offen
---

# D-08 · Drucken, Etiketten, Scanner, Eingangsordner

## Ziel

Vier Dinge, die der Client besser kann als der Browser: Belege ohne Rückfrage auf dem richtigen Drucker ausgeben, Etiketten für Artikel
drucken, Barcodes mit dem Handscanner einlesen und einen Ordner beobachten, dessen Dateien als Eingangsrechnungen zum Server gehen.
Dazu kommen Hinweise am Bildschirmrand. Alles hängt am Rechner, nicht am Konto: Die Einstellungen bleiben auf diesem Computer.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md` (Repo MatBiz), Abschnitt 7 („Was der Client besser kann als der Browser").
- Im eigenen Repo: `Platform/Printing.cs` und `DocumentService` (D-06), `LineEditor` (D-06), `StocktakeForm` (D-07),
  `SettingsPage`, `TrayBehavior.cs`, `Records` und `SyncService` (D-03).
- Pakete V-07 (`preview?page=` als PNG, `pdf`), W-04 (`POST /api/apps/v1/purchasing/invoices/import`, Dubletten über Datei-Hash und
  `ExternalNumber`, Rechte), V-02 (Barcode-Feld des Artikels: `Gtin`), K-17 (Benachrichtigungen).
- MatBillDesktop (`origin/dev`, nur lesend): `src/MatBill/Pages/ExpensePages.cs` (Dateien auf die Seite ziehen: `DragDrop.DropEvent`,
  `ExpenseService.CreateFromFileAsync`), `src/MatBill/Tray/TrayIcon.cs`, `src/MatBill/TrayBehavior.cs`.
- MatDesign (`origin/dev`): `src/MatDesktop/Tray/MatNotification.cs` (`MatNotification.Show(title, text, isWarning, onClick)`, 360 breit,
  7 Sekunden), `docs/DESKTOP.md` (Regeln TRAY).

## Umfang

1. **Drucken ohne Rückfrage.** Neuer Reiter „Drucken" in den Einstellungen: je Belegart (Angebot, Auftrag, Rechnung, Lieferschein,
   Bestellung) Drucker, Papierfach, Anzahl der Exemplare und der Schalter „Beim Ausstellen drucken". Ist für eine Belegart ein Drucker
   gewählt, druckt „Drucken" sofort; sonst bleibt die Rückfrage aus D-06. `Printing` bekommt `Printers()`, `SourcesOf(printer)` und
   `PrintDocumentAsync(id, PrintOptions)`. Windows: `System.Drawing.Printing` (`PrinterSettings.InstalledPrinters`, `PaperSources`,
   `Copies`). macOS: `lpstat` für die Liste, `lpr -P <Drucker> -# <Anzahl>` für den Auftrag (prüfen: Option für das Papierfach; fehlt
   sie, entfällt das Feld unter macOS).
2. **Druck beim Ausstellen:** Nach einem erfolgreichen `IssueAsync` stößt das Formular den Druck an. Ein gescheiterter Druck ändert am
   Beleg nichts und nimmt nichts zurück; er erscheint als Hinweis mit „Erneut drucken". Druckaufträge laufen nacheinander im Hintergrund
   (`Business/PrintQueue.cs`), das Fenster wartet nicht.
3. **Barcodes** als reine Funktionen in `src/MatBiz.Core/Business/Barcodes.cs`: EAN-13 (mit Prüfziffer) und Code 128 (Satz B, mit
   Prüfzeichen) als Folge von Strichbreiten, ohne fremde Bibliothek. Sie dienen dem Etikett und werden gegen bekannte Muster getestet.
4. **Etiketten.** `Business/LabelFormats.cs` führt die Formate als Daten (Name, Breite und Höhe in Millimetern, Felder); mitgeliefert
   werden drei (Vorschlag: 57 × 32, 62 × 29 und 100 × 50 mm). `Controls/LabelView.cs` zeichnet ein Etikett als Avalonia-Steuerelement
   (Name, Artikelnummer, Preis brutto, Barcode; ohne Barcode-Wert der Code 128 der Artikelnummer) und rendert es mit 300 dpi als Bild; so
   entstehen Vorschau, Druck und Testbild aus demselben Code. Die Seite `LabelPage` („Etiketten", erreichbar aus der Artikelliste und dem
   Artikel): Artikel wählen, Anzahl je Artikel, Format, Etikettendrucker (eigene Einstellung), Vorschau, „Drucken".
5. **Scanner.** `Business/ScanDetector.cs` erkennt einen Scan an der Tastatur: mindestens sechs Zeichen, weniger als 30 ms zwischen den
   Tasten, Abschluss mit Eingabe. Getipptes ist kein Scan. Das Hauptfenster hört mit und meldet `Scanned(code)` an die offene Seite:
   - Positionen-Raster: Der Artikel kommt als neue Position; steht er schon in einer Zeile, steigt deren Menge um eins. Über dem Raster
     steht „Scanner bereit" (Mockup `09-desktop-mac.html`).
   - Inventurliste (D-07): Die Zeile des Artikels bekommt den Fokus, die Zählmenge steigt um eins.
   - Lager, Artikel, Suche: Der Artikel wird geöffnet.
   `ItemService.FindByCode(code)` sucht im Cache nach Barcode und Artikelnummer. Ein unbekannter Code ist ein Satz in der `InfoBar`
   („Kein Artikel mit dem Code …"), kein Dialog, der den nächsten Scan verschluckt.
6. **Hinweise.** `Business/Notices.cs` zeigt `MatNotification` für: neue Benachrichtigungen des Servers (prüfen: ob K-17 sie in `changes`
   führt oder einen eigenen Endpunkt hat; ohne Weg dorthin entfällt dieser Teil), Ergebnis des Eingangsordners, gescheiterten Druck,
   verlorene Verbindung. Ein Klick öffnet den Datensatz. Schalter „Hinweise anzeigen" unter Einstellungen › Allgemein (an). Mit
   „Anwendung ins Tray minimieren" kommen Hinweise auch bei geschlossenem Fenster, sonst nur, solange das Programm läuft.
7. **Eingangsordner.** Reiter „Eingangsordner" in den Einstellungen, je Verbindung und Firma: Ordner wählen, an/aus, letzter Lauf.
   `Business/InboxFolderService.cs` beobachtet den Ordner (`FileSystemWatcher` und zusätzlich alle 60 Sekunden ein Durchlauf, weil
   Netzlaufwerke Ereignisse verlieren), wartet, bis eine Datei zwei Sekunden unverändert und zu öffnen ist, und lädt PDF und XML über
   `POST /api/apps/v1/purchasing/invoices/import` hoch (prüfen: Feldname und erlaubte Arten in W-04), mit dem SHA-256 der Datei als
   `Idempotency-Key`. Danach:
   - angenommen oder als Dublette erkannt: Die Datei wandert nach `Erledigt/<Jahr>-<Monat>/`.
   - abgelehnt: nach `Fehler/`, daneben eine Textdatei mit dem Satz des Servers.
   - ohne Netz: Die Datei bleibt liegen und geht beim nächsten Durchlauf hoch. Es wird nie eine Datei gelöscht.
   Dateien, die man auf die Seite „Einkauf" zieht, nehmen denselben Weg. Voraussetzung ist das Modul `purchasing` mit dem Recht
   `purchasing.invoices.write` (W-04); sonst ist der Reiter gesperrt und sagt, warum.
8. `Snapshot`: Einstellungen „Drucken" und „Eingangsordner", die Seite „Etiketten" mit Vorschau, ein Etikett je Format als eigenes Bild,
   ein Hinweis; je hell und dunkel. `FakeMatBiz` bekommt `invoices/import` (merkt sich Hash und Schlüssel, kann ablehnen).

### Dienste (Business)

- `Printing`: `Printers()`, `SourcesOf(printer)`, `PrintDocumentAsync(id, options)`, `PrintImagesAsync(images, printer, size)`;
  `PrintQueue`: `Enqueue(job)`, `Jobs`, Ereignis `Failed`.
- `Barcodes`: `Ean13(digits)`, `Code128(text)`, `IsEan13(text)`; `LabelService`: `Formats`, `RenderAsync(item, format)`, `PrintAsync(items, format)`.
- `ScanDetector`: `Feed(key, time)`, Ereignis `Scanned`; `ItemService.FindByCode(code)`.
- `InboxFolderService`: `Start()`, `Stop()`, `RunOnceAsync()`, `Status`; `Notices`: `Show(notice)`.

### Schnittstellen

| | |
|---|---|
| Seiten | Einstellungen › „Drucken", › „Eingangsordner"; Seite „Etiketten" |
| API (genutzt) | `GET …/{id}/pdf`, `GET …/{id}/preview?page=` (V-07); `POST /api/apps/v1/purchasing/invoices/import` (W-04) |
| Einstellungen (dieser Computer) | Drucker, Fach, Exemplare und „Beim Ausstellen drucken" je Belegart; Etikettendrucker und Format; „Hinweise anzeigen"; Eingangsordner je Verbindung und Firma |

## Nicht im Umfang

- Der einfache Druck mit Rückfrage und „PDF öffnen": D-06. Inventurliste selbst: D-07.
- Eingangsrechnungen lesen, prüfen, freigeben: W-04 (Server); im Client gibt es dafür keine Seite, der Hinweis öffnet den Browser.
- Etiketten mit Seriennummer oder Charge: E-02 hat im Client kein Paket. Versandetiketten: E-03.
- Kassenbon, Bondrucker, Kundenanzeige: E-10 und X-05. Mehrere Fenster (ARCHITECTURE 7): X-07.
- Einstellungen des Druckers auf andere Rechner übertragen: nicht vorgesehen.

## Fertig, wenn

- [ ] `PrintTests.Each_document_kind_goes_to_its_printer_with_its_copies` (Drucker als Attrappe).
- [ ] `PrintTests.Issuing_prints_when_the_option_is_on_and_a_failed_print_changes_nothing_on_the_document`.
- [ ] `BarcodeTests.Ean13_and_code128_match_known_patterns_and_a_wrong_check_digit_is_refused`.
- [ ] `LabelTests.A_label_renders_at_its_size_in_300_dpi_with_name_number_price_and_barcode` (Headless, Bild wird vermessen).
- [ ] `ScanTests.A_fast_burst_ending_with_enter_is_a_scan_and_typing_is_not` (feste Uhr).
- [ ] UI-Test `A_scan_adds_a_line_and_the_same_code_again_raises_its_quantity`; ein unbekannter Code lässt das Raster unverändert.
- [ ] `InboxTests.A_file_goes_up_once_and_moves_to_done`, `InboxTests.A_file_still_being_written_waits`,
      `InboxTests.Offline_the_file_stays_and_goes_up_later`, `InboxTests.A_refused_file_moves_to_errors_with_the_reason`.
- [ ] `InboxTests.No_file_is_ever_deleted` (nach jedem Lauf ist jede Datei in genau einem der drei Ordner).
- [ ] UI-Test `The_printing_and_inbox_settings_are_kept_per_computer_and_company`.
- [ ] `--self-test` listet die Drucker und rendert ein Etikett (beweist den Weg im getrimmten Programm); Bilder in `docs/images`.
- [ ] Build ohne Warnung auf Windows und macOS, alle Tests grün, `CLAUDE.md` nachgeführt.

## Hinweise

- D-07 (Inventur, Lieferschein, Bestellung) und W-04 (Import der Eingangsrechnungen) stehen in `depends`; Eingangsordner und Scan in
  der Inventur gehören fest zum Paket. Ist `purchasing` in einer Firma aus, bleibt der Eingangsordner dort ausgeblendet.
- Kein Test druckt wirklich oder fasst die Drucker des Rechners an; die Plattformaufrufe liegen hinter einer austauschbaren Funktion
  (wie `MatBillClient.HandlerForTests` in der Vorlage). Auf dem Entwicklungsrechner nichts für den Benutzer einrichten.
- Scanner, die als Tastatur arbeiten, sind der einzige unterstützte Weg; serielle und HID-Geräte mit eigenem Treiber sind nicht geplant.
  Die Schwelle (30 ms, sechs Zeichen) steht als Einstellung unter „Erweitert", falls ein Gerät langsamer ist.
- Der Eingangsordner arbeitet nur, solange MatBiz läuft. Autostart und „Anwendung ins Tray minimieren" sind aus (Standard der Familie
  vom 13.12.2026); der Reiter sagt das und verweist auf Einstellungen › Allgemein.
- Etikettenformate sind ein Vorschlag, keine Norm; ein viertes Format ist eine Zeile in `LabelFormats`.
