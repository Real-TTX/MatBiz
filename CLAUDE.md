# MatBiz: notes for working in this repository

## What this is

MatBiz is a modular ERP (server with web UI, client for Windows and macOS, connectable to MatCloud), rebuilt from scratch on branch
`next`. Binding: `docs/rebuild/ARCHITECTURE.md` (decisions) and `docs/rebuild/PLAN.md` (work packages). User-facing texts live in the
text catalogue in German and English; code and comments English, docs German.

## Working a package

- `node docs/rebuild/plan.mjs` shows what can start now; `--check` validates the whole plan.
- One package per branch `wp/<id>-<short-name>`, in its own worktree off `next`. Do only what the package file
  (`docs/rebuild/packages/<id>-*.md`) lists under "Umfang"; everything under "Nicht im Umfang" belongs to another package.
- Keep `status:` in the head of the package file current (`offen`, `in-arbeit`, `blockiert`, `fertig`).

## Generation 2

The previous MatBiz lives on branch `gen2` (tag `gen2-final`). Read it with `git show gen2:<path>` or
`git worktree add ../MatBiz-gen2 gen2`. Never build or ship from there; take files over only where a package names them.

## Layers

- `MatBiz.Domain`: pure rules without dependencies (document maths, tax cases, number patterns, pricing, stock rules).
- `MatBiz.Contracts`: DTOs, names of modules/rights/features, events, read contracts between modules, the API client.
- `MatBiz.Kernel`: module SDK and core services (IBizModule, BizDbContext, IBizHost, number ranges, settings, custom fields).
- `MatBiz.<Module>`: per module `Models/`, `Data/` (internal), `Business/` (public services, DTOs only).
- `MatBiz.Web`: Razor class library, `Areas/<Module>/Pages` and `Api/<Module>`; knows Business and Contracts only.
- `MatBiz`: host (Program, accounts, sessions, MatPlatform copy, connections, backup, PWA).

Pages and API call services only: no DbContext, no EF Core, no `IQueryable` outside a module's `Data/` and `Business/`.

The rules, enforced by `tests/MatBiz.Tests/Architecture` (each one a function in `ArchitectureRules.cs` that names the type or `path:line`);
an exception is a named entry in the list of that test, with a comment why:

- `MatBiz.Domain` references only `System.*` and pure domain packages (`MatBill.Domain`); `MatBiz.Contracts` only the domain.
- The kernel and the modules know no web: no ASP.NET Core but `Microsoft.AspNetCore.DataProtection.Abstractions`, no `MatBiz.Web`, no
  host, no `HttpContext`, `IHttpContextAccessor`, `HttpRequest` or `HttpResponse` in their code.
- `MatBiz.Web` and the host use no EF Core, no Npgsql and no type of a `*.Data` or `*.Models` namespace; the one exception is the
  host's own data (K-03: `MatBiz.Host.Data`, `MatBiz.Host.Accounts.Models` and the account services in `MatBiz.Host.Accounts`;
  K-19: `MatBiz.Host.Backup.Models` and the backup services in `MatBiz.Host.Backup`, which read and write every schema with Npgsql;
  K-16: `MatBiz.Host.Devices.Models` and `DeviceService` in `MatBiz.Host.Devices`).
- `InternalsVisibleTo` in the kernel and the modules names test projects only.
- No module references another module; the kernel references no module.
- A module has `Business/` and, when it has tables, `Models/` and `Data/`, and no pages (a module of documents only has no tables, V-06); every `Areas/<id>` and `Api/<id>` of `MatBiz.Web` belongs to a module
  and has `<id>.de.json` and `<id>.en.json`.
