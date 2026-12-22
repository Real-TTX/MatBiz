---
id: V-05
title: Beleg-Editor im Web
phase: V
lane: server
repo: MatBiz
size: L
depends: [V-01, V-02, V-04]
status: fertig
---

# V-05 · Beleg-Editor im Web

## Ziel

Jede Belegart bekommt dieselben Bausteine für ihre Seiten: eine Bearbeiten-Seite wie im Mockup (Kontakt wählen, Steuerfall, Positionen
im Raster mit Tastatur, Summen je Steuersatz), eine Ansicht mit Belegkette und Aktionen und eine Liste. Ein Modul schreibt danach nur
noch dünne Seiten. Was beim Erfassen hilft (Vorgaben aus dem Kontakt, Text und Preis aus dem Artikel), liegt als Dienst in der
Geschäftsschicht und steht damit auch in der API für den Desktop-Client.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.3, 5.2, 5.3 und 6; `docs/rebuild/README.md`, Entscheidung 5.
- Mockup `docs/rebuild/mockups/04-beleg.html` (Bild `png/04-beleg.png`): Kopf mit Kundenkarte, Ansprechpartner, Datum, „Gültig bis",
  Steuerfall, Zahlungsbedingung; Umschalter Netto/Brutto; Raster mit Textzeile; Summen; Knöpfe; Seitenbereich. `mk-…` ist Zeichnung.
- Code auf `next`: aus V-04 `IDocuments`, `DocumentInput`, `DocumentDto` (`Totals`, `Problems`, `Actions`), `DocumentTypeDefinition`,
  `ITaxProfiles`, `IPaymentTerms`, `DocumentApi`; aus K-12 `ListRequest`, `ListDefinitionDto`, `ListViews`, `_BizTable`; aus K-14 die
  Partial `_History`; aus K-13 `ILineExtensions`, `_RecordActions`, `_RecordTabs`.
- Aus V-01 und V-02 auf `next`: `IContactReader`, `IItemReader` mit Umsetzung; U-02 (Markup und Ereignisse von `mat-lines`).
- MatBill, `origin/dev` (nur lesen, `git -C ../MatBill show origin/dev:<Pfad>`): `src/MatBill/Pages/Shared/_DocumentEditor.cshtml`,
  `_DocumentLine.cshtml` (Felder mit `data-field`, Namen `Input.Lines[2].Name`, Vorlage mit Index −1, `inputmode="decimal"`),
  `DocumentModels.cs`, `src/MatBill/Services/DocumentInput.cs` (`LineInput`, `DocumentInputs`: Formular mit Textwerten),
  `src/MatBill/wwwroot/js/app.js` (`initEditor`). Nicht übernehmen: das Papier (`mb-doc`), Rechnen im Skript, die Endpunkte
  `/api/customers` und `/api/products` in `Program.cs` (sie greifen auf `MbDbContext`).
- Branch `gen2`: `src/Modules/MatBiz.Modules.Sales/Services/SalesService.cs`, Methoden `Copy` (Rechnungsanschrift: Vorgabe der Art,
  sonst Hauptanschrift; Lieferanschrift; Hauptansprechpartner) und `SaveLineAsync` (was fehlt, kommt aus dem Artikel; ein getippter
  Preis gilt); `tests/MatBiz.Tests/Integration/PriceTiersTests.cs`.
- MatDesign, `origin/dev`: `docs/RAZOR.md` (`<mat-field>`, `<mat-buttons>`, `_MatFormSummary`, `UiPageModel`), `docs/ADOPTING.md`
  (`FORM-25`: `data-picker="select"` mit `data-source-url`, Antwort `{ items: [ { value, name, description } ], more, total }`).

## Positionen (gilt vor allem, was unten anders steht)

Entscheidung des Inhabers vom 22.12.2026: Positionen werden **nicht in der Tabelle** bearbeitet (`LIST-01`: eigene Seite zum Anlegen
und Bearbeiten, kein Inline-Edit, kein Dialog). Damit entfallen die Eingabefelder der Punkte 6 und 9, `UseLinesGrid` und das Skript,
das Zeilen hinzufügt.

- **Beleg-Seite:** Kopf als Formular, darunter die Positionen als Tabelle nur zum Lesen (Pos, Bezeichnung mit Artikelnummer, Menge,
  Einheit, Einzelpreis, Rabatt, USt, Gesamt), am Telefon als Karten. Der Titel einer Zeile öffnet ihre Seite. Unter der Tabelle links:
  „Position hinzufügen", „Text hinzufügen". Die Reihenfolge ändert man wie in anderen Listen von MatUi (Griff, ohne Skript Knöpfe).
- **Positionsseite:** Artikel (Auswahlfeld, freier Text erlaubt), Beschreibung, Menge, Einheit, Einzelpreis mit Herkunft, Rabatt,
  Satzklasse, abweichender Steuerfall, Felder aus Modulen (`ILineExtension`), Gesamt. Knöpfe unter den Feldern: „Speichern und
  nächste", „Speichern", „Zurück", Abstand, „Löschen". „Speichern und nächste" öffnet eine leere Position mit dem Fokus im Artikel, so
  bleibt das Erfassen vieler Positionen schnell und geht ganz mit der Tastatur.
- **Speichern:** Ein neuer Beleg wird mit seinem Kopf als Entwurf angelegt, danach kommen die Positionen dazu. Führt ein Knopf vom Kopf
  zu einer Position, wird der Kopf vorher gespeichert; ungespeicherte Eingaben gehen nie verloren. Jede Position speichert gegen die
  Revision des Belegs, ein alter Stand ergibt einen Konflikt und überschreibt nichts.

