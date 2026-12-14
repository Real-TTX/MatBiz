<!-- Bericht eines Lese-Agenten vom 13.12.2026 (Grundlage des Plans; Stand der Repos an diesem Tag). -->

# MatBiz generations 1 and 2: analysis for the rebuild

Everything below was read from files and `git log` unless marked *(inferred)* or *(not checked)*. Nothing was built, run or modified.

## Generation 1: `Matbiz-old` (June–July 2026)

- **History:** 10 commits, 2026-06-04 to 2026-07-20, plus one security pin on 2026-10-23. The checkout is on `feature/sales-module`, 3 commits ahead of `main`; the Sales module was never merged.
- **Stack:** one project, `src/Matbiz.Web` (net10.0), Razor Pages + htmx 1.9.12 + Bootstrap (htmx and bootstrap-icons 1.11.3 from CDNs). ASP.NET Core Identity and EF Core 10.0.7, Npgsql 10.0.2, one `ApplicationDbContext`, 32 migrations.
- **Packages:** QuestPDF 2026.5.0, PDFsharp 6.2.4, ZUGFeRD-csharp 18.0.0, Markdig 1.2.0.
- **Size:** about 13.2k lines of C# without migrations, 92 `.cshtml`. No tests; `ci.yml` says "No test projects yet".
- **Deployment:** port 8040→8080, `postgres:17-alpine`, env `MATBIZ_PORT`, `MATBIZ_ADMIN_EMAIL/_PASSWORD`, `MATBIZ_SEED_SAMPLE_DATA`, `MATBIZ_IMAGE_TAG`.
- **Modules:** folders under `Modules/`, hard-coded in `ModuleRegistry.AllModules`.
  - Core, cannot be switched off: `Users`, `Customers`, `System`.
  - Optional: `Tasks`, `Wiki`, `Articles`, `Documents` (quotes, orders, invoices, credit notes with PDF and XRechnung), `Statistics`, `CustomMenu`, `Warehouse`, `Sales`.
  - `Accounting` is only `DatevExporter`.
  - The toggle is one global `ModuleSetting` row per key with a 60 s cache; no tenant concept seen.
- **Extension hooks (DI multi-registration):** `INavMenuProvider`, `IEntityActionProvider`, `IModuleSettingsProvider`, `IStatisticsProvider`, `IChannelAdapter`.
- **Other features:**
  - Admin impersonation (`ImpersonationClaimsTransformation`, red banner, `OnBehalfOfAdminId` audit).
  - Branding (app name, colours, light/dark logo).
  - Per-user dashboard widgets and per-list column configuration (`ListPreferences`).
  - Admin pages `NavLayout`, `NumberRanges`, `TaxRates`.
  - Dynamic contact groups with a rule builder, teams/departments, `.resx` localisation.

**playwright-worker**
- Separate Node container: express ^4.19.2, playwright 1.48.0, image `mcr.microsoft.com/playwright:v1.48.0-jammy`, port 9000.
- `POST /execute` with header `X-Worker-Secret`, actions `publish | republish | unpublish`, channels `Kleinanzeigen | AudioMarkt`. `GET /health`.
- The app (`PlaywrightWorkerClient`) sends portal username and password plus the listing and base64 images. The worker drives headless Chromium and persists `storageState` per channel and user in `STATE_DIR=/data/state`.
- `seed-login.js` does a one-off manual login for captcha/2FA.
- `SalesPublishWorker` (BackgroundService, 5-minute tick, batch 20) auto-republishes; the default is 20160 minutes.
- Status per its README: Kleinanzeigen selectors copied from an OSS bot, "not verified against a live session"; Audio-Markt is a scaffold with `TODO(live)`.
- `ShopifyChannelAdapter` (289 lines) is real; the HiFi-Forum adapter is a text assistant.

## Generation 2: `MatBiz` (October–December 2026)

- **History:** 74 commits on `dev`; `main` has only the first commit, so nothing was ever released. 47 commits fall on 17–18 October and 14 on 1 November; since then only MatUi, icon and screenshot upkeep.
- **Structure:** modular monolith `Web → Sdk → Core`, port 2501 (dev: pgAdmin 2502, Postgres 12501).
- **Module contract:** module = assembly with `IMatBizModule`, own schema, `ModuleDbContext` (audit columns, soft delete, `TenantId` filter, outbox).
  - Modules talk through events and read models, plus two SDK contracts (`IProductImages`, `IProductCatalog`).
  - Toggle is per tenant; `PlatformGuard` answers 404 when a module is off.
- **Platform:**
  - Own auth (PBKDF2, DB sessions, TOTP) with optional MatIdentity OIDC (`MATIDENTITY_AUTHORITY`, `_CLIENT_ID`, `_CLIENT_SECRET`, `_INTERNAL_URL`).
  - MatPlatform `/api` (`MAT_API_KEY`), REST `/api/v1` with OpenAPI.
  - Contract tests in `tests/contracts`; about 80 test attributes.
  - Plugins as ZIP in an `AssemblyLoadContext`, or remote.
  - Backup to NAS (SMBLibrary 1.5.7.1), OpenTelemetry, MatUi 0.13.1 copied into `wwwroot/ui`.
