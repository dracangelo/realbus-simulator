# Phase 3: real map integration

Implements and repairs the code for RealBus_MasterTimeline.docx sections 3.1–3.8. The Phase 3 milestone is not certified: Unity compilation, physical-device driving, airplane mode, and streaming at 80 km/h still require execution in Unity.

## Run the integration scene

1. Open `Assets/_Game/Scenes/MapTest.unity` on its own, then press Play. The fixture builds the Phase 2 bus and generates real road meshes with MeshColliders from the included Nairobi OSM files. It adds no buildings or mission systems. The bus stays kinematic while roads build, then spawns on a road with the parking brake engaged. Press P to release.
2. Use W/S/A/D or the touch controls; the existing button, steering-wheel, and tilt schemes remain available. Stop markers use GPS coordinates. All geometry appears at runtime.
3. Optional Mapbox background: set `REALBUS_MAPBOX_TOKEN` in the environment used to launch Unity, or enter the token in the running test scene and click **Enable map tiles**. The token is kept in memory; it is not written to an asset. Default style is `mapbox/streets-v12`, zoom 16. The project already includes Mapbox SDK sources; this scene uses the project's existing raster streaming adapter and the CoordinateConverter abstraction. It does not instantiate an AbstractMap alongside the raster adapter.
4. Click **Download 2 km area**, wait for all tiles, then select **Offline test mode** and enable tiles again to reload from cache. Test airplane mode on an actual device separately. Cache limit is 500 MiB with LRU eviction; previously downloaded areas can be evicted. A completed request is not sufficient: download completion checks whether files remain cached.
5. **Import real OSM routes** runs the runtime importer. It keeps only road-connected routes and, by default, applies the timeline's 6–40 stops / 3–25 km filter. Missing paths cause rejection, never straight-line substitutes.

Without a token, the bundled OSM roads, stops, and route previews can load offline; the Mapbox imagery cannot appear until downloaded. Background tiles have no colliders in MapTest: the separate OSM road meshes support the bus. Roads are flattened to one elevation; this fixture does not reconstruct bridges or terrain grades.

## Included data and route workflow

The existing Nairobi pack has 870 road ways and 39 stop nodes. `Cities/NBO/routes.json` adds a public Overpass snapshot of three actual Matatu relations, retrieved 2026-09-10 (OSM base timestamp 14:37:51 UTC):

| Route | OSM relation | Stops in snapshot | Status |
| --- | --- | --- | --- |
| 1 | 3225698 | 4 | OSM preview; below minimum stop count; disconnected directed path |
| 2 | 3225904 | 6 | OSM preview; disconnected directed path |
| 3 | 3225965 | 5 | OSM preview; below minimum stop count; disconnected directed path |

These historical OSM relation names/members are imported data, not a claim about current operating schedules. All three parse and retain their multi-way geometry and stop locations. Their member ordering/coverage is insufficient for validated end-to-end routes. Preview polylines may contain discontinuities and their raw length is not a trusted driving distance. MapTest labels these previews and excludes unvalidated routes from the runtime city's availableRoutes. Included member road geometry supplements the central road pack so outer stops can be inspected.

Use **Tools → RealBus → Phase 3 → Import included Nairobi OSM previews** to save those three relations as BusRoute assets under `Assets/_Game/Routes/OSMPreviews`. Preview assets preserve relation IDs and both stop representations; they are explicitly unvalidated.

Use **Tools → RealBus → OSM → Auto-Generate Bus Routes (Overpass)** for corridor-generated drafts from road/stop data. The existing editor supports clustering, filtering, split/merge, and return variants. In Route Editor, assign **Roads JSON for validation** and a CoordinateConverter, then click **Rebuild road-following path and validate** after moving, adding, deleting, reversing or reordering stops. This regenerates directed paths, GPS geometry, metrics, headings, and legacy stop data. Failed validation preserves the existing asset. For a larger route, supply the road network covering the entire route, not only a CBD bounding box. Draft generation and preview import do not certify real-world service routes.

