using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Bounded, deterministic ambient scenery along loaded roads. Never owns road physics.</summary>
public class LiveCityStreamer : MonoBehaviour
{
    public LiveCityCatalog catalog;
    public float loadRadius = 340f;
    public float unloadRadius = 400f;

    // Budgets and spacing drive how much street dressing exists. They are raised
    // well above the original values so the city reads as populated and planted:
    // placement is bounded per frame, so denser dressing costs frame time
    // gradually rather than all at once.
    public int maxProps = StreetscapePolicy.PlantingBudget;
    /// <summary>
    /// Props are kept alive out to the load radius but only drawn near the bus. The
    /// far half of a 340 m ring is a few pixels of greenery, and keeping thousands of
    /// those renderers in the shadow pass was most of the street scene's draw cost.
    /// </summary>
    public float propRenderDistance = SceneryLodPolicy.VegetationRenderDistance;
    /// <summary>
    /// Benches, signs and rocks stop being readable long before a tree does, so
    /// they leave the draw and shadow passes earlier. The object stays alive.
    /// </summary>
    public float tinyPropRenderDistance = SceneryLodPolicy.TinyPropRenderDistance;
    public float pedestrianRenderDistance = SceneryLodPolicy.PedestrianRenderDistance;
    public int triangleBudget = 14000000;
    public int maxWalkers = CrowdPerformancePolicy.MaxAmbientWalkers;
    [Tooltip("Distance between placement samples along a road. Smaller = denser.")]
    [Min(2f)] public float spacing = 2.6f;
    [Tooltip("Models placed per frame while a street fills. Higher fills faster and costs more frame time.")]
    [Min(1)] public int instancesPerFrame = 16;
    [Tooltip("Chance a kerb sample plants the first row of greenery behind it, so streets have depth instead of a single line of trees.")]
    [Range(0f, 1f)] public float secondRowChance = 0.95f;
    // Street lights and road signs are not kerb scatter: StreetFurnitureStreamer
    // places lamps along every lit road and signs where the road network needs them.
    [Tooltip("Extra distance behind the kerb row for the first planting row, in metres.")]
    public float secondRowOffset = 3.2f;
    [Tooltip("How many planting rows may stand behind the kerb row, each half as likely as the one in front of it.")]
    [Range(0, 4)] public int deepRowCount = 4;

    [Header("Open ground")]
    [Tooltip("Side of one open-ground cell, in metres. The scatter plants inside these, not along a road.")]
    [Min(6f)] public float scatterCellSize = 22f;
    [Tooltip("Greenery spots offered per open-ground cell.")]
    [Range(1, 6)] public int scatterPerCell = 5;
    [Tooltip("Chance an offered spot is actually planted, so greenery clumps like parks and verges instead of covering the ground evenly.")]
    [Range(0f, 1f)] public float scatterChance = 0.82f;
    [Tooltip("Most greenery props standing away from any road at once.")]
    public int maxScatterProps = StreetscapePolicy.OpenGroundPlantingBudget;

    const float FirstSampleOffset = 12f;
    /// <summary>Key offset that keeps a deeper-row prop distinct from the kerb sample it grew from.</summary>
    const int SecondRowKeyOffset = 1000000;
    /// <summary>Side value reserved for scattered greenery, so it cannot collide with a kerb sample.</summary>
    const int ScatterSide = 0;
    /// <summary>Triangles at which a scenery model still carries its full share of the planting.</summary>
    public const int GreeneryTriangleBudget = 6000;

    /// <summary>
    /// A stable per-instance size multiplier for greenery. The packs contain only a
    /// handful of tree and shrub models, and a street planted with the same tree at
    /// the same size reads as a copy-paste however many are placed; the same four
    /// models at different sizes read as an avenue.
    /// </summary>
    public static float ScaleFor(uint seed, LiveCityCatalog.Kind kind)
    {
        switch (kind)
        {
            case LiveCityCatalog.Kind.Tree: return 0.78f + seed % 55 * 0.01f;
            case LiveCityCatalog.Kind.Plant: return 0.80f + seed % 70 * 0.01f;
            case LiveCityCatalog.Kind.Rock: return 0.70f + seed % 90 * 0.01f;
            default: return 1f;
        }
    }
    /// <summary>
    /// Share of the planting one scenery model asks for. The packs hold three trees of
    /// 40 000-55 000 triangles and one of 5 000; planted evenly, the first three spend the
    /// whole scenery budget on a couple of hundred trees, which is why a street looked bare
    /// however high the prop count went. Cheap models carry the planting, dense ones appear.
    /// </summary>
    public static float ModelWeight(int triangles)
        => Mathf.Clamp(GreeneryTriangleBudget / (float)Mathf.Max(1, triangles), .05f, 1f);