## Umfang

**Sitzung 1: Erfassungshilfe in der Geschäftsschicht, API.**

1. Lese-Verträge: `IContactReader` und `IItemReader` aus V-01 und V-02 gelten unverändert; ist ein Modul aus, liefert die leere
   Umsetzung `Available` falsch, und der Editor arbeitet mit freien Feldern.
2. `IDocumentEditor` in `src/MatBiz.Kernel/Documents/Editing/` (unten): `ApplyContactAsync` ist der Port von `Copy`, `ResolveLineAsync`
   der von `SaveLineAsync`. Die Regel der Marge liegt rein in `src/MatBiz.Domain/Documents/MarginMath.cs`.
2a. Schreib-Vertrag für Preise `IPriceSource` in `src/MatBiz.Contracts/Documents/` (`ResolveAsync(PriceRequest(ContactAppId, ItemAppId,
   Quantity, Day, PriceMode, Currency))` → `PriceOffer?` mit `Price`, `Source`, `Label` und `Specificity`: Kontakt vor Gruppe vor
   allgemein). `ResolveLineAsync` fragt nach `IItemReader.LineAsync` alle Quellen der eingeschalteten Module (E-15 liefert die erste);
   es gewinnt nach der Einstellung `doc.priceRule` der spezifischste Preis (Vorgabe `specific`, bei Gleichstand der niedrigere) oder
   der niedrigste (`lowest`). Ein getippter Preis gilt vor allem. Die Position merkt sich die Quelle als Hinweis im Editor; ohne
   Quelle ist das Ergebnis dasselbe wie nur mit `IItemReader`.
3. `DocumentApi.MapDocumentType` bekommt drei Endpunkte, die nichts speichern: `POST prepare`, `POST line`, `POST price-mode`.

**Sitzung 2: Bearbeiten-Seite, ohne Skript benutzbar.**

4. `src/MatBiz.Web/Documents/`: `DocumentForm` (Formularmodell mit Textwerten, Positionen als `Input.Lines[i].<Feld>`),
   `DocumentFormBinder` (`ToInput`, `FromInput`; Zahlen liest `Amount.TryParse` aus `MatBill.Domain`, geschrieben wird in der Sprache
   der Person; ein `DocumentProblemDto` landet im `ModelState` am Feld von Kopf oder Position) und die abstrakte Seite
   `DocumentEditPage : UiPageModel` mit `TypeId`, `Defaults` und den Handlern `OnGetAsync(id, contact, copyOf)`, `OnPostSaveAsync`,
   `OnPostDeleteAsync`, `OnPostContactAsync`, `OnPostLineAsync` (hinzufügen, entfernen, verschieben), `OnPostPriceModeAsync`,
   `OnPostCalculateAsync` (JSON: `DocumentDto` aus `IDocuments.CalculateAsync`), `OnGetContactsAsync(q, page)`, `OnGetItemsAsync(q, page)`
   (JSON in der Form von `FORM-25`). Die Seite einer Belegart erbt und nennt nur `TypeId` und `Defaults`.
5. Partials in `src/MatBiz.Web/Pages/Shared/Documents/`: `_DocumentEditor`, `_DocumentHead`, `_DocumentLines`, `_DocumentLine`,
   `_DocumentTotals`, `_DocumentSide`. Der Kopf zeigt die Kontaktkarte mit Auswahlfeld (Rolle nach `ContactRole`), Ansprechperson,
   Rechnungs- und Lieferanschrift als Auswahl, Datum, Leistungsdatum, „Gültig bis", Bezug, Betreff, den Steuerfall (Fälle des Profils
   in der Richtung der Belegart, Namen aus `TaxTexts`, der Vorschlag markiert; `ExemptionReason` nur, wenn der Fall ihn verlangt),
   die Zahlungsbedingung aus `IPaymentTerms` und die Felder der Belegart (`Fields`). Ohne `IContactReader.Available` sind Name und
   Anschrift freie Felder.
