---
id: E-03
title: Vertriebskanäle
phase: E
lane: server
repo: MatBiz
size: L
depends: [W-01, V-06]
status: offen
---

# E-03 · Vertriebskanäle

## Ziel

Ein Artikel wird einmal in MatBiz gepflegt und auf Shopify, eBay und auf Portalen ohne API angeboten. Shopify und eBay gleicht MatBiz
selbst ab; für die Portale füllt die Browser-Erweiterung das Formular, und ein Mensch schickt ab. Jede Bestellung wird ein bestätigter
Auftrag, und was verkauft ist, verschwindet von den anderen Kanälen. Der Code kommt aus Generation 2; neu sind die Schichten und der
Nachweis gegen echte Systeme, der dort nie erbracht wurde.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.3, 5.4, 5.5, 10; `docs/rebuild/research/02-matbiz-generation-1-und-lehren.md`
  („Lessons from two attempts"). Pakete V-02 (`IItemReader`; Streichpreis, Handle und SEO-Felder gehören hierher), V-04 (`IDocuments`),
  V-06 (Belegart des Auftrags), W-01 (`IStockReader`), K-09 (Geheimnisse), K-13, K-16 (Geräte-Anmeldung), E-01 (`IUsedItemReader`).
- Branch `gen2`, Modul `src/Modules/MatBiz.Modules.Channels/`:
  - `Data/ChannelsDbContext.cs`: `Listing`, `ChannelOrder`, `ChannelSync`, `ChannelCredential`, `ChannelKind`, `ListingStatus`.
    Nicht übernehmen: `ProductRef` (ersetzt durch `IItemReader`).
  - `Services/ChannelService.cs`: Übergänge (`OfferAsync`, `EditAsync`, `MarkPublishedAsync`, `MarkUpdatedAsync`, `MarkFailedAsync`,
    `EndAsync`, `MarkEndedAsync`, `MarkSoldAsync`), Anzeigentext (`ComposeAsync`, `AdText`, `DefaultTitle`, `TitleLength`, `Plain`,
    `Html`), Preis mit Aufschlag je Kanal (`PriceOn`), Varianten (`VariantProblemAsync`, `TakesVariants`), `IsAutomated`.
  - `Services/ChannelOrders.cs` (`ExternalOrder`; jede Bestellung einmal je Kanal und externer Id), `Services/ChannelWorker.cs`
    (`IChannelAdapter`, `PublishResult`, Takt 2 Minuten, Bestellungen alle 10), `Services/ChannelCatalog.cs` (Reaktionen auf Artikel,
    Auftrag, Lagerbewegung), `Services/ShopifyAdapter.cs` (Admin GraphQL, `productSet`, `ApiVersion = "2026-07"`),
    `Services/EbayAdapter.cs` (Sell APIs), `Services/EbayConnect.cs` (OAuth mit RuName), `Api/ChannelsApi.cs`, `ChannelsModule.cs`.
- Branch `gen2`: `src/Modules/MatBiz.Modules.Sales/Services/SalesChannelOrders.cs` (Bestellung wird bestätigter Auftrag: Sammelkunde,
  Käufer als Lieferanschrift, Bezug „eBay 12-34567-89012", einmal je Bezug), `src/Modules/MatBiz.Modules.Products/Services/ProductService.cs`
  (`Slug`, `HandlePattern`, Prüfung des Streichpreises), `browser-extension/` (ganz; `background.js` ist der einzige Ort mit
  API-Aufrufen, `tools/check.js`), `tests/MatBiz.Tests/Platform/ChannelAdapterTests.cs`, `tests/MatBiz.Tests/Integration/ChannelsTests.cs`,
  `…/Integration/EbayConnectTests.cs`, `docs/EINRICHTUNG-HANDEL.md`, `docs/ROADMAP.md` (Phase 4c, „Vor dem Echtbetrieb").

## Umfang

Projekt `src/Modules/MatBiz.Channels` (`Models/`, `Data/` internal mit Schema `channels`, `Business/`) und `ChannelsModule :
IBizModule`: Id `channels`, `Tier = Extension`, Bereich „Verkauf", `Requires = [items, sales, stock]`, `Uses = [used, contacts]`.

**Sitzung 1: Angebote ohne Außenwelt.**

1. Daten und `ListingService` mit den Übergängen aus `ChannelService`; Artikel kommen über `IItemReader`, der verfügbare Bestand über
   `IStockReader`. Ein Kanal ist je Firma an oder aus (Einstellung); ausgeschaltete Kanäle erscheinen nirgends.
2. Shop-Angaben je Artikel (`ShopData`): Handle (aus dem Namen über `Slug`, eindeutig je Firma mit Zähler `-2`), Streichpreis (höher
   als der Verkaufspreis), SEO-Titel und -Beschreibung. Reiter „Kanäle" am Artikel (`IRecordTabs` für `items.item`, Seite
   `/channels/Item`): Shop-Angaben, Kanäle wählen, veröffentlichen.
3. `AdComposer` in `src/MatBiz.Domain/Channels/` (Titel, Text, Preis, Varianten, `Plain`, `Html`) als reine Regel. Zustand,
   Seriennummer und der Hinweis auf § 25a kommen über `IUsedItemReader`, wenn `used` an ist; sonst entfällt der Absatz.
4. Seiten „Artikel im Vertrieb", Angebot (eigene Seite), „Bestellungen"; Kachel (`ITile`); API vollständig, auch `GET tasks` (was auf
   Kanälen ohne API zu tun ist). Die Tests der Übergänge sind grün.

**Sitzung 2: Shopify, eBay, Bestellungen.**

5. `IChannelAdapter`, `ShopifyAdapter`, `EbayAdapter`, `EbayConnect` übernehmen; Zugangsdaten als verschlüsselte Einstellungen je
   Firma (K-09). `ShopifyAdapter.ApiVersion` vor dem ersten Lauf gegen die Dokumentation von Shopify prüfen und anheben.
6. `ChannelWorker` als `BackgroundService`: je Firma, in der das Modul an ist, mit einem System-Handelnden über `IBizHost.RunAs`
   (prüfen: Liste dieser Firmen im Modulregister aus K-05); Fehler stehen am Angebot (`LastError`) und in `ChannelSync`.
7. Bestellungen: `OrderIntake.ImportAsync` legt `ChannelOrder` an, meldet die Angebote als verkauft und erzeugt den Auftrag über
   `IDocuments.CreateAsync` und `TransitionAsync` (Belegart `sales.order`, Aktion `confirm`, beide aus V-06; Konstanten in
   `MatBiz.Contracts/Sales/SalesDocuments.cs`). Kunde ist der Sammelkontakt aus `orderContact`, der Käufer die Lieferanschrift, der Bezug „eBay 12-34567-89012";
   Preise der Kanäle sind Endpreise (`PriceMode.Gross`). Vor dem Anlegen sucht der Dienst einen Auftrag mit diesem Bezug
   (`IDocuments.ListAsync`), damit eine Wiederholung keinen zweiten erzeugt. Ohne Sammelkontakt bleibt die Bestellung `New`.
8. Reaktionen (`IEventHandler`, idempotent): `items.item.updated` → Angebot braucht ein Update; Artikel nicht mehr `Active` →
   Angebote enden; verfügbarer Bestand 0 nach `sales.order.confirmed` oder `stock.movement.booked` → Angebote auf den anderen Kanälen
   enden mit Grund.

**Sitzung 3: Erweiterung und echte Systeme.**

9. `browser-extension/` auf die neue API umstellen: Basis `/api/apps/v1/channels`, Anmeldung als Gerät (`device/start`,
   `device/poll`, Schlüssel `mbz_…`) statt des Schlüssels `mbk_…`, Ids als `AppId`. Die Erweiterung schickt weiterhin nie selbst ab;
   `node browser-extension/tools/check.js` bleibt grün.
10. Prüfung gegen echte Systeme mit Protokoll in `docs/channels-pruefung.md` (siehe „Fertig, wenn"); `docs/EINRICHTUNG-HANDEL.md`
    wird für den Neubau neu geschrieben.

### Daten

Schema `channels`, Pflichtspalten aus ARCHITECTURE 5.1; Artikel, Kontakt und Auftrag nur als `AppId` ohne Fremdschlüssel.

- `Listing`: `ItemAppId`, `Channel`, `Status` (`Draft`, `Queued`, `Active`, `Ending`, `Ended`, `Sold`, `Failed`), `Title`, `Price`,
  `ExternalId`, `ExternalUrl`, `ChannelCategory`, `SyncedImages`, `NeedsUpdate`, `LastError`, `EndReason`, `PublishedDate`,
  `EndedDate`, `SyncDate`; eindeutig (`CompanyId`, `ItemAppId`, `Channel`).
- `ShopData`: `ItemAppId` (eindeutig je Firma), `Handle` (120, eindeutig je Firma), `CompareAtPrice`, `SeoTitle` (120), `SeoDescription`.
- `ChannelOrder`: `Channel`, `ExternalId`, `OrderDate`, `Status` (`New`, `Transferred`, `Failed`), Käufer und Anschrift, `Total`,
  `Shipping`, `Currency`, `Items` (jsonb), `SalesOrderAppId`, `LastError`; eindeutig (`CompanyId`, `Channel`, `ExternalId`).
- `ChannelSync` (je Kanal: `OrdersFetchedDate`, `LastError`), `ChannelCredential` (`Channel`, `Protected`, `ExpiresDate`, `Sandbox`).

### Dienste (Business)

- `ListingService`: `ListAsync`, `GetAsync`, `OfferAsync`, `EditAsync`, `EndAsync`, `MarkPublishedAsync`, `MarkUpdatedAsync`,
  `MarkEndedAsync`, `MarkSoldAsync`, `MarkFailedAsync`, `TasksAsync(channel)`, `AdAsync(id)`.
- `ShopDataService`: `GetAsync(itemAppId)`, `SaveAsync(itemAppId, ShopDataInput, revision)`. `OrderIntake`: `ImportAsync(channel,
  ExternalOrder)`, `ListAsync`, `GetAsync`, `RetryAsync(id)`. `ChannelSetupService`: `ChannelsAsync()`, `EbayConnectUrlAsync()`,
  `EbayCompleteAsync(code, state)`, `TestAsync(channel)`.
- DTOs in `MatBiz.Contracts/Channels`: `ListingDto`, `AdDto`, `ChannelTaskDto`, `ChannelOrderDto`, `ChannelDto`, `ShopDataDto`,
  Eingaben `OfferInput`, `ListingEditInput`, `PublishedInput`, `SoldInput`, `EndInput`, `ShopDataInput`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/channels`, `/channels/Listing`, `/channels/Item` (Reiter am Artikel), `/channels/Orders`, `/channels/Order`, `/channels/Shopify`, `/channels/Ebay` |
| API | unter `/api/apps/v1/channels`: `GET channels`, `GET/POST listings`, `GET/PUT listings/{id}`, `GET listings/{id}/ad`, `POST listings/{id}/published`, `…/updated`, `…/end`, `…/ended`, `…/sold`, `GET tasks`, `GET/PUT items/{itemId}/shop`, `GET orders`, `GET orders/{id}`, `POST orders/{id}/retry` |
| Rechte | `channels.read`, `channels.write` (anbieten, beenden, verkauft melden; die Erweiterung braucht es), `channels.setup` (Zugänge) |
| Ereignisse | veröffentlicht `channels.listing.published`, `channels.listing.ended`, `channels.listing.sold`, `channels.order.received`; behandelt `items.item.updated`, `sales.order.confirmed` (V-06), `stock.movement.booked` |
| Einstellungen | je Kanal `<kanal>.enabled`, `<kanal>.markup`; `adFooter`; `orderContact`; Shopify `domain`, `token`, `location`; eBay `clientId`, `clientSecret`, `ruName`, `refreshToken`, `sandbox`, `marketplace`, `category`, `location`, drei Richtlinien-Ids |
| Erweiterungspunkte | `IRecordTabs` am Artikel, `ITile`, Verweis vom Auftrag auf die Bestellung (`IRecordActions`) |

## Nicht im Umfang

- Angaben zu Zustand, Einzelstück und § 25a: E-01. Seriennummern mit Bestand: E-02. Reservierung und Bestand selbst: W-01.
  Lieferschein zur Bestellung: W-02. Rechnung und Zahlung: V-09, V-10. Branche Handel: B-01.
- Vorhandene Produkte aus Shopify übernehmen (`ShopifyImport.cs`; es gibt keinen Schreib-Vertrag für Artikel), der CSV-Export für
  den Shop in MatCMS (`MatCmsExport.cs`), weitere Marktplätze, Versandetiketten, Webhooks von Shopify statt Abruf, Seiten im
  Desktop-Client: je eine Datei mit `status: vorschlag`.
- Veröffentlichung der Erweiterung im Chrome Web Store: braucht ein Ja des Inhabers, nicht Teil des Pakets.

## Fertig, wenn

- [ ] Übernommen und grün: die sechs Tests aus `ChannelAdapterTests` (unter anderem
      `Shopify_creates_a_product_with_productSet_and_reads_its_id`, `Ebay_puts_the_item_creates_and_publishes_the_offer`) mit `FakeHttp`.
- [ ] Übernommen und grün aus `ChannelsTests`: `A_sale_on_one_channel_ends_the_single_piece_elsewhere_and_becomes_an_order`,
      `An_article_that_is_no_longer_for_sale_ends_its_offers`, `The_page_of_an_article_chooses_its_channels_and_publishes_them`,
      `Articles_get_a_unique_shop_address_and_a_struck_through_price`, `Article_texts_become_safe_html`; aus `EbayConnectTests`
      `The_answer_of_eBay_becomes_an_encrypted_access_of_this_tenant` (jetzt je Firma).
- [ ] Neu: `ChannelsTests.The_same_order_twice_makes_one_sales_order`, `An_order_without_a_collective_contact_stays_and_can_be_retried`,
      `A_channel_that_is_off_has_no_tasks_and_no_listings`; Modul aus → 404 `module_off`, Worker ruht, Daten bleiben.
- [ ] Shopify gegen einen Entwicklungs-Shop: Artikel einstellen, ändern, beenden; eine Testbestellung wird ein Auftrag; Bestand 0
      beendet das Angebot; mit Datum und Ergebnis in `docs/channels-pruefung.md`.
- [ ] eBay in der Sandbox: „Mit eBay verbinden", Angebot einstellen und beenden, Bestellung abholen; im selben Protokoll.
- [ ] Erweiterung, von Hand geladen: Kleinanzeigen ausfüllen (ohne abzuschicken), „Online melden", „Verkauft melden"; Audio-Markt und
      HiFi-Forum mindestens „Text kopieren"; im selben Protokoll, mit den Feldern, die nicht gefunden wurden.
- [ ] Ende zu Ende im Rahmen aus F-06 mit einem Attrappen-Adapter: anbieten, Bestellung, Auftrag, Angebot beendet; bei 390 px.
- [ ] Texte deutsch und englisch (`Resources/Texts/channels.de.json`, `channels.en.json`), Vertragstest und Ereigniskatalog
      aktualisiert, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Lehre aus zwei Anläufen: „gebaut, nicht geprüft" zählt nicht. Die drei Prüfungen gegen echte Systeme sind Teil von „fertig". Für
  sie braucht der Agent Zugänge, die nur der Inhaber hat (Entwicklungs-Shop, eBay-Entwicklerkonto, Konten der Portale). Fehlen sie,
  wird das Paket nach Sitzung 2 `blockiert` und nennt, was fehlt; die Zugänge stehen nie im Repo.
- Entscheidung des Inhabers: Der Plan nimmt an, dass alle fünf Kanäle aus Generation 2 mitkommen (Shopify, eBay, Kleinanzeigen,
  Audio-Markt, HiFi-Forum) und je Firma einzeln schaltbar sind, Vorgabe aus. Audio-Markt und HiFi-Forum sind Besonderheiten eines
  Kunden; sie dürfen den Kern und die Texte anderer Kanäle nicht prägen.
- In Generation 2 legte das Modul `sales` den Auftrag an (`SalesChannelOrders`). Im Neubau kennt ein Kernmodul keine Erweiterung:
  `channels` legt den Auftrag selbst über `IDocuments` an und referenziert `MatBiz.Sales` nicht. Nicht übernommen wird der Test
  `Another_module_creates_articles_through_the_catalog_with_the_rules_of_products` (gehört zum Import aus Shopify).
- Die Erweiterung wird nicht mit Playwright und nie mit Edge oder Chrome des Entwicklungsrechners getestet; ihr Test ist `check.js`
  plus der Handversuch in einem Browser, den der Inhaber bestimmt. Keine Portal-Passwörter in MatBiz, kein Bot (Lehre aus Generation 1).
- Zugangsdaten liegen verschlüsselt in der Datenbank (Data Protection); der Zustand des OAuth-Rundgangs nennt Firma und Zeit und wird
  geprüft. Kein `HttpContext` unterhalb der Seite „eBay verbinden": Die Seite reicht `code` und `state` an den Dienst.
