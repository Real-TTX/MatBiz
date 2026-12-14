<!-- Bericht eines Lese-Agenten vom 13.12.2026 (Grundlage des Plans; Stand der Repos an diesem Tag). -->

# Desktop clients in the Mat family (Windows + macOS): findings for the MatBiz rebuild

**Basis.** Read: Matthix.Apps docs, the nine memory notes, MatDesign `docs/DESKTOP.md` and `docs/DOMAIN-PACKAGES.md` (origin/dev 631576c), MatBillDesktop **origin/dev 99c9638** and MatPaperDesktop origin/dev 1221c83 via `git show`. The local folder `Development/ThixBill` is 31 commits behind (still `src/ThixBill`, MatDesktop 0.3.2); current paths are `src/MatBill/...`. Nothing was built or run.

## 1. Desktop stack (verified)
- **.NET 10** (`global.json` 10.0.100; TFM `net10.0-windows10.0.19041.0` on Windows, `net10.0` elsewhere via `DesktopTargetFramework`).
- **Avalonia 11.3.22** (`Avalonia`, `.Desktop`, `.Themes.Fluent`, `.Headless`), reflection bindings (`AvaloniaUseCompiledBindingsByDefault=false`).
- **No MVVM framework.** Pages are `UserControl`s built in C# constructors (`Pages/DocumentPages.cs`); only shell, Settings and About are XAML. They call a **static business layer** in `<App>.Core/Business`; `BusinessException(message, field)` puts the error at the field.
- Two projects: `src/<App>` (UI) and `src/<App>.Core` (Models, Business, Files, Sources, Infrastructure, Platform, a copy of `MatCloud/`).
- **MatDesktop** is a **source copy**, not NuGet (`IsPackable=false`): `node tools/matdesktop-copy.js <project>` writes `src/<App>/MatDesktop/` plus `matdesktop.version` (SHA-256 per file). Apps hold 0.5.2; MatDesign dev is 0.5.3.
- It provides:
  - Shell: `MatWindow` (`UseOwnTitleBar`, `RestorePlacement`), `MatTitleBar`, `MatNav`/`MatNavItem`, `MatAppMenu` and `MatMac` for macOS.
  - Controls: `MatSettingRow`, `MatFormField`, `MatIcon` (Lucide sprite), `MatStateDot`, `MatFacts`, `MatCopyField`.
  - Document programs: `MatRibbon`, `MatBackstage`, `MatStatusBar`.
  - Tray, setup and instance: `MatTray*`, `MatNotification`, `MatSetupWindow`, `MatSingleInstance`.
  - Theme: `MatTheme.Install(app, new MatThemeOptions(accent))`, tokens generated from MatUi's `matui.tokens.css`.
- **Per-app copies, not shared:** `Controls/PageFrame`, `DataTable<T>`, `EntryList<T>`, `ListToolbar`, `Pager`, `ActionBar`, `FormFields`, `StatePill`, the sidebar (`BillSidebar`), and `UpdateService`.
- **Domain logic** comes as NuGet `<Product>.Domain` from GitHub Packages (`MatBill.Domain` 1.0.0; `nuget.config` source `matthix`, `NUGET_AUTH_TOKEN`).
- **MatCloud contract** is a copy (`node ../MatCloud/tools/contract-copy.js`, 1.32.0).

## 2. Client to server (verified)
- **Browser sign-in, no key copying:**
  - `POST {base}/device/start` with `{client, deviceName}` returns `{deviceCode, userCode "WXYZ-1234", verificationUrl, interval, expiresIn}`.
  - `POST device/poll` returns 428 while pending, then `200 {token, accountName}`; 400 for `access_denied` / `expired_token`.
  - One key per computer ("MatBill · ANNA-PC"); signing in again replaces it. Then `Authorization: Bearer mbk_…`.