6. Positionen zuerst als einfache Zeilen: je Position ein `tbody` mit Artikel (Auswahlfeld, freier Text erlaubt), Menge, Einheit,
   Einzelpreis, Rabatt, Satzklasse (Auswahl mit dem Satz zum Leistungsdatum, „19 %"), Gesamt als `output`; in der Detailzeile
   Beschreibung und abweichender Steuerfall; Textzeile (`Kind = Text`); versteckt `AppId`, `ItemAppId`, `SourceLineAppId`. Hinzufügen,
   Entfernen und Verschieben sind Sende-Knöpfe an `OnPostLineAsync`. Am Telefon ist jede Position eine Karte (`td[data-label]`).
7. Summen wie im Mockup aus `DocumentTotalsDto`: Zwischensumme, Belegrabatt (Prozent oder Betrag, mit Bezeichnung), Netto, je
   Steuerzeile „19 % USt auf 5.445,38 €", Brutto; bei `Gross` „enthaltene USt"; darunter Hinweise der Steuerfälle und Skontozeile.
   `src/MatBiz.Web/wwwroot/js/documents.js` (ohne Build-Schritt) sendet das Formular nach einer Änderung an `?handler=Calculate`
   (150 ms gebündelt) und schreibt Beträge, Summen und Probleme in die Seite; ohne Skript tut das der Knopf „Neu berechnen".
8. Vorführung: Das Beispielmodul `sample` (F-02) meldet die Belegart `sample.note` an und bekommt Liste, Bearbeiten und Ansicht aus
   diesen Bausteinen; daran hängen die Seitentests und der Durchlauf.

**Sitzung 3: Raster, Erweiterungen, Ansicht, Liste.**

9. `mat-lines`: Trägt das eingebundene MatUi den Baustein (prüfen: Abschnitt `lines` in `matui.js` der Version aus `MatUiVersion`),
   zeichnet `_DocumentLines` das Markup aus U-02 (`data-lines`, `data-lines-name="Input.Lines"`, `data-field`, Vorlage);
   `documents.js` rechnet auf `mat:lines-change` neu und fragt auf `mat:lines-pick` `?handler=Line`, um Text, Einheit, Preis und
   Satzklasse mit `MatUi.lines.set` zu setzen. Sonst bleiben die einfachen Zeilen. Geschaltet wird an einer Stelle (`UseLinesGrid`).
10. Zusatzfelder (K-13): `ILineExtensions.For(LineScope(typeId, MovesGoods))` liefert je Position Felder für die Detailzeile, Namen
    `Input.Lines[i].Ext[<Id>.<Schlüssel>]`, abgelegt in `DocumentLineInput.Extensions` unter der Id der Erweiterung; Fehler
    `ext.<Id>.<Schlüssel>` stehen am Feld. Geprüft wird in `IDocuments` (V-04: `ValidateAllAsync` beim Speichern mit `Draft`, beim
    Festschreiben mit `Commit`); der Editor zeigt nur die Probleme.
11. Ansicht: abstrakte `DocumentViewPage` mit `_DocumentView` (nur lesen), `_DocumentChain` (`ChainAsync`), `_DocumentActions` (Knöpfe
    aus `DocumentDto.Actions` als POST mit `data-confirm`; verlangt die Aktion einen Grund, ist sie ein kleines Formular mit einem
    Feld), `_History` und den Beiträgen anderer Module (`_RecordActions`, `_RecordTabs`).
12. Liste: abstrakte `DocumentListPage`; `DocumentLists.Definition(typeId)` → `ListDefinitionDto` (Filter Zustand, Kontakt, Zeitraum;
    Sortierung Datum, Nummer, Betrag; Spalten Nummer, Datum, Kontakt, Zustand, Netto, Brutto), bildet `ListRequest` auf `DocumentQuery`
    ab und zeichnet mit `ListViews` und `_BizTable` samt gespeicherten Ansichten.
13. Seitenbereich: „Nächster Schritt" (Zustand, Aktionen, „Als … übernehmen" für jede Belegart, die diese als Vorgänger nennt),
    „Marge" (nur wenn `MarginAsync` etwas liefert), „Verlauf". Seiten `/Settings/PaymentTerms` und `…/Edit` über `IPaymentTerms`.
    Texte in `doc.de.json` und `doc.en.json` (die Dateien aus V-04). Dieses Paket legt keine Tabelle an.

### Dienste (Business)

- `IDocumentEditor`: `NewAsync(typeId, DocumentDefaults)` → `DocumentInput` (Datum aus der Uhr des `Actor`, Zahlungsbedingung mit
  `IsDefault`); `ApplyContactAsync(typeId, input, contactAppId, personAppId = null)` (Momentaufnahme aus
  `IContactReader.SnapshotAsync`, Zahlungsziel und Steuerfall des Kontakts, sonst `TaxEngine.Suggest`);
  `ResolveLineAsync(typeId, input, itemAppId, quantity, typed = null)` → `DocumentLineInput` aus `IItemReader.LineAsync` mit
  Preisgruppe des Kontakts, Belegdatum und Preismodus, danach die `IPriceSource` (Schritt 2a); `SwitchPriceModeAsync(typeId, input, priceMode)` (eine Artikelposition, deren
  Preis dem des Artikels im alten Modus gleicht, bekommt den im neuen; alle anderen bleiben und stehen in `Kept`); `CopyAsync(appId)`
  → neuer Entwurf ohne Nummer mit heutigem Datum; `MarginAsync(typeId, input)` → `DocumentMarginDto?` (Netto der Artikelpositionen
  minus Menge mal Einkaufspreis aus `IItemReader.FindManyAsync`; `null` ohne das Recht auf Einkaufspreise).
- `MarginMath.Of(net, cost)` → Betrag und Prozent vom Netto mit einer Nachkommastelle.
- DTOs in `src/MatBiz.Contracts/Documents/`: `DocumentDefaults(PriceMode, ValidDays?, IntroText?, ClosingText?)`, `DocumentMarginDto`,
  `PriceModeResult(Input, Kept)`, `PrepareInput`, `LineRequest`, `PriceRequest`, `PriceOffer`.
- `IPriceSource` (Naht für Preisquellen anderer Module, Schritt 2a).

### Schnittstellen

| | |
|---|---|
| Seiten | Bausteine ohne eigene Adresse; `/sample/Notes`, `/sample/Notes/Edit`, `/sample/Notes/Details`; `/Settings/PaymentTerms`, `/Settings/PaymentTerms/Edit` |
| API | je Belegart unter `/api/apps/v1/<modul>/<segment>`: `POST prepare` (`{ contactAppId?, personAppId?, copyOf? }` → `DocumentInput`), `POST line` (`{ input, itemAppId, quantity }` → `DocumentLineInput`), `POST price-mode` (`{ input, priceMode }` → `PriceModeResult`) |
| Rechte | das Schreibrecht der Belegart für alle drei Endpunkte; Zahlungsbedingungen wie in V-04 |
| Ereignisse | keine |
| Einstellungen | `doc.priceRule` (`specific` oder `lowest`, Vorgabe `specific`); sonst reicht das Modul der Belegart Vorgaben als `DocumentDefaults` herein |
| Erweiterungspunkte | `DocumentEditPage`, `DocumentViewPage`, `DocumentListPage`, die Partials, `IDocumentEditor`, `IPriceSource`; nimmt `ILineExtension` auf |