Runtime OSMRouteImporter supports optional `localRoadsJson` and `localRoutesJson` TextAssets for reproducible offline imports. Return routes deep-copy stops and rerun directed pathfinding. Repeated imports replace matching route IDs in city registration instead of appending duplicates.

## Integration changes

- Tile coverage uses latitude and zoom rather than the old 200 m approximation. It wraps longitude, clamps polar indices, prioritizes nearest tiles, and includes both the 2 km bus-centered disk and forward lookahead. Unload radius remains 3 km. Failed downloads retry after 15 seconds.
- Initial LOD mesh work is retried if worker capacity was full; unloaded/recreated tile results use distinct build versions. Downloaded textures transfer ownership without leaking a second full-resolution source texture. Cache images remain readable for LOD generation. Collider ownership is configurable independently from visual LOD.
- Cache corruption falls through to re-download, HTTP errors do not globally declare the device offline, LRU jobs are serialized, and predownload cancellation drains workers before a new download can start. Predownload textures are destroyed and byte estimates use cached file size. OfflineMapsUI reports failed tiles/cancellation rather than presenting every 100% response count as offline-ready.
- Queries format decimals invariantly and union stop/fuel selections. Relation resolution joins ways and node tags. Route parsing includes every member way, honors reverse member direction, and recognizes platform roles.
- RoadGraph handles `oneway=-1`, roundabouts, incoming-only snap segments, OSM node identity at grade-separated crossings, and speeds above the default heuristic ceiling. Directed path construction rejects unreachable legs and updates metrics after routing.
- RoadSurfaceType carries OSM surface metadata without requiring new project tags. The wheel surface detector recognizes asphalt, cobblestone/sett, and dirt/gravel. Grip follows the 3.3 table (asphalt 1.0×, cobblestone 0.85×, dirt 0.65×, wet asphalt 0.7×). `RoadConditions` adds per-surface wet behaviour, rolling resistance, aquaplaning, snow and ice; see Phase2PhysicsSetup.md. Production roads read OSM `surface`/`smoothness`, and shoulders are dirt.
- Phase3City1 is Nairobi. Phase3City2–5 are explicitly disabled placeholders, with no additional city downloads. City selection clears stale streamed tiles when moving the origin. WGS84 validation accepts (0,0) and rejects NaN/out-of-range coordinates.

## Route planning (3.7A): one planner for both tools

`RouteCorridorPlanner` (OSM folder) holds the routing used by both the runtime importer (`RoadRoutePathBuilder`) and the editor generator (**Auto-Generate Bus Routes**):

- **Snap with direction.** Each stop projects onto the nearest directed road segment, within *Max stop→road snap* (default 60 m). On one-way roads it travels with the road. In the editor generator, a stop more than 1.5 m to one side of a two-way road takes that side's direction of travel. *Driving side* defaults to the matched city's country, otherwise left-hand (Kenya). Runtime relation imports keep their stop order and leave two-way stops undirected.
- **Legs.** The bus leaves each stop in its direction and arrives at the next from behind. Each leg takes the shortest legal path, and U-turns cost 600 m. Paths now pass through the stop points instead of the nearest intersection. Drafts that still contain a U-turn are flagged `usable, N U-turn(s): check stop order`.
- **Corridors.** Clusters are split by direction of travel. Near-duplicate stops (platform plus stop position, *Merge duplicate stops within*, default 25 m) are merged. Stops are ordered along the corridor's main axis, with backtracking penalised. A corridor with more than *Max stops* is split into consecutive routes instead of being discarded. The return variant uses the opposite-direction stops on the same stretch; if there are too few, it reverses the outbound stops.
- **Difficulty.** One classifier: highway 2 (at least half the length on motorway/trunk or roads ≥ 70 km/h), urban dense 4 (stops under 400 m apart, or slow streets with stops under 600 m apart), suburban 3, plus one step (up to 5) for a hilly route. Before a path exists, stop spacing decides. Route time is estimated after difficulty, fixing an ordering bug where every draft was timed as difficulty 3.
- **Destination.** `BusRoute.destinationName` is filled from OSM `to` (runtime) or the last meaningful stop name (editor). The HUD shows it, falling back to parsing the route name for older assets.

