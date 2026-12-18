using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A job given to a traffic vehicle on top of ordinary driving: a bus route
/// with stops, or the depot yard circuit. Every member may decline (return -1
/// or false) to leave the vehicle to its own judgement.
/// </summary>
public interface ITrafficMission
{
    /// <summary>The node to drive to after <paramref name="at"/>, having come from <paramref name="from"/>; -1 to choose freely.</summary>
    int NextNode(TrafficVehicle vehicle, int from, int at);
    /// <summary>The lane to keep on link from → to, or -1 for no preference.</summary>
    int PreferredLane(TrafficVehicle vehicle, int from, int to);
    /// <summary>
    /// Where the vehicle must come to rest next (a bus stop platform), if anywhere,
    /// and how far it may pull in towards it from its lane line, metres.
    /// </summary>
    bool TryGetStop(TrafficVehicle vehicle, out Vector3 stopPoint, out float maxPullIn);
    /// <summary>Called once when the vehicle has come to rest at the stop.</summary>
    void OnStopReached(TrafficVehicle vehicle);
    /// <summary>While true the vehicle stays where it is.</summary>
    bool Hold(TrafficVehicle vehicle);
}

/// <summary>
/// One vehicle of city traffic. It drives a <see cref="RoutePath"/> along the road
/// graph with the Intelligent Driver Model, changes lane with MOBIL, overtakes on
/// two-way roads when the oncoming lane is clear, stops for red lights, gives way
/// at junctions and never blocks a junction box.
///
/// Far from the player's bus it is moved along its path directly (cheap, and no
/// one is near enough to touch it). Within reach of the bus it becomes a real
/// rigid body with its own mass, four sprung wheels and tyres that grip and
/// slide, steering itself along the same path, so a collision is a collision.
/// </summary>
[DisallowMultipleComponent]
public partial class TrafficVehicle : MonoBehaviour, ITrafficLampSource
{
    public enum Tier { Kinematic, Physical }

    // ------------------------------------------------------------ identity

    public VehicleClass Class { get; private set; } = VehicleClass.Car;
    public DriverStyle Style { get; private set; } = DriverStyle.Normal;
    public float Length { get; private set; } = 4.4f;
    public float Width { get; private set; } = 1.9f;
    public float Height { get; private set; } = 1.5f;
    public float Mass { get; private set; } = 1400f;
    public int Seed { get; private set; }
    public ITrafficMission Mission { get; set; }
    public AIRoadGraph Graph { get; private set; }

    // ------------------------------------------------------------ route state

    readonly List<int> route = new List<int>(32);
    readonly List<int> lanes = new List<int>(32);
    readonly RoutePath path = new RoutePath();
    RoadTopology topology;
    System.Random rng;

    /// <summary>Distance of the vehicle's centre along its path, metres.</summary>
    float s;
    /// <summary>Measured sideways offset of the centre from the path, metres to the right.</summary>
    float lateral;
    /// <summary>Offset the vehicle is steering for now; walks towards <see cref="lateralTarget"/>.</summary>
    float laneShift;
    /// <summary>Offset the vehicle wants: 0 in its lane, the oncoming lane while overtaking, the kerb at a stop.</summary>
    float lateralTarget;
    /// <summary>Speed along the path, m/s.</summary>
    float speed;
    /// <summary>Acceleration asked of the vehicle this step, m/s².</summary>
    float command;
    float heightOffset;
    float nextGroundProbe;
    bool begun;
    /// <summary>The route cannot go on past its last node.</summary>
    bool routeDeadEnd;

    Tier tier = Tier.Kinematic;
    RoadUser user;
    Rigidbody body;
    BoxCollider box;

    // ------------------------------------------------------------ public read-outs

