<!-- Bericht eines Lese-Agenten vom 13.12.2026 (Grundlage des Plans; Stand der Repos an diesem Tag). -->

# Existing family apps vs. ERP modules (for the MatBiz rebuild)

**Sources.** Read directly: `Matthix.Apps/catalog/families.json`, `docs/UPDATING.md`, `docs/NAMING.md`, inventory JSONs (`data/inventory/*.json`, surveyed 2026-12-13); `MatDesign/docs/APP-MODEL.md`; from `origin/dev` of MatDesign: `PLATFORM.md`, `APPS.md`, `CLOUD.md`, `DOMAIN-PACKAGES.md`; `MatBill/docs/API.md` + `APP-API.md`; `MatPaper/docs/API.md`; MatOS store entries `Mattiverse:origin/dev:src/MatOS.Core/Catalog/apps/{matbiz,matpaper}.yml`; `ThixLauncher/src/ThixLauncher.Core/Business/AppCatalog.cs`; `MatBiz/docs/ARCHITECTURE.md` (head), `MODULES.md` (headings). Per-app state/stack below comes from the inventory JSONs, not from re-reading each repo's code.

## 1. Apps (what / state / stack)

All web apps: ASP.NET Core .NET 10 Razor Pages + EF Core + MatUi copy + MatPlatform copy, Docker, unless noted.

- **MatBill** (not in the task list, biggest overlap): invoices, quotes, series, expenses, banking, ZUGFeRD/XRechnung, GoBD. **Live** `matbill.schmoldt.it` 0.1.105. PostgreSQL 17, port 2505, QuestPDF, ZUGFeRD-csharp, NuGet `MatBill.Domain` 1.0.0. No platform `/api`, no MatIdentity. Desktop client MatBillDesktop (repo folder `ThixBill`, Avalonia 11.3, Win+macOS, MatCloud app `bill`).
- **MatBiz (current)**: modular monolith ERP, dev only, no live instance, store state `preview`. PostgreSQL 17 (schema per module), port 2501, `IMatBizModule` DLLs, MatPlatform **1.1.0** (old), MatUi 0.13.1. Accounting/projects/staff/service/production in `parked/`. 42 unpushed local commits (sales channels).
- **MatBu**: **backup/sync server, not bookkeeping** ("Matthix + Backup"). Beta, port 9293, MatPlatform 2.4.0.
- **TapSale**: offline PWA till for clubs/events. SQLite, port 9262, no Mat platform/MatUi/MatIdentity, not in store; sync `POST /api/sales/sync`, CSV export.
- **MatContactHub**: LDAP phone directory (REST/SQL/CSV sources), explicitly *not* the contacts product. Beta, PostgreSQL, port 7087; provides `contacts.directory`.
- **ThixOffice / ThixContacts**: the contacts product. Desktop (Avalonia 11.3.22, MatDesktop 0.5.1); web side is a MatCloud module (`ThixContacts.Domain` 1.0.0, `ThixContacts.CloudModule` 1.0.4). Live via launcher.
- **MatPaper**: DMS with OCR, e-invoice reading, learned suggestions. **Live** `matpaper.schmoldt.it` 1.0.217; PostgreSQL 16, host port 4994, MatPlatform 2.2.1/2.7.0 (`MatCloudConnection`), MCP server `/mcp`.
- **MatDo**: tasks/projects/teams. Live `matdo.rltx.de`; PostgreSQL 17, port 6006, MatPlatform 2.5.0, `MatDo.Domain` 1.2.0.
- **MatSMTP**: SMTP relay engine, provides `mail.smtp`. SQLite, web 2525. Store `integrated`.
- **MatMail**: mail gateway + web client + own IMAP/SMTP server. Beta, port 9933, no known live host.
- **MatTicket**: tickets, form designer, small CRM (sync from SQL Server/PostgreSQL/MySQL), AI replies. Alpha; port 2740; **no MatPlatform, no MatIdentity** (Entra/own accounts), own SMTP.
- **MatTrakr**: film/book tracker. Irrelevant.
- **MatCMS**: CMS with built-in shop (Stripe, PayPal, PDF invoices, EU-OSS; `plugins/shop`). Live on cloud2; SQLite; version 1.13. **Owner rule: do not touch MatCMS/Matmon.**
- **MatAi**: AI gateway, OpenAI-compatible `/v1`, agents/connectors. Live `ai.rltx.de`, port 2310; provides `ai.openai`, `ai.tools`.
- **MatDrive**: file store (shares, versions, WebDAV, NAS). Beta, PostgreSQL 17, port 4810, MatPlatform 2.5.0.
- **MatIdentity**: OIDC server (OpenIddict 7), roles per app, SCIM, machine tokens. Live `id.rltx.de`, port 2300; provides `identity.oidc`, `people.scim`.
- **Mattiverse (= MatOS today)**: broker + home screen + store. `ghcr.io/real-ttx/matos`, v0.1.277.
- **MatOS (folder)**: legacy predecessor, dead.
- **MatHub** (Windows client management), **MatRegistry** (Docker registry): irrelevant to ERP.
- **InvoiceMesh**: reads/normalises/validates e-invoices (EN 16931, KoSIT), REST `/api/v1`, port 2308; dev, no platform.
- **MatCloud**: live `matcloud.info` 0.1.147, contract **1.30.0**; device sign-in, general sync, mail, backups for every app.

