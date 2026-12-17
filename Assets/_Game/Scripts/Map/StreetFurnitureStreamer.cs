using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Item = StreetFurnitureCatalog.Item;
using Placement = StreetFurnitureLayout.Placement;

/// <summary>
/// Street lamps, road signs and roadside props for the whole road network.
///
/// The road builder hands every way to <see cref="PlanWay"/> as it is built; the
/// placements from <see cref="StreetFurnitureLayout"/> are filtered (off the
/// asphalt, not on top of each other) and kept in a grid. Only the plan near the
/// camera is instantiated, from pools, so the whole city is lit and signed
/// without thousands of live objects. This replaces the old build-time lamp
/// placement, which stopped at a 700-lamp budget and left distant streets dark.
///
/// At night the lamp glass and the poles' emission maps glow, every lamp throws
/// an additive pool of light on the road, and the nearest few lamps carry a real
/// spot light.
/// </summary>
public class StreetFurnitureStreamer : MonoBehaviour
{
    public static StreetFurnitureStreamer Instance { get; private set; }

    /// <summary>Returns the streamer, creating it in the active scene if there is none.</summary>
    public static StreetFurnitureStreamer Ensure()
    {
        if (Instance != null) return Instance;
        Instance = FindAnyObjectByType<StreetFurnitureStreamer>();
        if (Instance != null) return Instance;
        var go = new GameObject("StreetFurniture");
        return Instance = go.AddComponent<StreetFurnitureStreamer>();
    }

    public StreetFurnitureCatalog catalog;

    [Header("Streaming")]
    public float loadRadius = 360f;
    public float unloadRadius = 420f;
    [Min(1)] public int spawnsPerFrame = 24;

    [Header("Night lighting")]
    [Tooltip("Lamps nearest the camera that carry a realtime spot light. The rest glow and throw a light pool.")]
    public int realtimeLightsDesktop = 12;
    public int realtimeLightsMobile = 6;
    public float realtimeLightRadius = 170f;
    public Color lampColor = new Color(1f, 0.84f, 0.62f);
    public float lightIntensity = 2.4f;
    public float glassEmission = 3.2f;
    public float poolIntensity = 0.55f;
    [Tooltip("Brightness of each lamp's streak on a wet road at night.")]
    public float wetReflectionIntensity = 1.4f;

    // ------------------------------------------------------------------ plan state

    const float CellSize = 64f;
    const float LampDedupe = 14f;
    const float SignDedupe = 2.5f;
    const float SignalClearance = 30f;

    struct Planned
    {
        public Placement placement;
        public GameObject instance;
        public bool suppressed;
    }

    readonly List<Planned> plans = new();
    readonly Dictionary<Vector2Int, List<int>> grid = new();
    readonly Dictionary<Item, Stack<GameObject>> pools = new();
    readonly List<int> spawned = new();
    readonly List<int> queue = new();
    readonly HashSet<int> queued = new();
    readonly List<GameObject> workZone = new();

    StreetFurnitureLayout.NodeIndex nodes;
    RoadSurfaceIndex surface;
    bool leftTraffic = true;
    Transform root;
    Vector3 lastRefreshFocus = new Vector3(float.MaxValue, 0f, 0f);
    bool planChanged;
    float nextRefresh;

    // ------------------------------------------------------------------ night state

    struct LampHead { public Transform lamp; public Vector3 local; }
    readonly List<LampHead> heads = new();
    readonly Dictionary<GameObject, int> headStart = new();
    readonly Dictionary<Material, Material> emissiveCopies = new();
    readonly Dictionary<Material, Color> emissiveBase = new();
    readonly List<Renderer> poolRenderers = new();
    readonly List<Renderer> reflectionRenderers = new();
    Material reflectionMaterial;
    bool reflectionsVisible;
    readonly List<Light> realtime = new();
    Material poolMaterial;
    float lastNight = -1f;
    bool poolsVisible;
    float nextLightAssign;

    // ------------------------------------------------------------------ signals

    readonly List<Vector3> signals = new();
    float nextSignalScan;

    readonly Collider[] overlaps = new Collider[8];

    public StreetFurnitureCatalog Catalog => EnsureCatalog() ? catalog : null;
    public int PlannedCount => plans.Count;
    public int SpawnedCount => spawned.Count;
    public int RealtimeLightCount => realtime.Count;

