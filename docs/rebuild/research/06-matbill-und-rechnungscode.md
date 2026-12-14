<!-- Bericht eines Lese-Agenten vom 13.12.2026 (Grundlage des Plans; Stand der Repos an diesem Tag). -->

# Invoicing code in the family: what a rebuilt MatBiz should reuse

All statements are verified by reading code/docs/git unless marked *(inferred)*. Nothing was built or run. One caveat up front: the local folder `C:/Users/Matthias/Desktop/Development/ThixBill` is stale (dev at `aed6e1a`, 6.12.); I read `origin/dev` (`99c9638`, 13.12.) via git for the current state.

## 1. What each one is

| | MatBill (web) | MatBill Desktop (folder `ThixBill`) | InvoiceMesh |
|---|---|---|---|
| Repo | `Real-TTX/MatBill` | `Real-TTX/MatBillDesktop` (renamed from ThixBill) | `Real-TTX/InvoiceMesh` |
| Purpose | Outgoing invoices, quotes, series, expenses, banking | Desktop sister for Windows and macOS | Reads and normalises incoming invoices |
| Stack | ASP.NET Core 10 Razor Pages, EF Core 10 (Npgsql `10.*`), PostgreSQL 17, MatUi, PWA | .NET 10, Avalonia 11.3.22 + MatDesktop, SQLite only for the list of libraries | Same web stack as MatBill |
| Ports | web 2505, pgAdmin 2506, Postgres 12505 | n/a | web 2308, Postgres 12308 |
| State | Live on matbill.schmoldt.it; version 0.1.x; `origin/main` `d545767` (13.12.) has MatPlatform 2.7.0 and `MatCloudConnection` | origin/dev 13.12.; projects now `src/MatBill.Core` + `src/MatBill` | main, last commit 11.12. |

- **MatBill Desktop storage:** a "library" is a folder of readable JSON + PDF files with no database. It can live in a folder, on an SMB share, in a MatCloud mirror (app id `bill`, contract 1.29.0+), or in MatBill itself through the app API.
- **InvoiceMesh scope:** UBL, CII, XRechnung 1.2–3.0, ZUGFeRD/Factur-X, Peppol BIS 3, PDF text and OCR (Tesseract). It validates against EN 16931 and writes XRechnung with its own `XRechnungWriter`, checked by the KoSIT validator in CI. Keys are `im_…` on `/api/v1`. It shares infrastructure ancestry with MatBill but no domain code.

**Shared code between web and desktop:**
- `MatBill/src/MatBill.Domain` is a NuGet package (`MatBill.Domain` 1.0.0, GitHub Packages, tag `MatBill.Domain/v1.0.0`, workflow `.github/workflows/domain.yml`).
- MatBill takes it as a project reference; the desktop app pins `<MatBillDomainVersion>1.0.0</MatBillDomainVersion>`.
- It is small: 4 files, about 270 lines (`InvoiceMath`, `Amount`, `Recurrence`, `NumberPattern`), pure and AOT-compatible.
- `InvoicePdf` and `EInvoice` are still duplicated ports; both CLAUDE.md files say "change both".
- The family rule is MatDesign `docs/DOMAIN-PACKAGES.md` (on `origin/dev`, decided 12.12.): `<Product>.Domain` lives in the web repo, consumers pin a version, nobody copies.

## 2. The invoicing domain as built

- **Document types:** `Invoice` with `InvoiceKind` Invoice/Cancellation, `Quote` (→ invoice draft once, `QuoteService.ToInvoiceAsync`), `RecurringInvoice` (template + `RecurringRun`, `BillingScheduler`, auto-send), `Expense` (one receipt file). There are no partial credit notes, order confirmations, delivery notes or purchase orders.
- **Immutability:** an issued invoice never changes; a cancellation is a second invoice with negated quantities. The stored PDF is kept (`PdfFileId`).
- **Numbering (web):** gapless by design. The number is taken at issue in the same transaction (`NumberService`, `INSERT … ON CONFLICT DO UPDATE … RETURNING` on `NumberSequence(Name, Period)`).
  - Patterns `{YYYY}{YY}{MM}{NNNN}`; defaults `RE-{YYYY}-{NNNN}`, `AN-…`, `BE-…`, `K-{NNNN}`.
  - Per-API-client ranges `invoice:client:<id>`.
