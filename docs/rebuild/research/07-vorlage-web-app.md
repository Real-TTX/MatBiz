<!-- Bericht eines Lese-Agenten vom 13.12.2026 (Grundlage des Plans; Stand der Repos an diesem Tag). -->

# Web-app template for the MatBiz rebuild — findings

**Method.** Read-only. I read CLAUDE.md, csproj, Program.cs, Dockerfile, compose, workflows and MatDesign docs. Several main folders lag `origin/dev`, so the newest state was read with `git show origin/dev:<path>`. MatDo's main folder is on `feature/polish` (pre-split); its current layout is on `origin/dev` and on disk in `C:/Users/Matthias/Desktop/Development/MatDo-module`. MatDesign's main folder is on `feature/matcloud` and lacks RAZOR.md, PRODUCT-MODULES.md, DOMAIN-PACKAGES.md, CLOUD.md and DESKTOP.md, which exist only on `origin/dev`. Nothing was built or run.

## 1. Candidates (origin/dev, 13.12.2026)

| | MatRoom | MatDo | MatPaper | MatBill | MatAi |
|---|---|---|---|---|---|
| TFM | net10.0 | net10.0 | net10.0 | net10.0 | net10.0 |
| UI | Razor Pages, ES modules, no build step | same, plus SSE live, Web Push, view transitions | Razor Pages | Razor Pages, document editor, QuestPDF | Razor Pages |
| Projects | `MatRoom` | `MatDo.Domain`, `MatDo.Web` (RCL), `MatDo` (shell), `MatDo.CloudModule` | `MatPaper` | `MatBill.Domain`, `MatBill.Core`, `MatBill` | `MatAi.Core`, `MatAi.Web` |
| MatUi (copied) | 0.14.0 | 0.15.0 | 0.13.1 | 0.13.1 (`wwwroot/ui`) | 0.13.1 |
| MatPlatform (copied) | 2.6.0 | 2.6.0 | 2.7.0 | 2.7.0 (MatCloudConnection only, per APPS.md) | 2.6.0 |
| DB | PostgreSQL 17 | PostgreSQL 17, schema `matdo` plus shell `public` | PostgreSQL | PostgreSQL 17, config JSON in `/data/config/app.json` | SQLite |
| Tests | xunit with PG via `MATROOM_TEST_DB` | xunit Domain/Product/Platform/CloudModule, `tests/e2e/run.mjs` | xunit | xunit Core/Integration/Web, `tests/e2e/flow.js` | xunit, e2e, real |
| Port | 7081 | 6006 | 8080 | 2505 | 2310 |

- **No Blazor, htmx or SignalR** in MatBill, MatRoom, MatAi or MatPaper (grep of each Program.cs); MatDo's live channel is SSE.
- **MatUi and MatPlatform are copied files, not NuGet references**, in all five.
- Current MatDesign versions: MatUi **0.18.1**, now also a NuGet package `MatUi` on GitHub Packages with Razor helpers (docs/RAZOR.md); MatPlatform **2.7.0**, still copy-only (`IsPackable=false`, `tools/matplatform-copy.js`).
- Existing MatBiz: port 2501, MatPlatform v1 1.1.0, MatUi 0.13.1.

## 2. Recommended template: MatDo (origin/dev) for structure, MatBill for ERP content

**Layout** (MatDesign `docs/PRODUCT-MODULES.md` §1/1a and `docs/DOMAIN-PACKAGES.md`):

```
src/MatBiz.Domain       pure, AOT/trimmable NuGet (math, number ranges, records); shared with desktop
src/MatBiz.Web          Razor class library: Data/, Services/, Pages/, Api/, Hosting/IBizHost, Resources/Texts, wwwroot
src/MatBiz              shell: Program, accounts/sessions, MatPlatform/ copy, Platform/, _Layout, PWA
src/MatBiz.CloudModule  adapter against MatCloud.Modules (PrivateAssets=all)
tests/  MatBiz.Domain.Tests, MatBiz.Tests (Product/, Platform/), MatBiz.CloudModule.Tests, e2e/run.mjs
```

