<!-- Bericht eines Lese-Agenten vom 13.12.2026 (Grundlage des Plans; Stand der Repos an diesem Tag). -->

# Modern modular SMB ERP for DACH, 2026/2027 — research report

**Method.** Web research with generic queries only, on 2026-12-13. No repo files were read (pure market/legal research), so there are no file paths to report. Items marked **[V]** were confirmed by a source this session (URLs at the end). Items marked **[K]** are from my own knowledge and not re-checked. The BMF e-invoice FAQ returned HTTP 503, so the legal facts rest on DIHK/IHK, DATEV, KPMG, FeRD and Austrian government pages rather than the BMF original.

## 1. Comparable products: modules, editions, UI

| Product | Core | Add-ons / packaging | Praised / hated |
|---|---|---|---|
| Odoo | Contacts, Sales, Invoicing, Inventory, Purchase [K] | About 80 installable "apps"; Community vs Enterprise (Studio, mobile and others are Enterprise-only) [V]; industry packages are installable presets (retail sub-types, hospitality, contractor, property) [V] | Praised: consistent list/kanban/form views, per-app install. Hated: German localisation depth, upgrade pain [K] |
| ERPNext | Accounting, Stock, Selling, Buying, CRM [K] | Domain apps (Manufacturing, HR, Education); GPL [V] | Praised: uniform DocType UI, keyboard "awesomebar". Hated: steep learning curve [V] |
| weclapp | Contacts, quotes/invoices, tasks, accounting/banking, e-invoice in "ERP Starter" [V] | Three packages: Starter, Dienstleistung (adds CRM and projects), Handel (adds warehouse, material, production); paid add-ons only on the upper two [V] | Praised: clean cloud UI. Hated: package walls [K] |
| Xentral | Orders, stock, fulfilment, invoicing [K] | Volume tiers plus shop/marketplace connectors [V] | Rated 4/5 for ease of use against JTL 3/5, by a vendor-adjacent source [V] |
| JTL-Wawi | Items, orders, stock, multichannel sync [V] | WMS, POS, Shop, marketplace modules; free starter tier [V] | Windows-only, dense and fast for power users, needs training, 3–12 month roll-out [V] |
| sevdesk / lexware office | Quotes, invoices, receipts, bank, UStVA, DATEV [K] | Tiers by depth (invoice → accounting → stock light) [K] | Praised: very low friction, mobile receipt scan. Hated: shallow stock/projects [K] |
| Haufe X360, SAP Business One | Full finance, sales, purchasing, stock, MRP [K] | Industry solutions delivered by partners [K] | Hated: heavy, consultant-dependent, dated density [K] |
| Dolibarr | Third parties, proposals, invoices, products [K] | Every module is a switch in the "Modules" setup; marketplace [K] | Praised: on/off simplicity. Hated: dated UI [K] |

Three patterns recur across these products (my inference):
- **Small core, switchable apps.** A fixed core (contacts, items, documents, numbering, tax, roles) with modules toggled per tenant.
- **Editions as presets.** An industry edition is a preset of modules, fields, templates and chart of accounts, not a code fork.
- **Three complaints.** Users complain about speed, click count and paywalled basics.

## 2. Legal and compliance (Germany)

**E-Rechnung (B2B, domestic)**
- **Receiving:** every business must be able to receive since 2025-01-01 [V].
- **Issuing from 2027-01-01:** mandatory if 2026 total turnover exceeded EUR 800,000; it goes by the date of supply, not the invoice date [V].
- **Issuing from 2028-01-01:** mandatory for everyone; the EDI transition ends at the end of 2027 [V].
- **Exceptions:** invoices up to EUR 250 gross, Kleinunternehmer as issuer, travel tickets, certain exempt supplies, B2C [V].
- **Run-off (single source):** a BMF letter of 2026-12-03 reportedly allows "other" invoices for 2025/2026 supplies until 2027-06-30, and says a wrong format alone does not normally endanger input VAT deduction [V, Ebner Stolz only — check the original].
- **Formats:** EN 16931 via XRechnung (UBL/CII) or ZUGFeRD ≥ 2.0.1, excluding the MINIMUM and BASIC-WL profiles [K]. The current release is ZUGFeRD 2.5 / Factur-X 1.09 (2026-06-10); 2.4 has applied since 2026-01-15 and added sub-line items [V].
- **Fine:** up to EUR 5,000 [V].
- **EU ViDA:** adopted 2025-03-11; intra-EU e-invoicing and digital reporting start 2030-07-01 [V].

