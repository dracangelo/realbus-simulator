using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Other buses working the player's route: they drive stop to stop along the
/// road graph, pull in at each platform, wait while passengers board, indicate
/// and pull out when the lane behind is clear. They are ordinary traffic
/// vehicles with a timetable, so they obey the same rules and have the same
/// weight and physics as everything else on the road.
/// </summary>
public class RouteBusService : MonoBehaviour
{
    public static RouteBusService Instance { get; private set; }

    public bool enableService = true;
    public AIRoadGraph roadGraph;
    [Tooltip("Buses on the route at once.")]
    public int busCount = 3;
    public Vector2 dwellSeconds = new Vector2(12f, 25f);
    [Tooltip("A bus further than this from the player is brought back to a stop nearer the player.")]
    public float recallDistance = 750f;
    [Tooltip("How far a bus may pull in from its lane line towards a platform.")]
    public float maxPullIn = 1.3f;

    readonly List<TrafficVehicle> buses = new List<TrafficVehicle>();
    readonly List<RouteBusMission> missions = new List<RouteBusMission>();
    readonly List<int> stopOrder = new List<int>();
    List<GameObject> busModels;
    int busModelOffset;
    bool reportedNoBuses;
    System.Random random;
    float nextTick;
    int stopsSeen = -1;

    public IReadOnlyList<TrafficVehicle> Buses => buses;
    public int StopCount => stopOrder.Count;
    public int ServedStops { get; private set; }
    public int Placements { get; private set; }
    int rejectedNoLink, rejectedNoLeg, rejectedRange, rejectedSeen, rejectedBlocked, rejectedBegin;
    /// <summary>Why buses were or were not put on the road, for diagnostics.</summary>
    public string PlacementReport =>
        $"stops={stopOrder.Count} placed={Placements} noLink={rejectedNoLink} noLeg={rejectedNoLeg} range={rejectedRange} " +
        $"seen={rejectedSeen} blocked={rejectedBlocked} begin={rejectedBegin} graph={(roadGraph != null ? roadGraph.NodeCount : 0)}";