## 2. ERP concern → existing app → contract

Capabilities that exist today (`PLATFORM.md` on origin/dev): `identity.oidc`, `mail.smtp`, `ai.openai`, `ai.tools`, `shell.embed`, `web.route`, `office.edit`, `people.scim`, `cms.cloud`; in code but not yet in the table: `contacts.directory`, `registry.docker`, optional `cloud.account`. **No capability exists for documents, tasks, tickets, invoices or files** (`files.store`/`files.open` are named "later" in APP-MODEL.md).

| Concern | Covered by | How MatBiz can bind today |
|---|---|---|
| Identity | MatIdentity | `identity.oidc` → `MATIDENTITY_AUTHORITY/_INTERNAL_URL/_CLIENT_ID/_CLIENT_SECRET`; `AddMatIdentitySignIn<TUsers>`; roles declared in manifest; `people.scim` for people |
| Mail sending | MatSMTP, then own SMTP, then MatCloud | `mail.smtp` → `MATSMTP_HOST/_PORT/_USERNAME/_PASSWORD/_FROM/_TLS`; MatCloud `GET /api/v1/mail`, `POST /api/v1/mail/send` via `MatCloudConnection` (order fixed in CLOUD.md §3) |
| AI | MatAi | `ai.openai` → `MATAI_URL/KEY/MODEL` (OpenAI `/v1/chat/completions`); `ai.tools` → MatBiz exposes an MCP server to MatAi agents (`MAT_AI_TOOLS_*`) |
| Documents/DMS | MatPaper | No capability. `/api/v1` (OpenAPI at `/api/v1/openapi.json`), personal keys `mp_…` or device pairing `device/start`+`poll`; `POST /documents/{id}/mail`; MCP `/mcp` |
| Invoices/quotes/expenses/banking | MatBill | No capability. `/api/v1/invoice-requests` (keys `mbk_…`, rights, own number range, PDF/XML download) and full app API `/api/app/v1` (customers, products, documents, issue/cancel/payments, recurring, expenses, change feed) |
| E-invoice in | InvoiceMesh, MatPaper (ZUGFeRD-csharp) | InvoiceMesh `/api/v1`; no capability |
| Tasks | MatDo | No capability. App API `/api/apps/v1` (device sign-in, change feed, SSE; from inventory), webhook `POST /api/v1/webhook/{token}` |
| Contacts/CRM | ThixContacts (MatCloud module) | MatCloud contract `Contacts/ContactsContract.cs`: root `/api/v1/contacts`, collections `contacts`, `contact-groups`; needs a MatCloud device token. MatContactHub `contacts.directory` (`MAT_CONTACTS_DIRECTORY_URL/_INTERNAL_URL/_KEY`) only for phone lookup |
| Tickets/service | MatTicket | Nothing: no platform API, no MatIdentity; only internal endpoints |
| POS/till | TapSale | Nothing reusable beyond CSV export; no platform |
| Bookkeeping | none (MatBu is backup). Partial: MatBill expenses/banking/tax-office export; MatBiz `parked/` accounting module | – |
| Web shop | MatCMS shop plugin | Only a product import file from old MatBiz (`MODULES.md` "Vertriebskanäle"); MatCMS is off-limits |
| Files | MatDrive | No capability yet; WebDAV exists; MatCloud Drive contract (`Drive/DriveContract.cs`) for desktop guests |
| Backups | MatCloud, MatBu | MatCloud `PUT /api/v1/backups/{name}` via `MatCloudConnection` (MatPlatform 2.7.0) |

## 3. Proposal: built-in vs. bind

- **Built in (ERP core, MatBiz owns the data):** customers/suppliers (business partners), articles, stock/warehouse/inventory, quotes → orders → delivery notes, purchasing, tax/VAT rules, number ranges, price lists, reports, tenants/roles.
- **Invoices: built in, but reuse `MatBill.Domain`** (NuGet, pinned version) plus the QuestPDF/ZUGFeRD ports instead of a third invoice implementation; open decision below.
- **Bind when present, light version otherwise:** documents (MatPaper: file issued PDFs, pull receipts; light: files under `/data`), tasks (MatDo; light: follow-ups per record), files (MatDrive), contacts sync (ThixContacts/MatCloud; light: none), AI (MatAi; without: hidden), mail (MatSMTP → own SMTP → MatCloud).
- **Bind only, never rebuild:** identity, mail relay, AI gateway, backups to MatCloud, e-invoice validation (InvoiceMesh).
- **Extended modules (off by default, per industry):** POS (new, TapSale as UX reference only), service/tickets (un-park or bind MatTicket once it has an API), bookkeeping (parked module + DATEV-style export), projects, staff/time, production, sales channels/shop.

## 4. Getting into the catalogue and the stores

