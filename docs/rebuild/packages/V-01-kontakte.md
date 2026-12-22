---
id: V-01
title: Modul Kontakte
phase: V
lane: server
repo: MatBiz
size: L
depends: [K-10, K-12, K-13, K-16]
status: fertig
---

# V-01 · Modul Kontakte

## Ziel

Das Kernmodul `contacts` führt Firmen und Personen als eigene Datensätze. Ein Kontakt kann zugleich Kunde und Lieferant sein, hat
Anschriften, Ansprechpartner, Gruppen und einen Verlauf. Andere Module lesen Kontakte nur über `IContactReader`; damit entfallen die
getrennten Stämme „Kunden" und „Lieferanten" und die Lesemodelle `CustomerRef` aus Generation 2.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3, 5.1, 5.5, 6; `docs/rebuild/research/01-matbiz-generation-2.md`, Abschnitte 2 und 6.
- Was K-05, K-08, K-10, K-12, K-13 und K-16 auf `next` hinterlassen haben: Manifest, Nummerndienst, eigene Felder und Wertelisten,
  Listen-Baukasten, Suche und `IRecordTabs`, die Gruppe `/api/apps/v1` mit Fehlerform, `409` und Vertragstest.
- Branch `gen2`, Modul `src/Modules/MatBiz.Modules.Crm/`:
  - `Data/CrmDbContext.cs`: `Customer` (`Kind`, `Status`, `ParentId`, `Tags`, `Industry`, `Group`), `Person`, `Contact` (Verknüpfung
    Person ↔ Firma mit `Position`, `Department`, `IsPrimary`), `CustomerAddress` (`AddressKind`, `IsDefault`), `CustomerNote` (`NoteKind`).
  - `Services/CustomerService.cs` (706 Zeilen): Prüfungen (Name, E-Mail, Webadresse, Ländercode, Werte der Listen), Regel für
    `ParentId`, Anschriften (die erste einer Art ist Vorgabe), Notizen; `Services/PersonService.cs`: Person, Verknüpfen und Lösen.
  - `CrmModule.cs`: Rechte, Ereignisse, Wertelisten `crm.industry`, `crm.group`, `crm.source`, `crm.salutation` mit ihren Werten.
  - `Services/Providers.cs` (`CustomerSearch`), `Api/CrmApi.cs` (Form der Endpunkte).
  - Nicht übernehmen: `SupplierRole` und `Services/SupplierRoles.cs` (die Rolle ist jetzt ein Feld), `NumberSequence` (K-08).
- Branch `gen2`, `src/Modules/MatBiz.Modules.Suppliers/Data/SuppliersDbContext.cs`: `Supplier` (nur Stammfelder: Name, Anschrift,
  `VatId`, `Email`, `Phone`, `Website`, `Tags`, `Remarks`).
- Tests: `tests/MatBiz.Tests/Integration/CrmPersonsTests.cs` (`One_person_works_for_two_companies`,
  `A_supplier_can_be_the_same_company_as_a_customer`), `PlatformTests.cs` (`The_data_of_one_tenant_is_invisible_to_another`,
  `A_delete_is_soft_audited_and_published`: beide laufen dort über Kunden).
- Mockup `docs/rebuild/mockups/png/04-beleg.png`: die Kundenkarte im Beleg (Kürzel, Name, Nummer, Gruppe, Anschrift, Ansprechpartner).

## Umfang

**Sitzung 1: Modul, Daten, Dienste.**

1. Projekt `src/Modules/MatBiz.Contacts` mit `Models/`, `Data/` (internal: `ContactsDbContext`, Migration, Schema `contacts`),
   `Business/` und `ContactsModule : IBizModule`: Id `contacts`, Tier `Core`, Bereich „Verkauf", keine `Requires`.
2. `ContactService` nach `CustomerService`: anlegen, ändern (`revision`), löschen (Soft-Delete; zur Sperre statt Löschen siehe Schritt
   4a), Prüfungen wie in Generation 2, aber
   mit Textschlüsseln statt deutscher Sätze im Code. Neu: Rollen `IsCustomer` und `IsSupplier` (beide, eine oder keine: Interessent),
   `Kind` `Company` oder `Person`; bei `Person` entsteht `Name` aus Titel, Vor- und Nachname. Die Nummer kommt beim Anlegen aus dem
   Nummernkreis `contacts.contact` (Vorgabe `K-{NNNNN}`); eine von Hand gesetzte Nummer muss je Firma eindeutig sein.
