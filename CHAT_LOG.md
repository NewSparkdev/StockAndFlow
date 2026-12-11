# Stock & Flow — Project Work Log

> Running log of what's been done on this project, so it can be referenced later.
> Branch for all this work: **`maui-migration`** (base: `main`).
> **Releases ship from `worktree-onboarding`** (checked out at `.claude/worktrees/onboarding`) —
> it carries the CI workflows, version number, EF compiled model, and all `v*` tags.
> Last updated: **2026-11-12** — both stores live (Android production, iOS 1.1.12); all 3 Apple IAPs approved; 1.1.13 submitted to review on both stores (iOS build 53, Android 42).

---

## 1. The big picture — what this project became

**Stock & Flow** started as a **Windows-only WPF** inventory-management app (inventory,
sales, expenses, reports, Shopify sync, PDF invoices, Excel export).

The goal of this effort: **turn it into a mobile app for iPhone + Android while keeping the
Windows desktop app working** — from a single shared codebase.

**Approach chosen:** extract the shared logic into a portable **`StockAndFlow.Core`** library,
then add a **.NET MAUI** app (`StockAndFlow.Mobile`) for iOS/Android/Windows alongside the
existing WPF app. Both apps reference the same Core.

### Solution layout now
| Project | Target | Role |
|---|---|---|
| `StockAndFlow.Core` | `net10.0` | Models, Services, ViewModels, EF Core + SQLite data layer, platform abstractions. **All shared logic.** |
| `StockAndFlow` | `net10.0-windows` | The original **WPF desktop** app (now UI-only, references Core). |
| `StockAndFlow.Mobile` | `net10.0-android` (+ `-windows`) | The new **.NET MAUI** app. iOS target removed so it builds on Windows — re-add on a Mac. |
| `StockAndFlow.Tests` | `net10.0-windows` | xUnit tests. |

---

## 2. Status at a glance (2026-08-01)

| Area | Status |
|---|---|
| Core extracted, WPF re-wired, full solution builds | ✅ Done |
| MAUI app builds + runs on Android emulator | ✅ Done |
| All mobile screens (dashboard, inventory, sales, expenses, reports, settings, export/import) | ✅ Done |
| Modern UI (light/dark, design tokens, adaptive) — mobile **and** WPF | ✅ Done |
| Record-sale → **customer invoice (PDF)** → Share | ✅ **Works on mobile + desktop** |
| Excel export → Share | ✅ Verified on emulator |
| Image picker | ✅ Verified on emulator |
| Release/trimmed Android build | ✅ Verified |
| App identity: id, name, branded icon/splash | ✅ Done |
| Tests | ✅ 72/72 unit tests pass (perf suite excluded from CI) |
| Customer management (add/edit/select on sale) | ✅ Done |
| Sales-tax default, low-stock alerts | ✅ Done |
| Barcode scanning (camera, ZXing.Net) — mobile + WPF USB | ✅ Done |
| Bill of Materials (BOM / recipe) — WPF + mobile | ✅ Done |
| Friendlier field wording + tappable "?" help on inventory setup | ✅ Done (v1.1.3) |
| Track items by weight/volume (oz, lb, g, kg, …) with decimal stock | ✅ Done (v1.1.3) |
| "Your cost" auto-calculated from BOM + separate extra-costs field | ✅ Done (v1.1.4) |
| Unit test suite (BOM cascade, adjustments, sales-by-weight, DB migration) | ✅ 72 tests passing |
| GitHub Actions CI — unit tests on every push | ✅ Added, passing |
| GitHub Actions CI — Android (Google Play internal) | ✅ Passing (v1.1.4) |
| GitHub Actions CI — iOS (TestFlight) | ✅ Passing (v1.1.4) |
| Android testers (5) — Google Play internal | ✅ All active, v1.1.4 available |
| iOS testers (4) — TestFlight | ✅ v1.1.4 uploaded |
| Real-hardware QA, store accounts/listings | ⛔ Needs user resources |

---

## 3. Commit history on this branch (newest first)

| Commit | What it did |
|---|---|
| `c49caff` | *(onboarding)* Merge everything; **regenerate compiled model**; bump to **v1.1.6** |
| `081df97`–`c2d3aeb` | Bulk label sheet PDF + in-app barcode how-to; duplicate-barcode prevention; real-data SKU cleanup |
| `c1ab314` | Barcode label generation; decoding extracted to a tested Core service (fixed platform pixel-format + UTF-8 QR bugs) |
| `7dac541` | Units on invoice lines (`Sale.UnitOfMeasure`, captured at sale time) |
| `ed68d61` | Invoice totals/notes no longer run off the page; footer on every page |
| `28f2d9a` | Excel backup data loss (5 fields) + mobile import crash-after-commit; first export/import tests |
| `652926b` | Fix Shopify order import crash (nested transaction — orders could never import) + make syncs diagnosable |
| `21d66af` | Fix Shopify sync (was silently broken: PascalCase parsing of snake_case JSON = no-op syncs, no config UI, sunset API version, no pagination, order dedup never worked) + Shopify settings UI on both platforms. ✅ **Live-verified against a real dev store 2026-08-02** (see §4.18) |
| `897342b` | Invoices: render business logo + per-field display toggles (entity changed — compiled model regenerated in `c49caff`) |
| `95f9e89` | Fix upgrade crash for pre-customer DBs: migrate `Sales.CustomerId` + `Customers` table |
| `60a9dfb` | Harden credential encryption: AES-GCM + "enc1:" marker, resilient key init, mobile migration, backup exclusions |
| `30bd0db` | WPF parity: unit-of-measure picker, extra-costs field, BOM cost breakdown |
| `e8e759c` | *(onboarding)* Merge BOM cost auto-calc; regenerate compiled model; bump to **v1.1.4** |
| `327b3ab` | Auto-calculate "Your cost" from BOM, with separate extra-costs field |
| `48fdb6f` | Add database migration tests (were silently excluded by `Data/` gitignore rule) |
| `7f93688` | Measure-by-weight option, friendlier labels + "?" help icons, test suite, tests CI |
| `a2c60c3` | *(onboarding)* Regenerate stale EF compiled model; align EF 10 packages; bump to **v1.1.3** |
| `56406cd` | Add Bill of Materials (BOM) feature for inventory items |
| `aaf7bcb` | iOS workflow: always build on workflow_dispatch (manual trigger bypass) |
| `8784c05` | iOS workflow: skip macOS build when only CI/version files changed |
| `327a38a` | Fix Android CI: add jarsigner signing step; bump to v1.1.2 |
| `f965afc` | Fix BOM details page crash on Android: marshal UI to main thread |
| `1f85362` | BOM dark mode: fix invisible text on details page + edit picker/entry |
| `e8acbd1` | BOM UX: invisible item text, huge layout, non-functional Add button (iOS + Android) |
| `fd22345` | Fix BOM: save crash, cross-thread collection crash, invisible item text |
| `808cee8` | Bump version to 1.0.7; add GitHub Actions Android + iOS CI workflows |
| `baaacf6` | Fix Settings modal and customer card visibility on Android |
| `b787f1e` | WPF: add USB barcode scanner support to Record Sale dialog |
| `444eb3d` | Barcode scanning: real camera + ZXing.Net decode via MediaPicker |
| `91a6997` | Phase 1: customers, sales-tax default, low-stock alerts, barcode scaffold |
| `4354b3f` | **Fix mobile invoices: render PDFs with SkiaSharp instead of QuestPDF** |
| `1852ec8` | Update release checklist: export + image picker verified on emulator |
| `541f690` | Invoice-on-mobile wiring, dark sidebar drawer, release scaffolding |
| `7dfcc3b` | Phase 3: real app identity, branded icon/splash, iOS permission strings |
| `2a2ac38` | Make Release/trimmed builds correct: root `StockAndFlow.Core` for the trimmer |
| `74cca87` | Fix LoadTests teardown: clear SQLite pool before deleting temp db |
| `6e5aa06` | Fix list-item tap-to-details and stray selection highlight |
| `5fb0a81` | Modernize the flyout drawer (Material-3 style) |
| `63c9045` | Modernize WPF desktop UI to match the mobile app's design language |
| `f0b6f31` | Modern, adaptive UI: design tokens, metric-tile dashboard, dark mode |
| `8635420` | Deferred trio: numeric input, swipe actions, dark-mode theming |
| `590f17e` | QOL pass: correctness fixes + mobile UX gaps |
| `91cc4eb` | Opt out of Android 15 edge-to-edge enforcement (fix status-bar overlap) |
| `2b3d7f4` | Make Android status-bar icons light so they're legible on the purple bar |
| `13b4e2d` | Fix list-row selection highlight bleeding past the card border |
| `cf727b8` | **Add .NET MAUI mobile app sharing a Core library with the WPF app** |
| `38d67b0` | Initial commit: Stock & Flow inventory management system |

*(Branch totals vs `main`: ~167 files changed, ~11,245 insertions, ~999 deletions.)*

---

## 4. What was done, in detail (by theme)

### 4.1 Shared-library extraction (Phase 0)
- Created `StockAndFlow.Core` (`net10.0`) holding all Models, Services, ViewModels, and the
  EF Core + SQLite data layer.
- Introduced **platform abstractions** (namespace `StockAndFlow.Platform`): `IDialogService`,
  `IFilePickerService`, `IPathProvider`, `ICredentialProtector`, `IEditorPresenter`, plus a static
  `UiDispatcher` for cross-thread UI marshaling. WPF and Mobile each supply their own implementations.
- Replaced WPF's `CommandManager`-based command re-query (Windows-only) with a portable
  `RelayCommand`/`IRelayCommand` + reflection-based re-query in `ViewModelBase`.

### 4.2 The MAUI mobile app (Phases 1–2)
- New `StockAndFlow.Mobile` MAUI project; DI via `Microsoft.Extensions.DependencyInjection`.
- **All screens built**: metric-tile dashboard, inventory/sales/expenses/adjustments lists
  (swipe edit/delete, tap-for-details, search, date filters, low-stock badge), add/edit/detail
  pages, record-sale cart, business settings, export/import, and LiveCharts charts on Reports.
- **Navigation**: hamburger **flyout drawer** (dark "sidebar" style) — chosen over a bottom tab
  bar because 6 sections overflowed Android's 5-slot bar into an ugly "More". (A later hybrid kept
  bottom tabs for the top 5 + the drawer.)
- Startup hardened: DB init moved off the UI thread behind a loading page (was causing an ANR).

### 4.3 Modern UI / dual-app design (mobile + desktop)
- Shared design language: brand purple `#512BD4`, surface tokens, rounded cards, light/dark via
  `AppThemeBinding`. Adaptive layouts.
- WPF desktop got a matching `ModernTheme.xaml` (restyled window, buttons, inputs, DataGrid, tabs).

### 4.4 Deployment-readiness
- **Release/trimmed Android build fixed**: `<TrimmerRootAssembly Include="StockAndFlow.Core"
  RootMode="all" />` so EF Core + the reflection-based command re-query survive trimming/AOT.
- App identity: ApplicationId **`com.stockandflow.app`**, title **"Stock & Flow"**, branded
  icon + splash (bars + arrow glyph, replaced the default ".NET"), iOS photo/camera usage strings.
- Release scaffolding: `build-release.cmd` / `build-release.sh` (signed `.aab` via env-var
  keystore secrets), `RELEASE_CHECKLIST.md`, `MOBILE_MIGRATION_PLAN.md`, `global.json` (SDK pin).
- **Secrets safety**: `.gitignore` excludes keystores/certs (`*.keystore`, `*.jks`, `*.p12`,
  `*.mobileprovision`, `*.cer`, …); signing secrets are passed via env vars
  (`SF_KEYSTORE/SF_KEYALIAS/SF_STOREPASS/SF_KEYPASS`), never committed.

### 4.5 Customer invoices — fixed for mobile (2026-06-20, commit `4354b3f`)
- **Problem found on the emulator:** invoice generation crashed/failed on Android. Root cause:
  **QuestPDF ships its own native Skia build (`libQuestPdfSkia.so`) that depends on
  `libstdc++.so.6`**, which isn't in Android's linker namespace → `dlopen` fails. **QuestPDF is
  desktop/server-only and cannot run on Android/iOS.**