- **API base is not uniform:** MatBill uses `/api/app/v1`, MatPaper `/api/v1`. LOGIN.md's target is `/api/apps/v1/device/start|poll` via **MatDeviceSignIn** in MatPlatform 3.0 plus a `MatDeviceClient` in MatDesktop; that step (4) is still open.
- **Feature negotiation:** MatPaper's `GET /api/v1/me` returns `features: [filing, delete, thumbnail, inbox, trash, names, mail, …]` and every capability hangs on a flag (`MatPaperAccount.Has`). MatBill has `GET /info` (server, version).
- **Sync:** `GET /changes?since=<cursor>` (up to 2000 records, `hasMore`, `full`, `deleted[]`). Records carry a GUID `id` and a `revision`; `PUT` with a stale revision returns `409 conflict` with `current`. The server assigns numbers. Errors are `{error, message}`.
- **Tokens:** `TokenStore` uses DPAPI on Windows (value in settings.json) and the macOS Keychain (service `info.schmoldt.matbill.desktop.cloud`). Keys never go to MatCloud.
- **Local state:** `%LOCALAPPDATA%\MatBill` or `~/Library/Application Support/MatBill`; `MATBILL_DATA_DIR` gives a separate instance. `matbill.db` (SQLite) lists libraries; each library has an index and cache (MatPaper: SQLite FTS5 plus file cache).
- **Offline:** `LibraryState.Offline` keeps the library open from its index.
- **Inferred:** server libraries are effectively read-only while offline; I found no write queue.

## 3. Storage modes and "Verbindungen"
- `LibraryKind`: **Folder, NetworkShare (SMB), Cloud** (local folder mirrored file by file through MatCloud collection `files`, about 1.4 MB per file), **MatBill** (server).
- Folder, NAS and cloud libraries hold readable JSON and PDF files with no database on the share. Numbers are claimed with `FileMode.CreateNew`, each device writes its own journal, and a save over another revision is refused.
- CONNECTIONS.md's fixed words: section **Verbindungen**; kinds **Dieser Computer / Ordner / NAS (das NAS, field "Freigabe") / Server ("Server verbinden") / MatCloud (no article) / MatIdentity / MatAi / Mail**; verbs **Verbinden, Anmelden im Browser, Prüfen, Neu verbinden, Trennen, Löschen** (data only); container word **Bibliothek**.
- **Code lags the doc:** `LibraryForm.cs` still says "Netzwerkfreigabe", "Entfernen" and a "MatBill" card; Settings has a "MatCloud" tab with "Abmelden" and "Benutzername". There is no "Verbindungen" page yet.

## 4. Naming and login rules for a MatBiz client
- NAMING.md: "Sobald eine Desktop- oder Mobile-App Client einer Mat-Web-App ist, trägt sie deren Namen."
- Repos: `MatBiz` (web/server), **`MatBizDesktop`**, `MatBizMobile` (`ios/`, `android/`).
- Product name is **MatBiz** everywhere (title, word mark, Start menu, Dock, launcher). "Desktop" appears only under Über: **"MatBiz Desktop 0.1.0 · Windows"** plus "für Windows und macOS".
- New apps take new identifiers: bundle `info.schmoldt.matbiz.desktop`, launcher id `matbiz`, manifest `matbiz-update.json`.
- One icon for all variants, sourced from the web repo's `branding/icon.svg` (256 grid, tile 224, radius 52, one accent).
- Catalog duty: `data/inventory/MatBizDesktop.json`, `catalog/families.json`, `node tools/build.mjs`.
- LOGIN.md: account = **e-mail**; field label "E-Mail" (or "E-Mail oder Benutzername"); devices pair through the browser; MatIdentity links by `sub` or verified e-mail. MatBiz sits in wave B (own TOTP moving to MatAccounts).