- DbContexts, migrations and entities are internal; services take and return no `IQueryable`, `Expression`, EF Core or data types.
- Services take `IBizHost` and what comes from MatBiz, `System.*`, `Microsoft.Extensions.*` or data protection, never the request.
- No `HttpContext` below the API and the pages: in `MatBiz.Web` and the host only the edge (`Api/`, `Pages/`, `Hosting/`, the host's
  `Platform/`, `Shell/`, `Accounts/Web/`, `Devices/Web/` …) meets the request; every endpoint under `/api/apps/v1/<id>` belongs to that module,
  every other one to `Api/Kernel` (K-16, `ClientApiRuleTests`).
- Page models take no DbContext; a page lives under `Pages/` or `Areas/<id>/Pages/`; no `style` attribute, no inline `<script>`.
- Every text exists in German and English with the same placeholders, in one file, its key starting with the file's name; every key the
  code uses (`L["…"]`, `Text.T`, `Text.In`, `"<file>.<Part>…"`) is in the catalogue; no umlaut or ß in a literal of `.cs` code.
- MatBiz starts without any platform variable (`MAT_*`, `MATIDENTITY_*`, `MATSMTP_*`) and on an empty data folder.

## Commands

- Build: `dotnet build MatBiz.slnx` (warnings are errors). MatBill.Domain and MatUi come from GitHub Packages: set `NUGET_AUTH_TOKEN` to a token
  with `read:packages` (`gh auth refresh -s read:packages`, then `gh auth token`) unless it is already in the NuGet cache.
- Test database: a throwaway `postgres:17` on another machine, never Docker Desktop on the development PC:
  `MATBIZ_TEST_SSH=<ssh host> MATBIZ_TEST_PORT=<port> scripts/test-db.sh up`, then `export "$(scripts/test-db.sh env)"` sets
  `MATBIZ_TEST_DB`; `scripts/test-db.sh down` removes it (PowerShell: `scripts/test-db.ps1`). Several runs share the container, each
  fixture and run takes a database of its own in it. No machine name, address or password goes into the repository.
- Tests: `dotnet test MatBiz.slnx` with `MATBIZ_TEST_DB` set; without it the `[DatabaseFact]` tests are skipped. Never two test runs at
  the same time. Server tests use `BizFactory` (`tests/MatBiz.Tests/Support`): `[Collection(AppCollection.Name)]`, `AsAsync(actor, …)`,
  `ClientAs(actor)` with `TestActors` (the test door beside the real sign-in; `CreateAccountAsync` and `LoginAsync(email)` for a real session), `Clock` (a `FakeTimeProvider`; no test reads the wall clock), `PageKit` for pages and JSON.
- End to end: `node tests/e2e/serve.mjs` (with `MATBIZ_TEST_DB`; once `cd tests/e2e && npm install`) starts the app natively on a free
  port with a database of its own, makes the demo data, runs every flow in 1360 px light and 390 px dark, then ends the process tree and
  drops the database. Against a running app: `node tests/e2e/run.mjs http://localhost:2501`. One flow only: `MATBIZ_E2E_ONLY=40-items`.
- The full suite of a package branch runs in the CI, not on the development PC: push `wp/…`, then `gh workflow run build.yml --ref wp/…`
  (tests, every flow, the image without a push). Locally: the build and the tests of what you changed (`--filter`), at low priority.
- Pictures: `node tests/e2e/shots.mjs http://localhost:2501 docs/images` (or `serve.mjs --shots docs/images`): every flow's `shots`,
  1360×900 and 390×844 at 2×, `data-look="airy"` checked.
- Demo data: `dotnet MatBiz.dll --demo` (or `dotnet run --project src/MatBiz -- --demo`) creates the database and runs every `IDemoData`
  for the sample company „Klangwerk HiFi GmbH" (`DemoContext.Klangwerk`), then exits; a normal start never makes demo data.
  A seeder never delivers events itself: demo data may be made beside a running app, only one process may deliver them, and the running app does.