    public Tier CurrentTier => tier;
    public bool IsPhysical => tier == Tier.Physical;
    public RoutePath Path => path;
    public float DistanceAlong => s;
    public float LateralOffset => lateral;
    public IReadOnlyList<int> RouteNodes => route;
    public IReadOnlyList<int> RouteLanes => lanes;
    public int CurrentFrom => route.Count > 0 ? route[0] : -1;
    public int CurrentTo => route.Count > 1 ? route[1] : -1;
    public int CurrentLane => lanes.Count > 0 ? lanes[0] : 0;
    public bool HasRoute => begun && route.Count >= 2 && path.PointCount >= 2;
    public RoadUser User => user;
    public float SpeedKmh => speed * 3.6f;
    public float Speed => speed;
    public float Command => command;

    /// <summary>Planar velocity, m/s.</summary>
    public Vector3 Velocity
    {
        get
        {
            if (tier == Tier.Physical && body != null && !body.isKinematic)
            {
                Vector3 v = body.linearVelocity; v.y = 0f; return v;
            }
            return HasRoute ? path.TangentAt(s) * speed : transform.forward * speed;
        }
    }

    /// <summary>
    /// How far the vehicle is from the line of its lane, metres, ignoring an
    /// intended shift (a lane change, an overtake, pulling in to a stop).
    /// </summary>
    public float LaneError => Mathf.Abs(lateral - laneShift) + (Mathf.Abs(lateralTarget) < .05f ? Mathf.Abs(laneShift) : 0f);

    /// <summary>True while it is changing lane, overtaking or pulling in.</summary>
    public bool IsShiftingLane => Mathf.Abs(laneShift) > .1f || Mathf.Abs(lateralTarget) > .05f;

    public bool IsBraking => command < -.6f || (speed < .4f && command <= 0f && begun);
    public int TurnSignal { get; private set; }
    public bool Hazards => crashed || wrecked;

    /// <summary>Seconds it has been almost stationary.</summary>
    public float StoppedSeconds { get; private set; }
    /// <summary>Seconds it has been stopped with nothing legal holding it there.</summary>
    public float StuckSeconds { get; private set; }

    // ------------------------------------------------------------ statistics (smoke checks)

    public static int CrashesThisSession { get; private set; }
    public static int RedLightRunsThisSession { get; private set; }
    public static int OvertakesStartedThisSession { get; private set; }
    public static int OvertakesCompletedThisSession { get; private set; }
    public static int LaneChangesThisSession { get; private set; }
    public static void ResetStatistics()
    {
        CrashesThisSession = RedLightRunsThisSession = 0;
        OvertakesStartedThisSession = OvertakesCompletedThisSession = LaneChangesThisSession = 0;
    }

    // ------------------------------------------------------------ setup

    void Awake()
    {
        user = GetComponent<RoadUser>();
        if (user == null) user = gameObject.AddComponent<RoadUser>();
        body = GetComponent<Rigidbody>();
        box = GetComponent<BoxCollider>();
    }

    /// <summary>
    /// Fits this vehicle to its model once, when the pool creates it: measures the
    /// body, gives it its class's mass and fits a collider that clears the road.
    /// </summary>
    public void Configure(VehicleClass type, float length, float width, float height)
    {
        Class = type;
        Length = Mathf.Max(1.5f, length);
        Width = Mathf.Max(.7f, width);
        Height = Mathf.Max(.8f, height);
        Mass = VehicleSpecs.MassKg(type, Length, Width);
        if (user == null) Awake();
        user.length = Length;
        user.width = Width;

        if (box == null) box = gameObject.AddComponent<BoxCollider>();
        if (TrafficBodyOptimizer.TryLocalBounds(gameObject, out Bounds bounds))
        {
            float clearance = GroundClearance;
            float bottom = Mathf.Max(bounds.min.y, clearance);
            float top = Mathf.Max(bottom + .4f, bounds.max.y);
            box.center = new Vector3(bounds.center.x, (bottom + top) * .5f, bounds.center.z);
            box.size = new Vector3(bounds.size.x, top - bottom, bounds.size.z);
        }
        box.isTrigger = false;
        box.sharedMaterial = BodyMaterial;

        if (body == null) body = gameObject.AddComponent<Rigidbody>();
        body.mass = Mass;
        body.isKinematic = true;
        body.useGravity = true;
        body.interpolation = RigidbodyInterpolation.None;
        body.collisionDetectionMode = CollisionDetectionMode.Discrete;
        body.linearDamping = .02f;
        body.angularDamping = .3f;
        body.automaticCenterOfMass = false;
        body.centerOfMass = new Vector3(0f, VehicleSpecs.CentreOfMassHeight(type, Height), 0f);
        ConfigureWheels();
    }

