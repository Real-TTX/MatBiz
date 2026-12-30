---
id: E-15
title: Preislisten & Großhandel
phase: E
lane: server
repo: MatBiz
size: M
depends: [V-02, V-10, W-01]
status: fertig
---

# E-15 · Preislisten & Großhandel

## Ziel

Ein Großhändler vereinbart mit Kunden eigene Preise, räumt ihnen ein Kreditlimit ein und findet Ware im Lager am festen Platz. Nach
diesem Paket sind Kundenpreislisten eigene Datensätze mit Laufzeit, Import und Export; der Beleg nimmt ihren Preis von selbst. Ein
Auftrag über dem Kreditlimit fällt auf, bevor er bestätigt wird. Jeder Artikel kann je Lagerort einen Lagerplatz tragen. Das Modul
`pricelists` ist eine Erweiterung und neu; aus Generation 2 kommen nur zwei kleine Stücke.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3, 5.1, 5.2 und 5.5.
- Branch `gen2`: `src/Modules/MatBiz.Modules.Products/Services/Pricing.cs` (`PricingService.Resolve`: der niedrigste passende Preis;
  lebt im Neubau als `PriceRules.Resolve` in V-02) und `tests/MatBiz.Tests/Integration/PriceTiersTests.cs`;
  `src/Modules/MatBiz.Modules.Crm/Services/CustomerService.cs` (`CreditLimit`, `UsesCreditLimit`, `DefaultCreditLimit`: dort nur
  gespeichert und angezeigt, nie geprüft) mit den Einstellungen `useCreditLimit` und `defaultCreditLimit` in `CrmModule.cs`.
- Paket V-02: `IItemReader.LineAsync(ItemLineRequest)`, `ItemPrice`, `PriceRules`. Paket V-05: `IDocumentEditor.ResolveLineAsync`.
  Paket V-01: `IContactReader` (`PriceGroup`, Werteliste `contacts.group`). Paket V-04: `IDocuments`, `IDocumentValidator`,
  `DocumentProblemDto(Code, Field, LineAppId, Blocking)`. Paket V-10: `IReceivablesReader.OpenAsync`. Paket W-01: `Location`,
  `IStockReader`. Paket K-21: `IImportTarget`, `IExportSource`. Paket K-13: `IRecordTabs`.

## Umfang

1. Projekt `src/Modules/MatBiz.Pricelists` mit `Models/`, `Data/` (internal: `PricelistsDbContext : BizDbContext`, Schema
   `pricelists`, erste Migration), `Business/` und `PricelistsModule : IBizModule`: Id `pricelists`, `Tier = Extension`, Bereich
   „Verkauf“, `Requires = [items, contacts]`, `Uses = [sales, payments, stock]`, Symbol `tags`. Menü „Preislisten“, Rechte,
   Einstellungen, Features `pricelists`, `pricelists.creditLimit`, `pricelists.bins`.
2. Preisliste: Name, Kürzel, Währung, Preismodus (netto oder brutto), gültig von und bis, aktiv, optional ein Rabatt in Prozent auf
   den Artikelpreis für alles, was keine eigene Zeile hat. Zeilen: Artikel, ab Menge, Preis. Zuordnung an einzelne Kontakte und an
   Preisgruppen (`contacts.group`), mit Rang.
3. Reine Regel `MatBiz.Domain/Pricing/PriceListRules.cs`: `Resolve(lists, itemPrice, quantity, day)`. Es gelten nur aktive Listen im
   Zeitraum. Eine Liste des Kontakts geht vor einer Liste seiner Gruppe, bei mehreren entscheidet der Rang; in der Liste gilt die
   Zeile mit der größten erreichten Menge, sonst der Rabatt der Liste, sonst nichts. Ob der Listenpreis auch gegen einen niedrigeren
   Artikelpreis gilt, entscheidet nicht diese Regel, sondern V-05 mit `doc.priceRule` (`specific` oder `lowest`, das Verhalten von
   `PricingService.Resolve`). Umrechnung netto/brutto über `ItemMath.Convert` aus V-02.
4. Preisfindung im Beleg: `PricelistPriceSource : IPriceSource` (Naht aus V-05, `MatBiz.Contracts/Documents`:
   `ResolveAsync(PriceRequest(ContactAppId, ItemAppId, Quantity, Day, PriceMode, Currency))` → `PriceOffer?` mit Preis, Quelle, Namen
   der Liste und `Specificity`: Liste des Kontakts vor Liste der Gruppe). `IDocumentEditor.ResolveLineAsync` fragt die Quellen nach
   `IItemReader.LineAsync`; welcher Preis gewinnt, entscheidet V-05 nach `doc.priceRule` (spezifischster oder niedrigster); ein
   getippter Preis gilt weiter vor allem. Die Position merkt sich die Quelle („Preisliste Händler 2027“) als Hinweis im Editor.
