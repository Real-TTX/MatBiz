<!-- Bericht eines Lese-Agenten vom 13.12.2026 (Grundlage des Plans; Stand der Repos an diesem Tag). -->

# MatBiz as built (C:/Users/Matthias/Desktop/Development/MatBiz, branch `dev`, HEAD bb05a78)

Read-only analysis. "Verified" means I read the file; "inferred" is marked. Nothing was built or run.

## 1. Architecture (verified)
- **Stack:** modular monolith on .NET 10 (`global.json` 10.0.100), ASP.NET Core Razor Pages + Minimal APIs, EF Core 10 / Npgsql 10.*, PostgreSQL 17. One container on port **2501** (dev: pgAdmin 2502, Postgres 12501), image `ghcr.io/real-ttx/matbiz`.
- **Dependencies:** `Web → Sdk → Core`, `Modules/* → Sdk`, `plugins/* → Sdk`.
- **`src/MatBiz.Core`** (365 LOC): TOTP, PBKDF2 hasher, SemVer.
- **`src/MatBiz.Sdk`** (Razor class library, ~3.2k LOC): `IMatBizModule`/`ModuleBuilder` (`Modules/Module.cs`), `ModuleDbContext` (`Data/ModuleDbContext.cs`), platform contracts (`Contracts/*.cs`), events (`Events/Events.cs`), UI kit (`Ui/*.cs`, `Pages/Shared/_Table|_Toolbar|_Pager`).
- **`src/MatBiz.Web`** (~16.5k LOC): host and platform core.
  - `Platform/ModuleRegistry.cs`, `PlatformMiddleware.cs` (`UsePlatformGuard`), `Events.cs` (outbox `EventDispatcher`, `WebhookSender`, `EventReplay`), `Plugins.cs`, `SettingsService.cs`, `CustomFields.cs`, `ApiKeys.cs`.
  - `Services/Auth`, `Services/Backup` (binary COPY archive, SMB via SMBLibrary 1.5.7.1), 51 admin/account pages, `MatPlatform/` (copy of MatPlatform 1.1.0).
- **Data:** one schema, one `DbContext` and one migration history per module; no foreign keys across schemas. Shared-schema tenancy via `TenantId` query filter plus a write guard. Soft delete via `UpdateState`; audit columns and audit sink applied in `SaveChangesAsync`.
- **Config:** JSON in `/data/config/app.json` and `/data/config/modules/<id>.json`.
- **Env vars:** `MATBIZ_DATA`, `MATBIZ_PORT`, `MATBIZ__Database__*`, `MAT_API_KEY`, `MATIDENTITY_AUTHORITY|CLIENT_ID|CLIENT_SECRET|INTERNAL_URL`, `OTEL_EXPORTER_OTLP_ENDPOINT`.

## 2. Module contract (verified)
- **Identity:** `Id` is at once the Razor area, the API segment `/api/v1/{id}` and the prefix of rights and events. Also `Name`, `Description`, `Version`, `Icon`, `DependsOn`.
- **`Describe(ModuleBuilder)` declares:** `Permission` (with default roles), `Event<TPayload>(type, version)`, `Setting(SettingDefinition)` (types Text/Number/Bool/Select/Secret, `ShowIf`, scope Global/Tenant), `Menu`, `Database<TContext>(schema)`, `DashboardTile<T>`, `Search<T>`, `Share<T>`, `RecordPage`, `Lookup`, `CustomFields`, `On<THandler>(eventType)`.
- **Also:** `ConfigureServices` and `MapApi`.
- **Discovery:** `MatBiz.Modules.*.dll` next to the app, plus enabled assembly plugins from `/data/plugins/enabled.json`.
- **On/off per tenant:** table `platform.ModuleState(TenantId, ModuleId, IsEnabled)`, default on, cached in `ModuleRegistry._states`. `ModuleEndpointMetadata` on every page and endpoint makes `UsePlatformGuard` answer 404 when off; the menu hides. Schemas are always migrated; data stays.
- **Dependencies:** `SetEnabledAsync` enforces `DependsOn` in both directions, but **no built-in module declares `DependsOn`** (only the sample plugin does). Real coupling is implicit:
  - Event-fed read models (`CustomerRef`, `ProductRef`, `OrderRef` per module), refilled via `IEventReplay` ("einlesen" button).
  - A few synchronous SDK contracts: `IProductCatalog`, `IProductImages`, `IProductStock`, `IProductChannels` (`Sdk/Contracts/Media.cs`).
  - Cross-module setting reads, e.g. Invoicing reads `settings.Get("products","currency")`.
