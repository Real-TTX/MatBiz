---
id: V-02
title: Modul Artikel & Leistungen
phase: V
lane: server
repo: MatBiz
size: L
depends: [K-10, K-12, K-15, K-16, V-03]
status: fertig
---

# V-02 · Modul Artikel & Leistungen

## Ziel

Das Kernmodul `items` führt Waren und Leistungen mit Einheit, Preis (netto oder brutto), Staffel- und Gruppenpreisen, Kategorien,
Bildern und Varianten. Andere Module lesen Artikel nur über `IItemReader`: Der Beleg holt dort Text, Einheit, Satzklasse und den
passenden Preis, das Lager erfährt, ob ein Artikel Bestand führt. Die Lesemodelle `ProductRef` aus Generation 2 entfallen.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3, 5.1, 5.3, 5.5, 6; `docs/rebuild/research/01-matbiz-generation-2.md`,
  Abschnitte 2, 6 und 8.
- Was K-05, K-08, K-10, K-12, K-15 und K-16 auf `next` hinterlassen haben (Manifest, Nummerndienst, Wertelisten und eigene Felder,
  Listen, `IFiles` mit `Purpose`, Client-API); Paket V-03 (Satzklassen, `TaxMath`, `PriceMode`).
- Branch `gen2`, Modul `src/Modules/MatBiz.Modules.Products/`:
  - `Data/ProductsDbContext.cs`: `Product`, `ProductPrice`, `ProductCategory`, `ProductImage` (Felder und Genauigkeiten).
  - `Services/ProductService.cs` (874 Zeilen): Prüfungen ab Zeile 160, `Margin`, `Gross`, Kategorien (Name je Ebene eindeutig, nie
    unter sich selbst), Klasse `Gtin` (Zeile 818), CSV mit entschärften Formeln.
  - `Services/Pricing.cs`: `PricingService.Resolve` (der niedrigste passende Preis), Prüfungen der Staffel.
  - `Services/Variants.cs` (`VariantService`), `Services/Images.cs` (`Sniff`, Reihenfolge, Hauptbild; `ProductText`: sichere
    Formatierung der Langbeschreibung), `ProductsModule.cs` (Rechte, Werteliste `products.unit` mit ihren Werten).
  - Nicht übernehmen: `Condition`, `ConditionNote`, `SerialNumber`, `IsUnique`, `MarginScheme` (E-01); `CompareAtPrice`, `Handle`,
    `SeoTitle`, `SeoDescription` (E-03); `Services/Relations.cs`, `Services/Attachments.cs` (siehe „Nicht im Umfang").
- Tests: `tests/MatBiz.Tests/Platform/ProductRulesTests.cs`, `tests/MatBiz.Tests/Integration/ProductsTests.cs`,
  `ProductVariantsTests.cs`, `ProductDetailsTests.cs`, `ProductPageTests.cs`, `PriceTiersTests.cs`.
- Mockup `docs/rebuild/mockups/png/04-beleg.png`: Artikelnummern `A-00142` (Ware) und `L-00004` (Leistung), Einheiten Stk, Rolle, Std.

## Umfang

**Sitzung 1: Regeln, Modul, Stammdaten.**

1. Reine Regeln in `src/MatBiz.Domain/Items/` mit Tests in `tests/MatBiz.Domain.Tests/Items/`: `Gtin.IsValid` (übernommen),
   `PriceRules.Resolve(basePrice, tiers, quantity, priceGroup, day)` (übernommen: Staffel erreicht, Gruppe passt oder keine genannt,
   Tag im Zeitraum; davon der niedrigste Preis, sonst der Grundpreis), `ItemMath.Margin(salesNet, purchase)` (Prozent vom
   Verkaufspreis, eine Nachkommastelle, `null` ohne Preis) und `ItemMath.Convert(price, from, to, percent)` zwischen netto und brutto
   über `TaxMath` aus V-03.
2. Projekt `src/Modules/MatBiz.Items` mit `Models/`, `Data/` (internal: `ItemsDbContext`, Schema `items`), `Business/` und
   `ItemsModule : IBizModule`: Id `items`, Tier `Core`, Bereich „Ware", keine `Requires`, `Uses = [contacts]` (Preisgruppen).
3. `ItemService` nach `ProductService`: anlegen, ändern (`revision`), löschen (Soft-Delete; ein Hauptartikel mit Varianten wird nicht
   gelöscht). Prüfungen wie in Generation 2 mit Textschlüsseln. Statt `VatRate` trägt der Artikel die Satzklasse `RateClass` aus dem
   Steuerprofil (Vorgabe aus der Einstellung). `PriceMode` sagt, ob `SalesPrice` netto oder brutto gemeint ist. Bei `Service` fallen
   `Gtin`, Gewicht und Maße weg, und `TracksStock` ist immer falsch.
4. Nummern beim Anlegen aus zwei Nummernkreisen: `items.goods` (Vorgabe `A-{NNNNN}`) und `items.service` (Vorgabe `L-{NNNNN}`);
   eine von Hand gesetzte Nummer muss je Firma eindeutig sein.
5. Kategorien (`CategoryService`): Baum über `ParentId`, Name je Ebene eindeutig; Löschen einer Kategorie behält die Artikel.
6. Preise (`ItemPriceService`): Staffel ab Menge, Preisgruppe (Wert der Werteliste `contacts.group`; ist `contacts` aus, gibt es keine
   Gruppenpreise), Zeitraum. Der Einkaufspreis und die Marge sind nur mit `items.purchasePrices` sichtbar: Seiten, API und Export.
7. `IItemReader` in `src/MatBiz.Contracts/Items/` (unten) mit Umsetzung `Business/ItemReader.cs`; die leere Umsetzung `NullItemReader`
   liegt im Kern (prüfen: Weg aus K-05 für Lese-Verträge). Ereignisse, Wertelisten, eigene Felder (`items.item`) im Manifest.

**Sitzung 2: Bilder, Varianten, API, Suche.**

8. Bilder (`ItemImageService`): Die Datei geht über `IFiles.SaveAsync` mit `Purpose = "image"` (K-15); erlaubt sind PNG, JPEG, WebP
   und GIF bis 5 MB, höchstens 20 je Artikel. Die Reihenfolge folgt der Liste, das erste Bild ist das Hauptbild.
9. Varianten (`VariantService`, übernommen): Der Hauptartikel nennt Merkmale mit Werten (höchstens 20 Werte je Merkmal); „Varianten
   erzeugen" legt je Kombination einen eigenen Artikel mit `ParentId`, eigener Nummer und dem Namen „Hauptartikel – Wert / Wert" an
   und ergänzt später nur neue Kombinationen. Eine Variante hat keine Varianten.
10. API vollständig (unten) in `src/MatBiz.Web/Api/items/ItemsApi.cs`, Vertragstest aktualisiert. Suche über Nummer, Name, GTIN,
    Herstellernummer; `IRecordLinks` für `items.item`.

**Sitzung 3: Seiten.**

11. Seiten in `src/MatBiz.Web/Areas/items/Pages`: Liste mit Toolbar, Filter (Art, Status, Kategorie, Stichwort) und gespeicherten
    Ansichten; eigene Seite je Artikel mit Reitern „Übersicht", „Preise", „Bilder", „Varianten" und den Reitern anderer Module
    (`IRecordTabs`: Lager, Einkauf, Gebrauchtware); Formular als eigene Seite; Kategorien als Liste und Formular. Die Langbeschreibung
    wird mit `ProductText` (übernommen nach `Business/ItemText.cs`) sicher formatiert. Menü: „Artikel". Prüfung bei 390 px.
12. Demodaten „Klangwerk" ergänzen (prüfen: Seeder aus F-06): die Artikel des Mockups (`A-00142` Deckenlautsprecher DL-6 89,00;
    `A-00063` Streaming-Verstärker SV-100 649,00; `A-00214` Lautsprecherkabel 68,00 je Rolle; `A-00118` Aktiv-Subwoofer SW-10 420,00;
    `A-00045` Plattenspieler PS-300 1248,00; `L-00004` Montage und Einmessung vor Ort 85,00 je Std), Kategorien, ein Artikel mit
    Varianten, einer mit Staffel und Händlerpreis.