**Conventions to copy:**
- Root files: `Directory.Build.props` (Channel/BuildNumber/BuildDate versioning), `global.json` (SDK 10.0.100), `.slnx`.
- Three compose files without `${}` placeholders, fixed subnet, `postgres:17`.
- Dockerfile: `--healthcheck` flag, `/data` volume, `USER $APP_UID`.
- CI `build.yml`: postgres service, multi-arch GHCR image; plus `domain.yml` and `module.yml`.
- Tables PascalCase singular, `Id` bigint, audit columns, `UpdateState` soft delete, `Token` uuid; migrations applied at start-up.
- Texts in `Resources/Texts/*.json` (en+de), enforced by `TextCatalogTests`.
- CSP without inline script or style; `data-look="airy"`.
- CRUD is a list page (toolbar, table, pager, actions) plus a separate edit page.
- Test account `admin@example.com`; Playwright only through `__launchTarget()` (headless shell).

**Best examples:**
- Shell layout: `MatDo-module/src/MatDo/Pages/Shared/_Layout.cshtml` and `_Menu.cshtml`; product layout `src/MatDo.Web/Pages/Shared/_MatDoLayout.cshtml`.
- Composition root: `src/MatDo/Program.cs` (cookie auth with DB sessions, `AddMatIdentitySignIn`, `AppTokenHandler` scheme, rate limits, `MapMatPlatform`).
- Host seam: `src/MatDo.Web/Hosting/IDoHost.cs` (`DoActor`, `BasePath`, `Layout`, `ConnectionString`, `Clock`).
- List page: `MatBill/src/MatBill/Pages/Customers/Index.cshtml(.cs)` (`ListSpec<T>`, `ListBuilder.RunAsync`, `TableModel`); thin variant `MatRoom/src/MatRoom/Pages/Projects/Index.cshtml.cs`, which calls `ProjectService.ListAsync`.
- Edit page: `MatDo.Web/Pages/Labels/Edit.cshtml` (`<md-field>`, `<md-buttons>`); with tabs `MatBill/src/MatBill/Pages/Customers/Edit.cshtml`.
- Document editor: `MatBill/src/MatBill/Pages/Shared/_DocumentEditor.cshtml`, `_DocumentLine.cshtml`, `_DocumentView.cshtml`.
- API: `MatBill/src/MatBill/Api/AppApi.cs`, `InvoiceRequestApi.cs`; `MatDo.Web/Api/AppsApi.cs`.
- Business layer: `MatBill/src/MatBill/Services/InvoiceService.cs`, `NumberService.cs`; `MatRoom/src/MatRoom/Services/Projects/ProjectAccess.cs` (`Outcome<T>`).
- DbContext: `MatDo.Web/Data/MatDoDb.cs`; `MatBill/src/MatBill/Data/MbDbContext.cs`.
- Tests: `MatDo/tests/MatDo.Tests/Product/ArchitectureTests.cs`, `Platform/MatDoFactory.cs`; `MatBill/tests/MatBill.Tests/Integration/AppApiTests.cs`, `DeviceSignInTests.cs`.

**Caveat (verified):** both `MatBill/Pages/Customers/Index.cshtml.cs` and `MatDo.Web/Pages/Labels/Index.cshtml.cs` query the DbContext in the page model. Only MatRoom keeps pages strictly on the business layer. The rebuild should follow MatRoom here and enforce it with an architecture test.

**PWA:** `sw.js` plus `manifest.webmanifest` in the shell. MatBill keeps pages network-first with an offline copy; MatDo caches statics only and queues offline captures.

## 3. API for native clients and sign-in

