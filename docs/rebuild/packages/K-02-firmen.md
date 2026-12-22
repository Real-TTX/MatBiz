---
id: K-02
title: Firmen und ihre Stammdaten
phase: K
lane: server
repo: MatBiz
size: M
depends: [K-01]
status: fertig
---

# K-02 · Firmen und ihre Stammdaten

## Ziel

Die Firma (der Mandant) wird ein erstklassiger Datensatz des Kerns: Name, Absender-Anschrift, Steuernummer, USt-IdNr., Register,
Bankverbindungen, Logo, Kleinunternehmer-Schalter, Land, Währung. Eine Installation führt mehrere Firmen, ein Konto kann in mehreren
arbeiten und zwischen ihnen wechseln. Damit entfallen die Einstellungen `companyName`, `companyAddress` und `companyTaxId`, die
Generation 2 in Verkauf, Rechnungen und Einkauf je einmal hatte, und jedes Modul fragt dieselbe Stelle.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 5.1, 5.3 und 5.4; `docs/rebuild/README.md`, Entscheidung 4.
- Branch `gen2`: `src/MatBiz.Web/Services/TenantService.cs` (`TenantSlug`, `CheckAsync`, `CreateAsync`, `SetMembersAsync`,
  `SetTenantsAsync`, `SetActiveAsync`), `src/MatBiz.Web/Data/Entities/Identity.cs` (`Tenant`, `TenantMember`),
  `src/Modules/MatBiz.Modules.Invoicing/InvoicingModule.cs` (die Einstellungen `companyName`, `companyAddress`, `companyTaxId`, die
  es nicht mehr geben wird; dasselbe in `SalesModule.cs` und `PurchasingModule.cs`).
- MatBill, Stand `origin/dev`: `src/MatBill/Configuration/AppConfig.cs`, Klasse `CompanyConfig` (Felder der Stammdaten, `SenderLine`,
  `SmallBusiness`), `src/MatBill/Services/BrandingService.cs`, Methode `Sniff` (Art eines Bildes an seinen ersten Bytes),
  `src/MatBill/Pages/Banking/Accounts/Edit.cshtml.cs`, Klasse `IbanCheck`.
- Der Code aus K-01: `KernelDbContext`, `BizEntity`, `CompanyEntity`, `IBizHost`; aus F-06 (wenn schon da): `IDemoData`.

## Umfang

1. **Regeln ohne Datenbank** in `src/MatBiz.Domain/Companies/`: `Slug.From(name)` und `Slug.IsValid` (Port von `TenantSlug`: Umlaute
   ausschreiben, Kleinbuchstaben, Ziffern, Bindestriche, höchstens 60 Zeichen), `Iban.Normalize` und `Iban.IsValid` (Prüfsumme
   modulo 97, Port von `IbanCheck`), `Bic.IsValid` (8 oder 11 Zeichen), `VatId.Normalize` und `VatId.LooksValid` (zwei Buchstaben
   Land, dann 2 bis 12 Zeichen; für `DE` genau neun Ziffern), `SenderLine.Build` (Name · Straße · PLZ Ort, leere Teile fallen weg).
2. **Daten** wie unten, als `IEntityTypeConfiguration` in `src/MatBiz.Kernel/Companies/` mit einer Migration von `KernelDbContext`.
3. **`CompanyService`** (Kern): anlegen, ändern mit Revision, stilllegen und wieder aktivieren; eine Firma wird nie gelöscht. Prüfungen
   aus Schritt 1 als `BizException` mit Feldnamen. Die erste Bankverbindung wird Standard, es gibt immer höchstens einen Standard.
   Nach dem Anlegen ruft `CreateAsync` jede angemeldete `ICompanySetupStep` (`int Order`, `RunAsync(companyId, ct)`; Naht in
   `MatBiz.Kernel/Companies`): Darüber legen K-04 die Standardrollen und K-05 den Zustand der Module einer neuen Firma an. Ab K-22 hat
   eine neue Firma keine Module, bis die beim Anlegen gewählte Branche sie einschaltet; angelegt wird dann über `CompanyCreationService`.