### Daten

Schema `items`, Entitäten `internal`, Spalten aus ARCHITECTURE 5.1; Preise `numeric(18,4)`, Mengen `numeric(14,3)`.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `Item` | `Number`, `Kind` (Goods, Service), `Status` (Active, Inactive, Discontinued), `Name`, `ShortDescription`, `Description`, `CategoryId`, `Unit`, `SalesPrice`, `PriceMode`, `PurchasePrice`, `RateClass`, `TracksStock`, `Gtin`, `WeightKg`, `LengthCm`, `WidthCm`, `HeightCm`, `PackagingUnit`, `Manufacturer`, `ManufacturerNumber`, `CustomsTariff`, `CountryOfOrigin`, `Tags` (text[]), `Remarks`, `ParentId`, `VariantOptions` (jsonb), `VariantValues` (jsonb), `CustomValues` (jsonb) | `Number` eindeutig je Firma; Preise nie negativ; `Unit` aus der Werteliste |
| `ItemPrice` | `ItemId`, `MinQuantity`, `Price`, `PriceGroup`, `ValidFrom`, `ValidTo` | Menge größer 0, Ende nicht vor Beginn; `Price` im `PriceMode` des Artikels |
| `ItemCategory` | `Name`, `ParentId`, `SortOrder` | Name je Ebene eindeutig; nie unter sich selbst |
| `ItemImage` | `ItemId`, `FileId` (uuid der Datei aus K-15), `AltText`, `SortOrder`, `IsMain` | genau ein Hauptbild, sobald es Bilder gibt |

