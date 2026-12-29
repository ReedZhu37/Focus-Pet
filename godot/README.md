# FocusPet — Godot C# port

This is a staged rewrite of the Android FocusPet MVP, kept alongside the unchanged Android source. The baseline is upstream `atproooo/Focus-Pet@1e3d4224a809a904b6a0331e98d8815c53c9aba9` (main). All game and business logic in the Godot version is C#; the Android-only notification bridge uses minimal Java platform calls, and the Godot core has no Java runtime, Android Views or Room dependency.

## Run

- Godot 4.8 **stable .NET**, .NET 10 SDK (C# 14). Use the .NET editor, not the standard build.
- Import `godot/FocusPet/project.godot` and run the main scene; focus lifecycle, rewards, pets, hatching, shop, wardrobe, settings and vector placeholder presentation are functional; desktop and Android APK export and lifecycle support are provided, while hands-on graphical acceptance and Android notification delivery on a physical device remain.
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
| Platform adapters | C# desktop/Android uptime sources and Godot lifecycle callbacks; Android-only notification delivery bridge, awaiting device validation. |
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

### Stage 7 — Android-first build and timer recovery (2026-12-29)

Mobile is now the primary target. Android uses an arm64 APK preset (portrait, standard system bars, QA package `com.focuspet.godot.qa` and launcher label `FocusPet Godot QA` (distinct from original `com.example.focuspet`)), independent placeholder icon, and the official Godot 4.8 .NET prebuilt template. Existing desktop presets are retained.

- Official setup: [Godot Android export guide](https://docs.godotengine.org/en/4.8/tutorials/export/exporting_for_android.html). Godot 4.8 .NET Android exports remain experimental. Install the matching Mono templates, .NET 10, and the documented Android/Java SDK. The prebuilt APK path was tested with Java 21, Build Tools 36.1.0, Platform Tools 37.0.4, Android SDK 36, and cmdline-tools/latest; the recommended JDK for custom Gradle builds is 17.
- Export a debug APK from the root after editor import: `godot --headless --path godot/FocusPet --export-debug Android "$PWD/build/FocusPet-debug.apk"`. Create the build directory first. The editor requires its Android SDK and Java SDK locations and a debug keystore. Release builds require a separate configured test/release signing key; never commit keys. This APK is not a Play Store release.
- **APK checks must include managed assemblies and Mono runtime**, not merely a successful process exit or a valid signature. The original attempt produced a signed but unusable APK because Godot's ExportDebug defined DEBUG in presentation but not Core. Corrected the Core configuration so debug resource APIs are present only in Debug/ExportDebug; release still excludes them. Inspect the export log for .NET publish errors. Check `apksigner verify`, package name, SDK range, arm64 libraries, launcher alias, `FocusPet.dll`, and `FocusPet.Core.dll` in APK contents.
- Android clock adapter uses the built-in Godot JavaClassWrapper to read `SystemClock.elapsedRealtime()` (including deep sleep) and, if accessible, Settings.Global boot count. No custom Java plug-in is used for the clock. C# persists boot identity and deadline with the UTC deadline; same-boot process restart uses monotonic time, even after a wall-clock correction. A changed or missing boot identity falls back to the bounded UTC deadline; the old monotonic deadline is not interpreted against the new boot. A paused timer ignores both clocks. Claim remains a single atomic transaction. UTC recovery cannot infer physical elapsed time through a reboot plus arbitrary wall-clock change.
- APK build and deterministic core tests are not Android runtime acceptance. No attached Android device or usable hardware-accelerated emulator was available in the cloud environment. Actual boot, touch/UI layout, JNI calls, device lock/deep sleep, process death, permission dialogs, and notification delivery remain unverified. The next platform stage is a notification-only Android adapter; it must never modify coins, XP, pets, or claim status. No automatic background notification exists in this stage.
- Device acceptance matrix (disposable profile): (1) launch and complete a five-minute focus; (2) background/lock while running and observe expiry, then foreground and claim once; (3) kill and reopen the process on the same boot after elapsed time; (4) reboot before/after expiry, preserving pause state and preventing old-boot deadline extension; (5) deny notifications and verify accurate recovery + one-time reward anyway; (6) allow notification permission, then verify actual delivery while locked, cancel on pause/early end, and no duplicate reward or stale reminders. Steps 5–6 require the future notification adapter; a forced stop can suppress OS delivery and must not be described as guaranteed.
- Run `sh godot/Tests/verify-android-apk.sh "$ANDROID_SDK_ROOT/build-tools/36.1.0" build/FocusPet-debug.apk debug` after export. It checks the signature and archive, manifest, Mono runtime and managed assembly entries, and the debug-resource symbol (or its absence for `release`). This is a structural verification, not a launch test.
- Stage 7 verification: 154 core checks, 6 separate-process steps, 46 headless Godot UI interactions (including lifecycle and exactly-once claim), Debug and Release solution builds with 0 warnings/errors. Both ARM64 QA APKs were exported, signed with a disposable development key, and passed the structural script. The ZIP alignment check (`zipalign -c -P 16 4`) passed for both; all 11 native libraries in the release test APK have a minimum ELF LOAD alignment of 16384 bytes. Real compatibility on a 16 KB Android device is not claimed. A final Godot shutdown diagnostic about the editor setting `export/android/shutdown_adb_on_exit` appears after the export reports completion, despite successful signature and structure checks.

### Stage 8 — Android-only notification delivery adapter

The Android QA preset now uses the official Godot Gradle export template. Core, rewards, save transactions, clock and countdown remain C#. `FocusReminderPlan` projects committed running state and a fresh remaining duration; pause, early end, reset, and completed sessions cannot schedule a completion reminder. The OS bridge is a small Java AAR called via Godot's built-in JavaClassWrapper. It uses Android's alarm and notification APIs, not a parallel focus service or business-data store.

- The bridge schedules one explicit private `BroadcastReceiver` using elapsed-realtime wakeup time. The pending intent is immutable and one-shot. It records only session identifier, generation token, expected elapsed deadline and scheduling mode; stale generations, early deliveries and duplicate deliveries are rejected, cancellation invalidates the token before cancelling the alarm, and Android notification errors cannot block the C# timer. The bridge never reads or writes the profile, wallet, history, pets, or rewards.
- When notifications are enabled, Android's system chronometer displays remaining time in a low-importance ongoing notification while the timer runs. A pause cancels the completion alarm and shows a fixed paused status; session end removes ongoing status. Delivery replaces it with a completion notification opening the app; claim is still performed only by the C# service. Android's chronometer is presentation, not the source of truth.
- Android 13+ notification permission is requested only when the user taps the notification settings control. A separate user-triggered system setting allows precise reminders; if exact alarms are unavailable, the app explicitly reports best-effort timing and uses `setAndAllowWhileIdle`. No implicit grants, foreground-service exemption or battery-optimization bypass. An app can be stopped or alarms delayed by system restrictions; force-stop or reboot cancels OS alarms. On reopening the app, the C# clock recovers the session with the Stage 7 policy and re-synchronizes active reminders. There is no boot receiver or guaranteed post-reboot notification before reopening, and no requirement to grant notification permission for accurate timer/rewards.
- Native token state and Android alarms cannot be atomically committed with the C# profile; abrupt termination in the tiny gap between a committed timer transition and notification synchronization may leave an OS reminder until reconciliation. A notification never grants rewards regardless of whether it is stale, delayed or absent. Real delivery, system permission dialogs and lockdown behavior require a target-device test.
- See [Godot Android Gradle export](https://docs.godotengine.org/en/4.8/tutorials/export/android_gradle_build.html), [JavaClassWrapper](https://docs.godotengine.org/en/4.8/tutorials/platform/android/javaclasswrapper_and_androidruntimeplugin.html), [Android alarms](https://developer.android.com/develop/background-work/services/alarms), and [notification permission](https://developer.android.com/develop/ui/views/notifications/notification-permission).

#### Build on a development computer

Install Godot 4.8 stable .NET templates (including Android source), .NET 10, JDK 17, Android SDK platform 36, Build Tools 36.1.0 and 35.0.0 (the template library module defaults to 35), cmdline-tools, platform-tools, and NDK 29.0.14206865 as specified by the official template. Set the Godot Android SDK and Java SDK editor paths. Set `JAVA_HOME` and `ANDROID_SDK_ROOT` to the installed SDKs, then run:

```sh
# From the repository root. GODOT may point to your .NET Godot executable.
export GODOT=godot
sh godot/AndroidNotifications/export.sh debug "$PWD/build/FocusPet-QA-debug.apk"
```

The script compiles the dependency-free adapter against android.jar, runs the Java token checks, builds the local AAR in `FocusPet/addons` (ignored by Git) and exports from the matching Godot Gradle template. If generating a release QA build use `release` and a configured development signing key, never the production key. Do not commit generated AAR, APK, Android template or keystore. The QA app package is distinct from the original Android app.

#### Android device acceptance (still required)

Use the QA package alongside the original app, never the original app's save. Record device model/Android version and whether exact alarms were allowed. The test is not complete merely because the manifest/Dex checks pass.

1. Install the QA APK and open it: verify the C# scene loads, initial save is created/reopened, text input/touch navigation and companion render correctly.
2. Decline notification permission, run a five-minute session and lock the screen. On reopening after expiry, the same session must finish and allow exactly one claim; notification absence is expected.
3. Enable notification permission through the app's explicit control. Verify an ongoing timer on the lock screen, then a completion notification without unlocking first. Repeat with exact access off and on; best-effort delivery may be late.
4. Pause near the deadline, wait past the old deadline, verify no completion notification, then resume and check the new deadline. End another session early and ensure the cancelled alarm cannot surface later.
5. Background and kill the process without force-stopping the package; reopen within the same boot and check remaining time and one claim after expiry. Separately reboot before/after the deadline and confirm C# UTC recovery on reopening. Android cancels alarms on reboot or force-stop; no notification-before-reopen promise in those cases.
6. Verify notification tap returns to the app without creating another session or awarding resources. Claim once, restart, and confirm duplicate claim cannot reproduce the reward.

Do not confuse the headless UI tests, native token model tests, or APK structural checks with completion of these device checks.

Stage 8 verification, 2026-12-29: 163 C# core/projection checks, 13 dependency-free Java token-model checks, 6 independent process checks, and 46 headless Godot UI interactions passed. Debug and Release solutions compiled with 0 warnings and 0 errors. Official Godot Android Gradle export produced both signed ARM64 QA APKs (development key only); both contain the C# assemblies/runtime, merged notification permissions, private receiver and bridge Dex classes. Release excludes debug resource APIs. Both APK ZIP alignments pass `zipalign -c -P 16 4`; all 11 release native libraries meet 16 KB ELF LOAD alignment. The complete `AndroidNotifications/export.sh debug ...` workflow also successfully rebuilt and structurally verified another QA APK. Android runtime and lock-screen delivery have **not** been tested because there is no attached Android device or usable accelerated emulator. The final Godot editor shutdown diagnostic about `export/android/shutdown_adb_on_exit` does not affect the successful export/signature/structure verification.
