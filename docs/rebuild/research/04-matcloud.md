<!-- Bericht eines Lese-Agenten vom 13.12.2026 (Grundlage des Plans; Stand der Repos an diesem Tag). -->

# MatCloud integration: findings for the MatBiz rebuild

**Source caveat (verified):** the local checkouts are stale. `MatCloud/` is on local `main` 6f270e4 (contract 1.14.0) and `MatDesign/` is on `feature/matcloud`, with no `CLOUD.md` on disk. Everything below was read with `git show origin/dev:<path>` (MatCloud f67729f, MatDesign 631576c; no fetch), plus the memory notes. Downstream agents must read `origin/dev`, not the working trees. No `CLOUD.md` exists in MatCloud or Matthix.Apps; the only one is `MatDesign docs/CLOUD.md`.

## 1. What MatCloud is and offers (verified)

- **Stack:** ASP.NET Core .NET 10, Razor Pages, EF Core, PostgreSQL 17, port **4950**, image `ghcr.io/real-ttx/matcloud`.
- **Addresses:** main address and issuer `https://matcloud.info` (`MAT_PUBLIC_URL`); second routes `cloud.bymat.net` and `cloud.thixapps.de`. Hosts are never redirected.
- **Accounts:** local or MatIdentity (`MATIDENTITY_AUTHORITY`).
- **Services for every registered app id, with no per-app code in MatCloud** (`MatDesign docs/CLOUD.md`):
  - **Sign-in** of a "device" (one app on one machine; the token is scoped to that app's data in one account).
  - **General sync:** `/api/v1/sync/changes|wait|push`. Items are `collection`/`key`/`data`, at most 2,000,000 characters each, 200 per push, 32 MB body. Last writer wins by `updatedAt`; tombstones are kept one year; long poll up to 30 s.
  - **Mail** (contract 1.23.0): `GET /api/v1/mail`, `POST /api/v1/mail/send`.
    - From the cloud's sender address, with `senderName` and `replyTo` set by the app.
    - 50 recipients, 20 MB, 20 attachments per mail.
    - Default 200 mails per 24 h per account.
    - Status codes 403/429/502/503; `available: false` when the cloud has no mail server.
  - **Backups** (1.29.0): `GET/PUT/GET/DELETE /api/v1/backups`.
    - Streamed, up to 2 GB per file.
    - Keeps the last 10 per app and device.
    - `MATCLOUD_BACKUP_QUOTA_GB` default 10.
    - Encryption is the app's job.
- **Plans** (13.12., live per memory): one space per account for all apps and backups. Free is 1 GB by default; more only through an administrator. **507** `{message, field:"quota"}` is returned for a backup, a sync push over 256 KB, or a module upload that does not fit. Deletes always pass.
- **Modules:** pages inside MatCloud under `/<Home>` wearing the app's brand (`AppBrands`, `data-app`, own PWA manifest). Installed on dev: clip, note, calendar, drive (MatDrive), contacts, do, office.

## 2. The contract (verified)

- **Source:** `MatCloud/src/MatCloud.Contract`. `MatCloudContractVersion` is **1.32.0** on both origin/dev and origin/main. Wire protocol: `X-MatCloud-Protocol: 1`.
- **Versioning:** the version only goes up. Changes must be backwards compatible, or `ProtocolVersion` is raised.
- **Distribution:** apps copy it with `node tools/contract-copy.js <core project folder>`, which writes `<folder>/MatCloud/**.cs` and `matcloud.version` (SHA-256 per file). An app test holds the copy unchanged.
- **App id registration:** one constant plus a `CloudApp(id, name, description)` line in `CloudApps` (`CloudContract.cs`), a contract bump, and a brand in `MatCloud.Core/Web/AppBrands.cs` with logos in `wwwroot/img/apps`. The cloud refuses unknown ids. **No `biz` or `matbiz` id exists.**
- **Desktop auth:**
  - `POST /api/v1/devices/link` returns a code `ABCD-EFGH` and a `verificationUrl` (`/Connect?code=`).
  - `POST /api/v1/devices/link/poll` follows (`MatCloudClient.WaitForLinkAsync`).
  - `/devices/login` (password) works for local accounts only.
  - `/devices/handoff` plus `CloudHandoff` gives silent sign-in from MatLauncher.
  - 401 means the device was removed; 403 means the app is switched off.
- **Web app (server to cloud):** the same device-link flow, with platform `server` and an app id of its own.
  - It goes through **MatPlatform 2.7.0 `MatCloudConnection`** (`MatDesign src/MatPlatform/MatCloudConnection.cs`, copied with `tools/matplatform-copy.js`).
  - Registration: `services.AddMatCloudConnection(o => { o.App; o.AppName; o.AppVersion; o.DataDirectory; o.PublicUrl; })`.
  - The token is kept in `{data}/matplatform/matcloud.json` under Data Protection.
  - API: `ConnectAsync`, `PollAsync`, `DisconnectAsync`, `CheckAsync`, `GetMailStatusAsync`, `SendMailAsync`, `List/Upload/Download/DeleteBackupAsync`, `MatCloudException`.
  - **It covers mail and backups only; it has no general sync.**
  - It needs no contract copy. It connects to one account, the company's.

**Reference implementations (verified):**

| App | Id | What it does | Where |
|---|---|---|---|
| MatBill (web) | `matbill` (1.30.0) | Mail route Auto/Smtp/MatCloud; backups to MatCloud | `Program.cs:88`, `Pages/Admin/MatCloud`, `MailConfig.Route`, `MatCloudBackupStore`; tests against `FakeMatCloud` |
| MatPaper (web) | `matpaper` (1.30.0) | Mail via MatSMTP, else MatCloud; backup tasks to MatCloud | `System › App connections`, `PaperMailService`, `ExportRunner` (`ToMatCloud`) |
| ThixBill (desktop, repo now `src/MatBill.Core`) | `bill` | General sync of libraries and files; backups; mail | Contract copy 1.32.0 in `src/MatBill.Core/MatCloud/`; `CloudClient`, `CloudSyncService`, `CloudLibraryMirror`, `CloudBackupService` |

ThixBill details:
- Stack is Avalonia 11.3 with MatDesktop 0.5.x.
- `CloudSyncService` runs a push, pull, long-poll loop (25 s).
- `CloudLibraryMirror` keeps files as base64 items in the collection `files`, about **1.4 MB per file at most**.
- `CloudBackupService` uploads the library as a ZIP daily; a restore goes into a new library.
- Mail order: library server, then MatCloud, then `.eml`.
- It reaches a MatBill server through MatBill's own app API `/api/app/v1` (browser device code, key `mbk_…`, `revision` with 409), not through MatCloud.

## 3. "The core product ships its MatCloud module" (verified; owner rule of 12.12.)

- No new module code goes into `MatCloud/src/Apps`. The product repository builds two packages:
  - `<Product>.Web`: a Razor class library with pages, business layer and its own `DbContext`. It knows nothing of MatCloud and talks through a host seam such as `IContactsHost` or `IDoHost`.
  - `<Product>.CloudModule`: a thin adapter implementing `ICloudModule` from the NuGet package **`MatCloud.Modules` 1.5.0**, referenced with `PrivateAssets="all"`. A reference to `MatCloud.Core` or `MatCloud.Contract` is refused at start-up.
- Both are published with one version to GitHub Packages (`nuget.pkg.github.com/Real-TTX`), tagged `<Product>.Module/v<x>`.
- MatCloud takes them through a `<…ModuleVersion>` property in `Directory.Build.props`, a `PackageReference` in `src/MatCloud/MatCloud.csproj`, a line in `InstalledModules.Install()` (`src/MatCloud/Modules.cs`), and `AppBrands`.
- Modules are compiled in, not loaded at run time.
- Module storage: its own `DbContext` in **its own schema** on MatCloud's PostgreSQL (`IModuleDatabase.ConnectionString`, own migrations history).
- Host services: `ICloudAccounts`, `IDeviceRoutes.ForApp`, `IGeneralSync`, `IModuleFiles`, `ICloudFiles`, `ICloudStorage`, `IRevisionSignals`, `IModuleShell`.
- Pages use the MatUi Razor package (0.18.1 in MatCloud).
- Examples:
  - **ThixContacts:** `ThixOffice/src/ThixContacts.Web` and `.CloudModule`, with `ThixContacts.Module.props` at 1.0.4, built against SDK 1.1.0.
  - Also moved: ThixCalendar 1.2.0, ThixClip 1.1.0, MatDrive 1.3.0, MatOffice 1.1.1.
  - **MatDo `/Do`** is still MatCloud's own `MatCloud.Apps.Do` over the general sync, under a feature stop. MatDo.Module 1.1.2 exists, but MatCloud PR #7 stays unmerged until the clients ship (`Development/TODO-MatCloud-Module.md`).

## 4. What a new app must do

**Web server (MatBiz):**
1. Add the app id `matbiz` to `CloudApps`, with a brand and logos. This bumps the contract to 1.33.0 or later.
2. Copy MatPlatform 2.7.0 or later and call `AddMatCloudConnection(App="matbiz")`.
3. Add "Mit MatCloud verbinden" and "Trennen" in the Connections area (`<mat-connections />`; fixed words in `Matthix.Apps docs/CONNECTIONS.md`). Handle the Lost state on 401.
4. Mail order: MatSMTP, then own SMTP, then MatCloud. The UI says which way a mail goes.
5. Add MatCloud as a backup target (pg_dump plus files, encrypted by the app, keep 10 or fewer).
6. Write tests against a `FakeMatCloud` through the named HttpClient `MatPlatform.MatCloud`.
7. Add a row to `MatDesign docs/APPS.md` and update `Matthix.Apps data/inventory/<Repo>.json`.

**Desktop client (Windows and macOS, Avalonia with MatDesktop):**
1. Add its own app id, for example `biz`, kept apart from `matbiz` so backups never mix.
2. Run `contract-copy.js` into the Core project and add the copy-unchanged test.
3. Sign in through the browser link, the MatLauncher handoff and a password. Use the user agent `MatBiz/<ver> (windows)`.
4. Optionally sync through the general sync with collections of its own. No registration is needed per collection.
5. Use `GetMailStatusAsync`/`SendMailAsync` and the backup calls.
6. Show a 507 message verbatim.
7. Connect to the MatBiz server through MatBiz's own app API with a browser device code, as ThixBill does with MatBill.

## 5. What MatCloud could do for an ERP

- **Backup target** (verified pattern): up to 2 GB per file, 10 per device, but inside the 1 GB Free plan. A real ERP dump with documents needs an administrator-assigned plan.
- **Invoice, quote and dunning mail without SMTP** (verified pattern): the limits are the cloud sender address, Reply-To set to the company, and 200 mails a day. Mass dunning or newsletters would hit 429.
- **Desktop sync without an own server** (inferred as feasible, with caveats): the general sync is a last-writer-wins key-value store per account. It has no transactions, no server-side number ranges, no multi-user or team data (a stream belongs to one account), and files of about 1.4 MB at most. It suits a single-user "cloud library" as in ThixBill. It is unsafe as the multi-user ERP source of truth for stock or invoice numbers; ThixBill needed claim files for numbers.
- **Document storage:** the Drive API is granted only to `write`, `calc`, `show`, `sync` and `pdf` (`DriveContract.GuestApps`). An ERP id would need a new grant in MatDrive's module, or use sync items or backups instead.
- **ERP view inside MatCloud:** `MatBiz.Web` plus `MatBiz.CloudModule`, with its own schema `matbiz` and `ICloudStorage` for quota. This is real multi-tenant hosting per account and is the largest piece.

## Implications for the MatBiz rebuild

- Structure the web side from day one as `MatBiz.Web` (a Razor class library with a host seam `IBizHost`: who acts, people, shell and base path, database), plus a thin host `MatBiz`, plus a later `MatBiz.CloudModule`. Use only `asp-page` links and no host types in pages. Retrofitting this was what MatDo cost.
- ERP modules (core and extended, switchable) are MatBiz's own concept. MatCloud switches whole apps only, so one `ICloudModule` would carry all ERP modules.
- Plan for two app ids: `matbiz` (server: mail and backups through `MatCloudConnection`) and `biz` (desktop devices). Each is one contract bump in the MatCloud repository, which then needs re-copying into clients.
- Desktop clients should be clients of the MatBiz server's own app API (device code, `revision`/409, server-issued numbers). MatCloud is an optional add-on, not the data plane.
- Mail service abstraction: `Route = Auto | MatSMTP | Smtp | MatCloud`, as in MatBill's `MailService.WayOf`.
- Backup abstraction: an `IBackupStore` with a MatCloud store, as in MatBill's `BackupStores.cs`. Encrypt before upload.
- Handle 507, 429 and 401 (Lost) explicitly in the UI, and show the German messages verbatim.
- Shared logic for desktop and web (tax, totals, number patterns) belongs in a domain package `MatBiz.Domain` (`MatDesign docs/DOMAIN-PACKAGES.md`), not in copies.
- Use the fixed words: "Verbindungen", "Server", "MatCloud", "Trennen".

## Open questions

- Should a MatBiz desktop client work without any MatBiz server, as a MatCloud or folder "library" like ThixBill? Or is it server-only, which is far simpler for stock and numbering?
- Is an ERP module inside MatCloud (multi-tenant per account) in scope for v1, or only the seam?
- Should ERP documents (PDFs, receipts) go to MatDrive through a new Drive grant, or stay in MatBiz's own storage?
- Final ids and names: `matbiz`/`biz`, and the desktop repository `MatBizDesktop` per `NAMING.md`?
- Free plan of 1 GB against ERP backups: will accounts running MatBiz get a larger plan by default?
