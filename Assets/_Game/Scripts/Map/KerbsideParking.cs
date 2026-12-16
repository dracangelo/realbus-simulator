using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Cars parked along the verges of side streets around the bus.
///
/// Each kerb is cut into fixed stretches; a stretch is a parking stretch or not
/// from a hash of its position, and inside one most slots hold a car, so cars
/// cluster the way they do outside shops and flats rather than being sprinkled
/// evenly. The choice is deterministic, so a street looks the same when the bus
/// drives back down it. Cars stand on the verge (<see cref="StreetscapePolicy.ParkingOffset"/>
/// behind the asphalt edge), never in a running lane, keep clear of junctions and
/// bus stops, and face the flow on their own side of the road.
///
/// They are static shells from the traffic catalog with one box collider, so the
/// bus can scrape one, and they are pooled per model.
/// </summary>
public class KerbsideParking : MonoBehaviour
{
    public static KerbsideParking Instance { get; private set; }

    public float loadRadius = 230f;
    public float unloadRadius = 280f;
    public int maxParked = StreetscapePolicy.MaxParkedCars;
    [Tooltip("Cars placed per frame while a street fills.")]
    [Min(1)] public int spawnsPerFrame = 4;
    [Tooltip("Models above this triangle count are left to moving traffic; a parked car is seen up close for a long time but there are many of them.")]
    public int maxModelTriangles = 60000;

    struct SlotKey
    {
        public long way;
        public int ax, az, slot, side;
        public override int GetHashCode() => unchecked((int)way * 397 ^ ax * 31 ^ az * 17 ^ slot * 7 ^ side);
        public override bool Equals(object other) => other is SlotKey k && k.way == way && k.ax == ax && k.az == az && k.slot == slot && k.side == side;
    }

    struct Candidate
    {
        public SlotKey key;
        public Vector3 centre, facing;
        public uint seed;
        public float distance;
    }

    sealed class Parked
    {
        public GameObject go;
        public int model;
        public Vector3 centre;
    }

    readonly Dictionary<SlotKey, Parked> active = new Dictionary<SlotKey, Parked>();
    /// <summary>Slots tested and refused (a building, a junction, a shelter); forgotten when the bus moves on.</summary>
    readonly HashSet<SlotKey> refused = new HashSet<SlotKey>();
    readonly List<TrafficCatalog.Entry> models = new List<TrafficCatalog.Entry>();
    readonly List<Stack<GameObject>> pools = new List<Stack<GameObject>>();
    readonly Dictionary<long, string> wayTypes = new Dictionary<long, string>();
    readonly List<Candidate> candidates = new List<Candidate>();
    readonly Collider[] overlaps = new Collider[4];
    RoadSurfaceIndex index;
    bool drivesOnLeft = true;
    float nextRefresh;
    bool refreshing;
    Vector3 lastRefreshPoint = new Vector3(float.MaxValue, 0f, 0f);
    float totalWeight;

    public int ActiveCount => active.Count;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Start()
    {
        maxParked = StreetscapePolicy.ForDevice(maxParked, Application.isMobilePlatform);
        drivesOnLeft = RoadSpawnResolver.ResolveCountry()?.DrivesOnLeft ?? true;
        var catalog = Resources.Load<TrafficCatalog>("TrafficCatalog");
        if (catalog != null && catalog.entries != null)
        {
            foreach (var entry in catalog.entries)
            {
                if (entry == null || entry.prefab == null || entry.vehicleType != AIVehicleController.VehicleType.Car) continue;
                if (entry.triangles > maxModelTriangles) continue;
                models.Add(entry);
                pools.Add(new Stack<GameObject>());
                totalWeight += Mathf.Max(.05f, entry.weight);
            }
        }
        if (models.Count == 0)
        {
            Debug.Log("[KerbsideParking] No light car models in the traffic catalog; kerbside parking is off.");
            enabled = false;
        }
    }

    void Update()
    {
        if (refreshing || Time.time < nextRefresh) return;
        var bus = MissionManager.Instance != null ? MissionManager.Instance.busController : null;
        var roads = OSMRoadMeshBuilder.Instance;
        if (bus == null || roads == null || !roads.roadsBuilt || roads.SurfaceIndex == null) return;
        if (index != roads.SurfaceIndex)
        {
            ReleaseAll();
            index = roads.SurfaceIndex;
        }
        EnsureWayTypes();
        if (wayTypes.Count == 0) return;
        nextRefresh = Time.time + 1.2f;
        StartCoroutine(Refresh(bus.transform));
    }

