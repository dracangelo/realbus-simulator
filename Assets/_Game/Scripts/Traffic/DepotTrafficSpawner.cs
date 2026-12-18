using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Ambient depot traffic: vehicles that come down the street, turn in through the
/// depot's entry driveway, loop the yard and leave again by the exit driveway.
///
/// The depot's three lanes already form a circuit (street, entry driveway, entry
/// aisle, U-turn, exit aisle, exit driveway, street), so the traffic is driven
/// along an <see cref="AIRoadGraph"/> built from those lane points rather than from
/// the city graph, which knows nothing about the yard. The vehicles are ordinary
/// <see cref="TrafficVehicle"/>s on a circuit mission, moved along their path
/// (never promoted to physics): scenery with a schedule that keeps to the yard.
///
/// The circuit is driven in ONE direction - street, yard, street - and a vehicle
/// that reaches the far end is paused out of sight and re-enters from the top of
/// the street, the way the traffic pool activates dormant vehicles. Looping back
/// along the street instead would put both directions in one lane, because the
/// depot only knows the one lane the street presents at its kerb.
///
/// The gate is the part that matters for playability. While the player's bus is
/// inside the yard, every vehicle still on the street is held at its node, so
/// nothing can drive into the aisles the player has been told to leave through; a
/// vehicle already inside the yard is allowed to finish leaving. That is
/// <see cref="ShouldHoldTraffic"/>, kept as a pure function so it can be tested
/// without a running yard.
/// </summary>
public class DepotTrafficSpawner : MonoBehaviour
{
    [Header("Master Control")]
    [Tooltip("Enable yard traffic.")]
    public bool enableTraffic = true;

    [Header("Traffic")]
    [Tooltip("How many yard vehicles to place. One starts on the street, the rest inside the yard.")]
    public int vehiclesToSpawn = 2;
    [Tooltip("How far up and down the street the approach and departure nodes sit from the depot.")]
    public float approachDistanceMeters = 26f;
    [Tooltip("Cruise speed for yard traffic. Yard aisles are tight, so this stays a crawl.")]
    public float cruiseSpeedKmh = 22f;
    [Tooltip("Lateral offset from the kerb onto the street lane the traffic uses.")]
    public float streetLaneOffsetMeters = 1.9f;
    [Tooltip("Seconds a vehicle waits out of sight at the far end before re-entering from the top of the street.")]
    public float respawnPauseSeconds = 9f;
    [Tooltip("Freezes street traffic while the player's bus is inside the yard.")]
    public bool holdWhilePlayerBusInYard = true;
    public bool logSpawns = true;

    [Header("Runtime State")]
    public BusController playerBus;
    public int activeVehicleCount;

    /// <summary>Circuit nodes, in driving order.</summary>
    public const int StreetApproachNode = 0;
    public const int EntryMouthNode = 1;
    public const int EntryDeepNode = 2;
    public const int TurnInNode = 3;
    public const int TurnOutNode = 4;
    public const int ExitDeepNode = 5;
    public const int ExitMouthNode = 6;
    public const int StreetDepartureNode = 7;
    public const int NodeCount = 8;

    /// <summary>One yard vehicle and where it is in its schedule.</summary>
    class YardVehicle
    {
        public TrafficVehicle vehicle;
        /// <summary>Time to re-enter from the top of the street, or -1 while driving.</summary>
        public float reenterAt = -1f;
        /// <summary>Stagger so two vehicles do not re-enter together.</summary>
        public float pause;
    }

    readonly List<YardVehicle> vehicles = new List<YardVehicle>();
    CircuitMission mission;
    Transform yard;
    AIRoadGraph graph;
    Vector2 yardHalfExtents;
    Vector3 approachPoint;
    Vector3 approachFacing;
    bool initialized;

    public AIRoadGraph Graph => graph;
    public int NodeTotal => graph != null ? graph.NodeCount : 0;
    public bool HoldingStreetTraffic { get; private set; }

    /// <summary>Number of vehicles placed under this root. Used by the depot tests.</summary>
    public int VehicleCount => vehicles.Count;