## 5. Build and release (verified in `.github/workflows/desktop.yml`)
- **Runners:** `version` on ubuntu, `windows` on `windows-latest`, `macos` on **`macos-15-intel`** (cross-publishes osx-arm64 and osx-x64), then `publish`. The Mac mini is **not** a desktop CI runner; it serves iOS builds and manual probes.
- **Channels:** `main` gives release `<major>.<minor>.<run>-<date>`, `dev` gives `nightly-<run>-<date>`, other branches build `local` and never publish.
- **Windows:** self-contained single file, partially trimmed, ReadyToRun. The exe is **its own setup** (`MatBillSetup.exe`, `--update`, `--uninstall`, per-user under `%LocalAppData%\Programs`); CI runs `MatBill.exe --self-test`.
- **macOS:** `scripts/package-macos.sh` builds the `.app`, a `.zip` for updates and a `.dmg` (`LSMinimumSystemVersion` 13.0).
- **Signing:** macOS is **ad hoc** (`codesign --sign -`), with no Developer ID or notarisation. The Windows job has no signing step and `UpdateService.cs` calls the program unsigned.
- **Updater:** rolling GitHub releases `release-channel` and `nightly-channel` with `<app>-update.json` (version, buildNumber, sha256, `packages{win-x64, osx-arm64, osx-x64}`, `installer` from `installer.json`), plus a versioned `v<version>` release.
- **MatLauncher** reads the same manifest; its entry lives in `MatLauncher/docs/catalog.json` and `AppCatalog.cs`.
- **Tests:** xunit 2.9.3 with `Avalonia.Headless.XUnit` and `Avalonia.Skia`; fakes (`FakeMatBill`, `FakeCloud`); `--blame-hang-timeout 10m` and `timeout-minutes: 25`. `--snapshot docs/images` renders every page light and dark from `SampleLibrary`.

## 6. Visual spec for mockups
Sources: `src/MatBill/MainWindow.axaml`, `MatDesktop/Controls/MatTitleBar.cs`, `MatNav.cs`, `Tokens/MatTokens.g.cs`, `Controls/BillSidebar.cs`, `PageFrame.cs`, `DataTable.cs`; list `Pages/DocumentPages.cs`, form `Pages/DocumentForm.cs`, `Pages/SettingsPage.axaml`, `Pages/AboutPage.axaml`. Reference pictures: `docs/images/main-invoices-light.png`, `main-invoice-draft-light.png` (I viewed both).

- **Window:** 1320×860 (minimum 960×600); toolkit default 1180×760.
- **Title bar:** 68 high, `Mat.Surface` (white) with a 1 px bottom border.
  - Left: 32 px logo and word mark, 20 px semibold, "Mat" in text colour and the product word in accent text. The brand block is as wide as the sidebar.
  - Centre: a ghost button with an 8 px state dot, the library name in semibold and a chevron; a spinner with scan text when busy.
  - **Windows:** caption buttons drawn by the app at top right, 46×32 each with 1 px glyphs; close hovers `#C42B1C`.
  - **macOS:** no caption buttons. The system traffic lights are vertically centred in the 68 px bar, starting 20 px from the left; the brand starts after 92 px. The app menu reads "Über MatBiz", "Einstellungen … ⌘,", "MatBiz beenden ⌘Q".