3. `VatId` wird normalisiert gespeichert (Großbuchstaben, ohne Leerzeichen; prüfen: liegt `MatBiz.Domain/Tax/VatId.cs` aus V-03 vor,
   wird es benutzt). Eine zweite Firma mit derselben USt-IdNr. oder demselben Namen und derselben Postleitzahl ergibt eine Warnung
   (`duplicate_suspected`), kein Verbot.
4. Anschriften (`AddressService`): Die Hauptanschrift steht am Kontakt; weitere Anschriften der Art `Billing`, `Shipping`, `Other`.
   Die erste einer Art ist Vorgabe, eine neue Vorgabe löst die alte ab, ein Ort ist Pflicht.
4a. Sperren statt löschen: Verweist ein Beleg innerhalb der Aufbewahrungsfrist auf den Kontakt, wird er beim Löschen gesperrt
   (`Status = Locked`: nicht mehr änderbar, nicht in Auswahl und Suche, im Verlauf sichtbar), nicht gelöscht. Module mit Belegen melden
   den jüngsten Beleg eines Kontakts über `IContactUsage` (`MatBiz.Contracts/Contacts`, `LastUsedAsync(contactAppId)` → Datum oder
   `null`; V-04 setzt es um). Die Frist kommt aus `IRetention` (S-03), solange `tax` fehlt, gilt die Vorgabe acht Jahre ab Ende des
   Belegjahres. Ein Kontakt ohne solchen Beleg wird wie bisher gelöscht (Soft-Delete).
5. `IContactReader` in `src/MatBiz.Contracts/Contacts/` (unten), umgesetzt in `Business/ContactReader.cs`. Die leere Umsetzung
   `NullContactReader` liegt im Kern (prüfen: der Weg aus K-05, über den ein Lese-Vertrag je Firma auf die leere Umsetzung fällt).
6. Ereignisse über die Outbox, Wertelisten und eigene Felder (Datensatzart `contacts.contact`) im Manifest.

**Sitzung 2: Personen, Verlauf, API, Suche.**

7. Ansprechpartner: Eine Person (`Kind = Person`) wird über `ContactLink` einer oder mehreren Firmen zugeordnet, je Zuordnung mit
   Funktion, Abteilung, E-Mail, Telefon und `IsPrimary` (höchstens eine je Firma). Lösen einer Zuordnung behält die Person.
8. Verlauf: Notizen der Art `Note`, `Call`, `Meeting`, `Mail` mit Zeitpunkt und Text (höchstens 4000 Zeichen). Der Reiter „Verlauf"
   zeigt Notizen und die Änderungen aus dem Audit (K-14) in einer Zeitleiste.
9. API vollständig (unten) in `src/MatBiz.Web/Api/contacts/ContactsApi.cs`, Vertragstest aktualisiert.
10. Suche (Name, Nummer, E-Mail, Ort, USt-IdNr.; Treffer nur mit Leserecht), `IRecordLinks` für `contacts.contact`.

**Sitzung 3: Seiten.**

11. Seiten in `src/MatBiz.Web/Areas/contacts/Pages`: Liste mit Toolbar, Filter (Rolle, Art, Status, Gruppe, Stichwort) und
    gespeicherten Ansichten (K-12); eigene Seite je Kontakt mit Reitern „Übersicht", „Ansprechpartner", „Anschriften", „Verlauf" und
    den Reitern anderer Module (`IRecordTabs`); Formular als eigene Seite. Menü: „Kunden" (`?role=customer`) und „Lieferanten"
    (`?role=supplier`); beide führen auf dieselbe Liste. Prüfung bei 390 px.
12. Demodaten „Klangwerk" ergänzen (prüfen: Seeder aus F-06): mindestens zwölf Kontakte, darunter „Café Elbblick" (K-10057, Gruppe
    Gastronomie, Elbchaussee 211, 22605 Hamburg, Ansprechpartnerin Jule Martens), ein Lieferant, der auch Kunde ist, ein Privatkunde,
    ein Kunde in Frankreich mit USt-IdNr. und einer in der Schweiz.