    void Awake()
    {
        Instance = this;
        random = new System.Random(System.Environment.TickCount ^ 0x5bd1);
        if (Application.isMobilePlatform) busCount = Mathf.Min(busCount, 2);
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Update()
    {
        if (!enableService || Time.time < nextTick) return;
        nextTick = Time.time + 1f;
        if (roadGraph == null || roadGraph.NodeCount == 0 || roadGraph.privateLaneCircuit)
        {
            roadGraph = TrafficManager.Instance != null && TrafficManager.Instance.roadGraph != null
                ? TrafficManager.Instance.roadGraph : AIRoadGraph.FindCityGraph();
            if (roadGraph == null) return;
            legs.Clear();
        }

        if (BusStopPlatformRegistry.Count != stopsSeen) RefreshStops();
        if (stopOrder.Count < 2) { ParkAll(); return; }

        while (buses.Count < busCount)
        {
            TrafficVehicle bus = BuildBus(buses.Count);
            if (bus == null) break;
            buses.Add(bus);
            missions.Add(new RouteBusMission(this));
        }

        Vector3 player = PlayerPosition();
        for (int i = 0; i < buses.Count; i++)
        {
            TrafficVehicle bus = buses[i];
            if (bus == null) continue;
            bool running = bus.gameObject.activeSelf && bus.HasRoute;
            float distance = running ? Flat(bus.transform.position - player).magnitude : float.PositiveInfinity;
            bool seen = running && distance < 150f && SeenByCamera(bus.transform.position);
            bool recall = !running || distance > recallDistance || ((bus.StuckSeconds > 60f || bus.IsWrecked) && !seen);
            if (recall) Place(bus, missions[i], player);
        }
    }

    void RefreshStops()
    {
        stopsSeen = BusStopPlatformRegistry.Count;
        stopOrder.Clear();
        stopOrder.AddRange(BusStopPlatformRegistry.Indices);
        stopOrder.Sort();
        legs.Clear();
        foreach (var mission in missions) mission.Reset();
    }

    void ParkAll()
    {
        for (int i = 0; i < buses.Count; i++)
        {
            if (buses[i] == null || !buses[i].gameObject.activeSelf) continue;
            if (TrafficManager.Instance != null) TrafficManager.Instance.UnregisterPersistent(buses[i]);
            buses[i].End();
            buses[i].gameObject.SetActive(false);
        }
    }

    Vector3 PlayerPosition()
    {
        RoadUser player = RoadUser.Player;
        if (player != null) return player.transform.position;
        return Camera.main != null ? Camera.main.transform.position : transform.position;
    }

    /// <summary>
    /// Whether the player could actually see a bus appear here: inside the view,
    /// near enough to make out through the haze, and not behind a building.
    /// </summary>
    static bool SeenByCamera(Vector3 point)
    {
        Camera camera = Camera.main;
        if (camera == null) return false;
        Vector3 top = point + Vector3.up * 2f;
        Vector3 view = camera.WorldToViewportPoint(top);
        if (view.z <= 0f || view.x < -.1f || view.x > 1.1f || view.y < -.1f || view.y > 1.1f) return false;
        Vector3 eye = camera.transform.position;
        float distance = Vector3.Distance(eye, top);
        if (distance > VisibleMeters) return false;
        int count = Physics.RaycastNonAlloc(eye, (top - eye) / distance, sightHits, distance,
            Physics.DefaultRaycastLayers & ~(1 << 2), QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider hit = sightHits[i].collider;
            if (hit == null || hit.attachedRigidbody != null || RoadKerb.Is(hit)) continue;
            if (sightHits[i].distance < distance - 4f) return false; // a building or the ground in between
        }
        return true;
    }

    const float VisibleMeters = 260f;
    static readonly RaycastHit[] sightHits = new RaycastHit[16];

    // ------------------------------------------------------------ the buses

    /// <summary>
    /// A route bus: one of the generated bus models (the same ones the player can
    /// drive), a different one for each slot so the route is worked by a mixed fleet.
    /// </summary>
    TrafficVehicle BuildBus(int slot)
    {
        if (busModels == null)
        {
            var catalog = TrafficCatalog.Load();
            busModels = catalog != null ? catalog.FullSizeBuses() : new List<GameObject>();
            busModelOffset = random.Next(Mathf.Max(1, busModels.Count));
        }
        if (busModels.Count == 0)
        {
            if (!reportedNoBuses)
                Debug.LogError("[RouteBusService] The traffic catalog has no full-size buses, so no other buses run the route. " +
                    "Run Tools > RealBus > Build Everything to add the generated bus models to it.");
            reportedNoBuses = true;
            return null;
        }
        GameObject model = busModels[(busModelOffset + slot) % busModels.Count];
        TrafficVehicle bus = TrafficManager.CreateVehicle(model, VehicleClass.Bus, 900 + slot, transform);
        if (bus != null) bus.name = $"Route Bus {slot + 1} ({model.name})";
        return bus;
    }

    /// <summary>
    /// Puts a bus on the route between 120 and 500 m from the player, out of view,
    /// heading for its next stop: just short of a stop when one is in that ring,
    /// otherwise anywhere on the road between two consecutive stops, so the buses
    /// appear wherever the player is along the route rather than only near stops.
    /// </summary>
    void Place(TrafficVehicle bus, RouteBusMission mission, Vector3 player)
    {
        int start = random.Next(stopOrder.Count);
        for (int attempt = 0; attempt < stopOrder.Count; attempt++)
        {
            int order = (start + attempt) % stopOrder.Count;
            if (!TryApproach(stopOrder[order], ApproachMeters, out int from, out int to, out Vector3 spawn)) { rejectedNoLink++; continue; }
            if (TryPlaceAt(bus, mission, order, from, to, spawn, player)) return;
        }
        for (int attempt = 0; attempt < stopOrder.Count; attempt++)
        {
            int order = (start + attempt) % stopOrder.Count;
            List<int> leg = Leg(order);
            if (leg == null) { rejectedNoLeg++; continue; }
            // Every link of the leg but the stop's own, which the approach covered.
            int links = leg.Count - 2;
            if (links <= 0) continue;
            int first = random.Next(links);
            for (int j = 0; j < links; j++)
            {
                int k = (first + j) % links;
                int a = leg[k], b = leg[k + 1];
                Vector3 spawn = Vector3.Lerp(roadGraph.GetNodePosition(a), roadGraph.GetNodePosition(b), .5f);
                if (TryPlaceAt(bus, mission, order, a, b, spawn, player)) return;
            }
        }
    }

    bool TryPlaceAt(TrafficVehicle bus, RouteBusMission mission, int order, int from, int to, Vector3 spawn, Vector3 player)
    {
        float distance = Flat(spawn - player).magnitude;
        if (distance < 120f || distance > 500f) { rejectedRange++; return false; }
        if (SeenByCamera(spawn)) { rejectedSeen++; return false; }
        if (!RoadUser.IsAreaClear(spawn, 16f, bus.User)) { rejectedBlocked++; return false; }

        if (TrafficManager.Instance != null) TrafficManager.Instance.UnregisterPersistent(bus);
        if (bus.gameObject.activeSelf) bus.End();
        bus.gameObject.SetActive(true);
        mission.StartAt(order);
        bus.Mission = mission;
        int lane = TrafficLane.CruiseLane(roadGraph, from, to);
        int seed = random.Next();
        if (!bus.Begin(roadGraph, from, to, lane, spawn, 4f, DriverStyle.Roll(seed, VehicleClass.Bus), seed))
        {
            rejectedBegin++;
            bus.End();
            bus.gameObject.SetActive(false);
            return false;
        }
        Placements++;
        if (TrafficManager.Instance != null) TrafficManager.Instance.RegisterPersistent(bus);
        return true;
    }

    /// <summary>
    /// The road from the previous stop's link to this stop's link, as directed graph
    /// nodes ending with the stop link itself; null when there is none. Cached per
    /// stop, as the graph does not change under a running route.
    /// </summary>
    List<int> Leg(int order)
    {
        if (legs.TryGetValue(order, out List<int> leg)) return leg;
        leg = null;
        int previous = (order - 1 + stopOrder.Count) % stopOrder.Count;
        if (TryStopLink(stopOrder[previous], out int previousFrom, out int previousTo) &&
            TryStopLink(stopOrder[order], out int from, out int to))
        {
            if (previousTo == from) leg = new List<int> { previousFrom, from, to };
            else if (roadGraph.TryFindNodePath(previousTo, from, out List<int> path) && path != null && path.Count >= 2)
            {
                leg = new List<int>(path.Count + 2) { previousFrom };
                leg.AddRange(path);
                leg.Add(to);
            }
        }
        legs[order] = leg;
        return leg;
    }

    readonly Dictionary<int, List<int>> legs = new Dictionary<int, List<int>>();

    const float ApproachMeters = 45f;

    /// <summary>
    /// A point <paramref name="before"/> metres short of a stop's platform, on its
    /// own link or, when the platform is near the start of that link, on the road
    /// that leads into it, so a placed bus arrives at its stop instead of starting
    /// already past it.
    /// </summary>
    bool TryApproach(int stopIndex, float before, out int from, out int to, out Vector3 point)
    {
        point = default;
        if (!TryStopLink(stopIndex, out from, out to) || !BusStopPlatformRegistry.TryGet(stopIndex, out var anchor)) return false;
        Vector3 a = roadGraph.GetNodePosition(from), b = roadGraph.GetNodePosition(to);
        Vector3 ab = Flat(b - a);
        float length = ab.magnitude;
        if (length < 1f) return false;
        float along = Mathf.Clamp(Vector3.Dot(Flat(anchor.position - a), ab / length), 0f, length);
        if (along >= before + 5f)
        {
            point = a + (b - a) * ((along - before) / length);
            return true;
        }
        // Step back onto the straightest road leading into the stop's link.
        float shortfall = before - along;
        int bestFrom = -1;
        float bestDot = -.2f;
        foreach (int previous in RoadTopology.For(roadGraph).Incoming(from))
        {
            if (previous == to || previous == from || !roadGraph.IsValidNode(previous)) continue;
            Vector3 inDir = Flat(a - roadGraph.GetNodePosition(previous));
            if (inDir.sqrMagnitude < 1f) continue;
            float dot = Vector3.Dot(inDir.normalized, ab / length);
            if (dot <= bestDot) continue;
            bestDot = dot; bestFrom = previous;
        }
        if (bestFrom < 0)
        {
            point = Vector3.Lerp(a, b, Mathf.Min(.15f, along / length * .5f));
            return true;
        }
        Vector3 p = roadGraph.GetNodePosition(bestFrom);
        float previousLength = Flat(a - p).magnitude;
        float t = Mathf.Clamp(1f - shortfall / previousLength, .15f, .85f);
        to = from; from = bestFrom;
        point = Vector3.Lerp(p, a, t);
        return true;
    }

    /// <summary>
    /// The directed graph link a stop's platform sits beside: running along the
    /// kerb in the bus's direction, nearest the kerb.
    /// </summary>
    public bool TryStopLink(int stopIndex, out int from, out int to)
    {
        from = to = -1;
        if (roadGraph == null || !BusStopPlatformRegistry.TryGet(stopIndex, out var anchor)) return false;
        Vector3 kerb = anchor.position - anchor.outward * 3f;
        float best = float.MaxValue;
        foreach (int node in roadGraph.GetNodesWithinRadius(kerb, 45f))
        {
            int[] next = roadGraph.nodes[node].nextNodeIndices;
            if (next == null) continue;
            foreach (int other in next)
            {
                if (!roadGraph.IsValidNode(other) || other == node) continue;
                Vector3 a = roadGraph.GetNodePosition(node), b = roadGraph.GetNodePosition(other);
                Vector3 direction = Flat(b - a);
                if (direction.sqrMagnitude < 1f || Vector3.Dot(direction.normalized, anchor.along) < .6f) continue;
                float distance = DistanceToSegment(kerb, a, b);
                if (distance >= best) continue;
                best = distance; from = node; to = other;
            }
        }
        return from >= 0 && best < 25f;
    }

    static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        p.y = a.y = b.y = 0f;
        Vector3 ab = b - a;
        float t = ab.sqrMagnitude > 1e-4f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return Vector3.Distance(p, a + ab * t);
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    // ------------------------------------------------------------ the timetable

    /// <summary>One bus's work: the stop it is driving to and the one it will stop at next.</summary>
    sealed class RouteBusMission : ITrafficMission
    {
        readonly RouteBusService service;
        readonly List<int> plan = new List<int>(64);
        int planOrder;   // the stop the planned road leads to
        int serveOrder;  // the stop the bus stops at next
        int planEndTo = -1;
        bool atStop;
        float dwellUntil;

        public RouteBusMission(RouteBusService service) { this.service = service; }

        public void Reset() { plan.Clear(); atStop = false; planOrder = serveOrder = 0; }

        public void StartAt(int order)
        {
            plan.Clear();
            atStop = false;
            planOrder = serveOrder = order;
            planEndTo = -1;
        }

        int Count => service.stopOrder.Count;
        int StopIndex(int order) => service.stopOrder[((order % Count) + Count) % Count];

        public int NextNode(TrafficVehicle vehicle, int from, int at)
        {
            if (Count == 0) return -1;
            int index = plan.IndexOf(at);
            if (index >= 0 && index + 1 < plan.Count) return plan[index + 1];
            // The planned road ends at this stop's link: plan on to the stop after it.
            if (at == planEndTo) planOrder++;
            for (int tries = 0; tries < Count; tries++)
            {
                if (Replan(at, from)) return plan.Count > 1 ? plan[1] : -1;
                planOrder++; // unreachable stop: skip it
            }
            return -1;
        }

        bool Replan(int at, int cameFrom)
        {
            plan.Clear();
            if (!service.TryStopLink(StopIndex(planOrder), out int linkFrom, out int linkTo)) return false;
            if (at == linkFrom) { plan.Add(at); plan.Add(linkTo); }
            else
            {
                if (!service.roadGraph.TryFindNodePath(at, linkFrom, out List<int> path) || path == null || path.Count < 2) return false;
                if (path[1] == cameFrom) return false; // only by turning round in the road
                plan.AddRange(path);
                plan.Add(linkTo);
            }
            planEndTo = linkTo;
            return true;
        }

        public int PreferredLane(TrafficVehicle vehicle, int from, int to) => TrafficLane.CruiseLane(service.roadGraph, from, to);

        public bool TryGetStop(TrafficVehicle vehicle, out Vector3 stopPoint, out float pullIn)
        {
            stopPoint = default; pullIn = service.maxPullIn;
            if (Count == 0 || !BusStopPlatformRegistry.TryGet(StopIndex(serveOrder), out var anchor)) return false;
            stopPoint = anchor.position;
            Vector3 offset = Flat(anchor.position - vehicle.transform.position);
            if (atStop) return true;
            // Driven past it (blocked, or reached it from the wrong side): on to the next.
            if (offset.magnitude < 60f && Vector3.Dot(offset, vehicle.transform.forward) < -vehicle.Length)
            {
                serveOrder++;
                return false;
            }
            return offset.magnitude < 260f;
        }

        public void OnStopReached(TrafficVehicle vehicle)
        {
            if (atStop) return;
            atStop = true;
            Vector2 dwell = service.dwellSeconds;
            dwellUntil = Time.time + Mathf.Lerp(dwell.x, dwell.y, (float)service.random.NextDouble());
            service.ServedStops++;
        }

        public bool Hold(TrafficVehicle vehicle)
        {
            if (!atStop) return false;
            if (Time.time < dwellUntil) return true;
            atStop = false;
            serveOrder++;
            return false;
        }
    }
}