### Dienste (Business)

- `ItemService`: `ListAsync(ItemQuery)`, `GetAsync(appId)`, `CreateAsync(ItemInput)`, `UpdateAsync(appId, ItemInput, revision)`,
  `DeleteAsync(appId, revision)`, `PeekNumberAsync(kind)`.
- `CategoryService`: `TreeAsync()`, `SaveAsync(CategoryInput, revision?)`, `DeleteAsync(appId)`.
- `ItemPriceService`: `ListAsync(itemAppId)`, `AddAsync(itemAppId, ItemPriceInput)`, `RemoveAsync(priceAppId)`.
- `ItemImageService`: `ListAsync(itemAppId)`, `AddAsync(itemAppId, FileUpload, altText)`, `ReorderAsync(itemAppId, order)`, `RemoveAsync(imageAppId)`.
- `VariantService`: `SetOptionsAsync(itemAppId, VariantOptionsInput)`, `GenerateAsync(itemAppId)`, `ListAsync(itemAppId)`.
- `IItemReader` (`MatBiz.Contracts/Items`): `bool Available`; `FindAsync(appId)` und `FindManyAsync(appIds)` → `ItemRef` (`AppId`,
  `Number`, `Name`, `Kind`, `Status`, `Unit`, `RateClass`, `TracksStock`, `Gtin`, `Category`, `MainImageFileId`, `PurchasePrice` nur
  mit dem Recht); `SearchAsync(text, max, kind = null)` (nur `Active`; Nummer und GTIN genau, Name als Teilwort);
  `LineAsync(ItemLineRequest(ItemAppId, Quantity, PriceGroup, Day, PriceMode))` → `ItemLine` (`Number`, `Name`, `Description` aus dem
  Kurztext, `Unit`, `UnitPrice` im verlangten Preismodus, `RateClass`, `TracksStock`, `FromTier`); `ImagesAsync(appId)`;
  `VariantsAsync(appId)`.
- DTOs in `MatBiz.Contracts/Items`: `ItemDto`, `ItemListItem`, `ItemInput`, `ItemQuery`, `CategoryDto`, `CategoryInput`, `ItemPriceDto`,
  `ItemPriceInput`, `ItemImageDto`, `VariantOption`, `VariantOptionsInput`, `ItemEvent` (`AppId`, `Number`, `Kind`, `Name`, `Status`,
  `Unit`, `RateClass`, `TracksStock`, `ParentAppId`).

### Schnittstellen

