# RealBus Simulator — Bug & Feature Tracker

Legend: `[ ]` not fixed · `[~]` in progress · `[x]` fixed / done

Last reviewed: 2026-12-05.

---

## 1. Known bugs (from code review) — NOT fixed

### 1.1 Verification

Traffic verification (Unity 6000.6.0f1): **35 EditMode tests passed, 0 failed** across `TrafficPerformanceTests` and `TrafficLaneTests`, including the density target and asphalt inset checks. The full EditMode suite did not complete in that run, so no full-suite result is recorded.

Focused robustness checks: **4 passed, 0 failed**, covering v1 save migration/null-field normalization, future-version rejection, shuffled wheel-role inference, and recovery from a damaged newest save slot. `dotnet build GameScripts.Editor.csproj` and `dotnet build GameScriptsTests.Editor.csproj` succeeded with 0 errors.

Current-source GameScene smoke (Unity 6000.6.0f1, 2026-12-05, 08:00 Clear): **passed, exit 0**. Traffic met its density target (`72/72`, `fullAi=12`, `spline=49`); settled lane audit reported `offLane=0`, `worstSteadyLaneDeviation=0.23m`; country-side audit reported `wrongSide=0` across 34 samples. Stops, queues, depot clearance and cockpit passed (`anchors=13 wrongSide=0`, `slots=195 onRoad=0`, `blockedStops=0 crossingKerbs=0`, one screen camera). The smoke ran with the near-field force/torque movement implementation.

### 1.2 Advertised features that are effectively stubs

- [~] **Audio still has no recorded assets — partially addressed (2026-10-13).** There are no `.wav`/`.ogg`/`.mp3` files under `Assets`, so runtime synthesis is the only audio production. `AudioProductionProfile.asset` now exists and is loaded by `RealBusAudioManager`, but every clip and mixer-group reference in it is empty, so the optional production routing and clips remain inactive. Installing recorded clips and a mixer, then assigning them in the profile, remains an asset task.
  - **Not verified:** none of this was listened to. The tests assert measured properties of the generated buffers (level at the loop point, band placement, pitch, decay, no clipping), not that the result sounds good.
- [~] **Passenger animation is now implemented; passenger voices are still placeholders.** `PassengerVisual` (new) drives Idle/Walk/Board/Seated/Exit plus reaction gestures on a pooled articulated proxy, bridges authored Animator Controllers through a small parameter contract, resets pose on agent reuse, and thins/hides at the shared crowd LOD bands. `PassengerVisualPool` owns the visuals and reads `PassengerManager` lists without simulating them. **Still missing:** no humanoid animation clips or configured Avatar exist in the project, so the shipped default is the procedural proxy, not realistic skeletal animation; `PassengerReactionLibrary` still has no populated `voiceClips`, so reactions are gestures + subtitles only. See `Assets/_Game/Generated/PASSENGER_ANIMATION_REPORT.md`.
- [ ] **Cloud save is dormant.** All PlayFab paths are behind `#if PLAYFAB_SDK`, and the define is set nowhere (`ProjectSettings.asset` scriptingDefineSymbols is empty). `SaveManager.cs`, `XPSystem.cs`. `PlayFabCloudScript/` is unreachable.
- [ ] **No IAP.** `com.unity.purchasing` installed but zero `UnityEngine.Purchasing` references; no receipt validation.

### 1.3 Repo hygiene

- [ ] Stale `TestResults/` from another machine's path (the committed coverage report and the old `editmode-results.xml` name `/home/vng370/...`). The targeted traffic tests ran, but the full suite did not finish during the latest verification.

---

## 2. Nice-to-have features (backlog)

- [ ] Photo mode challenge missions (shot lists, scored compositions).
- [ ] Dynamic roadworks, diversions, breakdowns, and service disruptions (extend `DynamicEventSystem`).
- [ ] Regional bus-culture packs (authentic vehicles, voices, stops, operations).
- [ ] Community route & livery sharing with moderation.
- [ ] Shareable replay clips and cinematic route recaps.
- [ ] Route mastery / online league standings and ghost exchange.
- [ ] Optional radio with licensed-safe streams or player-owned local audio.
- [ ] Custom destination boards, announcements, and horn packs.
- [ ] Convoy co-op (only after networking/single-player is stable).
- [ ] Accessibility: full localization, colourblind-safe signage set, controller remapping.

---