## Map streaming indicator (3.4)

`TileStreamManager` adds `TileStreamingIndicator`. It shows a spinner in the top-left of the safe area while Mapbox tiles download or tile LOD meshes build. It appears after 0.4 s of activity and hides after 0.3 s idle. A scene-assigned `loadingSpinner` image is used if present; before this change that field was never assigned, so no indicator ever showed.

Offline maps (3.5) live in Settings → Depot downloads (city selector, MB estimate, progress, cancel). The older `OfflineMapsUI` component is not used by any scene.

## Street life: road surfaces, lamps, signs, guardrails

**Setup.** Run **Tools → RealBus → Setup → Build Street Furniture** once, or let it run by itself the first time the editor opens. It writes `Resources/StreetFurnitureCatalog.asset`, one prefab per item under `Resources/StreetFurniture/` with baked meshes (the source FBXs are git-ignored), and a report at `Generated/STREET_FURNITURE.md`. The road textures under `Resources/RoadSurfaces/` come from `tools/build_road_surface_textures.py`.

- **Road surfaces (`RoadSurfaceLibrary`).** Each way gets one of six shared looks:
  - fresh asphalt, worn asphalt, old asphalt and cracked asphalt, cut from the road packs' textures without their painted lines;
  - concrete, used for concrete and paving tags;
  - murram, used for dirt and gravel tags.

  Surface tags decide first, then `smoothness`, then the road class with a fixed per-way roll (motorways mostly fresh, residential streets mostly old or cracked). `RealBus/Asphalt` maps the texture along the road (`_RoadSpace`), so it follows bends, and the ribbon now has tangents, so the normal maps light correctly. The shader reads the road weather that the tyres use (`RoadConditions.PublishToShaders`): wet roads darken and shine, puddles collect in wheel ruts, ice glazes, and snow wears away in the wheel tracks.
- **Lamps (`StreetFurnitureLayout.LampRuleFor`).** Every lit road is lamped; there is no 700-lamp budget any more.

  | Road | Lamp | Position | Spacing |
  |---|---|---|---|
  | Motorway or trunk with a central median | Highway double mast | Median | 42 m |
  | Other motorway or trunk | Highway single | Nearside; both sides staggered on two-way roads | 40–44 m |
  | Primary or secondary with a median | Double-arm pole | Median | 34 m |
  | Primary or secondary, 11 m or wider | Single-arm pole | Both sides, staggered | 36 m |
  | Other primary or secondary | Single-arm pole | Nearside | 34 m |
  | Tertiary | Crossbar double lamp | Nearside | 38 m |
  | Residential, unclassified, living street | Single-arm pole at 0.85 scale | Nearside | 42 m |

  Service roads, tracks, `lit=no` and unpaved roads stay dark unless tagged `lit=yes`. Poles stand 0.9 m behind the kerb with the arm over the road, and never within 11 m of a junction node.
- **Signs, from the road network.**
  - A minor approach to a bigger road gets STOP when the bigger road is primary or above, otherwise GIVE WAY. The board stands 6 m before the node, is withdrawn if a traffic signal stands within 30 m, and is not placed for traffic on a roundabout ring.
  - Roundabout entries get GIVE WAY plus a roundabout warning 45 m ahead.
  - One-way streets produce NO LEFT/RIGHT TURN, or TURN LEFT/RIGHT when only one way out is open.
  - Slip roads joining a motorway or trunk get MERGE.
  - Posted limits of 30, 40 or 50 are signed 20 m in and repeated every 700 m. There is no board for 60 or 80, so none is invented.
  - Roads at 60 km/h or more, and all trunk roads and motorways, get a bend warning 60 m before any curve of more than 45° within 50 m. The board is mirrored for left bends. Undivided main roads also get NO OVERTAKING there.
  - KEEP LEFT stands on each median nose, mirrored where traffic keeps right.
  - TWO-WAY marks the point where a one-way street opens out.
  - UNEVEN ROAD or SLIPPERY marks the entries to unpaved, rough, cobbled or muddy roads.
  - PARKING marks the start of a car-park aisle.
  - Bollards stand on the corners of primary and secondary crossroads.