1. **Matthix.Apps**: write `data/inventory/<Repo>.json` (template: `MatBiz.json`/`ThixBill.json`). Fields: `folder, displayName, kind, familyMember, tagline, accent, iconFiles, iconDescription, login{identifier,localAccounts,twoFactor,matIdentity,otherAuth}, connections[{target,purpose,direction,status,details}], connectionTerms[], githubRepo, branch, version, live, tech, pwa, about, counterparts, notes, systemIcon, iconColor, overview{checkedAt, role, mainVariant, platforms, matCloud{appId,contract,syncs,module}, matOS{store,state,image,platformContract}, launcher{id,channels}, backends[{kind,detail}], sharedCode[{what,how,version,from}], scope, unverified}`. Then `node tools/build.mjs`, commit, push.
2. **`catalog/families.json`**: MatBiz has no family yet. A desktop client needs a family, e.g. `{id:"biz", name:"MatBiz", line:"mat", variants:[{platform:"web", repo:"MatBiz"}, {platform:"desktop", repo:"MatBizDesktop", about:"MatBiz Desktop", launcherId:"matbiz", bundleId:"info.schmoldt.matbiz.desktop", cloudApp:"biz"}]}` (pattern of `bill`; names per NAMING.md §4–5).
3. **MatOS store**: `Mattiverse/src/MatOS.Core/Catalog/apps/matbiz.yml` already exists (compose + `x-matos`: `id, name, tagline, description, category, role, state, stateNote, icon, screenshots, platform: true, consumes[], ui{service,port,hostPort,signIn}, variables[], notes[]`). Update it; its comment says the published image is still the June-2026 Matbiz.
4. **MatLauncher** (desktop): one `ThixApp` entry in `AppCatalog.cs` (`Id, ShortName, CloudApp, Features, Name, Tagline, Description, Icon, Repository, Feed = ChannelManifest, ManifestFileName, WindowsExecutable, WindowsUninstallKey, WindowsQuietInstallArguments, MacBundleName, MacBundleId, Screenshots`) + logo `src/ThixLauncher/Assets/apps/<id>.png`; `docs/catalog.json` feeds thixapps.de.
5. **MatCloud**: one line per app id in `CloudApps` (`src/MatCloud.Contract/CloudContract.cs`), contract version bump; apps copy the contract with `tools/contract-copy.js`.
6. **MatDesign** `src/MatDesign.Core/AppRegistry.cs` + `matui.apps.css`: entry exists but stale (`"matbiz", "Matbiz", "#1b6ec2", "briefcase"`) vs. inventory accent `#17b0a7`.

## Implications for the MatBiz rebuild

- Start on MatPlatform **2.7.0** (contract 2): manifest with `consumes` (`identity.oidc`, `mail.smtp`, `ai.openai`, optional `cloud.account`), launchers/widgets, `<mat-connections />`, `MatCloudConnection`. Current MatBiz is on 1.1.0.
- "Every app works without Mattiverse" and "no code that knows a particular app" are family rules: every binding must be optional, hand-enterable, and tested without variables.
- Integrations with MatPaper, MatDo, MatDrive, MatBill need **new capabilities written into PLATFORM.md first** (key capabilities cost the provider only endpoints under `/api/provides/<cap>/`, variables `MAT_<CAP>_URL/_INTERNAL_URL/_KEY`); until then only their product APIs with personal/device keys exist.
- Shared logic belongs in `MatBiz.Domain` NuGet (DOMAIN-PACKAGES.md) so web, Avalonia desktop and a possible MatCloud module use one implementation; ThixBill's "ports in two repos" is the pattern to avoid.
- Desktop client = `MatBizDesktop` (Avalonia 11.3 + MatDesktop 0.5.1 copy, own setup, update manifest, tray), a client of the web app via a device-paired app API with change feed, as MatBill/MatPaper/MatDo do.
- MatCloud needs two ids by precedent: desktop (`biz`) and server (`matbiz`), so backups do not mix.
- MatBill overlaps invoices/quotes/expenses/banking fully and is live with real data; the rebuild must define the relationship explicitly.
- MatTicket and TapSale cannot be bound today (no platform API); treat service and POS as MatBiz modules or as later work in those apps.
- MatCMS shop integration can only be file/API-pull from MatBiz's side (do-not-touch rule).
- MatBu is not a bookkeeping source; bookkeeping is unowned in the family.

## Open questions

1. MatBill vs. MatBiz invoices: does MatBiz embed `MatBill.Domain` and own invoices, bind to a MatBill server, or does MatBill eventually become the MatBiz invoicing module?
2. Who is the master of customer data when ThixContacts (MatCloud), MatBill customers, MatTicket CRM and MatBiz all hold them?
3. Rebuild in the existing `Real-TTX/MatBiz` repo (42 unpushed local commits, `parked/` modules, GHCR write access reported missing) or a fresh repo?
4. Does the desktop client work offline (local store + sync) or online-only against the server?
5. Is "connectable to MatCloud" only mail/backups/sign-in (`MatCloudConnection`), or also a MatBiz module inside MatCloud (PRODUCT-MODULES.md pattern)?
6. Accent and glyph: `#17b0a7` (inventory) or `#1b6ec2` (AppRegistry)?