| | |
|---|---|
| Seiten | `/items`, `/items/Details`, `/items/Edit`, `/items/Price`, `/items/Categories`, `/items/Categories/Edit` |
| API | unter `/api/apps/v1/items`: `GET` (`q`, `kind`, `status`, `category`, `page`), `POST`, `GET/PUT/DELETE {appId}`, `GET/POST {appId}/prices`, `DELETE {appId}/prices/{priceId}`, `GET/POST {appId}/images`, `PUT {appId}/images/order`, `DELETE {appId}/images/{imageId}`, `GET {appId}/variants`, `PUT {appId}/variant-options`, `POST {appId}/variants`, `GET/POST categories`, `PUT/DELETE categories/{appId}`, `GET {appId}/line?quantity=&priceGroup=&day=&priceMode=` |
| Rechte | `items.read`, `items.write`, `items.delete`, `items.export`, `items.purchasePrices` |
| Ereignisse | veröffentlicht `items.item.created`, `items.item.updated` (auch bei Preisänderung), `items.item.deleted` |
| Einstellungen | `items.defaultRateClass` (`standard`), `items.priceMode` (`Net`), `items.usePurchasePrices` (an); Nummernkreise `items.goods`, `items.service` |
| Wertelisten | `items.unit`: Stück, Stunde, Tag, kg, m, m², Liter, Paket (Werte aus `ProductsModule.cs`), dazu Rolle und Pauschale |
| Erweiterungspunkte | `IItemReader`; Suche; `IRecordLinks`; nimmt `IRecordTabs` und `IRecordActions` anderer Module auf |

## Nicht im Umfang

- Zustand, Einzelstück, Seriennummer, Differenzbesteuerung: E-01. Serien und Chargen: E-02. Streichpreis, Handle und SEO-Felder für
  Shops: E-03. Kundenpreislisten als eigene Objekte: E-15.