## Nicht im Umfang

- Regeln, Ablage, Festschreiben, Kette: V-04. Die Seiten der Belegarten: V-06, V-09, W-02, W-03, W-04. Kontakte und Artikel: V-01, V-02.
- Der Baustein `mat-lines` und sein Skript: U-02 (MatDesign). Hier entsteht kein eigenes Raster-Skript und keine Kopie.
- PDF und Seitenbilder: V-07. Der Knopf „Vorschau" speichert den Entwurf und zeigt dessen Seitenbilder, wenn `IDocumentOutput`
  vorhanden ist (prüfen); eine Vorschau ungespeicherter Eingaben braucht eine Methode, die V-07 nicht hat: Vorschlag anlegen.
- „Senden": V-11 (über `IRecordActions`). Textvorschläge: C-06; Einleitung, Schlusstext und Positionstext tragen dafür `data-doc-text`.
  Karte „Lager" mit Verfügbarkeit: braucht `IStockReader` (W-01): P-12.
- Editor im Desktop-Client: U-06, D-06. Selbsttätiges Speichern und Entwürfe ohne Netz: im Web nicht geplant (Client: D-09).

## Fertig, wenn

- [x] `DocumentEditorTests` (Dienst, echte Datenbank, `FakeContactReader` und `FakeItemReader` im Testprojekt):
      `Applying_a_contact_copies_addresses_person_and_terms_and_suggests_the_tax_case` (Vorgabe der Art, sonst Hauptanschrift;
      Unternehmer in FR mit USt-IdNr. → `intra-eu-supply`); `A_line_takes_text_unit_and_price_from_the_item_and_a_typed_price_wins`
      (aus `PriceTiersTests`: 15,00; ab 10 Stück 13,00; Gruppe `haendler` 12,00; getippt 9,50 bleibt);
      `A_price_source_wins_by_specificity_or_by_lowest_price` (Test-Quelle mit Kontaktpreis; `doc.priceRule` beide Werte; ohne Quelle
      wie vorher).
- [x] `Switching_the_price_mode_refetches_untouched_prices_and_keeps_typed_ones`; `A_copy_has_no_number_and_todays_date`;
      `The_margin_needs_the_right_for_purchase_prices`; `MarginMathTests` in `tests/MatBiz.Domain.Tests/Documents` (Netto 5445,38 und
      Einstand 3741,38 → 1704,00 und 31,3 %, die Zahlen des Mockups).
- [x] `DocumentFormBinderTests`: „1.234,56" und „1234.56" ergeben 1234,56; ein Problem an der zweiten Position steht an
      `Input.Lines[1].Quantity`, `tax_buyer_vat_id_missing` am Steuerfall; ein Feld, das die Belegart nicht kennt, wird verworfen.
- [x] Seitentests an `sample.note` (`PageKit`): ohne Skript Position hinzufügen, speichern, wieder öffnen; eine alte `Revision`
      speichert nichts und zeigt den Hinweis mit dem aktuellen Stand; ohne Schreibrecht 403; Modul aus 404.
- [x] `The_totals_of_the_mockup_show_on_the_page`: sechs Positionen, eine Textzeile, Nachlass 54,82 → „5.500,20", „5.445,38",
      „1.034,62", „6.480,00"; mit englischer Sprache „5,500.20". `Calculate_returns_what_saving_would_store`.
- [x] API-Tests: `prepare`, `line` und `price-mode` antworten und speichern nichts; ohne Schreibrecht 403; Vertragstest aktualisiert.
- [x] `LineExtensionEditorTests` mit einer Test-Erweiterung: Ihr Feld erscheint in der Position, ein Fehler der Stufe `Draft` steht
      am Feld, eine Ablehnung der Stufe `Commit` erscheint bei der Aktion.
- [x] `DocumentListTests` (Filter nach Zustand, Suche nach Nummer und Kontakt, gespeicherte Ansicht) und `DocumentViewTests` (Kette,
      Aktionen des Zustands, Aktion mit Grund).
- [x] Ende zu Ende, `tests/e2e/flows/25-documents.mjs` (Rahmen aus F-06): Kontakt wählen, fünf Positionen nacheinander über
      „Speichern und nächste" erfassen, eine ändern, verschieben und löschen, Nachlass, speichern, Aktion ausführen; bei 390 px sind Positionen Karten.
- [x] Texte deutsch und englisch, Architekturtests grün (kein EF Core und kein `Data`-Namensraum in `MatBiz.Web`), Build ohne Warnung.

## Hinweise

- **Entscheidung des Inhabers** (README, Entscheidung 5, 22.12.2026): kein Raster, kein Inline-Edit; siehe „Positionen" oben.
- K-12 und K-13 (`ILineExtension`) sind mit M1 fertig; V-01 und V-02 stehen in `depends`, ihre Verträge gelten unverändert.
- Im Browser wird nicht gerechnet: `documents.js` trägt Werte hin und her, Beträge kommen immer aus `IDocuments.CalculateAsync`. So
  zeigen Web und Client dieselben Cent. Skripte kommen nur aus dem eigenen Web-Root (CSP), ohne Inline-Skript und Inline-Stil.