- **Three surfaces per app:**
  - platform contract `/api`, `/api/health|state|configure|actions|connections` (MatPlatform, `MAT_API_KEY` or a MatIdentity token);
  - browser API behind cookie plus antiforgery (`/api/app/*` in MatDo, `/live/*` in MatRoom);
  - client API with bearer tokens.
- **Client API prefixes differ:** MatDo `/api/apps/v1` (`docs/APP-API.md`, token `mdo_…`), MatBill `/api/app/v1` (`docs/APP-API.md`, key `mbk_…`, right `ApiClient.CanUseApp`), MatPaper `/api/v1` (`mp_…`, OpenAPI, MCP at `/mcp`).
- **Device sign-in (same in all three):** `POST device/start` returns `{deviceCode, userCode, verificationUrl, interval, expiresIn}`; the person confirms in the browser; `POST device/poll` returns 428 `authorization_pending`, then 200 with the token; only SHA-256 hashes are stored.
  - Server files: `MatDo/src/MatDo/Api/DeviceSignInApi.cs`, `Services/Apps/AppDeviceService.cs`; `MatBill/src/MatBill/Api/AppApi.cs`, `Services/AppSignInService.cs`; `MatPaper/src/MatPaper/Api/DeviceSignInService.cs`.
  - Client files: `ThixBill/src/ThixBill.Core/Sources/MatBillClient.cs`, `ThixDo/src/MatDo.Core/Sources/MatDoClient.cs`, `MatKit/Sources/MatKit/DeviceSignIn.swift`.
- **Sync pattern (MatBill):** records carry `AppId` uuid (`IAppRecord`), revision is `UpdateDate.Ticks`, `GET /changes?since=`, PUT with a stale revision answers 409 plus `current`, and `GET /Open/{kind}/{appId}` deep-links into the web app.
- **Web sign-in:** local e-mail accounts plus optional OIDC through `MATIDENTITY_AUTHORITY`, `_CLIENT_ID`, `_CLIENT_SECRET`, `_INTERNAL_URL`; local form at `?local=1`; back-channel logout; `MatIdentityPendingLink`. Other variables: `MAT_PUBLIC_URL`, `MAT_FRAME_ANCESTORS`.
- **MatCloud:** `MatPlatform/MatCloudConnection.cs` (2.7.0; one account, browser code, mail and backups; app id is one line in `CloudApps`) with the page `MatBill/src/MatBill/Pages/Admin/MatCloud.cshtml.cs`. Pages inside MatCloud come through the CloudModule adapter.
- **Planned, still open** (`Matthix.Apps/docs/LOGIN.md` step 4): MatPlatform 3.0 with `MatAccounts` (login, setup, TOTP) and `MatDeviceSignIn` at `/api/apps/v1/device/*`, plus a `MatDeviceClient` in MatDesktop.

## 4. Existing "switchable modules" or "editions"

- None of the five has module toggles or editions. The closest pieces:
  - capability lists for clients: `features: [...]` in MatDo's `GET me` (`AppSyncService.Features`), and a `Features` record in MatPaper `Api/ApiModels.cs`;
  - a mode switch: `CompanyConfig.SmallBusiness` in MatBill, which hides tax columns everywhere;
  - per-client rights: `ApiClient.CanCreate/CanRead/CanIssue/CanUseApp`;
  - optional capabilities: MatPlatform consumes `identity.oidc`, `mail.smtp`, `ai.openai`, and the app runs without them.
- MatCloud: `ICloudModule` and `InstalledModules`, compiled in by version, never loaded at run time; an administrator switches a whole app off (403).
- The existing MatBiz already has a module system (from its CLAUDE.md, not audited): `IMatBizModule` where id = Razor area = `/api/v1/{id}` = rights prefix, one schema and `ModuleDbContext` per module, `ModuleRegistry`, `PlatformGuard` answering 404 for a disabled module, and plugins via `/data/plugins/enabled.json`.

## 5. ERP needs beyond the template

