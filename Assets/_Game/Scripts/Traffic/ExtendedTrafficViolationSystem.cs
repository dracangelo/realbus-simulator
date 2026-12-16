using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public class TurnRestrictionDefinition
{
    public string fromNodeId;
    public string viaNodeId;
    public string toNodeId;
}

public enum TrafficViolationType
{
    Speeding,
    IllegalTurn,
    RedLight,
    YellowLight,
    PedestrianConflict,
    JunctionBlocking,
    OffRouteDeviation
}

[System.Serializable]
public class TrafficViolationRecord
{
    public TrafficViolationType type;
    /// <summary>Penalty points: what the debrief, the XP deduction and the reputation cost are worked from.</summary>
    public float penalty;
    public string description;
    /// <summary>Mission time of the violation, in seconds.</summary>
    public float missionSeconds;
    public Vector3 position;
}

/// <summary>
/// Watches the player's driving for every infraction the debrief scores:
/// speeding against the road's limit, banned turns and wrong-way entries,
/// red and amber lights, conflicts with pedestrians on crossings, blocking a
/// junction while stationary, and leaving the route.
///
/// Each violation is recorded once per incident - a speeding episode is one
/// record whose penalty grows with the worst margin, an excursion off route is
/// one record - and each one costs score at once and XP and reputation in the
/// mission result (<see cref="ViolationRules"/>).
/// </summary>
public class ExtendedTrafficViolationSystem : MonoBehaviour
{
    public static ExtendedTrafficViolationSystem Instance { get; private set; }

    [Header("References")]
    public BusController busController;
    public AIRoadGraph roadGraph;

    [Header("Optional authored turn restrictions (AI graph node ids)")]
    public TurnRestrictionDefinition[] turnRestrictions;

    [Header("Thresholds")]
    public float speedingGraceKmh = ViolationRules.SpeedingGraceKmh;
    public float pedestrianConflictDistanceMeters = ViolationRules.PedestrianCollisionThreshold;
    public float offRouteDistanceMeters = ViolationRules.OffRouteMeters;
    public float offRouteDurationSeconds = ViolationRules.OffRouteSeconds;
    [Tooltip("Show a one-line notice when a violation is recorded.")]
    public bool announceViolations = true;

    readonly List<TrafficViolationRecord> violations = new List<TrafficViolationRecord>();
    readonly Dictionary<TrafficViolationType, float> lastViolationTime = new Dictionary<TrafficViolationType, float>();

    // Road the bus is on, from the drawn asphalt.
    readonly Dictionary<long, OSMWay> ways = new Dictionary<long, OSMWay>();
    readonly Dictionary<long, float> wayLimits = new Dictionary<long, float>();
    List<OSMTurnRestriction> restrictions;
    OSMData indexedData;
    long currentWay;
    Vector3 currentWayHeading;
    float nextRoadSample;
    float currentLimitKmh = 50f;

    // Junctions: road nodes where three or more directions meet, with their widest road.
    struct Junction { public Vector3 position; public float halfWidth; }
    readonly Dictionary<Vector2Int, List<Junction>> junctions = new Dictionary<Vector2Int, List<Junction>>();
    const float JunctionCell = 50f;

    // Episodes.
    float overLimitSeconds, underLimitSeconds;
    TrafficViolationRecord speedingRecord;
    float speedingWorstMargin;
    float stationarySeconds;
    bool junctionRecordedThisStop;
    float offRouteTimer;
    bool offRouteRecorded;
    readonly HashSet<SimplePedestrian> conflictedPedestrians = new HashSet<SimplePedestrian>();

    // Body.
    float halfLength = 6f, halfWidth = 1.25f, bodyCentreZ;
    bool bodyMeasured;

    int lastNearestNode = -1;
    int previousNearestNode = -1;