- **Numbering (desktop):** claim files via `FileMode.CreateNew` (`Files/NumberClaims`), so two PCs on one share never collide.
- **Tax:** rates 19/7/0 per line, tax computed once per rate on the sum (`InvoiceMath.Totals`). §19 small business via `CompanyConfig.SmallBusiness` → `Invoice.TaxExempt`, e-invoice category E.
  - Not built: §13b reverse charge, intra-EU supply, §25a, OSS. Grep found only the field `Customer.VatId`; `EInvoice.Category` yields S/Z/E only.
  - Also not built: line discounts, Skonto on documents, invoice currency (EUR implied).
- **E-invoice:** `ZUGFeRD-csharp` 18.0.1. `EInvoice.Xml` writes CII, ZUGFeRD 2.3 `Profile.Comfort` (EN 16931) or `Profile.XRechnung`, embedded as `factur-x.xml` in PDF/A-3b. `Customer.BuyerReference` carries the Leitweg-ID. `EInvoice.Read` (PdfPig `0.1.*`) turns a supplier's XML/PDF into an expense draft.
- **PDF:** QuestPDF `2025.*` (desktop 2025.12.4), `Services/InvoicePdf.cs`, DIN 5008 window, Lato font.
  - Designs classic/lines/accent, layouts, logo sizes, footer template (`CompanyConfig`).
  - `RenderImages` gives PNG previews; the HTML paper `_DocumentEditor` mirrors the PDF.
- **Payments:** web has paid/unpaid only (`PaidDate`); the API answers `422 partial_not_supported`. Desktop folder libraries have `Payment` lists with part payments and methods.
- **Banking:** `MatBill.Core/Banking` reads CSV (guess/map), CAMT and MT940. `PaymentMatcher` scores candidates and auto-assigns at ≥ 80. Online sync is Enable Banking (`EnableBanking.cs`, JWT RS256).
- **Dunning:** none. Grep for mahn/dunning/reminder is empty; there are only "due soon" notifications (`NoticeDays`).
- **DATEV:** none. `ExportService` writes a ZIP with PDFs, receipts and CSV lists (Soll/Ist month figures).
- **Mail:** MailKit `4.*` SMTP (`MailService`, `MailDelivery` log, retry via `SendState`). On main there is also mail through MatCloud. Desktop: `InvoiceMailService` (MatBill → MatCloud → .eml).
- **Other:** MatPaper receipts sync (`Services/Paper`), Invoiz import, share links, single company per instance (config JSON `/data/config/app.json`, `ConfigStore`).

## 3. API shapes

- **`/api/v1`** (`Api/InvoiceRequestApi.cs`, `docs/API.md`): other programs request invoices (first user: Matmon.Cloud).
  - Key `mbk_…` with SHA-256 hash; rights `CanCreate`/`CanRead`/`CanIssue`; 120 requests/min.
  - Idempotent by `ApiReference`; customers matched by `ExternalRef`.
  - `GET /invoices/{id}/pdf|xml`.
- **`/api/app/v1`** (singular "app"; `Api/AppApi.cs`, `docs/APP-API.md`): the desktop app's library API.
  - Device sign-in `device/start` + `device/poll`, confirmed on `/Admin/Api/Link`.
  - Records by `AppId` uuid, revision = `UpdateDate.Ticks`, `GET /changes?since=`.
  - `PUT/DELETE` on customers, products, documents, recurring, expenses; document actions `issue`, `cancel`, `payments`, `status`, `invoice`, `sent`, `pdf`.
  - `409 conflict` + `current` on a stale revision.
- **Platform contract** (main, `src/MatBill/MatPlatform/`, copied MatPlatform 2.7.0): `/api`, `/api/health`, `/api/state[/{key}]`, `/api/configure`, `/api/actions/{id}`, `/api/quotas/{subject}`.
- **Cookie-internal:** `/api/customers`, `/api/products` (lookups), `/Open/{kind}/{appId}`.

## 4. MatBill's layout as a template

- **`MatBill.Domain`:** pure arithmetic; tests in `tests/MatBill.Domain.Tests`.
- **`MatBill.Core`:** no web types, no EF: `Banking/`, `Import/InvoizExport`, `Security/` (TOTP, hasher, `TrustedProxies`).
- **`MatBill` (web):** everything else, including `Data/` (`MbDbContext`, entities, 9 migrations), about 30 services, `Api/`, `Pages/`.
- **EF Core is not hidden from the frontend.** 40 of 60 page-model files reference `MbDbContext` (same count on main), and the minimal APIs in `Program.cs` inject it. MatBill does not meet the owner's three-layer rule.
- **Worth copying:**
  - Services testable without HTTP (`InvoiceRequestService`, `AppLibraryService`).
  - Conventions: PascalCase tables, bigint `Id`, audit columns, `UpdateState` soft delete, `AppId`, enums as text.
  - Text catalog `Resources/Texts/*.json` (en/de) with `TextsTests`.
  - `ApiRequestException(status, code, …)`.
