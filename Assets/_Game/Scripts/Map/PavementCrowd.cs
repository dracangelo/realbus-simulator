using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// People on the footways around the bus: walkers heading up and down the street,
/// couples, pupils on the school run and small groups standing and talking.
///
/// The imported pedestrian model is an 84 000-triangle, ten-renderer figure, so the
/// streets could only afford a couple of dozen of them. These are low-poly figures
/// from <see cref="PavementFigureMeshes"/>, one renderer each on one shared
/// material, so a full rush-hour pavement costs less than a handful of the
/// imported walkers. A walker's route is checked against roads, buildings, street
/// planting and anything with a collider (parked cars, shelters) before it is
/// placed, and the crowd thins at night and in the rain.
/// </summary>
public class PavementCrowd : MonoBehaviour
{
    public static PavementCrowd Instance { get; private set; }

    [Tooltip("Most people on the pavement at once, before the quality tier and time of day.")]
    public int maxPeople = CrowdPerformancePolicy.MaxPavementPeople;
    [Tooltip("People appear between these distances from the bus.")]
    public float minSpawnDistance = 22f;
    public float spawnRadius = 115f;
    [Tooltip("A person past this distance from the bus leaves the street.")]
    public float retireRadius = 150f;
    [Tooltip("Share of the crowd standing in groups rather than walking.")]
    [Range(0f, 1f)] public float standingShare = .22f;
    [Range(0f, 1f)] public float coupleChance = .22f;
    [Min(1)] public int spawnsPerFrame = 3;
    [Tooltip("Milliseconds one frame may spend looking for room for new people.")]
    public float spawnMillisecondsPerFrame = .7f;

    const float PathStep = 2.5f;
    const float MaxPathLength = 44f;
    const float MinPathLength = 10f;
    const float BodyRadius = .32f;

    sealed class Person
    {
        public GameObject go;
        public Transform transform;
        public MeshFilter filter;
        public MeshRenderer renderer;
        public Mesh[] poses;
        public Vector3 start, end, groundStart, groundEnd;
        public Vector3 lateral;
        public float length, along, speed, scale, steps, pauseUntil, timer, yaw, leaveAfter;
        public int direction;
        public bool standing;
        public PavementFigureMeshes.Pose pose;
    }

    readonly List<Person> active = new List<Person>();
    readonly Stack<Person> spare = new Stack<Person>();
    readonly List<RoadSurfaceIndex.Segment> nearby = new List<RoadSurfaceIndex.Segment>();
    readonly Dictionary<long, string> wayTypes = new Dictionary<long, string>();
    readonly Collider[] probe = new Collider[4];
    Mesh[][] adultPoses, pupilPoses;
    Material material;
    Texture2D palette;
    RoadSurfaceIndex index;
    int budget;
    float nextNearbyScan, nextWayTypeTry;

    public int ActiveCount => active.Count;
    public int Budget => budget;

