# FocusPet — Godot C# port

This is a staged rewrite of the Android FocusPet MVP, kept alongside the unchanged Android source. The baseline is upstream `atproooo/Focus-Pet@1e3d4224a809a904b6a0331e98d8815c53c9aba9` (main). All application code in the Godot version is C#; no Java runtime, Android Views or Room dependency in the Godot core.

## Run

- Godot 4.8 **stable .NET**, .NET 10 SDK (C# 14). Use the .NET editor, not the standard build.
- Import `godot/FocusPet/project.godot` and run the main scene; the current phase is a shell, not a functional timer.
- `dotnet run --project godot/Tests/FocusPet.Tests.csproj` runs the package-free domain regression suite.
- `dotnet build godot/FocusPet/FocusPet.csproj` compiles the engine project.
- For a headless boot smoke test (the flag uses and removes a disposable profile, not the real save) use `godot --headless --path godot/FocusPet -- --smoke-test`; expect `FOCUSPET_STAGE1_READY` and exit 0. Never test with the real profile path.

## Architecture

| Layer | Current / planned responsibility |
|---|---|
| `Core/` | Plain .NET records, versioned profile storage, later timer/reward/calendar, pet/hatch, shop/interaction services. No Godot API. |
| `FocusPet/Scenes/` | Native Godot Control scenes and reusable components. Nothing in scenes directly updates currency or XP. |
| `FocusPet/Scripts/` | Presentation / composition root; later screen controllers and reusable navigators. |
| Platform adapters (planned) | Clock, lifecycle and notification implementations. Keep OS-specific concerns outside Core. |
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
- Clock persistence: elapsed monotonic time while process is alive, recoverable UTC deadline/paused remaining persisted. Device time changes/reboot and OS background execution need explicit policy tests. Godot alone cannot guarantee Android foreground-service notification behavior; platform adapter/device verification is a separate gate.

## Assets, licensing, and distribution

The upstream tree has no top-level LICENSE in the pinned revision. The public GitHub fork is retained unmodified on main as reference. Existing assets remain in the original folders; no redistribution outside the fork or claims of asset license are made. Verify copyright/license and font/asset terms before reuse in a published Godot release. No external audio or music is introduced.

## Checkpoint

Stage 1 foundation completed on 2026-12-28:
- .NET 10 SDK 10.0.404, Godot 4.8 stable Mono official 6b1d9928d.
- Core smoke suite: 12/12 checks passed.
- Godot C# build: 0 warnings, 0 errors.
- Headless main scene: emitted `FOCUSPET_STAGE1_READY`, exit 0. A macOS sandbox CA-certificate lookup diagnostic appeared; it did not affect offline startup. No GUI or mobile runtime acceptance yet.
- Stages 2–6 not started. Next: focus session state machine and deterministic reward rules before timer UI. Keep commits on `godot-port`, preserve upstream main, test each stage before reporting and record blockers honestly.