- **Missing concepts:** no core vs extended tier, no edition, no licence. `Tenant` has only Name/Slug/Description.

## 3. Frontend (verified)
- **Server-rendered Razor Pages only:** 96 page models, full-page POST/redirect.
- **MatUi 0.13.1**, look `airy`, copied into `src/MatBiz.Web/wwwroot/ui` (matui.js 8.6k lines), plus 151 lines of own `js/app.js`. CSP `default-src 'self'`.
- **Lists:** `ListBuilder.RunAsync(IQueryable<T>, Request, ListSpec<T>)` feeds `_Toolbar`/`_Table`/`_Pager`.
- **Forms:** tag helpers `mb-input|select|picker|switch|card|tabs|buttons`.
- **Document lines:** added and removed one POST at a time on the Details page; no inline grid.
- **Print:** an HTML page ("Drucken / als PDF speichern"); no server-side PDF.
- **No** Blazor, SPA, PWA or desktop code.

## 4. REST API and auth
- **Shape:** `/api/v1/{module}`, 92 paths in `tests/contracts/openapi-v1.json`, OpenAPI at `/openapi/v1.json`, RFC 7807 errors, offset paging (`page`, `pageSize`).
- **Auth:** session cookie (needs the antiforgery header), or a tenant-bound API key `mbk_…` (`Authorization: Bearer` / `X-MatBiz-Key`) with an explicit rights list. MatIdentity OIDC exists for the browser only.
- **Not enough for a pure-API desktop client:**
  - No per-user token flow (device or PKCE), so a client could only use a shared tenant key.
  - No admin API (users, tenants, module switch, settings, custom-field definitions, backup).
  - Module APIs are partial. Invoicing has 7 endpoints: no head update, no draft delete, no line removal, no print/PDF, no DATEV.
  - No delta sync (`updatedSince`), no ETag or row version, no idempotency keys.
- **Offline:** none.

## 5. Size
- **Projects:** 17 in `MatBiz.slnx` (Core, Sdk, Web, 13 modules, sample plugin, tests), plus 5 parked modules.
- **LOC (.cs + .cshtml, without migrations):** active modules ~27.9k, parked ~6.6k, whole product ~55k.

| Module | LOC | | Module | LOC |
|---|---|---|---|---|
| Products | 4.4k | | Suppliers | 1.9k |
| Channels | 4.1k | | Tasks | 1.8k |
| Crm | 3.5k | | Stock | 1.6k |
| Sales | 2.4k | | Documents | 1.4k |
| Invoicing | 2.3k | | Transfer | 1.1k |
| Purchasing | 2.1k | | Notifications | 0.7k |
| | | | Reporting | 0.5k |

- **Tests:** `tests/MatBiz.Tests`, xunit 2.9.3, ~4.5k LOC, 80 `[Fact]`/`[Theory]` attributes.
  - Unit tests in `Core/` and `Platform/`.
  - Integration tests through `WebApplicationFactory` against real Postgres (`MATBIZ_TEST_DB`, skipped without it).
  - Contract tests for OpenAPI and the event catalogue (`tests/contracts`).
  - Playwright `tests/e2e/flow.js`.
- **CI:** `.github/workflows/build.yml` (build, test, multi-arch image).

## 6. Worth carrying over
- **`ModuleDbContext` conventions:** tenant filter and guard, soft delete, audit, transactional outbox `Publish` — `src/MatBiz.Sdk/Data/ModuleDbContext.cs`.
- **Outbox dispatcher, HMAC webhooks, replay:** `src/MatBiz.Web/Platform/Events.cs`. Idempotent read-model handler pattern: `Modules/*/Services/*Catalog.cs`.
- **Invoice rules:** number only on issue and gapless via `NumberSequence` upsert, immutable after issue, cancel by credit note, partial payments, overdue, snapshot of customer and lines — `Modules/MatBiz.Modules.Invoicing/Services/InvoicingService.cs`.
- **VAT grouping, rounded once per rate:** `VatGroups` in `InvoicingService.cs` and `SalesService.cs`.
- **DATEV EXTF 700 Buchungsstapel:** `Invoicing/Services/DatevExport.cs`, with `tests/MatBiz.Tests/Platform/DatevExportTests.cs`.
- **Stock:** immutable journal plus atomic level (`INSERT … ON CONFLICT … RETURNING`), reservations, each event booked once — `Stock/Services/StockService.cs`, `StockBooker.cs`.
- **Pricing tiers:** `Products/Services/Pricing.cs`. Retail fields (condition, serial, unique item, §25a): `Products/Data/ProductsDbContext.cs`.
- **Declared settings, lookups, custom fields (jsonb):** `Sdk/Contracts/Contracts.cs`, `Fields.cs`, `Web/Platform/CustomFields.cs`.
- **CSV import/export contracts:** `Sdk/Contracts/Transfer.cs`.
- **Backup:** `Web/Services/Backup/*`.
- **Contract tests:** `tests/MatBiz.Tests/Contracts/ContractTests.cs`.
- **Channels adapters (Shopify/eBay) and `browser-extension/`:** useful as a retail edition.
- **Quote → order → invoice flow:** `Sales/Services/SalesService.cs`.

