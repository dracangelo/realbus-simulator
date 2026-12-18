using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// City traffic around the player's bus. Keeps a pool of vehicles built once
/// from the traffic catalog, puts them on the road in a ring around the bus
/// (out of sight when close), takes them away when they fall far behind, and
/// decides which of them are physical bodies: the nearest ones within reach of
/// the bus, up to a budget the device can afford.
/// </summary>
[DefaultExecutionOrder(-20)]
public class TrafficManager : MonoBehaviour
{
    [System.Serializable]
    public class Model
    {
        public string name;
        public GameObject prefab;
        public VehicleClass type;
        public float weight = .2f;
    }

    public static TrafficManager Instance { get; private set; }

    [Header("Setup")]
    public bool enableTraffic = true;
    public AIRoadGraph roadGraph;
    public List<Model> models = new List<Model>();

    [Header("Density")]
    [Tooltip("Vehicles on the road at the quietest hour.")]
    public int quietVehicles = 30;
    [Tooltip("Vehicles on the road at the peak of rush hour.")]
    public int peakVehicles = 85;
    [Tooltip("Vehicles kept in the pool; a few more than the peak so a spawn rarely waits on a despawn.")]
    public int poolSize = 100;

    [Header("Distances (m)")]
    public float spawnInner = 70f;
    public float spawnOuter = 340f;
    public float despawnRadius = 430f;
    [Tooltip("Closer than this a vehicle only appears where the camera cannot see it.")]
    public float hiddenSpawnRadius = 160f;
    public float physicsRadius = 150f;
    public float physicsReleaseRadius = 185f;
    public int physicsBudget = 24;

    public const float LaneWidthPadding = .55f;
    public const float MaxLaneWidth = 5.2f;

    readonly List<TrafficVehicle> active = new List<TrafficVehicle>(128);
    readonly List<TrafficVehicle> persistent = new List<TrafficVehicle>(8);
    readonly List<List<TrafficVehicle>> idle = new List<List<TrafficVehicle>>();
    readonly List<int> candidateNodes = new List<int>(512);
    readonly List<TrafficVehicle> byDistance = new List<TrafficVehicle>(128);
    System.Random random;
    int created;
    float nextTick, nextCandidates;
    Vector3 candidatesCentre = new Vector3(float.MaxValue, 0f, 0f);

    public bool WarmupComplete { get; private set; }
    public int DensityTarget { get; private set; }
    public IReadOnlyList<TrafficVehicle> Active => active;
    public int ActiveCount => active.Count;
    public int PhysicalCount { get; private set; }
    public int PoolCreated => created;
    public int SpawnedTotal { get; private set; }
    public int DespawnedTotal { get; private set; }
    public float WidestModel { get; private set; }

    void Awake()
    {
        Instance = this;
        random = new System.Random(System.Environment.TickCount);
        if (Application.isMobilePlatform)
        {
            quietVehicles = Mathf.Min(quietVehicles, 20);
            peakVehicles = Mathf.Min(peakVehicles, 52);
            poolSize = Mathf.Min(poolSize, 64);
            physicsBudget = Mathf.Min(physicsBudget, 14);
        }
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        RoadTopology.ClearCache();
    }

    void Start()
    {
        if (!enableTraffic) { WarmupComplete = true; return; }
        if (models.Count == 0) LoadModels(models);
        ResolveGraph();
        if (roadGraph != null)
        {
            roadGraph.SyncDrivingSide();
            ApplyLaneWidth(roadGraph);
            Populate(true);
        }
        WarmupComplete = true;
    }

    // ------------------------------------------------------------ models

    /// <summary>
    /// The downloaded vehicle models from the traffic catalog. Full-size buses
    /// run the bus routes instead of wandering (see <see cref="RouteBusService"/>),
    /// a minibus drives like a car, and emergency vehicles are left out.
    /// </summary>
    public void LoadModels(List<Model> into)
    {
        into.Clear();
        var catalog = TrafficCatalog.Load();
        if (catalog != null && catalog.entries != null)
        {
            foreach (var entry in catalog.entries)
            {
                if (entry == null || entry.prefab == null) continue;
                VehicleClass type = entry.vehicleType;
                if (type == VehicleClass.Emergency) continue;
                if (type == VehicleClass.Bus)
                {
                    if (TrafficCatalog.IsFullSizeBus(entry) || MeasurePrefabSize(entry.prefab).y >= TrafficCatalog.FullSizeBusMeters) continue;
                    type = VehicleClass.Car;
                }
                into.Add(new Model
                {
                    name = entry.displayName, prefab = entry.prefab, type = type,
                    weight = Mathf.Clamp(entry.weight > 0f ? entry.weight : .2f, .02f, 1f),
                });
            }
        }
        if (into.Count == 0)
            Debug.LogError("[TrafficManager] The traffic catalog has no vehicles, so the streets stay empty. " +
                "Run Tools > RealBus > Build Everything (or Setup > Build Traffic Models) to build it from Assets/unity models.");
    }