**GoBD**
- **2nd amendment (BMF, 2025-07-14):** for e-invoices the structured XML is the record to archive; the PDF part of a hybrid invoice is kept only if it carries additional or deviating tax-relevant content. Data access rules (Z2/Z3, "Datenüberlassung") were widened [V].
- **Software requirements:** immutability with a change log, issued documents fixed (cancel or correct, never edit), gapless number ranges, timely posting, procedure documentation, export for tax audits [K].

**Retention**
- Booking vouchers, including invoices: 8 years instead of 10, for all periods still open at the start of 2025 (BEG IV; § 147 AO, § 257 HGB) [V].
- Books, inventories, annual accounts and procedure documentation: 10 years; business letters: 6 years [K].

**§ 14 (4) UStG mandatory invoice fields [K]**
- Names and addresses of both parties.
- Tax number or VAT ID.
- Invoice date and a unique sequential number.
- Quantity and description.
- Date of supply.
- Net amount per tax rate, rate and tax amount, or the reason for exemption.
- Discounts agreed in advance.
- For work on real property for private customers: a note on the 2-year retention duty.
- "Gutschrift" when self-billing.

**Tax cases the tax engine must model**
- **§ 19 Kleinunternehmer:** since 2025, EUR 25,000 net in the previous year and a hard EUR 100,000 cap in the current year; the transaction that crosses the cap is already taxable. An EU-wide scheme with a EUR 100,000 limit also exists [V].
- **§ 13b reverse charge:** construction services, cross-border B2B services, scrap and others; needs the note "Steuerschuldnerschaft des Leistungsempfängers" [K].
- **Intra-community supply:** both VAT IDs, VIES check, recapitulative statement (ZM) [K].
- **OSS:** EUR 10,000 EU-wide distance-selling threshold, then destination-country rates [K].
- **§ 25a margin scheme:** purchase price per item, no VAT shown, the note "Gebrauchtgegenstände/Sonderregelung" [K].
- **Restaurant food:** 7 % permanently since 2026-01-01; drinks stay at 19 % [V].

**Interfaces**
- **DATEV:** EXTF CSV, header main version 700, Buchungsstapel format version 12/13, debtors/creditors version 5; plus "DATEV XML-Schnittstelle online" for invoice data with document images. The old `accounting:extf-files` API is deprecated [V].
- **ELSTER:** UStVA and ZM via ERiC, a native C library [K].
- **POS:** KassenSichV/TSE, DSFinV-K export, receipt obligation [K]. Cash registers must be reported via ELSTER (§ 146a (4) AO) since 2025, within one month of purchase; fines up to EUR 25,000 [V].
- **DSGVO:** processing agreement, deletion concept that respects retention (lock instead of delete), data export, role-based access, EU hosting [K].

**Austria and Switzerland**
- **Austria:** rates 20 / 13 / 10 % [K] plus a new 4.9 % rate on selected basic foods since 2026-07-01 (BGBl. I 37/2026) [V]. Kleinunternehmer limit EUR 55,000 with 10 % tolerance [V]. RKSV cash-register signature and ebInterface for invoices to the federal government [K].
- **Switzerland:** VAT 8.1 / 2.6 / 3.8 % [K]. QR-Rechnung with structured addresses only (type S) since 2025-11-21 [V]. CHF with 0.05 rounding, eBill, and no EU OSS [K].

## 3. Industry editions (presets on the same core)

