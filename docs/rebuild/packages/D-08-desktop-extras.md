---
id: D-08
title: Drucken, Etiketten, Scanner, Eingangsordner
phase: D
lane: desktop
repo: MatBizDesktop
size: M
depends: [D-07, W-04]
status: fertig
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
   - Beleg: Der Artikel kommt als neue Position; steht er schon in einer Zeile, steigt deren Menge um eins. Über den Positionen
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

- [x] `PrintTests.Each_document_kind_goes_to_its_printer_with_its_copies` (Drucker als Attrappe).
- [x] `PrintTests.Issuing_prints_when_the_option_is_on_and_a_failed_print_changes_nothing_on_the_document`.
- [x] `BarcodeTests.Ean13_and_code128_match_known_patterns_and_a_wrong_check_digit_is_refused`.
- [x] `LabelTests.A_label_renders_at_its_size_in_300_dpi_with_name_number_price_and_barcode` (Headless, Bild wird vermessen).
- [x] `ScanTests.A_fast_burst_ending_with_enter_is_a_scan_and_typing_is_not` (feste Uhr).
- [x] UI-Test `A_scan_adds_a_line_and_the_same_code_again_raises_its_quantity`; ein unbekannter Code lässt das Raster unverändert.
- [x] `InboxTests.A_file_goes_up_once_and_moves_to_done`, `InboxTests.A_file_still_being_written_waits`,
      `InboxTests.Offline_the_file_stays_and_goes_up_later`, `InboxTests.A_refused_file_moves_to_errors_with_the_reason`.
- [x] `InboxTests.No_file_is_ever_deleted` (nach jedem Lauf ist jede Datei in genau einem der drei Ordner).
- [x] UI-Test `The_printing_and_inbox_settings_are_kept_per_computer_and_company`.
- [x] `--self-test` listet die Drucker und rendert ein Etikett (beweist den Weg im getrimmten Programm); Bilder in `docs/images`.
- [x] Build ohne Warnung auf Windows und macOS, alle Tests grün.
- [ ] `CLAUDE.md` nachgeführt (wartet auf das Ja des Inhabers).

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

## Umsetzung

**Drucken.** Einstellungen › Drucken: je Belegart Drucker, Papierfach, Exemplare und „Beim Ausstellen drucken", dazu Etikettendrucker und Format. Mit eingestelltem Drucker druckt
„Drucken" sofort, sonst fragt es wie in D-06. Die Einstellungen gehören zum Computer, eine Gutschrift geht dorthin, wo die Rechnungen hingehen. Alles läuft durch `PrintQueue` (einer nach
dem anderen, im Hintergrund). Was dort scheitert, steht in einer Leiste über jeder Seite (`PrintFailureBar`: „Erneut drucken", „Nicht drucken") und kommt einmal als Hinweis. Die Warteschlange kennt den Server
nicht, ein Druckfehler kann einen Beleg also nicht ändern. Ein Auftrag gehört zu der Firma, in der er entstand; ist inzwischen eine andere offen, wird er nicht gedruckt.

- Was auf einen Drucker wartet, steht nur mit seinen Ids in `matbiz.db` (`PrintStore`), bis das Papier draußen ist. Nach dem nächsten Start zeigt die Leiste, was fehlt. „Beenden" fragt nach den Eingaben einmal
  „Noch 2 Belege werden gedruckt": MatBiz wartet und endet dann von selbst, oder man beendet es sofort; ein Update im Hintergrund wartet auf den Drucker. „Erneut drucken" nimmt die Einstellung von jetzt.
- Geht die Antwort beim Ausstellen verloren, merkt sich `IssueWatch` den Versuch. Kommt der Beleg später als ausgestellt an, geht derselbe Aufruf mit demselben Schlüssel noch einmal hin: ein Ja heißt, es war
  dieser Versuch, dann wird einmal gedruckt. Ein Nein heißt, jemand anders hat ihn ausgestellt. Seite und Wächter können dasselbe Ja hören: gedruckt wird je `WriteAttempt` nur einmal (`Claim`).
  Verbindung und Firma des Druckauftrags kommen aus dem Versuch, nicht aus dem, was gerade offen ist: wer beim Ausstellen die Firma wechselt, druckt den Beleg nach dem Zurückwechseln aus der Leiste.