- Bestand, Lagerorte, Meldebestand: W-01 (Reiter „Lager" am Artikel). Konditionen der Lieferanten: W-03.
- Artikelauswahl und Preisfindung in der Belegposition: V-05 ruft `IItemReader.LineAsync`. Stücklisten: E-08.
- Zubehör, Alternativen und Ersatzteile (`ProductRelation`): P-05. CSV-Import und -Export (`Services/Transfer.cs`, nach K-21): P-04.
  Dateien am Artikel: Reiter aus K-15, hier nur `IAttachmentAccess` anmelden.
- Verkleinerte Vorschaubilder: P-05; bis dahin zeigen die Seiten das Bild mit festen Maßen in CSS.
- Artikel im Desktop-Client: D-05.

## Fertig, wenn

- [x] `tests/MatBiz.Domain.Tests/Items`: `Gtin_checks_length_and_check_digit` (übernommen, mit seinen Zeilen); `Margin_and_gross_price`
      (10,00 und 6,00 → 40,0 %; 10,00 netto zu 19 % → 11,90 brutto; ohne Verkaufspreis `null`);
      `The_lowest_fitting_price_wins` (Grundpreis 15,00; ab 10 Stück 13,00; Gruppe `haendler` 12,00; abgelaufene Staffel 5,00 →
      1 Stück 15,00; 10 Stück 13,00; Händler 1 und 50 Stück 12,00).
- [x] Aus `ProductsTests` übernommen: `Items_are_numbered_per_company_and_invisible_to_another`, `Wrong_input_is_refused_with_the_field_names`,
      `The_purchase_price_needs_its_own_right`, `Categories_filter_the_list_and_deleting_one_keeps_the_items`,
      `Gtin_and_weight_are_dropped_for_services`.
- [x] `Goods_and_services_have_their_own_number_ranges` (`A-…` und `L-…`); `A_service_never_tracks_stock`.
- [x] Aus `ProductVariantsTests` übernommen: `Variants_are_items_of_their_own` (sechs Kombinationen, ein weiterer Wert ergänzt zwei,
      eine Variante hat keine Varianten, der Hauptartikel bleibt), ohne den Teil zu Relationen.
- [x] Aus `ProductPageTests` und `ProductDetailsTests`: `Pictures_follow_the_order_of_the_list_and_the_first_is_the_main_one`,
      `The_description_is_formatted_and_safe`; ein Bild über 5 MB oder eine HTML-Datei wird abgelehnt.
- [x] `ItemReaderTests`: `LineAsync` liefert für Menge, Gruppe und Tag den passenden Preis und rechnet einen Nettopreis für einen
      Bruttobeleg um (100,00 zu 19 % → 119,00); `PurchasePrice` fehlt ohne das Recht; ist das Modul aus, ist `Available` falsch.
- [x] API-Tests: `409` bei alter `revision`, `403` ohne Recht, `404` `module_off`, `GET changes` nennt den Artikel; Vertragstest
      aktualisiert.
- [x] Ende zu Ende (Playwright, prüfen: Rahmen aus F-06): Artikel anlegen, Staffelpreis und Bild ergänzen, Varianten erzeugen,
      Kategorie filtern; alle Seiten sind bei 390 px bedienbar.
- [x] Texte in `items.de.json` und `items.en.json` vollständig, Architekturtests grün, Build ohne Warnung.

## Hinweise

- K-08 (Nummern, mit M1 fertig) und V-03 (Satzklassen, `TaxMath`, in `depends`) werden gebraucht. Eine eigene Liste von Sätzen oder
  ein eigener Zähler im Modul ist nicht gewollt.
- Der Satz selbst steht nie am Artikel, nur die Klasse. Den Satz bestimmt die Steuer-Engine zum Leistungsdatum des Belegs; so
  überstehen Artikel eine Satzänderung ohne Pflege. Für die Umrechnung in `LineAsync` gilt der Satz der Klasse am verlangten Tag im
  Profil des Landes der Firma (über `TaxProfiles.Find` aus V-03; V-04 steht nicht in `depends`).
- `IItemReader` ist der Vertrag für V-05, V-06, W-01, W-03, E-01 bis E-03; dieses Paket legt ihn an und liefert die Umsetzung
  (V-05 hängt an V-02).
- Eine Preisänderung ist eine Änderung des Artikels (`items.item.updated`); niemand hält Preise als Kopie, gefragt wird über `LineAsync`.
- Der Einkaufspreis ist geschützt wie in Generation 2: Ohne `items.purchasePrices` erscheint er weder in Seiten noch in der API, im
  Export oder in Ereignissen. `ItemEvent` enthält deshalb keine Preise.
- Schichten: `ItemsDbContext` ist `internal`; Dienste liefern DTOs, Listen kommen als Seite aus dem Dienst (K-12), Bilder als Bytes
  über `IFiles`; Dateiname und Kopfzeilen setzt die API.

## Umsetzung (22.12.2026)

- **Domain** (`MatBiz.Domain` 0.8.0): `Items/Gtin.cs`, `Items/PriceRules.cs` (`PriceTier`, `Resolve`, dazu `Choose` mit der Staffel, die den
  Preis gab, und `Problem` für die Regeln einer Staffel), `Items/ItemMath.cs` (`Margin`, `Convert` über `TaxMath`, auf den Cent).
- **Contracts** (0.28.0): `Items/ItemDtos.cs` (DTOs, `ItemKind`, `ItemStatus`, `ItemEvent`, dazu `ItemRevisionInput` für `DELETE` und
  `ItemImageOrderInput`), `Items/IItemReader.cs` (`ItemRef`, `ItemLineRequest`, `ItemLine`; `ItemRef` und `ItemLine` tragen zusätzlich
  `UnitLabel`, `ItemRef` `ParentAppId`). `ItemInput` und `CategoryInput` tragen `Revision` für `PUT`.
- **Abweichung Recht:** `items.purchase_prices` statt `items.purchasePrices`, weil K-05 Rechte nur klein schreibt (`RightPattern`).
- **Einheit:** gespeichert wird der Schlüssel der Werteliste `items.unit` (`stueck`, `stunde`, `rolle` …); DTOs nennen dazu `UnitLabel`.
  Die API nimmt Schlüssel oder Bezeichnung. Leistung ohne Angabe: `stunde`, Ware: `stueck`.
- **Nummern:** Nummernkreise `items.goods`/`items.service` mit `INumbers.NextAsync` in der Transaktion des Anlegens; eine von Hand
  gesetzte Nummer ist je Firma eindeutig, gelöschte Artikel eingeschlossen (eindeutiger Index ohne Filter); `INumberUsage` für beide
  Kreise, so überspringt der Kreis vergebene Nummern.
- **Leere Umsetzung:** `NullItemReader` in `src/MatBiz.Kernel/Modules/`, angemeldet mit einer Zeile in `KernelServices.cs`
  (`AddContractFallback`); V-01 macht dasselbe für `IContactReader`: beim Zusammenführen beide Zeilen behalten.
- **Gruppenpreise:** nur solange `contacts` an ist (`IModules.IsOn`); ist es aus, verwirft `LineAsync` Gruppenpreise und `AddAsync`
  lehnt eine Gruppe ab (`unknown_price_group`). Die Tests nutzen bis V-01 einen Platzhalter `PriceGroupsModule` (Id `contacts`, nur die
  Werteliste `contacts.group` mit `haendler`) in `tests/MatBiz.Tests/Items/ItemsFactory.cs`: **Sobald V-01 auf `next` ist, den Platzhalter
  dort entfernen** (sonst gibt es die Id zweimal).
- **Marge** bei Bruttopreisen: der Verkaufspreis wird zum Satz der Klasse von heute netto gerechnet.
- **Bilder:** Prüfung der Bytes (`ItemImageService.Sniff`), 5 MB, 20 je Artikel; die Datei geht mit `Purpose = "image"` über `IFiles` und
  bekommt die Endung ihres Typs. Seiten zeigen sie über `/items/Image?id=`, die API über `GET items/{id}/images/{imageId}/content`
  (zusätzlich zur Tabelle der Schnittstellen).
- **Seiten:** `/items`, `/items/Details` mit `?tab=overview|prices|images|variants` (Reiter `items.*`, danach die anderer Module),
  `/items/Edit`, `/items/Price`, `/items/Image`, `/items/Categories`, `/items/Categories/Edit`. Hochladen, Reihenfolge („Nach vorn“,
  „Zum Hauptbild machen“), Entfernen, Merkmale und „Varianten erzeugen“ sind Handler der Seite `Details`.
- **Demo:** `ItemsDemo` (Order 40): die sechs Artikel des Mockups mit festen Nummern, fünf Kategorien, `A-00214` mit Staffel ab 5 Rollen
  (62,00) und Händlerpreis 55,00 (nur mit `contacts`), `A-00300` Wandhalter mit zwei Varianten.
- Ereignisse: `items.item.updated` auch nach Änderungen an Preisen, Bildern, Merkmalen und beim Löschen einer Kategorie.
- **Steuerprofil:** Umrechnung (`LineAsync`), Marge bei Bruttopreisen und die erlaubten Satzklassen kommen aus `ITaxProfiles.ForCompanyAsync`
  (V-04), also mit den Daten der Module über dem Profil; gezählt werden nur die Sätze des Landes des Profils.
- **Für V-05:** `ItemLine` passt auf `DocumentLineInput`: `Number` → `ItemNumber`, `Name`, `Description`, `UnitPrice` (im verlangten
  `PriceMode` des Belegs), `RateClass`; für `Unit` ist `UnitLabel` der Text, den der Beleg druckt (`Unit` ist der Schlüssel der Werteliste).
- **Tests:** Die Kerntests lassen die Module des Produkts über `ProductModules` (V-13) aus; `items` wird dort von selbst gefunden.
  `NumberTests` zählt die Nummernkreise jetzt ohne die des Produkts, `NotificationKit.DispatchAsync` stellt zu, bis nichts mehr fällig
  ist (mit mehr Kernmodulen lagen mehr als zwei Durchgänge à 50 Ereignisse in der gemeinsamen Datenbank).
- **Nachbesserung (R-03):** Der Einkaufspreis steht im Verlauf nur mit `items.purchase_prices`. Ein umbenanntes Merkmal nimmt seine Werte in den
  vorhandenen Varianten mit (selbe Stelle, gemeinsame Werte), statt sie ein zweites Mal zu erzeugen; Varianten erben die eigenen Felder ihres
  Hauptartikels. Eine Kategorie lässt sich nicht löschen, solange ihre Unterkategorie eine Ebene höher denselben Namen träfe (`409 name_taken`):
  umbenennen soll der Mensch, nicht das Programm. Umgerechnet wird einmal gerundet.