## 7. Weak against the new goals
- **Three-layer rule is broken.**
  - 29 of 96 page models inject a `DbContext` (24 in `MatBiz.Web`, 5 in modules).
  - Services expose `IQueryable<Entity>` (`InvoicingService.Query()`, `StockService.Rows()`), and pages and API files build EF queries (`EF.Functions.ILike`).
  - Entities, context and migrations live in the module assembly beside the pages; there is no separate Models project.
  - UI types leak into business code: services use `MatBiz.Sdk.Ui.Fmt`, and the SDK itself is a Razor class library.
- **UI is tied to the server.** Razor tag helpers are not reusable by a desktop client, and documents have no fast keyboard line grid.
- **No client story:** API gaps as in section 4, and no shared DTO/client package.
- **Modularity is flat:** no core/extended tiers, no editions or presets, dependencies undeclared.
- **Duplication:** `NumberSequence`, the VAT rate list, company master data (`companyName` and others) and the read models are repeated in Sales, Invoicing, Purchasing and more.
- **No MatCloud connection** (grep finds none; no `MatCloudConnection`). MatPlatform is a 1.1.0 copy, while memory notes say 2.7.0 exists elsewhere (not verified here).
- **Functional gaps (per ARCHITECTURE.md §4):** no PDF, e-invoice, partial or advance invoices, dunning, incoming invoices, batches, or mail dispatch.
- **Bookkeeping is parked** (`parked/Modules/MatBiz.Modules.Accounting`).

## 8. Tax as built (verified)
- **Rates:** hard-coded `[19, 7, 0]`, three times (Products, Sales, Invoicing). No tax table, no validity dates, no country.
- **Calculation:** net-based lines; VAT per rate group, rounded once.
- **§25a:** flag `MarginScheme` runs from product to sales line to invoice line. The line rate is forced to 0 and the price is the final price; the print shows "§ 25a" plus the legal note; DATEV posts to account `datev.revenueMargin` (default 8200). No margin or margin-VAT calculation was found.
- **Not present:** reverse charge (§13b), intra-EU supply, OSS, Kleinunternehmer (§19), XRechnung/ZUGFeRD, tax keys (BU-Schlüssel left empty), Skonto. `CustomerVatId` is stored and printed only.

## Implications for the MatBiz rebuild
- Split each module into `Models` (entities + DTOs), `Business` (services returning DTOs, never `IQueryable`) and frontend. The API and both UIs then call the same service layer.
- Make the API the only door: complete CRUD and actions per module, a per-user token flow via MatIdentity, an admin API, delta sync with row versions, and a generated client package for Windows and macOS.
- Extend the module manifest with `Tier` (core/extended), an explicit `DependsOn`/`Requires` capability list, and `Editions` presets (modules, lookups, custom fields, number formats per Branche). Keep the per-tenant `ModuleState` + guard mechanism.
- Move the shared duplicates into core services: number sequences, tax engine (rates with validity, tax cases: standard, §25a, §13b, intra-EU, §19), company master data, document rendering (PDF + ZUGFeRD/XRechnung).
- Keep the outbox, read-model, contract-test and `ModuleDbContext` conventions; they are the strongest part.
- Port the domain rules listed in section 6 with their tests rather than rewriting them.
- Decide the client UI technology before the mockups; today's tag-helper kit does not transfer.
- Treat Channels, DATEV and the retail fields as the first industry edition ("Handel"); the parked modules are seeds for further editions.

## Open questions
- **Desktop clients:** online-only API clients, or offline-capable with a local store and sync? This drives the IDs (bigint vs. GUID) and the conflict model.
- **Client technology:** Avalonia like the Thix apps, or a web shell — and does the web UI stay Razor Pages?
- **MatCloud's role:** sign-in/licence/backup only, or does it host tenants and data sync?
- **Existing data:** migrate current MatBiz data (Topas-Hifi case) or start clean?
- **Bookkeeping:** stay out of scope (DATEV export only) or return as an extended module?