**MatUi already has (0.18.1):**
- Navigation: submenus (SHELL-13), menu switcher with groups (SHELL-15, `data-nav-set`, `data-nav-group`), header search with `data-search-url` (SHELL-20; explicitly not a command palette), app menus (`MatUi.appMenu`).
- Tables and lists: `mat-table--compact|zebra|bordered`, `mat-table__sort`, `mat-table__select`, bulk bar (`data-bulk-bar`), `data-table-scroll`, `mat-tree`, `mat-tabs`.
- Forms and widgets: pickers with `suggest-url` and `create-url`, `mat-wizard`, `mat-stats`, `mat-kv`, `mat-timeline`, `mat-schedule`, `data-shortcut`, `data-show-if`, `data-reorder`.
- Density: `data-density="compact"`.

**Missing in MatUi (grep):**
- An editable or keyboard-navigated data grid (inline cell edit, column chooser, resize, frozen columns, virtual scroll).
- Any `@media print` rule.
- Master-detail or split view.
- Charts: none in the CSS; my memory notes say they were decided for MatUi, which I did not verify.

**App-level solutions to reuse:**
- MatBill's WYSIWYG paper editor plus `InvoicePdf` (QuestPDF 2025.*, PDF/A-3 with ZUGFeRD-csharp 18.0.1, `RenderImages` previews, DIN 5008).
- `Lookup.cs` remote pickers.
- `NumberService` with gap-free ranges.

**Desktop:** MatDesktop (Avalonia 11.3.22, copied; `docs/DESKTOP.md` names 0.5.2) offers `MatWindow` and a ribbon (DESK-11), but no data grid theme was verified.

## Implications for the MatBiz rebuild

- Use MatDo's four-project split from day one. Make each ERP module a folder or RCL with its own schema, and generalise `IDoHost` into one `IBizHost` plus a module registry.
- Take MatUi as the NuGet package (0.18.1, `UiAssets`, `<mat-field>`, `_MatToolbar`) instead of copying per-app tag helpers; MatCloud is the only app doing this so far. Copy MatPlatform 2.7.0.
- Put invoice math, tax, number ranges and stock rules into `MatBiz.Domain`, shared with the desktop client (repo `MatBizDesktop` per NAMING.md). Check reuse of `MatBill.Domain` 1.0.0.
- Enforce "no DbContext in pages" and module isolation with architecture tests, as in `ArchitectureTests.cs`.
- Give every record `AppId` uuid, a revision and a change feed from the start, so desktop sync needs no retrofit.
- Module switches must gate all of: menu, pages (404), API segment, rights, platform tiles, and the `features` list in `GET me`.
- A dense grid with keyboard editing and print CSS belongs in MatUi (MatDesign PR), not in MatBiz's `app.css`.
- Set `data-density="compact"`; use switcher menus per area (Sales, Purchasing, Stock, Finance, Admin).
- For CI and e2e, copy MatDo's `build.yml` and `tests/e2e/run.mjs`.

## Open questions

1. Client API prefix: APPS.md says new apps follow MatBill (`/api/app/v1/device/*`), while LOGIN.md plans `/api/apps/v1/device/*`. Which one?
2. Wait for MatPlatform 3.0 (`MatAccounts`, `MatDeviceSignIn`), or build local accounts and TOTP once more?
3. PRODUCT-MODULES.md is headed "not yet decided", while MatCloud `docs/MODULES.md` says decided 12.12. Should MatBiz ship a MatCloud module, or only use `MatCloudConnection` (mail, backups)?
4. Relationship to MatBill: reuse or absorb its invoice code and domain, or keep two products?
5. Accent and port: AppRegistry has `#1b6ec2`, the Matthix.Apps inventory has `#17b0a7`. Keep 2501 or take a new port and repo name?
6. Multi-tenant (the existing MatBiz has Mandanten) or one company per instance, as in MatBill?