    const int AdultOutfits = 10;
    const int PupilOutfits = 2;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (material != null) Destroy(material);
        if (palette != null) Destroy(palette);
        DestroyPoses(adultPoses);
        DestroyPoses(pupilPoses);
    }

    static void DestroyPoses(Mesh[][] sets)
    {
        if (sets == null) return;
        foreach (var set in sets)
            if (set != null) foreach (var mesh in set) if (mesh != null) Destroy(mesh);
    }

    void Start()
    {
        int tier = CrowdPerformancePolicy.BudgetForQuality(QualitySettings.GetQualityLevel(),
            Application.isMobilePlatform, CrowdPerformancePolicy.MaxPavementPeople);
        budget = CrowdPerformancePolicy.ClampWalkerBudget(Mathf.Min(maxPeople <= 0 ? tier : maxPeople, tier),
            CrowdPerformancePolicy.MaxPavementPeople);

        palette = PavementFigureMeshes.BuildPaletteTexture();
        var shader = Shader.Find("Standard");
        material = new Material(shader) { name = "PavementCrowd", mainTexture = palette, enableInstancing = true };
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .12f);
        adultPoses = BuildPoseSets(AdultOutfits, false);
        pupilPoses = BuildPoseSets(PupilOutfits, true);
    }

    static Mesh[][] BuildPoseSets(int outfits, bool pupil)
    {
        var sets = new Mesh[outfits][];
        for (int i = 0; i < outfits; i++)
        {
            var outfit = PavementFigureMeshes.OutfitFor((uint)(i * 7919 + (pupil ? 104729 : 0)), pupil);
            sets[i] = new Mesh[PavementFigureMeshes.PoseCount];
            for (int pose = 0; pose < PavementFigureMeshes.PoseCount; pose++)
                sets[i][pose] = PavementFigureMeshes.Build(outfit, (PavementFigureMeshes.Pose)pose);
        }
        return sets;
    }

    void Update()
    {
        if (material == null) return;
        var bus = MissionManager.Instance != null ? MissionManager.Instance.busController : null;
        if (bus == null) return;
        var roads = OSMRoadMeshBuilder.Instance;
        if (roads == null || !roads.roadsBuilt || roads.SurfaceIndex == null) return;
        if (index != roads.SurfaceIndex) { index = roads.SurfaceIndex; nextNearbyScan = 0f; }
        EnsureWayTypes();

        Vector3 player = bus.transform.position;
        int target = TargetCount();
        Animate(player, target);

        if (Time.time >= nextNearbyScan)
        {
            nextNearbyScan = Time.time + 1.5f;
            nearby.Clear();
            foreach (var segment in index.Around(player, spawnRadius))
                if ((segment.b - segment.a).sqrMagnitude >= MinPathLength * MinPathLength) nearby.Add(segment);
        }

        int spawned = 0;
        float deadline = Time.realtimeSinceStartup + Mathf.Max(.1f, spawnMillisecondsPerFrame) / 1000f;
        for (int attempt = 0; attempt < spawnsPerFrame * 3 && active.Count < target && spawned < spawnsPerFrame; attempt++)
        {
            spawned += TrySpawn(player);
            if (Time.realtimeSinceStartup >= deadline) break;
        }
    }

    int TargetCount()
    {
        var weather = WeatherSystem.Instance != null ? WeatherSystem.Instance.currentWeather : WeatherState.Clear;
        float activity = StreetscapePolicy.CrowdActivity(TimeOfDaySystem.WorldMinutes(), weather);
        return Mathf.Clamp(Mathf.RoundToInt(budget * activity), 0, budget);
    }

    void EnsureWayTypes()
    {
        if (wayTypes.Count > 0 || Time.time < nextWayTypeTry) return;
        nextWayTypeTry = Time.time + 5f;
        var data = OSMLoader.Instance != null ? OSMLoader.Instance.osmData : null;
        if (data == null || data.ways == null) return;
        foreach (var way in data.ways)
            if (way != null && way.IsRoad()) wayTypes[way.id] = way.GetRoadType();
    }

    string RoadType(long wayId) => wayTypes.TryGetValue(wayId, out var type) ? type : "residential";

    // ── Spawning ────────────────────────────────────────────────────────────

    int TrySpawn(Vector3 player)
    {
        if (nearby.Count == 0) return 0;
        var segment = nearby[Random.Range(0, nearby.Count)];
        Vector3 delta = segment.b - segment.a; delta.y = 0f;
        float segmentLength = delta.magnitude;
        if (segmentLength < MinPathLength) return 0;
        Vector3 along = delta / segmentLength;
        Vector3 right = Vector3.Cross(Vector3.up, along);
        int side = Random.value < .5f ? -1 : 1;

        float verge = StreetscapePolicy.VergeFor(RoadType(segment.wayId));
        float outer = StreetscapePolicy.OuterFootwayOffset(verge);
        float lane = outer > 0f && Random.value < .5f ? outer : StreetscapePolicy.InnerFootwayOffset;
        lane += Random.Range(-.2f, .2f);
        Vector3 lineStart = segment.a + right * side * (segment.halfWidth + lane);

        float t = Random.Range(4f, segmentLength - 4f);
        Vector3 seed = lineStart + along * t;
        float distance = FlatDistance(seed, player);
        if (distance > spawnRadius) return 0;
        // Nobody appears in plain sight or right beside the bus, except behind the
        // loading screen, where the whole street is filled at once.
        if (!LoadingScreenUI.GameplayLoadInProgress && (distance < minSpawnDistance || (distance < 60f && InView(seed)))) return 0;

        bool standing = Random.value < standingShare;
        if (standing) return SpawnGroup(seed, along, right * side);

        // Grow the clear stretch both ways from the seed point.
        if (!Walkable(seed, BodyRadius)) return 0;
        float back = 0f, ahead = 0f;
        while (back + ahead < MaxPathLength && t - back - PathStep > 2f && Walkable(seed - along * (back + PathStep), BodyRadius)) back += PathStep;
        while (back + ahead < MaxPathLength && t + ahead + PathStep < segmentLength - 2f && Walkable(seed + along * (ahead + PathStep), BodyRadius)) ahead += PathStep;
        if (back + ahead < MinPathLength) return 0;

        Vector3 start = seed - along * back, end = seed + along * ahead;
        float startOffset = back;
        bool pupil = StreetscapePolicy.IsSchoolRun(TimeOfDaySystem.WorldMinutes()) && Random.value < .3f;
        int direction = Random.value < .5f ? 1 : -1;
        float speed = Random.Range(1.05f, 1.55f) * WalkSpeedFactor() * (pupil ? 1.1f : 1f);

        int placed = 0;
        int companions = pupil ? Random.Range(1, 3) : Random.value < coupleChance ? 1 : 0;
        for (int i = 0; i <= companions && active.Count < budget; i++)
        {
            Vector3 offset = right * side * (i == 0 ? 0f : (i % 2 == 1 ? .55f : -.55f));
            if (i > 0 && !Walkable(seed + offset, BodyRadius)) continue;
            var person = Take(pupil);
            person.standing = false;
            person.start = start;
            person.end = end;
            person.lateral = offset;
            person.length = back + ahead;
            person.along = startOffset - (i > 0 ? Random.Range(-.3f, .3f) : 0f);
            person.direction = direction;
            person.speed = speed;
            person.steps = Random.value * 2f;
            person.pauseUntil = 0f;
            person.groundStart = Ground(start);
            person.groundEnd = Ground(end);
            Place(person);
            placed++;
        }
        return placed;
    }

    int SpawnGroup(Vector3 centre, Vector3 along, Vector3 outward)
    {
        if (!Walkable(centre, 1.1f)) return 0;
        int size = Random.Range(2, 5);
        float ground = Ground(centre).y;
        int placed = 0;
        float baseAngle = Random.Range(0f, 360f);
        for (int i = 0; i < size && active.Count < budget; i++)
        {
            float angle = (baseAngle + i * 360f / size) * Mathf.Deg2Rad;
            Vector3 spot = centre + (along * Mathf.Cos(angle) + outward * Mathf.Sin(angle)) * .55f;
            var person = Take(false);
            person.standing = true;
            person.start = person.end = spot;
            person.groundStart = person.groundEnd = new Vector3(spot.x, ground, spot.z);
            person.length = 0f;
            Vector3 toCentre = centre - spot; toCentre.y = 0f;
            person.yaw = Quaternion.LookRotation(toCentre.sqrMagnitude > .001f ? toCentre : along).eulerAngles.y + Random.Range(-25f, 25f);
            person.timer = Random.Range(2f, 6f);
            person.leaveAfter = Time.time + Random.Range(40f, 120f);
            person.filter.sharedMesh = person.poses[(int)PavementFigureMeshes.Pose.Passing];
            person.transform.SetPositionAndRotation(person.groundStart, Quaternion.Euler(0f, person.yaw, 0f));
            placed++;
        }
        return placed;
    }

    Person Take(bool pupil)
    {
        var person = spare.Count > 0 ? spare.Pop() : Create();
        var sets = pupil ? pupilPoses : adultPoses;
        person.poses = sets[Random.Range(0, sets.Length)];
        person.scale = pupil ? Random.Range(.66f, .76f) : Random.Range(.93f, 1.07f);
        person.transform.localScale = Vector3.one * person.scale;
        person.pose = PavementFigureMeshes.Pose.Passing;
        person.filter.sharedMesh = person.poses[(int)person.pose];
        person.renderer.enabled = true;
        person.go.SetActive(true);
        active.Add(person);
        return person;
    }

    Person Create()
    {
        var go = new GameObject("PavementPerson");
        go.transform.SetParent(transform, false);
        var filter = go.AddComponent<MeshFilter>();
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        // Too small for a shadow worth its draw call; the buildings shade the street.
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        return new Person { go = go, transform = go.transform, filter = filter, renderer = renderer };
    }

    void Retire(int i)
    {
        var person = active[i];
        person.go.SetActive(false);
        active.RemoveAt(i);
        spare.Push(person);
    }

    // ── Movement ────────────────────────────────────────────────────────────

    void Animate(Vector3 player, int target)
    {
        float now = Time.time, dt = Time.deltaTime;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            var person = active[i];
            if (person.go == null) { active.RemoveAt(i); continue; }
            float distance = FlatDistance(person.transform.position, player);
            if (distance > retireRadius) { Retire(i); continue; }
            // When the street empties for the evening, or a group has talked long
            // enough, people leave where the driver cannot see them go.
            bool leaving = active.Count > target || (person.standing && now > person.leaveAfter);
            if (leaving && distance > 40f && !InView(person.transform.position)) { Retire(i); continue; }
            bool drawn = distance <= SceneryLodPolicy.PedestrianRenderDistance;
            if (person.renderer.enabled != drawn) person.renderer.enabled = drawn;

            person.timer += dt;
            float interval = CrowdPerformancePolicy.AnimationInterval(distance);
            if (person.standing)
            {
                // Someone in a group shifts their weight and turns to whoever is talking.
                if (person.timer < Mathf.Max(interval, .25f)) continue;
                if (Random.value < .04f)
                {
                    person.yaw += Random.Range(-35f, 35f);
                    person.transform.rotation = Quaternion.Euler(0f, person.yaw, 0f);
                }
                person.timer = 0f;
                continue;
            }
            if (interval > 0f && person.timer < interval) continue;
            float step = person.timer;
            person.timer = 0f;
            if (now < person.pauseUntil) continue;

            person.along += person.direction * person.speed * step;
            person.steps += person.speed * step / (PavementFigureMeshes.StepLength * person.scale);
            if (person.along <= 0f || person.along >= person.length)
            {
                person.along = Mathf.Clamp(person.along, 0f, person.length);
                // At the end of a clear stretch someone out of sight leaves the street;
                // one in view stops for a moment, as if at a shop front, and turns back.
                if (distance > 45f && !InView(person.transform.position)) { Retire(i); continue; }
                person.direction = -person.direction;
                person.pauseUntil = now + Random.Range(.8f, 3f);
                person.pose = PavementFigureMeshes.Pose.Passing;
                person.filter.sharedMesh = person.poses[(int)person.pose];
            }
            Place(person);
        }
    }

    void Place(Person person)
    {
        float t = person.length > .01f ? person.along / person.length : 0f;
        Vector3 position = Vector3.Lerp(person.start, person.end, t) + person.lateral;
        position.y = Mathf.Lerp(person.groundStart.y, person.groundEnd.y, t);
        var pose = PavementFigureMeshes.PoseForSteps(person.steps);
        if (pose != person.pose)
        {
            person.pose = pose;
            person.filter.sharedMesh = person.poses[(int)pose];
        }
        // The body rises a little as the legs pass under it.
        if (pose == PavementFigureMeshes.Pose.Passing) position.y += .025f * person.scale;
        Vector3 heading = (person.end - person.start) * person.direction;
        heading.y = 0f;
        var rotation = heading.sqrMagnitude > .0001f ? Quaternion.LookRotation(heading) : person.transform.rotation;
        person.transform.SetPositionAndRotation(position, rotation);
    }

    // ── Queries ─────────────────────────────────────────────────────────────

    /// <summary>True when someone can stand at <paramref name="point"/>: off the asphalt, outside buildings, clear of props.</summary>
    bool Walkable(Vector3 point, float radius)
    {
        point.y = 0f;
        if (index == null || index.Contains(point, radius)) return false;
        var buildings = OSMBuildingMeshBuilder.Instance;
        if (buildings != null && buildings.OverlapsBuilding(point, radius)) return false;
        var city = LiveCityStreamer.Active;
        if (city != null && city.BlocksWalkway(point, radius)) return false;
        if (BusDepotManager.IsInsideDepot(point, 1f)) return false;
        // Starts above kerb height so the footway itself is not an obstacle; a parked
        // car, a shelter or a bollard is.
        return Physics.OverlapCapsuleNonAlloc(point + Vector3.up * (radius + .35f), point + Vector3.up * 1.6f, radius,
            probe, ~0, QueryTriggerInteraction.Ignore) == 0;
    }

    static Vector3 Ground(Vector3 point)
    {
        // Ignore anything above head height (a canopy, a shelter roof) and find the footway.
        if (Physics.Raycast(new Vector3(point.x, point.y + 3f, point.z), Vector3.down, out var hit, 12f, ~0, QueryTriggerInteraction.Ignore))
            return hit.point;
        return new Vector3(point.x, .08f, point.z);
    }

    static float WalkSpeedFactor()
    {
        var weather = WeatherSystem.Instance != null ? WeatherSystem.Instance.currentWeather : WeatherState.Clear;
        return StreetscapePolicy.WalkSpeedFactor(weather);
    }

    static bool InView(Vector3 point)
    {
        var camera = Camera.main;
        if (camera == null) return false;
        Vector3 viewport = camera.WorldToViewportPoint(point + Vector3.up);
        return viewport.z > 0f && viewport.x > -.1f && viewport.x < 1.1f && viewport.y > -.1f && viewport.y < 1.1f;
    }

    static float FlatDistance(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }
}
