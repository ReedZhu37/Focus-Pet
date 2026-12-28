# FocusPet — Godot C# port

This is a staged rewrite of the Android FocusPet MVP, kept alongside the unchanged Android source. The baseline is upstream `atproooo/Focus-Pet@1e3d4224a809a904b6a0331e98d8815c53c9aba9` (main). All application code in the Godot version is C#; no Java runtime, Android Views or Room dependency in the Godot core.

## Run

- Godot 4.8 **stable .NET**, .NET 10 SDK (C# 14). Use the .NET editor, not the standard build.
- Import `godot/FocusPet/project.godot` and run the main scene; focus lifecycle, rewards, pets, hatching, shop, wardrobe, settings and vector placeholder presentation are functional; desktop export and lifecycle support are provided, while hands-on graphical acceptance and Android foreground-service integration remain.
- `dotnet run --project godot/Tests/FocusPet.Tests.csproj` runs the package-free domain regression suite.
- `dotnet build godot/FocusPet/FocusPet.csproj` compiles the engine project.
- For a headless boot smoke test (the flag uses and removes a disposable profile, not the real save) use `godot --headless --path godot/FocusPet -- --smoke-test`; expect `FOCUSPET_STAGE6_READY` and exit 0. Never test with the real profile path.

### Desktop export

Install the matching official **Godot 4.8 stable .NET export templates** in the editor (Editor → Manage Export Templates); .NET 10 SDK is necessary on the build machine, not necessarily on the target because the export bundles its runtime. The solution is one directory above the Godot project, configured using `dotnet/project/solution_directory`. The solution's Release configuration maps the Godot project to ExportRelease.

From the repository root, create separate output directories and use the .NET Godot executable:

```sh
mkdir -p build/linux build/windows build/macos
godot --headless --path godot/FocusPet --export-release Linux "$PWD/build/linux/FocusPet.x86_64"
godot --headless --path godot/FocusPet --export-release Windows "$PWD/build/windows/FocusPet.exe"
godot --headless --path godot/FocusPet --export-release macOS "$PWD/build/macos/FocusPet.zip"
sh godot/Tests/restart-smoke.sh
```

Keep each native executable with its generated PCK and `data_FocusPet_*` runtime directory. macOS output is an unsigned Apple Silicon app bundle ZIP for development; it is not a notarized distributable. Do not publish any exported package without reviewing upstream licensing. The exported Linux smoke command is `./FocusPet.x86_64 --headless -- --smoke-test`; success requires the final stage marker, no errors, and exit 0.

## Architecture

| Layer | Current / planned responsibility |
|---|---|
| `Core/` | Plain .NET records, versioned profile storage, implemented timer/reward/calendar; later pet/hatch and shop/interaction services. No Godot API. |
| `FocusPet/Scenes/` | Native Godot Control scenes and reusable components. Nothing in scenes directly updates currency or XP. |
| `FocusPet/Scripts/` | Presentation / composition root; later screen controllers and reusable navigators. |
| Platform adapters | C# desktop uptime source and Godot lifecycle notifications; native Android notification and service adapter deferred. |
| `Tests/` | Deterministic C# verification executable; later real-scene and platform acceptance tests. |

Single profile under `user://profile.json`: session history, active-session state, wallet, pet records, inventory, entitlements, purchase receipts, hatch draft, settings. Transactions read current state under a writer lease, validate, serialize to a same-directory temporary file, flush, and publish with rename. No silent reset on corrupt or unknown versions. Rewards/claims, shop purchases, and hatches must apply all state changes in a single transaction; do not reproduce Room + SharedPreferences split. File-system power-loss recovery and explicit migrations remain to be validated before release. Future schema changes must add tested migrations; old Android data is not automatically imported.

## Source audit and staged work

Source inventory: 33 Android Java classes plus 1 standalone data-model Java class (5,975 lines), 19 layout XMLs, original tests under `app/src/test` and `app/src/androidTest`. Android UI has a 2,614-line MainActivity. The goal is to preserve **observable behavior**, not mechanically translate the controller or unused template fragments. README describes some future ideas that are not live features; source and tests take precedence.

| Stage | Source / behavior to match | Acceptance gate |
|---|---|---|
| 1. Foundation | Project structure, profile model, starter Toast, settings/inventory/receipt state, startup shell | New and reopened profiles, failed transaction / corrupt save safety, compile and headless scene boot. |
| 2. Focus loop | FocusService, FocusRepository, FocusSession/Dao, FocusStore, FocusCalendar, SessionLabels; MainActivity setup / active / finish / claim | Presets 15/25/45/60, custom 5–240, optional label up to 60, pause/resume/end/restore, one-time claim; deterministic clock/RNG, 4/5/24/25/44/45/59/60 minute boundaries, restart tests and history. |
| 3. Pets and hatching | Pet/Dao, HatchDraft/Dao, repository, PetInteraction, PetLook | One starter, choose companion, fixed base look, XP/level, 10 s interaction cooldown, mood/energy clamp, draft resume/name/appearance/preview, final-only 1 egg + 100 essence with duplicate confirmation protection. |
| 4. Shop and customization | ShopRepository/Product/Category and all catalogs, FocusStore ownership and receipts, PetExpressionSelector/BubblePolicy | Looks 67 Coins, expressions 50 (quantity stack/teach/enable), accessories 50 (one slot per pet), 14 unlockable backgrounds 50 (independent per pet), free looks/default plain, idempotent purchases, no eggs sold. |
| 5. Screen parity and presentation | All reachable MainActivity screens, item cards, animations, layered accessory art, celebration/reward particles, history snapshots, settings | Responsive portrait layouts and navigation, history visuals use stored snapshot, expression contexts and ambient limits, all reachable controls. Placeholder graphics remain clearly marked until asset rights checked. |
| 6. Platform verification | Android service/notifications and app lifecycle, plus desktop builds | Sleep/background/restart, permission denial, notification delivery, mobile export and device test, desktop export, save migrations/reset and full end-to-end regression. No claim of OS-level background parity until tested on device. |

### Numeric and behavioral rules from source (not balance suggestions)

- Sessions under 1 minute are cancelled; 1–4 minutes are saved without reward. Reward begins at 5 counted whole minutes. README's broad "one-minute" statement is not the current reward threshold.
- XP = whole minutes. Coins = minutes + random [0,3]. Essence = clamp(floor(minutes × .08), 1, 5), random ±1, clamp again. Egg base chance 1% / 2% (25+) / 4% (45+) / 6% (60+), plus min(3, streak / 4). Tenth miss guarantees egg only on full completion. Early completion scales numeric rewards to max(1, floor(30%)), never grants egg; source also increments misses for qualifying early completion. No reward/reroll at claim.
- Daily minutes use actual finished/cancelled minutes in the local calendar (including unclaimed); streak uses claimed session dates, today/yesterday continuity. Source lifetime minutes use claimed XP, not actual elapsed; preserve/test distinction, document it rather than silently rebalance.
- Session snapshot captures companion art/accessory/background at start; original claim gives XP to then-selected companion. Keep original semantics or explicitly approve changes later.
- Hatch name <=20 Unicode code points, no controls; no fee while editing, only final confirm. Starter is Toast, Fox, classic_cat. Level = 1 + XP/100. Pet +5 mood, Play +10 mood/-5 energy, Rest +10 energy; free interactions give no currency/XP.
- Clock persistence: elapsed monotonic time while process is alive, recoverable UTC deadline/paused remaining persisted. Desktop live time uses an OS suspend-inclusive monotonic clock where available; on process restart, saved UTC deadline recovers the session. The fallback uses Godot pause/resume reconciliation. Device restart with a changed wall clock still depends on UTC; physical suspend and OS notification delivery require target-device acceptance. Godot alone cannot guarantee Android foreground-service notification behavior; platform adapter/device verification is a separate gate.

## Assets, licensing, and distribution

The upstream tree has no top-level LICENSE in the pinned revision. The public GitHub fork is retained unmodified on main as reference. Existing assets remain in the original folders; no redistribution outside the fork or claims of asset license are made. Verify copyright/license and font/asset terms before reuse in a published Godot release. No external audio or music is introduced.

## Checkpoint

Stage 1 foundation completed on 2026-12-28:
- .NET 10 SDK 10.0.404, Godot 4.8 stable Mono official 6b1d9928d.
- Core smoke suite: 12/12 checks passed.
- Godot C# build: 0 warnings, 0 errors.
- Headless main scene: emitted `FOCUSPET_STAGE1_READY`, exit 0. A macOS sandbox CA-certificate lookup diagnostic appeared; it did not affect offline startup. No GUI or mobile runtime acceptance yet.
- Stage 2 implemented after foundation (see checkpoint below).

### Stage 2 (2026-12-28)
- Implemented focus commands, monotonic live countdown with saved UTC deadline/paused remainder, single pending claim, snapshot of companion, reward calculation and calendar queries in Core.
- Native Godot Home, setup, active, pause/resume, early-end confirmation, finish, claim, recent/full history and detail screens wired through the service. Graphical styling, artwork/animations, and native notification/background behavior are later milestones; only programmatic scene interaction is tested here.
- Verified .NET SDK 10.0.404 / Godot 4.8 stable Mono Linux 6b1d9928d: 51/51 domain checks, C# build 0 warnings/errors, 8/8 programmatic UI checks and FOCUSPET_STAGE2_READY. No graphical window or physical mobile device test.
- Domain regression includes exact 59/60/299/300-second early endings, natural five-minute, no duplicated start/claim or reroll, paused midnight and restart, restored running session, clock change, egg thresholds/pity and grapheme-aware labels.
- Original issues identified: Room claim flag, SharedPreferences balance, and pet XP are separate writes (a crash can consume eligibility before granting rewards); fixed in the port by updating status, wallet and selected pet together in the profile transaction. The source also stores total focused minutes using claimed XP (early sessions are discounted to 30% and no-reward sessions omitted), unlike daily actual minutes. The user explicitly chose to preserve the original lifetime algorithm on 2026-12-28; do not replace it with elapsed minutes. Persisted Android elapsed-realtime deadline is tied to device uptime; port uses an in-process monotonic clock and saved UTC deadline for restart, OS clock/reboot behavior is still a platform test.
- Next: Stage 3 companion selection, interactions and resumable hatch flow. Keep changes on `godot-port` and preserve upstream main.

### Stage 3 (2026-12-28)
- Implemented companion selection, per-pet mood/energy, level/XP progress, 10-second interaction cooldown, low-energy guard, and resumable egg customization in the Core pet service. No free interaction awards XP/currency. Name input, appearance selection, back/preview and final confirmation persist; free looks plus purchased recognized looks only. Retains the original name length, costs, selection and pet stats.
- Hatch final confirmation publishes wallet deduction, new pet and success receipt together; repeated or concurrent confirmation returns the same pet, including after acknowledgement. Unconfirmed drafts cost nothing. Removed need for recovery across the source's two storage systems. Hatcher never automatically replaces selected companion.
- Original defect: `FocusRepository.selectPet` first clears selection then selects by ID as two operations; an invalid ID or interrupted operation can clear the active companion. Port validates existence and updates a single persisted selected ID. Test covers invalid selection preserving prior companion. No numeric or design changes.
- Verified .NET 10.0.404, Godot 4.8 stable Mono Linux: 85/85 domain checks and 19/19 scene interactions (8 focus + 11 pet); zero compilation warnings/errors, `FOCUSPET_STAGE3_READY`, exit 0. Domain tests cover draft restart/back, name code points, ownership, insufficient balance, concurrent and repeat final confirmation, selected-pet XP, interaction thresholds. Actual rendered art, visual layout, OS lifecycle and physical mobile devices remain untested.
- User confirmed original cumulative-focus algorithm remains XP-based. Stage 4: shop products, purchases, cosmetics/accessories/backgrounds, per-pet expressions, inventory/ownership and idempotency; use PetLooks in the shop rather than redefine those keys. Presentation/animation final polish later.

### Stage 4 (2026-12-28)
- Implemented all 39 visible products (7 looks at 67 Coins; 8 expressions, 10 accessories, 14 backgrounds at 50 each). The 3 original hidden legacy cosmetic products retain Core purchase and equipment APIs without appearing in shop filters, matching the upstream regression tests. Eggs remain focus drops only. All prices, accessory positioning metadata, expression context and mood/energy thresholds retained.
- Global look ownership unlocks new hatch appearance without changing existing pets; global accessory/background unlocks can be equipped separately on each pet. One accessory slot replaces the previous item; plain is always available. Original legacy clothing/decoration slots are persisted without adding controls that did not exist upstream.
- Repeated expression purchases accept quantities bounded by balance/stock capacity; teach consumes one item, enables the learned expression for that pet, refuses duplicate learning, and permits only learned expressions to be toggled. Purchase receipt guards exact product and quantity; concurrent ownership purchases charge once and numeric overflow is rejected. Core validates real pet identity (the source's positive-ID-only preference functions could otherwise write orphan per-pet entries).
- Native Godot shop filters, purchase confirmation and quantity, wardrobe accessories/expressions/backgrounds, positive-stock inventory and teach confirmation, per-pet toggles and return navigation are wired. Expression selector and ambient rate policy implemented and tested; focus/ambient bubble presentation, artwork layering and all polished animation are Stage 5.
- Verified on .NET 10.0.404 / Godot 4.8 stable Mono Linux: 124/124 domain checks, 29/29 scene interactions (8 focus + 11 pet + 10 shop), build 0 warnings/errors, `FOCUSPET_STAGE4_READY`, exit 0. No real rendered window or mobile device acceptance.
- Next: Stage 5 presentation parity (native reusable Control components, pet visual and expression bubble policies, home/collection cards, reward/hatch animations, history background snapshot, settings daily goal/reset/debug controls); use original placeholder art while checking rights, not copied source art without permission. Stage 6 native platform lifecycle, notifications, export and device verification.

### Stage 5 (2026-12-28)
- Native reusable pet card and vector-art Controls, cream/pink/lavender theme, two-column shop grid, XP progress, responsive expanded viewport, saved-background history preview, per-pet accessory/background layer positions, interactive pet motions and ambient/tap expression policy, egg animation placeholder, finish celebration and original reward-particle plan (24-coin cap, XP intensity) connected to existing UI. Original PNG/JPG/GIF/font assets remain unmodified in the upstream tree; vector shapes are independently drawn placeholders, not a recreation of the original art.
- Settings includes daily goal validation (15–240), about, explicit reset confirmation; reset publishes a fresh starter profile atomically and clears wallet, history, settings, ownership, equipment and purchases. Debug-only add resources/presets retain original rules, guarded by compile-time DEBUG and runtime debug build; no release UI.
- Original code defect: MainActivity.showHome calls reset("Focus"), but refreshCalendarScreen checks "Focus Grove", so the day-rollover refresh can miss the home screen. Port checks calendar dates instead of screen-title strings; test confirms daily time resets at midnight and lifetime remains unchanged (original XP-based cumulative algorithm, as requested).
- Verified in Linux Godot 4.8 stable Mono, .NET 10.0.404: 133/133 domain checks and 42/42 scene interactions including settings, reward particle binding, midnight refresh, visual component references, expression expiry, history snapshot and reset confirmation; Debug and ExportRelease compilation 0 warnings/errors. Headless final run exits 0 without leaked-resource errors. Actual rendered window could not be inspected: isolated Xorg dummy display could not establish listening sockets in the cloud environment. No visual parity/device acceptance claimed.
- Next Stage 6: release export, real desktop display smoke where available, mobile lifecycle/native notification adapter and device verification, migration/power-loss scope. Actual use of upstream assets in a distribution requires confirmed rights. No user data changed by automated tests (disposable profiles only).

### Stage 6 — desktop platform verification (2026-12-28)

- All original economy, session, pity and pet algorithms remain unchanged, including the user-confirmed XP-based lifetime counter. Added explicit application pause/resume and quit/back checkpoint handling. A running session is not implicitly cancelled on exit; a manually paused session preserves its remaining time. A repeated resume does not reroll or grant rewards.
- The desktop adapter selects sleep-inclusive monotonic OS uptime using Linux 64-bit `CLOCK_BOOTTIME`, Windows `GetTickCount64`, and macOS `mach_continuous_time` (C# P/Invoke only, no native plugin or extra binaries). The Linux clock selection was exercised in the exported executable. If the OS entry point cannot be initialized, the application uses the ordinary monotonic timestamp plus explicit lifecycle UTC recovery. The saved UTC deadline remains the cross-process/reboot fallback; a wall-clock change while the process is absent cannot be distinguished from real elapsed time. Physical sleep/hibernate has not been tested on hardware.
- Added deterministic lifecycle regression and a six-invocation separate-process fixture (start → pause → resume → finish → claim → duplicate). Each fixture uses only a private disposable temporary profile, and the final two invocations reject unexpected reward RNG calls. All source schema/version/reset checks continue to preserve corrupt or incompatible save bytes. Power-loss filesystem durability and an Android-to-Godot data migration are not verified or promised.
- Corrected an export packaging defect: Godot expected the solution at the project root when it actually lived in the parent directory, and the solution's Release mapping compiled the app as Debug. Configured the correct solution path and mapped Release to ExportRelease. Added Linux x86_64, Windows x86_64 and macOS arm64 presets plus stable Godot resource IDs. The exported Release smoke checks the absence of debug resource-grant controls.
- Verification: Godot 4.8 stable Mono (6b1d9928d), .NET SDK 10.0.404; 141 domain checks, six separate-process steps, Debug and Release builds without warnings/errors, 46 programmatic scene checks. Linux Release executable, Windows Release executable and macOS Apple Silicon app ZIP generated; the actual Linux standalone exported app passed all 46 headless scene checks with exit 0. Windows and macOS bundles were cross-exported and inspected, not run on their target devices; macOS unsigned and not notarized. No physical graphical window acceptance or actual sleep/hibernate test. This is not a mobile release.
- Native Android lock-screen notification / foreground-service behavior, Android export and real-device testing remain a platform decision pending the user's preference. Do not replace the original business rules or introduce mobile-native code before that decision. Desktop UI is a working procedural-art prototype; the original visual assets have not been licensed for distribution. Nothing has been published to an app store.