- **Fix:** removed QuestPDF entirely; rewrote `InvoiceService` to render PDFs with
  **SkiaSharp `SKDocument.CreatePdf`**. SkiaSharp's `libSkiaSharp` is already present on every
  head (it renders the LiveCharts charts), so **one renderer now serves Windows + Android + iOS**.
- Also improved the invoice totals to show a proper **Subtotal / Tax / Total** breakdown
  (the old version showed subtotal == total).
- **Verified end-to-end on the Android emulator:** business settings → stocked item → record sale
  → "Generate invoice? Yes" → 55 KB PDF generated in app cache → **Share sheet opened**. Pulled
  the PDF off the device and confirmed correct, professional layout with **selectable text**.
- Added `InvoiceServiceTests` (2 tests, passing) covering desktop rendering.

### 4.6 Branding polish — icon, splash & loading screen (2026-07-01)
- **Root-caused a "shows .NET" report on the emulator:** the app on the device was a *stale build
  under the default template id* `com.companyname.stockandflow.mobile` (generic ".NET" launcher
  icon). The current build uses `com.stockandflow.app` with the branded icon, so a plain redeploy
  would install *alongside* the old one. Fix = uninstall the old package, `rm -rf bin obj` (so the
  resizetizer regenerates mipmaps), rebuild. Icon source (`Resources/AppIcon/appiconfg.svg`, bars +
  arrow on `#512BD4`) was already correct — this was purely a stale-install / launcher-icon cache.
- **Sharpened the growth arrow** in the logo glyph: the old arrowhead was a small crude triangle
  not aligned to the line direction, drawn at `opacity="0.85"` (which read as blunt/faint). Replaced
  with a properly aligned, full-opacity arrowhead (shaft trimmed so the point forms a clean tip).
  Applied to both `Resources/AppIcon/appiconfg.svg` and `Resources/Splash/splash.svg`.
- **Branded the DB-init loading page** (`App.xaml.cs` → `BuildLoadingPage`): was a bare spinner +
  "Loading Stock & Flow…" label; now a centered logo (128×128) + bold "Stock & Flow" wordmark +
  spinner. New `Resources/Images/logo.svg` (glyph cropped to a square viewBox) flows through the
  `MauiImage` pipeline like the tab icons.
- **Native splash** (`Resources/Splash/splash.svg`) already had the glyph but with the old blunt
  arrow — updated to the sharpened arrow so branding is consistent across all three cold-start
  moments: **native splash → loading page → launcher icon**.
- Emulator-verified all three (screenshots): sharp logo on the native splash (no blank-purple
  flash), the branded loading page, and "Stock & Flow" + branded icon in the app drawer.
- **Drawer flyout header** (`AppShell.cs` → `BuildHeader`): replaced the "S&F" text avatar with the
  logo in a rounded app-tile badge (60px, subtle ring), and reworked the layout — was a 184px header
  with everything jammed at the bottom (dead space up top); now a 150px header with the badge +
  "Stock & Flow" title + "Inventory & sales" subtitle in a horizontal row, centered.

### 4.7 Settings restructure + Export/Import UX (2026-07-01)
- **Problem:** tapping the dashboard "Settings" toolbar item opened the Business-info form directly;
  it should be a menu. **Fix:** new `Pages/SettingsPage.xaml(.cs)` — a settings menu with grouped,
  tappable rows (icon chip + title + subtitle + chevron), themed with the shared tokens
  (`SurfaceLight/Dark`, `OnSurface`, `ListCard`) for light/dark. Sections: **BUSINESS** → Business
  Settings, **DATA** → Export & Import, **ABOUT** → About (shows `AppInfo` version). `MainPage`'s
  Settings toolbar now opens this menu; each sub-page is pushed as its own modal (Export/Import is
  also reached from Reports, so its open/close was left untouched).
- **Row icons:** started as emoji, then swapped for **monochrome white SVGs** on solid `#512BD4`
  tiles (`settings_business.svg`, `settings_data.svg`, `settings_about.svg`) — a single-color SVG
  can't contrast both the light and dark chip backgrounds, so white-on-purple (matching the drawer
  badge / app icon) reads cleanly in both themes.