- **Retail / e-commerce:** variants, barcodes, shop and marketplace connectors, shipping labels, returns, OSS, § 25a used goods with serial number and purchase voucher.
- **Trades (Handwerk):** Aufmaß, GAEB import/export (X83/X84), partial and final invoices with retention sums, § 13b construction with § 48b certificate tracking, labour shown separately for § 35a, mobile time and material capture.
- **Services / agencies / freelancers:** time tracking, projects and budgets, retainers and recurring invoices, expenses and pass-through costs.
- **Manufacturing light:** BOM (multi-level), production orders, material reservation, batch/serial numbers, costing.
- **Gastronomy / food:** batches with best-before date and traceability, allergens, POS with TSE, split 7/19 % lines, recipes.
- **Wholesale:** customer price lists and tiered prices, credit limits, drop-shipping, EDI (EDIFACT/Peppol), sales rep commissions.
- **Rental:** availability calendar, deposits, rental contracts and period billing, asset condition.
- **Nonprofits / associations:** members and dues, SEPA direct debit, donation receipts, four tax spheres (ideeller Bereich, Vermögensverwaltung, Zweckbetrieb, wirtschaftlicher Geschäftsbetrieb).

All of section 3 is [K]/inference.

## 4. What "modern" means in ERP UX

I found no direct source for the specific interaction patterns; the list below is my synthesis [K]. The one sourced point is that analysts expect AI agents alongside the screens, with the auditable core staying in place [V].

- Command palette (Ctrl/Cmd+K) for navigate, create and act; every action reachable by keyboard.
- Dense tables with inline editing, column chooser, grouping, bulk actions, and saved or shared views.
- Split view of list and detail, with the document preview (PDF plus e-invoice data) side by side.
- Document chain (quote → order → delivery → invoice → payment) shown as a timeline.
- Automation rules (trigger / condition / action), dunning runs, recurring documents.
- AI: OCR and extraction of incoming invoices with account suggestions, draft texts, natural-language queries; always as a proposal with human confirmation and an audit entry.
- Offline-tolerant desktop client with sync, real-time presence and locking, sub-100 ms list interactions.
- Phone views for capture and approval rather than full parity.

## Implications for the MatBiz rebuild

- **Module registry as the backbone.** Every module declares dependencies, permissions, navigation, document types and settings, and can be switched off per tenant. A switched-off module hides its UI but keeps its data, because of retention.
- **Industry editions as data.** An edition is a preset (modules, custom fields, templates, chart of accounts SKR03/04, tax profile), never a branch.
- **Tax engine in the core.** Country profile (DE/AT/CH), dated tax rates and tax cases (§ 19, § 13b, intra-community, OSS, § 25a, export) as data. Two rate changes landed in 2026 alone.
- **Immutable document core.** Draft → finalised with hash, gapless number ranges, cancel/correct documents, full change log, generated procedure documentation.
- **E-invoice as the primary record.** Generate and parse XRechnung and ZUGFeRD (EN 16931, EXTENDED), validate, archive the XML, and render a human-readable view. This must work before 2027-01-01 semantics matter to customers.
- **Exports are first-class.** DATEV EXTF 700 plus DATEV XML with images, GoBD audit export, UStVA figures. ERiC is native code, so it fits a server-side or desktop-side adapter, not the browser.
- **POS/TSE as a late, optional module.** It carries certification-like obligations (TSE, DSFinV-K, register reporting) of its own.
- **UI foundation before modules.** One list/detail/split-view framework with inline editing, saved views and command palette, reused by all modules and by the Windows/macOS client.
- **AI as proposals only.** Extraction and drafting write suggestions that a user confirms; nothing posts automatically.

## Open questions

- Is double-entry accounting in scope, or only pre-accounting with DATEV handover (the sevdesk/weclapp split)?
- Should the UStVA be sent directly via ERiC, or exported for the tax adviser only?
- Are AT/CH wanted in version 1, or only prepared in the tax model?
- Is POS with TSE wanted at all (gastronomy/retail editions depend on it)?
- Must the desktop client work offline with later sync, or is it an online client?
- Which industry editions come first (recommendation: services, retail incl. used goods, trades)?

## Sources