### Daten

Schema `contacts`, Entitäten `internal`, Spalten aus ARCHITECTURE 5.1.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `Contact` | `Number`, `Kind`, `Status` (Lead, Active, Inactive, Locked), `IsCustomer`, `IsSupplier`, `Name`, `Addition`, `Salutation`, `Title`, `FirstName`, `LastName`, `Email`, `Phone`, `Mobile`, `Website`, `Street`, `PostalCode`, `City`, `Country`, `Language`, `IsBusiness` (Geschäftskunde ja/nein), `VatId`, `TaxNumber`, `BuyerReference` (Leitweg-ID), `InvoiceEmail` (Rechnungsadresse für E-Mail und E-Rechnung), `Iban`, `Bic`, `PaymentTermDays`, `TaxCase`, `PriceGroup`, `Industry`, `Group`, `Source`, `ParentId`, `Tags` (text[]), `Remarks`, `CustomValues` (jsonb) | `Number` eindeutig je Firma; `ParentId` nie der Kontakt selbst und keiner seiner Nachfahren; `IsBusiness` ist bei `Company` Vorgabe |
| `ContactAddress` | `ContactId`, `Kind`, `Name`, `Addition`, `Street`, `PostalCode`, `City`, `Country`, `IsDefault` | höchstens eine Vorgabe je Kontakt und Art |
| `ContactLink` | `PersonId`, `CompanyId`, `Position`, `Department`, `Email`, `Phone`, `IsPrimary` | (`PersonId`, `CompanyId`) eindeutig; `PersonId` ist `Person`, `CompanyId` ist `Company` |
| `ContactNote` | `ContactId`, `Kind`, `OccurredAt`, `Text` | wird nicht geändert, nur gelöscht (Soft-Delete) |

### Dienste (Business)

- `ContactService`: `ListAsync(ContactQuery)`, `GetAsync(appId)`, `CreateAsync(ContactInput)`, `UpdateAsync(appId, ContactInput, revision)`,
  `DeleteAsync(appId, revision)`, `PeekNumberAsync()`.
- `AddressService`: `ListAsync(contactAppId)`, `SaveAsync(contactAppId, AddressInput, revision?)`, `DeleteAsync(addressAppId)`.
- `ContactLinkService`: `PersonsOfAsync(companyAppId)`, `CompaniesOfAsync(personAppId)`, `LinkAsync(LinkInput)`, `UnlinkAsync(personAppId, companyAppId)`.
- `ContactNoteService`: `ListAsync(contactAppId)`, `AddAsync(contactAppId, NoteInput)`, `DeleteAsync(noteAppId)`.
- `IContactReader` (`MatBiz.Contracts/Contacts`): `bool Available`; `FindAsync(appId)` → `ContactRef?` (`AppId`, `Number`, `Name`,
  `Kind`, `IsCustomer`, `IsSupplier`, `Status`, `City`, `Country`, `Group`); `SearchAsync(text, role, max)` → Liste `ContactRef` (nur
  `Active`); `SnapshotAsync(appId, personAppId = null)` → `ContactSnapshot` (Nummer, Name, Zusatz, Ansprechperson, E-Mail, Sprache,
  `IsBusiness`, `VatId`, `TaxNumber`, `BuyerReference`, `InvoiceEmail`, `PaymentTermDays`, `TaxCase`, `PriceGroup`, Rechnungs- und Lieferanschrift als
  `ContactAddressRef`); `AddressesAsync(appId)`; `PersonsAsync(appId)` → Liste `ContactPersonRef`; `MatchAsync(vatId, iban, name)` →
  Vorschläge in dieser Reihenfolge der Treffer.
- DTOs in `MatBiz.Contracts/Contacts`: `ContactDto`, `ContactListItem`, `ContactInput`, `ContactQuery`, `AddressDto`, `AddressInput`,
  `ContactLinkDto`, `LinkInput`, `NoteDto`, `NoteInput`, `ContactEvent` (`AppId`, `Number`, `Kind`, `Name`, `IsCustomer`, `IsSupplier`, `Status`).