- **Streaming (`StreetFurnitureStreamer`).**
  - The road builder passes each way's source nodes in as it is built.
  - Placements on any road surface, or too close to an earlier prop, are dropped.
  - Placements are held in a 64 m grid and spawned from pools within 360 m of the camera, nearest first.
  - At spawn, a placement inside a building footprint, or overlapping a static collider at head height, is dropped.
  - Lamp poles carry a thin collider.
- **Night.**
  - Lamp glass and the poles' emission maps glow on runtime copies of their materials.
  - Every lamp throws an additive light pool on the road (`RealBus/LightPool`).
  - The 12 nearest lamp heads (6 on mobile), within 170 m, carry a pooled spot light with no shadows. The quality tier's pixel-light count still applies.
- **Guardrails (`GuardrailBuilder`).** A W-beam rail with posts every 4 m lines both edges of motorways, motorway slip roads and road bridges. It uses the road pack's battered-steel texture and is built to follow the road. It opens wherever another road's surface comes within 1.5 m, so slip roads and junctions stay open. It is visual only; the existing kerb colliders still hold the bus.
- **Road works.** A `ConstructionZone` event closes the nearside lane about 220 m ahead on the route: ROAD WORKS 70 m before, a seven-cone taper, jersey barriers along 40 m, and cones closing the end. These are visual only and are cleared when the event resolves.
- Random road signs on the kerb (`LiveCityStreamer.roadSignPercent`) are gone. `StreetLightManager` is replaced by the streamer.
- **Junction topology fix.** `OSMParser.ParseOverpassJson` gave every geometry point a new synthetic id, so no two ways ever shared a node and the loaded network had no junctions (`OSMData.intersectionNodeIds` was always empty). It now keeps the OSM node ids that Overpass returns with `out geom`. Nairobi's 870 road ways meet at 699 junctions, 100 of them crossroads. A way without ids gets negative synthetic ids, which cannot collide with real ones.

Checks: `StreetFurnitureTests` (22 EditMode tests: lamp rules and spacing, junction, roundabout, merge and turn signs, bends, speed limits, work zone, guardrail mesh, `MeasureLamp`, surface looks, road-weather globals, the parser keeping shared node ids). Two batch tools check the visuals:
- `AssetContactSheet.RunBatch` renders every generated prefab from -Z, so you can confirm each sign shows its face and each lamp arm reaches to +X.
- `StreetscapeCapture.Run` plays GameScene and writes day, dusk and night views plus a driver's view of the nearest junction sign. It logs counts; a typical Nairobi run has about 2,000 placements, about 130 spawned around the bus, 12 realtime lamps and about 30 guardrail runs.

## Depot yards

A depot is placed beside the route's first stop (`BusDepotManager.TrySpawnDepotAndResolveBay`), and it now owns the ground it stands on:

- **Yard zone.** Placement claims a rotated rectangle over the apron (`RegisterZone`, apron + 2 m margin); `ReleaseCurrentDepot` withdraws it. Mapped OSM buildings (`OSMBuildingMeshBuilder.TryProcessBuildingWay`), fictional infill (`ProceduralBuildingFill.Clear`) and synthetic buildings all refuse that ground, and whatever already stands in it is evicted when the yard is placed (`ClearDepotOverlaps`, which also drops the records and buckets so streaming cannot rebuild them).
- **Yard roads.** The yard lays its own asphalt through the shared road builder (`BuildRoadSegmentMesh`, `BuildLaneMarkings`): a one-way entry aisle, a U-turn and a one-way exit aisle, 5 m wide, with MeshColliders and the road friction material, all registered in `RoadSurfaceIndex` under one synthetic negative way id so building infill, street furniture and spawn clearing treat them as road. `RoadSurfaceIndex.Remove(wayId)` withdraws them on release. Both driveways cross the yard edge and stop 1 m past the kerb, so they meet the street as junctions; without a road builder the same two driveways are laid as plain tarmac slabs.
- **Layout.** The bay row sits behind the driving band, entry and exit aisles never overlap, the departure gate is the exit driveway meeting the road, floodlights are nudged (or dropped) until they clear every aisle, the dispatch sign hangs above the bays, and imported depot buildings are kept only inside a 20 m per-axis budget — the shipped `Parking+Garage` prop measures 200 m (525 m as placed) and `parking` a 52 m lot, so the yard refuses both and builds its own workshop. Before that rule the imported garage contributed a ~300 m invisible BoxCollider and a 200 m slab over the depot, the road and the surrounding block.