    /// <summary>
    /// Builds the yard circuit from the depot's own lane points and places the
    /// traffic. <paramref name="lanes"/> is the depot's road list in build order:
    /// entry, U-turn, exit.
    /// </summary>
    public void Init(Transform yardTransform, IList<Vector3[]> lanes, Vector3 kerbWorld, Vector2 halfExtents,
        BusController bus, float groundY)
    {
        if (!enableTraffic)
        {
            Debug.Log("[DepotTrafficSpawner] Depot traffic disabled (enableTraffic = false).");
            enabled = false;
            return;
        }

        yard = yardTransform;
        playerBus = bus;
        yardHalfExtents = halfExtents;
        if (lanes == null || lanes.Count < 3 || lanes[0] == null || lanes[0].Length < 2 ||
            lanes[1] == null || lanes[1].Length < 3 || lanes[2] == null || lanes[2].Length < 2)
        {
            Debug.LogWarning("[DepotTrafficSpawner] The yard has no usable lane circuit; depot traffic skipped.");
            return;
        }

        Vector3[] entry = lanes[0];
        Vector3[] turn = lanes[1];
        Vector3[] exit = lanes[2];

        // The road lies beyond the kerb, away from the yard centre. The depot sits
        // slightly along the road from the kerb point, so the straight line to it is
        // diagonal; take the component across the road only, or the ambient lane is
        // dragged up the street instead of sitting in the near lane.
        Vector3 toKerb = kerbWorld - yardTransform.position;
        toKerb.y = 0f;
        Vector3 streetAxis = yardTransform.forward;
        Vector3 outward = Vector3.ProjectOnPlane(toKerb, streetAxis);
        if (outward.sqrMagnitude < 0.01f) outward = yardTransform.right;
        // Arrive and leave the way the near lane actually flows: with the yard on
        // the kerb side, that is the side traffic keeps to. Approach is the upstream
        // end, departure downstream; laid the other way, yard vehicles drove the
        // kerb lane head-on into the city traffic.
        bool leftTraffic = RoadSpawnResolver.ResolveCountry()?.DrivesOnLeft ?? true;
        streetAxis *= StreetFlowSign(streetAxis, outward, leftTraffic);
        Vector3 streetLane = outward.normalized * streetLaneOffsetMeters;

        Vector3 entryMouth = Flat(entry[0], groundY);
        Vector3 exitMouth = Flat(exit[exit.Length - 1], groundY);

        // The street lane is measured from the KERB, not from the driveway mouth.
        // The mouths now reach onto the carriageway, so measuring from them would
        // push the approach and departure nodes up to a lane too far across the road.
        Vector3 streetBase = Flat(kerbWorld, groundY) + streetLane;

        var positions = new Vector3[NodeCount];
        // The street nodes are a fixed distance up the road from the kerb and must keep
        // that distance: the depot's own apron is registered in the road surface index,
        // so snapping them to the nearest asphalt pulls them into the yard. The city
        // rail in TrafficLane handles a body that ends up off the drawn road.
        positions[StreetApproachNode] = streetBase - streetAxis * approachDistanceMeters;
        positions[EntryMouthNode] = entryMouth;
        positions[EntryDeepNode] = Flat(entry[entry.Length - 1], groundY);
        positions[TurnInNode] = Flat(turn[1], groundY);
        positions[TurnOutNode] = Flat(turn[2], groundY);
        positions[ExitDeepNode] = Flat(exit[0], groundY);
        positions[ExitMouthNode] = exitMouth;
        positions[StreetDepartureNode] = streetBase + streetAxis * approachDistanceMeters;

        graph = gameObject.GetComponent<AIRoadGraph>();
        if (graph == null) graph = gameObject.AddComponent<AIRoadGraph>();
        // Private to the yard: the city traffic pool must never bind this loop and
        // drive the whole city around a depot.
        graph.privateLaneCircuit = true;
        graph.nodes = new AIRoadGraph.RoadNode[NodeCount];
        for (int i = 0; i < NodeCount; i++)
            graph.nodes[i] = BuildNode(i, positions[i], (i + 1) % NodeCount);

        approachPoint = positions[StreetApproachNode];
        approachFacing = SafeDirection(positions[EntryMouthNode] - positions[StreetApproachNode], yardTransform);
        initialized = true;
        SpawnVehicles(groundY);

        if (logSpawns)
            Debug.Log($"[DepotTrafficSpawner] Depot traffic ready: {VehicleCount} vehicle(s) on a {NodeCount}-node yard circuit " +
                $"({approachDistanceMeters:F0} m of street either side of the depot).");
    }