    float GroundClearance => Class == VehicleClass.Bus || Class == VehicleClass.Truck ? .38f
        : Class == VehicleClass.Motorcycle ? .2f : .24f;

    static PhysicsMaterial bodyMaterial;
    static PhysicsMaterial BodyMaterial
    {
        get
        {
            if (bodyMaterial != null) return bodyMaterial;
            bodyMaterial = new PhysicsMaterial("Traffic Body")
            {
                dynamicFriction = .35f, staticFriction = .4f, bounciness = .05f,
                frictionCombine = PhysicsMaterialCombine.Average, bounceCombine = PhysicsMaterialCombine.Minimum,
            };
            return bodyMaterial;
        }
    }

    /// <summary>
    /// Puts the vehicle on link <paramref name="from"/> → <paramref name="to"/>,
    /// lane <paramref name="lane"/>, at the point nearest <paramref name="position"/>,
    /// moving at <paramref name="initialSpeed"/>.
    /// </summary>
    public bool Begin(AIRoadGraph graph, int from, int to, int lane, Vector3 position, float initialSpeed,
        DriverStyle style, int seed)
    {
        if (graph == null || !graph.IsValidNode(from) || !graph.IsValidNode(to)) return false;
        Graph = graph;
        topology = RoadTopology.For(graph);
        Style = style;
        Seed = seed;
        rng = new System.Random(seed);
        route.Clear(); lanes.Clear();
        route.Add(from); route.Add(to);
        routeDeadEnd = false;
        int laneCount = Mathf.Max(1, graph.GetLaneCount(from, to));
        lanes.Add(Mathf.Clamp(lane, 0, laneCount - 1));
        ExtendRoute();
        path.Build(graph, topology, route, lanes);
        if (path.PointCount < 2) return false;

        s = path.Project(position, path.LinkEnd(0) * .5f, path.LinkEnd(0) + 5f, path.LinkEnd(0) + 5f, out _);
        s = Mathf.Clamp(s, 0f, Mathf.Max(0f, path.LinkEnd(0) - .5f));
        lateral = laneShift = lateralTarget = 0f;
        speed = Mathf.Max(0f, initialSpeed);
        command = 0f;
        ResetBrain();
        crashed = wrecked = false;
        flippedSeconds = 0f;
        StoppedSeconds = StuckSeconds = 0f;
        TurnSignal = 0;
        heightOffset = 0f;
        begun = true;
        tier = Tier.Kinematic;
        if (body != null)
        {
            if (!body.isKinematic) { body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero; }
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.None;
        }
        ProbeGround(true);
        PlaceKinematic();
        Physics.SyncTransforms();
        RoadUser.InvalidateGrid();
        return true;
    }

    /// <summary>Stops driving; the pool calls this before it parks the vehicle.</summary>
    public void End()
    {
        begun = false;
        Mission = null;
        if (tier == Tier.Physical) ExitPhysical();
        route.Clear(); lanes.Clear();
        crashed = wrecked = false;
        TurnSignal = 0;
    }

    // ------------------------------------------------------------ frame loop