    public int CountPlanned(Item item)
    {
        int count = 0;
        foreach (var plan in plans) if (!plan.suppressed && plan.placement.item == item) count++;
        return count;
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        EnsureRoot();
    }

    void OnDestroy()
    {
        if (root != null) FloatingOriginManager.Unregister(root);
        foreach (var copy in emissiveCopies.Values) if (copy != null) Destroy(copy);
        if (poolMaterial != null) Destroy(poolMaterial);
        if (reflectionMaterial != null) Destroy(reflectionMaterial);
        if (Instance == this) Instance = null;
    }

    void EnsureRoot()
    {
        if (root != null) return;
        root = new GameObject("StreetFurnitureRoot").transform;
        root.SetParent(transform, false);
        // Placements are stored in this root's space, so a floating-origin shift
        // moves the plan and the spawned props together.
        FloatingOriginManager.Register(root);
    }

    bool EnsureCatalog()
    {
        if (catalog == null) catalog = Resources.Load<StreetFurnitureCatalog>("StreetFurnitureCatalog");
        return catalog != null;
    }

    // ------------------------------------------------------------------ planning API

    /// <summary>Starts a new road set: forgets the old plan and indexes the network's junctions.</summary>
    public void BeginRoadSet(OSMData data, RoadSurfaceIndex surfaceIndex)
    {
        EnsureRoot();
        ClearWorkZone();
        for (int i = spawned.Count - 1; i >= 0; i--) Despawn(spawned[i]);
        spawned.Clear(); queue.Clear(); queued.Clear();
        plans.Clear(); grid.Clear(); heads.Clear(); headStart.Clear();
        root.position = Vector3.zero;
        surface = surfaceIndex;
        leftTraffic = RoadSpawnResolver.ResolveCountry()?.DrivesOnLeft ?? true;

        var gps = GPSManager.Instance;
        nodes = data != null && gps != null
            ? StreetFurnitureLayout.NodeIndex.Build(data.ways, id =>
                data.nodeMap.TryGetValue(id, out var node) ? gps.GpsToWorld(node.lat, node.lon) : (Vector3?)null)
            : new StreetFurnitureLayout.NodeIndex();
        planChanged = true;
    }

    readonly List<Placement> scratch = new();

    /// <summary>
    /// Plans one way. <paramref name="points"/> are the way's node positions (one
    /// per entry of <paramref name="nodeIds"/>) in world space at build time.
    /// </summary>
    public void PlanWay(OSMWay way, IList<Vector3> points, IList<long> nodeIds, float width)
    {
        if (way == null || points == null || points.Count < 2) return;
        EnsureRoot();
        scratch.Clear();
        StreetFurnitureLayout.Plan(new StreetFurnitureLayout.WayInput
        {
            way = way, points = points, nodeIds = nodeIds, width = width, leftTraffic = leftTraffic
        }, nodes, scratch);

        foreach (var placement in scratch)
        {
            Placement local = placement;
            local.position = root.InverseTransformPoint(placement.position);
            local.rotation = Quaternion.Inverse(root.rotation) * placement.rotation;
            if (Accept(local)) Add(local);
        }
        if (scratch.Count > 0) planChanged = true;
    }

    /// <summary>Off the asphalt (median props off every other road) and clear of earlier props.</summary>
    bool Accept(Placement placement)
    {
        Vector3 world = root.TransformPoint(placement.position);
        if (surface != null)
        {
            bool onRoad = placement.onMedian
                ? surface.Contains(world, 0.2f, placement.wayId)
                : surface.Contains(world, 0.35f);
            if (onRoad) return false;
        }

        bool lamp = StreetFurnitureCatalog.IsLamp(placement.item);
        float radius = lamp ? LampDedupe : SignDedupe;
        Vector2Int centre = Cell(placement.position);
        for (int x = -1; x <= 1; x++)
        for (int z = -1; z <= 1; z++)
        {
            if (!grid.TryGetValue(new Vector2Int(centre.x + x, centre.y + z), out var list)) continue;
            foreach (int index in list)
            {
                Placement other = plans[index].placement;
                bool otherLamp = StreetFurnitureCatalog.IsLamp(other.item);
                float limit = lamp && otherLamp ? radius
                    : lamp || otherLamp ? 1.6f
                    : other.item == Item.Bollard || placement.item == Item.Bollard ? 1.1f
                    : SignDedupe;
                if (lamp == otherLamp && !lamp && other.item == placement.item && other.wayId != placement.wayId)
                    limit = 8f; // two ways meeting at a node both asking for the same board
                Vector3 d = other.position - placement.position;
                d.y = 0f;
                if (d.sqrMagnitude < limit * limit) return false;
            }
        }
        return true;
    }