4. **Logo:** höchstens 1 MB, erlaubt sind PNG, JPEG und SVG, erkannt an den ersten Bytes (`Sniff`), nie am Dateinamen; ein SVG mit
   `<script` oder `on…=`-Attributen wird abgelehnt. Gespeichert wird in `kernel.CompanyLogo` (die Dateiablage aus K-15 setzt dieses
   Paket voraus, nicht umgekehrt).
5. **Mitgliedschaft:** `CompanyMemberService` hält, welches Konto (`PersonId`, eine Zahl ohne Fremdschlüssel; die Konten kommen mit
   K-03) in welcher Firma arbeitet. Ein Verwalter der Installation (`Actor.IsAdmin`) arbeitet in jeder Firma ohne Mitgliedschaft.
   **Neue Person aus MatIdentity** (Regel hier, angewandt von C-02): Gibt es genau eine aktive Firma, wird sie dort Mitglied mit der
   Standardrolle (K-04); gibt es mehrere, wird sie nirgends Mitglied und sieht eine Hinweisseite („Ein Verwalter muss dich einer Firma
   zuordnen"). `CompanyMemberService.JoinNewPersonAsync(personId)` setzt die Regel um.
6. **Welche Firma gilt:** `CompanyResolver.ResolveAsync(personId, isAdmin, wantedAppId)` liefert die Firma einer Anfrage: die
   gewünschte, wenn das Konto dort Mitglied und die Firma aktiv ist; sonst die zuletzt benutzte; sonst die einzige; sonst keine.
   `StandaloneBizHost` ruft ihn einmal je Anfrage und füllt `BizActor.CompanyId`. Der Wunsch steht im Browser in einem Cookie
   `matbiz.company` (nur die `AppId` der Firma, bei jeder Anfrage neu geprüft), bei Geräten später in einem Kopf (K-16).
7. **Lese-Vertrag** `ICompanyReader` in `MatBiz.Contracts/Companies/` für Module, Belegkern und PDF: `CurrentAsync()` liefert die
   Stammdaten der Firma des Akteurs, `LogoAsync()` das Logo. Das Logo gehört allein zu den Stammdaten der Firma; V-07 liest es von hier
   und legt im Briefpapier (`Stationery`) keine Logo-Spalten an. Kein Modul liest dafür Einstellungen oder das Schema `kernel`.
   Für die E-Rechnung (V-08) tragen die Stammdaten auch den Kontakt des Verkäufers: Ansprechpartner, Telefon, E-Mail.
8. **Seiten** in `src/MatBiz.Web/Pages/Company/` und `Pages/Settings/Companies/` (Seiten des Kerns liegen nicht in einer Area), jede mit
   `Layout = "_BizLayout"`: Stammdaten als Seiten mit `<mat-tabs>` (Allgemein, Steuer, Bank, Logo), Bankverbindungen als Liste mit
   eigener Bearbeiten-Seite, Verwaltung aller Firmen als Liste mit Toolbar und Pager. Der Wechsel ist ein `POST /Company/Switch` mit
   lokaler `returnUrl`; die Auswahl in der Shell zeichnet K-11.
9. **API** als `CompanyApi.Map(RouteGroupBuilder api)` in `src/MatBiz.Web/Api/Kernel/CompanyApi.cs` (einhängen: siehe Hinweise).
10. **Akteur, Rechte, Ereignisse:** Das Recht `kernel.company.manage` steht als Konstante in `MatBiz.Contracts/Rights/KernelRights.cs`;
    geprüft wird mit `Actor.Has(…)` aus F-02. Ereignisse über die Outbox des Kerns. Texte in `company.de.json` und `company.en.json`.
11. **Demodaten:** `CompanyDemo : IDemoData` (`Order = 10`) legt „Klangwerk HiFi GmbH" mit den Stammdaten aus `DemoContext.Klangwerk`
    und einer Bankverbindung an; `BizFactory.CreateCompanyAsync(name)` für die Tests (F-06 ist als Teil von M0 fertig).

### Daten

Schema `kernel`, alle Entitäten `internal`.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `Company` (`BizEntity`, ohne `CompanyId`) | `Name`, `NameLine2`, `Slug`, `Manager`, `Street`, `PostalCode`, `City`, `Country` (ISO 3166-1, zwei Buchstaben, Vorgabe `DE`), `Email`, `Phone`, `Website`, `ContactName`, `ContactPhone`, `ContactEmail` (Kontakt des Verkäufers für die E-Rechnung), `TaxNumber`, `VatId`, `Register`, `SmallBusiness`, `Currency` (`EUR`), `Language` (`de`), `TimeZone` (`Europe/Berlin`), `IsActive`, `UpdateState` | `Slug` eindeutig; im Änderungsprotokoll steht die eigene `Id` als `CompanyId` |
| `CompanyBankAccount` (`CompanyEntity`) | `Label`, `BankName`, `Iban`, `Bic`, `AccountHolder`, `IsDefault`, `SortOrder` | `Iban` eindeutig je Firma; ein Standard |
| `CompanyLogo` (`CompanyEntity`, `INotAudited`) | `Content` bytea, `ContentType`, `Sha256`, `Width`, `Height` | eine Zeile je Firma |
| `CompanyMember` (`BizEntity`) | `CompanyId`, `PersonId`, `LastUsedDate` | eindeutig (`CompanyId`, `PersonId`) |

### Dienste (Business)

- `CompanyService`: `ListAsync(CompanyQuery)` (alle Firmen, nur Verwalter), `GetAsync(appId)`, `CreateAsync(CompanyInput)`,
  `SaveAsync(appId, CompanyInput, revision)`, `SetActiveAsync(appId, bool)`, `BankAccountsAsync()`, `SaveBankAccountAsync(BankAccountInput,
  revision)`, `DeleteBankAccountAsync(appId)`, `LogoAsync()`, `SetLogoAsync(content)`, `RemoveLogoAsync()`.
- `CompanyMemberService`: `ChoicesAsync(personId)` (die Firmen eines Kontos für die Auswahl), `MembersAsync(companyAppId)`,
  `SetMembersAsync(companyAppId, personIds)`, `SetCompaniesAsync(personId, companyAppIds)`, `TouchAsync(personId, companyId)`,
  `JoinNewPersonAsync(personId)` (Regel für neue Personen aus MatIdentity, Schritt 5).
- `ICompanyReader`: `CurrentAsync()` → `CompanyDto`; `LogoAsync()` → `CompanyLogoDto?`.
- DTOs in `MatBiz.Contracts/Companies/`: `CompanyDto` (alle Stammdaten, `BankAccounts`, `SenderLine`, `HasLogo`, `Revision`),
  `CompanyListItemDto`, `CompanyInput`, `BankAccountDto`, `BankAccountInput`, `CompanyChoiceDto` (`Id`, `Name`, `Slug`, `IsCurrent`),
  `CompanyLogoDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Company`, `/Company/Tax`, `/Company/Bank`, `/Company/Bank/Edit`, `/Company/Logo`, `POST /Company/Switch`; `/Settings/Companies`, `/Settings/Companies/Edit` |
| API | unter `/api/apps/v1`: `GET companies` (die des Kontos), `GET company`, `PUT company`, `GET/POST company/bank-accounts`, `PUT/DELETE company/bank-accounts/{id}`, `GET/PUT/DELETE company/logo` |
| Rechte | `kernel.company.manage` (Stammdaten, Bank, Logo); lesen darf jedes Mitglied; Firmen anlegen und stilllegen nur Verwalter |
| Ereignisse | `kernel.company.created`, `kernel.company.changed`, `kernel.company.deactivated` (veröffentlicht) |
| Erweiterungspunkte | `ICompanyReader`, `CompanyResolver`, `ICompanySetupStep`, `CompanyDemo` |

## Nicht im Umfang

- Konten, Anmeldung, Sitzungen und die Ersteinrichtung, die die erste Firma anlegt: K-03 (ruft `CompanyService.CreateAsync`).
- Rollen je Firma, die Seite „Personen und Rechte", Mitglieder mit Namen: K-04. Module je Firma: K-05. Wahl der Branche beim Anlegen
  einer Firma: K-22 (wendet sie über den Dienst aus K-06 an).
- Firmenwahl in der Shell (MatUi SHELL-15): K-11. Nummernkreise je Firma: K-08. Einstellungen je Firma: K-09.
- Briefpapier (Gestaltung, Fußzeilen, Musterbild): V-07. Steuerfälle und was „Kleinunternehmer" auf dem Beleg bewirkt: V-03, V-04.
- Prüfung der USt-IdNr. beim Bundeszentralamt für Steuern und Überwachung der Umsatzgrenze nach § 19: S-01.
- Sicherung je Firma: K-19. Daten einer Firma löschen oder exportieren: nicht vorgesehen (Aufbewahrung).

## Fertig, wenn

- [x] Domain-Tests `SlugTests`, `IbanTests` (gültige und falsche Prüfsumme, Leerzeichen, Kleinschreibung), `VatIdTests`,
      `SenderLineTests` sind grün.
- [x] `CompanyTests.A_company_keeps_its_master_data_and_a_stale_revision_is_a_conflict`.
- [x] `CompanyTests.A_slug_is_unique_and_made_from_the_name`, `…An_invalid_iban_is_refused_at_its_field`,
      `…There_is_always_at_most_one_default_bank_account`.
- [x] `CompanyTests.A_logo_is_recognised_by_its_bytes_and_a_script_in_an_svg_is_refused`.
- [x] `MemberTests.A_person_sees_only_their_companies_and_an_administrator_all`, `…The_resolver_refuses_a_company_the_person_is_no_member_of`,
      `…A_deactivated_company_is_not_offered_and_keeps_its_data`.
- [x] `ReaderTests.A_module_reads_the_company_of_the_actor_only`: `ICompanyReader` liefert nie die Stammdaten einer anderen Firma.
- [x] Seitentest: Stammdaten ändern, Bankverbindung anlegen, Logo hochladen, Firma wechseln (Cookie gesetzt, nächste Seite zeigt die
      andere Firma); ohne das Recht antworten die Seiten mit 403, `/Settings/Companies` einem Nicht-Verwalter ebenso. Die Seiten sind
      bei 390 px bedienbar.
- [x] `MemberTests.A_new_person_joins_the_only_company_with_the_default_role` und `…A_new_person_joins_nothing_when_there_are_several`.
- [x] Die Endpunkte aus `CompanyApi` sind über ihre Dienste getestet; `PUT company` mit alter `revision` ergibt `BizConflictException`.
- [x] `git grep -n "companyName"` findet auf `next` nichts; Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- **Entscheidung des Inhabers** (README, Entscheidung 4): mehrere Firmen in einer Installation. Der Plan rechnet mit „ja". Bei „nein"
  bliebe das Datenmodell gleich, nur die Verwaltung aller Firmen und der Wechsel würden ausgeblendet.
- **Reihenfolge mit K-16:** Die Gruppe `/api/apps/v1` mit Schlüsselprüfung baut K-16 und hängt dort alle Dateien unter
  `src/MatBiz.Web/Api/Kernel/` ein. Dieses Paket liefert `CompanyApi.Map` und testet die Dienste.
- **Reihenfolge mit K-03:** Bis es Konten gibt, ist in der laufenden App niemand angemeldet und die Seiten antworten mit 403. Die Tests
  arbeiten mit Akteuren der Fixture. K-03 verbindet Sitzung, Konto und `CompanyResolver`.
- **Logo und V-07 (entschieden):** Es gibt ein Logo je Firma, das dieses Paket hält; V-07 liest es über `ICompanyReader.LogoAsync()`
  und behält im Briefpapier nur Größe und Platz, ohne Logo-Spalten in `Stationery`.
- `Country` ist ein Code, kein Wort: Die Steuer-Engine (V-03) wählt daran das Länderprofil. Der Name des Landes für den Druck kommt aus
  dem Textkatalog.
- Steuernummer und USt-IdNr. sind beide freiwillig zu speichern; ob ein Beleg ohne sie ausgestellt werden darf, entscheidet der
  Belegkern (V-04). Diese Seite zeigt nur einen Hinweis, wenn beide fehlen.
- Stilllegen statt löschen: Zu einer Firma gehören Belege mit Aufbewahrungsfrist. `IsActive = false` nimmt sie aus der Auswahl; ihre
  Daten bleiben, und ein Verwalter kann sie wieder aktivieren.

### Umsetzung (22.12.2026)

- **Domain** (`MatBiz.Domain/Companies`, Paket 0.2.0): `Slug` (dazu `Numbered` für `-2`, `-3` …), `Iban` (`Normalize`, `IsValid`,
  `Format` in Vierergruppen), `Bic`, `SenderLine`, `LogoImage` (`Sniff`/`Inspect`: Art, Breite und Höhe aus den Bytes, SVG mit
  `<script`, `on…=`, `<foreignObject`, `<!ENTITY` oder `javascript:` abgelehnt, auch hinter den ersten 64 KB).
  **Abweichung:** `VatId` gab es schon (V-03, `MatBiz.Domain.Tax.VatId` mit `Normalize`); `LooksValid` (für `DE` genau neun
  Ziffern) steht dort statt in einer zweiten Klasse `Companies.VatId`, die Tests in `Tax/VatIdTests`.
- **Logo, Grenzen (R-02):** höchstens 4000 Pixel je Seite, auch für Bilder in einem SVG (`LogoImage.MaxSide`, `too_large`); ein Bild ohne
  lesbare Größe und jedes, das der Zeichner nicht lesen kann (`LetterFrame.CanDraw`), lehnt das Hochladen mit `not_an_image` ab.
  Ein Bild in einem SVG muss genau `data:image/png;base64,` oder `data:image/jpeg;base64,` (auch `jpg`) heißen, und ein SVG in UTF-16 wird nicht
  angenommen: Der Zeichner liest beides großzügiger als die Prüfung.
- **Die IBAN der Beispielfirma war falsch** (`DE12 2005 0550 1234 5678 90` hat keine gültige Prüfziffer): jetzt
  `DE34 2005 0550 1234 5678 90` in `DemoContext`, `DemoTests`, F-06 und dem Mockup 03.
- **Daten:** `Company` (`BizEntity`, `ISoftDeletable`, `ChangeLogCompanyId => Id`), `CompanyBankAccount`, `CompanyLogo`
  (`INotAudited`, eindeutig je Firma; ein entferntes Logo ist eine gelöschte Zeile, die das nächste wieder nimmt), `CompanyMember`
  (`BizEntity` ohne Firmenfilter, Änderungsprotokoll unter ihrer Firma); Konfigurationen in `src/MatBiz.Kernel/Companies/`, eine
  Migration `Companies` nach `AuditLog` (K-14). IBAN eindeutig je Firma über einen gefilterten Index (`UpdateState <> 0`), damit eine
  gelöschte IBAN wieder angelegt werden kann; „ein Standard“ hält der Dienst (ein Index darauf würde beim Wechsel des Standards in einem
  `SaveChanges` je nach Reihenfolge der Updates scheitern). Keine Fremdschlüssel auf `Company`.
- **`BizDbContext`:** Eine neue Firma bekam im Änderungsprotokoll und im Audit-Log `CompanyId = 0`: Der Schlüssel aus der Datenbank
  steht bis `AcceptAllChanges` nur im Eintrag, nicht in der Entität. `ChangeCompany` liest ihn dort (kleine Änderung, getestet in
  `CompanyTests.A_company_keeps_…`).
- **Dienste** (Kern, `MatBiz.Kernel.Companies`): `CompanyService` wie im Paket, dazu `IdOfAsync(appId)` (der Schlüssel für
  `BizActor.CompanyId`, Demo und Tests); `DeleteBankAccountAsync` nimmt optional die `revision`. Fehler als `BizException` mit Feld
  (`required`, `too_long`, `invalid`, `invalid_vat_id`, `invalid_iban`, `invalid_bic`, `taken`, `too_large`, `not_an_image`,
  `unsafe_svg`), `forbidden`, `not_found`, `no_company`. Ereignisse `kernel.company.created/changed/deactivated`
  (`CompanyEvents`, Nutzlast `CompanyEvent`) immer im Namen der betroffenen Firma (`RunAs`), auch wenn ein Verwalter aus einer anderen
  handelt; Bank und Logo melden `changed`. `ICompanySetupStep` laufen nach dem Commit, je Schritt in der neuen Firma.
  **Zusatz:** `ICompanyMemberStep` (`JoinedAsync(companyId, personId)`) für jede neue Mitgliedschaft (`SetMembersAsync`,
  `SetCompaniesAsync`, `JoinNewPersonAsync`): darüber gibt K-04 die Standardrolle. `ChoicesAsync(personId, isAdmin)` hat wie der
  Resolver den Schalter für Verwalter. `JoinNewPersonAsync` ändert nichts für eine Person, die schon irgendwo Mitglied ist.
- **Welche Firma gilt:** `RequestCompanyMiddleware` (Host) ruft je Anfrage `ICompanyResolvingHost.ResolveCompanyAsync`;
  `StandaloneBizHost` löst für seine Person mit dem Cookie `matbiz.company` auf (Nobody kostet keine Abfrage). Bis K-03 ist die Person
  immer Nobody; K-03 setzt nur die Person aus der Sitzung, die Firma kommt dann von selbst. Die Testtür (`TestBizHost`) löst für
  `TestActors.Member(personId, …)`/`Administrator()` (Akteure ohne feste Firma) über denselben Weg auf.
- **Seiten:** `/Company` (Allgemein mit Kontakt für die E-Rechnung, Währung, Sprache, Zeitzone), `/Company/Tax` (Hinweis, wenn
  Steuernummer und USt-IdNr. fehlen), `/Company/Bank` + `/Company/Bank/Edit`, `/Company/Logo` (Bild über `?handler=Image` mit eigener
  CSP `sandbox`), `POST /Company/Switch` (prüft wie der Resolver, Cookie `HttpOnly`, `SameSite=Lax`, ein Jahr; fremde `returnUrl`
  → `/`), `/Settings/Companies` (Suche, Filter aktiv/stillgelegt, Pager) und `/Settings/Companies/Edit` (Name, Kürzel, Anschrift,
  Stilllegen/Aktivieren). Ohne Firma 404, ohne Recht 403. Bei 390 px (dunkel) und 1360 px einmalig mit Playwrights Headless-Shell gegen
  die Test-App über Kestrel geprüft: kein waagrechtes Scrollen, alle Felder und Knöpfe im Bild; die Reiter scrollen bei 390 px.
  Menüeintrag und Firmenwahl in der Shell fehlen (K-11). Ein Durchlauf von Ende zu Ende fehlt, bis es eine Anmeldung gibt (K-03).
- **API:** `CompanyApi.Map` ist nicht eingehängt (K-16). Revision als `?revision=`; Fehler als Problem Details mit `code` (und
  `field`, bei 409 `currentRevision`): 403 `forbidden`, 404 `not_found`/`no_company`, 409 `conflict`, sonst 400. K-16 kann
  `CompanyApi.Run` durch seine gemeinsame Fehlerbehandlung ersetzen. Getestet über die Dienste, die Routen und einmal über HTTP
  (`IStartupFilter` wie bei K-14).
- **Demo:** `CompanyDemo` (Order 10) legt „Klangwerk HiFi GmbH“ mit Stammdaten, Kontakt, Steuernummer und Geschäftskonto an und setzt
  `DemoContext.CompanyId` (`company.klangwerk`). `BizFactory.CreateCompanyAsync(name, members…)` liefert `TestCompany(Id, AppId, Slug)`.
- `MatBiz.Contracts` 0.4.0 (`Companies/`, `KernelRights.CompanyManage`), `MatBiz.Domain` 0.2.0. `companyName` steht nur noch in
  Dokumenten, nicht im Code. Texte `company.de.json`/`company.en.json`, darunter `company.NoCompany.*` für die Hinweisseite von C-02.