- **Tests (web):** xunit 2.9.3; `AppFixture : WebApplicationFactory<Program>` against a real PostgreSQL (`MATBILL_TEST_DB`, tests skip without it); Samba via `MATBILL_TEST_SMB`; Playwright `tests/e2e/flow.js`.
- **Tests (desktop):** `Avalonia.Headless.XUnit` 11.3.22, `FakeMatBill`, `FakeCloud`, `--self-test`, `--snapshot`.

## 5. Recommendation

Build MatBiz's sales/invoicing module new, reuse MatBill's logic as packages, and keep MatBill a separate product for now. The reasons are that MatBill's reusable domain is small, its entities and rules sit in the web project, and it has live data and two API consumers.

| Option | For | Against |
|---|---|---|
| **A. MatBiz takes `MatBill.Domain` as a package** (recommended) | Already published and pure; one arithmetic for the family | Too small for an ERP: needs tax categories, discounts, currency, part payments (a 2.0) |
| **B. MatBill becomes "MatBiz with only invoicing on"** | One codebase, one product story | MatBill is live with real data; Matmon.Cloud uses `/api/v1` and the desktop app `/api/app/v1`; single-company config; 40 pages on the DbContext. A migration, not a switch |
| **C. Separate, MatBiz requests invoices over `/api/v1`** | Works today, idempotent | Two customer and product masters, no document chain (order → delivery → invoice), numbers owned outside the ERP |

Concretely for A:
- Extend `MatBill.Domain` in the MatBill repo.
- Extract a second package for paper and e-invoice (`InvoicePdf`, `EInvoice`, the `InvoiceDocument` model). That also ends the web/desktop duplication.
- Package or copy `MatBill.Core/Banking`, which is already free of web types.
- Keep MatBiz's invoicing API shape-compatible with `/api/app/v1` (AppId, revision, change feed, device sign-in), so option B stays open once MatBiz reaches parity *(inferred)*.

## Implications for the MatBiz rebuild

- Use three projects per the family rule, and make the `DbContext` `internal` to the business assembly. That turns "no EF in pages" into a compile-time guarantee, which MatBill lacks.
- Carry over these invariants: an issued document never changes, the number is taken at issue in one transaction, addresses and prices are copied onto the document, cancellation is a counter-document.
- Generalise `NumberService` ranges (name + pattern + period) for every module: orders, delivery notes, purchase orders, stock movements.
- Model tax as a category (S/Z/E/AE/K/G) plus rate from day one. `TaxExempt` as a bool does not extend to §13b or intra-EU.
- Plan new work packages for dunning, DATEV export, part payments, discounts/Skonto and multi-currency; none of them can be ported.
- The desktop client should be an API client with device sign-in, revisions and a change feed (the `IBillSource`/`MatBillSource` pattern). The no-database file library does not fit stock *(inferred)*.
- For purchasing, InvoiceMesh is the richer reader of incoming invoices (via its `/api/v1`, or `InvoiceMesh.Core` if packaged); MatBill's `EInvoice.Read` is the lightweight alternative.
- MatBill is single-company (`app.json`). MatBiz needs company and module settings in the database if it is to have clients (Mandanten) or industry editions.
- Reuse the test pattern: `WebApplicationFactory` + real Postgres through an env var, a pure domain test project, a text-catalog test, Playwright's headless shell.

## Open questions

- Should MatBill stay a standalone product long term, or be migrated into MatBiz later (option B) with its live data?
- One company per MatBiz instance, or several clients (Mandanten)?
- Which tax cases belong in v1: §13b, intra-EU, §25a, OSS, foreign currency?
- Is a real DATEV export (EXTF Buchungsstapel) wanted, or is the CSV/ZIP export enough?
- Should the desktop client work offline, or online only?
- MatBill uses `/api/app/v1`, while the owner's notes name `/api/apps/v1` for MatDo (not verified in MatDo). Which is the family standard?