- **Modules in the build (13):** Crm, Products, Suppliers, Documents, Tasks, Notifications, Transfer, Sales, Purchasing, Stock, Invoicing, Reporting, Channels.
- **Parked on 2026-11-01** (`parked/`, about 5.9k lines): Accounting, Projects, Hr, Service, Production. They were built in October and removed from the build two weeks later.
- **Size:** about 41k lines of C#, 141 `.cshtml`.
- **Pivot to one customer** (Topas-Hifi, roadmap phase 4c):
  - New `channels` module with Shopify GraphQL and eBay Sell APIs.
  - Chrome MV3 `browser-extension/` replaces the Playwright bot: it fills the form and a human submits.
  - Adds § 25a margin scheme, single items with serial number, and DATEV EXTF 700.

## Ideas from generation 1 that got lost

- **E-invoicing and server-side PDF:** gen 1 had QuestPDF, `XRechnungGenerator` and `PdfXmlEmbedder` (ZUGFeRD). Gen 2 states "keine E-Rechnung … kein serverseitiges PDF" and prints as an HTML page.
- **Impersonation:** only a roadmap mention in gen 2.
- **Branding per installation:** no hits for app name, colour or logo upload in gen 2.
- **Personalisation:** no hits for the admin-editable sidebar (`NavLayout`), custom menu links and iframe tabs, or the per-user column chooser. Configurable dashboard widgets were not searched for in gen 2.
- **Wiki module:** no hits.
- **Admin UI for number ranges and tax rates:** no hits by name.
- **`IEntityActionProvider`:** a cheap way for one module to add buttons to another module's record page. Gen 2 has `IRecordLinks` but no equivalent seen *(not checked in depth)*.
- **Unattended auto-republish:** gen 2 deliberately swapped it for the extension (captcha, portal terms).
- **`.resx` localisation:** gen 2 is German only.
- **Dynamic rule-based groups, teams/departments:** *(not checked in gen 2)*.

## Lessons from two attempts

- **Breadth before depth, twice.** Gen 1 reached invoices, ZUGFeRD, DATEV and warehouse in three days. Gen 2 built 18 modules in two days, then called them "funktionierende Grundgerüste" and needed a "Vertiefung" phase (V5–V7 still partial).
- **Integrations were never proven against real systems.** Kleinanzeigen and Audio-Markt in gen 1, and Shopify, eBay and the extension in gen 2, are all marked built but unverified. The "Vor dem Echtbetrieb" checklist is still open.
- **Platform ambition outran the product.** Gen 2 has a plugin sandbox, remote plugins, webhooks, multi-tenancy and outbox replay, but no e-invoice, no PDF, no dunning, no purchase invoices and no tax reporting.
- **One customer's vertical reshaped the core.** HiFi channels and § 25a sit in the main roadmap, and five modules were parked for them. That is what "Branchen" editions should absorb instead.
- **Parked modules rot.** `parked/README.md` itself says they missed every platform change since.
- **Loose ends that never closed:** Mattiverse catalog entry (1.15), MatDesign registry (still blue `#1b6ec2`, port 8040), no MatCloud connection, no desktop client (no source hits for either).

## Implications for the MatBiz rebuild

- Keep gen 2's proven skeleton ideas: module = assembly + schema + declared rights, events and settings, per-tenant toggle with 404, OpenAPI contract tests, MatIdentity and MatPlatform. Combine them with gen 1's cheap UI hooks (`IEntityActionProvider`, nav layout, module settings page).
- Define core versus extended as data: a module manifest with `IsCore`, dependencies and edition presets. An industry edition is a preset of modules, lookups, custom fields and number ranges, not a fork. Trade/HiFi (channels, § 25a, single items) becomes the first edition pack.
- Put German compliance in the core from the first slice: gap-free numbers, immutable issued invoices, server-side PDF, ZUGFeRD/XRechnung, DATEV export, tax rates and number ranges with an admin UI.
- Plan vertical slices (contact → quote → order → delivery/stock → invoice → payment → DATEV), finished and e2e-tested, before adding the next module. Each agent task should be one slice of one module with a definition of done, including a real-system check for integrations.
- Do not build anything meant to be parked. Postpone third-party in-process plugins, the marketplace and licensing until the core is in use.
- Design the REST API as the contract for the Windows/macOS client from the start. Gen 2 is server-rendered Razor only, so nothing there can be reused for a desktop UI.
- Settle MatCloud early (app id in the contract, connection, backups); there is no prior code to lean on.
- Channels stay an extended module. Use official APIs where they exist and the human-in-the-loop extension elsewhere; do not send portal passwords to a headless bot.
- Bring back branding, impersonation and per-user list and dashboard preferences as platform features.

## Open questions

- Is the third build truly greenfield, or may gen 2's `MatBiz.Sdk` and platform core (auth, tenants, backup, custom fields) be carried over?
- Is any gen 2 instance in real use (Topas-Hifi) whose data must be migrated?
- Is the desktop client an online client of the server or offline-capable with sync? Do the new repo, the port (2501) and the accent (`#17b0a7`) stay?
- Are multi-tenancy and third-party plugins still requirements, or is one company per instance plus editions enough?
- Is own double-entry accounting in scope, or only tax handling plus DATEV handover (gen 2's last decision)?