    static Vector3 Flat(Vector3 point, float y) => new Vector3(point.x, y, point.z);

    /// <summary>
    /// +1 when traffic in the lane next to the yard flows along <paramref name="axis"/>,
    /// -1 when it flows against it. <paramref name="outward"/> points from the yard to
    /// the street; the yard is on the kerb side, which is the left of travel in a
    /// left-hand-traffic country and the right in a right-hand one.
    /// </summary>
    public static float StreetFlowSign(Vector3 axis, Vector3 outward, bool leftTraffic)
    {
        // For travel along the axis the right-hand side is Cross(up, axis); the yard
        // lies at -outward, so it is on the left when outward points to the right.
        float yardOnLeft = Mathf.Sign(Vector3.Dot(Vector3.Cross(Vector3.up, axis), outward));
        return leftTraffic ? yardOnLeft : -yardOnLeft;
    }

    AIRoadGraph.RoadNode BuildNode(int index, Vector3 position, int next)
    {
        var point = new GameObject($"Depot traffic node {index}").transform;
        point.SetParent(transform, false);
        point.position = position;
        // One lane, one way per link: the circuit is driven as laid, and a centred
        // lane offset keeps the vehicle on the lane the depot actually built.
        return new AIRoadGraph.RoadNode
        {
            id = $"DEPOT{index}",
            point = point,
            laneCount = 1,
            laneWidth = 3.4f,
            speedLimitKmh = cruiseSpeedKmh,
            nextNodeIndices = new[] { next },
            outgoingLaneCounts = new[] { 1 },
            outgoingLaneWidths = new[] { 3.4f },
            outgoingOneWays = new[] { true },
            outgoingSpeedLimits = new[] { cruiseSpeedKmh }
        };
    }

    int NextNode(int index) => (index + 1) % NodeCount;

    void SpawnVehicles(float groundY)
    {
        int count = Mathf.Max(0, vehiclesToSpawn);
        for (int i = 0; i < count; i++)
        {
            GameObject vehicle = BuildVehicle(i == 1);
            if (vehicle == null) continue;
            vehicle.transform.SetParent(transform, true);

            var entry = new YardVehicle
            {
                vehicle = vehicle.GetComponent<TrafficVehicle>(),
                pause = respawnPauseSeconds + i * respawnPauseSeconds * 0.5f
            };
            vehicles.Add(entry);

            // One vehicle arrives from the street, the next is already in the yard
            // and drives out, so the depot reads as working from the first frame.
            // With the player's bus in the yard the gate is shut, and a vehicle put
            // on the street would only stand in the traffic lane: it waits off-stage.
            bool gateShut = holdWhilePlayerBusInYard && IsInsideYard(PlayerBusPosition(), 3f);
            if (i == 0 && gateShut)
            {
                entry.vehicle.gameObject.SetActive(false);
                entry.reenterAt = Time.time + entry.pause;
                continue;
            }
            EnterCircuit(entry, i == 0 ? StreetApproachNode : EntryDeepNode, groundY);
        }
        activeVehicleCount = vehicles.Count;
    }

    void EnterCircuit(YardVehicle vehicle, int node, float groundY)
    {
        if (vehicle == null || vehicle.vehicle == null || graph == null) return;
        if (mission == null) mission = new CircuitMission(this);
        int next = NextNode(node);
        Vector3 from = graph.GetNodePosition(node);
        vehicle.vehicle.gameObject.SetActive(true);
        vehicle.vehicle.Mission = mission;
        int seed = Random.Range(1, int.MaxValue);
        vehicle.vehicle.Begin(graph, node, next, 0, new Vector3(from.x, groundY, from.z), 0f,
            DriverStyle.For(DriverStyle.Kind.Cautious, VehicleClass.Car, .5f), seed);
        vehicle.reenterAt = -1f;
    }