    void Update()
    {
        if (!begun) return;
        if (tier == Tier.Kinematic)
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            Think(dt);
            Advance(dt);
            ProbeGround(false);
            PlaceKinematic();
        }
        TrackStopped(Time.deltaTime);
    }

    void Advance(float dt)
    {
        speed = Mathf.Max(0f, speed + command * dt);
        s += speed * dt;
        MoveLaneShift(dt);
        lateral = laneShift;
        MaintainRoute();
    }

    void MoveLaneShift(float dt)
    {
        laneShift = Mathf.MoveTowards(laneShift, lateralTarget, LateralRate * dt);
    }

    /// <summary>
    /// How fast it may move sideways, m/s: its class's lane-change rate, but never
    /// more than a gentle angle to the road allows at the speed it is doing. A long
    /// body crabbing across at walking pace would swing its tail into the next lane.
    /// </summary>
    float LateralRate => speed < .2f ? 0f
        : Mathf.Min(VehicleSpecs.LaneChangeSpeed(Class), Mathf.Max(.25f, speed * MaxLaneChangeSlope));

    /// <summary>tan of the steepest angle to the lane a lane change is driven at (about 8 degrees).</summary>
    const float MaxLaneChangeSlope = .14f;

    void TrackStopped(float dt)
    {
        if (speed < .5f)
        {
            StoppedSeconds += dt;
            bool legal = stopReason != StopReason.None || hasLeader || holding || crashed;
            StuckSeconds = legal ? Mathf.Max(0f, StuckSeconds - dt) : StuckSeconds + dt;
            if (hasLeader && leaderStoppedFor > 60f) StuckSeconds += dt; // gridlock behind a dead body
        }
        else { StoppedSeconds = 0f; StuckSeconds = 0f; }
    }

    /// <summary>Moves the far-away vehicle straight onto its path.</summary>
    void PlaceKinematic()
    {
        if (!HasRoute) return;
        Vector3 position = path.OffsetPoint(s, laneShift);
        position.y += heightOffset;
        Vector3 ahead = path.PointAt(s + 2f), behind = path.PointAt(s - 2f);
        Vector3 forward = path.TangentAt(s);
        float rise = (ahead.y - behind.y) / 4f;
        forward = (forward + Vector3.up * Mathf.Clamp(rise, -.3f, .3f)).normalized;
        // A lane change or an overtake swings the nose towards where it is going.
        float drift = lateralTarget - laneShift;
        if (Mathf.Abs(drift) > .02f && speed > .5f)
        {
            float yaw = Mathf.Atan2(Mathf.Sign(drift) * Mathf.Min(LateralRate, Mathf.Abs(drift) * 2f), Mathf.Max(2f, speed)) * Mathf.Rad2Deg;
            forward = Quaternion.AngleAxis(yaw, Vector3.up) * forward;
        }
        Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
        if (body != null && body.isKinematic) { body.position = position; body.rotation = rotation; }
        transform.SetPositionAndRotation(position, rotation);
    }

    static readonly RaycastHit[] groundHits = new RaycastHit[8];
    static int GroundMask => Physics.DefaultRaycastLayers & ~(1 << 2);

    /// <summary>Nearest static surface below <paramref name="origin"/>: traffic never stands on another vehicle.</summary>
    public static bool TryGround(Vector3 origin, Vector3 direction, float length, out RaycastHit ground)
    {
        ground = default;
        int count = Physics.RaycastNonAlloc(origin, direction, groundHits, length, GroundMask, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        bool found = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = groundHits[i];
            if (hit.collider == null || hit.collider.attachedRigidbody != null) continue;
            if (hit.distance >= best || RoadKerb.Is(hit.collider)) continue;
            best = hit.distance;
            ground = hit;
            found = true;
        }
        return found;
    }

    /// <summary>Corrects the path's surveyed height to the road actually under the vehicle, every half second.</summary>
    void ProbeGround(bool now)
    {
        if (!HasRoute) return;
        if (!now && Time.time < nextGroundProbe) return;
        nextGroundProbe = Time.time + .45f + (Seed & 7) * .02f;
        Vector3 point = path.OffsetPoint(s, laneShift);
        if (!TryGround(point + Vector3.up * 6f, Vector3.down, 16f, out RaycastHit hit)) return;
        float wanted = hit.point.y - point.y;
        heightOffset = now ? wanted : Mathf.Lerp(heightOffset, wanted, .6f);
    }

    // ------------------------------------------------------------ route upkeep

    /// <summary>How far ahead the route is planned, metres.</summary>
    const float PlanAheadMeters = 170f;

    void MaintainRoute()
    {
        bool changed = false;
        // Past the curve into the next link: the link behind is done with.
        while (route.Count > 2 && path.LinkCount > 1 && s - Length * .5f > path.LinkStart(1) + .5f)
        {
            route.RemoveAt(0);
            lanes.RemoveAt(0);
            changed = true;
            // Removing link 0 shifts every distance; rebuild before testing again.
            RebuildPath();
        }
        if (RouteLengthAhead() < PlanAheadMeters * .7f && ExtendRoute()) changed = true;
        if (changed) RebuildPath();
    }

    float RouteLengthAhead()
    {
        if (!HasRoute) return 0f;
        return path.Length - s;
    }

    /// <summary>Plans further nodes until the route reaches far enough ahead. Returns true when it grew.</summary>
    bool ExtendRoute()
    {
        bool grew = false;
        float length = 0f;
        for (int i = 0; i + 1 < route.Count; i++)
            length += Vector3.Distance(Graph.GetNodePosition(route[i]), Graph.GetNodePosition(route[i + 1]));
        int guard = 0;
        while ((length < PlanAheadMeters || route.Count < 4) && guard++ < 64)
        {
            int from = route[route.Count - 2], at = route[route.Count - 1];
            int next = ChooseNext(from, at);
            if (next < 0) { routeDeadEnd = true; break; }
            routeDeadEnd = false;
            route.Add(next);
            lanes.Add(PlanLane(route.Count - 2));
            length += Vector3.Distance(Graph.GetNodePosition(at), Graph.GetNodePosition(next));
            grew = true;
        }
        return grew;
    }

    /// <summary>Lane for link <paramref name="link"/> given the lane on the link before it.</summary>
    int PlanLane(int link)
    {
        int from = route[link], to = route[link + 1];
        int count = Mathf.Max(1, Graph.GetLaneCount(from, to));
        int preferred = Mission != null ? Mission.PreferredLane(this, from, to) : -1;
        if (preferred >= 0) return Mathf.Clamp(preferred, 0, count - 1);
        if (link == 0) return Mathf.Clamp(lanes.Count > 0 ? lanes[0] : 0, 0, count - 1);
        int previous = route[link - 1];
        int exit = TrafficLane.ResolveExitLane(Graph, previous, from, to, lanes[link - 1]);
        // Heavy vehicles keep to the kerb lane wherever they come out.
        if (Class == VehicleClass.Bus || Class == VehicleClass.Truck) exit = TrafficLane.CruiseLane(Graph, from, to);
        return Mathf.Clamp(exit, 0, count - 1);
    }

    /// <summary>Re-plans the lanes of every link after the first, from the first link's lane.</summary>
    void ReplanLanes()
    {
        for (int i = 1; i < lanes.Count; i++) lanes[i] = PlanLane(i);
    }

    int ChooseNext(int from, int at)
    {
        if (Mission != null)
        {
            int wanted = Mission.NextNode(this, from, at);
            if (wanted >= 0 && Graph.IsValidNode(wanted)) return wanted;
        }
        int[] next = Graph.nodes[at].nextNodeIndices;
        if (next == null || next.Length == 0) return -1;

        Vector3 inDir = Flat(Graph.GetNodePosition(at) - Graph.GetNodePosition(from)).normalized;
        float total = 0f;
        int candidates = 0;
        for (int i = 0; i < next.Length; i++)
        {
            float w = NextWeight(inDir, from, at, next[i]);
            if (w > 0f) { total += w; candidates++; }
        }
        // A dead end: nobody turns a real car round in the width of the road. It
        // stops at the end (a driveway, the end of the mapped street) and the
        // traffic manager takes it away once nobody is looking.
        if (candidates == 0) return -1;
        double roll = rng.NextDouble() * total;
        for (int i = 0; i < next.Length; i++)
        {
            float w = NextWeight(inDir, from, at, next[i]);
            if (w <= 0f) continue;
            roll -= w;
            if (roll <= 0) return next[i];
        }
        return next[next.Length - 1];
    }

    float NextWeight(Vector3 inDir, int from, int at, int candidate)
    {
        if (candidate == from || candidate == at || !Graph.IsValidNode(candidate)) return 0f;
        Vector3 outDir = Flat(Graph.GetNodePosition(candidate) - Graph.GetNodePosition(at));
        if (outDir.sqrMagnitude < .01f) return 0f;
        outDir.Normalize();
        float straight = Vector3.Dot(inDir, outDir);
        if (straight < -.6f) return 0f; // no hairpins
        // Most traffic carries straight on; bigger roads draw more of it.
        float rank = TrafficRules.RoadRank(Graph.GetSpeedLimitKmh(at, candidate), Graph.GetLaneCount(at, candidate));
        float weight = (.35f + Mathf.Max(0f, straight) * 2.2f) * Mathf.Clamp(rank / 60f, .5f, 2.5f);
        // Through traffic does not drive up a short dead-end stub.
        if (LeadsToDeadEnd(at, candidate)) weight *= .03f;
        return weight;
    }

    /// <summary>
    /// True when the road from <paramref name="at"/> through <paramref name="next"/>
    /// runs into a dead end within a short distance with no junction on the way.
    /// </summary>
    bool LeadsToDeadEnd(int at, int next)
    {
        int previous = at, node = next;
        float travelled = 0f;
        for (int step = 0; step < 8; step++)
        {
            travelled += Flat(Graph.GetNodePosition(node) - Graph.GetNodePosition(previous)).magnitude;
            if (travelled > 220f) return false; // it goes on far enough to count as a road
            int ways = DrivableExits(previous, node, out int onlyWay);
            if (ways == 0) return true;   // the end, or nothing but a hairpin
            if (ways > 1) return false;   // a junction: there is a way through
            previous = node; node = onlyWay;
        }
        return false;
    }

    /// <summary>How many ways on from <paramref name="at"/> a car arriving from <paramref name="from"/> could take without a hairpin.</summary>
    int DrivableExits(int from, int at, out int first)
    {
        first = -1;
        int[] next = Graph.nodes[at].nextNodeIndices;
        if (next == null) return 0;
        Vector3 inDir = Flat(Graph.GetNodePosition(at) - Graph.GetNodePosition(from)).normalized;
        int count = 0;
        foreach (int candidate in next)
        {
            if (candidate == from || candidate == at || !Graph.IsValidNode(candidate)) continue;
            Vector3 outDir = Flat(Graph.GetNodePosition(candidate) - Graph.GetNodePosition(at));
            if (outDir.sqrMagnitude < .01f || Vector3.Dot(inDir, outDir.normalized) < -.6f) continue;
            if (count++ == 0) first = candidate;
        }
        return count;
    }

    /// <summary>Stopped at the end of a road with nowhere to go.</summary>
    public bool AtRoadEnd => begun && routeDeadEnd && speed < .3f && StoppedSeconds > 2f && path.Length - s < 25f;

    /// <summary>Rebuilds the path from the route, keeping the vehicle where it is.</summary>
    void RebuildPath()
    {
        if (Graph == null || route.Count < 2) return;
        Vector3 logical = path.PointCount >= 2 ? path.OffsetPoint(s, laneShift) : transform.position;
        Vector3 measured = path.PointCount >= 2 ? path.OffsetPoint(s, lateral) : transform.position;
        float oldStop = stopS - s;
        path.Build(Graph, topology, route, lanes);
        if (path.PointCount < 2) return;
        float window = path.LinkStart(1) + 10f;
        s = path.Project(logical, window * .5f, window, window, out laneShift);
        if (tier == Tier.Physical) path.Project(measured, s, 6f, 6f, out lateral);
        else lateral = laneShift;
        if (stopReason != StopReason.None) stopS = s + oldStop;
        nextThink = 0f; // see the new road at once
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    void OnDisable()
    {
        if (tier == Tier.Physical) ExitPhysical();
    }
}