    void Add(Placement placement)
    {
        int index = plans.Count;
        plans.Add(new Planned { placement = placement });
        Vector2Int cell = Cell(placement.position);
        if (!grid.TryGetValue(cell, out var list)) grid[cell] = list = new List<int>(16);
        list.Add(index);
    }

    static Vector2Int Cell(Vector3 p) => new(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize));

    // ------------------------------------------------------------------ road works

    /// <summary>
    /// Closes the nearside lane at the road nearest <paramref name="worldPoint"/>:
    /// a ROAD WORKS board, a cone taper and jersey barriers. Visual only.
    /// </summary>
    public bool ShowWorkZone(Vector3 worldPoint, Vector3 travel)
    {
        ClearWorkZone();
        if (!EnsureCatalog() || surface == null) return false;
        if (!surface.TryGetNearestSurface(worldPoint, 25f, out Vector3 centre, out float halfWidth, out _)) return false;
        centre.y = worldPoint.y;
        Vector3 nearside = StreetFurnitureLayout.NearsideOf(travel, leftTraffic);
        Vector3 kerb = centre + nearside * halfWidth;
        float lane = Mathf.Min(3.4f, halfWidth);
        foreach (var placement in StreetFurnitureLayout.PlanWorkZone(kerb, travel, lane, leftTraffic))
        {
            var go = Create(placement.item);
            if (go == null) continue;
            go.transform.SetPositionAndRotation(placement.position, placement.rotation);
            go.transform.localScale = Vector3.one * placement.scale;
            go.SetActive(true);
            workZone.Add(go);
        }
        return workZone.Count > 0;
    }

    public void ClearWorkZone()
    {
        foreach (var go in workZone) if (go != null) Destroy(go);
        workZone.Clear();
    }

    // ------------------------------------------------------------------ streaming

    void Update()
    {
        if (plans.Count == 0 && workZone.Count == 0) { UpdateNight(); return; }
        if (!EnsureCatalog()) return;

        Transform focusTransform = ResolveFocus();
        if (focusTransform != null && Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + 0.5f;
            Vector3 focus = root.InverseTransformPoint(focusTransform.position);
            ScanSignals();
            if (planChanged || (focus - lastRefreshFocus).sqrMagnitude > 36f)
            {
                planChanged = false;
                lastRefreshFocus = focus;
                Refresh(focus);
            }
        }

        SpawnQueued();
        UpdateNight();
    }

    static Transform ResolveFocus()
    {
        var camera = Camera.main;
        if (camera != null) return camera.transform;
        var mission = MissionManager.Instance;
        return mission != null && mission.busController != null ? mission.busController.transform : null;
    }

    void Refresh(Vector3 focus)
    {
        float unloadSqr = unloadRadius * unloadRadius;
        for (int i = spawned.Count - 1; i >= 0; i--)
        {
            int index = spawned[i];
            Planned plan = plans[index];
            if (FlatSqr(plan.placement.position - focus) > unloadSqr || (plan.placement.junctionControl && NearSignal(plan.placement.position)))
            {
                Despawn(index);
                spawned.RemoveAt(i);
            }
        }

        float loadSqr = loadRadius * loadRadius;
        int reach = Mathf.CeilToInt(loadRadius / CellSize);
        Vector2Int centre = Cell(focus);
        for (int x = -reach; x <= reach; x++)
        for (int z = -reach; z <= reach; z++)
        {
            if (!grid.TryGetValue(new Vector2Int(centre.x + x, centre.y + z), out var list)) continue;
            foreach (int index in list)
            {
                Planned plan = plans[index];
                if (plan.suppressed || plan.instance != null || queued.Contains(index)) continue;
                if (FlatSqr(plan.placement.position - focus) > loadSqr) continue;
                queue.Add(index);
                queued.Add(index);
            }
        }

        // Nearest first, so the street in the windscreen fills before the far end.
        queue.Sort((a, b) => FlatSqr(plans[b].placement.position - focus).CompareTo(FlatSqr(plans[a].placement.position - focus)));
    }

    void SpawnQueued()
    {
        int budget = spawnsPerFrame;
        while (budget-- > 0 && queue.Count > 0)
        {
            int index = queue[queue.Count - 1];
            queue.RemoveAt(queue.Count - 1);
            queued.Remove(index);
            Planned plan = plans[index];
            if (plan.suppressed || plan.instance != null) continue;
            if (FlatSqr(plan.placement.position - lastRefreshFocus) > unloadRadius * unloadRadius) continue;
            if (plan.placement.junctionControl && NearSignal(plan.placement.position)) continue;

            Vector3 world = root.TransformPoint(plan.placement.position);
            var buildings = OSMBuildingMeshBuilder.Instance;
            if (buildings != null && buildings.OverlapsBuilding(world, 0.45f)) { Suppress(index); continue; }
            if (Blocked(world)) { Suppress(index); continue; }

            var go = Take(plan.placement.item);
            if (go == null) { Suppress(index); continue; }
            go.transform.SetParent(root, false);
            go.transform.localPosition = plan.placement.position;
            go.transform.localRotation = plan.placement.rotation;
            float scale = plan.placement.scale <= 0f ? 1f : plan.placement.scale;
            go.transform.localScale = new Vector3(plan.placement.mirror ? -scale : scale, scale, scale);
            go.SetActive(true);
            plan.instance = go;
            plans[index] = plan;
            spawned.Add(index);
            if (StreetFurnitureCatalog.IsLamp(plan.placement.item)) RegisterHeads(go, plan.placement.item);
        }
    }

    void Suppress(int index)
    {
        Planned plan = plans[index];
        plan.suppressed = true;
        plans[index] = plan;
    }

    /// <summary>
    /// A static collider at head height (a shelter, a kiosk, a fuel canopy) is in
    /// the way. Moving bodies and the props themselves do not count, and the probe
    /// starts above the 0.7 m kerb walls.
    /// </summary>
    bool Blocked(Vector3 world)
    {
        int hits = Physics.OverlapBoxNonAlloc(world + Vector3.up * 1.9f, new Vector3(0.3f, 0.6f, 0.3f), overlaps,
            Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits; i++)
        {
            var hit = overlaps[i];
            if (hit == null || hit.attachedRigidbody != null) continue;
            if (hit.transform.IsChildOf(root)) continue;
            return true;
        }
        return false;
    }

    void Despawn(int index)
    {
        Planned plan = plans[index];
        if (plan.instance == null) return;
        GameObject go = plan.instance;
        if (headStart.Remove(go)) heads.RemoveAll(h => h.lamp == go.transform);
        go.SetActive(false);
        if (!pools.TryGetValue(plan.placement.item, out var stack)) pools[plan.placement.item] = stack = new Stack<GameObject>();
        stack.Push(go);
        plan.instance = null;
        plans[index] = plan;
    }

    GameObject Take(Item item)
    {
        if (pools.TryGetValue(item, out var stack))
            while (stack.Count > 0)
            {
                var pooled = stack.Pop();
                if (pooled != null) return pooled;
            }
        return Create(item);
    }

    /// <summary>One prop from the catalog, dressed for streaming: glow, light pools, a pole collider, a cull LOD.</summary>
    GameObject Create(Item item)
    {
        var entry = catalog != null ? catalog.Find(item) : null;
        if (entry == null) return null;
        var go = Instantiate(entry.prefab, root);
        go.SetActive(false);
        go.name = StreetFurnitureCatalog.IsLamp(item) ? $"StreetLight_{item}" : item.ToString();
        bool lamp = StreetFurnitureCatalog.IsLamp(item);

        if (lamp)
        {
            SwapEmissiveMaterials(go);
            AddLightPools(go, entry);
            // The pole is solid; the bus stops against it rather than passing through.
            var pole = go.AddComponent<CapsuleCollider>();
            pole.radius = 0.16f;
            pole.height = entry.height;
            pole.center = new Vector3(0f, entry.height * 0.5f, 0f);
        }
        else if (StreetFurnitureCatalog.IsSign(item))
        {
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
                renderer.shadowCastingMode = ShadowCastingMode.On;
        }
        else
        {
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
                renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        AddCullLod(go, lamp ? 0.006f : StreetFurnitureCatalog.IsSign(item) ? 0.012f : 0.02f);
        return go;
    }

    static void AddCullLod(GameObject go, float cullHeight)
    {
        var renderers = go.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return;
        var group = go.AddComponent<LODGroup>();
        group.SetLODs(new[] { new LOD(cullHeight, renderers) });
        group.fadeMode = LODFadeMode.None;
        group.RecalculateBounds();
    }

    static float FlatSqr(Vector3 v) { v.y = 0f; return v.sqrMagnitude; }

    // ------------------------------------------------------------------ signals

    void ScanSignals()
    {
        if (Time.unscaledTime < nextSignalScan) return;
        nextSignalScan = Time.unscaledTime + 3f;
        signals.Clear();
        foreach (var light in FindObjectsByType<TrafficLight>())
            if (light != null && light.isActiveAndEnabled) signals.Add(root.InverseTransformPoint(light.transform.position));
    }

    /// <summary>A STOP or GIVE WAY board is withdrawn where the junction is signalised.</summary>
    bool NearSignal(Vector3 local)
    {
        foreach (var signal in signals)
            if (FlatSqr(signal - local) < SignalClearance * SignalClearance) return true;
        return false;
    }

    // ------------------------------------------------------------------ night

    void SwapEmissiveMaterials(GameObject go)
    {
        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
        {
            var shared = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < shared.Length; i++)
            {
                Material material = shared[i];
                if (material == null || !material.IsKeywordEnabled("_EMISSION")) continue;
                if (!emissiveCopies.TryGetValue(material, out var copy))
                {
                    copy = new Material(material) { name = material.name + " (night)" };
                    emissiveCopies[material] = copy;
                    // The glass glows on its own; a pole's emission map only marks its lamp housing.
                    bool glass = catalog != null && material == catalog.lampGlassMaterial;
                    emissiveBase[copy] = lampColor * (glass ? glassEmission : 1.6f);
                    lastNight = -1f;
                }
                shared[i] = copy;
                changed = true;
            }
            if (changed) renderer.sharedMaterials = shared;
        }
    }

    void AddLightPools(GameObject go, StreetFurnitureCatalog.Entry entry)
    {
        Material material = PoolMaterial();
        if (material == null || entry.lampHeads == null) return;
        Mesh quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        if (quad == null) return;
        foreach (Vector3 head in entry.lampHeads)
        {
            var pool = new GameObject("LightPool");
            pool.transform.SetParent(go.transform, false);
            pool.transform.localPosition = new Vector3(head.x, 0.06f, head.z);
            pool.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            float size = Mathf.Clamp(head.y * 2.1f, 9f, 26f);
            pool.transform.localScale = new Vector3(size, size, 1f);
            pool.AddComponent<MeshFilter>().sharedMesh = quad;
            var renderer = pool.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.enabled = poolsVisible;
            poolRenderers.Add(renderer);

            // On a wet road the lamp also leaves a streak toward the viewer.
            if (reflectionMaterial == null)
                reflectionMaterial = WetReflections.NewMaterial("LampReflection (runtime)", lampColor,
                    wetReflectionIntensity * Mathf.Clamp01(lastNight));
            MeshRenderer streak = WetReflections.Create(go.transform, new Vector3(head.x, 0.07f, head.z),
                Mathf.Max(1f, head.y), reflectionMaterial, "LampReflection");
            if (streak != null)
            {
                streak.enabled = reflectionsVisible;
                reflectionRenderers.Add(streak);
            }
        }
    }

    Material PoolMaterial()
    {
        if (poolMaterial != null) return poolMaterial;
        Material source = catalog != null ? catalog.lightPoolMaterial : null;
        if (source != null) poolMaterial = new Material(source);
        else
        {
            var shader = Shader.Find("RealBus/LightPool");
            if (shader == null) return null;
            poolMaterial = new Material(shader);
        }
        poolMaterial.name = "LightPool (runtime)";
        poolMaterial.enableInstancing = true;
        return poolMaterial;
    }

    void RegisterHeads(GameObject go, Item item)
    {
        var entry = catalog.Find(item);
        if (entry == null || entry.lampHeads == null || headStart.ContainsKey(go)) return;
        headStart[go] = heads.Count;
        foreach (var head in entry.lampHeads) heads.Add(new LampHead { lamp = go.transform, local = head });
        nextLightAssign = 0f;
    }

    void UpdateNight()
    {
        var clock = TimeOfDaySystem.Instance;
        float night = clock != null ? clock.ArtificialLightFactor : 0f;

        if (Mathf.Abs(night - lastNight) > 0.01f)
        {
            lastNight = night;
            foreach (var pair in emissiveBase)
                if (pair.Key != null) pair.Key.SetColor("_EmissionColor", pair.Value * night);
            if (poolMaterial != null)
            {
                poolMaterial.SetColor("_Color", lampColor);
                poolMaterial.SetFloat("_Intensity", poolIntensity * night);
            }
            if (reflectionMaterial != null)
            {
                reflectionMaterial.SetColor("_Color", lampColor);
                reflectionMaterial.SetFloat("_Intensity", wetReflectionIntensity * night);
            }
        }

        bool wantReflections = night > 0.01f && WetReflections.RoadShowsReflections(RoadConditions.Current);
        if (wantReflections != reflectionsVisible)
        {
            reflectionsVisible = wantReflections;
            reflectionRenderers.RemoveAll(r => r == null);
            foreach (var renderer in reflectionRenderers) renderer.enabled = wantReflections;
        }

        bool wantPools = night > 0.01f;
        if (wantPools != poolsVisible)
        {
            poolsVisible = wantPools;
            poolRenderers.RemoveAll(r => r == null);
            foreach (var renderer in poolRenderers) renderer.enabled = wantPools;
        }

        UpdateRealtimeLights(night);
    }

    void UpdateRealtimeLights(float night)
    {
        int wanted = night > 0.005f ? (Application.isMobilePlatform ? realtimeLightsMobile : realtimeLightsDesktop) : 0;
        while (realtime.Count < wanted)
        {
            var go = new GameObject($"StreetLight_Realtime{realtime.Count}");
            go.transform.SetParent(transform, false);
            var light = go.AddComponent<Light>();
            light.type = LightType.Spot;
            light.spotAngle = 128f;
            light.innerSpotAngle = 70f;
            light.shadows = LightShadows.None;
            // Auto: the quality tier's pixel-light count decides, so a phone is not
            // asked to draw a dozen additive passes over every road mesh.
            light.renderMode = LightRenderMode.Auto;
            light.enabled = false;
            realtime.Add(light);
            // The nearest lamps light the fog under them.
            AtmosphericFog.RegisterLight(light);
        }
        if (wanted == 0)
        {
            foreach (var light in realtime) if (light.enabled) light.enabled = false;
            return;
        }

        if (Time.unscaledTime >= nextLightAssign)
        {
            nextLightAssign = Time.unscaledTime + 0.3f;
            AssignRealtimeLights(wanted);
        }

        foreach (var light in realtime)
        {
            if (!light.enabled) continue;
            light.intensity = lightIntensity * night;
            light.color = lampColor;
        }
    }

    readonly List<(float distance, int head)> nearest = new();

    void AssignRealtimeLights(int wanted)
    {
        Transform focusTransform = ResolveFocus();
        nearest.Clear();
        if (focusTransform != null)
        {
            Vector3 focus = focusTransform.position;
            float limit = realtimeLightRadius * realtimeLightRadius;
            heads.RemoveAll(h => h.lamp == null);
            for (int i = 0; i < heads.Count; i++)
            {
                if (!heads[i].lamp.gameObject.activeInHierarchy) continue;
                float d = (heads[i].lamp.TransformPoint(heads[i].local) - focus).sqrMagnitude;
                if (d <= limit) nearest.Add((d, i));
            }
            nearest.Sort((a, b) => a.distance.CompareTo(b.distance));
        }

        for (int i = 0; i < realtime.Count; i++)
        {
            Light light = realtime[i];
            if (i >= wanted || i >= nearest.Count) { light.enabled = false; continue; }
            LampHead head = heads[nearest[i].head];
            Vector3 position = head.lamp.TransformPoint(head.local);
            float height = Mathf.Max(4f, position.y - head.lamp.position.y);
            light.transform.SetPositionAndRotation(position, Quaternion.LookRotation(Vector3.down, head.lamp.forward));
            light.range = height * 2.6f;
            light.enabled = true;
        }
    }
}