    /// <summary>Round the circuit in order, held at the gate while the player's bus is in the yard.</summary>
    sealed class CircuitMission : ITrafficMission
    {
        readonly DepotTrafficSpawner spawner;
        public CircuitMission(DepotTrafficSpawner spawner) { this.spawner = spawner; }
        public int NextNode(TrafficVehicle vehicle, int from, int at) => at == StreetDepartureNode ? -1 : spawner.NextNode(at);
        public int PreferredLane(TrafficVehicle vehicle, int from, int to) => 0;
        public bool TryGetStop(TrafficVehicle vehicle, out Vector3 stopPoint, out float maxPullIn)
        { stopPoint = default; maxPullIn = 0f; return false; }
        public void OnStopReached(TrafficVehicle vehicle) { }
        public bool Hold(TrafficVehicle vehicle)
            => ShouldHoldTraffic(spawner.HoldingStreetTraffic, spawner.IsInsideYard(vehicle.transform.position, 0f)) ||
               spawner.MustWaitToJoinStreet(vehicle);
    }

    /// <summary>
    /// A vehicle leaving the yard gives way to the street, as anything coming out
    /// of a driveway must: it waits at the mouth until nothing on the street will
    /// reach the join within a few seconds.
    /// </summary>
    bool MustWaitToJoinStreet(TrafficVehicle vehicle)
    {
        if (vehicle.CurrentTo != ExitMouthNode || graph == null) return false;
        Vector3 mouth = graph.GetNodePosition(ExitMouthNode);
        Vector3 offset = mouth - vehicle.transform.position; offset.y = 0f;
        if (offset.magnitude > vehicle.Length * .5f + 9f) return false;
        return !StreetClear(mouth, 7f, 4.5f, vehicle.User);
    }

    /// <summary>
    /// True when nothing outside the yard is within <paramref name="radius"/> of the
    /// point now or will be within <paramref name="seconds"/> at its current velocity.
    /// </summary>
    bool StreetClear(Vector3 point, float radius, float seconds, RoadUser ignore)
    {
        RoadUser.Query(point, radius + 70f, streetUsers);
        foreach (var other in streetUsers)
        {
            if (other == null || other == ignore || !other.isActiveAndEnabled) continue;
            if (other.Vehicle != null && other.Vehicle.Graph == graph) continue; // yard traffic queues by itself
            Vector3 p = other.transform.position, v = other.Velocity;
            p.y = v.y = 0f;
            Vector3 target = new Vector3(point.x, 0f, point.z);
            float reach = radius + other.length * .5f;
            for (float t = 0f; t <= seconds; t += .5f)
            {
                if ((p + v * t - target).sqrMagnitude < reach * reach) return false;
                if (v.sqrMagnitude < .25f) break;
            }
        }
        return true;
    }

    static readonly List<RoadUser> streetUsers = new List<RoadUser>(32);

    static Vector3 SafeDirection(Vector3 delta, Transform fallback)
    {
        delta.y = 0f;
        if (delta.sqrMagnitude > 0.01f) return delta.normalized;
        return fallback != null ? fallback.forward : Vector3.forward;
    }

    /// <summary>
    /// A yard vehicle: one of the generated buses for the depot's bus, otherwise one
    /// of the city traffic's cars, so the depot matches the street outside. Nothing is
    /// made up when the catalog is missing; the vehicle is left out and that is logged.
    /// </summary>
    GameObject BuildVehicle(bool asBus)
    {
        GameObject prefab = asBus ? ResolveBusPrefab() : ResolveCarPrefab();
        if (prefab == null)
        {
            Debug.LogError($"[DepotTraffic] No {(asBus ? "full-size bus" : "car")} in the traffic catalog for the depot yard. " +
                "Run Tools > RealBus > Build Everything to build it from Assets/unity models.");
            return null;
        }
        TrafficVehicle traffic = TrafficManager.CreateVehicle(prefab, asBus ? VehicleClass.Bus : VehicleClass.Car,
            vehicles.Count + 700, transform);
        if (traffic == null) return null;
        traffic.name = asBus ? "Depot_Traffic_Bus" : "Depot_Traffic_Vehicle";
        return traffic.gameObject;
    }