### Schnittstellen

| | |
|---|---|
| Seiten | `/contacts`, `/contacts/Details`, `/contacts/Edit`, `/contacts/Address`, `/contacts/Link`, `/contacts/Note` |
| API | unter `/api/apps/v1/contacts`: `GET` (`q`, `role`, `kind`, `status`, `group`, `page`), `POST`, `GET/PUT/DELETE {appId}`, `GET/POST {appId}/addresses`, `PUT/DELETE {appId}/addresses/{addressId}`, `GET/POST {appId}/persons`, `DELETE {appId}/persons/{personId}`, `GET {appId}/companies`, `GET/POST {appId}/notes`, `DELETE {appId}/notes/{noteId}` |
| Rechte | `contacts.read`, `contacts.write`, `contacts.delete`, `contacts.export` |
| Ereignisse | veröffentlicht `contacts.contact.created`, `contacts.contact.updated`, `contacts.contact.deleted`, `contacts.note.added` |
| Einstellungen | `contacts.defaultCountry` (`DE`), `contacts.requireEmail` (aus); Nummernkreis `contacts.contact` |
| Wertelisten | `contacts.salutation`, `contacts.industry`, `contacts.group`, `contacts.source` mit den Werten aus `CrmModule.cs` |
| Erweiterungspunkte | `IContactReader`; `IContactUsage` (von Belegmodulen umgesetzt); Suche; `IRecordLinks`; nimmt `IRecordTabs` und `IRecordActions` anderer Module auf |

## Nicht im Umfang

- Konditionen je Artikel, Zahlungsziel im Einkauf, Sperre eines Lieferanten, unsere Kundennummer beim Lieferanten: W-03
  (`SupplierProfile`). Kreditlimit und Kundenpreislisten: E-15. Debitoren- und Kreditorenkonten: S-02.
- Kontaktauswahl im Beleg: V-05. Belege und offene Posten am Kontakt: Reiter der Module V-06, V-09, V-10 über `IRecordTabs`.
- CSV-Import und -Export der Kontakte (Generation 2: `Services/Transfer.cs`): P-04 (nach K-21). Anhänge am Kontakt: Reiter aus K-15, hier nur `IAttachmentAccess` für `contacts.contact` anmelden.
- Prüfung der USt-IdNr. gegen VIES, Auskunft und Löschung nach DSGVO, Zusammenführen von Dubletten: Vorschlag anlegen.
- Kontakte im Desktop-Client: D-05.

## Fertig, wenn

- [x] `ContactRulesTests` (Dienst, echte Datenbank): Name Pflicht und höchstens 200 Zeichen, E-Mail, Webadresse, Ländercode mit zwei
      Buchstaben, Wert der Werteliste, `ParentId` weder selbst noch Nachfahre; jede Ablehnung nennt Feld und `code`.
- [x] `One_person_works_for_two_companies` aus `CrmPersonsTests` ist übernommen (neue API, `AppId` statt `long`): zwei Zuordnungen,
      ein neuer Name erscheint bei beiden Firmen, Lösen behält die Person, Anschriften mit Vorgabe je Art.
- [x] `A_contact_is_customer_and_supplier_at_once`: ein Datensatz, beide Rollen, in beiden Listen; ersetzt
      `A_supplier_can_be_the_same_company_as_a_customer`.
- [x] `Numbers_come_from_the_range_and_a_chosen_number_must_be_free`; zwei gleichzeitig angelegte Kontakte haben verschiedene Nummern.
- [x] `ContactReaderTests`: `SnapshotAsync` liefert Rechnungs- und Lieferanschrift (Vorgabe der Art, sonst Hauptanschrift) und die
      gewählte Ansprechperson; `MatchAsync` findet erst über USt-IdNr., dann IBAN, dann Namen; ist das Modul aus, ist `Available` falsch.
- [x] `The_contacts_of_one_company_are_invisible_to_another`; `A_delete_is_soft_audited_and_published` (Ereignis in der Outbox,
      Eintrag im Verlauf); `A_contact_used_by_a_retained_document_is_locked_not_deleted` (`IContactUsage` als Testdouble).