- **Export/Import "no way back" report:** tapping *Import from Excel* opens Android's system file
  picker (Google's DocumentsUI), which lands on an empty "Recent / No items" screen with **no
  on-screen Cancel** — users felt stranded. The system back gesture *does* return to the app
  (verified: focus returns to `MainActivity`), but it's not discoverable, and **an app cannot add a
  Cancel button to the system picker.** Mitigations in `Pages/ExportImportPage.xaml(.cs)`:
  - **File-type filter** (`FilePickerFileType`, xlsx MIME) so the picker browses spreadsheets only.
  - **Export now saves to a predictable `Downloads/Stock & Flow` folder** (Android 10+ via MediaStore
    — no permission; Windows via `%USERPROFILE%\Downloads`; iOS/older falls back to the Share sheet),
    and shows an "Export saved" dialog with the location + **Share**/**Done** options.
  - **Import hint text** telling users to use the picker's ☰ menu → Downloads › Stock & Flow, and
    that **Back** cancels and returns.
  - Emulator-verified the full round-trip: export writes to `/sdcard/Download/Stock & Flow/…xlsx`,
    and that file is then findable in the import picker.

### 4.8 Customer management + sales-tax + low-stock alerts (2026-07-xx, commit `91a6997`)
- **Customer model** added to Core: name, email, phone, address. Full CRUD via `CustomerService`.
- **Record Sale** now lets users attach a customer to a sale (picker, optional). Customer name
  appears on generated invoices.
- **Sales-tax default** in Business Settings — persisted, applied automatically to new sales.
- **Low-stock alerts** badge on the dashboard tile when any item is below `MinimumStockLevel`.
- **Barcode scaffold** added as groundwork for the scan feature (§4.9).
- WPF and MAUI both updated; Android-specific fix for customer card visibility and Settings modal
  (commit `baaacf6`).

### 4.9 Barcode scanning (2026-07-xx, commits `444eb3d`, `b787f1e`)
- **Mobile (Android + iOS):** real camera capture via `MediaPicker.CapturePhotoAsync`; image
  decoded with **ZXing.Net** (`BarcodeReader`). Scanned value populates the SKU/Barcode field on
  Add/Edit Inventory and pre-fills search on Record Sale.
- **WPF desktop:** USB HID barcode scanner support. Scanners appear as keyboards, so the Record
  Sale window's barcode box takes focus and `Enter` fires the SKU lookup.
  *(Correction 2026-08-02: this entry previously described 50 ms keystroke-timing detection —
  no such logic exists in the code, and none is needed for a real scanner.)*

### 4.10 Bill of Materials / Recipe feature (2026-07-xx, commits `fd22345`–`f965afc`)
A "finished good" inventory item can now declare which other items it consumes per unit sold
(e.g. "Box of 12" deducts 12 units of the raw component).

**Data layer (`StockAndFlow.Core`):**
- `BomComponent` model: `FinishedItemId`, `ComponentItemId`, `QuantityPerUnit`.
- `BomService.GetComponentsForItemAsync` / `SaveComponentsAsync`.
- `SQLiteDataService._tableNames` extended with `{ typeof(BomComponent), "BomComponents" }` —
  this was missing on first release, causing every BOM save/load to throw.

**ViewModel (`AddEditInventoryViewModel`):**
- `AvailableComponents` (all items except itself), `BomComponents` (current list), `PendingComponent`,
  `PendingQty`, `AddBomComponentCommand`, `RemoveCommand` on each entry.
- Collection mutations wrapped in `UiDispatcher.Run()` — without this, Android crashed on
  cross-thread `ObservableCollection` writes after `await`.

**WPF (`AddEditInventoryDialog.xaml` / `InventoryDetailsDialog.xaml.cs`):**
- BOM section in the edit dialog: ComboBox + qty TextBox + "Add" button + `ItemsControl` list.
- Details dialog shows the BOM components list.

**MAUI (`AddEditInventoryPage.xaml/.cs` + `InventoryDetailsPage.xaml/.cs`):**

Several bugs hit and fixed during iOS + Android testing:

| Bug | Root cause | Fix |
|---|---|---|
| Huge empty BOM area | `CollectionView` inside `ScrollView` takes infinite height | Replaced with `VerticalStackLayout` + `BindableLayout` |
| Add button did nothing on iOS | `Picker.SelectedItem` two-way binding unreliable when `ItemsSource` loads async; `CanExecute` stayed false | `SelectedIndexChanged` + `Clicked` code-behind; bypass Command binding |
| BOM item names invisible (add page) | `TextColor` not set; background forced white | Explicit `TextColor="#212121"` on labels |
| Dark mode: Picker/Entry text invisible | `BackgroundColor="White"` set explicitly; iOS dark mode kept text white | Removed `BackgroundColor`; kept `TextColor="#212121"` |
| Dark mode: BOM item names invisible (details page) | `BomDisplayRow` private record stripped by iOS IL trimmer; `QuantityDisplay` had hardcoded dark-blue colour | Rebuilt rows imperatively in code-behind (no DataTemplate binding); adaptive `qtyColor` (#3949AB light / #9FA8DA dark) |
| Android crash on details page | `BomList.Add()` and `IsVisible` called from thread-pool thread after `await` | Wrapped all View mutations in `MainThread.BeginInvokeOnMainThread()` |

### 4.11 GitHub Actions CI/CD (2026-07-22–23)
Two workflows added to the `worktree-onboarding` branch, triggered on `v*` tags:

**`android-build.yml`** (Ubuntu runner, ~4 min):
- `dotnet publish -f net10.0-android -c Release` with `AndroidKeyStore=true` + secrets.
- Explicit `jarsigner` signing step after locating the AAB — `dotnet publish` produces an
  unsigned intermediate `.aab`; the `find` command picked that up, causing Google Play to
  reject it as unsigned. Fix: sign in-place with `jarsigner` before upload.
- Uploads to **Google Play Internal Testing** via `r0adkll/upload-google-play@v1`.
- Build number = `github.run_number + 10`.

**`ios-build.yml`** (macOS runner, ~35 min):
- Imports P12 certificate + provisioning profile from secrets into a temp keychain.
- `dotnet publish -f net10.0-ios -c Release -r ios-arm64 -p:ArchiveOnBuild=true`.
- Uploads IPA to **TestFlight** via `fastlane pilot`.
- **Smart skip gate (added 2026-07-23):** a cheap Ubuntu `check` job runs first; if the only
  changes since the last tag are workflow files (`.yml`) or the csproj version bump (no `.cs`,
  `.xaml`, or resource files changed), the macOS `build` job is skipped entirely. This prevents
  spurious 35-minute TestFlight builds when only Android CI is being fixed.
- `workflow_dispatch` always bypasses the skip gate and forces a build.

**Version history:**
| Tag | Notable change |
|---|---|
| v1.0.4–v1.0.6 | Initial CI runs / signing setup |
| v1.0.7 | First public CI run |
| v1.0.8 | BOM save crash + cross-thread fix |
| v1.0.9 | BOM UX (layout, item text, Add button) |
| v1.1.0 | Dark mode BOM text fixes |
| v1.1.1 | Android details page threading fix |
| v1.1.2 | Android CI: jarsigner signing fix |

### 4.12 Tester onboarding — Android & iOS (2026-07-24)

**Android (Google Play internal testing):**
- Added 5 testers to the "Internal Testers" email list in Play Console:
  `Mutilatedteddy@gmail.com`, `j1gamer4life@gmail.com`, `josephsnyder16@gmail.com`,
  `luvolanetwork@gmail.com`, `walterquirinzierer@gmail.com`.
- Opt-in link: `https://play.google.com/apps/internaltest/4701554811649357203`
- Key gotcha: Play Console does NOT email the link — testers must open it on Android while
  signed into the listed Gmail account in the Play Store. Propagation can take up to ~1 hour
  after a new address is added.
- Investigated "try again" error: root cause was propagation delay, not a config issue. All 5
  eventually gained access after waiting.
- Briefly unchecked the email list (to test open access) — this set the track to **Inactive**
  (no testers = no access). Immediately restored. Lesson: the email list IS the access control
  for internal testing; removing it kills the track.

**iOS (TestFlight):**
- Internal Testers group in App Store Connect has 4 members:
  - `j.jointer@me.com` (Jason Jointer) — Installed 1.1.2 (40)
  - `alwayzsmilin00@gmail.com` (Shamika Jeffery) — Installed 1.1.2 (40)
  - `ebbygirl05@yahoo.com` (Ebone Ridley) — Invited (pending acceptance)
  - `bakerjustin171@gmail.com` (Justin Baker) — Invited (pending acceptance)
- Build #30 was triggered via `workflow_dispatch` (not a tag push) to avoid spurious Android CI
  trigger. v1.1.0 and v1.1.1 iOS builds were both killed by the `cancel-in-progress` concurrency
  group when the next tag was pushed, leaving TestFlight stuck at v1.0.9.
- TestFlight internal testing is email-only — no public link or redemption code. Apple sends from
  `no_reply@email.apple.com`; the email does not show the developer's personal address.

### 4.13 Tester-feedback UX: friendlier wording + tap-for-help (2026-08-01, shipped in v1.1.3)
- Testers said inventory setup was confusing — "cost/unit vs sale price vs quantity vs min stock
  level". Renamed everywhere on mobile: **Your cost (each)**, **Selling price (each)**,
  **How many in stock**, **Low stock alert** (and "Profit on each one sold").
- New reusable `HelpIcon` control (`StockAndFlow.Mobile/Controls/HelpIcon.cs`) — small tappable
  "?" circle (theme-aware, accessible) that opens a native alert with a plain-language
  explanation + concrete example. Added to all four fields (and later the measurement picker
  and extra-costs field). Help text lives in the ViewModel so it adapts to the item's unit.

### 4.14 Measure items by weight/volume (2026-08-01, shipped in v1.1.3)
- Candle-business testers wanted e.g. **90 oz of wax** instead of a count. New per-item
  **"How do you measure this item?"** picker: by count (default) or oz / lb / g / kg / fl oz /
  ml / L. Labels, help text, prices ("$0.30 / oz"), and low-stock alerts become unit-aware.
- **Quantities are now `decimal` end-to-end** (stock on hand, min level, sale quantity,
  adjustments, cart, reports, Excel) — fractional amounts like 2.5 oz work everywhere.
  `UnitOfMeasure` column auto-migrated (`DEFAULT 'each'`); old integer data reads back exactly.
- Fixed on the way: BOM deductions were **rounded to whole numbers** (a candle using 2.5 oz
  deducted 3 oz per sale). Now exact.
- BOM policy decision: component deductions **always follow a recorded sale**, going negative
  rather than silently skipping when stock runs short (`AdjustQuantityAsync` gained
  `forceAllowNegative`); and **editing a sale now cascades the quantity delta to BOM
  components** (previously only the finished good was adjusted).

### 4.15 Automated testing + the bugs it immediately caught (2026-08-01)
- Test project had been **broken since the BOM commit** (constructor change, never compiled)
  — nothing ran it. Fixed, then expanded 33 → **72 tests**: BOM cascade/restore, adjustment
  record/delete reversal, low-stock alert edges, selling by weight, sale-edit inventory deltas
  (drives the real `EditSaleViewModel`), and **real-file SQLite migration tests** (legacy
  schema → migrate → verify every value survives; fractional round-trip; idempotency).
- New CI workflow `.github/workflows/tests.yml`: runs the suite on **every push** to any
  branch (windows-latest; builds only the test chain, no MAUI workloads; Performance excluded).
- **The migration tests caught a shipping data-corruption bug on the release branch**: the EF
  **compiled model** (added for the iOS AOT startup fix; `UseModel(...)` bypasses
  `OnModelCreating`) was stale — it still had `int` quantities (90.5 oz stored as **90**) and
  was **missing the BomComponent entity entirely**. Regenerated via
  `dotnet ef dbcontext optimize --output-dir CompiledModels --namespace
  StockAndFlow.Data.CompiledModels` (run in `StockAndFlow.Core`). **Rule: regenerate the
  compiled model on every entity/property change before releasing.**
- Also fixed: release branch's WPF + test projects were on EF 9 packages while Core was on
  EF 10 (solution didn't build; invisible because CI only built Mobile).

### 4.16 "Your cost" auto-calculates from the BOM (2026-08-01, shipped in v1.1.4)
- With a BOM attached, **Your cost = materials + extras** and the field becomes read-only:
  - **Materials cost** = Σ(component cost × amount used), recalculated live as components are
    added/removed and refreshed from current component prices when the editor opens.
  - **"Extra costs per item (labor, packaging)"** — new user-owned field, persisted as
    `InventoryItems.ExtraCostPerUnit` (auto-migrated, default 0). The app never modifies it,
    so price refreshes can't clobber a labor markup (the "annoying" problem, solved
    structurally by giving each number its own field).
- BOM box shows the breakdown (materials / extras / total) and each component row shows its
  amount with units + cost contribution ("Wax × 2.5 oz  $0.75").
- Merge to the release branch hit a real conflict in `AddEditInventoryPage.xaml` — onboarding's
  version uses BindableLayout (CollectionView-in-ScrollView crash fix) + dark-mode-safe colors;
  resolved by keeping that structure and weaving the new UI in (with `AppThemeBinding` on the
  new caption).

### 4.17 Releases v1.1.3 + v1.1.4 (2026-08-01)
- Both released via the flow: commit on `maui-migration` → merge into `worktree-onboarding` →
  regenerate compiled model (when the EF model changed) → bump `ApplicationDisplayVersion` →
  tag `vX.Y.Z` → push tag (triggers both platform builds).
- **v1.1.3**: friendlier labels + help icons, measure-by-weight, BOM fixes, compiled-model fix,
  test suite + tests CI. **v1.1.4**: BOM cost auto-calc + extra-costs field.
- Both times: Android → Google Play Internal Testing (automatic), iOS → TestFlight (automatic
  upload; Apple processing ~10–30 min). CI runs monitored via the public GitHub API
  (`gh` CLI now installed for next time).

### 4.18 Shopify sync: fixed, given a UI, and live-verified (2026-08-02, commit `21d66af`)
**The feature had never worked.** Four defects, none of which would ever surface as an error:
1. DTOs parsed Shopify's snake_case JSON with .NET defaults (PascalCase, strict) → every
   response deserialized into empty objects → sync reported **"completed successfully" while
   syncing nothing**.
2. **No configuration UI existed on any platform** — the WPF "not configured" alert pointed at
   Business Settings fields that don't exist. Credentials could not be entered at all.
3. API version pinned to `2024-01`, sunset by Shopify in early 2025; no pagination (50-product
   ceiling).
4. Imported orders never got `ShopifyOrderId` stamped on the sale — the dedup key — so every
   sync would have **re-imported all orders as duplicate sales and re-deducted inventory**.

Fixes: explicit `JsonPropertyName` mappings + numbers-from-strings; nullable line-item
product/variant ids (null for custom items); API version `2026-01` as a documented const;
Link-header pagination at 250/page; order-id stamping; connection test now validates the body
parses as a shop (wrong store names return HTML 200s); per-request auth headers instead of
mutating a static `HttpClient.BaseAddress` (throws after first use — credentials could never be
changed at runtime); store-name normalization (`https://x.myshopify.com/admin` → `x`);
injectable `HttpMessageHandler` for tests. **13 new tests** against real-shape Shopify JSON.

New **Shopify Sync** settings screen on both heads (shared `ShopifySettingsViewModel`):
enable toggle, store name + token with help text, Test Connection, Sync Now, live status.

**Live verification (2026-08-02)** — Shopify Partners → Dev Dashboard:
- Dev store **`stockandflow-test.myshopify.com`** (Basic plan, sample data), org NewSpark.dev.
- Custom app **"Stock & Flow"**, installed, scopes `read_products`, `read_orders`,
  `read_inventory`, `write_inventory`. Admin API token is single-reveal — held by the user only.
- ✅ Test Connection → connected. ✅ Sync Now → **real products appear in Inventory**.
- ✅ Bonus proof of the credential work: the token is on disk as `enc1:`-prefixed DPAPI
  ciphertext in `Data/settings.json` — the hardening from `60a9dfb` working on a real secret.
- ✅ **Order→sale sync live-verified** after fixing a 5th bug the live test exposed (commit
  `652926b`): a test order placed in the dev store imported as a sale — Selling Plans Ski Wax
  ×2 @ $24.95, `ShopifyOrderId` stamped. **The bug: `SyncOrdersAsync` opened a transaction and
  `RecordSaleAsync` opens its own → SQLite "connection is already in a transaction" → every
  order import threw, always.** Orders were fetched and parsed fine; the failure was one step
  later, at the write.
- 🚩 **The unit tests missed it because `InMemoryDataService` allowed nested transactions.**
  The fake now throws exactly like SQLite; with that fidelity fix the order test fails first,
  then passes. Lesson: a test double that is more permissive than the real dependency will
  certify broken code.
- ✅ **Stock ownership settled (commit `1815277`): Stock & Flow owns the count.** Investigating
  the reported double-deduction found a worse bug on the same line — `SyncProductToInventoryAsync`
  copied Shopify's `inventory_quantity` into `QuantityOnHand` on **every** sync. Shopify only
  knows its own orders, so **selling 5 at a market (10 → 5) and then syncing put the count back
  to 10** — silently resurrecting sold stock for exactly the multi-channel maker this app targets.
  The double-deduction was the same line from the other side (sync pulled Shopify's decremented
  8 down, then order import deducted 2 more → 6). Removing the overwrite fixes both with no
  special-casing:
  `both 10 → online order 2 → Shopify 8, local 10 → sync (count untouched) + order imported −2 →
  local 8 == Shopify → market sale 1 → local 7 → push → Shopify 7.`
  - Routine sync updates **name/price/SKU only**; new products still take Shopify's count as
    their opening figure.
  - `SyncProductsAsync(adoptShopifyStockLevels: true)` + **"Use Shopify's stock counts"** button
    for a deliberate stock-take adoption (confirms first — it discards in-person sales).
  - `PushStockLevelsToShopifyAsync` sends counts up so the storefront stops overselling; opt-in
    via `AppSettings.PushStockLevelsToShopify`.
  - `UpdateInventoryQuantityInShopifyAsync` swallowed its own exceptions, so a bulk push counted
    every failure as a success — now returns bool and rethrows for the bulk caller.
- Gotcha for next time: the WPF app keeps its SQLite data in an uncheckpointed WAL while running,
  so the DB can't be inspected externally until the app exits cleanly — verify through the UI.

### 4.19 Export/Import tested for the first time — two serious bugs (2026-08-02, commit `28f2d9a`)
The backup/restore feature (and a paywall lever) had **zero tests**. Writing the first eight
surfaced two defects, both invisible in normal use:
1. **Silent data loss on backup/restore.** The Inventory sheet exported 9 columns and omitted
   `UnitOfMeasure`, `MinimumStockLevel`, `ExtraCostPerUnit`, `Supplier`, `Notes`. Restoring a
   backup silently reset how an item is measured (90.5 **oz** of wax came back as "each"),
   wiped restock levels, labor costs, suppliers and notes. Now 14 columns; imports read by
   **header name** so old spreadsheets still work and a missing column never blanks a value.
2. **Import crashed on mobile, *after* committing.** `import_history.json` used a relative
   `Data/...` path resolved against the process working directory — outside the sandbox on
   Android/iOS, directory never created. It's written *after* `CommitAsync()`, so the failure
   hit the catch, which called `RollbackAsync()` on a committed transaction, throwing a second
   exception that escaped the method entirely. On device: data imported, then unhandled crash,
   real cause masked. Fixed via `IPathProvider` (absolute, sandboxed) + directory creation, a
   `committed` flag so a committed transaction is never rolled back, and non-fatal history
   bookkeeping. **This is very likely the pending "on-device Excel import round-trip" item.**

Verified on the real desktop database (22 items incl. Shopify products, 20 sales incl. order
#1001): export writes 14 columns; importing that backup into a *copy* restored everything with
no duplicates and no field loss (6/6 assertions).

### 4.20 Invoice layout bug + open gaps (2026-08-02, commit `ed68d61`)
- **Bug: totals could fall off the invoice.** The item table paginated, but `DrawTotals`,
  `DrawNotes` and `DrawThankYou` drew unconditionally at the cursor. With ~18 line items the
  table ends low on page 1, so the **Subtotal/Tax/Total block rendered over the footer text and
  ran off the bottom** — the customer's total, missing from their invoice. Fixed with an
  `EnsureSpace()` page-break guard; long notes also break mid-block.
- **Bug: footer only on the last page** of multi-page invoices → now drawn via an
  `OnPageEnd` hook on every page.
- Verified on real data (business "Soyful serene"): Shopify order invoice, a real 5-item
  transaction, and an 18-item taxed invoice with long notes (now correctly 2 pages).
- ✅ **Units now print on invoice lines** (commit `7dac541`). `Sale` gained `UnitOfMeasure`,
  captured **at sale time** from the item (not looked up later) so a reprinted invoice keeps the
  unit the goods were actually sold in. Lines read "2.5 oz" with unit price "$0.80/oz"; counted
  items still read "3" / "$20.00". Migration defaults existing sales to `each`, so old invoices
  are unchanged; Excel export/import carry the unit too.
  **⚠ `Sale` is an EF entity — regenerate the compiled model on `worktree-onboarding`.**
- ℹ️ **Invoice PDF size — measured, deliberately not changed.** ~1.4 MB on Windows vs ~55 KB on
  Android. Cause: the SkiaSharp native build embeds whole typefaces (no subsetter), so the cost
  is entirely the Windows system font. Measured alternatives for the same content:
  Segoe UI/default 1.39 MB · Arial 1.51 MB · Tahoma 1.01 MB · **Verdana 0.41 MB**.
  Every option trades the invoice's appearance for size, mobile (the primary product) is already
  fine, and 1.4 MB is harmless for email or print — so not worth changing the desktop typeface.

### 4.21 Barcode labels + testable scanning (2026-08-02, commit `c1ab314`)
**New feature — generate a barcode for an item and print it on your product label.** A maker
printing their own labels previously had no way to get a barcode at all.
- `BarcodeService` (Core): `GenerateSku`, `CanEncode`, `CreateLabelPng`, `Decode`.
- Generates **CODE_128** (default) + **QR**; reads 11 formats. **EAN-13/UPC-A deliberately not
  generated** — those digits come from a paid GS1 company prefix and inventing them would
  collide with real products. Users who own official barcodes scan/type them in as before; the
  in-app copy explains own-vs-official and that official ones can simply be entered.
- Generated SKUs (`SF-K7Q2M9`) avoid O/0/I/1/L so a code can be retyped from a label.
- Labels: symbol + product-name caption + human-readable code, quiet zone, antialiasing off
  (blurry edges/missing margins are why printed barcodes fail). 3.24″ × 0.99″ @300 DPI.
- Mobile shares the PNG; WPF saves to Downloads and offers to open it.

**Made scanning testable.** Decoding lived inside `BarcodeScanPage`, a MAUI page the test
project cannot reference — *untestable by construction*. Moved into the shared service, so the
camera path is now the tested path, and the generator supplies real barcodes as fixtures.

Bugs fixed while extracting:
1. **Pixel-format assumption** — the decoder assumed photos were BGRA32, but `SKBitmap.Decode`
   returns whatever the source used, which **varies by platform**. Now normalised to BGRA8888.
   Classic "works on Android, silently fails on iOS" shape. Guarded by an RGBA-input test.
2. **QR encoded Latin-1** → "Lavender Candle — 8 oz" round-tripped mangled. Now UTF-8, with
   error-correction level M for scuffed labels; `TryInverted` added for dark surfaces.

21 new tests (137 total) incl. rotation 0/90/180/270, 40% downscale, blank/garbage input, and a
full generate → scan → find-the-item loop.

**Duplicate barcodes — found in real data, fixed three ways** (commits `827b657`, `c9e638d`):
Blue Candle and Green Candle both carried SKU `13000`. `SelectItemBySku` takes the first match,
so scanning that code silently added the **wrong product** to a sale.
1. Saving an item whose code is already used now asks whether to give it its own code
   (editing an item keeps its own code without prompting).
2. `GenerateSku` accepts the codes already in use and never returns one of them.
3. Excel import logs a warning naming every item in a clashing group.
Live data repaired 2026-08-02 (DB backed up to `Data/backup_before_sku_fix_*` first): oldest
item keeps the code, so Blue Candle kept `13000`, Green Candle → `SF-DSGHFC`; 0 duplicates.

Then the ad-hoc numeric codes (`13000`, `140000`, `1000`, `34454` — likely prices typed into
the SKU box) were replaced with generated ones (backup: `Data/backup_before_sku_rename_*`).
Current candle codes: Blue `SF-6VXDUA`, Green `SF-DSGHFC`, Purple `SF-Y4CH6S`,
Red `SF-E8RNTV`, Yellow `SF-XQSSGM`.
**Snowboards were deliberately left on their `sku-hosted-1` style codes: those come from
Shopify and `SyncProductToInventoryAsync` copies the variant SKU down on every product sync,
so a local rename would just be overwritten.**

**Bulk label printing + in-app explanation** (commit `081df97`). One-image-at-a-time labelling
is unusable for a real product line, and nothing explained the physical workflow.
- `CreateLabelSheetPdf`: US Letter PDF, grid with dashed cut guides, multi-page, N copies each,
  **2.50″ × 1.28″** per label; per-label QR fallback for non-ASCII codes.
- **Mobile:** Settings → *Barcodes & Labels* — tick products, choose copies, share the PDF;
  tells you how many products still lack a code. **WPF:** *Print Labels* on the Inventory tab →
  saves to Downloads.
- `BarcodeHowToText` walks through make code → print → stick on product → scan at sale, plus
  the two rules that actually bite: **print at 100%** ("fit to page" shrinks bars until they
  stop scanning) and **one code per product**.

📄 **Printable scan-test sheet** lives in `Downloads\StockAndFlow_TestBarcodes\PRINT_ME_test_sheet.png`
— barcodes for real inventory items (so a scan should select the named item), the same code as
QR, an unknown code (should report "no item found"), and a real EAN-13. Print at 100%, never
"fit to page". Regenerate any time from the current database.

⚠️ **Still hardware-only:** the actual camera capture (`MediaPicker.CapturePhotoAsync`) and a
real USB scanner. Note `CHAT_LOG` previously claimed the WPF scanner collects keystrokes <50 ms
apart — **it does not**; the code is simply an Enter handler on the search box, which works with
real scanners but has no timing logic.

### 4.22 Monetization shipped — paywall, gates, store products (2026-08-03 → 08-05)
- **Free-tier gates + paywall** built per `MONETIZATION_PLAN.md` (locked 2026-08-02):
  `EntitlementService` is the single free-vs-Pro decision point; gates on the 30-item inventory
  cap, imports (2/mo), PDF invoices (5/mo), and the Reports tab; gate refusals route to
  `PaywallPage` (not a dead-end alert). Entitlement cached in SecureStorage; monthly quotas in
  Preferences (`quota_{feature}_{yyyyMM}`). **Windows head always unlocked.** Monthly price
  decided at **$7.99** (overrides the plan's $8.99; plan doc not edited).
- **Billing stack**: iOS uses **RevenueCat** (Kebechet.Maui.RevenueCat.InAppBilling 5.4.4;
  dashboard project "NewSpark.Dev", entitlement "NewSpark.Dev Pro", offering `default`);
  Android stays on **Plugin.InAppBilling 8.0.5** until the Play app is added to RevenueCat.
  Shipped via **PR #4** (merged `8b3d0c9`).
- **Products live on both stores, same IDs**: `stockandflow.pro.monthly` $7.99 + 7-day trial,
  `.yearly` $49.99 + 7-day trial, `.lifetime` $99.99. Apple: "Prepare for Submission" (submit
  WITH next app version + review screenshots). Play: Active as of 2026-08-05. Money setup
  complete on both stores (Apple Paid Apps + W-9; Play payouts verified).
- **Android billing crash fixed** (**PR #5**, merged `e7face0`): the RevenueCat wrapper package
  pulled a newer BillingClient binding that broke Plugin.InAppBilling
  (`MissingMethodException: Builder.EnablePendingPurchases` on purchase tap). Fix: RC packages
  scoped to the iOS TFM only, `#if IOS` in EntitlementService/MauiProgram, catch-all fallbacks
  in Purchase/Restore. Emulator-verified: gate → paywall (correct prices) → graceful
  "Purchase Failed" (emulators can't buy); Settings shows "Upgrade to Pro".

### 4.23 Google Play closed testing launched — approved same day (2026-08-15)
The full path from "is Android ready for closed testing?" to a running 12-tester production
qualification, in one session:

- **Blockers found via Play Console audit**: app was Draft; closed track (Alpha) had
  countries + testers set but no release; **two App content declarations unstarted** —
  Advertising ID (blocks any release targeting Android 13+) and Photo & video permissions
  (triggered by `READ_MEDIA_IMAGES` in the manifest).
- **Advertising ID declaration**: answered **No** (no ads, no ad-ID SDKs; Play Billing doesn't
  use it; RevenueCat compiled out of Android) and saved.
- **Photo & video permissions**: did NOT justify — **removed `READ_MEDIA_IMAGES` from the
  manifest instead** (commit `06b2d4c`, version **1.1.8**). Play policy rejects that permission
  for one-off picking (our logo picker); Android 13+ already uses the permission-less Photo
  Picker via `MediaPicker.PickPhotoAsync`, and API ≤ 32 keeps legacy `READ_EXTERNAL_STORAGE`
  (not covered by the declaration). The declaration requirement clears itself once no active
  artifact carries the permission.
- **Git auth root-caused at last**: the recurring 403-as-`Ramesusxd` happened because
  `~/.gitconfig` routed github.com credentials to **GitHub CLI** (`gh auth git-credential`),
  which is logged in as the wrong account — GCM was never consulted. Fixed:
  `git config --global --unset-all credential.https://github.com.helper`, then
  `GCM_INTERACTIVE=always GCM_GITHUB_AUTHMODES=browser git credential-manager github login`
  (browser OAuth; device-code mode kept failing). Pushes now work non-interactively.
  Note: gh CLI **does** exist (`C:\Program Files\GitHub CLI\gh.exe`) but as `Ramesusxd`;
  gist helper entries still point at it.
- **Build**: Android Release CI **run 18** on `06b2d4c` → AAB version code 28 (1.1.8),
  auto-uploaded to internal testing.
- **Closed-testing release**: bundle 28 added from library to "Closed testing - Alpha",
  release "28 (1.1.8)", en-US release notes, full rollout. All **15 staged changes**
  (release + store listing + every declaration incl. the 9 actioned on Jul 22) sent for
  Google's **first review** — **approved the same day** ("App update published"; app status
  now **"Closed testing"**). Only review warnings: no deobfuscation file / native debug
  symbols (benign, same as every build).
- **Testers**: web opt-in `https://play.google.com/apps/testing/dev.newspark.stockandflow`.
  "Internal Testers" email list grew 5 → 7 (added `alwayzsmilin00@gmail.com`,
  `bakerjustin171@gmail.com`); **`ebbygirl05@yahoo.com` rejected — Play tester emails must be
  Google accounts** (need her Gmail). A hired testing company (requirements brief: 15 Google
  accounts, 14 consecutive days, 3–4 real sessions/week, no IAP purchases) brought the count
  to **~30 opted in**.
- **Production countdown**: dashboard now shows "12+ testers opted-in" ✅; the 14-day
  qualification run **started 2026-08-15** → "Apply for production" unlocks **~2026-08-29**
  if the count stays ≥ 12. Google's production questionnaire asks about recruitment and
  engagement quality — collect tester feedback + ship a fix or two during the window.

### 4.24 Play credential clean split — the "InterviewGenAI" scare (2026-08-16)
- Play Console warned the app must use **Billing Library 8 by 2026-08-30** (see §4.25); the
  work exposed that the CI upload credential was a service account named
  `github-actions-deploy@interviewgenai.iam.gserviceaccount.com` — alarming, since
  "InterviewGenAI" meant nothing to anyone. Full forensic chain established it was legit:
  created **Jul 22 during CI setup** inside the user's old InterviewGenAI GCP project (the
  project that happened to be selected), key downloaded to `Downloads` that afternoon, invited
  to Play by the owner, and attributed by the Play **activity log** as the uploader of every
  release. Enumerating all GCP projects confirmed no other candidate existed.
- **Clean split executed** (user's call — "no lazy energy"): new GCP project **`stockandflow`**,
  service account **`play-publisher@stockandflow.iam.gserviceaccount.com`**, scoped Play
  permissions only (testing+production releases, tester lists, app info, financial data,
  manage orders — deliberately NOT admin). Key at `signing\stockandflow-a154b5f24193.json`;
  same key now serves CI (GitHub secret) and RevenueCat. Old interviewgenai user removed
  from Play Console.
- **Git-hygiene catch**: `signing\` and `apple-certs\` held private keys (Apple distribution
  key, keystore base64) that were NOT git-ignored — one `git add .` from history. Now excluded
  via `.git/info/exclude` (machine-local, covers all worktrees).
- Also fixed for good: the recurring GitHub 403-as-`Ramesusxd` — `~/.gitconfig` routed
  github.com credentials to gh CLI (logged in as the wrong account). Removed the override;
  GCM now holds a NewSparkdev OAuth token (browser-mode flow; device-code mode kept failing).

### 4.25 Google Play Billing Library 8 migration — shipped as 1.1.9 (2026-08-16)
Play requires **Billing Library 8.0.0+ for all app updates from 2026-08-30**.
`Plugin.InAppBilling` tops out at Billing v7 (its own v9.x line binds v7), so it was removed
entirely; **RevenueCat is now the single billing backend on Android and iOS** — completing
the plan's original architecture and deleting 117 lines.

- **RevenueCat dashboard (Android)**: Play app `appaa9ba4922f` (with play-publisher JSON),
  3 Play products created manually (subs as `productId:basePlanId`; lifetime non-consumable),
  attached to entitlement "NewSpark.Dev Pro", mapped into the `default` offering's packages
  next to their App Store twins. Android public SDK key `goog_yXYLRkkkbUeRxqZEXcbqLZFjQzi`.
- **Code** (commit `4f03630`): EntitlementService rewritten RevenueCat-only (`#if ANDROID ||
  IOS`; graceful stubs elsewhere); per-platform SDK key pick; **`NormalizeProductId` strips
  Play's `:basePlanId` suffix** so entitlement checks and paywall prices key identically on
  both stores (without it Android purchases would never match). Resolved dependency chain:
  Kebechet wrapper 5.4.4 → RC Android 9.2.0.2 → **Xamarin.Android.Google.BillingClient 8.0.0**.
  iOS needs NO changes — it already ran this path; the normalizer is a no-op for bare App
  Store ids.
- **Emulator-verified**: boots → Reports gate → paywall (correct prices) → purchase tap fails
  gracefully ("product not available") instead of the old MissingMethodException crash.
- **The upload saga** — builds 19–24, three real causes peeled one at a time (never
  "propagation"):
  1. GitHub secret `GOOGLE_PLAY_SERVICE_ACCOUNT_JSON` **was never actually updated** on the
     first attempt while the old account had already been removed from Play — CI kept
     authenticating as a deleted user. Caught by checking the secret's **`updated_at`
     timestamp** via the API. Lesson: verify secret updates by timestamp, not by assumption.
  2. The new GCP project needed the **Google Play Android Developer API enabled** (new
     projects start with all APIs off).
  3. RevenueCat's Play Services dependency merged **`com.google.android.gms.permission.AD_ID`**
     into the manifest, contradicting the "no advertising ID" declaration — Play rejected the
     release. Fixed with `tools:node="remove"` (commit `ba9110a`).
- **Build 24 SUCCEEDED** → bundle **34 (1.1.9)** in internal testing; closed-track release
  "34 (1.1.9)" created and **sent for review the same day**. Billing-8 deadline satisfied
  with two weeks to spare. Tester clock unaffected.
- Bonus: website logo pack in `store-assets\logo\` — composed SVG (rounded square) +
  1024px PNG (rendered via Chrome canvas; no local SVG tooling) + 192px square/round icons.

### 4.26 16 KB page-size support — shipped as 1.1.10 (2026-08-17, commit `db93b46`)
- Play flagged 1.1.9 "Needs attention" for 16 KB page-size alignment. Fix: SkiaSharp
  2.88.9-preview → **3.119.0** and LiveCharts rc4.5 → **2.0.5** stable, all heads. XA0141 gone;
  150/150 tests. Bundle 36 (1.1.10) → closed track, sent for review the same day.
- **Critical catch**: LiveCharts 2.0 needs an explicit `.UseLiveCharts()` in MauiProgram —
  compiles clean without it but **every chart renders blank at runtime, no exception**.
  Emulator-verified broken, then fixed. `v1.1.10` tagged.

### 4.27 Automated App Store screenshots — iPhone, paywall, iPad (2026-09-19 → 09-23)
Apple needs 6.9" iPhone screenshots, a review screenshot of the paywall for the IAPs, and (because
`UIDeviceFamily` is `[1,2]` / Universal) at least one 13" iPad screenshot before the version can be
submitted. All three are now generated by `workflow_dispatch` CI on a macOS simulator:

| Workflow | Output | Final run |
|---|---|---|
| `ios-screenshots.yml` | 7 iPhone shots, 1320×2868: dashboard, inventory, sales, expenses, reports, settings, record sale | 35820068763 (`ecce811`) ✅ |
| `ios-paywall-screenshot.yml` | `paywall.png`, 1320×2868 | 35943117804 (`850599d`) ✅ |
| `ipad-screenshot.yml` | `ipad_dashboard.png`, **2064×2752** (13" iPad size; the commit message says 2048×2732, but the actual output is the M4 13" size — both accepted by ASC) | 35944798512 (`428ce74`) ✅ |

- **Demo data**: `DemoDataSeeder` fills a candle business (products, supplies, 9 sales, expenses)
  when `SEED_DEMO_DATA=1`, instead of empty states. Pro is granted only with
  `GRANT_PRO_FOR_SCREENSHOTS=1` (main workflow sets both so Reports shows charts; the paywall
  workflow seeds data without Pro so Reports shows the real paywall). Fixed a bug where a live
  RevenueCat check overwrote the seeded Pro entitlement (`b476626`).
- **Getting reliable taps took ~20 commits**: `simctl` has no tap command → `idb`; find the real
  `.app` (not the `obj/` staging copy); skip onboarding; tab-bar Y verified from pixel data;
  every tap is verified by diffing against the pre-tap frame (status bar excluded from the diff)
  and retried — idb occasionally drops a tap silently; wait for the dashboard to render and send
  a keep-alive ping before the first real tap. Lesson: a green run proved nothing until the tap
  was verified — earlier "successful" paywall runs uploaded the Dashboard instead.
- **Visually checked 2026-09-29** (all 9 images downloaded and reviewed): every shot is the
  intended screen, no tearing/ghosting. Issues worth fixing before using them as *marketing*
  shots:
  1. **Paywall shows the monthly price as "USD 7,99"** while yearly/lifetime show "US$49.99" /
     "US$99.99" — inconsistent localized string from the simulator's store data. Harmless for
     Apple's review screenshot, but check how `PriceLocalized` renders on a real device.
  2. **Demo data shows a losing business** — net profit −$368.69, margin −127% (expenses
     $596.50 vs revenue $290.31). Rebalance the seeder (more sales or smaller rent) so the
     dashboard/reports shots sell the app.
  3. Settings reuses icons: Barcodes & Labels has the Business Settings building icon, and
     Shopify Sync shares the Export arrows icon.
  4. Modal page titles (Settings, Record Sale, Stock & Flow Pro) render light grey, reading as
     disabled. The iPad dashboard is mostly empty space below the cards (fine for the required
     single shot).
- **2026-09-29 follow-up**: demo data rebalanced (commit `1f4503b`): 28 sales over four weeks,
  $60 craft-fair table instead of $300 rent → **$917.90 revenue, +$363.65 net, 39.6% margin**.
  Verified on the Android emulator. **Android store shots captured** (1080×2340, `sf_pixel`, 8
  shots incl. the charts) → `store-assets/screenshots-android-2026-09-29/`. Android recipe: clean
  install a Debug build with `-p:EmbedAssembliesIntoApk=true`,
  `adb shell setprop debug.mono.env "'SEED_DEMO_DATA=1|GRANT_PRO_FOR_SCREENSHOTS=1'"`,
  status-bar demo mode (`sysui_demo_allowed` + `com.android.systemui.demo` broadcasts: clock
  0941, mobile hidden, wifi fully), tap Skip on onboarding. Reset the prop to `''` afterwards.
  **Android bug found + FIXED** (commit `b89c86d`): modal pages (Settings, Record Sale, editors,
  paywall) showed DARK status-bar icons on the dark-purple bar — clock/battery nearly invisible.
  Cause: MAUI hosts each modal in a DialogFragment with its own Window and sets dark icons on it
  in code; a theme-level `windowLightStatusBar=false` had NO effect (tried first, reverted).
  Fix: `Platforms/Android/ModalStatusBar.cs`, hooked to `Application.ModalPushed`, re-applies
  white icons to every DialogFragment window. Verified by pixel measurement (clock = pure white)
  on Settings, Record Sale and a nested modal (Settings → paywall). Settings/Record Sale store
  shots retaken. Android paywall shows real Play prices formatted correctly ("$7.99 / month") —
  the "USD 7,99" issue is iOS-simulator-only.
- **CI drift fixed** (commit `7f4dc1d`): on 2026-09-29 all 3 iOS screenshot jobs failed at
  "Build for simulator" — the unpinned `dotnet workload install` picked up workload set
  **10.0.401.1**, whose iOS SDK 27.0 requires **Xcode 27**, but `macos-latest` has only 26.6.
  Would also have broken the tag-driven `ios-build.yml` release. Pinned all 4 macOS workflows
  to `--version 10.0.401` (last green). **Bump the pin together with Xcode** once runners get 27.
- **iOS shots regenerated with the new data** (2026-09-29): all 7 iPhone + paywall + iPad, visually
  checked → `store-assets/screenshots-ios/ci-2026-09-29/`. The first re-run silently dropped
  `07_record_sale` (idb `describe-all` returned nothing, `tap_close` gave up, job still green);
  fixed in `9b54275` with a verified fixed-position fallback tap at 381,84 pt (idb itself later
  located Close at 382,84 — fallback coordinates confirmed). Paywall prices now render
  consistently as "USD49.99 / USD7.99 / USD99.99" (simulator StoreKit formatting; real devices
  localize). **Ready for ASC upload.**

### 4.28 Launch prep: store state audit + 1.1.11 (2026-09-29)
- **Play**: production access was ALREADY GRANTED (dashboard: "Congratulations! Your app has
  been granted Google Play production access"); production track still empty. Android developer
  verification (deadline 2026-09-30) already satisfied — "All of your Play apps have been
  successfully registered".
- **App Store**: the user had already submitted version "1.0" (build 49 = 1.1.10) on
  2026-09-25 with all 3 IAPs + the subscription group. Apple's automated check (2026-09-24)
  blocked it for a missing Terms of Use link in the metadata — the user had since added the
  standard-EULA link to the description. The paywall itself still lacked Privacy/Terms links
  (guideline 3.1.2) → fixed in 1.1.11 (`480b590`). Submission **withdrawn** (user-approved;
  status "Developer Rejected") so the 1.1.11 build can be attached.
- **1.1.11** (`0846cae`, tag `v1.1.11`): paywall Privacy Policy + Terms of Use links (Apple
  standard EULA on iOS, Google Play terms on Android) and a full renewal disclosure; Android
  modal status-bar fix; **SQLitePCLRaw 2.1.13** (`dc150be`, clears high-severity
  GHSA-2m69-gcr7-jv3q; SharpCompress moderate advisory remains — build-time only via
  Dependencies.Gradle, not shipped); demo-data + CI fixes from §4.27.
- **ASC metadata updated**: 6.9" iPhone screenshots replaced with the 2026-09-29 set (order:
  dashboard, inventory, sales, reports, record sale, expenses, settings; 6.5" inherits); iPad
  13" replaced; App Review notes written (no sign-in; paywall via Reports tab or Settings >
  Upgrade to Pro; free-tier limits). IAP review screenshots left as-is (old paywall, still valid).
  Gotcha: after "Delete All" the 6.9" section COLLAPSES and the next file input found is the
  6.5" one — expand 6.9" first; multi-file uploads land in random order → upload one at a time.
- **🎉 ANDROID LIVE IN PRODUCTION (2026-09-29)**: release "38 (1.1.11)", full rollout, 177
  countries + rest of world, submitted by the user and approved + published the same day
  (<1h). Public listing: https://play.google.com/store/apps/details?id=dev.newspark.stockandflow.
  Managed publishing is OFF (future updates go live on approval).
- **iOS**: build 50 (1.1.11) processed in ~25 min, attached to ASC version "1.0" (build 49
  detached), saved → "Prepare for Submission". Release set to "Automatically release".
  Remaining: user presses **Add for Review → Submit to App Review** (check the 3 IAPs + the
  subscription group are in the submission).
- **iOS SUBMITTED TO APP REVIEW (2026-09-30)** — 5 items: app 1.0 / build 1.1.11 (50),
  Lifetime, Stock & Flow Pro group, Pro Yearly, Pro Monthly. Status "Waiting for Review",
  auto-release on approval. Why it stalled a day: the 09-29 draft held only the app (the
  withdrawal had set all IAPs + the group to "Developer Rejected", so each had to be re-added via
  its own **Add for Review → existing draft**; the group alone triggers "Unable to Submit … must
  be submitted with an auto-renewable subscription"), and the draft's **Submit for Review**
  button sits bottom-right where the user's **Affirm browser-extension bar covers it** — the
  user never saw it. ASC "Ready for Review" = ready for YOU to send, not waiting on Apple.
- **iOS bottom-bar strip FIXED (not yet released)** — user report: black band under the purple
  tab bar on iPhone (dark mode; white in light mode, visible in every CI screenshot too). Cause:
  in .NET 10 **Layouts default to `SafeAreaEdges=Container`** — HostPage's root Grid stopped
  above the home indicator (ContentPage defaults to None, so setting only the page did nothing:
  `b73b4a0` alone had no effect). Fix `7baad4a`: page + root grid use
  (Container, Container, Container, **None**); BottomNavBar (ContentView) uses bottom=Container
  so its tiles stay above the indicator, and its fixed 84pt height moved to the inner tile row.
  Verified via the iOS screenshots workflow: purple reaches the screen edge, tiles unmoved.
  Ships in the next build (1.1.12).
- Artifacts expire after GitHub's retention window — download and keep them under
  `store-assets/screenshots-ios/` before uploading to ASC.

### 4.29 True profit per sale + full backup/restore (2026-12-01, branch `feature/true-profit-backup`)
Came out of a competitor scan (Sortly/Zoho/inFlow, Craftybase, reseller trackers like Flippd):
the two biggest gaps were sale profit ignoring fees/shipping, and no backup for a local-only app.
Branched from `worktree-onboarding`; **not committed, not merged, not released yet**.

- **Sale fields**: `DiscountAmount`, `PlatformFee`, `ShippingCost`, `PaymentMethod`,
  `SalesChannel` on `Sale`. Entered once per sale; each line stores its share
  (`SaleOptions.Allocate`, rounded to cents, remainder on the last line) so per-item and
  per-channel profit add up with no transaction table. `Revenue = Subtotal − Discount + Tax`;
  `Profit = Revenue − COGS − fees − shipping`. Tax is charged on the discounted amount.
- **Where it shows**: Record Sale ("Sale details (optional)"), Edit Sale (fees are usually
  only known after a marketplace order settles), Sale Details, Reports ("Fees & shipping",
  "Profit on sales", "Profit by Channel"), invoice PDF (Discount row), Excel export/import
  (5 appended columns; old spreadsheets still import). Shopify-imported sales get channel
  "Shopify". Dashboard Gross Profit is now net of fees/shipping.
- **Schema**: 5 `Sales` columns via `DatabaseMigrationHelper`; **EF compiled model regenerated**.
- **Backup**: `BackupService` (Core) writes one `.zip` — `manifest.json`, the whole SQLite
  database (SQLite online backup, safe while running), and `images/`. No `settings.json`, so
  Shopify credentials never leave the device. Restore validates first (manifest, integrity
  check, required tables), keeps `Data/before-last-restore.db`, copies into the live database
  in place, re-runs schema migration (older backups upgrade), and rolls back if the import
  throws. Free on every tier, per MONETIZATION_PLAN principle 1.
- **Reminder**: at launch, if the last backup is ≥14 days old (or never) and there are ≥5
  records, at most once every 7 days.
- **Invoice change to know about**: line "Total" now shows the pre-tax, pre-discount line
  amount (was line revenue incl. tax, which never summed to the Subtotal row).
- **Mobile fix found on the way**: Sale Details didn't refresh after an edit because the
  presenter returned as soon as the editor opened; `ShowEditSaleAsync` now waits for it to close.
- **Verified**: 37 new tests (`TrueProfitTests`, `BackupServiceTests`); emulator run on top of
  1.1.11 data — upgrade migration, sale with discount/fees/shipping/channel, edit, backup to
  Downloads, restore through the file picker with screens reloading live.
- **Not done / not verified**: iOS (CI only — share-sheet save and the `public.zip-archive`
  picker are untested); the Reports screen layout (Pro-gated on the emulator, covered by a
  view-model test only); WPF desktop has no UI for the new fields or backup (Core supports both).
- **Left alone, worth a decision**: sales tax collected still counts as revenue and profit
  (pre-existing), and the Excel export still omits tax and customer email.

### 4.30 Reorder list + restock reminder, tax-year summary (2026-12-01, branch `feature/reorder-tax-report`)
Items 3 and 4 from the competitor scan. Branch is stacked on `feature/true-profit-backup`
(the tax summary uses its discount/fee/shipping/channel fields).
- **Reorder list** (`ReorderService`, `ReorderListPage`): items at or below an alert level
  the user set, grouped one block per supplier plus a "To make" block for items with a BOM.
  Suggested quantity = back to 2× the alert level, or the last 30 days of usage if more
  (usage includes materials consumed through BOMs of goods that sold). Estimated cost,
  share-as-text. Sold-out items with alert level 0 are listed apart and never notified —
  0 is the user opting out. Free on every tier. Opened from the Inventory low-stock banner
  and a Settings row.
- **Restock reminder** (`RestockReminderPlanner` in Core, `RestockReminderService` +
  `LocalNotifier` + Android `RestockReminderReceiver` in Mobile): one notification at the
  next 9:00, only when an item it hasn't already mentioned runs low, otherwise at most
  weekly. Off by default; the switch on the reorder list asks for notification permission.
  Hand-written against AlarmManager / UNUserNotificationCenter, no plugin. Android manifest
  gains `POST_NOTIFICATIONS`. Tapping the notification opens the reorder list (Android only).
- **In-app low-stock alert** now fires only on the change that crosses the alert level; it
  used to pop up on every sale of an item that was already low.
- **Tax-year summary** (`TaxReportService`, `TaxReportPage`): year picker; gross sales,
  discounts, net sales, COGS, fees, shipping, stock losses, expenses by category, net profit,
  quarters and months, payment-method and channel breakdowns; PDF (SkiaSharp) and a
  five-sheet workbook with the detail. Pro (Reports card + gated Settings row).
  **Sales tax is excluded from income here**, unlike the Reports screen, and the summary says
  so. It also warns when "Inventory Purchase" expenses may double-count cost of goods sold.
- **Verified**: 41 new tests (`ReorderTests`, `TaxReportTests`); emulator (API 35): reorder
  list, permission prompt, alarm scheduled for 09:00, notification posted and tapped from
  background and from a stopped app, tax summary on screen, PDF and xlsx saved to Downloads
  and pulled back intact.
- **Not done / not verified**: iOS notification and share-sheet code is uncompiled locally
  (CI only); tapping the reminder on iOS just opens the app; Android alarms are lost on
  reboot until the app is next opened (no BOOT_COMPLETED receiver); year-end inventory value
  is today's figure (no stock history); calendar years only; WPF has no UI for either.
- **Emulator trick**: `adb shell "setprop debug.mono.env 'SEED_DEMO_DATA=1|GRANT_PRO_FOR_SCREENSHOTS=1'"`
  unlocks Pro on a Debug build (quote it — the device shell eats the `|`). Clear it after.

### 4.31 Pricing help + mileage log (2026-12-02, branch `feature/pricing-mileage`)
Items 5 and 6 from the competitor scan. Commit `66bf806`, added to PR #6 on 2026-12-03.
- **Pricing help** (`PricingAdvisor` in Core, properties on `AddEditInventoryViewModel`, a
  card on `AddEditInventoryPage` under the cost/price fields; hidden for supplies that
  aren't sold). Pick where you sell to fill in a fee percentage and a flat fee per order,
  both editable; it shows fees, what you keep and the margin at the current price, warns
  when the price is below cost or loses money after fees (with the break-even price), and
  suggests the lowest price that reaches a target margin, with "Use this price".
  Margin = share of the selling price kept after fees and cost.
  Presets are **typical US rates as of late 2026, one item per order**: card reader
  2.6% + $0.15, Etsy 9.5% + $0.45 (6.5% + 3% + $0.25 + $0.20 listing), eBay 13.6% + $0.40,
  Shopify 2.9% + $0.30, PayPal 3.49% + $0.49. They came from a web check, mostly
  third-party pages, and will drift — **review them before each release**.
  Nothing is stored on the item (no schema change); the page keeps the last fee rates and
  target margin in Preferences (`pricing_fee_percent`, `pricing_fee_fixed`,
  `pricing_target_margin`). Free on every tier.
- **Mileage log** (`MileageTrip`, `MileageService`, `MileagePage`, `MileageTripPage`):
  date, distance (mi or km), purpose, destination, rate, notes; deduction = distance × the
  rate saved on the trip. "There and back" doubles the distance on a new trip. The rate
  starts at the US standard business rate for the trip's date and follows the date until
  the user types their own; kilometres have no built-in rate. Opened from a "Mileage"
  action on Expenses and a Settings row. Free on every tier.
  Rates table in `MileageService.UsBusinessRates`: 2022 58.5¢/62.5¢, 2023 65.5¢, 2024 67¢,
  2025 70¢, 2026 72.5¢ to 30 Jun and 76¢ from 1 Jul (the mid-2026 rise is from the Journal
  of Accountancy, not read off irs.gov). Dates after `RatesKnownThrough` (31 Dec 2026)
  reuse the last rate and the screen says so — **add each new year's rate when the IRS
  announces it**.
- **Tax-year summary**: the year's mileage deduction is an expense line, "Vehicle mileage",
  included in total expenses, net profit and the quarter/month figures, with a note (and a
  "Mileage" sheet in the workbook). It is **not** in the Reports screen or dashboard, which
  only count money spent.
- **Excel export/import**: new "Mileage" sheet, matched by ID on import; older workbooks
  without the sheet still import.
- **Schema**: new `MileageTrips` table. Created by `SQLiteDataService` (`CREATE TABLE IF NOT
  EXISTS`, so upgrades get it on next launch) and by `DatabaseMigrationHelper`; added to
  `StockAndFlowDbContext` and the **EF compiled model regenerated**.
- **Verified**: 56 new tests (`PricingAdvisorTests`, `MileageTests`, including a real SQLite
  round trip and the table being added to a database without it); 290 pass in all,
  performance tests excluded. Emulator (API 35, over existing data): pricing card with a
  preset, own rates, "Use this price", choices remembered on the next item; mileage add,
  validation, unit switch, rate following the date, year picker, edit, delete; tax summary
  net profit lower by exactly the deduction. Android and WPF build.
- **Not done / not verified**: iOS not built locally (both features are plain MAUI, no
  platform code); the spreadsheet import of a Mileage sheet was not exercised on a device;
  backup/restore does not tell an open mileage page to reload (it reloads when shown);
  no odometer readings, no multiple vehicles, no GPS tracking; WPF has no UI for either.

### 4.32 Stock count mode (2026-12-03, branch `feature/stock-count`)
Item 7 from the competitor scan. Commit `a8416c4`, added to PR #6 on 2026-12-03.
- **What it is** (`StockCountService` in Core, `StockCountPage` and `StockCountReviewPage`
  on mobile): a list of every item with a box for what is on the shelf, a "Same" button
  per row, search, a category picker (shown when there is more than one category) and a
  "Left to count" switch. Nothing changes in stock until **Review and apply**, which lists
  the differences with their value at cost and then corrects them in one step.
  Opened from a "Count" action on Inventory and a Settings row. Free on every tier.
- **Applying**: each difference is saved as an `InventoryAdjustment` with reason
  `Correction` and a note ("Stock count: counted 10, expected 12."), through the new
  `InventoryAdjustmentService.RecordAdjustmentsAsync` (one transaction, listeners told
  once). Shortages are therefore **stock losses** in Reports and the tax-year summary;
  surpluses add stock but no income. Uncounted items are left alone. One correction can
  be undone by deleting it under Adjustments.
- **Sales during a count**: each entry keeps the quantity the app held when the item was
  counted, and applying moves stock by counted minus that figure. A sale recorded after
  the item was counted is kept; a sale made before counting but recorded afterwards is
  not detectable and would be double counted.
- **Kept between sessions**: the count in progress is `stock-count.json` in the data
  folder, not the database (no schema change). It is not part of a backup, and a restore
  discards it, since its expected figures describe stock that was replaced.
- **Scanning**: "Scan" uses the existing `BarcodeScanPage` (photo or typed code), matches
  the item's SKU and asks how many were found; the answer adds to that item's tally, so
  the same item can be counted in two places.
- **Android keyboard**: the count page switches the window to resize while it is shown, so
  the keyboard does not cover the bottom rows and buttons, and restores the old mode after.
- **Also fixed**: a backup restore now tells the mileage log to reload.
- **Verified**: 29 new tests (`StockCountTests`); 319 pass in all, performance tests
  excluded. Emulator (API 35, over existing data): typed counts, "Same", progress,
  restart with the count kept, "Left to count", review totals, apply (stock and the saved
  corrections checked in the database), unknown code, a known code adding to the tally,
  and the screen closing after apply. Android builds; the WPF app builds with the tests.
- **Not done / not verified**: iOS not built locally; the camera scan itself was not run
  (the typed-code path was); the list was only tried with 10 items; no blind count (the
  expected figure is always shown); no history of past counts beyond the corrections;
  WPF has no UI.

### 4.33 Variants (2026-12-03, branch `feature/variants`)
Item 8, the last from the competitor scan. Branch is stacked on `feature/stock-count`.
Added to PR #6 on 2026-12-07.
- **Model**: a variant is an ordinary `InventoryItem` with its own stock, code, cost and
  price. Three new nullable columns tie variants together: `VariantGroupId` (shared by
  the variants of one product), `ProductName` (the shared name) and `VariantName` ("Large").
  `Name` is always kept as "product - variant", so sales, recipes, the reorder list, stock
  counts, invoices and Shopify stock pushes need no changes and show a readable name.
- **`VariantService`** (Core): `AddVariantsAsync` (an item with no variants becomes the
  first one and needs its own variant name; new variants copy category, cost, price, unit,
  alert level, supplier, notes, photo and recipe, but start with no stock, no code and no
  Shopify link), `GetGroupAsync`/`GetGroupsAsync` (variants in the order they were added,
  with total stock and value), `RemoveFromGroupAsync`, `RenameProductAsync`.
- **Mobile UI**: a "Variants" section on the item details page: the other variants with
  stock and price (tap to open), the total across them, "Add variants" (two prompts: what
  this one is, then a comma-separated list) and "Separate from the other variants". The
  editor shows "Product name" and "Variant" as separate fields for a variant; renaming the
  product renames every variant. Variants sit together in the inventory list because they
  share the start of their name; the list is not collapsed into one row per product.
- **Free plan**: each variant is an item, so it counts towards the 30-item cap; adding
  variants past the cap opens the paywall.
- **Spreadsheet**: three columns appended to the Inventory sheet (Product Name, Variant,
  Variant Group ID); older workbooks still import.
- **Schema**: the three columns and `IX_InventoryItems_VariantGroupId`, added by
  `DatabaseMigrationHelper`; **EF compiled model regenerated**. WPF's editor got a Variant
  field so a variant restored from a mobile backup can be edited there.
- **Also changed**: the item details page now re-reads the item each time it is shown (it
  used to keep the old name after an edit); the stock count rows use typed bindings
  instead of property-name strings, so a trimmed Release build cannot strip them.
- **Verified**: 31 new tests (`VariantTests`, including a spreadsheet round trip and the
  columns being added to a database without them); 350 pass in all, performance tests
  excluded. Emulator (API 35): adding variants to a plain item, the variants list and
  totals, opening a sibling, the editor's two fields, renaming the product (all variants
  renamed) and one variant, the inventory list, and the stock count listing the variants.
- **Not done / not verified**: iOS not built locally; a Release (trimmed) build was not
  run; the free-plan cap prompt was not exercised; **Shopify sync still imports only the
  first variant of a Shopify product** and does not create a group; Reports do not roll
  sales up by product; no option matrix (size x colour is typed as "Small / Red"); the
  inventory list is flat; WPF cannot create variants. *(Shopify variants and the WPF
  screens were done in §4.34.)*

### 4.34 Pre-release pass: desktop screens, Shopify variants, CI pin (2026-12-08, branch `feature/variants`)
Closing the open items of §4.29–4.33 before the release that ships them.
- **Desktop (WPF) screens for all eight features.** Inventory tab: **Reorder**
  (`ReorderListDialog`) and **Count** (`StockCountDialog`: Counted box and Same button per
  row, search / category / left-to-count / differences-only filters, a scan box for a USB
  scanner, review before applying). Sales: **Record Sale** gained channel, payment,
  discount, fees and shipping with "Profit after fees"; **Sale Details** shows them and
  opens the new `EditSaleDialog` (the shared `EditSaleViewModel`). Expenses: **Mileage**
  (`MileageDialog`, `MileageTripDialog`). Reports: **Tax-year summary**
  (`TaxReportDialog`, PDF and spreadsheet), **Backup / Export** (the old export dialog now
  leads with Back up everything / Restore from a backup), Profit by Channel table. Item
  editor: **Pricing help** card and the Variant field; item details: Variants section
  with Add variants / Separate. A backup reminder appears at start when one is overdue.
  The services were already in Core; `App.xaml.cs` now registers them and reloads the
  view models after a restore.
- **Shopify sync imports every variant.** A product with several variants becomes one
  variant group (matched by `ShopifyVariantId`); an item imported before this becomes the
  first variant; a variant added in the app with the same name is linked rather than
  duplicated; new variants copy cost, category, recipe and so on from a sibling. Order
  import takes stock from the variant that sold, falling back to the product only when
  the variant is unknown. A product with only Shopify's "Default Title" stays a plain item.
- **CI**: the macOS runner image now ships the .NET 11 SDK, which broke the pinned MAUI
  workload-set install. Both release workflows write a `global.json` pinning SDK 10.0.4xx
  before installing workloads.
- **Figures checked 2026-12-08**: IRS business mileage rates for 2026 (72.5c Jan-Jun, 76c
  from 1 Jul) match `MileageService.UsBusinessRates`; the 2027 rate had not been published.
  Marketplace fee presets match the platforms' current published rates.
- **Verified**: 6 new `ShopifyServiceTests`; 361 of 362 tests pass locally — the one
  failure is `LoadTests.Load_10000Sales_CompletesInReasonableTime`, a wall-clock limit on
  data code this work does not touch. Every desktop screen was run against a seeded
  database: reorder list, a count entered and applied, a sale recorded with discount/fees/
  shipping then edited, a trip added, tax summary saved as PDF, backup then restore of the
  same file, pricing help with the Etsy preset, variants added to an item.
- **Found and fixed while testing**: a count typed in one row was wiped when another row's
  save finished (rows whose stored count is unchanged are no longer redrawn); Record Sale's
  item list was squeezed to one row by the new fields.
- **Not done / not verified**: the tax summary's spreadsheet export and the Excel import
  path were not run on desktop; the Shopify variant import was not run against a live
  store; Reports still do not roll sales up by product.

### 4.35 Sync code: one Pro purchase on phone, tablet and PC (2026-12-09, branch `feature/sync-code-unlock`)
The licensing model settled in MONETIZATION_PLAN ("One licence, three platforms"), built.
- **Desktop gate first** (PR #7): the tax-year summary is Pro on desktop as on the phone.
  `DesktopEntitlements.IsPro` is the one place the desktop asks.
- **Phone** (Settings -> *Use Pro on another device*, `SyncCodePage`): a device with Pro
  creates a code such as `SF-K7Q2-M9X4-PDW3` (60 random bits) and signs in to RevenueCat
  under it, which moves the purchase onto that customer id. A device without Pro types a
  code and signs in under it. `EntitlementService.CreateSyncCodeAsync` / `UseSyncCodeAsync`.
  Guards: one code per device for good; a device that already has Pro cannot enter
  someone else's code (its own purchase would be left behind); a sign-in that did not
  take is detected by comparing `GetAppUserId()` with the code, because the wrapper
  returns an empty result rather than throwing; a code with no Pro is signed out again.
- **Desktop** (header button *Unlock Pro*, `UnlockProDialog`): the code is checked with
  `GET api.revenuecat.com/v1/subscribers/{code}` using the public SDK key (verified live:
  works, and returns 201 with an empty customer for an unknown id). `ProLicenseClient`
  reads lifetime, running subscriptions (store grace period honoured, refunds excluded,
  the server's clock used) and hand-granted entitlements. `DesktopLicenseService` keeps
  the answer in `Data/license.dat` (DPAPI, this Windows user), re-checks at each start,
  keeps Pro for 30 days without a connection, and drops it only on a definite "no".
- **Verified**: 37 new `SyncLicenseTests` (393 pass, load tests excluded). Desktop run
  against the live service: not-a-code and unowned-code refusals, a remembered licence
  holding with the service unreachable, the same licence withdrawn once the service
  answered, remove. Android emulator: the enter-code screen, a live sign-in under an
  unowned code refused and signed out again.
- **Not done / not verified**: nothing was run with a real purchase, so creating a code
  on a device that owns Pro and unlocking a second device with it are untested end to
  end; iOS not built; the RevenueCat project must use the default "transfer" restore
  behaviour. After a reinstall plus Restore Purchases the purchase moves to a new
  customer id, so the old code stops working and a new one has to be created.

### 4.36 Sync codes that run out after 15 minutes (2026-12-10, branch `feature/expiring-sync-codes`)
In 1.1.15 the code a phone showed was the RevenueCat customer id itself: it never ran out,
so one copy passed on or posted unlocked Pro for anyone, for good. For 1.1.16 the id is
kept but no longer shown.
- **`PairingCode`** (Core, `SyncLicense.cs`): what people read and type is now
  `SF-XXXX-XXXX-XXXX-XXXX`, the 60-bit licence id plus a 20-bit time stamp (five-minute
  steps), scrambled together with a four-round keyed shuffle (HMAC-SHA256) so that each
  code looks unrelated to the last and none shows the id. `Read` refuses a code more than
  15 minutes old (up to 25 with clock allowance; a reader's clock may be 10 minutes slow).
  A wrong letter scrambles the time too, so a typing mistake reads as "run out".
- **Devices keep the licence id**, not the code: one unlocked in time stays unlocked, and
  the desktop's 30-day offline rule is unchanged. The desktop no longer displays the id.
- **Phone**: `EntitlementService.GetPairingCodeAsync` makes a fresh code each time the
  page opens; `SyncCodePage` shows when it stops working and swaps in a new one then.
- **Desktop**: `UnlockProDialog` explains run-out and old codes. A stored licence whose
  subscription ended is re-checked with *Check again* (`RefreshAsync`), since the code
  that unlocked it can no longer be typed again.
- **1.1.15 codes are refused** (`PairingStatus.OldCode`) with "update the phone app":
  accepting them would leave a kind of code that never runs out. Devices already
  unlocked by one are unaffected. A 1.1.15 app cannot read the new codes either, so both
  devices need 1.1.16.
- **What this is not**: the key ships inside the apps, so it stops codes being passed
  around, not someone who takes the app apart; and it does not limit how many devices
  one owner unlocks. Both need a server of our own. The key must be identical on every
  platform and must never change (`Create_IsTheSameOnEveryDevice` pins it).
- **Verified**: 36 new tests (`PairingCodeTests`, plus run-out cases in
  `SyncLicenseTests`). Desktop against the live service: not-a-code, old code, 40-minute
  -old code, one wrong letter, and a fresh code with no Pro behind it each refused with
  the right message; a stored licence shown without its id; *Check again*. Android
  emulator: old, run-out and fresh-but-unowned codes refused on the enter screen.
- **Not verified**: the phone screen that shows a code (it needs Pro on the device), a
  successful unlock with a real purchase, and anything on iOS.

---

## 5. Bugs found & fixed during emulator testing
1. **Startup ANR** — blocking `IDataService.InitializeAsync().GetAwaiter().GetResult()` on the UI
   thread → async init behind a loading page.
2. **Save button stuck disabled** — portable `RelayCommand` dropped WPF's `CommandManager`
   re-query → `ViewModelBase.OnPropertyChanged` now re-queries `IRelayCommand` properties
   (reflection, cached).
3. **Status bar cut off / overlapped** — Android 15 edge-to-edge enforcement + dark icons on the
   purple bar → opt out of edge-to-edge + light status-bar icons; switched to a better emulator
   skin (`medium_phone`).
4. **Orange selection highlight behind cards + couldn't open details** — list `SelectionMode`
   set to `None`; tap handled by gesture; fixed selection bleed past the card border.
5. **QuestPDF crash on Android** — see §4.5 (ultimately removed QuestPDF for SkiaSharp).
6. **LoadTests teardown IOException** — SQLite file lock → `SqliteConnection.ClearAllPools()` +
   GC + tolerant delete before removing the temp db.
7. **Stale EF compiled model truncated fractional stock (90.5 → 90) and lacked BomComponent**
   — `UseModel` bypasses `OnModelCreating`; caught by the new migration tests, fixed by
   regenerating the model (see §4.15).
8. **BOM deductions rounded to whole units** — 2.5 oz per candle deducted as 3 oz; fixed by the
   decimal-quantities conversion (§4.14).
9. **BOM deductions silently skipped when a component ran short** (stock overstated with no
   warning) — components now go negative instead; sale edits also cascade to components (§4.14).
10. **`Data/` gitignore rule silently excluded a test folder** — migration tests never made it
    into a commit until a branch-to-branch test-count mismatch exposed it; tests moved to
    `StockAndFlow.Tests/Unit/Migrations/`.
11. **Release branch didn't compile outside Mobile** — WPF/tests on EF 9 packages vs Core on
    EF 10; invisible because CI only built the mobile app (now guarded by the tests workflow).
12. **Pre-customer databases crashed on upgrade** ("no such column: s.CustomerId", every sales
    query failed) — `DatabaseMigrationHelper` never handled the customer feature, and the
    migration tests' "legacy" fixture already included `CustomerId`, masking the gap. Found
    2026-08-02 by running a genuine old database on the emulator during credential verification;
    fixed in `95f9e89` (migrate `Sales.CustomerId` + `Customers` table; fixture corrected to the
    true original schema; emulator-verified).

---

## 6. Open items / what's NOT done yet

### CI / store delivery
- **v1.1.13** tagged 2026-11-12 — version bump only (no user-facing code since 1.1.12). iOS build 53
  submitted to App Review with the new product-page Header (3840x1646) and Search Results
  (3840x2560) creative from `store-assets/creative/`. Gotcha: adding those images for review from
  the Asset Library creates a SEPARATE draft submission, which then blocks the version ("already
  included in another submission") — attach them on the version page only.
- **Android 1.1.13** (bundle/versionCode 42) promoted internal → **production, full rollout**, sent
  to Google review 2026-11-12 (notes: "Bug fixes and stability improvements.") so both stores match
  on 1.1.13. Only the usual benign warnings (no deobfuscation file / no debug symbols); supported
  devices unchanged.
- Status verified in consoles 2026-11-12: monthly/yearly/lifetime IAPs **Approved**; Play app in
  **Production**. Open: Play **trader-status declaration due 2027-02-01** (user only).
- **v1.1.6** tagged Aug 2, 2026 — the big correctness release. Shopify sync made to actually
  work (5 bugs, live-verified), Excel backup data-loss + mobile import crash fixed, invoice
  totals no longer fall off the page, units on invoice lines, barcode label generation +
  bulk label sheets, duplicate-barcode prevention. **146 tests** (72 at v1.1.4).
  **EF compiled model regenerated** for `Sale.UnitOfMeasure` and the `BusinessSettings`
  columns, and verified to contain them before tagging.
- **v1.1.5** tagged Aug 2, 2026 (WPF parity + credential hardening + pre-customer DB migration
  fix). Android → Google Play internal, iOS → TestFlight via tag CI.
- **v1.1.4** live in both channels (Aug 1, 2026): Google Play internal testing + TestFlight.
- Unit tests run on every push via `.github/workflows/tests.yml`.
- ~~Store listings not yet submitted~~ ✅ Play store listing, content rating, data safety,
  privacy policy all submitted + approved with the first closed-testing review (2026-08-15, §4.23).
- **Android closed test running since 2026-08-15** (~30 testers): keep ≥12 opted in through
  ~2026-08-29, then **Apply for production** (questionnaire asks about tester engagement).
- **1.1.9 (Billing Library 8) in closed-track review as of 2026-08-16** — publishes
  automatically on approval (§4.25). Watch for the RevenueCat "Credentials need attention"
  badge to clear (~a day); delete the old `interviewgenai-*.json` from Downloads.
- Still open for Android production: Ebone's Gmail (yahoo rejected), testers' lifetime promo
  codes (both stores), consider License Testers so tester IAP purchases are free, real-device
  purchase sandbox test.
- **1.1.10 (16 KB page size)** sent for closed-track review 2026-08-17 (§4.26); `v1.1.10`
  tagged. **Play tracks as of 2026-09-29** (read via Play API with the play-publisher key):
  closed/alpha = `36 (1.1.10)` completed (live), internal = `37` (1.1.10 tag build),
  **production = empty, beta = empty**. No Android build since 2026-08-17. The production
  unlock was due ~2026-08-29 — Apply for production (questionnaire, Play Console only) has
  not produced a release yet; check whether it was applied for.
- **iOS submission — next step**: all required screenshots exist and pass visual check (§4.27).
  Upload the 7 iPhone + 1 iPad shots to the 1.1.10 version in ASC, attach the 3 IAPs with the
  paywall screenshot as each product's review screenshot, submit together. Optionally fix the
  demo-data losing-business numbers and the "USD 7,99" formatting first (§4.27).
- Still open for iOS: sync-code screen. (RevenueCat Android app ✅ done 2026-08-16, §4.25.)

### Follow-ups queued by recent work
- If testers override cost expectations differently, consider surfacing negative component
  stock more loudly (it currently just shows red/negative in inventory).
- ~~WPF desktop doesn't expose the unit-of-measure picker or extra-costs field~~ ✅ Fixed
  2026-08-02 (commit `30bd0db`): Add/Edit Inventory dialog now has the measure picker,
  unit-aware labels with help tooltips, read-only auto-calculated cost when a BOM exists,
  and the materials/extras cost breakdown in the BOM box. On `maui-migration`, not yet
  merged to the release branch.
- **Before every release: regenerate the EF compiled model if any entity/property changed**
  (`dotnet ef dbcontext optimize` in `StockAndFlow.Core` on `worktree-onboarding`).

### Needs user resources / accounts
- Real-hardware smoke test (iPhone/iPad) — TestFlight testers doing this now.
- On-device verification of: Excel import round-trip; iOS invoice render; barcode scan on real device.
- ~~Security review of mobile credential encryption~~ ✅ Done 2026-08-02 (commit `60a9dfb`).
  Findings fixed: fire-and-forget key init could silently leave the plaintext passthrough active
  (now awaited, key regenerated on SecureStorage failure, session-only key as last resort — never
  plaintext); `MigrateToEncrypted` now runs on mobile too and upgrades legacy ciphertext without
  double-encrypting; ciphertext carries an `enc1:` marker so IsProtected no longer guesses from
  base64 shape (also fixes a WPF settings-load crash on base64-looking plain text); mobile moved
  from AES-CBC to authenticated AES-GCM; Android backup now excludes `settings.json` + shared
  prefs. 9 new unit tests (81 total). On `maui-migration`, not yet merged to the release branch.
  **Emulator-verified 2026-08-02**: planted plaintext creds migrate to `enc1:` on launch, second
  launch is byte-identical (idempotent), and deleting SecureStorage (backup-restore simulation)
  regenerates the key without crashing. Note: debug deploys need `dotnet build -t:Install`, not
  `adb install` (fast deployment leaves stale assemblies).
- Google Play and App Store public release submissions (after tester sign-off).

---

## 7. How to build / run / test

| Goal | Command |
|---|---|
| WPF desktop | `dotnet run --project StockAndFlow` |
| Android (emulator/device attached) | `dotnet build StockAndFlow.Mobile -t:Run -f net10.0-android` |
| Run tests | `dotnet test StockAndFlow.Tests` |
| Signed Play bundle | set `SF_*` env vars, then `build-release.cmd` / `build-release.sh` |

**Emulator on this machine:** AVD `sf_phone` / `sf_pixel` (API 35) in the user SDK at
`%LOCALAPPDATA%\Android\Sdk`; JDK at `C:\Program Files\Android\openjdk\jdk-21.0.8`. The VS build
SDK lives at `C:\Program Files (x86)\Android\android-sdk`; `adb` is in its `platform-tools`.

---

## 8. Key technical decisions (and why)
- **Shared Core + two heads** (not a rewrite) — keeps all logic in one place; WPF and MAUI are thin.
- **MAUI** (not React Native/Expo/Flutter) — reuses the existing C#/.NET investment.
- **SkiaSharp for PDF** (not QuestPDF) on mobile — QuestPDF's native lib can't load on Android/iOS;
  SkiaSharp is cross-platform and already in the app.
- **iOS TFM removed** so the solution builds on Windows day-to-day; re-add on a Mac for iOS.
- **Trimmer roots Core** so reflection (commands) + EF Core survive Release/AOT.
- **No secrets in git** — keystores/certs git-ignored; signing via env vars.
- **Releases from `worktree-onboarding`**, features on `maui-migration` — the release branch
  carries CI, version, tags, and the EF compiled model; merge before tagging.
- **EF compiled model** (iOS AOT fix) must be **regenerated on every model change** — it
  silently overrides `OnModelCreating`, and a stale one truncated decimal stock (§4.15).
- **BOM stock follows recorded sales unconditionally** — negative component stock is honest and
  self-correcting; silently skipping deductions overstates inventory.
- **Cost = materials + user-owned extras** (two fields, not one) — structural fix so
  recalculating material prices can never overwrite a manually entered labor/packaging cost.

---

## 9. Reference docs in the repo
- `MONETIZATION_PLAN.md` — **locked 2026-08-02**: free tier (30 items, unlimited sales +
  export, 5 invoices/mo), Pro $8.99/mo · $49.99/yr · $99.99 founding lifetime, testers get
  lifetime Pro, RevenueCat + sync-code licensing (no accounts/backend). Next build phase.
- `MOBILE_MIGRATION_PLAN.md` — the migration plan + what's portable.
- `RELEASE_CHECKLIST.md` — store-release checklist with status.
- `BUSINESS_PLAN.md` — product/business context.
- `build-release.cmd` / `build-release.sh` — signed build scripts.
- `README.md` — project overview (tech stack updated: SkiaSharp for PDF).
