# Module im Detail

Was der Plattformkern und jedes eingebaute Modul kann – die Kurzfassung steht im [README](../README.md#auf-einen-blick), der Stand im [ROADMAP](ROADMAP.md).

## Plattformkern (Phase 1)
- **Anmeldung**: lokale Konten, **TOTP** (Authenticator-App, QR-Code, 10 Wiederherstellungscodes, Pflicht für Admins oder alle einstellbar), Sperre nach
  5 Fehlversuchen, **Sitzungen in der Datenbank** – ein Container-Neustart meldet niemanden ab
- **Rollen**: *Administrator*, *Benutzer*, *Anonym* (Freigabelink); dazu **Rechte**, die jedes Modul deklariert, mit Standard pro Rolle und einer Matrix
  zum Anpassen; API-Schlüssel haben genau ihre Rechte
- **Mandanten**: jeder Geschäftsdatensatz gehört einem Mandanten (automatischer Filter, Schreibschutz über Mandantengrenzen), Mitgliedschaften,
  Mandantenwechsel im Menü
- **Module**: Registry mit Prüfung (Ids, Präfixe, Abhängigkeiten, Plattform-Version), pro Mandant ein-/ausschaltbar (aus = Menü weg, Seiten und API 404),
  Einstellungen als Formular aus den Definitionen des Moduls (global und pro Mandant, mit abhängigen Feldern)
- **API & Ereignisse**: versionierte REST-API `/api/v1/…` mit **OpenAPI**, Fehler als Problem Details mit Korrelations-Id; Ereignisse in der
  **Outbox** des Moduls (gleiche Transaktion), zugestellt an Module, Plugins und **Webhooks** (HMAC-SHA256, Wiederholungen mit Backoff)
- **Plugins**: Upload, statische Prüfung, Rechtefreigabe, Aktivieren, **Update mit Rollback**, Deaktivieren, Deinstallieren (optional mit Daten),
  Neustart aus der Oberfläche
- **Audit, Logging, Monitoring**: jede Änderung mit Feldern, Person, Mandant, Adresse und Korrelations-Id; strukturierte Logs, Health-Checks,
  Systemseite mit den letzten Warnungen, optional OpenTelemetry
- **Backup** mit **Zeitplänen** (stündlich, täglich, wöchentlich, monatlich) **direkt auf ein NAS per SMB** (ohne Mount) oder in einen Ordner,
  **Retention** (letzte N, je Tag/Woche/Monat), Verschlüsselung, Wiederherstellung mit Sicherheitskopie
- **Mat-Plattformvertrag**: `/api`, `/api/health`, `/api/state`, `/api/configure`, `/api/actions` (MatPlatform 1.1.0) für Mattiverse und Matmon

## Eigene Felder und Wertelisten (Phase 4b)
- **Wertelisten** je Mandant (Administration › Wertelisten): die Listen der Module (z. B. Branche, Kundengruppe, Herkunft im CRM) beginnen mit
  Startwerten; Werte umbenennen, sortieren, abschalten (nie löschen – gespeichert ist der Schlüssel), neue hinzufügen; eigene Listen für eigene Felder
- **Eigene Felder** je Datensatzart (Administration › Eigene Felder): Text, langer Text, Zahl, Datum, Ja/Nein, Auswahl und Mehrfachauswahl aus einer
  Werteliste, **Verweis auf einen Datensatz** (Kunde, Artikel, Lieferant, Projekt … – Suche beim Tippen, Link auf der Seite); Abschnitte, Reihenfolge,
  Pflichtfeld, Hinweis, abschalten
- **Filter**: Auswahl- und Ja/Nein-Felder erscheinen in den Listen (Kunden, Artikel, Lieferanten, Angebote/Aufträge, Bestellungen, Projekte, Serviceaufträge) als Filter – in der Datenbank, mit Suche und Seiten
- **Suche**: Kunden, Personen, Artikel und Lieferanten werden in der Liste und in der globalen Suche auch über ihre eigenen Felder gefunden
- Die Werte liegen im Datensatz des Moduls (jsonb), stehen in Formular und Detailseite, in der REST-API und in den Ereignissen (`customFields`);
  für **Kunden, Personen, Artikel, Lieferanten, Angebote/Aufträge, Bestellungen, Rechnungen (Entwürfe), Dokumente, Aufgaben, Projekte, Serviceaufträge, Anlagen und Mitarbeiter**

## Referenzmodul CRM & Kunden (Phase 2, vertieft in Phase 4b)
- Kunden (Firmen und Personen) mit Kundennummer pro Mandant, Verlauf (Notizen, Anrufe, Termine, E-Mails)
- **Personen als eigene Datensätze** (Anrede aus Werteliste, Titel, Vor-/Nachname, E-Mail, Telefon, Mobil, Geburtstag, eigene Felder): eine Person kann
  **mehreren Firmen** zugeordnet sein – je Firma mit Rolle/Funktion, Abteilung, dienstlicher E-Mail und Telefon, Hauptkontakt (einer je Firma); ein
  neuer Name gilt überall; Zuordnung lösen lässt die Person bestehen. Die bisherigen Ansprechpartner wurden zu Personen (API v1 der Ansprechpartner
  unverändert, legt dahinter eine Person an)
- **Aufgabe anlegen** direkt auf Kunden- und Personenseite (mit Bezug auf den Datensatz, wenn das Aufgaben-Modul eingeschaltet ist)
- **Firmengruppen**: Mutterfirma per Suche, Tochterfirmen auf der Kundenseite; nie die Firma selbst oder eine ihrer Töchter
- **Mehrere Adressen** je Kunde (Rechnung, Lieferung, sonstige; Zusatzzeile; ein Standard je Art) neben der Hauptanschrift; sie reisen mit den
  Kunden-Ereignissen: **Angebote, Aufträge und Rechnungen** übernehmen die Standard-Rechnungsadresse (sonst die Hauptanschrift), Angebote und
  Aufträge auch die **Lieferanschrift**; die Druckansichten zeigen sie
- **Ansprechpartner im Beleg**: die Kunden-Ereignisse tragen die Personen des Kunden; ein neues Angebot oder ein Auftrag übernimmt den Hauptkontakt,
  im Beleg wählbar (Vorschläge aus den Personen), im Druck „z. Hd. …“. Bestehende Kunden liefern ihre Personen mit der nächsten Änderung
- **Branche** und **Kundengruppe** als feste Felder aus Wertelisten (die Kundengruppe steuert Gruppenpreise); Wertelisten Herkunft und Anrede;
  eigene Felder für Kunden und Personen
- REST-API: `/persons` (Liste, anlegen, ändern, Firmen zuordnen/lösen), `/customers/{id}/addresses`, `parentId` am Kunden; Ereignisse `crm.person.*`
- Liste mit Suche, Filter und Sortierung, CSV-Export, globale Suche, Dashboard-Kachel, Freigabelink (ohne interne Bemerkungen), REST-API, 4 Ereignisse,
  6 Einstellungen

## Artikel & Produkte (Phase 2)
- Waren und Dienstleistungen mit Artikelnummer pro Mandant (`A-00001`), Kategorien, Einheiten aus den Einstellungen, Verkaufspreis netto/brutto, MwSt. 19/7/0 %
- EAN/GTIN mit Prüfziffer und Gewicht nur bei Waren (abhängige Felder); Einkaufspreis und Marge nur mit dem eigenen Recht „Einkaufspreise sehen“ –
  auf Seiten, in der API und im CSV-Export
- Liste mit Suche, Filter (Status, Art, Kategorie), Sortierung, CSV-Export, globale Suche, Dashboard-Kachel, Produktblatt als Freigabelink, REST-API, 3 Ereignisse

- **Vertieft (Phase 4b)**: **Bilder** je Artikel (bis 20, Hauptbild, Beschreibung für Screenreader; nur JPEG/PNG/WebP/GIF, erkannt an den Bytes, nie SVG,
  höchstens 5 MB; ausgeliefert nur angemeldet), **Kurztext** und **formatierte Beschreibung** (Überschriften, Aufzählungen, fett, kursiv – sicher
  gerendert), **Hersteller** und Herstellernummer, **Maße**, Verpackungseinheit, **Zolltarifnummer**, Ursprungsland, **eigene Felder**;
  **Kategoriebaum** (Unterkategorien, gleicher Name an anderer Stelle erlaubt, nie unter sich selbst) mit **Bild** je Kategorie
- **Varianten**: am Hauptartikel bis zu 3 Merkmale (z. B. Größe: S, M, L; Farbe: Grau, Navy), ein Klick legt die fehlenden Kombinationen an (höchstens 100);
  jede Variante ist ein **vollwertiger Artikel** (eigene Nummer, EAN, Preis, Bestand, „Variante von …“), übernimmt beim Anlegen Preise und Stammdaten –
  Vertrieb, Einkauf, Lager und Rechnungen behandeln sie wie jeden Artikel; ein Hauptartikel mit Varianten wird nicht gelöscht
- **Staffel- und Gruppenpreise**: weitere Preise ab einer Menge, für eine **Kundengruppe** (Werteliste des CRM) und/oder einen Zeitraum; der
  niedrigste passende gilt, sonst der Verkaufspreis. Die Preise reisen mit den Artikel-Ereignissen; der **Vertrieb** setzt beim Anlegen einer Position
  den Preis passend zu Menge, Kundengruppe und Belegdatum (ein eingegebener Preis gewinnt)
- **Einheiten** als Werteliste (Administration › Wertelisten › Einheiten) statt Freitext-Einstellung; die alte Einstellung gilt zusätzlich
- **Beziehungen**: Zubehör, Alternativen und Ersatzteile per Artikelsuche, auf beiden Artikeln sichtbar („Zubehör für …“)
- **Datenblätter und Anhänge**: PDFs je Artikel (an den Bytes geprüft, höchstens 20 MB), immer als Download ausgeliefert
- Offen: Sets/Stücklisten im Verkauf, Preislisten als eigene Objekte (Import/Export)

## Lieferanten (Phase 2)
- Lieferanten mit Nummer pro Mandant (`L-00001`), Ansprechpartner, Anschrift, Zahlungsziel, unserer Kundennummer beim Lieferanten; Sperre nur mit Grund
- Einkaufspreise je Artikel (Artikelnummer des Lieferanten, Mindestmenge, Lieferzeit, ein bevorzugter Lieferant je Artikel) mit eigenem Recht
  „Einkaufskonditionen“; die Artikel kennt das Modul nur aus den Events von `products` (eigenes Lesemodell, kein Zugriff auf fremde Schemas)
- Liste, CSV-Export, globale Suche, Kachel (gesperrte Lieferanten), Freigabelink ohne Preise und Bemerkungen, REST-API mit `…/products/{id}/sources`, 4 Ereignisse

- **Vertieft (Phase 4b)**: **eigene Felder** für Lieferanten; **Firma im CRM**: ein Lieferant, der auch Kunde ist, wird mit der Firma verknüpft –
  die Kundenseite zeigt „auch Lieferant L-00001“ (aus den Lieferanten-Ereignissen). Die Stammdaten führen beide Module noch getrennt

## Dokumente (Phase 2)
- Hochladen per Ziehen oder Auswählen, Titel/Art/Schlagwörter/Beschreibung; jede neue Datei wird eine **Version** (mit SHA-256, Kommentar, wer und wann),
  dieselbe Datei zweimal hintereinander wird erkannt
- Ablage unter `/data/modules/documents/files` mit selbst vergebenen Schlüsseln (nie unter dem Namen aus dem Browser), Teil der Sicherung „mit Dateien“
- Nur erlaubte Endungen (Einstellung; HTML, SVG, Skripte und Programme nie), Höchstgröße als Einstellung, der Typ kommt aus der Endung, Download immer als Anhang
- REST-API mit `multipart/form-data` (Hochladen, neue Version, Inhalt je Version), globale Suche, Kachel (Anzahl, Speicher, neu in 30 Tagen), 4 Ereignisse

## Workflow & Aufgaben (Phase 2)
- Aufgaben mit Fälligkeit, Priorität, Zuständigkeit, Status (Abbruch nur mit Grund), Schlagwörtern, Kommentaren und einem Bezug auf einen Datensatz
  eines anderen Moduls (Kunde, Artikel, Lieferant, Dokument – verlinkt über die Seitenadresse, ohne fremde Daten zu lesen)
- Liste startet mit „nicht erledigt“, Überfälliges rot, heute Fälliges gelb; Filter „Ich“, Stand, Status, Priorität; erledigen/wieder öffnen mit einem Klick
- **Workflow-Regeln**: „Wenn `crm.customer.created`, dann Aufgabe ‚Begrüßungsanruf bei {name} ({number})‘, fällig in 3 Tagen“ – für jedes Ereignis
  jedes Moduls (aus dem neuen SDK-Vertrag `IEventCatalog`); je Ereignis und Regel genau eine Aufgabe, auch bei wiederholter Zustellung
- Kachel „Meine offenen Aufgaben“ (warnt bei Überfälligem), globale Suche, REST-API (`assignee=me`, `overdue`, Bezug), 4 Ereignisse

## Benachrichtigungen (Phase 2)
- Jede Person wählt, über welche Ereignisse sie benachrichtigt werden will (nach Modul gruppiert, nur Module, die sie lesen darf); zugewiesene
  Aufgaben meldet MatBiz immer – einmal, nicht bei jeder Änderung
- Zähler am Menüeintrag, Liste „Ungelesen/Alle“, ein Klick öffnet den Datensatz und markiert gelesen; nie über die eigenen Änderungen;
  gelesene Hinweise werden nach einer einstellbaren Zahl von Tagen entfernt
- Neue SDK-Verträge für alle Module: **Datensatzseiten** (`RecordPage("crm.customer", …, "/crm/Customers/Details?id={id}")` → `IRecordLinks`),
  **Rechte anderer** (`IPermissionDirectory`), **Menü-Zähler** (`IMenuBadge`)

## Import & Export (Phase 2)
- **Export** von Kunden, Artikeln, Lieferanten und Aufgaben als CSV (Semikolon, UTF-8, Excel-tauglich, Formeln entschärft); jede Quelle mit ihrem
  eigenen Exportrecht, Einkaufspreise nur mit dem Recht dazu
- **Import** von Kunden, Artikeln und Lieferanten in drei Schritten: Datei hochladen (Trennzeichen und Zeichensatz werden erkannt) → Spalten zuordnen
  (Überschriften wie „Firma“, „EAN“, „VK“ werden automatisch erkannt) → **Prüflauf** → Import; jede Zeile geht durch die Regeln des Moduls
  (dieselben Prüfungen wie auf der Seite und in der API), fehlerhafte Zeilen werden ausgelassen und als Liste/CSV gezeigt
- REST-API: `GET /api/v1/transfer/exports/{type}`, `POST /api/v1/transfer/imports/{type}?dryRun=true` (multipart)
- Neue SDK-Verträge: `IImportTarget`, `IExportSource`, `IModuleStatus`, Helfer `ImportValue` (Zahlen in deutscher und internationaler Schreibweise)

## Vertriebskanäle (Phase 4c)
- **Vertrieb ist Teil des Artikels**: die Bearbeitungsseite des Artikels (zweispaltig wie im Shop-Backend: Titel, Beschreibung, Bilder per
  Ziehen/Einfügen, Preise mit Streichpreis, Lager/Kennzeichnung, Versand, Suchmaschinen und Shop-Adresse links; Status, **Vertriebskanäle als
  Schalter**, Organisation, Zustand rechts) hat „Speichern“ und **„Speichern und veröffentlichen“**; ausschalten beendet das Angebot. Die
  Übersicht „Artikel im Vertrieb“ zeigt eine Zeile je Artikel mit den Kanälen als Plaketten (Vertrag `IProductChannels`, Baustein `_ProductChannels`)
- Auf der Artikelseite außerdem: **Bilder per Ziehen sortieren** (oberstes = Hauptbild, auch per Tastatur), **Werkzeugleiste** für die Beschreibung
  (Fett, Kursiv, Überschrift, Liste, Vorschau; Strg+B/I), **Bestand** setzen (als Inventurbuchung, Vertrag `IProductStock` des Lagers),
  **Varianten** (Merkmale je Zeile, fehlende Varianten werden angelegt, Tabelle mit Preis, EAN und Bestand je Variante) und ein **eigener Titel je Kanal**
- **Varianten auf den Kanälen**: Shopify bekommt den Hauptartikel als ein Produkt mit Optionen und allen Varianten (eigene SKU, Preis, EAN,
  Bestand); die anderen Kanäle bekommen jede Variante einzeln. Die **Menge** auf Shopify und eBay kommt aus dem Lager (Einzelstück höchstens 1);
  jede Lagerbewegung bringt die Angebote online auf den neuen Stand
- Ein Artikel wird **nur in MatBiz** gepflegt und auf **Shopify, eBay, Kleinanzeigen, Audio-Markt und im HiFi-Forum** angeboten: ein Angebot je
  Artikel und Kanal (Entwurf → wartet auf Einstellen → online → wartet auf Beenden → beendet/verkauft, Fehler mit Grund), eigener Titel, Preis
  (sonst Endpreis des Artikels mit dem **Aufschlag des Kanals**) und Kategorie je Angebot
- **Shopify** (Admin-GraphQL, `productSet`) und **eBay** (Sell-APIs: Inventory, Offer, Fulfillment; Bilder über die Media-API) stellt MatBiz im
  Hintergrund ein, ändert und beendet (alle 2 Minuten) und holt die **Bestellungen** (alle 10 Minuten); Zugangsdaten als geheime Einstellungen
- **Kleinanzeigen, Audio-Markt, HiFi-Forum** haben keine API: die **Browser-Erweiterung „MatBiz“** (`browser-extension/`) zeigt die Aufgaben je
  Kanal, füllt die Formulare (Text, Preis, Bilder) und meldet online/geändert/gelöscht/verkauft zurück; ohne Erweiterung geht es auf der Seite des
  Artikels von Hand (Text zum Kopieren, Adresse melden)
- **Einzelstück verkauft** (über einen Kanal, als verkauft gemeldet oder als bestätigter Auftrag in MatBiz) → alle anderen Angebote enden;
  ein Artikel, der nicht mehr aktiv ist, endet überall; eine Änderung am Artikel markiert die Angebote online als „Änderung offen“
- **Bestellungen aus Kanälen** werden über das Ereignis `channels.order.received` im Vertrieb zu **bestätigten Aufträgen** (Kunde aus der
  Einstellung „Kunde für Bestellungen aus Kanälen“, Käufer als Lieferadresse, Referenz „eBay 12-34567-89012“) – damit reserviert das Lager
- **Aus Shopify übernehmen**: Produkte mit gleicher SKU/EAN verknüpfen, alle anderen samt Bildern als Artikel anlegen (einmal zu Beginn)
- **MatCMS-Shop**: Datei für dessen Produktimport (Adresse = Artikelnummer, damit eine neue Datei dieselben Produkte aktualisiert);
  differenzbesteuerte Artikel bleiben draußen
- REST-API `/api/v1/channels` (Kanäle, Artikel, Angebote, Aufgaben, Anzeigentext, Bestellungen), 4 Ereignisse, Kachel

## Vertrieb & Aufträge (Phase 3)
- **Angebote** (Entwurf → versendet → angenommen/abgelehnt) und **Aufträge** (offen → bestätigt → abgeschlossen, oder storniert mit Grund), Nummern
  je Art und Mandant (`AN-00001`, `AU-00001`); aus einem Angebot wird mit einem Klick ein Auftrag mit denselben Positionen
- Positionen aus Artikeln (Text, Einheit, Preis, MwSt. werden übernommen) oder frei, mit Menge und Rabatt; Summen netto, **MwSt. je Satz**, brutto
- Kunde und Artikel werden in den Beleg kopiert – ein versendetes Angebot ändert sich nicht mehr, wenn sich Kunde oder Preis ändern
- **Druckansicht** (A4, „als PDF speichern“) mit Absender, Anschrift, Positionen, Steuer und Zahlungsbedingungen
- Kunden und Artikel kennt der Vertrieb aus deren Ereignissen; was vorher angelegt wurde, liest ein Klick nach (neuer Plattform-Vertrag
  `IEventReplay`, auch im Lieferanten-Modul)
- Kachel (Wert offener Angebote), globale Suche, CSV-Export, REST-API (Kopf, Positionen, Status, Angebot → Auftrag), 8 Ereignisse

## Einkauf (Phase 3)
- **Bestellungen** bei Lieferanten (`B-00001`): Entwurf → bestellt → teilweise geliefert → geliefert, oder storniert mit Grund; bei gesperrten
  Lieferanten wird nicht bestellt
- Positionen übernehmen **Preis, Mindestmenge und Artikelnummer des Lieferanten** (Artikel mit Preis dieses Lieferanten stehen oben in der Auswahl)
- **Wareneingang** in Teilen: vorgeschlagen ist die offene Menge, mehr als bestellt wird abgewiesen; jede Lieferung ist ein Ereignis
  `purchasing.goods.received` mit Artikeln und Mengen (für das kommende Lager-Modul)
- Druckansicht der Bestellung (mit unserer Kundennummer beim Lieferanten), Kachel „Bestellt, nicht geliefert“ (warnt bei überschrittenem
  Liefertermin), Suche, CSV-Export, REST-API, eigenes Recht „Wareneingang buchen“

## Lager & Warenwirtschaft (Phase 3)
- Bestand je Artikel und **Lagerort** (das Standardlager „HL Hauptlager“ entsteht von selbst), **Reserviert** und **Verfügbar**, Meldebestand
- Läuft über die Ereignisse der anderen Module: **Wareneingang** des Einkaufs bucht zu, **bestätigter Auftrag** reserviert, **abgeschlossener
  Auftrag** bucht ab (auch ins Minus – der Fehlbestand wird gezeigt), stornierter gibt frei; Dienstleistungen werden nie gelagert; jedes Ereignis
  wird genau einmal gebucht, auch beim Nachlesen der Vergangenheit
- Von Hand: Zugang, Abgang (nie unter null), **Inventur** (die Differenz wird gebucht), **Umbuchung** zwischen Lagern
- **Lagerjournal** jeder Bewegung mit Anlass (verlinkt auf Bestellung/Auftrag); unter Meldebestand erscheint das Ereignis `stock.level.low`
  (abonnierbar in den Benachrichtigungen, nutzbar in Workflow-Regeln), Kachel „Unter Meldebestand“, CSV-Export, REST-API

## Rechnungen (Phase 3)
- **Rechnung aus Auftrag** (bestätigt oder abgeschlossen, alle Positionen mit Preis, Rabatt und MwSt.) oder leer für einen Kunden; je Auftrag eine Rechnung
- **Entwurf** ohne Nummer → **Ausstellen**: die nächste Nummer (`RE-00001`) in der Reihenfolge der Ausstellung, lückenlos; danach ist die Rechnung
  festgeschrieben – korrigiert wird nur per **Gutschrift** (`GS-00001`, Storno mit negativen Mengen)
- Leistungsdatum, Fälligkeit nach Zahlungsziel, **Zahlungseingänge** (auch in Teilen, nie mehr als offen), Status offen/teilweise/bezahlt/storniert,
  **überfällige** Rechnungen markiert, Kachel „Offene Forderungen“
- Druckansicht mit den Pflichtangaben (Absender, USt-IdNr./Steuernummer, Leistungsdatum, MwSt. je Satz, Bankverbindung aus den Einstellungen)
- Ereignisse `invoicing.invoice.issued/paid/cancelled` und `invoicing.payment.received` mit Beträgen je Steuersatz – die Grundlage der Buchhaltung

## Finanzen & Buchhaltung (Phase 3, geparkt seit 2026-11-01: `parked/`, nicht im Build)
- **Doppelte Buchführung** auf einem Kontenrahmen (die SKR03-Konten, die ein Handelsunternehmen zuerst braucht; eigene Konten ergänzbar)
- Rechnungen, Gutschriften und Zahlungen werden **automatisch gebucht** (Forderungen an Erlöse je Steuersatz und Umsatzsteuer, Bank an Forderungen),
  jede genau einmal; was vor dem Einschalten geschah, bucht ein Klick nach
- Buchungen von Hand (Soll = Haben, Konten aus dem Rahmen), **lückenlos nummeriert**, nie geändert – ein Fehler wird **storniert** (Gegenbuchung);
  ein Zeitraum lässt sich **festschreiben**
- **Auswertungen** je Monat, Quartal oder Jahr: Ergebnis (Erträge − Aufwendungen), **Umsatzsteuer** (USt je Satz, Vorsteuer, Zahllast),
  Summen und Salden; **Kontoblatt** jedes Kontos mit laufendem Saldo; Kachel „Ergebnis“, Journal als CSV

## Reporting & Business Intelligence (Phase 3)
- **Kennzahlen eines Jahres**: Umsatz (netto, Gutschriften mindern), Auftragseingang, Zahlungseingang, Zahl und Durchschnitt der Rechnungen,
  Veränderung zum Vorjahr; **Diagramm je Monat** (SVG, ohne Skript) für jede der drei Reihen; **beste Kunden** mit Anteil
- Eigene Faktentabelle aus den Ereignissen von Rechnungen, Zahlungen und Aufträgen (jedes Ereignis einmal, Vergangenheit per Klick) – die
  Auswertungen lesen nie die Daten anderer Module; Kachel „Umsatz“, Einzelwerte als CSV, REST-API `/api/v1/reporting/years/{year}`

## Projekte (Phase 4, geparkt seit 2026-11-01)
- Projekte (`P-00001`) mit Kunde, Projektleitung, Zeitraum, **Budget** in Stunden und Betrag, Stundensatz; Status geplant/läuft/pausiert/abgeschlossen
- **Meilensteine** mit Termin (erreicht/offen, überfällige markiert); **Projektzeiten**: jede Person bucht ihre Stunden (Viertelstunden, höchstens
  24 am Tag, abrechenbar oder intern), auf abgeschlossene Projekte nicht mehr
- **Stand**: gebucht gegen Budget (ab 80 % gelb, über 100 % rot), Wert der abrechenbaren Stunden; Seite „Meine Zeiten“ je Woche; Kachel, Suche,
  Zeiten als CSV, REST-API, Ereignis `projects.time.booked` (für Zeiterfassung und Rechnungen)

## Personal & Zeiterfassung (Phase 4, geparkt seit 2026-11-01)
- Mitarbeiter (`M-0001`) mit Wochenstunden, Urlaubstagen, Ein-/Austritt und dem Benutzerkonto, mit dem sie stempeln
- **Kommen/Gehen** mit einem Klick; ohne Angabe gilt die gesetzliche Pause (über 6 h 30, über 9 h 45 Minuten); Wochenübersicht und
  **Stundensaldo** gegen das Soll (Arbeitstage × Wochenstunden / 5, genehmigte Abwesenheiten abgezogen)
- **Urlaub** (nie über das Verbleibende), **Krankmeldung** (sofort eingetragen), Sonstiges – nur ganze Arbeitstage, nie überlappend; Genehmigung
  durch das Recht „Abwesenheiten genehmigen“, nie der eigene Antrag; Zähler am Menüeintrag, Kachel „Heute abwesend“, Ereignisse für Benachrichtigungen

## Service & Wartung (Phase 4, geparkt seit 2026-11-01)
- **Anlagen** beim Kunden (`A-00001`) mit Seriennummer, Standort, Inbetriebnahme und **Wartungsintervall**; die nächste Wartung folgt aus Intervall und letzter Wartung
- **Fällige Wartungen** (einstellbarer Vorlauf) mit einem Klick als Wartungsauftrag – höchstens ein offener je Anlage; erledigt rückt der nächste Termin um das Intervall weiter
- **Serviceaufträge** (`S-00001`): Reparatur, Wartung, Installation; Priorität, Techniker, Termin; Neu → Geplant → In Arbeit → Erledigt (nur mit Beschreibung der Lösung) → Abgerechnet oder Storniert
- **Stunden und Material** nur auf offene Aufträge (Stunden in Viertelstunden, Stundensatz als Vorschlag aus den Einstellungen); Zähler neuer Aufträge am Menü, Kachel, Suche, CSV-Export, REST-API, Ereignisse `service.ticket.created` und `service.ticket.completed` (mit allen Positionen, für Rechnungen)

## Produktion (Phase 4, geparkt seit 2026-11-01)
- **Stücklisten**: je Artikel die Komponenten mit Menge je Einheit; keine Dienstleistung als Fertigprodukt, jede Komponente einmal, kein Artikel in seiner
  eigenen Stückliste (auch nicht über mehrere Stufen)
- **Fertigungsaufträge** (`FA-00001`): Artikel, Menge, Start und Termin; die Komponenten werden beim Anlegen aus der Stückliste mal Menge kopiert
  (spätere Änderungen der Stückliste ändern offene Aufträge nicht); Geplant → Gestartet → Abgeschlossen, oder Storniert mit Grund; verspätete markiert
- Beim **Abschluss** bucht das **Lager** über das Ereignis `production.order.completed` die Komponenten ab und das Fertigprodukt zu (abschaltbar in den
  Einstellungen des Lagers); die Artikel kennt die Produktion aus den Ereignissen von `products` (Vergangenheit per Klick)
- Kachel „Offene Fertigungsaufträge“, Suche, CSV-Export, REST-API (Stücklisten setzen, Aufträge anlegen, starten, abschließen, stornieren), 3 Ereignisse