- E-Rechnung timeline and exceptions (DIHK, 2026-12-10): https://www.dihk.de/de/serviceportal/fuer-gewerbetreibende-unternehmer/recht-regeln-und-sicherheit/e-rechnung-2027-endet-fuer-groessere-betriebe-die-allgemeine-uebergangsfrist--194590
- E-Rechnung (IHK Stuttgart): https://www.ihk.de/stuttgart/fuer-unternehmen/recht-und-steuern/steuerrecht/steuermeldungen/e-rechnungen
- Run-off to 2027-06-30 (Ebner Stolz, 2026-12-10): https://www.ebnerstolz.de/de/unser-angebot/leistungen/steuerberatung/umsatzsteuer/e-rechnung-nachlauffrist-2027-vorsteuerabzug-117134.html
- BMF e-invoice FAQ (not reachable, 503): https://www.bundesfinanzministerium.de/Content/DE/FAQ/e-rechnung.html
- ZUGFeRD 2.5 / Factur-X 1.09: https://fnfe-mpe.org/wp-content/uploads/2026/06/2026-06-10_ZUGFeRD-2.5_Factur-X_1.09_Press_Release_DE.pdf
- ZUGFeRD 2.4: https://fnfe-mpe.org/wp-content/uploads/2025/12/2025-12-04_ZUGFeRD_2.4_Factur-X_1.08_Meldung_DE.pdf
- GoBD amendment 2025-07-14 (KPMG): https://kpmg.com/de/de/themen/2025/07/bmf-gobd-zweite-aenderung.html
- GoBD amendment (DATEV): https://www.datev.de/web/de/berufsgruppenuebergreifend/gesetzliche-themen/gobd/aenderungen-vom-14-Juli-2025
- Retention 8 years (IHK Karlsruhe): https://www.ihk.de/karlsruhe/fachthemen/steuerrecht/aktuelles/neuer-inhalt4-buerokratieentlastungsgesetz-6347138
- Retention (Haufe): https://www.haufe.de/steuern/gesetzgebung-politik/viertes-buerokratieentlastungsgesetz_168_613390.html
- § 19 UStG thresholds (IHK München): https://www.ihk-muenchen.de/ratgeber/steuern/umsatzsteuer/kleinunternehmerregelung/
- § 19 UStG (Lexware): https://www.lexware.de/wissen/buchhaltung-finanzen/kleinunternehmerregelung/
- Restaurant food 7 % (Bundesregierung): https://www.bundesregierung.de/breg-de/schwerpunkte/wirksam-regieren/steueraenderungsgesetz-bundesrat-2383684
- DATEV format: https://developer.datev.de/datev/platform/en/dtvf
- DATEV interface requirements: https://developer.datev.de/datev/platform/en/schnittstellenvorgaben/dtvf
- Cash-register reporting (IHK Karlsruhe): https://www.ihk.de/karlsruhe/fachthemen/steuerrecht/aktuelles/elektronische-meldung-von-kassensystemen-6194650
- ViDA adoption (European Commission): https://taxation-customs.ec.europa.eu/news/adoption-vat-digital-age-package-2025-03-11_en
- Austria 4.9 % rate: https://www.usp.gv.at/aktuelles/newsliste/neuer_ustsatz.html
- Austria Kleinunternehmer: https://www.usp.gv.at/steuern-finanzen/umsatzsteuer-ueberblick/weitere-informationen-zur-umsatzsteuer/weitere-steuertatbestaende-und-befreiungen/kleinunternehmen.html
- Swiss QR-bill structured addresses (ZKB): https://www.zkb.ch/media/zkb/dokumente/merkblaetter/fs-strukturierte-adressen-qr-rechnung-de.pdf
- weclapp Starter package: https://www.weclapp.com/en/erp-starter/
- weclapp review (OMR): https://omr.com/de/reviews/contenthub/featurama-weclapp-cloud-erp
- Odoo editions: https://www.odoo.com/page/editions
- Odoo industry packages: https://apps.odoo.com/apps/industries?series=19.0
- JTL usability and roll-out: https://www.pragma-code.de/en/blog-leaving-jtl-wawi-erp-alternatives
- ERP comparison (vendor): https://xentral.com/en/erp-lexicon/erp-systems-comparison
- AI and ERP (McKinsey): https://www.mckinsey.com/capabilities/tech-and-ai/our-insights/the-end-of-erp-as-we-know-it-five-ways-ai-is-disrupting-erp