    /// <summary>
    /// Deterministic weighted pick among the models of one kind. Pure, so the choice can be
    /// checked without a scene.
    /// </summary>
    public static LiveCityCatalog.Entry PickWeighed(IList<LiveCityCatalog.Entry> entries, LiveCityCatalog.Kind kind, uint seed)
    {
        if (entries == null) return null;
        float total = 0f;
        LiveCityCatalog.Entry last = null;
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry == null || entry.prefab == null || entry.kind != kind) continue;
            total += ModelWeight(entry.triangles);
            last = entry;
        }
        if (last == null || total <= 0f) return null;

        float roll = seed % 1000 / 1000f * total;
        float accumulated = 0f;
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry == null || entry.prefab == null || entry.kind != kind) continue;
            accumulated += ModelWeight(entry.triangles);
            if (roll <= accumulated) return entry;
        }
        return last;
    }

    /// <summary>
    /// Scrambles a spot's seed. Consecutive seeds differ in their low bits only, and both
    /// rules below divide by constants, so without this every spot in a run of cells lands
    /// on the same point and every one of them is planted.
    /// </summary>
    public static uint MixScatterSeed(uint seed)
    {
        seed ^= seed >> 16; seed *= 0x7feb352du;
        seed ^= seed >> 15; seed *= 0x846ca68bu;
        seed ^= seed >> 16;
        return seed;
    }

    /// <summary>Where inside its open-ground cell a spot sits, as a fraction of the cell. Pure.</summary>
    public static Vector2 ScatterOffset(uint seed)
    {
        uint mixed = MixScatterSeed(seed);
        return new Vector2(mixed % 977 / 977f, mixed / 977 % 977 / 977f);
    }

    /// <summary>True when an open-ground spot is planted rather than left as bare ground. Pure.</summary>
    public static bool ScatterPlants(uint seed, float chance)
        => MixScatterSeed(seed) / 13 % 100 < Mathf.Clamp01(chance) * 100f;

    struct Candidate
    {
        public RoadSurfaceIndex.Segment segment;
        public int sample, side;
        public Vector3 center, direction;
        public uint seed;
    }
    sealed class Spawned
    {
        public GameObject go;
        public LiveCityCatalog.Entry entry;
        public Vector3 center, direction;
        public Quaternion rotation;
        public float radius, phase;
        /// <summary>Radius kept clear of buildings: the canopy for most props, the trunk for a street tree.</summary>
        public float footprint;
        /// <summary>Radius this prop blocks at walking height.</summary>
        public float walkRadius;
        public Vector2Int gridCell;
        public bool scattered;
        /// <summary>Seconds accumulated since this walker last had its pose updated.</summary>
        public float animationTimer;
    }
    readonly Dictionary<(RoadSurfaceIndex.Segment, int, int), Spawned> active = new Dictionary<(RoadSurfaceIndex.Segment, int, int), Spawned>();
    /// <summary>Only the pedestrians, so the per-frame walk tick does not scan every prop.</summary>
    readonly List<Spawned> walkerItems = new List<Spawned>();
    /// <summary>Trees and plants, updated on the slower sway cadence.</summary>
    readonly List<Spawned> swaying = new List<Spawned>();
    /// <summary>One shared placement key per open-ground cell, so a scattered prop knows where it came from.</summary>
    readonly Dictionary<Vector2Int, RoadSurfaceIndex.Segment> scatterCells = new Dictionary<Vector2Int, RoadSurfaceIndex.Segment>();
    /// <summary>Way id reserved for the open-ground keys; no real road can own it.</summary>
    const long ScatterWayId = long.MinValue;
    readonly Collider[] overlaps = new Collider[16];
    /// <summary>
    /// Active props by grid cell. The spacing test used to compare every candidate
    /// with every prop already standing, which is quadratic in the planting and was
    /// the real ceiling on how green a street could get.
    /// </summary>
    readonly Dictionary<Vector2Int, List<Spawned>> grid = new Dictionary<Vector2Int, List<Spawned>>();
    const float GridCellSize = 16f;
    float largestRadius = 1f;
    RoadSurfaceIndex index;

    /// <summary>The live streamer, if one is running.</summary>
    public static LiveCityStreamer Active { get; private set; }
    int triangles, walkers;
    public int ActiveCount => active.Count;
    public int WalkerCount => walkers;
    public int TriangleCount => triangles;

    /// <summary>True once the first near-ring pass of props and planting has finished.</summary>
    public bool InitialPassComplete { get; private set; }
    public int RoadOverlapCount
    {
        get
        {
            int count = 0;
            // Measured at ground level: a street tree's canopy may shade the footway, its trunk may not stand in the road.
            foreach (var item in active.Values) if (index != null && index.Contains(item.center, item.walkRadius)) count++;
            return count;
        }
    }

    void OnEnable() { Active = this; StartCoroutine(Stream()); }
    void OnDisable()
    {
        if (Active == this) Active = null;
        StopAllCoroutines();
        foreach (var item in active.Values) if (item.go != null) Destroy(item.go);
        active.Clear(); walkerItems.Clear(); swaying.Clear(); grid.Clear();
        scatterCells.Clear(); triangles = walkers = 0; index = null;
    }

    static Vector2Int GridCell(Vector3 point)
        => new Vector2Int(Mathf.FloorToInt(point.x / GridCellSize), Mathf.FloorToInt(point.z / GridCellSize));

    void Track(Spawned item)
    {
        item.gridCell = GridCell(item.center);
        if (!grid.TryGetValue(item.gridCell, out var list)) grid[item.gridCell] = list = new List<Spawned>();
        list.Add(item);
        largestRadius = Mathf.Max(largestRadius, item.radius);
    }

    void Untrack(Spawned item)
    {
        if (item == null || !grid.TryGetValue(item.gridCell, out var list)) return;
        list.Remove(item);
        if (list.Count == 0) grid.Remove(item.gridCell);
    }

    /// <summary>
    /// True when a prop of <paramref name="radius"/> at <paramref name="position"/> would
    /// stand closer than <paramref name="padding"/> to a prop already placed. A walker
    /// only keeps clear of other walkers; it may pass a tree or a bench.
    /// </summary>
    bool Crowded(Vector3 position, float radius, float padding, bool walkersOnly)
    {
        float reach = radius + largestRadius + padding;
        var lo = GridCell(position - new Vector3(reach, 0f, reach));
        var hi = GridCell(position + new Vector3(reach, 0f, reach));
        for (int x = lo.x; x <= hi.x; x++)
        for (int z = lo.y; z <= hi.y; z++)
        {
            if (!grid.TryGetValue(new Vector2Int(x, z), out var list)) continue;
            foreach (var item in list)
            {
                if (walkersOnly && item.entry.kind != LiveCityCatalog.Kind.Pedestrian) continue;
                float limit = radius + item.radius + padding;
                if (FlatDistanceSquared(position, item.center) < limit * limit) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// True when street dressing stands in the way of someone walking through
    /// <paramref name="point"/>. A tree only blocks at its trunk; its canopy is
    /// overhead. Ambient walkers are not obstacles.
    /// </summary>
    public bool BlocksWalkway(Vector3 point, float radius)
    {
        float reach = radius + largestRadius;
        var lo = GridCell(point - new Vector3(reach, 0f, reach));
        var hi = GridCell(point + new Vector3(reach, 0f, reach));
        for (int x = lo.x; x <= hi.x; x++)
        for (int z = lo.y; z <= hi.y; z++)
        {
            if (!grid.TryGetValue(new Vector2Int(x, z), out var list)) continue;
            foreach (var item in list)
            {
                if (item.entry.kind == LiveCityCatalog.Kind.Pedestrian) continue;
                float limit = radius + item.walkRadius;
                if (FlatDistanceSquared(point, item.center) < limit * limit) return true;
            }
        }
        return false;
    }

    /// <summary>Radius a prop of this kind blocks at walking height.</summary>
    public static float WalkRadiusFor(LiveCityCatalog.Kind kind, float radius)
        => kind == LiveCityCatalog.Kind.Tree ? Mathf.Min(radius, StreetscapePolicy.TreeTrunkWalkRadius) : radius;

    /// <summary>
    /// Where a kerb-row prop stands behind the asphalt edge, and the radius it keeps
    /// clear of walls. A street tree is set at a fixed trunk line with its canopy over
    /// the footway; pushing the whole canopy behind the kerb used to put the trunk
    /// inside the first building, so the planting was refused on every built-up street.
    /// </summary>
    public static void KerbPlacement(LiveCityCatalog.Kind kind, float radius, out float offsetFromEdge, out float buildingClearance)
    {
        if (kind == LiveCityCatalog.Kind.Tree)
        {
            offsetFromEdge = StreetscapePolicy.StreetTreeTrunkOffset;
            buildingClearance = Mathf.Min(radius, StreetscapePolicy.TreeTrunkClearance);
            return;
        }
        // A street light's bounds include its cantilever arm, which reaches over
        // the carriageway. Set the pole close to the kerb and let the arm span
        // the road instead of pushing the whole model back by half its width.
        float setback = kind == LiveCityCatalog.Kind.StreetLight ? Mathf.Min(radius, .9f) : radius;
        offsetFromEdge = setback + 1.8f;
        buildingClearance = radius;
    }

    IEnumerator Stream()
    {
        if (catalog == null) catalog = Resources.Load<LiveCityCatalog>("LiveCityCatalog");
        if (catalog == null || catalog.entries.Length == 0)
        {
            Debug.LogWarning("[LiveCity] No catalog. Run Tools > RealBus > Setup > Build Live City Models.");
            InitialPassComplete = true;
            yield break;
        }
        // An authored value may be larger than the crowd policy allows; the policy
        // is the ceiling so a scene tweak cannot quietly reintroduce a full crowd.
        // Ambient scenery walkers also follow the quality tier, which keeps a
        // phone from streaming the same pavement crowd as a desktop.
        int tierBudget = CrowdPerformancePolicy.BudgetForQuality(
            QualitySettings.GetQualityLevel(), Application.isMobilePlatform,
            CrowdPerformancePolicy.MaxAmbientWalkers);
        maxWalkers = CrowdPerformancePolicy.ClampWalkerBudget(
            Mathf.Min(maxWalkers <= 0 ? tierBudget : maxWalkers, tierBudget),
            CrowdPerformancePolicy.MaxAmbientWalkers);
        maxProps = StreetscapePolicy.ForDevice(maxProps, Application.isMobilePlatform);
        maxScatterProps = StreetscapePolicy.ForDevice(maxScatterProps, Application.isMobilePlatform);

        while (enabled)
        {
            var roads = OSMRoadMeshBuilder.Instance;
            var buildings = OSMBuildingMeshBuilder.Instance;
            if (roads == null || !roads.roadsBuilt || buildings == null || !buildings.buildingsBuilt)
            { yield return null; continue; }
            if (index != roads.SurfaceIndex)
            {
                foreach (var item in active.Values) if (item.go != null) Destroy(item.go);
                active.Clear(); walkerItems.Clear(); swaying.Clear(); grid.Clear();
                scatterCells.Clear(); triangles = walkers = 0;
                index = roads.SurfaceIndex;
            }
            var bus = MissionManager.Instance != null ? MissionManager.Instance.busController : FindAnyObjectByType<BusController>();
            if (bus != null && index != null)
            {
                yield return Refresh(bus.transform, buildings);
                InitialPassComplete = true;
            }
            yield return new WaitForSeconds(1f);
        }
    }

    IEnumerator Refresh(Transform viewer, OSMBuildingMeshBuilder buildings)
    {
        Vector3 player = viewer.position;
        float walkerRetireSqr = CrowdPerformancePolicy.WalkerRetireDistanceMeters * CrowdPerformancePolicy.WalkerRetireDistanceMeters;
        var remove = new List<(RoadSurfaceIndex.Segment, int, int)>();
        foreach (var pair in active)
            if (FlatDistanceSquared(pair.Value.center, player) > Mathf.Max(loadRadius + 30f, unloadRadius) * Mathf.Max(loadRadius + 30f, unloadRadius)
                || (pair.Value.entry.kind == LiveCityCatalog.Kind.Pedestrian && FlatDistanceSquared(pair.Value.center, player) > walkerRetireSqr)
                || buildings.OverlapsBuilding(pair.Value.center, pair.Value.footprint))
                remove.Add(pair.Key);
        foreach (var key in remove)
        {
            var item = active[key];
            triangles -= item.entry.triangles;
            if (item.entry.kind == LiveCityCatalog.Kind.Pedestrian) walkers--;
            Forget(item);
            Untrack(item);
            Destroy(item.go); active.Remove(key);
        }
        var candidates = new List<Candidate>();
        foreach (var segment in index.Around(player, loadRadius))
        {
            Vector3 delta = segment.b - segment.a;
            float length = delta.magnitude;
            if (length < 20f) continue;
            Vector3 direction = delta / length;
            float projection = Vector3.Dot(player - segment.a, direction);
            int from = Mathf.Max(0, Mathf.FloorToInt((projection - loadRadius) / spacing));
            int to = Mathf.Min(Mathf.FloorToInt((length - FirstSampleOffset) / spacing), Mathf.CeilToInt((projection + loadRadius) / spacing));
            for (int sample = from; sample <= to; sample++)
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 center = segment.a + direction * (FirstSampleOffset + sample * spacing);
                if (FlatDistanceSquared(center, player) > loadRadius * loadRadius || active.ContainsKey((segment, sample, side))) continue;
                candidates.Add(new Candidate { segment = segment, sample = sample, side = side, center = center, direction = direction,
                    seed = PlacementSeed(segment.wayId, center, side) });
            }
        }
        Vector3 viewForward = viewer != null ? ViewPriority.ResolveForward(viewer) : Vector3.forward;
        candidates.Sort((a, b) =>
        {
            float scoreA = ViewPriority.Score(player, viewForward, ViewPriority.DefaultFovDegrees, a.center);
            float scoreB = ViewPriority.Score(player, viewForward, ViewPriority.DefaultFovDegrees, b.center);
            return scoreA.CompareTo(scoreB);
        });
        int examined = 0;
        int placedThisFrame = 0;
        int placedTotal = 0;
        foreach (var candidate in candidates)
        {
            if (viewer == null || FlatDistanceSquared(viewer.position, player) > 30f * 30f) yield break;
            if (active.Count >= Mathf.Max(0, maxProps)) break;
            int batch = InitialPassComplete ? 24 : 64;
            if (++examined % batch == 0) yield return null; // Bound rejection/clearance work briskly at startup, smoothly during drive.
            var entry = SelectEntry(candidate.seed);
            if (entry == null || entry.prefab == null || triangles + entry.triangles > triangleBudget) continue;
            bool walking = entry.kind == LiveCityCatalog.Kind.Pedestrian;
            float walkerSpawnSqr = CrowdPerformancePolicy.CrossingSpawnRadiusMeters * CrowdPerformancePolicy.CrossingSpawnRadiusMeters;
            if (walking && (walkers >= maxWalkers || FlatDistanceSquared(candidate.center, player) > walkerSpawnSqr))
            {
                entry = SelectVegetationEntry(candidate.seed);
                if (entry == null || entry.prefab == null || triangles + entry.triangles > triangleBudget) continue;
                walking = false;
            }
            float scale = ScaleFor(candidate.seed, entry.kind);
            float radius = Mathf.Max(.4f, new Vector2(entry.bounds.extents.x, entry.bounds.extents.z).magnitude) * scale;
            Vector3 right = Vector3.Cross(Vector3.up, candidate.direction);
            KerbPlacement(entry.kind, radius, out float edgeOffset, out float wallClearance);
            Vector3 position = candidate.center + right * candidate.side * (candidate.segment.halfWidth + edgeOffset);
            position.y = .08f;
            // A street tree's canopy may reach over the footway but not over the road.
            float roadClearance = entry.kind == LiveCityCatalog.Kind.Tree ? Mathf.Min(radius, edgeOffset - .9f) : radius;
            if (!Clear(position, roadClearance, wallClearance, buildings)) continue;
            if (walking)
            {
                bool clear = true;
                // Dense kerbside planting leaves fewer uninterrupted runs than the
                // old sparse streets did. A five-sample run along the pavement is
                // enough for the short ambient walk cycle and keeps a walker from
                // being rejected by a tree two sample steps away.
                for (int step = -2; step <= 2; step++)
                    if (!Clear(position + candidate.direction * step, radius, radius, buildings)) { clear = false; break; }
                if (!clear)
                {
                    entry = SelectVegetationEntry(candidate.seed);
                    if (entry == null || entry.prefab == null || triangles + entry.triangles > triangleBudget) continue;
                    walking = false;
                    scale = ScaleFor(candidate.seed, entry.kind);
                    radius = Mathf.Max(.4f, new Vector2(entry.bounds.extents.x, entry.bounds.extents.z).magnitude) * scale;
                    // The walker's spot is on the footway; a tree there belongs on the trunk line.
                    KerbPlacement(entry.kind, radius, out edgeOffset, out wallClearance);
                    position = candidate.center + right * candidate.side * (candidate.segment.halfWidth + edgeOffset);
                    position.y = .08f;
                    roadClearance = entry.kind == LiveCityCatalog.Kind.Tree ? Mathf.Min(radius, edgeOffset - .9f) : radius;
                    if (!Clear(position, roadClearance, wallClearance, buildings)) continue;
                }
            }
            // A walker may pass a tree or bench on the pavement. Only keep walkers
            // from overlapping each other; vegetation keeps its full clearance from
            // every prop.
            if (Crowded(position, radius, walking ? 0.2f : 0.8f, walking)) continue;
            Vector3 towardRoad = -right * candidate.side;
            Quaternion rotation = Quaternion.LookRotation(towardRoad);
            if (entry.kind == LiveCityCatalog.Kind.Tree || entry.kind == LiveCityCatalog.Kind.Plant || entry.kind == LiveCityCatalog.Kind.Rock)
                rotation = Quaternion.Euler(0, candidate.seed % 360, 0);
            else if (entry.kind == LiveCityCatalog.Kind.StreetLight)
            {
                // The imported lamp posts carry their arm on local +X. LookRotation
                // puts local +Z on the target, so build the forward vector from the
                // kerb direction to put local +X (the arm) over the road.
                Vector3 forward = Vector3.Cross(towardRoad, Vector3.up);
                if (forward.sqrMagnitude > .001f)
                    rotation = Quaternion.LookRotation(forward, Vector3.up);
            }
            else if (entry.kind == LiveCityCatalog.Kind.RoadSign)
            {
                // Signs face the traffic that approaches them. Both kerbs get the
                // same treatment, so a sign reads from the lane beside it.
                rotation = Quaternion.LookRotation(candidate.side > 0 ? -candidate.direction : candidate.direction);
            }
            var go = Instantiate(entry.prefab, position, rotation, transform);
            // Street planting does not need a shadow pass of its own: the ground now
            // receives the building shadows, which are the ones that give the street
            // its shape, and these props are what pushed the shadow pass over budget.
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.transform.localScale = Vector3.one * scale;
            // A shared green variant per placement keeps a row of the same tree
            // from reading as a clone while preserving GPU instancing.
            ImportedFoliageVariation.Apply(go, entry.kind, candidate.seed);
            // Advertisements and benches are the imported props that still carried
            // no albedo. Decorate after the instance exists so the variant follows
            // this exact placement seed and survives streaming out and back.
            StreetTextureLibrary.Decorate(go, entry.kind, candidate.seed);
            ApplySceneryLod(go, entry);
            var spawned = new Spawned { go = go, entry = entry, center = position,
                direction = candidate.direction, rotation = rotation, radius = radius, phase = (candidate.seed % 1000) * .01f,
                footprint = walking ? radius : wallClearance, walkRadius = WalkRadiusFor(entry.kind, radius) };
            active[(candidate.segment, candidate.sample, candidate.side)] = spawned;
            Track(spawned);
            triangles += entry.triangles;
            if (walking) { walkers++; walkerItems.Add(spawned); }
            else RegisterSwaying(spawned);
            // The first few props are sorted into the player's view. Opening the
            // loading gate there is enough for the first frame; the rest of the
            // street keeps filling while the player is already in the bus.
            if (!InitialPassComplete && ++placedTotal >= 12) InitialPassComplete = true;
            if (++placedThisFrame >= Mathf.Max(1, instancesPerFrame)) { placedThisFrame = 0; yield return null; }

            // Planting rows behind the kerb make a street read as planted rather than
            // as a single line of trees, and they fill the strip between the road and
            // the building line that used to stay bare. Each row back is half as
            // likely as the one in front of it, so a verge thins out toward the walls.
            float depth = secondRowOffset;
            for (int deepRow = 0; deepRow < Mathf.Clamp(deepRowCount, 0, 4); deepRow++)
            {
                if (candidate.seed % 100 >= secondRowChance * 100f * Mathf.Pow(.5f, deepRow)) break;
                uint deepSeed = candidate.seed + 991u * (uint)(deepRow + 1);
                var deep = SelectVegetationEntry(deepSeed);
                if (deep == null || deep.prefab == null || triangles + deep.triangles > triangleBudget) break;
                float deepScale = ScaleFor(deepSeed, deep.kind);
                float deepRadius = Mathf.Max(.4f, new Vector2(deep.bounds.extents.x, deep.bounds.extents.z).magnitude) * deepScale;
                Vector3 deepPosition = candidate.center + right * candidate.side * (candidate.segment.halfWidth + deepRadius + 1.8f + depth);
                deepPosition.y = .08f;
                depth += secondRowOffset + deepRadius * .5f;
                int deepKey = candidate.sample + SecondRowKeyOffset * (deepRow + 1);
                if (active.ContainsKey((candidate.segment, deepKey, candidate.side)) || !Clear(deepPosition, deepRadius, deepRadius, buildings)) break;
                if (Crowded(deepPosition, deepRadius, .8f, false)) break;
                Quaternion deepRotation = Quaternion.Euler(0, deepSeed % 360, 0);
                var deepGo = Instantiate(deep.prefab, deepPosition, deepRotation, transform);
                foreach (var renderer in deepGo.GetComponentsInChildren<Renderer>(true))
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                deepGo.transform.localScale = Vector3.one * deepScale;
                ImportedFoliageVariation.Apply(deepGo, deep.kind, deepSeed);
                var deepSpawned = new Spawned { go = deepGo, entry = deep, center = deepPosition,
                    direction = candidate.direction, rotation = deepRotation, radius = deepRadius, phase = (deepSeed % 1000) * .01f,
                    footprint = deepRadius, walkRadius = WalkRadiusFor(deep.kind, deepRadius) };
                active[(candidate.segment, deepKey, candidate.side)] = deepSpawned;
                Track(deepSpawned);
                triangles += deep.triangles;
                RegisterSwaying(deepSpawned);
                if (++placedThisFrame >= Mathf.Max(1, instancesPerFrame)) { placedThisFrame = 0; yield return null; }
            }
        }

        PruneScatterCells(player);
        yield return Scatter(player, viewer, buildings);
    }

    /// <summary>Forgets open-ground keys the player has left far enough behind that none of their props can return.</summary>
    void PruneScatterCells(Vector3 player)
    {
        if (scatterCells.Count < 64) return;
        var stale = new List<Vector2Int>();
        float limit = Mathf.Max(unloadRadius + scatterCellSize * 2f, loadRadius + 60f);
        foreach (var pair in scatterCells)
        {
            Vector3 center = new Vector3(pair.Key.x * scatterCellSize, 0f, pair.Key.y * scatterCellSize) + Vector3.one * scatterCellSize * .5f;
            if (FlatDistanceSquared(center, player) > limit * limit) stale.Add(pair.Key);
        }
        foreach (var key in stale) scatterCells.Remove(key);
    }

    LiveCityCatalog.Entry SelectEntry(uint seed)
    {
        int roll = (int)(seed % 100);
        LiveCityCatalog.Kind kind;
        // Keep greenery as the dominant street dressing while reserving a visible
        // share for walkers. They are capped and only spawned inside the near ring.
        // A random sign on a random kerb told the driver nothing, so signs and
        // lamps come from StreetFurnitureStreamer instead.
        if (roll < 50) kind = LiveCityCatalog.Kind.Tree;
        else if (roll < 84) kind = LiveCityCatalog.Kind.Plant;
        else if (roll < 89) kind = LiveCityCatalog.Kind.Pedestrian;
        else if (roll < 94) kind = LiveCityCatalog.Kind.Bench;
        else if (roll < 97) kind = LiveCityCatalog.Kind.Billboard;
        else kind = LiveCityCatalog.Kind.Rock;

        var picked = PickWeighed(catalog.entries, kind, seed / 10);
        // The new pack is optional. If a kind has not been imported yet, fall back
        // to planting rather than dropping the kerb sample.
        return picked != null ? picked : SelectVegetationEntry(seed);
    }

    LiveCityCatalog.Entry SelectVegetationEntry(uint seed)
    {
        LiveCityCatalog.Kind kind = (seed % 2 == 0) ? LiveCityCatalog.Kind.Tree : LiveCityCatalog.Kind.Plant;
        return PickWeighed(catalog.entries, kind, seed / 13);
    }

    /// <summary>
    /// Plants the ground between the roads: parks, verges, back gardens and the empty
    /// ground at the edge of the built-up area. Roadside planting cannot reach most of it,
    /// because a canopy needs metres of clearance on every side and the infill fills the
    /// pavement right up to the kerb, so a tree offered to the kerb row is rejected by the
    /// building it would grow into.
    /// </summary>
    IEnumerator Scatter(Vector3 player, Transform viewer, OSMBuildingMeshBuilder buildings)
    {
        // Scatter fills the gaps between loaded roads. If there is no road within
        // the load ring the player is outside the city (or a teleport has just
        // left it), so planting open ground there would keep thousands of props
        // alive in the void and make unloading impossible.
        bool hasRoad = false;
        foreach (var _ in index.Around(player, loadRadius)) { hasRoad = true; break; }
        if (!hasRoad) yield break;

        var origin = ScatterCell(player);
        int ringCount = Mathf.CeilToInt(loadRadius / scatterCellSize);
        int plantedThisFrame = 0;
        int scattered = ScatterCount();
        for (int ring = 0; ring <= ringCount; ring++)
        for (int dx = -ring; dx <= ring; dx++)
        for (int dz = -ring; dz <= ring; dz++)
        {
            if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != ring) continue;
            if (scattered >= maxScatterProps || active.Count >= Mathf.Max(0, maxProps)) yield break;
            var cell = origin + new Vector2Int(dx, dz);
            Vector3 corner = new Vector3(cell.x * scatterCellSize, 0f, cell.y * scatterCellSize);
            if ((corner + Vector3.one * scatterCellSize * .5f - player).sqrMagnitude > loadRadius * loadRadius) continue;
            var segment = ScatterSegment(cell);
            for (int slot = 0; slot < Mathf.Max(1, scatterPerCell); slot++)
            {
                if (viewer == null || FlatDistanceSquared(viewer.position, player) > 30f * 30f) yield break;
                if (active.ContainsKey((segment, slot, ScatterSide))) continue;
                if (scattered >= maxScatterProps || active.Count >= Mathf.Max(0, maxProps)) yield break;
                Vector2 offset = ScatterOffset(unchecked((uint)(cell.x * 73856093 + cell.y * 19349663 + slot * 83492791)));
                Vector3 position = corner + new Vector3(offset.x * scatterCellSize, .08f, offset.y * scatterCellSize);
                uint seed = PlacementSeed(unchecked((long)cell.x * 73856093L ^ (long)cell.y * 19349663L), position, slot);
                if (!ScatterPlants(seed, scatterChance)) continue;
                var entry = SelectVegetationEntry(seed);
                if (entry == null || entry.prefab == null || triangles + entry.triangles > triangleBudget) continue;
                float scale = ScaleFor(seed, entry.kind);
                float radius = Mathf.Max(.4f, new Vector2(entry.bounds.extents.x, entry.bounds.extents.z).magnitude) * scale;
                // A scattered prop belongs on open ground, never on asphalt or in a building.
                if (!Clear(position, radius, radius, buildings)) continue;
                if (Crowded(position, radius, .8f, false)) continue;

                Quaternion rotation = Quaternion.Euler(0, seed % 360, 0);
                var go = Instantiate(entry.prefab, position, rotation, transform);
                foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                go.transform.localScale = Vector3.one * scale;
                ImportedFoliageVariation.Apply(go, entry.kind, seed);
                ApplySceneryLod(go, entry);
                var scatteredItem = new Spawned { go = go, entry = entry, center = position, direction = Vector3.forward,
                    rotation = rotation, radius = radius, phase = (seed % 1000) * .01f, scattered = true,
                    footprint = radius, walkRadius = WalkRadiusFor(entry.kind, radius) };
                active[(segment, slot, ScatterSide)] = scatteredItem;
                Track(scatteredItem);
                triangles += entry.triangles;
                RegisterSwaying(scatteredItem);
                scattered++;
                if (++plantedThisFrame >= Mathf.Max(1, instancesPerFrame) / 2) { plantedThisFrame = 0; yield return null; }
            }
        }
    }

    int ScatterCount()
    {
        int count = 0;
        foreach (var item in active.Values) if (item.scattered) count++;
        return count;
    }

    /// <summary>One shared index segment per open-ground cell, so the placement keys stay stable.</summary>
    RoadSurfaceIndex.Segment ScatterSegment(Vector2Int cell)
    {
        if (scatterCells.TryGetValue(cell, out var cached)) return cached;
        Vector3 corner = new Vector3(cell.x * scatterCellSize, 0f, cell.y * scatterCellSize);
        var segment = new RoadSurfaceIndex.Segment { a = corner, b = corner + Vector3.forward * scatterCellSize, halfWidth = 0f, wayId = ScatterWayId };
        scatterCells[cell] = segment;
        return segment;
    }

    Vector2Int ScatterCell(Vector3 point)
        => new Vector2Int(Mathf.FloorToInt(point.x / scatterCellSize), Mathf.FloorToInt(point.z / scatterCellSize));

    bool Clear(Vector3 position, float roadRadius, float wallRadius, OSMBuildingMeshBuilder buildings)
    {
        if (index.Contains(position, roadRadius + .8f) || buildings.OverlapsBuilding(position, wallRadius + .5f)) return false;
        // Probe above the flat road ground; includes existing shelters, fuel props
        // and parked cars, not ground slabs. A street tree only needs its trunk clear.
        return Physics.OverlapBoxNonAlloc(position + Vector3.up * 1.5f, new Vector3(wallRadius, 1f, wallRadius), overlaps,
            Quaternion.identity, ~0, QueryTriggerInteraction.Ignore) == 0;
    }

    float cullTick;
    float swayTick;

    void Update()
    {
        var bus = MissionManager.Instance != null ? MissionManager.Instance.busController : null;
        bool havePlayer = bus != null;
        Vector3 player = havePlayer ? bus.transform.position : transform.position;

        cullTick += Time.deltaTime;
        if (cullTick >= 0.5f)
        {
            cullTick = 0f;
            if (havePlayer) CullDistantProps(player);
        }

        // Two short lists instead of a scan of every active prop: walkers need a
        // per-frame distance tier, planting only needs a slow sway tick.
        AnimateWalkers(player, havePlayer);
        AnimateSway();
    }

    void RegisterSwaying(Spawned item)
    {
        if (item == null || item.entry == null) return;
        if (item.entry.kind == LiveCityCatalog.Kind.Tree || item.entry.kind == LiveCityCatalog.Kind.Plant)
            swaying.Add(item);
    }

    void Forget(Spawned item)
    {
        if (item == null) return;
        walkerItems.Remove(item);
        swaying.Remove(item);
    }

    /// <summary>
    /// Walks the ambient crowd at a distance-appropriate cadence. The pose is a
    /// pure function of time, so skipping updates thins the cost without slowing
    /// the walk, and a walker past the cutoff keeps its last pose.
    /// </summary>
    void AnimateWalkers(Vector3 player, bool havePlayer)
    {
        for (int i = walkerItems.Count - 1; i >= 0; i--)
        {
            var item = walkerItems[i];
            if (item == null || item.go == null) { walkerItems.RemoveAt(i); continue; }
            if (!item.go.activeSelf) continue;

            float distance = havePlayer ? Mathf.Sqrt(FlatDistanceSquared(item.center, player)) : 0f;
            if (!CrowdPerformancePolicy.AnimatesAt(distance)) continue;

            item.animationTimer += Time.deltaTime;
            float interval = CrowdPerformancePolicy.AnimationInterval(distance);
            if (interval > 0f && item.animationTimer < interval) continue;
            item.animationTimer = 0f;

            float t = Time.time + item.phase;
            float along = Mathf.PingPong(t * 1.1f, 12f) - 6f;
            Vector3 direction = (Mathf.Repeat(t * 1.1f, 24f) < 12f ? 1f : -1f) * item.direction;
            float sway = CrowdPerformancePolicy.UsesFullAnimation(distance) ? Mathf.Sin(t * 7f) * 1.5f : 0f;
            Quaternion walkRot = Quaternion.LookRotation(direction) * Quaternion.Euler(0, 0, sway);
            item.go.transform.SetPositionAndRotation(item.center + item.direction * along, walkRot);
        }
    }

    void AnimateSway()
    {
        if (swaying.Count == 0) return;
        swayTick += Time.deltaTime;
        if (swayTick < CrowdPerformancePolicy.SwayIntervalSeconds) return;
        swayTick = 0f;

        for (int i = swaying.Count - 1; i >= 0; i--)
        {
            var item = swaying[i];
            if (item == null || item.go == null) { swaying.RemoveAt(i); continue; }
            if (!item.go.activeSelf) continue;
            float t = Time.time + item.phase;
            item.go.transform.rotation = item.rotation * Quaternion.Euler(Mathf.Sin(t * .8f) * .4f, 0, Mathf.Sin(t * .6f) * .35f);
        }
    }

    /// <summary>
    /// Distance culling for detailed imported props that arrive without a LODGroup.
    /// Props built by the importer carry baked LODs (the model simplified), and
    /// trees and plants with artist LODs keep theirs. Pedestrians are left alone.
    /// </summary>
    void ApplySceneryLod(GameObject go, LiveCityCatalog.Entry entry)
    {
        if (go == null || entry == null || entry.kind == LiveCityCatalog.Kind.Pedestrian)
            return;
        if (!SceneryLodPolicy.NeedsLod(entry.triangles, SceneryLodPolicy.PropLodTriangleThreshold))
            return;

        SceneryLodBuilder.Attach(go, entry.bounds, SceneryLodPolicy.PropLod1ScreenHeight,
            SceneryLodPolicy.PropLod2ScreenHeight, SceneryLodPolicy.PropTint(entry.kind), castShadows: false);
    }

    /// <summary>
    /// Draws only the props close enough to read. Inactive objects are skipped by
    /// culling, the shadow pass and their per-frame sway, while the prop stays in the
    /// active table so walking back toward it is instant rather than a re-spawn.
    /// </summary>
    void CullDistantProps(Vector3 player)
    {
        foreach (var item in active.Values)
        {
            if (item.go == null) continue;
            float limit = RenderDistanceFor(item.entry);
            float sqr = Mathf.Max(20f, limit);
            sqr *= sqr;
            bool visible = FlatDistanceSquared(item.center, player) <= sqr;
            if (item.go.activeSelf != visible) item.go.SetActive(visible);
        }
    }

    /// <summary>
    /// A bench or sign is a handful of pixels past a hundred metres; a tree still
    /// reads as a canopy at twice that. Using one radius for both kept thousands of
    /// tiny street objects in the shadow pass for no visible gain.
    /// </summary>
    float RenderDistanceFor(LiveCityCatalog.Entry entry)
    {
        if (entry == null) return propRenderDistance;
        switch (entry.kind)
        {
            case LiveCityCatalog.Kind.Pedestrian:
                return pedestrianRenderDistance;
            case LiveCityCatalog.Kind.Bench:
            case LiveCityCatalog.Kind.Billboard:
            case LiveCityCatalog.Kind.Rock:
            case LiveCityCatalog.Kind.StreetLight:
            case LiveCityCatalog.Kind.RoadSign:
                return tinyPropRenderDistance;
            default:
                return propRenderDistance;
        }
    }

    public static uint PlacementSeed(long way, Vector3 point, int side)
    {
        unchecked
        {
            uint hash = (uint)way ^ (uint)(way >> 32);
            hash = (hash ^ (uint)Mathf.RoundToInt(point.x * 10)) * 16777619;
            hash = (hash ^ (uint)Mathf.RoundToInt(point.z * 10)) * 16777619;
            return (hash ^ (uint)side) * 16777619;
        }
    }
    static float FlatDistanceSquared(Vector3 a, Vector3 b) { a.y = b.y = 0; return (a - b).sqrMagnitude; }
    public static bool OverlapsPolygon(Vector3 point, float radius, IList<Vector3> polygon)
    {
        if (polygon == null || polygon.Count < 3) return false;
        point.y = 0;
        bool inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            Vector3 a = polygon[i], b = polygon[j]; a.y = b.y = 0;
            if ((point - RoadSpawnResolver.ProjectOnSegment(point, a, b)).sqrMagnitude <= radius * radius) return true;
            if ((a.z > point.z) != (b.z > point.z) && point.x < (b.x - a.x) * (point.z - a.z) / (b.z - a.z) + a.x) inside = !inside;
        }
        return inside;
    }
}