- Schichten: Seiten und Handler rufen nur `IDocuments`, `IDocumentEditor`, `IPaymentTerms`, `ITaxProfiles` und die Lese-Verträge.
  `DocumentForm` bleibt in `MatBiz.Web`; in `MatBiz.Kernel` gibt es keinen `HttpContext`.
- `/documents/…` gehört dem Modul `documents` (Dokumente). Was dem Belegkern gehört, heißt `doc`: gemeinsame Seiten unter `/doc/…`
  (Datei, Senden, Freigeben), Einstellungen `doc.*`, Texte `doc.*`. Die Bearbeitungsseiten einer Belegart liegen im Bereich ihres Moduls und erben von den Seiten dieses Pakets. Der Preismodus eines neuen Belegs ist `Net`, wenn
  das Modul nichts anderes hereinreicht.

## Umsetzung (22.12.2026)

- **Domain** (`MatBiz.Domain` 0.11.0): `Documents/MarginMath.cs` (`Of(net, cost)` → `Margin(Amount, Percent)`, eine Nachkommastelle).
- **Contracts** (0.33.0): `Documents/EditorDtos.cs` mit `DocumentDefaults`, `DocumentMarginDto` (mit `MissingCost`), `PriceModeResult`, `PrepareInput`,
  `LineRequest`, `PriceModeInput` (Körper von `POST price-mode`), `PriceRequest`, `PriceOffer`, `PriceSpecificity`, `IPriceSource`,
  `DocumentLineExtensionField`, `LineChange`/`LineChangeKind` (eine Position ändern), `PricesFollowed`. Zusätzlich: `DocumentLineInput.PriceSource` und
  `PriceMissing` (Hinweise des Editors, nicht gespeichert), `DocumentQuery.Sort`/`Descending` mit `DocumentSorts`, `DocumentTypeDto.PagePath`,
  `ItemRights.PurchasePrices`, `FilterDefinitionDto.AnyValue` (ein Filter, der jede Id nimmt: der Kontakt einer Belegliste).
- **Abweichung Namen:** wie V-04 heißen die Kennungen in DTOs und JSON `…Id` statt `…AppId` (`PrepareInput(ContactId, PersonId, CopyOf)`,
  `LineRequest(Input, ItemId, Quantity, UnitPrice?)`, `PriceRequest(ContactId, ItemId, …, PriceGroup)`). `LineRequest.UnitPrice` ist der getippte Preis.
- **Kern** (`src/MatBiz.Kernel/Documents/Editing/`): `IDocumentEditor`/`DocumentEditor` (`NewAsync`, `ApplyContactAsync`, `ResolveLineAsync`,
  `RepriceAsync`, `FollowPricesAsync`, `ChangeLineAsync`, `SwitchPriceModeAsync`, `CopyAsync` (gibt den Entwurf als `DocumentInput` zurück),
  `PrepareAsync`, `MarginAsync`, `LineFieldsAsync`), `DocumentInputs.From(DocumentDto)`, `DocumentLists` (Definition, `Query`, `Result`,
  `services.AddDocumentList(typeId, href)`; Listen-Id = Id der Belegart). `ChangeLineAsync(documentId, revision, LineChange)` fügt eine Position
  hinzu, ändert, verschiebt oder entfernt sie und speichert über `IDocuments.UpdateAsync` gegen die Revision (dieselben Prüfungen und Summen wie der
  ganze Beleg; ein alter Stand ist ein Konflikt). Preisquellen meldet ein Modul mit `module.PriceSource<T>()` an (`PriceSourceDefinition`, nur
  eingeschaltete Module). Einstellung `doc.priceRule` im Manifest des Kerns; der Preis des Artikels zählt als „allgemein". Preisgruppe:
  `ContactSnapshot.PriceGroup`, sonst die Gruppe des Kontakts. `DocumentTypeDefinition.PagePath` nennt die Seiten einer Belegart.
- **API:** `DocumentApi.MapDocumentType(group, typeId, defaults = null)` mountet zusätzlich `POST prepare`, `POST line`, `POST price-mode`
  (Schreibrecht der Belegart); die API ganzer Belege bleibt für den Client, wie sie ist. Vertrag `tests/contracts/documents.json` nur ergänzt
  (17 Wege mit denen von V-07), `openapi-v1.json` ebenso.
- **Web** (`src/MatBiz.Web/Documents/`): `DocumentForm` (der Kopf), `DocumentLineForm` (eine Position), `DocumentFormBinder` (`ToInput`/`FromInput`
  für den Kopf, `ToLine`/`Line` für eine Position, `AddProblems`, `AddLineProblems`, `FieldName`, `LineFieldName`), `DocumentFormat`,
  `DocumentPageModel` (nimmt den `IServiceProvider` des Scopes; `HttpContext` kommt in `Documents/` nicht vor), `DocumentEditPage` (Beleg),
  `DocumentLinePage` (Position), `DocumentViewPage` (Handler `Action`, `Successor`), `DocumentListPage`, Ansichtsmodelle (`DocumentEditorView`,
  `DocumentLineView`, `DocumentTotalsView`, `DocumentDetailsView`). Partials in `Pages/Shared/Documents/`: `_DocumentEditor`, `_DocumentHead`,
  `_DocumentLines` (Tabelle zum Lesen), `_DocumentLineEditor` (Seite einer Position), `_DocumentTotals`, `_DocumentSums`, `_DocumentSide`,
  `_DocumentView`, `_DocumentChain`, `_DocumentActions`, `_DocumentList` (eingebunden mit vollem Pfad). `wwwroot/js/documents.js` für beide Seiten.