    public IReadOnlyList<TrafficViolationRecord> Violations => violations;
    public int TotalViolationCount => violations.Count;
    /// <summary>Speed limit of the road the bus is on, km/h. The speed limiter and the HUD read this.</summary>
    public float CurrentSpeedLimitKmh => currentLimitKmh;
    /// <summary>OSM restrictions in the loaded map; zero for a city downloaded before they were fetched.</summary>
    public int KnownRestrictionCount => restrictions != null ? restrictions.Count : 0;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void Start()
    {
        if (busController == null)
            busController = FindAnyObjectByType<BusController>();
        if (roadGraph == null || roadGraph.privateLaneCircuit)
            roadGraph = busController != null
                ? AIRoadGraph.ResolveCityGraph(busController.transform.position, 2500f)
                : AIRoadGraph.FindCityGraph();
    }

    void Update()
    {
        if (busController == null)
            return;

        // A depot is built after the city graph exists and adds a private yard
        // circuit. Never let that eight-node loop replace the public road graph.
        if (roadGraph == null || roadGraph.privateLaneCircuit)
            roadGraph = AIRoadGraph.ResolveCityGraph(busController.transform.position, 2500f);

        EnsureMapIndex();
        MeasureBody();
        TrackRoad();

        // Fines are for driving the service, not for moving the bus around the yard before it.
        if (MissionManager.Instance != null && !MissionManager.Instance.routeActive)
        {
            CloseSpeedingEpisode();
            return;
        }

        TrackSpeeding();
        TrackAuthoredTurnRestrictions();
        TrackPedestrianConflicts();
        TrackJunctionBlocking();
        TrackOffRouteDeviation();
    }

    // ── Public API ──────────────────────────────────────────────────────────

    public void RecordSignalViolation(bool redLight)
    {
        if (redLight)
        {
            if (RecordViolation(TrafficViolationType.RedLight, ViolationRules.BasePenalty(TrafficViolationType.RedLight), "Ran a red light (-500 points)"))
                ScoreTracker.Instance?.RecordRedLight();
        }
        else
        {
            float penalty = ViolationRules.BasePenalty(TrafficViolationType.YellowLight);
            if (RecordViolation(TrafficViolationType.YellowLight, penalty, "Crossed the stop line on amber"))
                ScoreTracker.Instance?.ApplyTrafficPenalty(penalty, 1f, 0f);
        }
    }

    public int GetViolationCount(TrafficViolationType type)
    {
        int count = 0;
        for (int i = 0; i < violations.Count; i++)
            if (violations[i].type == type)
                count++;
        return count;
    }

    /// <summary>Total penalty points recorded.</summary>
    public float TotalPenalty
    {
        get { float total = 0f; foreach (var v in violations) total += v.penalty; return total; }
    }

    public void ResetViolationLog()
    {
        violations.Clear();
        lastViolationTime.Clear();
        overLimitSeconds = underLimitSeconds = 0f;
        speedingRecord = null;
        speedingWorstMargin = 0f;
        stationarySeconds = 0f;
        junctionRecordedThisStop = false;
        offRouteTimer = 0f;
        offRouteRecorded = false;
        conflictedPedestrians.Clear();
        lastNearestNode = -1;
        previousNearestNode = -1;
    }

    public string GetViolationSummary()
    {
        if (violations.Count == 0)
            return "No violations";

        return
            $"SPD {GetViolationCount(TrafficViolationType.Speeding)} | " +
            $"TURN {GetViolationCount(TrafficViolationType.IllegalTurn)} | " +
            $"SIG {GetViolationCount(TrafficViolationType.RedLight) + GetViolationCount(TrafficViolationType.YellowLight)} | " +
            $"PED {GetViolationCount(TrafficViolationType.PedestrianConflict)} | " +
            $"JCT {GetViolationCount(TrafficViolationType.JunctionBlocking)} | " +
            $"OFF {GetViolationCount(TrafficViolationType.OffRouteDeviation)}";
    }

    // ── Map ─────────────────────────────────────────────────────────────────