- [x] API-Tests: `PUT` mit alter `revision` antwortet `409` mit dem aktuellen Stand; ohne `contacts.write` `403`; Modul aus `404`
      `module_off`; `GET changes` nennt den geänderten Kontakt; Vertragstest in `tests/contracts` aktualisiert.
- [x] Die Suche findet „Elbblick" und „K-10057"; ohne `contacts.read` gibt es keinen Treffer.
- [x] Ende zu Ende (Playwright, prüfen: Rahmen aus F-06): Kontakt anlegen, Ansprechpartnerin zuordnen, zweite Lieferanschrift als
      Vorgabe, Notiz schreiben, Ansicht „Lieferanten" speichern; alle Seiten sind bei 390 px bedienbar.
- [x] Texte in `contacts.de.json` und `contacts.en.json` vollständig, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Die Nummer kommt aus K-08 (mit M1 fertig). Ein eigener Zähler im Modul ist nicht gewollt: Generation 2 hatte `NumberSequence` in
  jedem Modul.
- Ein Kontakt, nicht zwei Stämme: Der Lieferant aus Generation 2 hatte eine eigene Nummer (`L-…`). Hier hat ein Kontakt eine Nummer;
  wer getrennte Nummernkreise für Lieferanten braucht, legt einen Vorschlag an.
- `IContactReader` ist der Vertrag, an dem V-05, V-06, W-03, W-04 und die Erweiterungen hängen; dieses Paket legt ihn an und liefert
  die Umsetzung (V-05 hängt an V-01).
- Belege kopieren den Kontakt als Momentaufnahme (ARCHITECTURE 4.3). Ein gelöschter oder geänderter Kontakt ändert keinen Beleg;
  trotzdem bleibt ein Kontakt mit Belegen in der Aufbewahrungsfrist gesperrt statt gelöscht (Schritt 4a), und `Inactive` nimmt ihn nur
  aus der Auswahl.
- Schichten: Seiten und API rufen nur die Dienste; `ContactsDbContext` ist `internal`; die Dienste nehmen Person, Firma und Rechte aus
  `IBizHost.Actor`. Die Listen gehen als `ListRequest` in den Dienst und kommen als Seite von DTOs zurück (K-12), nie als `IQueryable`.
- `TaxCase` und `PaymentTermDays` am Kontakt sind nur Vorgaben für neue Belege; ob ein Steuerfall zulässig ist, entscheidet V-04 beim
  Festschreiben über die Steuer-Engine.

### Stand nach dem Bau (fertig)

- **Modul:** `src/Modules/MatBiz.Contacts` (`ContactsModule`, Id `contacts`, Tier `Core`, Bereich Verkauf, `Order` 10), Schema `contacts` mit
  `Contact`, `ContactAddress`, `ContactLink`, `ContactNote` (eine Migration `Contacts`). Die Spalte „`CompanyId`" von `ContactLink` heißt
  `OrganizationId`, weil `CompanyId` die Spalte der Firma (Mandant) jeder Tabelle ist; in DTOs und API heißt sie weiter `companyId`.
  Anschriften, Zuordnungen und Notizen sind `IAuditChild` und stehen im Verlauf des Kontakts (die Zuordnung in dem der Firma).
- **Verträge (Contracts 0.29.0):** `MatBiz.Contracts/Contacts`: `IContactReader`, `IContactUsage`, die DTOs der Liste oben, dazu die Enums
  `ContactKind`, `ContactStatus`, `ContactRole`, `AddressKind`, `NoteKind`, `ContactRemoval` und die Typen `ContactRef`, `ContactSnapshot`,
  `ContactAddressRef`, `ContactPersonRef`, `ContactMatch`. `ContactInput` und `AddressInput` tragen `Id` (vom Client gewählt) und `Revision`
  wie die API sie schickt. `NullContactReader` liegt in `MatBiz.Kernel/Contacts` und ist in `AddMatBizKernel` mit `AddContractFallback`
  angemeldet; das Modul meldet `Provides<IContactReader, ContactReader>()`.