    GameObject ResolveBusPrefab()
    {
        var catalog = TrafficCatalog.Load();
        List<GameObject> buses = catalog != null ? catalog.FullSizeBuses() : null;
        if (buses == null || buses.Count == 0) return null;
        return buses[UnityEngine.Random.Range(0, buses.Count)];
    }

    GameObject ResolveCarPrefab()
    {
        var manager = TrafficManager.Instance;
        var candidates = new List<GameObject>();
        if (manager != null && manager.models != null)
            foreach (var model in manager.models)
                if (model != null && model.prefab != null && model.type == VehicleClass.Car)
                    candidates.Add(model.prefab);
        if (candidates.Count == 0)
        {
            var catalog = TrafficCatalog.Load();
            if (catalog != null) candidates = catalog.ModelsOf(VehicleClass.Car);
        }
        return candidates.Count > 0 ? candidates[UnityEngine.Random.Range(0, candidates.Count)] : null;
    }

    void Update()
    {
        if (!enableTraffic || !initialized || vehicles.Count == 0) return;
        bool busInYard = IsInsideYard(PlayerBusPosition(), 3f);
        HoldingStreetTraffic = holdWhilePlayerBusInYard && busInYard;

        for (int i = 0; i < vehicles.Count; i++)
        {
            var vehicle = vehicles[i];
            if (vehicle == null || vehicle.vehicle == null) continue;

            // Between trips: wait out of sight, then come in from the top of the
            // street like the next bus on the timetable.
            if (vehicle.reenterAt >= 0f)
            {
                if (Time.time >= vehicle.reenterAt)
                {
                    // Never appear in front of a car already on the street, nor while
                    // the gate is shut: it would only stand in the street lane.
                    if (!HoldingStreetTraffic && StreetClear(approachPoint, 9f, 4f, vehicle.vehicle.User))
                        EnterCircuit(vehicle, StreetApproachNode, vehicle.vehicle.transform.position.y);
                    else vehicle.reenterAt = Time.time + 1f;
                }
                continue;
            }

            // At the departure node: off the end of the street.
            bool atEnd = vehicle.vehicle.CurrentTo == StreetDepartureNode &&
                         Vector3.Distance(vehicle.vehicle.transform.position, graph.GetNodePosition(StreetDepartureNode)) <
                         vehicle.vehicle.Length * .5f + 3f;
            // Held outside a shut gate it would block the street indefinitely: once
            // nobody can see it, it goes round the block instead.
            bool waitingOutside = HoldingStreetTraffic && !IsInsideYard(vehicle.vehicle.transform.position, 0f) &&
                                  !VisibleToCamera(vehicle.vehicle.transform.position);
            if (atEnd || waitingOutside || !vehicle.vehicle.HasRoute)
            {
                vehicle.vehicle.End();
                vehicle.vehicle.gameObject.SetActive(false);
                vehicle.reenterAt = Time.time + vehicle.pause;
            }
        }
    }

    Vector3 PlayerBusPosition()
    {
        if (playerBus == null) playerBus = FindAnyObjectByType<BusController>();
        return playerBus != null ? playerBus.transform.position : transform.position;
    }

    static bool VisibleToCamera(Vector3 point)
    {
        Camera camera = Camera.main;
        if (camera == null) return false;
        Vector3 view = camera.WorldToViewportPoint(point + Vector3.up);
        return view.z > 0f && view.z < 200f && view.x > -.1f && view.x < 1.1f && view.y > -.1f && view.y < 1.1f;
    }

    /// <summary>True when a world position falls inside the yard this traffic serves.</summary>
    public bool IsInsideYard(Vector3 worldPosition, float padding = 0f)
    {
        if (yard == null) return false;
        Vector3 local = yard.InverseTransformPoint(worldPosition);
        return Mathf.Abs(local.x) <= yardHalfExtents.x + padding && Mathf.Abs(local.z) <= yardHalfExtents.y + padding;
    }

    /// <summary>
    /// The gate, as a pure rule: traffic is held only when the player's bus is in
    /// the yard and the vehicle is not - a vehicle already inside finishes leaving,
    /// and nothing new drives in until the player is out.
    /// </summary>
    public static bool ShouldHoldTraffic(bool playerBusInYard, bool vehicleInYard)
        => playerBusInYard && !vehicleInYard;
}