- Every module brings its own end-to-end flow (`tests/e2e/flows/<nn>-<module>.mjs`, a default function and `shots`) and its own seeder
  (`IDemoData` through the module's public services, registered with `AddDemoData<T>()`); nobody edits `run.mjs` or a list for that.
  Playwright starts only its own headless shell, never Edge or Chrome: `launch()` in `tests/e2e/lib.mjs` stops when the shell is missing.
- Migrations (one schema and history per module, `BizMigrator` runs them at the start, the kernel first):
  `dotnet ef migrations add <Name> --project src/Modules/MatBiz.<Name> --startup-project src/Modules/MatBiz.<Name> --output-dir Data/Migrations`
  (the kernel: `src/MatBiz.Kernel` for both), then make the new migration class `internal`. Two kernel packages side by side: the one
  merged later makes its migration anew (`migrations remove`, then `add`), never merge `KernelDbContextModelSnapshot.cs` by hand.
- Run: `dotnet run --project src/MatBiz` with `MATBIZ__Database__Host=…` (and `__Port`, `__Username`, `__Password`); it creates the
  database when it is missing and listens on http://localhost:2501 (`/api/health`, `/sample` in Development).
- Container (owner's machine): `./scripts/redeploy.ps1` builds the image and starts the stack `local` (app 2501, pgAdmin 2502,
  PostgreSQL 12501).

A new module: folder `src/Modules/MatBiz.<Name>` with a public `<Name>Module : BizModule` (id from `ModuleIds`, manifest in `Describe`,
found at the start, switched per company; K-05), one line in `MatBiz.slnx`, pages under `src/MatBiz.Web/Areas/<id>/Pages`, API as an
`IModuleApi` under `src/MatBiz.Web/Api/<id>`, texts `<id>.Module.Name`/`.Description`, a flow `tests/e2e/flows/<nn>-<id>.mjs`, a seeder
`<Name>Demo : IDemoData`. Its menu comes from the manifest (`Menu(…)` in the module's `Area`, `Create(…)` for "New", counts as
`services.AddMenuBadge<T>()`; K-11); the frame (`src/MatBiz/Pages/Shared/_Layout.cshtml` with `ShellFactory`) draws it, nobody edits a menu. Its records
are found through `RecordType(…)` and `RecordSource<T>()` (search, `/Open/{type}/{id}`, reference fields, `IRecordLinks`; K-13); it adds tabs and
actions to records of other modules with `RecordTabs<T>()`/`RecordActions<T>()` (pages draw `_RecordTabs`, `_RecordActions`, `_RecordHead`)
and fields to lines of documents with `LineExtension<T>()`. Its tiles on "Heute" are `ITile`s declared with `Tile<T>()` (K-18: one query each, figures
for `TileContext.From`–`To`, values formatted and raw; template `MatBiz.Sample/Business/SampleTiles.cs`).
Its document types (V-04): `module.DocumentType(definition)` (or `DocumentType<THandler>`) in the manifest, states and transitions as data
(`DocumentFlow`), the API through `DocumentApi.MapDocumentType(group, typeId)` in its `IModuleApi`; documents are stored, numbered, issued and
chained by the kernel's `IDocuments`, never in the module's own schema (its extra tables refer to `DocumentAppId`). Its pages (V-05) inherit
`DocumentListPage`, `DocumentEditPage` (head), `DocumentLinePage` (one line) and `DocumentViewPage` (`src/MatBiz.Web/Documents`, template `Areas/sample/Pages/Notes`) and name only the
type; the type says its `PagePath`, the module registers the list with `services.AddDocumentList(typeId, href)`.
The real template beside the sample is `MatBiz.Sales` (V-06): `RecordType`, `HasSupplyDate`/`HasValidUntil`/`HasDueDate`, `SuccessorHandler`, `SummaryAsync`.
A type can be sent by mail and shared by a link (V-11) once its definition names a `MailTemplate` and the manifest declares it with
`DocumentMailTemplate(key, nameKey)`; the address of a link comes only from `KernelSettings.PublicUrlOf`, never from the request.
What the company buys (W-03, template `MatBiz.Purchasing`) says `Direction = TaxDirection.Input`: its prices come only from an `IPriceSource` with the same
`Direction`, never from the sales price. A field that belongs to one document alone is `OnlyThisDocument`, a copy starts without it.
An event that tells of records of another module names the right that guards them: `Event<T>(type, version, descriptionKey, right)`; without it whoever
may read the module's own kind of record reads them too. A letter that is no document (a dunning letter, V-10) is printed on the company's stationery
with `ILetterOutput.RenderAsync(LetterInput)`, never with a PDF of its own; template `DunningLetters` in `MatBiz.Payments`.
A paper of a partner (W-04, `IsReceived`) keeps the partner's amounts (`StatedAmount`): a difference is a check, never a correction, and what stands on the paper is
never overwritten by the item, the supplier or its terms (`ReceivedTerms`; only what MatBiz filled in itself may be replaced, `FilledBy`). A field with `Fixed` keeps
what the document was made with; a field whose list in `FieldChoicesAsync` is empty is not shown but kept. Invoices and their counter documents are one family for
amounts and cash discounts (`DiscountFamilyTests`). VAT ids are compared with `VatId.Same`/`VatId.Spellings`.
Files of others are read only through `IInvoiceFileReader` (a child process with limits, `--read-invoice`), never with a PDF or XML library in the server process; a
broken file becomes a draft, the original is only a download. Another way to recognise an invoice is an `IInvoiceRecognizer`, its result is never `Exact`.
Tax and prices: the day of a rate comes only from `SupplyDay.Of(date, from, to)`, the day a document counts for the tax only from `TaxDay` (S-01); a stored price is
turned between net and gross only with `ITaxProfiles.PriceRatesAsync(day)` (0 % for a small business). A setting of today never decides about a past period.
Accounts for the bookkeeping come only from `IDatevAccounts` (S-02); no account number stands in code outside `DatevCharts`, and each one there names its source and is `ToCheck`.
A file MatBiz makes itself is stored with `IFiles.SaveMadeAsync`; `SaveAsync` is for uploads.
A new field in `DocumentHashContent` is nullable and written only when it is there: documents from before keep their hash. A record that keeps its number takes it with
`INumbers.TakeAsync` and stores counter and period.
Modules that act together: documents made on a schedule use `IDocuments.TogetherAsync` (document, number and the module's rows in one transaction with `JoinAsync`; lock
the own row first, send mails after it; template `SubscriptionRunner`), and such a module asks `ModuleSwitchService.OnSinceAsync(id)` instead of relying on
`OnEnabledAsync` alone. A module that books in another module saves its own row first, books under that row's `AppId`, then ties both, and catches up on reversals in
`OnEnabledAsync` (template `MatchingService`, E-06). Whoever follows the stock reads `IStockJournal` from the place it kept, in the transaction of its own rows; the event
`stock.movement.booked` only wakes it. Whoever waits for a lock whose holder needs more connections gives its own back meanwhile (`JournalFollower`, E-02).
A line extension with many values uses `LineFieldType.Lines` (one per line), `Hint` and `Wide`; what a copy must not take along is dropped in `ILineExtension.ForCopy`.
A page of lines outside the document core inherits `DocumentLinePage` and overrides `LoadAsync`, `StoreAsync` and `DocumentHref`. A link to a document is `/Open/<type id>/<id>`.
Reports (W-05): figures come from a `FactSource`, `Measure.All` names the right, never a query into another module's tables. A chart is the partial
`~/Pages/Shared/_BizChart.cshtml` with a `BizChart`, never an own SVG. The total of a `mat-table` is the last row of its body, not a `tfoot` (phone).
Client sync: a setting that hides fields belongs in `IChangeRecords.View`; `ShowAnew` sends a record again without a new revision; when a record in the stream gains a
field, raise `Version` in `ChangeFeed`.
A list (K-12): a `ListSpec<T>` in the module's `Business/`, run with `ListRunner.RunAsync`; the service offers `ListAsync(ListRequest)` →
`PageResult<…Dto>` and `ListDefinitionAsync()` and registers `services.AddList(id, href, …)` (saved views); the page reads `ListRequests.Read`,
applies `SavedViewService.ApplyAsync` and draws `ListViews.Page` with `_BizViews`, `_MatToolbar`, `_BizTable` (or `_MatEmpty`) and `_MatPager`
(template: `Areas/sample/Pages/Index`); the API endpoint reads `ListRequests.Read(request, definition, pageSize: true)`.
CSV import and export (K-21): an `IImportTarget` (rows through the module's service, `ImportRows.RunAsync`) and an `IExportSource` (rows through
`ListRunner.AllAsync` with the list's request) in `Business/`, declared with `ImportTarget<T>()`/`ExportSource<T>()` in the manifest (template:
`sample`'s `NoteTransfer.cs`); the list page passes `ListExport.HrefAsync(transfers, type, state.Request)` to `ListViews.Page` for "Exportieren".
A connection to another app (C-04): an `IConnectionCard` registered with `services.AddConnectionCard<T>()`, its last check with `services.AddConnectionCheck("<id>")`
and `ConnectionChecks` (a text key, never a sentence of the other side); nobody edits the page `/Settings/Connections`. Its card (`ConnectionCardDto`, C-10) can
also have `Hint` (one short sentence that says what to do), `Rows`, `Strip` (days), `Size`, `CheckHere` ("Prüfen" on the card, for a connection without a page)
and `DisconnectHref` (the page that ends it, nothing ends on the card); a check keeps a short `Note` for its card, never a secret. What goes through MatCloud asks
`ICloudAccount`, never MatPlatform. A way for mail (`IMailTransport`) that takes none for a while throws `MailDeferredException` (no attempt is counted);
one that cannot say whether a mail went out sets `MayArriveUnheard` and fails it for good: such a mail is never sent again by itself (C-05).
A language model (C-06) is asked only through `IAiGateway`, never with an HTTP client of a module, and only for a person who asked: its answer is the text of a stranger
(`ModelText`, `InvoiceAnswer`), kept as a proposal and never saved into a record. A text field gets the button "Text vorschlagen" with the partial `_TextSuggestion` and
a handler `Suggest` (`TextSuggestions.AnswerAsync`); names, addresses and prices do not go along. The text of a PDF comes from `IInvoiceFileReader.TextAsync`. A menu
entry that depends on a feature says `MenuEntry.Feature`.
Mails of a record that may change while they wait have an `IMailCheck`: it is asked before every attempt, also one by hand.

A new industry (K-06): a file `src/MatBiz.Kernel/Editions/<id>.json` (format and check in `EditionRules`, test
`EditionFileTests.Every_edition_file_is_valid`) and its texts `editions.<id>.Name`/`.Text`; never an `if` in code. A package that owns a
section of it registers an `IEditionStep` (`services.AddEditionStep<T>()`). A company is made with its industry through
`CompanyCreationService.CreateAsync(input, editionId)` (K-22; empty = "own choice", every core module); `CompanyService.CreateAsync` alone
leaves every module off. Tests: `BizFactory.CreateCompanyAsync(name[, edition])`.

## Gotchas

- Write files with the editor tools, not heredocs: backslashes, `$`, backticks and apostrophes get mangled by the shell of the tool.
- A form whose page binds `Id` with `SupportsGet` needs a hidden `Id` field (an `asp-page-handler` action does not keep query values).
- A page with several handlers: its main form says `asp-page-handler=""` and keeps its record in the address with `asp-route-id` (and what else the page
  reads from it). Without the first "Speichern" can run the action before once more, without the second a sign-in in between leads to an empty page;
  the architecture tests check both.
- Every POST form carries its company in the antiforgery token (`FormCompanyGuard`): a page for the whole installation goes into `FormCompanyGuard.WithoutCompany`; a page
  with an optional file says when the file is missing after a change of company. NUL in query or form values is answered 400 (`NulGuard`).
- A form with an indexed list sends a value for every row. A feature is never the bare id of its module; a menu icon belongs to one entry only.
- A unique index on a table with soft delete needs `HasFilter("\"UpdateState\" <> 0")`.
- A flow of an extension module switches it on at `/Settings/Modules` first. A test never looks for a short group of digits in JSON or HTML that has random ids in it.
- `ILookups.LabelsAsync` has no order; a list people see takes `ValuesAsync`.
- `src/MatBiz.Web/_ViewImports.cshtml` (MatUi's helpers, the tag helpers, `L`) holds for every page there, the areas included: an area
  needs no copy. MatBiz.Web has no `_ViewStart`; every page says `Layout = "_BizLayout";` (inside the host's layout, `IBizHost.Layout`).
- A page for somebody without an account (V-11, `Pages/Share`): `Layout = Host.PublicLayout;`, `[AllowAnonymous]` with `[EnableRateLimiting(…)]`, and its
  name in `LibraryPageTests`. Whatever is not there answers the same 404.
- Shell: MatUi comes from its NuGet package (`/_content/MatUi/`, `UiAssets`), never as a copy; the accent is the one line in
  `src/MatBiz/wwwroot/css/app.css` and `AppPlatform.Accent`. The content security policy forbids inline script and inline style.
- `src/MatBiz/MatPlatform/` is a copy of MatDesign's MatPlatform (`tools/matplatform-copy.js` from a worktree of MatDesign `origin/dev`);
  never edit it, a test checks the hashes in `matplatform.version`. MatPlatform's tag helpers live in the host, so a page of MatBiz.Web
  draws them through a host partial (`<partial name="_Connections" />`).
- Page actions: a page's own buttons go into the section `TopActions`; the frame draws them beside the title (below it when both do not fit
  in one line: keep `PageSub` short), never in the header bar. An empty list offers its button itself, so `TopActions` stays empty then. Every flow
  fails when a header bar does not fit or buttons cover a title (`guardHeader`).
- Nobody types a code: countries, currencies and time zones are lists by name (`PlaceChoices` with `kind="picker"`, texts `places.*.json`). German
  says "du", the role is "Administrator"; every kind of record needs `search.Group.<type>`, every child `audit.Record.<type>` (`WordingTests`).
- Every public type of `MatBiz.Contracts` has a name of its own, whatever its namespace: the description of the API knows only the short name
  (`LayerTests`). After `MATBIZ_UPDATE_CONTRACTS=1` compare the written files with `next`: only additions are fine.
- A list with checkboxes uses `js/checks.js` (`data-check-group`, a sum with `data-check-sum`), never a script of its own. Buttons in a `mat-card__head`
  have no icon.
- `section` is a Razor keyword.
- `jsonb` columns cannot be searched with `Contains` in LINQ.
- Data: entities derive from `CompanyEntity` (or `BizEntity`); `BizDbContext` fills `AppId`, `Revision`, company and audit columns, and
  writes change log, outbox and audit in the transaction of the save. Never switch the query filter `Company` off; raw SQL raises
  `Revision` itself and calls `LogChangeAsync`; a migration's raw SQL names no schema (the host may prefix every schema).
- Playwright only with its own headless shell (`%LOCALAPPDATA%\ms-playwright\chromium_headless_shell-*`), never Edge or Chrome on
  Windows (each start costs a failed Windows logon).
- Never run tests against Docker Desktop on the development PC; never two test runs at the same time.
- A bundled file of others (a font, an image, a copied source file) gets an entry in `THIRD-PARTY-NOTICES.md` (name, version, source,
  copyright, licence) and its licence text beside it; NuGet and npm dependencies bring their own.

## Git

`next` is the branch of the rebuild; `main` and `dev` stay where they are until the owner decides otherwise. Commit and push under the
owner's name only: no `Co-Authored-By` trailer, no "Generated with" line.