- **Dienste:** `ContactService` (Liste über `ListRequest` und `ContactQuery`, `GetAsync`, `GetManyAsync`, `ChildrenAsync`, `PickAsync` für
  Auswahlfelder, `CreateAsync`, `UpdateAsync`, `DeleteAsync` → `ContactRemoval`, `PeekNumberAsync`), `AddressService` (zusätzlich `GetAsync`),
  `ContactLinkService`, `ContactNoteService`. Fehler sind `BizException` mit Feld und Code: `required`, `too_long`, `invalid`, `not_in_list`,
  `parent_self`, `parent_descendant`, `parent_unknown`, `number_taken`, `kind_linked`, `not_person`, `not_company`, `locked`. Eigene Felder
  melden ihren Fehler am Feld `cf.<key>`. `duplicate_suspected` steht in `ContactDto.Warnings` (nur in der Antwort von Anlegen und Ändern).
- **Sperren statt löschen:** `DeleteAsync` fragt jede registrierte `IContactUsage` (alle, `IEnumerable`); liegt der jüngste Beleg in den
  letzten acht Jahren nach Ende seines Jahres (`ContactService.RetentionYears`, bis S-03 `IRetention` liefert), wird der Kontakt `Locked`
  und `contacts.contact.updated` veröffentlicht; die API antwortet dann `200` mit dem Kontakt statt `204`. Gesperrt ist nicht änderbar
  (`422 locked`), fehlt in `SearchAsync`, `PickAsync` und der Suche, bleibt aber lesbar; Notizen gehen weiter.
- **Suche, Verweise, Client:** `RecordType`/`RecordSource<ContactSource>` (Name, Nummer, E-Mail, Ort, USt-IdNr.; nur mit `contacts.read`),
  `AddChangeRecords<ContactRecords>` (`GET changes` mit dem `ContactDto`), `AddAttachmentAccess<ContactAttachments>`,
  `AddNumberUsage<ContactNumbers>` (gelöschte Kontakte behalten ihre Nummer). Eigene Felder an `contacts.contact`, Wertelisten
  `contacts.salutation`, `contacts.industry`, `contacts.group` (mit dem Wert `gastronomie` für die Demo), `contacts.source`.
- **Seiten:** `/contacts` (Liste mit Filtern Rolle, Art, Status, Gruppe und den eigenen Feldern; `?handler=Pick&kind=company|person&q=` für
  die Auswahlfelder), `/contacts/Details?id=&tab=persons|addresses|history` (Reiter und Aktionen anderer Module, Verlauf = Notizen und Audit
  in einer Zeitleiste), `/contacts/Edit` (`?kind=person`, `?role=supplier`), `/contacts/Address`, `/contacts/Link` (vorhandene Person
  wählen oder Vor- und Nachname einer neuen), `/contacts/Note`. Menü „Kunden" und „Lieferanten" auf dieselbe Liste.
- **Demo:** `ContactsDemo` (Order 100) setzt den Nummernkreis auf 10051 und legt 14 Kontakte an; „Café Elbblick" ist K-10057 mit Jule
  Martens; gemerkt unter `contacts.<Name>` im `DemoContext`.
- **Für spätere Pakete:** V-04 setzt `IContactUsage` um (einfach als Dienst registrieren, `AddScoped<IContactUsage, …>()`; mehrere
  Umsetzungen sind erlaubt). V-05 nimmt `IContactReader.SearchAsync`/`SnapshotAsync`; `ContactSnapshot.Billing`/`Shipping` sind die Vorgabe
  der Art, sonst die Hauptanschrift. S-03 ersetzt die feste Frist durch `IRetention`. P-04 baut Import und Export (das Recht
  `contacts.export` ist angelegt, `ExportSource` noch nicht). `tests/contracts/lists.json` prüft weiter nur die Liste des Beispielmoduls.
- **Nachbesserung (R-03):** Die Preisgruppe ist wie die Gruppe ein Schlüssel aus `contacts.group` (Auswahlfeld, sonst `not_in_list`), denn die
  Staffelpreise der Artikel nennen ihn. Wechselt die Vorgabe einer Anschriftenart die Art, wird die älteste übrige zur Vorgabe. Auch eine Firma mit
  Tochterfirmen bleibt eine Firma (`kind_linked`).
