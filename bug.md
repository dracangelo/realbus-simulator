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

### 1.3 Robustness

- [x] **Near-field traffic movement uses physical forces and steering torque.** Dynamic cars now apply bounded longitudinal, lateral and vertical acceleration plus yaw torque in `FixedUpdate`; velocity and rotation are no longer assigned directly during normal movement. The current GameScene smoke passed with `offLane=0`, `worstSteadyLaneDeviation=0.23m`, and `wrongSide=0`.
- [x] **Local saves recover from one damaged or interrupted write.** Alternating checksummed journal slots preserve the last committed snapshot, while the legacy key remains readable by older builds. Unity EditMode recovery case passed (**1/1**). If both journal copies are corrupted, local recovery is unavailable.
- [x] **Scene-wide lookups no longer run unthrottled in update loops.** The station panel caches service points; camera, route-overlay, scheduled-traffic, floating-origin and distance-culler retries are cached or rate-limited. The source audit found no remaining unthrottled scene search in `Update`, `LateUpdate` or `FixedUpdate`; broader device frame-time profiling is tracked separately from this lookup fix.

### 1.4 Repo hygiene

- [ ] Stale `TestResults/` from another machine's path (the committed coverage report and the old `editmode-results.xml` name `/home/vng370/...`). The targeted traffic tests ran, but the full suite did not finish during the latest verification.
- [ ] Working tree dirty — traffic, bus, save, UI, smoke-check and test sources; generated input-action files; project/editor settings; and `bug.md` remain modified or removed and uncommitted.

---

## 2. Requested changes — OPEN

### 2.5 Presentation & performance
- [~] **More cinematic camera & lighting** — improve chase/cockpit framing, add post-processing / lighting grade. See `MobileCameraController.cs`, `SkyController.cs`, `CinematicAtmosphereController.cs`.
  - **Runtime exposure and colour grade (2026-10-23).** The project is deliberately on the Built-in Render Pipeline with no URP/HDRP or post-processing package, so the brief's "tuned exposure and colour grading" had no implementation. Added `CinematicColorGrade` (`Assets/_Game/Scripts/Map/CinematicColorGrade.cs`) as a single `OnRenderImage` pass using `Assets/_Game/Resources/Shaders/RealBusCinematicGrade.shader`. It applies a gentle exposure trim, contrast/saturation, a warm golden-hour or cool night tint, a small shadow lift and a soft vignette. The rules are pure static functions and are covered by 5 `CinematicGradeTests`.
  - **It cannot disagree with the weather.** The grade reads the same `TimeOfDaySystem` sun elevation and `SkyEnvironmentController` cloud cover as the sun, ambient, fog and reflections. Golden hour adds light and warmth; overcast neutralises and softens; night cools and lifts the deepest shadows slightly. It is attached to `Camera.main` by `CinematicAtmosphereController.ConfigureCameraFeatures` on scene load and after a quality change, and is disabled on the Very Low tier. The shader is in `Resources` and in `GraphicsSettings`' Always Included Shaders, so a player build cannot strip it.
  - **Sun and shadow values now sit in the brief's range.** Clear sun is slightly warm near-white `(1.00, 0.975, 0.935)`, noon tint is `(1.00, 0.985, 0.960)`, clear intensity is `1.20`, shadows are soft, and the clear-sky strength curve is `0.92 → 0.82` instead of falling to `0.70`. The fallback sun pose is a 34° elevation (`Quaternion.Euler(56, 135, 0)`); the dynamic clock still owns the real arc.
  - **Why there is no baked lightmap or Light Probe Group.** The city is streamed procedurally and the world runs a compressed 30-minute day with clear/cloud/fog/rain/wind/overcast/night transitions. A static bake would freeze one hour and one cloud state into the city and then fight the runtime lighting that the brief also requires. The dynamic equivalents are already in place: `RenderSettings.ambientMode = Trilight` with day/night and cloud-scaled ambient, a generated sky cubemap for `RenderSettings.customReflectionTexture`, and the one-shot 36 m realtime bus reflection probe that captures the street/terminal context around the bus. There is no `LightProbeGroup`; imported bus renderers therefore fall back to the runtime ambient and the bus probe rather than baked probes.
  - **Verified 2026-10-23:** `dotnet build GameScripts.csproj` and `GameScriptsTests.Editor.csproj` succeed; `CinematicGradeTests` is **5/5**; full EditMode suite is **578 tests — 569 passed / 9 failed**, the same 9 pre-existing failures. Pinned headless `GameScene` runs:
    - Clear noon — `sunElevation=68.0 sunIntensity=1.120 shadowStrength=0.86 ambientIntensity=1.03 reflectionIntensity=0.52 grade=True gradeExposure=0.998 gradeContrast=1.056 gradeSaturation=1.071 gradeTint=RGBA(0.950,0.972,0.997)`.
    - Clear night — `stars=0.90 moonIntensity=0.128 sunIntensity=0.004 shadowStrength=0.91 ambientIntensity=0.28 reflectionIntensity=0.19 gradeExposure=1.073 gradeSaturation=0.943 gradeTint=RGBA(0.959,0.986,1.055)`.
    - Windy 08:00 — `coverage=0.54 sunIntensity=0.256 shadowStrength=0.46 ambientIntensity=0.85 reflectionIntensity=0.37 grade=True gradeExposure=0.994 gradeContrast=1.034 gradeSaturation=1.022`, with `roadClearance blockedStops=0 crossingKerbs=0`.
  - **Still open:** the grade has only been verified numerically and headlessly. The manual screenshot capture still stalls under software rendering even at `REALBUS_SMOKE_MSAA=1`, so the exposure/vignette strength and the final look need a real display/device pass. Chase/cockpit framing itself is unchanged; this pass covers the lighting and grade half of the item.
- [ ] **Improve loading times** — profile asset import/streaming startup, `SceneBootstrap`, and tile/depot loading; reduce blocking work. The 2026-12-05 GameScene smoke still reported near-field warm-up exceeding its 12.9 s budget, with maps/buildings/scenery unfinished while the scene continued behind the loading card.
## 3. Nice-to-have features (backlog)

- [ ] Photo mode challenge missions (shot lists, scored compositions).
- [ ] Dynamic roadworks, diversions, breakdowns, and service disruptions (extend `DynamicEventSystem`).
- [ ] Dispatcher mode: assign buses/drivers/fares/timetables.
- [ ] Regional bus-culture packs (authentic vehicles, voices, stops, operations).
- [ ] Community route & livery sharing with moderation.
- [ ] Shareable replay clips and cinematic route recaps.
- [ ] Route mastery / online league standings and ghost exchange.
- [ ] Optional radio with licensed-safe streams or player-owned local audio.
- [ ] Custom destination boards, announcements, and horn packs.
- [ ] Convoy co-op (only after networking/single-player is stable).
- [ ] Accessibility: full localization, colourblind-safe signage set, controller remapping.

---