- **Sidebar:** 248 wide (210 below a 900 px window; rail 68, toggled with Ctrl/⌘+B), `Mat.NavBg` (#EEEDE9 light, #111110 dark), right border.
  - Items are icon plus label; the current item is an accent tint, never a bar. A "+" sits beside the main item.
  - Then a line, a muted 12 px group header ("Ablage") and a tree.
  - Bottom block: Export, Bibliotheken, Firma, line, Einstellungen.
  - Foot: state rows ("10 Dokumente", "Mit MatCloud verbinden"), then the link "Version 1.0.0 · release" (opens Über) and the fold button.
- **Page:** `Mat.Surface`, padding 32/24/32/20.
  - Title 26 px, muted sentence below.
  - Toolbar: search box plus ComboBoxes, 34 px high.
  - Table in a bordered card (radius 8): header row on `Surface2` in 13 px semibold muted, rows 40 high, selected row tinted with an accent outline, amounts right-aligned and bold, state pills with icon.
  - Footer: primary action (filled accent), secondary actions, a gap, then danger (red outline); pager at the right.
- **Form:** tabs with an accent underline, two-column fields with labels above, maximum width 760; action row Speichern / Ausstellen / Duplizieren / Zurück, gap, Löschen.
- **Settings:** tabs Allgemein | Bibliothek | MatCloud | Updates | Erweitert; `MatSettingRow` (title, sentence, control at the right); maximum width 880.
- **Tokens:**
  - Light: bg #F5F4F1, text #1F1E1B, muted #5D5B55. Dark: bg #151514, surface #1E1E1C, text #ECEBE6.
  - Radius 6 (cards 8); type 12 / 13 / **14** / 17 / 20 / 26 / 34.
  - Font: Segoe UI Variable Text on Windows, system font on macOS; mono Cascadia or SF Mono.
  - Appearance: System / Hell / Dunkel.
  - MatBiz's current accent is **#17b0a7** (`data/inventory/MatBiz.json`).

## 7. Pitfalls from the notes
- **Rolling channel and a remembered manifest** give "Prüfsumme stimmt nicht"; re-read the manifest before download (`FreshManifestAsync`). `UpdateService` is copied into each app.
- **macOS CI:** the job sometimes gets no runner, so a release ships without a dmg. `gh run rerun` can hang in queued; use `gh workflow run desktop.yml --ref …`, but push-gated release steps then do not publish. Always set `timeout-minutes`.
- **Avalonia.Headless hangs:** a dead dispatcher `SynchronizationContext`, or a static `SemaphoreSlim` awaited across the UI context. Fix in `TestApp` (`SetSynchronizationContext(null)`, collect `UnhandledException`) and wrap the locked part in `Task.Run`.
- **Claude's shell is MSIX-virtualised:** installs, HKCU writes and new AppData folders made from it are invisible to the real system. Install for the user through a scheduled task and verify by WMI.
- **Mac mini:** `screencapture` over SSH fails; an Avalonia app must photograph its own window. `--snapshot` works but shows no traffic lights.
- **Never launch Edge or Chrome;** render icons with resvg or Playwright's headless shell.
- **Avalonia:** a control cannot have two parents; build it once and switch visibility.
- **Never reuse old GitHub repo names;** local folders still carry the old Thix names.
- **Earlier decisions now reversed by this request:** memory holds "MatBiz zurückgestellt" (12.12.).

## Implications for the MatBiz rebuild
- Create `MatBizDesktop` from the MatBillDesktop scaffold: two projects, MatDesktop copy (0.5.3), `desktop.yml`, `package-macos.sh`, self-setup exe, SelfTest, Snapshot, `SampleLibrary`, fakes.
- Put ERP rules in NuGet **`MatBiz.Domain`** (one per module is possible), shared by server, desktop and the MatCloud module; never copy logic.
- An ERP needs a module-driven sidebar. `MatNav` has no groups or module toggles (BillSidebar is hand-built), so plan a data-driven nav in MatDesktop, fed by the server's capabilities, with a rail.
- Follow the MatPaper pattern: one `/me` or `/info` answer with `features[]` and enabled modules decides what the client shows. Disabled modules disappear, and the business layer enforces it.
- Use the standard sync shape: GUID ids, `revision` with 409, a `/changes` cursor feed, and server-assigned numbers.
- Promote `PageFrame`, `DataTable`, `EntryList`, `ListToolbar`, `ActionBar` and `FormFields` into MatDesktop before MatBiz multiplies them across ten or more modules. Add a line-item grid (`LineEditor`) and a master-detail layout.
- Build the "Verbindungen" page with the CONNECTIONS.md words from day one (Server, MatCloud, MatIdentity, Mail, MatAi) and label sign-in "E-Mail".
- For mockups, use the 68 px title bar, 248 px sidebar and the token colours above. The Windows and macOS variants differ only in caption buttons versus traffic lights and the 92 px brand offset.
- Budget for the lack of code signing and notarisation (Gatekeeper and SmartScreen prompts) and for flaky macOS runners.
- Small-agent work packages map cleanly: one module is Domain package + API + list page + form page + fake-server tests + snapshots.

## Open questions
- Should MatBiz Desktop be a **server-only client**, or also offer Ordner / NAS / MatCloud libraries like MatBill Desktop? File-based claims fit invoices; stock movements across several computers are much harder without a server database.
- Should device sign-in wait for **MatDeviceSignIn / MatAccounts (MatPlatform 3.0, open)**, or should MatBiz ship a seventh own `/device/*` copy first?
- What is the relationship to MatBill: does MatBiz's invoice module reuse `MatBill.Domain` (ZUGFeRD, numbering), or replace MatBill?
- Stay with code-behind and static services for an ERP-sized UI, or introduce view models and a real data grid?
- Is offline writing with a queue required for server libraries? Today there is none.
- Keep the accent #17b0a7 and the name "MatBiz", and should the desktop app get a MatCloud app id of its own?