    void EnsureMapIndex()
    {
        var data = OSMLoader.Instance != null ? OSMLoader.Instance.osmData : null;
        if (data == null || data == indexedData || data.ways == null || data.nodeMap == null || GPSManager.Instance == null) return;
        indexedData = data;
        ways.Clear(); wayLimits.Clear(); junctions.Clear();
        restrictions = data.restrictions;

        var neighbours = new Dictionary<long, HashSet<long>>();
        var widest = new Dictionary<long, float>();
        foreach (var way in data.ways)
        {
            if (way == null || !way.IsRoad() || way.nodeRefs == null) continue;
            ways[way.id] = way;
            float half = way.GetRoadWidth() * .5f;
            for (int i = 0; i < way.nodeRefs.Count; i++)
            {
                long node = way.nodeRefs[i];
                if (!neighbours.TryGetValue(node, out var set)) neighbours[node] = set = new HashSet<long>();
                if (i > 0) set.Add(way.nodeRefs[i - 1]);
                if (i < way.nodeRefs.Count - 1) set.Add(way.nodeRefs[i + 1]);
                widest[node] = Mathf.Max(widest.TryGetValue(node, out float w) ? w : 0f, half);
            }
        }
        foreach (var pair in neighbours)
        {
            if (pair.Value.Count < 3 || !data.nodeMap.TryGetValue(pair.Key, out var node)) continue;
            Vector3 position = GPSManager.Instance.GpsToWorld(node.lat, node.lon);
            position.y = 0f;
            var key = JunctionKey(position);
            if (!junctions.TryGetValue(key, out var list)) junctions[key] = list = new List<Junction>();
            list.Add(new Junction { position = position, halfWidth = widest[pair.Key] });
        }
        if (restrictions != null && restrictions.Count > 0)
            Debug.Log($"[TrafficViolation] {restrictions.Count} OSM turn restrictions loaded.");
    }