- **Beleg-Seite** (Entscheidung vom 22.12., „Positionen" oben): Kopf als Formular (`mat-cols`: ab 1200 px Kopf (8) und Seitenbereich (4) nebeneinander,
  darunter die Positionen über die ganze Breite, dann Texte (7) und Summen (5) mit dem Nachlass, Knöpfe, Verlauf). Die Positionen sind eine
  `mat-table` zum Lesen (Pos, Bezeichnung mit Artikelnummer als Link auf ihre Seite und ihren Problemen, Menge, Einheit, Einzelpreis, Rabatt, USt,
  Gesamt), am Telefon Karten. Darunter links „Position hinzufügen" und „Text hinzufügen" (`?handler=AddLine`): Sie speichern den Kopf (ein neuer
  Beleg wird als Entwurf angelegt, eine Kopie mit den Positionen ihres Originals) und öffnen die Seite einer neuen Position. Die Reihenfolge ändern
  Knöpfe je Zeile (`?handler=MoveLine`, auch ohne Skript; speichern den Kopf vorher); der Fokus liegt danach auf der Zeile. **Abweichung:** MatUi
  0.18.1 hat den Griff (`data-reorder`, `mat-item__handle`) nur für `mat-itemlist`, nicht für Tabellen; ein eigenes Zieh-Skript gibt es nicht.
  Die Aktionen im Seitenbereich speichern den Kopf und führen dann genau das aus (`?handler=Action`). `Calculate` antwortet dem Skript mit Summen,
  Seitenbereich, Preis und Betrag jeder Zeile und dem Hinweis, wie viele Preise Kontakt und Datum folgen.