5. Import und Export (K-21): `IImportTarget` `pricelists.lines` (Spalten Preisliste, Artikelnummer, ab Menge, Preis; Probelauf zeigt
   unbekannte Artikel und doppelte Zeilen) und `IExportSource` für eine Liste. Dazu „Liste kopieren“ mit Auf- oder Abschlag in Prozent.
6. Kreditlimit: je Kontakt ein Limit und eine Liefersperre mit Grund. Die Auslastung ist die Summe der offenen Posten
   (`IReceivablesReader.OpenAsync`, wenn `payments` an ist) und der bestätigten, noch nicht berechneten Aufträge (`IDocuments`).
   Ein `IDocumentValidator` für Aufträge (Belegart `sales.order` aus V-06) meldet `credit_limit_exceeded`
   oder `delivery_blocked`: nach der Einstellung `creditLimitMode` als Hinweis (`Blocking = false`) oder als Sperre. Wer das Recht
   `pricelists.overrideLimit` hat, bestätigt trotzdem; das steht im Audit.
7. Lagerplätze: je Lagerort eine Liste von Plätzen (Kürzel wie „A-03-2“, Name) und je Artikel und Lagerort höchstens ein fester
   Platz. Das ist eine Zuordnung zum Finden, kein eigener Bestand je Platz. Lagerorte kommen über `IStockReader` (prüfen: liefert
   er die Lagerorte mit `AppId`; sonst wird das Paket für diesen Schritt `blockiert`).
8. Seiten in `src/MatBiz.Web/Areas/pricelists/Pages` (Listen-Baukasten K-12): `Index`, `Details` (Reiter Zeilen, Zuordnungen),
   `Edit`, `Lines/Edit`, `Credit` (Kontakte mit Limit, Auslastung als `mat-meter`, gesperrt), `Bins`. Reiter „Preise“ und
   „Kreditlimit“ am Kontakt, „Preislisten“ und „Lagerplatz“ am Artikel (`IRecordTabs`), Kachel „Über dem Kreditlimit“ (`ITile`).
9. API in `src/MatBiz.Web/Api/pricelists`, Texte in `Resources/Texts/pricelists.de.json` und `pricelists.en.json`,
   Vertragsdateien, Demodaten (Liste „Händler“ für zwei Kontakte von „Klangwerk“).

### Daten

Schema `pricelists`, Pflichtspalten aus ARCHITECTURE 5.1; Kontakt, Artikel und Lagerort nur als `AppId` ohne Fremdschlüssel.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `PriceList` | `Code`, `Name`, `Currency`, `PriceMode`, `ValidFrom`, `ValidTo`, `IsActive`, `DiscountPercent` numeric(5,2), `Notes` | `Code` eindeutig je Firma; Ende nicht vor Beginn |
| `PriceListLine` | `PriceListId`, `ItemId`, `MinQuantity` numeric(14,3), `Price` numeric(18,4) | eindeutig (`PriceListId`, `ItemId`, `MinQuantity`); Menge größer 0, Preis nicht negativ |
| `PriceListAssignment` | `PriceListId`, `ContactId` oder `PriceGroup`, `Rank` | genau eines von beiden gesetzt; je Liste jeder Kontakt und jede Gruppe einmal |
| `CreditAccount` | `ContactId`, `CreditLimit` numeric(18,2), `IsBlocked`, `BlockReason`, `Notes` | eine Zeile je Kontakt |
| `Bin` | `LocationId`, `Code` (bis 30), `Name`, `IsActive` | `Code` eindeutig je Lagerort |
| `ItemBin` | `ItemId`, `LocationId`, `BinId` | eindeutig (`ItemId`, `LocationId`) |

### Dienste (Business)

- `PriceListService`: `ListAsync(PriceListQuery)`, `FindAsync(id)`, `SaveAsync(PriceListInput)`, `DeleteAsync(id, revision)`,
  `CopyAsync(id, CopyInput)`, `LinesAsync(id, LineQuery)`, `SaveLineAsync(id, PriceListLineInput)`, `RemoveLineAsync(id, lineId)`,
  `AssignAsync(id, AssignmentInput)`, `UnassignAsync(id, assignmentId)`, `ForContactAsync(contactId)`, `ForItemAsync(itemId)`,
  `QuoteAsync(contactId, itemId, quantity, day)` → `PriceOfferDto`.