    static Vector2Int JunctionKey(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x / JunctionCell), Mathf.FloorToInt(p.z / JunctionCell));

    void MeasureBody()
    {
        if (bodyMeasured) return;
        Bounds body = VehicleBodyFrame.LocalVisualBounds(busController.transform);
        halfLength = Mathf.Max(3f, body.extents.z);
        halfWidth = Mathf.Max(1f, body.extents.x);
        bodyCentreZ = body.center.z;
        bodyMeasured = true;
    }

    Vector3 BodyCentre => busController.transform.TransformPoint(new Vector3(0f, 0f, bodyCentreZ));

    float DistanceToBody(Vector3 point)
        => ViolationRules.DistanceToBody(point, BodyCentre, busController.transform.forward, halfWidth, halfLength);

    // ── Road tracking and turns ─────────────────────────────────────────────

    /// <summary>
    /// Finds the street under the front of the bus - the segment it overlaps that
    /// runs closest to its heading, so a crossing street in a junction does not
    /// count - and checks every change of street for a banned turn or a wrong-way entry.
    /// </summary>
    void TrackRoad()
    {
        if (Time.time < nextRoadSample) return;
        nextRoadSample = Time.time + .2f;
        var index = OSMRoadMeshBuilder.Instance != null ? OSMRoadMeshBuilder.Instance.SurfaceIndex : null;
        if (index == null) return;

        Transform bus = busController.transform;
        Vector3 heading = bus.forward; heading.y = 0f;
        if (heading.sqrMagnitude < 1e-4f) return;
        heading.Normalize();
        Vector3 probe = bus.position + heading * Mathf.Max(1f, halfLength * .6f);
        probe.y = 0f;

        RoadSurfaceIndex.Segment best = null;
        float bestScore = float.NegativeInfinity;
        foreach (var segment in index.Around(probe, 20f))
        {
            Vector3 direction = segment.b - segment.a; direction.y = 0f;
            if (direction.sqrMagnitude < .01f) continue;
            Vector3 projected = RoadSpawnResolver.ProjectOnSegment(probe, segment.a, segment.b);
            float reach = segment.halfWidth + .5f;
            float offset = Vector3.Distance(probe, projected);
            if (offset > reach) continue;
            float alignment = Mathf.Abs(Vector3.Dot(direction.normalized, heading));
            if (alignment < .75f) continue;
            // Where two carriageways overlap, the one the bus is already on and the one
            // whose flow it follows win over the opposite carriageway, so overlapping
            // asphalt never reads as driving the wrong way.
            float score = alignment - offset / reach * .1f;
            if (segment.wayId == currentWay) score += .2f;
            if (segment.oneWay != 0)
                score += ViolationRules.IsWrongWay(heading, direction, segment.oneWay) ? -.3f : .1f;
            if (score > bestScore) { bestScore = score; best = segment; }
        }
        if (best == null) return;

        if (best.wayId != currentWay)
        {
            long previous = currentWay;
            Vector3 previousHeading = currentWayHeading;
            currentWay = best.wayId;
            currentWayHeading = heading;
            currentLimitKmh = LimitFor(best.wayId);
            bool driving = busController.currentSpeedKmh > 3f &&
                           (MissionManager.Instance == null || MissionManager.Instance.routeActive);
            if (previous != 0 && driving)
                CheckTurn(previous, best, previousHeading, heading);
        }
        else
        {
            currentWayHeading = heading;
        }
    }

    float LimitFor(long wayId)
    {
        if (wayLimits.TryGetValue(wayId, out float limit)) return limit;
        limit = ways.TryGetValue(wayId, out var way) ? RoadGraph.SpeedLimitKmh(way) : 50f;
        wayLimits[wayId] = limit;
        return limit;
    }

    void CheckTurn(long fromWay, RoadSurfaceIndex.Segment to, Vector3 fromHeading, Vector3 heading)
    {
        Vector3 direction = to.b - to.a;
        if (ViolationRules.IsWrongWay(heading, direction, to.oneWay))
        {
            float penalty = ViolationRules.BasePenalty(TrafficViolationType.IllegalTurn);
            if (RecordViolation(TrafficViolationType.IllegalTurn, penalty, $"Entered {StreetName(to.wayId)} against its one-way flow"))
                ScoreTracker.Instance?.ApplyTrafficPenalty(penalty * .8f, 0f, 3f);
            return;
        }

        if (restrictions == null || restrictions.Count == 0) return;
        long via = SharedNode(fromWay, to.wayId);
        if (via == 0) return;
        var broken = ViolationRules.BrokenRestriction(restrictions, fromWay, via, to.wayId);
        if (broken == null) return;
        float cost = ViolationRules.BasePenalty(TrafficViolationType.IllegalTurn);
        string turn = ViolationRules.TurnName(fromHeading, heading);
        if (RecordViolation(TrafficViolationType.IllegalTurn, cost, $"{ViolationRules.Describe(broken)}: turned {turn} into {StreetName(to.wayId)}"))
            ScoreTracker.Instance?.ApplyTrafficPenalty(cost * .8f, 0f, 3f);
    }

    /// <summary>The node two ways share nearest the bus, or 0.</summary>
    long SharedNode(long a, long b)
    {
        if (!ways.TryGetValue(a, out var wayA) || !ways.TryGetValue(b, out var wayB) || indexedData == null) return 0;
        var nodesA = new HashSet<long>(wayA.nodeRefs);
        long best = 0;
        float bestDistance = 60f * 60f;
        Vector3 bus = busController.transform.position; bus.y = 0f;
        foreach (long node in wayB.nodeRefs)
        {
            if (!nodesA.Contains(node) || !indexedData.nodeMap.TryGetValue(node, out var osm)) continue;
            Vector3 position = GPSManager.Instance.GpsToWorld(osm.lat, osm.lon); position.y = 0f;
            float distance = (position - bus).sqrMagnitude;
            if (distance < bestDistance) { bestDistance = distance; best = node; }
        }
        return best;
    }

    string StreetName(long wayId)
    {
        if (ways.TryGetValue(wayId, out var way) && way.tags != null && way.tags.TryGetValue("name", out var name) && !string.IsNullOrWhiteSpace(name))
            return name;
        return "the street";
    }

    /// <summary>Restrictions authored on the AI graph by node id, kept for hand-built test cities.</summary>
    void TrackAuthoredTurnRestrictions()
    {
        if (roadGraph == null || turnRestrictions == null || turnRestrictions.Length == 0)
            return;

        int nearestNode = roadGraph.GetNearestNodeIndex(busController.transform.position);
        if (!roadGraph.IsValidNode(nearestNode) || nearestNode == lastNearestNode)
            return;

        previousNearestNode = lastNearestNode;
        lastNearestNode = nearestNode;
        if (!roadGraph.IsValidNode(previousNearestNode))
            return;

        string previousId = roadGraph.nodes[previousNearestNode].id;
        string currentId = roadGraph.nodes[lastNearestNode].id;
        foreach (var restriction in turnRestrictions)
        {
            if (restriction == null) continue;
            if ((previousId == restriction.viaNodeId || currentId == restriction.viaNodeId) &&
                previousId == restriction.fromNodeId && currentId == restriction.toNodeId)
            {
                float penalty = ViolationRules.BasePenalty(TrafficViolationType.IllegalTurn);
                if (RecordViolation(TrafficViolationType.IllegalTurn, penalty, $"Illegal turn {restriction.fromNodeId}->{restriction.toNodeId}"))
                    ScoreTracker.Instance?.ApplyTrafficPenalty(penalty * .8f, 0f, 3f);
            }
        }
    }

    // ── Speeding ────────────────────────────────────────────────────────────

    /// <summary>
    /// One record per speeding episode. It opens after a couple of seconds over the
    /// limit, its penalty is topped up as the worst margin grows, and it closes once
    /// the bus has been back under the limit for a few seconds.
    /// </summary>
    void TrackSpeeding()
    {
        float margin = busController.currentSpeedKmh - currentLimitKmh;
        if (margin > speedingGraceKmh)
        {
            overLimitSeconds += Time.deltaTime;
            underLimitSeconds = 0f;
            if (overLimitSeconds < ViolationRules.SpeedingConfirmSeconds) return;
            if (speedingRecord == null)
            {
                speedingWorstMargin = margin;
                float penalty = ViolationRules.SpeedingPenalty(margin);
                speedingRecord = AddRecord(TrafficViolationType.Speeding, penalty, SpeedingText(margin));
                ScoreTracker.Instance?.ApplyTrafficPenalty(penalty * .6f, penalty * .4f, 0f);
                Announce(speedingRecord);
            }
            else if (margin > speedingWorstMargin + 1f)
            {
                float before = speedingRecord.penalty;
                speedingWorstMargin = margin;
                speedingRecord.penalty = Mathf.Max(before, ViolationRules.SpeedingPenalty(margin));
                speedingRecord.description = SpeedingText(margin);
                float extra = speedingRecord.penalty - before;
                if (extra > 0f) ScoreTracker.Instance?.ApplyTrafficPenalty(extra * .6f, extra * .4f, 0f);
            }
        }
        else
        {
            underLimitSeconds += Time.deltaTime;
            if (underLimitSeconds >= ViolationRules.SpeedingEpisodeGapSeconds) CloseSpeedingEpisode();
        }
    }

    void CloseSpeedingEpisode()
    {
        speedingRecord = null;
        speedingWorstMargin = 0f;
        overLimitSeconds = 0f;
    }

    string SpeedingText(float margin)
    {
        var band = ViolationRules.BandFor(margin);
        string severity = band == ViolationRules.SpeedingBand.Dangerous ? "dangerously " : band == ViolationRules.SpeedingBand.Serious ? "well " : string.Empty;
        return $"{currentLimitKmh + margin:F0} km/h in a {currentLimitKmh:F0} zone, {severity}over by {margin:F0}";
    }

    // ── Pedestrians ─────────────────────────────────────────────────────────

    void TrackPedestrianConflicts()
    {
        if (PedestrianSpawner.Instance == null)
            return;
        if (busController.currentSpeedKmh < ViolationRules.PedestrianConflictMinSpeedKmh)
            return;

        var activePedestrians = PedestrianSpawner.Instance.GetActivePedestrians();
        for (int i = 0; i < activePedestrians.Count; i++)
        {
            var pedestrian = activePedestrians[i];
            if (pedestrian == null || !pedestrian.isActiveAndEnabled || !pedestrian.IsInsideCrossingZone)
                continue;
            if (conflictedPedestrians.Contains(pedestrian))
                continue;

            if (DistanceToBody(pedestrian.transform.position) <= pedestrianConflictDistanceMeters)
            {
                conflictedPedestrians.Add(pedestrian);
                float penalty = ViolationRules.BasePenalty(TrafficViolationType.PedestrianConflict);
                if (RecordViolation(TrafficViolationType.PedestrianConflict, penalty,
                        $"Drove within {pedestrianConflictDistanceMeters:0.#} m of a pedestrian on a crossing at {busController.currentSpeedKmh:F0} km/h"))
                    ScoreTracker.Instance?.ApplyTrafficPenalty(penalty, 0f, 4f);
                return;
            }
        }
        // A pedestrian who has finished crossing may be met again on another crossing.
        conflictedPedestrians.RemoveWhere(p => p == null || !p.isActiveAndEnabled || !p.IsInsideCrossingZone);
    }

    // ── Junctions ───────────────────────────────────────────────────────────

    /// <summary>
    /// Stationary with the body inside a junction box for a few seconds: once per stop.
    /// A bus waiting at the stop line is clear of the box; one stopped across the mouth of the
    /// junction, holding up the crossing traffic, is not.
    /// </summary>
    void TrackJunctionBlocking()
    {
        if (busController.currentSpeedKmh >= ViolationRules.StationaryKmh)
        {
            stationarySeconds = 0f;
            junctionRecordedThisStop = false;
            return;
        }
        stationarySeconds += Time.deltaTime;
        if (junctionRecordedThisStop || stationarySeconds < ViolationRules.JunctionBlockingSeconds) return;
        if (!TryJunctionUnderBody(out Junction junction)) return;

        junctionRecordedThisStop = true;
        float penalty = ViolationRules.BasePenalty(TrafficViolationType.JunctionBlocking);
        if (RecordViolation(TrafficViolationType.JunctionBlocking, penalty, "Stopped across a junction, blocking the crossing traffic"))
            ScoreTracker.Instance?.ApplyTrafficPenalty(penalty * .9f, 0f, 2f);
    }

    bool TryJunctionUnderBody(out Junction found)
    {
        found = default;
        Vector3 centre = BodyCentre; centre.y = 0f;
        float reach = halfLength + 15f;
        var lo = JunctionKey(centre - new Vector3(reach, 0f, reach));
        var hi = JunctionKey(centre + new Vector3(reach, 0f, reach));
        for (int x = lo.x; x <= hi.x; x++)
        for (int z = lo.y; z <= hi.y; z++)
        {
            if (!junctions.TryGetValue(new Vector2Int(x, z), out var list)) continue;
            foreach (var junction in list)
            {
                if (DistanceToBody(junction.position) <= ViolationRules.JunctionCoreRadius(junction.halfWidth))
                {
                    found = junction;
                    return true;
                }
            }
        }
        return false;
    }

    // ── Route ───────────────────────────────────────────────────────────────

    /// <summary>One record per excursion: more than 50 m from the route for more than 10 s.</summary>
    void TrackOffRouteDeviation()
    {
        BusRoute route = MissionManager.Instance != null ? MissionManager.Instance.currentRoute : GameState.Instance?.selectedRoute;
        if (route == null)
            return;

        float distance = MissionManager.Instance != null
            ? MissionManager.Instance.GetDistanceToGuidancePath(busController.transform.position)
            : GetDistanceToRoute(route, busController.transform.position);
        if (distance > offRouteDistanceMeters)
        {
            offRouteTimer += Time.deltaTime;
            if (!offRouteRecorded && offRouteTimer >= offRouteDurationSeconds)
            {
                offRouteRecorded = true;
                float penalty = ViolationRules.BasePenalty(TrafficViolationType.OffRouteDeviation);
                if (RecordViolation(TrafficViolationType.OffRouteDeviation, penalty, $"Left the route: {distance:F0} m off for over {offRouteDurationSeconds:F0} s"))
                    ScoreTracker.Instance?.ApplyTrafficPenalty(5f, 5f, 6f);
            }
        }
        else
        {
            offRouteTimer = 0f;
            offRouteRecorded = false;
        }
    }

    float GetDistanceToRoute(BusRoute route, Vector3 worldPosition)
    {
        float best = float.MaxValue;

        if (route.geometryLatLonFlat != null && route.geometryLatLonFlat.Length >= 4 && CoordinateConverter.Instance != null)
        {
            int pointCount = route.geometryLatLonFlat.Length / 2;
            Vector3 previous = CoordinateConverter.Instance.GeoToWorldPosition(route.geometryLatLonFlat[0], route.geometryLatLonFlat[1]);

            for (int i = 1; i < pointCount; i++)
            {
                Vector3 current = CoordinateConverter.Instance.GeoToWorldPosition(route.geometryLatLonFlat[i * 2], route.geometryLatLonFlat[i * 2 + 1]);
                Vector3 projected = ClosestPointOnSegment(worldPosition, previous, current);
                best = Mathf.Min(best, Vector3.Distance(worldPosition, projected));
                previous = current;
            }
        }
        else if (route.stops != null && route.stops.Length > 1 && GPSManager.Instance != null)
        {
            Vector3 previous = GPSManager.Instance.GpsToWorld(route.stops[0].latitude, route.stops[0].longitude);
            for (int i = 1; i < route.stops.Length; i++)
            {
                Vector3 current = GPSManager.Instance.GpsToWorld(route.stops[i].latitude, route.stops[i].longitude);
                Vector3 projected = ClosestPointOnSegment(worldPosition, previous, current);
                best = Mathf.Min(best, Vector3.Distance(worldPosition, projected));
                previous = current;
            }
        }

        return best < float.MaxValue ? best : 0f;
    }

    Vector3 ClosestPointOnSegment(Vector3 point, Vector3 start, Vector3 end)
    {
        Vector3 segment = end - start;
        float t = Vector3.Dot(point - start, segment) / Mathf.Max(0.0001f, Vector3.Dot(segment, segment));
        return start + segment * Mathf.Clamp01(t);
    }

    // ── Recording ───────────────────────────────────────────────────────────

    /// <summary>Records a violation unless the same type was just recorded. True when recorded.</summary>
    bool RecordViolation(TrafficViolationType type, float penalty, string description)
    {
        if (IsOnCooldown(type))
            return false;
        var record = AddRecord(type, penalty, description);
        Announce(record);
        return true;
    }

    TrafficViolationRecord AddRecord(TrafficViolationType type, float penalty, string description)
    {
        var record = new TrafficViolationRecord
        {
            type = type,
            penalty = penalty,
            description = description,
            missionSeconds = MissionManager.Instance != null ? MissionManager.Instance.ElapsedSeconds : Time.time,
            position = busController != null ? busController.transform.position : Vector3.zero
        };
        violations.Add(record);
        lastViolationTime[type] = Time.time;
        Debug.Log($"[TrafficViolation] {ViolationRules.Label(type)}: {description}");
        return record;
    }

    void Announce(TrafficViolationRecord record)
    {
        if (!announceViolations || record == null || !Application.isPlaying) return;
        SubtitleManager.EnsureExists().Show(ViolationRules.Label(record.type), record.description, 3f);
    }

    bool IsOnCooldown(TrafficViolationType type)
    {
        if (!lastViolationTime.TryGetValue(type, out float lastTime))
            return false;

        float cooldown = type == TrafficViolationType.Speeding ? 2f : 4f;
        return Time.time - lastTime < cooldown;
    }
}