    void EnsureWayTypes()
    {
        if (wayTypes.Count > 0) return;
        var data = OSMLoader.Instance != null ? OSMLoader.Instance.osmData : null;
        if (data == null || data.ways == null) return;
        foreach (var way in data.ways)
            if (way != null && way.IsRoad()) wayTypes[way.id] = way.GetRoadType();
    }

    System.Collections.IEnumerator Refresh(Transform viewer)
    {
        refreshing = true;
        Vector3 player = viewer.position;

        // Let go of cars the bus has left behind.
        var gone = new List<SlotKey>();
        float unloadSqr = unloadRadius * unloadRadius;
        // A stop can register its waiting area after the street was parked up;
        // the kerb at a stop belongs to the bus.
        foreach (var pair in active)
            if (FlatDistanceSquared(pair.Value.centre, player) > unloadSqr || NearBusStop(pair.Value.centre)) gone.Add(pair.Key);
        foreach (var key in gone) Release(key);
        if (FlatDistanceSquared(player, lastRefreshPoint) > 80f * 80f)
        {
            // A refused slot may be fine now: a shelter or a queue has gone. Retest after a real move.
            refused.Clear();
            lastRefreshPoint = player;
        }

        CollectCandidates(player);
        candidates.Sort((a, b) => a.distance.CompareTo(b.distance));

        int placed = 0;
        foreach (var candidate in candidates)
        {
            if (viewer == null) break;
            if (active.Count >= maxParked) break;
            // Out of sight beyond the near street, a car simply appears; inside it, never.
            // Behind the loading screen the whole street is filled at once.
            if (!LoadingScreenUI.GameplayLoadInProgress && candidate.distance < 70f && InView(candidate.centre)) continue;
            if (!Fits(candidate))
            {
                refused.Add(candidate.key);
                continue;
            }
            Spawn(candidate);
            if (++placed % Mathf.Max(1, spawnsPerFrame) == 0) yield return null;
        }
        refreshing = false;
    }

    void CollectCandidates(Vector3 player)
    {
        candidates.Clear();
        float loadSqr = loadRadius * loadRadius;
        foreach (var segment in index.Around(player, loadRadius))
        {
            if (!wayTypes.TryGetValue(segment.wayId, out var type)) continue;
            if (StreetscapePolicy.ParkingStretchChance(type) <= 0f) continue;
            Vector3 delta = segment.b - segment.a; delta.y = 0f;
            float length = delta.magnitude;
            float clearance = StreetscapePolicy.ParkingJunctionClearance;
            if (length < clearance * 2f + StreetscapePolicy.ParkingSlotLength) continue;
            Vector3 along = delta / length;
            Vector3 right = Vector3.Cross(Vector3.up, along);
            int ax = Mathf.RoundToInt(segment.a.x), az = Mathf.RoundToInt(segment.a.z);
            int slots = Mathf.FloorToInt((length - clearance * 2f) / StreetscapePolicy.ParkingSlotLength);
            for (int side = -1; side <= 1; side += 2)
            for (int slot = 0; slot < slots; slot++)
            {
                float distanceAlong = clearance + (slot + .5f) * StreetscapePolicy.ParkingSlotLength;
                Vector3 centre = segment.a + along * distanceAlong + right * side * (segment.halfWidth + StreetscapePolicy.ParkingOffset);
                float distanceSqr = FlatDistanceSquared(centre, player);
                if (distanceSqr > loadSqr) continue;
                var key = new SlotKey { way = segment.wayId, ax = ax, az = az, slot = slot, side = side };
                if (active.ContainsKey(key) || refused.Contains(key)) continue;
                uint baseSeed = unchecked((uint)segment.wayId * 2654435761u ^ (uint)ax * 73856093u ^ (uint)az * 19349663u ^ (uint)(side + 2) * 83492791u);
                int stretch = Mathf.FloorToInt(distanceAlong / StreetscapePolicy.ParkingStretchLength);
                if (!StreetscapePolicy.IsParkingStretch(unchecked(baseSeed + (uint)stretch * 977u), type)) continue;
                uint slotSeed = unchecked(baseSeed + (uint)slot * 7919u);
                if (!StreetscapePolicy.SlotOccupied(slotSeed)) continue;
                candidates.Add(new Candidate
                {
                    key = key,
                    centre = centre,
                    facing = StreetscapePolicy.ParkedFacing(along, side, drivesOnLeft, segment.oneWay),
                    seed = slotSeed,
                    distance = Mathf.Sqrt(distanceSqr)
                });
            }
        }
    }