- **Props are judged by the lanes, not only by their size.** `PropStandsInYardLane` measures a placed prop's plan-view footprint from its renderers and colliders and refuses it against the real lane corridors (pure `FootprintOverlapsLanes`: corner distance, lane-endpoint-in-footprint, segment crossing). Imported structures, the procedural workshop, floodlights and parked fleet buses all go through it; `PropsStandingInYardLanes()` returns the names of any offender, so "nothing stands in the lanes" is a one-call assertion. The 20 m budget stays as well, because a prop can fit any budget and still swallow the block.
- **Departure.** A route start puts the bus in Bay 1 with the parking brake set, and throttle is gated on that brake, so the bus could not be driven out until the player found the park-brake control. `BusController` now releases the brake when the driver applies throttle from a standstill (`ShouldReleaseParkingBrake`; never while the foot brake, service interlock, empty tank or motion applies), and the dispatch subtitle points at the exit lane instead of a key.
- **Yard traffic.** `DepotTrafficSpawner`, created as a child of the depot, builds an 8-node private `AIRoadGraph` from the yard's own lane points - street approach, entry driveway, entry aisle, U-turn, exit aisle, exit driveway, street departure - and drives spline vehicles along it. It is one-directional: a vehicle that reaches the far end waits out of sight and re-enters from the top of the street, since the depot knows only one street lane at its kerb. `privateLaneCircuit` keeps `VehiclePool` and `SceneBootstrap` from binding the yard loop as the city graph. Street traffic is held whenever the player's bus is inside the yard, so it can never block the way out.

Verified by `RealismSystemsTests.BusDepotManager_*` (zone rejection and withdrawal, entry/exit separation and index registration, bay/road separation, pole clearance, building eviction, lane-footprint refusal, yard traffic and its hold gate), `BusController_ThrottleReleasesTheParkingBrakeSoADepotBusCanDriveOut`, and the headless `GameScene` smoke run (`Constructed depot … Roads: 3`, `Refused imported depot prop …`, no depot entry in the bus collider overlap probe, and the depot's traffic/`propsInLanes` report).

## Validation performed here

- C# 9 syntax parsing: all 144 game scripts, zero syntax errors (including editor code).
- Executed the actual SlippyTileCoverage source: latitude, zoom, dateline, poles, nearest-first sorting, and duplicate-key checks passed.
- Compiled and exercised the actual MiniJSON / OverpassResponse / BusRouteParser / RoadGraph / RoadRoutePathBuilder source in an isolated .NET harness using minimal test-only Unity math replacements. Three real route relations parsed; all had multi-way geometry. Reverse one-way and incoming-segment snapping checks passed. Full-route connectivity rejection was confirmed for all three snapshots.
- Added Unity EditMode regression tests in Phase3MapTests.cs. Existing coordinate round-trip tests remain available. These Unity tests have not executed here because no Unity editor/assemblies are installed. The isolated math harness is not a substitute for Unity compilation or physics tests.
- Scene/profile GUID checks and `git diff --check` passed.

Remaining acceptance work: compile in Unity 6.3, run EditMode tests, inspect generated road/collider alignment and the three previews, repair/import at least three valid gameplay routes, profile tile transitions at 80 km/h, verify cached-area airplane-mode driving, and profile on S20/A54. Phase 2 physics calibration remains necessary independently of the map integration.

References: [Mapbox Static Tiles API](https://docs.mapbox.com/api/maps/static-tiles/), [Mapbox attribution](https://docs.mapbox.com/help/dive-deeper/attribution/), [OSM one-way semantics](https://wiki.openstreetmap.org/wiki/Key:oneway), [OSM contributors and license](https://www.openstreetmap.org/copyright).
