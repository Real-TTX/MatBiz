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
- `MatBiz.Web` and the host use no EF Core, no Npgsql and no type of a `*.Data` or `*.Models` namespace.
- `InternalsVisibleTo` in the kernel and the modules names test projects only.
- No module references another module; the kernel references no module.
- A module has `Models/`, `Data/` and `Business/` and no pages; every `Areas/<id>` and `Api/<id>` of `MatBiz.Web` belongs to a module
  and has `<id>.de.json` and `<id>.en.json`.
- DbContexts, migrations and entities are internal; services take and return no `IQueryable`, `Expression`, EF Core or data types.
- Services take `IBizHost` and what comes from MatBiz, `System.*`, `Microsoft.Extensions.*` or data protection, never the request.
- Page models take no DbContext; a page lives under `Pages/` or `Areas/<id>/Pages/`; no `style` attribute, no inline `<script>`.
- Every text exists in German and English with the same placeholders, in one file, its key starting with the file's name; every key the
  code uses (`L["…"]`, `Text.T`, `Text.In`, `"<file>.<Part>…"`) is in the catalogue; no umlaut or ß in a literal of `.cs` code.
- MatBiz starts without any platform variable (`MAT_*`, `MATIDENTITY_*`, `MATSMTP_*`) and on an empty data folder.

## Commands

- Build: `dotnet build MatBiz.slnx` (warnings are errors). MatBill.Domain and MatUi come from GitHub Packages: set `NUGET_AUTH_TOKEN` to a token
  with `read:packages` (`gh auth refresh -s read:packages`, then `gh auth token`) unless it is already in the NuGet cache.
- Tests: `dotnet test MatBiz.slnx` with `MATBIZ_TEST_DB` set to a PostgreSQL that is not Docker Desktop on the development PC, e.g. a
  throwaway container on `ve-docker-2` (`Host=ve-docker-2;Port=<port>;Username=postgres;Password=…`); without it the `[DatabaseFact]`
  tests are skipped. Never two test runs at the same time.
- Run: `dotnet run --project src/MatBiz` with `MATBIZ__Database__Host=…` (and `__Port`, `__Username`, `__Password`); it creates the
  database when it is missing and listens on http://localhost:2501 (`/api/health`, `/sample` in Development).
- Container (owner's machine): `./scripts/redeploy.ps1` builds the image and starts the stack `local` (app 2501, pgAdmin 2502,
  PostgreSQL 12501).

A new module: folder `src/Modules/MatBiz.<Name>`, one line in `MatBiz.slnx`, pages under `src/MatBiz.Web/Areas/<id>/Pages`, API under
`src/MatBiz.Web/Api/<id>`. End to end tests arrive with F-06.

## Gotchas

- Write files with the editor tools, not heredocs: backslashes, `$`, backticks and apostrophes get mangled by the shell of the tool.
- A form whose page binds `Id` with `SupportsGet` needs a hidden `Id` field (an `asp-page-handler` action does not keep query values).
- `src/MatBiz.Web/_ViewImports.cshtml` (MatUi's helpers, the tag helpers, `L`) holds for every page there, the areas included: an area
  needs no copy. MatBiz.Web has no `_ViewStart`; every page says `Layout = "_BizLayout";` (inside the host's layout, `IBizHost.Layout`).
- Shell: MatUi comes from its NuGet package (`/_content/MatUi/`, `UiAssets`), never as a copy; the accent is the one line in
  `src/MatBiz/wwwroot/css/app.css` and `AppPlatform.Accent`. The content security policy forbids inline script and inline style.
- `src/MatBiz/MatPlatform/` is a copy of MatDesign's MatPlatform (`tools/matplatform-copy.js` from a worktree of MatDesign `origin/dev`);
  never edit it, a test checks the hashes in `matplatform.version`. MatPlatform's tag helpers live in the host, so a page of MatBiz.Web
  draws them through a host partial (`<partial name="_Connections" />`).
- `section` is a Razor keyword.
- `jsonb` columns cannot be searched with `Contains` in LINQ.
- Playwright only with its own headless shell (`%LOCALAPPDATA%\ms-playwright\chromium_headless_shell-*`), never Edge or Chrome on
  Windows (each start costs a failed Windows logon).
- Never run tests against Docker Desktop on the development PC; never two test runs at the same time.

## Git

`next` is the branch of the rebuild; `main` and `dev` stay where they are until the owner decides otherwise. Commit and push under the
owner's name only: no `Co-Authored-By` trailer, no "Generated with" line.
