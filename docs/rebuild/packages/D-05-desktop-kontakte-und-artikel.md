---
id: D-05
title: Kontakte und Artikel
phase: D
lane: desktop
repo: MatBizDesktop
size: M
depends: [D-03, D-04, V-01, V-02]
status: fertig
---

# D-05 · Kontakte und Artikel

## Ziel

Die ersten zwei fachlichen Module im Client: Listen und Formulare für Kontakte und für Artikel, gelesen aus dem Cache, gespeichert über die
Client-API. Ein Fehler des Servers steht am Feld, ein Konflikt wird gezeigt und nichts überschrieben. Dieses Paket ist zugleich das Muster
für jede weitere Seite: Wer D-06 oder D-07 baut, macht es so wie hier.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md` (Repo MatBiz), Abschnitte 5.1, 5.5 und 7.
- Paket V-01 (Abschnitte „Dienste" und „Schnittstellen": `ContactDto`, `ContactInput`, `AddressDto`, `ContactLinkDto`, `NoteDto` in
  `MatBiz.Contracts/Contacts`; Wege unter `/api/apps/v1/contacts`) und Paket V-02 (`ItemDto`, `ItemInput`, `CategoryDto`, `ItemPriceDto`
  in `MatBiz.Contracts/Items`; Wege unter `/api/apps/v1/items`; Regeln `PriceRules.Resolve`, `Gtin.IsValid`, `ItemMath` in
  `MatBiz.Domain/Items`). Paket K-10 (`GET /api/apps/v1/fields/{recordType}`, `GET /api/apps/v1/lookups/{list}`), K-13 (`/Open/{type}/{id}`).
- Pakete D-03 (`Cache`, `Records`, `CacheKinds`, `ApiErrors`, `SyncService.CanWrite`) und D-04 (`PageRegistry`, `NavEntry`, `MainWindow.Show`).
- MatBillDesktop (`origin/dev`, nur lesend über `git -C ../ThixBill show origin/dev:<Pfad>`):
  - `src/MatBill/Pages/CustomerPages.cs` (`CustomersPage`, `CustomerForm`, `ProductsPage`, `ProductForm`: Aufbau, Aktionszeilen, Reiter),
  - `src/MatBill/Controls/`: `EntryList.cs`, `DataTable.cs`, `ListToolbar.cs`, `Pager.cs`, `ActionBar.cs`, `FormFields.cs`, `FormErrors.cs`,
    `PageActions.cs` (`RunAsync` zeigt die Meldung am Feld), `StatePill.cs`, `Formats.cs`, `BillCells.cs`, `Dialogs/ConfirmDialog.cs`,
  - `src/MatBill.Core/Business/CustomerService.cs` (statische Dienste über der offenen Sitzung),
  - Tests `tests/MatBill.UiTests/WindowTests.cs` (`A_customer_is_made_in_its_form_and_gets_the_next_number`,
    `In_a_read_only_library_nothing_that_would_change_something_can_be_pressed`, `Every_page_opens_in_light_and_dark`).

## Umfang

1. **Bausteine für Listen.** Enthält die MatDesktop-Kopie die Bausteine aus U-05 (`MatPage`, `MatTable<T>`, `MatEntryList<T>`,
   `MatListToolbar`, `MatPager`, `MatActionBar`, `MatFormFields`, `MatStatePill`), werden sie genommen. Sonst die Dateien aus
   `src/MatBill/Controls` übernehmen (unverändert bis auf den Namensraum): `DataTable`, `EntryList`, `ListToolbar`, `Pager`, `StatePill`.
   In jedem Fall bleiben in der App: `PageActions` (kennt `BusinessException` und `ConflictException`) und `Controls/BizCells.cs` aus
   `BillCells` und `Formats` (Geld, Datum, Menge, Pille).
2. **Arten anmelden** (`CacheKinds.Register`): Kontakt und Artikel mit ihren Wegen (Liste `contacts` bzw. `items`, Datensatz `{appId}`).
   Beide stehen laut V-01 und V-02 im Strom `changes`. Nachschlagedaten stehen dort nicht: Artikelkategorien (`GET items/categories`),
   Wertelisten (`GET lookups/{list}` für `items.unit`, `contacts.group`, `contacts.salutation`) und Felddefinitionen
   (`GET fields/{recordType}`) liest `Business/Lookups.cs` beim Öffnen der Firma und nach jedem neuen `me` und legt sie als JSON in den
   Cache (Art `kernel`/`lookups`), damit Formulare ohne Netz lesbar bleiben.
3. **Dienste** in `src/MatBiz.Core/Business` als statische Klassen über `Cache` und `Records`: `ContactService` und `ItemService`. Sie
   prüfen Recht und Schreibbarkeit selbst (`Session.Can`, `SyncService.CanWrite`); die Oberfläche blendet nur aus. Vorprüfung im Client nur
   für Offensichtliches (Pflichtname, Form der E-Mail, `Gtin.IsValid`) und nur mit Regeln aus `MatBiz.Domain`, wo es sie gibt.
4. **Kontakte** (`Pages/ContactPages.cs`):
   - `ContactsPage`: Suche „Kontakte suchen", Auswahl Art (alle, Firmen, Personen), Rolle (alle, Kunden, Lieferanten), Sortierung (Name,
     Nummer, Ort). Spalten: Kontakt (Name, darunter Ansprechperson oder Firma), Nummer, Ort, E-Mail, Rolle als Pille. Aktionen:
     „Neuer Kontakt" (gefüllt), „Bearbeiten", Lücke, „Löschen"; Pager rechts. Der Eintrag „Kunden" der Seitenleiste öffnet die Liste mit
     der Rolle „Kunden"; die Auswahl lässt sich ändern.
   - `ContactForm`: Reiter Allgemein (Art, Name, Nummer vom Server, Rollen, Gruppe, E-Mail, Telefon, Geschäftskunde ja/nein, USt-IdNr.,
     Leitweg-ID, Rechnungs-E-Mail), Anschriften
     (`GET/POST {appId}/addresses`, `PUT/DELETE {appId}/addresses/{addressId}`), Personen (bei einer Firma; `{appId}/persons`), Notizen
     (`{appId}/notes`), Eigene Felder. Unten „Speichern", „Zurück", „Im Browser öffnen", Lücke, „Löschen". Felder nach den DTOs aus V-01;
     was dort nicht steht, entsteht hier nicht. Anschriften, Personen und Notizen werden online gelesen und gleich gespeichert (eigene
     Wege am Server); ohne Netz zeigt der Reiter, was `ContactDto` selbst enthält, und sagt das in einem Satz.
5. **Artikel** (`Pages/ItemPages.cs`):
   - `ItemsPage`: Suche „Artikel suchen", Auswahl Art (alle, Waren, Leistungen), Kategorie, Sortierung (Name, Nummer, Preis). Spalten:
     Artikel (Name, darunter Kurztext), Nummer, Einheit, USt, Preis netto fett rechts. Aktionen wie bei Kontakten.
   - `ItemForm`: Reiter Allgemein (Art, Name, Nummer, Einheit, Kategorie, Steuerklasse `RateClass`, GTIN, Beschreibung, erstes Bild nur
     zur Ansicht), Preise (Grundpreis netto oder brutto; Staffeln und Gruppenpreise als Tabelle über `GET/POST {appId}/prices` und
     `DELETE {appId}/prices/{priceId}`), Eigene Felder. Die Vorschau „ab 10 Stück 14,50 €" rechnet `PriceRules.Resolve(basePrice, tiers,
     quantity, priceGroup, day)` aus `MatBiz.Domain`, nie eigene Arithmetik. Einkaufspreis und Marge nur mit `items.purchasePrices`.
6. **Eigene Felder** (`Controls/CustomFieldsPanel.cs`): baut aus den Definitionen von `GET fields/{recordType}` je Typ ein Feld (prüfen:
   Liste der Typen in K-10; erwartet Text, Zahl, Datum, Ja/Nein, Werteliste). Einen unbekannten Typ zeigt es nur an und schickt seinen
   Wert unverändert zurück. Derselbe Baustein dient D-06 und D-07.
7. **Verhalten, das für jede Seite gilt:**
   - Die Liste lädt aus `Cache.All<T>()` und zeichnet bei `Cache.Changed` neu, ohne die Auswahl zu verlieren (`EntryList.ChosenKey`).
   - Speichern geht über `PageActions.RunAsync(…, fields: _fields)`: `BusinessException(message, field)` steht am Feld, der Reiter mit
     dem Fehler kommt nach vorn. Der Feldname ist der aus `field` der Fehlerantwort (camelCase wie im DTO).
   - `ConflictException`: `InfoBar` „Dieser Datensatz wurde inzwischen geändert." mit „Neu laden"; die eigenen Eingaben bleiben stehen,
     bis der Mensch entscheidet.
   - Ohne Netz oder ohne Recht sind „Neu", „Speichern" und „Löschen" abgeschaltet, und die Seite sagt, warum.
   - „Löschen" fragt nach (`ConfirmDialog`); sperrt der Server den Kontakt statt ihn zu löschen (Belege in der Aufbewahrungsfrist,
     V-01), zeigt die Liste ihn als „Gesperrt"; lehnt der Server ab, steht sein Satz da.
   - „Im Browser öffnen" führt nach `<Server>/Open/<type>/<id>` (Datensatzarten `contacts.contact` und `items.item` aus V-01 und V-02);
     ein neuer, noch nicht gespeicherter Datensatz hat den Knopf nicht.
8. **Zurück und ungespeicherte Eingaben:** „Zurück" mit geänderten Feldern fragt „Änderungen verwerfen?". Wechselt die Firma oder geht
   die Verbindung verloren, schließt das Formular nicht von selbst.
9. `SampleCompany` und `FakeMatBiz` bekommen die Kontakte und Artikel der Mockups (Hotel Hafenblick KG, Studio Nordlicht, Café Elbblick,
   Praxis Dr. Albers, Thomas Brandt; Plattenspieler PS-200 `A-00044`, Phono-Vorverstärker PV-20 `A-00087`, Lautsprecherkabel `A-00214`,
   Riemen `A-00301`) und die Wege beider Module samt 409 und `422 invalid` mit `field`. `Snapshot`: `contacts`, `contact-form`, `items`,
   `item-form`, je hell und dunkel; `PageRegistry.Register` für die Schlüssel der Einträge „Kunden" und „Artikel".

### Dienste (Business)

- `ContactService`: `List(ContactFilter)`, `Find(id)`, `New(kind)`, `ProblemsOf(input)`, `SaveAsync(id, input, revision)`,
  `DeleteAsync(id, revision)`, `AddressesAsync(id)`, `SaveAddressAsync(…)`, `PersonsAsync(id)`, `NotesAsync(id)`, `AddNoteAsync(…)`, `WebUrlOf(id)`.
- `ItemService`: `List(ItemFilter)`, `Find(id)`, `New(kind)`, `ProblemsOf(input)`, `SaveAsync(id, input, revision)`, `DeleteAsync(id,
  revision)`, `PricesAsync(id)`, `AddPriceAsync(…)`, `RemovePriceAsync(…)`, `PriceFor(item, tiers, quantity, group, day)`, `WebUrlOf(id)`.
- `Lookups`: `Units()`, `Categories()`, `List(name)`, `FieldsOf(recordType)`, `RefreshAsync()`.
- Alle geben die DTOs aus `MatBiz.Contracts` zurück; der Client führt keine eigenen Modelle für Kontakt und Artikel.

### Schnittstellen

| | |
|---|---|
| Seiten | „Kunden" bzw. Kontakte (Liste, Formular), „Artikel" (Liste, Formular) |
| API (genutzt) | `/api/apps/v1/contacts`: `GET`, `POST`, `GET/PUT/DELETE {appId}`, `{appId}/addresses`, `{appId}/persons`, `{appId}/notes`; `/api/apps/v1/items`: `GET`, `POST`, `GET/PUT/DELETE {appId}`, `{appId}/prices`, `GET categories`; `GET fields/{recordType}`, `GET lookups/{list}` |
| Rechte | `contacts.read`, `contacts.write`, `contacts.delete`; `items.read`, `items.write`, `items.delete`, `items.purchasePrices` |
| Module | `contacts`, `items` aus `me.modules` |

## Nicht im Umfang

- Belege zum Kontakt, „Neues Angebot" und „Neue Rechnung" in der Aktionszeile, Reiter „Belege" am Kontakt: D-06.
- Bestand am Artikel, Lieferantenkonditionen: D-07. Etiketten und Scanner: D-08. Anlegen ohne Netz: D-09.
- Bilder hochladen und ordnen, Varianten, Kategorien pflegen, Import und Export, Verlauf am Datensatz (K-14): kein Paket dieses
  Abschnitts; der Knopf „Im Browser öffnen" führt dorthin.
- Felder und Wertelisten anlegen: K-10 (Web). Server-Seite beider Module: V-01, V-02. Preislisten je Kunde: E-15.

## Fertig, wenn

- [ ] `ContactTests.A_contact_is_saved_through_the_api_and_the_cache_has_the_answer` und
      `ContactTests.A_refusal_of_the_server_names_the_field` (`422 invalid` mit `field: "email"` → `BusinessException` mit diesem Feld).
- [ ] `ContactTests.An_older_save_is_a_conflict_and_overwrites_nothing` (zwei Stände im `FakeMatBiz`).
- [ ] `ItemTests.The_tier_price_shown_is_the_one_of_the_domain_package` und `ItemTests.Purchase_prices_show_only_with_the_right`.
- [ ] `LookupTests.Units_categories_and_field_definitions_are_readable_offline`.
- [ ] `AccessTests.Without_the_right_or_offline_no_service_writes` (die Dienste lehnen ab, nicht nur die Knöpfe).
- [ ] UI-Test `A_contact_is_made_in_its_form_and_gets_its_number_from_the_server` (nach dem Kundentest der Vorlage).
- [ ] UI-Test `An_error_of_the_server_shows_at_its_field_and_brings_its_tab_forward`.
- [ ] UI-Test `Offline_the_lists_read_and_nothing_that_changes_can_be_pressed` (nach dem Test zur schreibgeschützten Bibliothek).
- [ ] UI-Test `A_change_on_the_server_appears_in_the_open_list_and_keeps_the_selection`.
- [ ] `Every_page_opens_in_light_and_dark` und `No_window_writes_a_colour_of_its_own` schließen die vier neuen Seiten ein; Bilder liegen
      in `docs/images`.
- [ ] Texte deutsch in Satzschreibung, Build ohne Warnung, `--self-test` grün, `CLAUDE.md` nachgeführt (Abschnitt „So entsteht eine Seite").

## Hinweise

- Die Reihenfolge der Aktionen ist fest: von positiv nach negativ, „Löschen" abgesetzt rechts der Lücke, Pager rechts unten (Regel der
  Vorlage und von MatUi). Liste und Formular sind eigene Seiten, kein Dialog.
- Steuerelemente einmal im Konstruktor bauen und Sichtbarkeit schalten (Avalonia erlaubt keinen zweiten Elternteil).
- Die Nummer eines Kontakts oder Artikels vergibt der Server (Nummernkreise `contacts.contact`, `items.goods`, `items.service`). Das Feld
  ist bei einem neuen Datensatz leer und gesperrt, mit dem Hinweis „wird beim Speichern vergeben".
- Begriffe der Branche („Kunden" → „Gäste") kommen mit den Titeln aus `GET menu` (D-04). Feste Texte dieser Seiten nutzen sie über eine
  Funktion `Terms.Of(key)`, damit die Wörter nicht in jeder Seite stehen; ohne Begriff vom Server gilt der deutsche Standard.
- Die Größe M setzt voraus, dass D-03 und D-04 stehen. Reicht eine Sitzung nicht, ist der Schnitt: erst Kontakte vollständig mit allen
  Tests, dann Artikel.

## Umsetzung (25.12.2026)

Repo MatBizDesktop, Branch `wp/D-05-kontakte-artikel`.

- **Muster für jede Seite:** `CLAUDE.md` des Clients, Abschnitt „So entsteht eine Seite". Vorlage ist `ContactPages.cs`, zweites Beispiel `ItemPages.cs`.
- **Rahmen:** `RecordListPage<T>` (Liste), `RecordForm<T>` (Formular eines Datensatzes), `FormPage` (Formular eines Teils, z. B. Anschrift oder Preis),
  `PartList<T>` (Tabelle im Formular, online gelesen). Konflikt, „Änderungen verwerfen?", Firmenwechsel, fehlende Verbindung und Fehler am Feld sind darin erledigt.
- **Bausteine:** `BizCells`, `ChoiceBox`, `DateInput`, `CustomFieldsPanel`, `ConflictBar`, `Formats`, `Lookups`, `Terms`, `WriteAccess`.
- **Anmelden:** Arten und Seiten stehen je in einer Zeile in `ModulePages`; `Register` und `RegisterRecord` gehören zusammen.
- **Eingaben:** Jede geht durch `Input(…)`; `InputOf(dto)` gibt jedes Feld zurück, denn der Server leert, was fehlt.
- **Teile eines Datensatzes** lädt ein Formular über `AtHome(…)`, so fragt es nach einem Firmenwechsel nie die andere Firma.
- **Wertelisten** liest `Lookups` beim Öffnen der Firma und nach jedem neuen `me`; der nächste Abgleich legt sie in den Cache.
- **Abweichungen:** Das Recht heißt `items.purchase_prices`. Preise lassen sich nur anlegen und löschen, der Server hat kein PUT. Eine Person am Kontakt wird
  mit „Zuordnung lösen" getrennt.
- **Für D-06:** Positionen bekommen eine eigene Seite (`FormPage`). „Neues Angebot", „Neue Rechnung" und der Reiter „Belege" gehören in `ContactForm`; der Platz
  für weitere Knöpfe kommt in `RecordForm`, nicht je Seite. `ItemService.PriceFor`, `NetPriceOf` und `RateClasses` sind bereit.
- **Für D-07:** Bestand und Lieferantenkonditionen als weiterer Reiter mit `PartList` in `ItemForm`; `TracksStock` wird durchgereicht, aber nicht gezeigt.
