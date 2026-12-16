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


## 3. Assets to download (wish list, 2026-12-16)

The code already accepts these and places them; what's missing is the art. Listed by how much each one lifts the game, highest first. Audio is left out on purpose (see 1.2).

**Budgets for the Samsung A54 (the reference device).** Traffic cars under 20k triangles, the player bus under 80k including its interior, people under 4k, trees under 3k with a billboard LOD. Textures at 1024 px (2048 px only for the player bus and its cockpit), imported as ASTC. Models as FBX or GLB, in metres, Y-up, +Z forward, with the pivot at ground level. Put each one in `Assets/unity models/<category>/`; the importers find them by folder. Check each licence allows commercial use in a paid mobile game. CC0 is safest; CC-BY needs a credit screen.

### Highest impact

- [ ] **A right-hand-drive bus cockpit and interior.** Steering wheel on the right, dashboard, driver's seat, cab door, handrails, passenger seats and a ticket area, ideally as part of a city bus or 33-seater bus model. First-person view is where players spend their time, and today it looks into an empty shell. Look for "bus interior" or "bus cockpit" models with separate wheel and door meshes.
- [ ] **A matatu (14-seat minibus, HiAce or Caravan style).** It needs opening side and sliding doors. Kenya's most recognisable vehicle; the traffic system already spawns matatus but has to borrow other models. Use a generic body and paint our own graffiti-style liveries; don't copy a real sacco's artwork.
- [ ] **Realistic everyday traffic.** Today's traffic set is mostly stylised sports cars (Lambo, Bugatti, GTR), which look wrong in Nairobi. Wanted, as realistic low-poly vehicles:
  - Toyota-style saloons and station wagons
  - double-cab pickups
  - a Land Cruiser-style 4x4
  - Probox-style vans
  - a small lorry (Isuzu FRR or NQR style)
  - a fuel tanker
  - a flatbed lorry
- [ ] **Boda boda motorcycles with riders,** plus a **tuk-tuk** and a **handcart (mkokoteni).** The motorcycles need a rider and pillion and their own animation.
- [ ] **Emergency and service vehicles:** an ambulance, a police double-cab, a fire engine, a utility truck, and a county refuse truck. Light-bar meshes should be separate so the lamp code can flash them.
- [ ] **People with African skin tones** (low poly, roughly 2–4k triangles, rigged to a humanoid skeleton). Wanted:
  - office wear, market traders, school uniforms (sweater plus shorts or skirt), elderly passengers, mothers carrying babies
  - with animations from Mixamo (free with an Adobe account): walk, idle, sit, climb steps, hail a bus (arm out), pay a fare, phone call, carry a bag on the head
  - today's pavement crowd and passengers are box figures and proxies, so this is the biggest visual jump after the cockpit

### Environment, Nairobi look

- [ ] **Shopfront and kiosk kit:** a mabati (corrugated iron) kiosk, a duka with a painted wall and roller shutter, a market stall with an umbrella, a mitumba clothes rack, a phone-credit stand, a roadside fruit stand, a water tank on a stand, and painted advertising walls (with generic, made-up brands).
- [ ] **Kenyan-style buildings:**
  - 4–8 storey flats with balconies and window grilles
  - concrete commercial blocks with ground-floor shops
  - single-storey stone houses with iron roofs
  - a petrol station canopy with no brand
  - a church and a mosque as landmarks
- [ ] **Trees and plants of the Highlands:** jacaranda (purple flowering), Nandi flame, acacia (umbrella thorn), eucalyptus, croton and hedge shrubs, bougainvillea on walls, and a dry grass verge. Today's set leans on European trees (hornbeam) and coconut palms, which belong on the coast, not in Nairobi.
- [ ] **Road textures** (ambientCG and Poly Haven are CC0):
  - red murram soil and dusty road shoulders
  - patched and pot-holed asphalt with decals
  - painted kerbs (black and yellow)
  - zebra crossings
  - speed bump markings
  - faded lane paint
- [ ] **Kenyan road signs.** Kenya uses UK-derived designs: stop, give way, the bus stop sign, no entry, speed limits in km/h, school zone.
- [ ] **Bus stops:** a Kenyan concrete stage shelter, a stage at a matatu terminus, and a stage sign pole. The current set is British and German shelters.
- [ ] **Streetlights and poles:** a concrete electricity pole with transformer and wires, and a solar streetlight.

### Sky, weather, effects

- [ ] **Several CC0 HDRI skies from Poly Haven:** clear midday, hazy afternoon, sunset, overcast, night. The day/night cycle can blend them.
- [ ] **Windscreen rain:** a droplet normal map and a wiper-wipe mask, so rain is visible from the cockpit.
- [ ] **Particle textures:** exhaust smoke, dust kicked up off murram, a headlight flare, and a rain splash sprite sheet.
- [ ] **Matatu livery art and decals:** generic, original graffiti-style designs, plus route-number stickers and windscreen banners.

### UI

- [ ] **A symbol fallback font**, for example Noto Sans Symbols 2 (free, OFL licence). The UI fonts have no ★, →, – or • glyphs, so these show as boxes. With a fallback font, text can use them again.
- [ ] **An icon set:** Material Symbols (Apache 2.0) covers fuel, doors, A/C, wipers, hazard lights and the kneeling bus.
- [ ] **City photos or renders** for the city cards and loading screens, one per city.

---