    /// <summary>Body (width, length) of a model from its renderers, whichever way round it was exported.</summary>
    public static Vector2 MeasurePrefabSize(GameObject prefab)
    {
        Vector3 size = MeasurePrefabBounds(prefab);
        return new Vector2(Mathf.Clamp(Mathf.Min(size.x, size.z), 1.2f, 6f), Mathf.Clamp(Mathf.Max(size.x, size.z), 2f, 18f));
    }

    static Vector3 MeasurePrefabBounds(GameObject prefab)
    {
        Vector3 fallback = new Vector3(2f, 1.5f, 4.2f);
        if (prefab == null) return fallback;
        Bounds combined = default;
        bool any = false;
        foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            if (!any) { combined = renderer.bounds; any = true; }
            else combined.Encapsulate(renderer.bounds);
        }
        if (!any || (combined.size.x < .01f && combined.size.z < .01f))
        {
            foreach (var collider in prefab.GetComponentsInChildren<Collider>(true))
            {
                if (collider == null) continue;
                if (!any) { combined = collider.bounds; any = true; }
                else combined.Encapsulate(collider.bounds);
            }
        }
        if (!any) return fallback;
        Vector3 size = combined.size;
        if (Mathf.Max(size.x, size.z) < 2.01f && Mathf.Min(size.x, size.z) < 1.21f) return fallback;
        return size;
    }

    /// <summary>
    /// Builds one traffic vehicle from a model: a stripped-down copy of the model
    /// with its paint, lamps, collider, mass and driver. Inactive until spawned.
    /// </summary>
    public static TrafficVehicle CreateVehicle(GameObject prefab, VehicleClass type, int slot, Transform parent)
    {
        if (prefab == null) return null;
        GameObject go = Instantiate(prefab, parent);
        go.SetActive(true);
        go.name = prefab.name + " (Traffic)";
        ImportedVehicleVisualRepair.DisableEmbeddedCameras(go.transform);
        TrafficBodyOptimizer.Prepare(go);
        foreach (var bus in go.GetComponentsInChildren<BusController>(true)) Remove(bus);
        foreach (var extra in go.GetComponentsInChildren<Rigidbody>(true)) if (extra.gameObject != go) Remove(extra);
        foreach (var collider in go.GetComponentsInChildren<Collider>(true)) if (collider.gameObject != go) Remove(collider);
        TrafficLivery.Apply(go, prefab.name, slot);
        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        Vector3 bounds = MeasurePrefabBounds(prefab);
        Vector2 size = MeasurePrefabSize(prefab);
        var vehicle = go.GetComponent<TrafficVehicle>();
        if (vehicle == null) vehicle = go.AddComponent<TrafficVehicle>();
        vehicle.Configure(type, size.y, size.x, bounds.y);
        var lamps = go.GetComponent<TrafficVehicleLamps>();
        if (lamps == null) lamps = go.AddComponent<TrafficVehicleLamps>();
        lamps.Configure(size.x, size.y);
        go.SetActive(false);
        return vehicle;
    }

    static void Remove(Object target)
    {
        if (target == null) return;
        if (Application.isPlaying) Destroy(target); else DestroyImmediate(target);
    }

    /// <summary>Lanes at least as wide as the widest model plus room either side.</summary>
    void ApplyLaneWidth(AIRoadGraph graph)
    {
        float widest = 0f;
        foreach (var model in models) if (model?.prefab != null) widest = Mathf.Max(widest, MeasurePrefabSize(model.prefab).x);
        if (widest <= 0f) return;
        WidestModel = widest;
        float required = Mathf.Clamp(widest + LaneWidthPadding, AIRoadGraph.MinLaneWidth, MaxLaneWidth);
        graph.SetMinimumLaneWidth(required);
        RoadWidthPolicy.Request(required);
    }

    // ------------------------------------------------------------ the loop

    void ResolveGraph()
    {
        if (roadGraph != null && roadGraph.NodeCount > 0 && !roadGraph.privateLaneCircuit) return;
        roadGraph = AIRoadGraph.FindCityGraph();
    }

    void Update()
    {
        if (!enableTraffic) return;
        if (Time.time < nextTick) return;
        nextTick = Time.time + .25f;
        if (roadGraph == null || roadGraph.NodeCount == 0)
        {
            ResolveGraph();
            if (roadGraph == null) return;
            roadGraph.SyncDrivingSide();
            ApplyLaneWidth(roadGraph);
        }
        Populate(false);
    }

    Vector3 Centre(out bool hasBus)
    {
        RoadUser player = RoadUser.Player;
        hasBus = player != null;
        if (hasBus) return player.transform.position;
        Camera camera = Camera.main;
        return camera != null ? camera.transform.position : transform.position;
    }

    void Populate(bool warmup)
    {
        Vector3 centre = Centre(out _);
        DensityTarget = Mathf.RoundToInt(Mathf.Lerp(quietVehicles, peakVehicles, Mathf.Clamp01(RushHour.Volume)));
        DensityTarget = Mathf.Min(DensityTarget, poolSize);

        Despawn(centre);
        AssignTiers(centre);

        int attempts = warmup ? DensityTarget * 8 : 10;
        for (int i = 0; i < attempts && active.Count < DensityTarget; i++)
            TrySpawn(centre, warmup);
    }

    void Despawn(Vector3 centre)
    {
        Camera camera = Camera.main;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            TrafficVehicle vehicle = active[i];
            if (vehicle == null) { active.RemoveAt(i); continue; }
            Vector3 position = vehicle.transform.position;
            float distance = Flat(position - centre).magnitude;
            bool seen = distance < 140f && Visible(camera, position, 3f);
            bool remove = distance > despawnRadius
                          || !vehicle.HasRoute
                          || position.y < centre.y - 60f
                          || ((vehicle.IsWrecked || vehicle.StuckSeconds > 40f || vehicle.AtRoadEnd) && !seen)
                          || (active.Count > DensityTarget + 6 && distance > spawnOuter && !seen);
            if (!remove) continue;
            Release(vehicle);
            active.RemoveAt(i);
            DespawnedTotal++;
        }
    }

    void Release(TrafficVehicle vehicle)
    {
        vehicle.End();
        vehicle.gameObject.SetActive(false);
        int model = ModelIndexOf(vehicle);
        if (model >= 0) idle[model].Add(vehicle);
    }

    readonly Dictionary<TrafficVehicle, int> modelOf = new Dictionary<TrafficVehicle, int>();
    int ModelIndexOf(TrafficVehicle vehicle) => modelOf.TryGetValue(vehicle, out int index) ? index : -1;

    /// <summary>A vehicle this manager does not spawn (a route bus) but whose physics it still decides.</summary>
    public void RegisterPersistent(TrafficVehicle vehicle)
    {
        if (vehicle != null && !persistent.Contains(vehicle)) persistent.Add(vehicle);
    }

    public void UnregisterPersistent(TrafficVehicle vehicle) => persistent.Remove(vehicle);

    void AssignTiers(Vector3 centre)
    {
        byDistance.Clear();
        foreach (var v in active) if (v != null && v.isActiveAndEnabled) byDistance.Add(v);
        foreach (var v in persistent) if (v != null && v.isActiveAndEnabled && v.HasRoute) byDistance.Add(v);
        byDistance.Sort((a, b) => Flat(a.transform.position - centre).sqrMagnitude.CompareTo(Flat(b.transform.position - centre).sqrMagnitude));
        int physical = 0;
        for (int i = 0; i < byDistance.Count; i++)
        {
            TrafficVehicle v = byDistance[i];
            float distance = Flat(v.transform.position - centre).magnitude;
            bool keep = v.IsPhysical ? distance < physicsReleaseRadius && physical < physicsBudget + 2
                                     : distance < physicsRadius && physical < physicsBudget;
            if (v.IsCrashed || v.IsWrecked) keep = v.IsPhysical || keep;
            v.SetPhysical(keep);
            if (v.IsPhysical) physical++;
        }
        PhysicalCount = physical;
    }

    // ------------------------------------------------------------ spawning

    void RefreshCandidates(Vector3 centre)
    {
        if (Time.time < nextCandidates && Flat(centre - candidatesCentre).sqrMagnitude < 40f * 40f) return;
        nextCandidates = Time.time + 2f;
        candidatesCentre = centre;
        roadGraph.CollectNodesWithin(centre, spawnOuter, candidateNodes, true);
    }

    bool TrySpawn(Vector3 centre, bool warmup)
    {
        if (models.Count == 0) return false;
        RefreshCandidates(centre);
        if (candidateNodes.Count == 0) return false;

        int from = candidateNodes[random.Next(candidateNodes.Count)];
        int[] next = roadGraph.nodes[from].nextNodeIndices;
        if (next == null || next.Length == 0) return false;
        int to = next[random.Next(next.Length)];
        if (!roadGraph.IsValidNode(to) || to == from) return false;

        Vector3 a = roadGraph.GetNodePosition(from), b = roadGraph.GetNodePosition(to);
        float linkLength = Flat(b - a).magnitude;
        if (linkLength < 8f) return false;
        int model = PickModel();
        if (model < 0) return false;
        VehicleClass type = models[model].type;

        int lanes = Mathf.Max(1, roadGraph.GetLaneCount(from, to));
        int lane = type == VehicleClass.Truck || lanes == 1 ? TrafficLane.CruiseLane(roadGraph, from, to) : random.Next(lanes);
        float t = .2f + (float)random.NextDouble() * .6f;
        LaneFrame frame = TrafficLane.Frame(roadGraph, from, to, lane);
        if (!frame.IsValid) return false;
        Vector3 point = frame.PointAt(t);

        float distance = Flat(point - centre).magnitude;
        if (distance < spawnInner || distance > spawnOuter) return false;
        if (!warmup && distance < hiddenSpawnRadius && Visible(Camera.main, point, 4f)) return false;
        if (!TrafficLane.IsOnAsphalt(TrafficLane.RuntimeSurface, point, .3f)) return false;
        if (!RoadUser.IsAreaClear(point, 14f)) return false;

        TrafficVehicle vehicle = Acquire(model);
        if (vehicle == null) return false;
        vehicle.gameObject.SetActive(true);
        float limit = Mathf.Max(15f, roadGraph.GetSpeedLimitKmh(from, to)) / 3.6f;
        int seed = random.Next();
        DriverStyle style = DriverStyle.Roll(seed, type);
        if (!vehicle.Begin(roadGraph, from, to, lane, point, limit * .55f * RushHour.SpeedFactor(RushHour.Volume), style, seed))
        {
            Release(vehicle);
            return false;
        }
        active.Add(vehicle);
        SpawnedTotal++;
        return true;
    }

    int PickModel()
    {
        float total = 0f;
        foreach (var model in models) if (model?.prefab != null) total += Mathf.Max(.01f, model.weight);
        if (total <= 0f) return -1;
        double roll = random.NextDouble() * total;
        for (int i = 0; i < models.Count; i++)
        {
            if (models[i]?.prefab == null) continue;
            roll -= Mathf.Max(.01f, models[i].weight);
            if (roll <= 0) return i;
        }
        return models.Count - 1;
    }

    TrafficVehicle Acquire(int model)
    {
        while (idle.Count < models.Count) idle.Add(new List<TrafficVehicle>());
        var spare = idle[model];
        while (spare.Count > 0)
        {
            TrafficVehicle reuse = spare[spare.Count - 1];
            spare.RemoveAt(spare.Count - 1);
            if (reuse != null) return reuse;
        }
        if (created >= poolSize)
        {
            // Out of bodies: borrow an idle one of any model rather than wait.
            for (int i = 0; i < idle.Count; i++)
                while (idle[i].Count > 0)
                {
                    TrafficVehicle other = idle[i][idle[i].Count - 1];
                    idle[i].RemoveAt(idle[i].Count - 1);
                    if (other != null) return other;
                }
            return null;
        }
        TrafficVehicle vehicle = CreateVehicle(models[model].prefab, models[model].type, created, transform);
        if (vehicle == null) return null;
        created++;
        modelOf[vehicle] = model;
        return vehicle;
    }

    static bool Visible(Camera camera, Vector3 point, float margin)
    {
        if (camera == null) return false;
        Vector3 view = camera.WorldToViewportPoint(point + Vector3.up);
        if (view.z < -margin) return false;
        float pad = Mathf.Clamp01(margin / Mathf.Max(1f, view.z));
        return view.x > -pad && view.x < 1f + pad && view.y > -pad && view.y < 1f + pad && view.z > 0f;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
}