- Windows: Druckerliste über `EnumPrinters`, Fächer über `DeviceCapabilities`, Fach, Exemplare und Papiergröße über `DEVMODEW` (`PrintPages.Wish`, ohne Drucker getestet). macOS: `lpstat`,
  `lpoptions`, `lpr` mit Optionen; Bilder werden dort eine PDF in der Größe des Etiketts (`PicturePdf`).
  Ein Druckdienst, der nicht antwortet, hält nichts auf: Fragen enden nach 15 Sekunden, `lpr` nach 5 Minuten, dann steht der Beleg in der Leiste.
- **Lieferscheine druckt Windows noch nicht:** der Server hat für sie keine Seitenbilder (`preview`), nur die PDF. Die Zeile in den Einstellungen sagt das, am Mac geht es.

**Etiketten.** `Barcodes` (EAN-13, Code 128 B) liefert nur Strichbreiten, `LabelFormats` die drei Formate als Daten (57 × 32, 62 × 29, 100 × 50 mm). `LabelView.Draw` zeichnet Vorschau und Druck mit demselben
Code in ganzen Druckpunkten; ein Code, dessen Striche feiner als 0,165 mm würden, wird abgelehnt statt unlesbar gedruckt. Seite „Etiketten" aus Artikelliste und Artikel: Anzahl neben der
Tabelle, nie darin; ein Scan legt ein Etikett dazu. Der Preis ist der Verkaufspreis brutto von heute,
er wird beim Zeigen der Seite, bei jeder Änderung und vor dem Drucken neu gelesen; eine leere oder falsche Anzahl druckt nie. Die Auflösung kommt vom Drucker (macOS: Zeile `Resolution` von `lpoptions`), nennt er keine, zählen 203 dpi. In der PDF steht jedes Bild einmal.

**Scanner.** `ScanDetector` (reine Regel, Uhr von außen): mindestens 6 Zeichen, jedes weniger als 30 ms nach dem vorigen, Enter ebenso schnell, davor 100 ms Ruhe. `ScanInput` hält solche Zeichen zurück,
bevor ein Feld sie sieht, und gibt sie in Reihenfolge an dasselbe Feld zurück, wenn es keine waren. Die Zeit kommt vom System (`KeyClock`: Zeitpunkt der Tastenmeldung), nicht von der Uhr des Programms: nach einem Hänger
kämen getippte Zeichen sonst auf einmal an und sähen wie ein Scan aus. Unter Windows zählt diese Zeit in 16-ms-Schritten, der Abstand ist dort um einen Schritt weiter. Eine gehaltene Taste ist kein Scan.
Ein Scan gilt der Seite, auf der er begann; wechselt die Seite mitten darin, gehören die restlichen Ziffern und das Enter niemandem (sonst stünden sie im Feld der neuen Seite und das Enter würde sie speichern). Beleg: neue Position oder +1 über `DocumentService.SaveDraftAsync` (`DocumentScans`), was im Kopf steht, wird wie vor der Positionsseite mitgespeichert. Inventur: +1 (`StocktakeService.CountOneAsync`).
Neue leere Position: der Artikel wird gewählt. Listen und Heute: der Artikel öffnet sich; andere Formulare bleiben, wie sie sind, und sagen es. Jeder Scan hat einen eigenen `WriteAttempt`, eine verlorene Antwort zählt also nicht doppelt;
der erste, der scheitert, hält die folgenden an, und die Seite nennt den Grund, unbekannte Codes und die Zahl der übrigen.
In jedem anderen Fenster (Fragen, Setup, Fenster aus MatDesktop) verschluckt `ScanInput.GuardOtherWindows` einen Scan samt Enter, die Kopie von MatDesktop bleibt dabei unberührt.
Dort drückt auch ein Enter nichts, das so schnell auf ein Zeichen folgt wie nur bei einem Scanner (kurzer Code, stotternder Funkscanner); eine Leertaste nur außerhalb von Textfeldern. Was im Kopf getippt wird, während ein Scan gespeichert wird, bleibt
und geht auf den neuen Stand (`RecordForm.Renew`); nur die Preisart ist gesperrt, vom Sichern des Kopfs bis zur neuen Position. Die Positionen kommen beim Scannen nach vorn, nicht erst nach dem Speichern.
Kommen Buchstaben in einem Textfeld so schnell wie ein Scan und kein Artikel hat diesen Code: Wo Ware gescannt wird (`IScanTarget`: Beleg, Position, Inventur, Etiketten), sagt die Seite „Kein Artikel mit dem Code …“ und das Feld bleibt, wie es ist;
nur in einer Windows-Fernsitzung (`RemoteSession`), wo nach einem Hänger alles Getippte auf einmal kommt, bekommt das Feld sie zusätzlich. Auf allen anderen Seiten stehen sie im Feld, ohne Enter.
Nicht aktive Artikel lehnt jeder Scan mit demselben Satz ab; in der Inventur zählt einer weiter, der schon auf der Liste steht, denn er liegt im Regal.