- `CreditService`: `ListAsync(CreditQuery)`, `FindAsync(contactId)` → `CreditStateDto` (Limit, offene Posten, offene Aufträge,
  frei), `SaveAsync(contactId, CreditInput, revision)`.
- `BinService`: `ListAsync(locationId)`, `SaveAsync(BinInput)`, `RemoveAsync(id, revision)`, `AssignAsync(itemId, locationId, binId?)`,
  `ForItemAsync(itemId)`.
- DTOs in `MatBiz.Contracts/Pricelists`; `PriceRequest` und `PriceOffer` liegen bei der Naht `IPriceSource` aus V-05
  (`MatBiz.Contracts/Documents`).

### Schnittstellen

| | |
|---|---|
| Seiten | `/pricelists`, `/pricelists/Details`, `/pricelists/Edit`, `/pricelists/Lines/Edit`, `/pricelists/Credit`, `/pricelists/Bins` |
| API | unter `/api/apps/v1/pricelists`: `GET/POST lists`, `GET/PUT/DELETE lists/{id}`, `POST lists/{id}/copy`, `GET/POST lists/{id}/lines`, `DELETE lists/{id}/lines/{lineId}`, `POST lists/{id}/assignments`, `DELETE lists/{id}/assignments/{assignmentId}`, `GET quote`, `GET credit`, `GET/PUT credit/{contactId}`, `GET/POST bins`, `DELETE bins/{id}`, `PUT items/{itemId}/bins/{locationId}` |
| Rechte | `pricelists.read`, `pricelists.write`, `pricelists.credit` (Limit und Sperre setzen), `pricelists.overrideLimit`, `pricelists.bins`, `pricelists.export` |
| Ereignisse | `pricelists.list.changed`, `pricelists.credit.changed`, `pricelists.credit.exceeded` (veröffentlicht) |
| Einstellungen | `creditLimitMode` (`warn`; sonst `block`, `off`), `defaultCreditLimit` (leer = keines) |
| Erweiterungspunkte | `IPriceSource` (Umsetzung der Naht aus V-05), `IDocumentValidator`, `IRecordTabs`, `ITile`, `IImportTarget`, `IExportSource` |

## Nicht im Umfang

- Staffel- und Gruppenpreise am Artikel selbst und `PriceRules`: V-02. Der Editor und seine Seiten: V-05.
- Offene Posten, Mahnsperre und Zahlungen: V-10. Lagerorte, Bestand und Journal: W-01. Bestand je Lagerplatz, Wegeführung beim
  Kommissionieren und Lagerplatz auf dem Lieferschein (W-02): je ein Vorschlagspaket.
- Preise in fremder Währung umrechnen, Rabattgruppen je Warengruppe, Aktionspreise, Bonus und Rückvergütung, Provisionen für
  Vertreter, Streckengeschäft, EDI (EDIFACT, Peppol-Bestellungen): je ein Vorschlagspaket.
- Lieferantenpreise und Konditionen: W-03. Preislisten im Desktop-Client: ein späteres D-Paket. Branche Großhandel: B-04.

## Fertig, wenn

- [x] `PriceListRulesTests` (Domain, als Tabelle): Kontakt vor Gruppe, Rang, größte erreichte Menge, Rabatt der Liste, abgelaufene
      und inaktive Liste, Umrechnung netto und brutto.
- [x] `PricelistsTests.A_document_line_takes_the_price_of_the_contacts_list`: über `IDocumentEditor.ResolveLineAsync`; ohne Liste
      bleibt der Preis aus `IItemReader.LineAsync`; ein getippter Preis bleibt; mit ausgeschaltetem Modul ist alles wie vorher.
- [x] `PricelistsTests.The_same_line_twice_is_refused_and_a_copy_with_surcharge_rounds_each_price`; `BinTests.An_item_has_one_bin_per_location`.
- [x] `PricelistsImportTests`: Probelauf meldet einen unbekannten Artikel, der Import legt Zeilen an und ändert vorhandene; der
      Export derselben Liste lässt sich unverändert wieder einlesen.
- [x] `CreditTests.An_order_over_the_limit_is_a_hint_or_a_block` (beide Werte von `creditLimitMode`, Sperre, `overrideLimit` mit
      Audit-Eintrag) und `…Exposure_is_open_items_plus_confirmed_orders` (mit und ohne `payments`).
- [x] `PricelistsApiTests`: `409` bei alter `revision`, `403` ohne Recht, `404 module_off`; `GET quote` nennt Preis und Quelle.
- [x] Ende zu Ende im Rahmen aus F-06: Liste anlegen, Zeilen importieren, einem Kontakt zuordnen, Angebot für ihn zeigt den
      Listenpreis mit Quelle; Limit setzen, Auftrag darüber zeigt den Hinweis; Lagerplatz am Artikel; alles bei 390 px bedienbar.