- **Positionsseite** (`DocumentLinePage`, Vorlage `Areas/sample/Pages/Notes/Line`): Artikel (Auswahlfeld mit Quelle, FORM-25; freier Text in
  „Bezeichnung"), Beschreibung, Menge, Einheit, Einzelpreis mit Herkunft, Rabatt, Satz, eigener Steuerfall, Felder der Belegart und der Erweiterungen,
  Gesamt (vom Kern). Knöpfe: „Speichern und nächste" (auch Enter; eine leere Position folgt, der Fokus im Artikel), „Speichern", „Zurück", Abstand,
  „Löschen" (fragt). Jede Speicherung geht über `ChangeLineAsync` gegen die Revision, mit der die Seite gezeichnet wurde. Ohne Skript nimmt
  „Artikel übernehmen" den Artikel; das Skript füllt ihn sofort ein und fragt `?handler=Calculate` nach Betrag und Preis.
- **E-Mail für Rechnungen** (für V-08): Belege mit Preisen (`ShowPrices`) zeigen im Kopf `Input.Contact.InvoiceEmail` (leer: die E-Mail des Kontakts),
  auch mit dem Modul Kontakte. Den Kontakt noch einmal wählen (mit Skript die Auswahl, ohne Skript „Kontakt übernehmen", `?handler=Contact&again=true`)
  holt Ansprechpartner, E-Mail und E-Mail für Rechnungen neu; eine Person „wie im Beleg" bleibt. Neue Felder von V-08 (`EInvoiceFormat`,
  `BuyerReference`) gehen beim Speichern nicht verloren, weil der Kopf vom gespeicherten Beleg ausgeht.
- **Auf V-08 und R-04 (22.12.):** Belegarten mit `SupportsEInvoice` zeigen im Kopf „E-Rechnung" (`EInvoiceFormat`: keine, ZUGFeRD, XRechnung) und
  „Leitweg-ID" (`BuyerReference`, nur bei XRechnung sichtbar; versteckt postet das Feld nichts, der gespeicherte Wert bleibt). Die Beispielbelegart
  kann E-Rechnung. Scheitert das Festschreiben an `EInvoiceIncompleteException`, steht jeder Befund am Feld des Kopfs, sonst in der Liste über dem
  Formular; nennt er eine Position (ihre Nummer wie auf dem Papier), auch an ihrer Zeile. „Neu" der Liste und der Zahlungsbedingungen steht in
  `TopActions`; das Land des freien Kontakts ist eine Auswahl (`PlaceChoices`). Am Telefon lässt die Karte einer Position leere Zellen weg
  (`mat-table__primary`); Menge, Einzelpreis und Rabatt stehen auf der Positionsseite gleich ausgerichtet.
- **Zweite Prüfung (22.12., 23 Befunde):** Ein vereinbarter Preis (Position mit `SourceLineId`) bleibt bei Menge, Datum und Kontakt, nur der
  Preismodus rechnet ihn um (seit der Prüfung der Reparaturen mit der Entscheidung des Kerns, siehe unten); ein Preis, den der Artikel für den neuen Kontakt nicht hat, wird genannt (`PricesFollowed.Missing`).
  Der Titel einer Position ist ein Knopf, der den Kopf erst speichert (`OpenLine`); jeder andere Weg aus der Seite fragt bei ungespeicherten
  Änderungen der Browser (`beforeunload` in `documents.js`). Die Positionsseite überlagert nur, was sie zeichnet (`Line.Drawn`): Artikel bei
  ausgeschalteten Artikeln, Daten ausgeschalteter Erweiterungen und die Beschreibung einer Textzeile bleiben; Formularfelder schreiben alle Stellen.
  Ohne Kontakte folgen Name und Person der Anschrift (`NameShown`). Nur ein anderer Kontakt bringt Bedingungen, Fälligkeit, Rechnungs-E-Mail,
  Anschrift und Leitweg-ID; eine Person oder Anschrift ändert nur sich (`…ChoiceShown`). Eine Kopie arbeitet bei jedem Post auf der Kopie
  (Zeilen-Ids aus dem Schlüssel der Seite); ein neuer Beleg zweimal gepostet ist ein Entwurf. Festschreiben im Editor schreibt nur fest, was die
  Seite zeigte (`ShownGross`), sonst kommt das Formular mit Hinweis zurück. Ein Tag ohne Steuersatz ist kein Preis und kein Fehler. Eine Änderung
  nur an Positionen hebt die Revision (`DocumentService.UpdateAsync`). Gemessen: `Calculate` mit 300 Positionen und anderem Kontakt 100 ms mit dem
  Test-Leser der Artikel; mit dem echten Artikelmodul nicht gemessen.
- **Prüfung der Reparaturen (22.12., 10 Befunde):** Ein vereinbarter Preis gilt nur, solange die Position den Artikel ihrer Quellposition hat; das
  entscheidet der Editor an den gespeicherten Belegen der Kette (`ChainAsync`), nicht die Seite. Umgerechnet wird er mit dem Prozentsatz, den der
  Kern für die Position entscheidet (`CalculateAsync`: Steuerfall, Klasse, Tag, Land des Partners; 0 % und Steuerschuldnerschaft lassen ihn stehen,
  ohne Entscheidung bleibt er und wird genannt); eine Funktion für Preismodus und Folgen des Kopfs. Ein neuer Beleg, unter seinem Schlüssel noch
  einmal gepostet: der unveränderte Entwurf nimmt den zweiten Post auf; ein inzwischen geänderter bleibt, das Formular kommt wie getippt mit Hinweis,
  Link und neuem Schlüssel zurück; ein gelöschter oder festgeschriebener Schlüssel wird ersetzt; zwei Posts gleichzeitig ergeben einen Entwurf.
  Der erste Kontakt eines Belegs füllt nur, was unberührt ist (Bedingungen der Firma, keine Fälligkeit, keine Leitweg-ID getippt). Der Titel einer
  Position speichert nur, wenn sich der Kopf dem Wert nach geändert hat; ein Konflikt auf der Positionsseite lässt das Getippte neben der Meldung
  stehen, das nächste Speichern übernimmt es. „Ungespeichert" heißt in `documents.js`: jede Änderung nach dem Start, auch in einer Auswahl, nur
  nicht, was das Skript selbst schreibt; eine Seite aus einem Post, der nichts gespeichert hat, beginnt ungespeichert (`data-doc-unsaved`). Der
  Titel einer Position sieht aus wie der Link einer Liste (`.biz-link` in `app.css`, bis MatUi einen solchen Knopf hat: P-16).
  **Bekannte Grenze:** Als Web-App auf iPhone und iPad installiert zeigt der Browser beim Verlassen keine Frage (`beforeunload` gibt es dort nicht);
  dafür ist nichts gebaut.
- **Ohne Skript:** Kontakt und Artikel sind Auswahlfelder mit Quelle; ohne Skript nehmen „Kontakt übernehmen"/„Artikel übernehmen" auch eine Nummer
  oder einen Namen. Die Momentaufnahme des Kontakts reist in versteckten Feldern; ohne `IContactReader.Available` sind Name, Anschrift, USt-IdNr.
  freie Felder, alles andere reist versteckt mit.
- **Vorschau** (nach V-07): der Knopf „Vorschau" speichert den Kopf (`OnPostPreviewAsync`) und öffnet den Entwurf mit `?preview=true`; der Seitenbereich zeigt
  Seite 1 über `/doc/File?handler=Preview` und verlinkt das PDF. Die Ansicht verlinkt das PDF (`/doc/File?kind=pdf`).
- **Beispiel:** `sample.note` im Modul `sample` (Segment `doc-notes`, Nummer beim Festschreiben `BN-{YYYY}-{NNNN}`), Seiten `/sample/Notes`,
  `/sample/Notes/Edit`, `/sample/Notes/Line`, `/sample/Notes/Details` (je eine Klasse mit `[RequireRight(SampleModule.NotesRead)]` und `TypeId`).
- **Zahlungsbedingungen:** `/Settings/PaymentTerms` und `/Settings/PaymentTerms/Edit` (Recht `kernel.company.manage`), Eintrag in „Einstellungen".
- **Nach der Prüfung (22.12., 24 Befunde), auf Kopf und Positionsseite:**
  - Zahlen: `DocumentFormat.TryRead` ist die eine Stelle, die liest; sie liest in der Sprache der Person (Englisch: Komma gruppiert, Punkt
    trennt; Deutsch umgekehrt) und nur, was dort keine Zahl ist, mit `Amount.TryParse`. Formularfelder schreibt `DocumentFormat` ohne
    Tausendertrennung (`1200,5`, `1200.5`), damit sie unverändert zurückkommen: Kopf, Position, Felder der Belegart und der Erweiterungen.
    Was nicht lesbar oder außerhalb der Grenzen des Kerns ist (Prozent 0–100, Tage 0–3650, Leistungszeitraum, Beträge), steht am Feld und bleibt
    im Feld stehen, nie 0, 1 oder 14. Die Zahlungsbedingungen lesen die Tage als Text.
  - Preise: eine Position mit Preis des Editors trägt auf ihrer Seite `AutoPrice` (versteckt); steht der noch im Preisfeld, folgt der Preis der Menge
    (`RepriceAsync`), ein getippter bleibt (Hinweis „eigener Preis"). Hinweis unter dem Preis: nichts für den Verkaufspreis, „Sonderpreis" (Staffel,
    Gruppe, Zeitraum), sonst der Name der Preisquelle. Gespeichert kennt eine Position die Quelle nicht: beim Öffnen gilt ein Preis, der dem des
    Artikels gleicht, als seiner, so ändert Öffnen und Speichern ohne Änderung nichts. Ändern sich Kontakt, Datum oder Preismodus im Kopf, folgen
    alle Preise, die der Artikel unter dem alten Kopf gab (`FollowPricesAsync`), und die Seite sagt, wie viele. Ein Artikel ohne Preis lässt das Feld
    leer (`PriceMissing`, Fehler am Feld); ein leeres Preisfeld einer Artikelposition ist ein Fehler, eine getippte 0 ein Preis. Die Marge lässt
    Positionen ohne Einkaufspreis weg und nennt sie (`MissingCost`); ohne eine Position mit Einkaufspreis gibt es keine.
  - Kontakt: `ApplyContactAsync` mit demselben Kontakt ändert nur die Person; ein anderer Kontakt ohne eigene Bedingung bekommt die Standardbedingung.
    Das Formular trägt `ContactOf` (der Kontakt der Momentaufnahme); nennt die Auswahl einen anderen, nimmt jeder Post ihn zuerst. Person und
    Anschriften starten bei dem, was der Beleg hat (sonst „wie im Beleg"); nur eine gewählte Auswahl ändert etwas (Werte `same`, `main`, `kept`).
  - Artikel (Positionsseite): `ItemOf` nennt den Artikel, zu dem Text, Nummer, Einheit und Preis gehören; weicht `ItemId` ab, nimmt jeder Post den
    Artikel zuerst (er ersetzt alles des alten, auch die Beschreibung). Das Skript schreibt nur die Antwort auf die letzte Wahl und nur Felder, die
    seit der Frage niemand änderte, nie Menge und Rabatt; ein Post wartet auf eine laufende Frage. Ein geleerter Artikel nimmt Nummer und Quelle
    mit; ohne `ItemId` speichert die Position keine Artikelnummer.
  - Festschreiben auf der Beleg-Seite: `?handler=Action` speichert den Kopf (Revision des Formulars) und schreibt genau das fest; ein Konflikt
    oder ein Problem bringt das Formular zurück, nichts wird festgeschrieben.
  - Enter: auf der Beleg-Seite ist der erste Knopf ein unsichtbares „Neu berechnen", mit Skript springt Enter ins nächste Feld; auf der
    Positionsseite ist er „Speichern und nächste".
  - Nichts geht verloren: der Kopf startet vom gespeicherten Beleg und überschreibt nur seine Felder, die Positionen kommen nie aus dem Formular;
    „Fällig am" (leer = nach Zahlungsziel, fällt bei anderer Bedingung oder anderem Belegdatum weg) und „Leistung bis" sind Felder; ohne Kontakte
    reisen Kontakt-Id, Leitweg-ID, Lieferanschrift und Co. versteckt mit. Weigerungen des Kerns stehen am Feld, nie als Fehlerseite; dem Skript
    antwortet `Calculate` mit 422 `{ error, field }`, die Summen werden grau.
  - Grenzen: das Formular des Kopfs trägt keine Positionen mehr; 300 Positionen sind 300 Zeilen zum Lesen (geprüft). Die erhöhten Formulargrenzen
    sind wieder weg.
  - Kleineres: nach „Speichern und nächste" liegt der Fokus im Artikel, nach dem Verschieben und nach „Speichern" auf der Zeile; Fälligkeit,
    Marge und Befreiungsgrund folgen der Neuberechnung des Skripts; Felder der Belegart je Art (Ja/Nein, Datum, Zahl); Textzeilen sind ein
    `textarea`; „1 Position" in der Einzahl. Die Liste nimmt jeden Kontakt als Filter (`FilterDefinitionDto.AnyValue`), auch aus einer
    gespeicherten Ansicht; ein unbekannter zeigt nichts („Unbekannter Kontakt").
  - Offen: Mengenprobleme eines Gegen- oder Folgebelegs vor dem Festschreiben hängen an R-01 (`wp/R-01-belegkern`), das noch nicht auf `next` ist;
    die Probleme, die der Kern heute meldet, stehen in der Tabelle an der Zeile und auf ihrer Seite am Feld.
- **Tests:** `tests/MatBiz.Tests/Documents/Editing/` (`EditorFactory` mit `FakeContactReader`, `FakeItemReader`, Testmodul `vtest` mit
  Preisquelle und Positionserweiterung an `sample.note`; `EditorForms.FormOf` liest, was ein Browser aus einer Seite posten würde),
  `MarginMathTests`, Ende zu Ende `tests/e2e/flows/25-documents.mjs` (fünf Positionen über „Speichern und nächste", eine geändert, eine
  verschoben, eine gelöscht). `NumberTests` zählt die Kreise ohne `sample.*`. Die volle Suite läuft in der CI.
- **Für spätere Pakete:** V-06/V-09 setzen `PagePath`, rufen `AddDocumentList` und schreiben je Seite eine Klasse, die von `DocumentEditPage`,
  `DocumentLinePage`, `DocumentViewPage`, `DocumentListPage` erbt (Vorgaben über `Defaults`); die API bekommt `prepare/line/price-mode` mit
  `MapDocumentType`. E-15 meldet seine Vertragspreise als `IPriceSource`. Ein Griff für Tabellenzeilen in MatUi würde die Knöpfe zum Verschieben
  ergänzen.
