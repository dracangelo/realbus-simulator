# Phase 2 bus physics

Source: RealBus_MasterTimeline.docx, sections 2.1–2.10.

Open `Assets/_Game/Scenes/PhysicsTestTrack.unity` and enter Play mode. The fixture builds a 500 × 500 m surface, six-wheel bus, 10% hill at x=50, camera and mobile controls. The Inspector's engine/transmission profiles are independent Phase 2 assets; production profiles are unchanged. Geometry is generated at runtime, so inspect Bus_Root during Play mode. Assign an audio loop to its engine AudioSource to hear RPM-driven pitch (no audio asset is bundled).

Keyboard: W throttle, S brake, A/D steering, R retarder, P parking brake, X forward/reverse (only below 1 km/h), Q/E manual shifts, H horn (requires a clip). Automatic shifting is enabled by default; disable `automatic` on the transmission profile for manual-only operation. Touch buttons select Buttons, SteeringWheel, or Tilt; the selection persists. Drag above the steering widget's center for neutral and left/right for steering. Tilt uses the accelerometer with landscape orientation compensation; tune sensitivity on device. The existing InputActions asset now also defines a composite Steer axis. The prototype reads keyboard devices and UI inputs directly through the Input System.

For production buses, preserve wheel ordering FL, FR, ML, MR, RL, RR (front steering wheels may be in either order: inner/outer is chosen from each wheel's lateral position). Add PassengerLoadDynamics and assign the matching PassengerManager. When the manager tracks riders, the load center follows their bus-local positions, so it shifts laterally and vertically as people board through the door, sit, stand and alight; a rider on the platform adds no weight until stepping aboard. Untracked riders (simple simulation, `testPassengerCount`) sit at `passengerCenter`. BusController adds AerodynamicsSystem at start if missing. With `useWeatherWind` on it reads `WindSystem.WindXZ` (X east, Z north) each physics step: head/tailwind changes drag airspeed, and the crosswind component becomes a side force at the center of mass. Turn `useWeatherWind` off to set `windVelocity` by hand. The test fixture deliberately isolates physics from mission, weather and maintenance systems.

## Driving feel: weight, roads, weather, stop-and-go

BusController adds RoadSurfaceDetector, RoadSurfaceFrictionController and BusSurfaceLoads at start if a bus lacks them.

- Tyres: dry-asphalt grip is about 0.9 forward / 0.82 lateral (`dryForwardGrip`, `drySidewaysGrip`), not the old 1.5 / 1.3. The new field names deliberately ignore the old values serialized in bus prefabs.
- Surfaces: RoadConditions defines grip, sliding grip, rolling resistance (Crr) and roughness for each surface. Production roads take `surface` and `smoothness` from their OSM tags; road shoulders are dirt. Wet setts and mud lose the most grip. Mud more than doubles rolling resistance. Above about 55 km/h, standing water causes aquaplaning on paved roads.
- Road weather: the road wets in about 45 s and dries over about 5 min. Standing water drains in about 40 s. Snow settles and melts slowly, and a wet road below 0 °C turns to black ice. See `roadWeather` on the friction controller.
- Chassis: each tyre gets rolling resistance of Crr × its own load, so a laden bus drags more and two wheels on the verge pull the bus that way. Ride roughness is laid along each side's wheel track, so the rear axles hit the bump the front axle crossed. Stability-assist yaw torque scales with grip.
- Powertrain: the throttle takes 0.9 s to open fully. Air brakes build in two stages: a quick rise to 30% (normal stop), then full pressure only while the pedal is held about 1.3 s. Engine braking is zero at idle and stronger in low gears. Gear changes dip drive torque for 0.45 s. The steering box turns at most 36°/s.
- Stop-and-go: with both pedals released, idle creep in Drive/Reverse can hold a 3.5% grade and fades out by 5 km/h. The door brake holds the bus while the doors are open; throttle releases it.

`BrakePedal` / `ThrottlePedal` expose the applied values for HUD or recorder use. Brake fade now follows applied pressure.

## Validation

Run `BusPhysicsTests` in Unity Test Runner / EditMode. These tests cover steering geometry, transmission thresholds/reverse, drag, passenger center of mass, engine curve, parking/service brake interaction and released inputs. They do not replace driving tests.

Use T or Start recording at rest immediately before accelerating; Y or Finish recording closes a CSV under `Application.persistentDataPath`. Each file contains time, speed, RPM, gear, position, body roll/pitch, mass, service brake and parking state. Start a fresh recording for each maneuver. The summary uses -1 for an acceleration threshold never reached. Peak speed is a measured maximum, not proof of a sustained terminal speed. Stop distance starts when full brake is applied between 45 and 55 km/h; apply at 50 for the prescribed test.

| Test | Acceptance | Procedure |
| --- | --- | --- |
| 0–50 | 15–22 seconds | Empty bus, level surface, full throttle from rest |
| 0–80 | 45–65 seconds | Same; longer run needed beyond the pad |
| Top speed | 82–95 km/h | Extend the straight or use a larger surface; hold until speed stabilizes |
| Emergency stop | 22–35 m | Full brake at 50 km/h; inspect CSV/summary |
| U-turn | Fits 24 m wide | Trace CSV x/z footprint including 2.55 m width and 12 m body overhang |
| Roll | 3–6 degrees outward | Hold 40 km/h on a constant-radius turn; inspect roll column |
| Hill start | No rollback on 10% grade | Place bus aligned uphill on ramp in Play mode, hold parking brake, apply throttle and release; inspect displacement |
| Laden comparison | About 30% slower 0–50 | Set PassengerLoadDynamics.testPassengerCount to 80 and repeat identical empty run |

Also measure braking pitch (1–2 degrees), inspect jitter, and profile 60 FPS on S20 / 30+ FPS on A54 and touch latency below 16 ms. Add the test scene temporarily to a device development build for those checks.

## Units and tuning limits

WheelCollider.motorTorque takes Nm: engine torque × gear ratio × differential ratio, divided among the four driven wheels. The timeline's division by wheel radius converts torque to force and must not be passed to motorTorque. Engine braking and retarder use passive brake torque so they cannot accelerate the bus backwards. The R key / retarder button owns the retarder: the descent auto-retarder only releases a retarder it engaged itself, and switching it off mid-descent holds auto engagement back until that descent ends. The retarder behaves like a hydrodynamic one: `retarderStrength` is its wheel torque from `retarderFullEffectKmh` (35 km/h) up, fading to zero at a standstill. It used to rise linearly to the rated figure at 80 km/h and gave a city bus only about 0.27 m/s² at 50 km/h. Values were scaled by 3.5, so every bus gets 1.2–1.9 m/s² at 50 km/h, the range of a real bus retarder: Jambo Shuttle 6,300 Nm, city bus and all imported specs 10,500, Mara Vista 11,550, Safari Link 12,600, Volta E-City 14,700. The R-key retarder applies full torque. The descent auto-retarder works as downhill speed control instead: it holds the speed it engaged at, about 50 km/h on a 6% grade and 52 km/h on 10% after engaging at 50, rather than dragging the bus to a crawl. From 80 to 20 km/h on level road, the manual retarder alone takes the city bus about 11 s. Service braking is 36,000 Nm total for the standard 12.5 t city bus, raised from 12,000 Nm, which stopped it in about 57–59 m from 30–50 km/h and failed the 22–35 m emergency-stop target. A light tap from 30 km/h now stops in about 21 m and a held pedal from 50 km/h in about 25 m. Every bus spec and drivable prefab uses 36,000 Nm, and the garage fleet was scaled by the same factor of 3 so its order is unchanged: Jambo Shuttle minibus 27,600, city bus 36,000, Volta E-City 38,400, Mara Vista double-decker 45,600, Safari Link 18 m articulated 50,400. The parking brake acts on each rear wheel, and fade reaches its maximum 30% reduction after 60 seconds at full brake while moving.

The fixture preserves the specified mass, damping, suspension and tire values. These are starting parameters, not validated calibration. In particular, 0.3 linear damping creates substantial speed-dependent resistance, and 12,000 Nm total braking on 0.5 m wheels gives only about 2 m/s² deceleration for 12 tonnes before other resistance. The document's acceleration, top-speed and stopping-distance targets may require revising those parameters after measurement. Do not mark the milestone passed without actual results.

Validation in this workspace: source/asset consistency and diff whitespace checks passed. Unity execution and EditMode tests could not run: no Unity editor/assemblies were found, generated csproj references another machine, and the dotnet build stops at missing project.assets.json. Driving and physical-device results remain unmeasured.