- [x] Texte deutsch und englisch, Vertragstest und Ereigniskatalog aktualisiert, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Entscheidung des Inhabers: Der Plan nimmt an, dass ein vereinbarter Listenpreis gilt, auch wenn der Artikelpreis niedriger ist
  (`doc.priceRule = specific`, V-05), und dass das Kreditlimit warnt, statt zu sperren (`creditLimitMode = warn`).
- Die Naht `IPriceSource` gehört V-05; dieses Paket ändert den Kern nicht, es liefert nur eine Preisquelle.
- Der Kopf nennt V-02, V-10 und W-01; V-05, V-01 und V-04 kommen über W-01 mit, K-21 (Import) gehört zu M1. Ist `payments` in einer
  Firma aus, zählt die Auslastung nur Aufträge.
- Lagerplätze stehen in diesem Modul, weil der Plan sie hier nennt; fachlich gehören sie zum Lager. Solange `stock` den Platz
  nicht als Dimension von Bestand und Journal kennt, bleibt es bei der Zuordnung. Ist `stock` aus, ist `pricelists.bins` weg.
- Ein Listenpreis wird als Momentaufnahme in die Position kopiert (ARCHITECTURE 5.2); eine spätere Änderung der Liste ändert keinen
  Beleg. Die Auslastung wird beim Prüfen gerechnet, nicht gespeichert; `pricelists.credit.exceeded` erscheint je Auftrag einmal.

## Umsetzung (28.12.2026)

- **Modul** `src/Modules/MatBiz.Pricelists`, Menü „Preislisten“, „Kreditlimits“, „Lagerplätze“ im Bereich „Verkauf“. Rechte: `pricelists.read` (Betrachter), `pricelists.bins` (Mitarbeiter),
  `pricelists.write`, `pricelists.credit`, `pricelists.override_limit`, `pricelists.export` (Leitung). Die Rolle „Prüfer“ bekommt nichts davon.
- **Preisquelle:** Es zählt der Tag des Belegs, nicht heute, und die Währung des Belegs: Eine Liste in anderer Währung wird nicht umgerechnet und nicht gefragt. Netto und brutto rechnet
  `ITaxProfiles` mit dem Satz am Leistungstag um, beim Kleinunternehmer sind beide gleich. Kontakt vor Gruppe, dann Rang, dann Kürzel; hat eine Liste nichts für den Artikel, ist die nächste dran.
  Ein Preis einer Liste gilt nur im Verkauf. Der Name der Liste steht an der Position nur für Leute mit `pricelists.read`, sonst „Vereinbarter Preis“.
- **Rabatt der Liste** geht auf den eigenen Preis des Artikels, also nur bei Listen in der Währung der Firma (`discount_currency`).
- **Eine Liste mit Preisen** behält Währung und Preisart (`list_has_prices`): Ihre Preise wurden dafür getippt. Die Kopie bringt Preise und Rabatt mit, nicht die Zuordnungen.
- **Auslastung:** offene Posten samt Gutschriften, dazu Rechnungen, von denen `payments` noch nichts weiß, und von Aufträgen, was keine Rechnung hat. Gerechnet wird je Auftragsposition:
  bestellt (bei einem abgeschlossenen Auftrag: geliefert) weniger berechnet, gleich ob die Rechnung aus dem Auftrag oder aus dem Lieferschein kam. Ein Entwurf einer Rechnung zieht nichts ab,
  ein stornierter Auftrag zählt nicht. Was eine Gutschrift zurücknimmt, ist erledigt und kommt nicht als Auftrag wieder; erst eine stornierte Rechnung gibt ihre Stücke zurück. Gelesen wird als System, damit die Prüfung für jeden dasselbe sagt; Beträge und Sperrgrund
  sieht nur, wer `pricelists.credit` hat.
- **Unbekannt ist nicht 0:** Ohne `payments` sind die offenen Posten `null`, ohne `sales` die Aufträge; andere Währungen stehen für sich. Seite, API und Auftrag sagen es (`credit_unknown`).
  Als Sperre wirkt es nur, wenn der Auftrag selbst in einer anderen Währung als das Limit ist.
- **Bestätigen** prüft noch einmal in der Transaktion des Belegs unter der Sperre der Kreditkonten, immer als letzte Sperre: Von zwei gleichzeitigen Aufträgen sieht der zweite den ersten.
  Ein bestätigter Auftrag lässt sich nicht mehr ändern, er kann also nicht nachträglich über das Limit wachsen.
