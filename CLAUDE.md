# MatBiz: notes for working in this repository

Modular ERP: ASP.NET Core 10 Razor Pages, EF Core 10 on PostgreSQL 17, one container (port **2501**) plus a database. User-facing text is **German**;
code and comments English, docs German. Infrastructure (sessions, TOTP, backup, UI kit, Docker, CI) was taken from `../NextProject`; the look is MatDesign
(`../MatDesign`, MatUi copied into `src/MatBiz.Web/wwwroot/ui`). The look is `airy` (`data-look="airy"` on `<html>` in every layout, MatDesign rule COLOR-12). Read `docs/ARCHITECTURE.md` (decisions), `docs/DEVELOPMENT.md` (conventions, dev
credentials), `docs/PLUGINS.md`, `docs/ROADMAP.md` (what is done and next).

## Commands

```powershell
./scripts/redeploy.ps1            # always test by rebuilding the image and redeploying the dev stack (web 2501, pgAdmin 2502, Postgres 12501)
dotnet build MatBiz.slnx          # build locally first: a compile error otherwise shows up as "docker compose failed"
$env:MATBIZ_TEST_DB="Host=localhost;Port=12501;Username=postgres;Password=matbiz"; dotnet test MatBiz.slnx
cd tests/e2e; node flow.js http://localhost:2501        # end-to-end against the running stack
./scripts/package-plugin.ps1      # the sample plugin as artifacts/sample-hello-<version>.zip
```

## Architecture in one breath

`Web → Sdk → Core`, `Modules/* → Sdk`, `plugins/* → Sdk`. A module is an `IMatBizModule` (id = Razor area = API segment `/api/v1/{id}` = prefix of rights
and events) with its own schema and `ModuleDbContext` (audit columns, soft delete, tenant filter, outbox, audit). The host discovers `MatBiz.Modules.*.dll`
and enabled plugins (`/data/plugins/enabled.json`), `ModuleRegistry` validates, registers, maps and migrates. `PlatformGuard` answers 404 for a module that
is off in the tenant and checks `RequirePermission` metadata (handlers of a page share its endpoint: check write rights inside handlers).

## Gotchas

- Write files with the editor tools, not heredocs: backslashes, `$`, backticks and apostrophes get mangled by the shell of the tool.
- A form whose page binds `Id` with `SupportsGet` needs a hidden `Id` field (an `asp-page-handler` action does not keep query values).
- `<partial>` needs `@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers` in every area's `_ViewImports` (modules, plugins).
- `section` is a Razor keyword; `Ui` is a class in `MatBiz.Sdk.Ui` (the host's layout helpers live in `MatBiz.Web.Layout`).
- jsonb columns (`Payload`, `Changes`) cannot be searched with `Contains` in LINQ.
- API contract: after a deliberate compatible change run the tests with `MATBIZ_UPDATE_CONTRACTS=1` and commit `tests/contracts`.
- The embedded browser pane cannot take screenshots here: use Playwright with its own headless shell (`%LOCALAPPDATA%\ms-playwright\chromium_headless_shell-*`),
  never Edge/Chrome on Windows (each start costs a failed Windows logon). Demo data and README screenshots: `tests/e2e/demo/README.md`.

## Git

Branches `main` (release) and `dev` (development). Commit and push **under the user's name** only: no `Co-Authored-By` trailer, no "Generated with" line.
Versions: release `<major>.<minor>.<build>-<date>`, dev `nightly-<build>-<date>`, local `local-<date>` (`Directory.Build.props`, set by the GitHub action).