**Hinweise.** `Notices` (Schalter „Hinweise anzeigen") → `NoticeWindows` → `MatNotification`. Quellen: Benachrichtigungen des Servers (jede Minute, was beim Start schon da war, ist keine Neuigkeit, mehr als drei werden einer),
Eingangsordner, Druckfehler, Verbindung weg (erst beim zweiten Mal). Ein Klick öffnet den Datensatz oder den Browser und setzt die Benachrichtigung am Server auf gelesen.

**Eingangsordner.** Je Verbindung und Firma ein Ordner, `InboxFolderService` mit `FileSystemWatcher` und zusätzlich jede Minute ein Durchgang. Reihenfolge je Datei: zwei gleiche Blicke im Abstand von 2 s → zum Lesen allein öffnen → Ende der Datei prüfen (`%%EOF`, `>`;
nach 10 Minuten Stillstand auch ohne) → Hash und Schritt in SQLite (`InboxStore`) → senden mit Schlüssel = SHA-256 des Inhalts → Antwort aufschreiben → verschieben. Nach Absturz oder verlorener Antwort geht dieselbe Datei mit demselben Schlüssel
noch einmal hoch, und der Server erkennt sie ohnehin am Inhalt. „Ja" oder „schon da" → `Erledigt/JJJJ-MM`, ein Nein zur Datei → `Fehler` mit dem Grund als `.txt`. Alles andere (kein Recht, Proxy, Störung, offline) sagt nichts über die Datei: sie bleibt.
Nichts wird gelöscht oder überschrieben, gleiche Namen bekommen eine Nummer. Über 95 MB wird nichts gelesen, die Einstellungen nennen den Grund. Liegen beim Einschalten schon Dateien im Ordner, wird mit ihrer Zahl gefragt.
Ein Ordner gehört nur einer Firma. Jede Änderung der Einstellung bricht den laufenden Durchgang ab: die Datei, die gerade hochgeht, wird fertig und dort abgelegt, wo sie liegt, eine weitere beginnt nicht. Ordner und Schalter bleiben deshalb auch während „Jetzt durchsehen“ bedienbar; zählt oder fragt eine Wahl noch, gilt die neuere, und nie eine für eine andere Firma.
Zwischen zwei Durchgängen liegt immer eine Pause; meldet die Überwachung einen Fehler, sieht eine Minute lang nur die Uhr nach. Im Formular steht ein Name ohne Anführungs- und Steuerzeichen, die Datei behält ihren. Eine Datei mit einem unerwarteten Fehler bleibt mit Grund liegen, die anderen gehen weiter.
Eine Ablehnung wird je Antwort des Servers einmal gemeldet. Auf „Einkauf" gezogene Dateien gehen denselben Weg und bleiben liegen; sie warten nie auf einen späteren Versuch, und die Seite nennt jede, die nicht ging, mit Grund (fünf, dann „und n weitere").
Eine gezogene Datei fragt immer den Server, auch wenn er zu ihr schon etwas gesagt hat (neue Runde des Schlüssels); seine Antwort gilt dann auch für die Datei im Ordner, die ohne zweiten Hinweis nur noch abgelegt wird.
Wechselt die Firma, während gezogene Dateien hochgehen, bleibt der Rest liegen und ein Hinweis nennt die Firma und die Dateien. „Beenden" fragt, solange welche unterwegs sind, und ein Update im Hintergrund wartet (`InboxFolderService.IsSending`).