- **Liefersperre am Lieferschein:** Wird ein Kunde nach dem Bestätigen gesperrt, sagt es auch der Lieferschein und hält nach `creditLimitMode` an, mit demselben Recht zum Übergehen. Nur die
  Sperre zählt dort, nicht das Limit: Das war beim Bestätigen dran.
- **Trotzdem bestätigt oder geliefert:** Die Ausnahme steht im Verlauf des Belegs (`CreditException`, mit Person), das Ereignis `pricelists.credit.exceeded` kommt je Beleg einmal, auch im Modus
  `warn`; beim Lieferschein nennt es ihn und seinen Auftrag. `used` ist `null`, wenn nur die Sperre zählte.
- **Betriebsprüfung:** Der Export (S-03) lässt aus dem Verlauf der Belege Felder weg, die nicht jeder Leser sehen darf (`AuditRight` mit einem Recht über „Betrachter“). Die Zeile selbst bleibt.
- **Wieder eingeschaltet** räumt das Modul auf, was zu inzwischen gelöschten Kontakten und Artikeln gehört. Ein Lagerplatz an einem stillgelegten Lagerort ist wie nicht vorhanden, bis der Ort
  wieder in Gebrauch ist.
- **Zurückgenommene Ware** (Menge unter 0) bekommt den Preis, den dieselbe Menge im Verkauf hätte.
- **`off`** prüft das Limit nicht; eine Liefersperre bleibt dann ein Hinweis.
- **Lagerplätze** gibt es nur, wo es einen Lagerort gibt. Fehlt er noch, sagen die Seiten das und führen zu den Lagerorten.
- „Ohne Limit“ fragt die Seite nur, wenn die Einstellungen ein Limit für alle nennen.

### Abweichungen vom Paket

- `IPriceSource` fragt heute zusätzlich nach Preisgruppe, Leistungstag und Richtung; `PriceRequest` heißt `ContactId`/`ItemId`. Listen folgen `ListRequest` (K-12) statt eigener Query-Klassen.
  `QuoteAsync` liegt in `PriceQuoteService`, damit `PriceListService` die Preisfindung nicht braucht.
- Features heißen `pricelists.lists`, `pricelists.creditLimit`, `pricelists.bins`: Ein Feature darf nicht wie sein Modul heißen. Symbol `columns` statt `tags` (gibt es im Satz nicht).
- Das Recht heißt `pricelists.override_limit` statt `overrideLimit`: Der Kern erlaubt in Rechten nur kleine Buchstaben.
- `Uses` nennt auch `invoicing`. `CreditAccount.IsUnlimited` ist neu: Sonst ließe sich ein Kunde vom Limit für alle nicht ausnehmen.
- Weitere Seiten: `Assign`, `Copy`, `Contact`, `ContactCredit`, `CreditEdit`, `Item`, `ItemBins`, `ItemBin`, `Bins/Edit`, weil in Tabellen nichts bearbeitet wird (LIST-01).
- API zusätzlich: `GET lists/{id}/assignments`, `GET contacts/{id}/lists`, `GET bins/{id}`, `GET items/{id}/bins`.

### Grenzen

- Das Limit prüft nur der Auftrag. Eine Rechnung ohne Auftrag hält nichts an, auch nicht bei gesperrten Kunden; sie zählt danach zu den offenen Posten.
- Aufträge und Lieferscheine, die MatBiz selbst bestätigt (System), hält auch `block` nicht an; sie stehen als Ausnahme im Verlauf.
- Stücke, die nach einer Gutschrift neu berechnet werden sollen, fehlen in der Auslastung, bis die neue Rechnung ausgestellt ist; war der Auftrag noch nicht ganz berechnet, fehlen danach ebenso viele nie berechnete Stücke, bis auch der Rest berechnet ist: Niemand sagt, ob eine Gutschrift eine Rückgabe oder eine Korrektur ist.
- Mit `doc.priceRule` = `lowest` vergleicht der Belegeditor in einem Beleg in fremder Währung den Artikelpreis ohne Umrechnung mit dem Listenpreis. Das betrifft nur Belege über die API und liegt im
  Kern (`DocumentEditor`), den dieses Paket dort nicht ändert.
- Serviceaufträge (E-09) fragen seit KLEIN-2 dieselben Preisquellen wie der Beleg (`ISalesPrices` im Kern): Eine Kundenliste gilt auch dort, am Tag der Buchung.
- Kein Bestand je Lagerplatz, und der Platz steht nicht auf dem Lieferschein (eigene Pakete).