    /// <summary>True when a car fits the slot: on the verge, clear of junctions, buildings, stops and anything solid.</summary>
    bool Fits(Candidate candidate)
    {
        Vector3 centre = candidate.centre; centre.y = 0f;
        Vector3 along = candidate.facing;
        // The body may not touch any asphalt: that is a crossing street or a bend.
        if (index.Contains(centre, .95f) || index.Contains(centre + along * 2.3f, .95f) || index.Contains(centre - along * 2.3f, .95f)) return false;
        // A street that meets this one within the clearance is a junction mouth.
        float reach = StreetscapePolicy.ParkingJunctionClearance;
        if (index.Contains(centre + along * reach, .3f) || index.Contains(centre - along * reach, .3f)) return false;
        var buildings = OSMBuildingMeshBuilder.Instance;
        if (buildings != null && buildings.OverlapsBuilding(centre, 2.4f)) return false;
        if (BusDepotManager.IsInsideDepot(centre, 4f)) return false;
        if (NearBusStop(centre)) return false;
        // Street planting has no colliders; ask the planting itself.
        var city = LiveCityStreamer.Active;
        if (city != null && (city.BlocksWalkway(centre, .95f) || city.BlocksWalkway(centre + along * 1.6f, .95f) ||
                             city.BlocksWalkway(centre - along * 1.6f, .95f))) return false;
        var rotation = Quaternion.LookRotation(along);
        return Physics.OverlapBoxNonAlloc(centre + Vector3.up * 1f, new Vector3(1.05f, .75f, 2.5f), overlaps, rotation,
            ~0, QueryTriggerInteraction.Ignore) == 0;
    }

    static bool NearBusStop(Vector3 point)
    {
        float limit = StreetscapePolicy.ParkingStopClearance;
        foreach (var anchor in BusStopPlatformRegistry.All)
            if (FlatDistanceSquared(anchor.position, point) < limit * limit) return true;
        var mission = MissionManager.Instance;
        if (mission != null && mission.HasNextStop && FlatDistanceSquared(mission.NextStopWorldPosition, point) < limit * limit) return true;
        return false;
    }

    void Spawn(Candidate candidate)
    {
        int model = PickModel(candidate.seed);
        var pool = pools[model];
        GameObject go = pool.Count > 0 ? pool.Pop() : CreateBody(model, candidate.seed);
        if (go == null) return;
        // A little untidiness: nobody parks perfectly straight.
        float skew = (StreetscapePolicy.Roll(candidate.seed * 31u) - .5f) * 5f;
        var rotation = Quaternion.LookRotation(candidate.facing) * Quaternion.Euler(0f, skew, 0f);
        go.transform.SetPositionAndRotation(new Vector3(candidate.centre.x, .02f, candidate.centre.z), rotation);
        TrafficLivery.Apply(go, models[model].prefab.name, (int)(candidate.seed % 100000u));
        go.SetActive(true);
        active[candidate.key] = new Parked { go = go, model = model, centre = candidate.centre };
    }

    GameObject CreateBody(int model, uint seed)
    {
        var entry = models[model];
        var go = Instantiate(entry.prefab, transform);
        go.name = $"Parked_{entry.prefab.name}";
        ImportedVehicleVisualRepair.DisableEmbeddedCameras(go.transform);
        TrafficBodyOptimizer.Prepare(go);
        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        // A parked shell needs one solid box so the bus can scrape it, nothing more.
        if (go.GetComponentInChildren<Collider>() == null)
        {
            var box = go.AddComponent<BoxCollider>();
            box.center = entry.bounds.center;
            box.size = entry.bounds.size;
        }
        foreach (var body in go.GetComponentsInChildren<Rigidbody>(true)) Destroy(body);
        return go;
    }

    int PickModel(uint seed)
    {
        float roll = StreetscapePolicy.Roll(seed * 13u + 5u) * totalWeight;
        for (int i = 0; i < models.Count; i++)
        {
            roll -= Mathf.Max(.05f, models[i].weight);
            if (roll <= 0f) return i;
        }
        return models.Count - 1;
    }

    void Release(SlotKey key)
    {
        if (!active.TryGetValue(key, out var parked)) return;
        active.Remove(key);
        if (parked.go == null) return;
        parked.go.SetActive(false);
        pools[parked.model].Push(parked.go);
    }

    void ReleaseAll()
    {
        var keys = new List<SlotKey>(active.Keys);
        foreach (var key in keys) Release(key);
        refused.Clear();
    }

    static bool InView(Vector3 point)
    {
        var camera = Camera.main;
        if (camera == null) return false;
        Vector3 viewport = camera.WorldToViewportPoint(point + Vector3.up);
        return viewport.z > 0f && viewport.x > -.1f && viewport.x < 1.1f && viewport.y > -.1f && viewport.y < 1.1f;
    }

    static float FlatDistanceSquared(Vector3 a, Vector3 b) { a.y = b.y = 0f; return (a - b).sqrMagnitude; }
}
