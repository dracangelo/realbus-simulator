using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Route planning on the OSM <see cref="RoadGraph"/>, shared by the runtime route
/// importer (<see cref="RoadRoutePathBuilder"/>) and the editor route generator,
/// so both turn the same stops into the same road path.
///
/// <list type="bullet">
/// <item><b>Snapping.</b> A stop is projected onto the nearest directed road
/// segment. On a one-way road it travels with the road. On a two-way road the side
/// of the road it was mapped on says which way the bus is going (kerbside depends
/// on the country's driving side); a stop on the centreline is left open.</item>
/// <item><b>Legs.</b> The bus leaves each stop in its direction of travel and
/// arrives at the next from behind it, along legal (directed) edges. Of the
/// candidate paths the shortest wins, with U-turns heavily penalised. A stop
/// with no known direction inherits the direction the bus arrived in.</item>
/// <item><b>Corridors.</b> Clustered stops are split by direction of travel,
/// de-duplicated (OSM often maps a platform and a stop position for one stop),
/// ordered along the corridor, and chunked when there are too many for one route.</item>
/// <item><b>Difficulty.</b> One classifier: urban dense 4, suburban 3, highway 2,
/// one harder for a hilly route.</item>
/// </list>
/// </summary>
public static class RouteCorridorPlanner
{
    /// <summary>A stop closer than this to the centreline does not reveal its side of the road.</summary>
    public const float SideConfidenceMeters = 1.5f;
    /// <summary>Path cost added per reversal, in metres. Buses do not make U-turns in traffic.</summary>
    public const float UTurnPenaltyMeters = 600f;
    /// <summary>Roads at or above this speed limit count as highway for difficulty.</summary>
    public const float HighwaySpeedKmh = 70f;

    public struct StopSnap
    {
        /// <summary>Projected point on the road centreline.</summary>
        public Vector3 point;
        /// <summary>Directed edge a→b the stop lies on.</summary>
        public int a, b;
        /// <summary>Position along the edge: 0 at a, 1 at b.</summary>
        public float t;
        /// <summary>Distance from the mapped stop to the centreline.</summary>
        public float distance;
        /// <summary>+1 travels a→b, -1 travels b→a, 0 unknown.</summary>
        public int direction;
    }

    public sealed class RoutePath
    {
        public readonly List<Vector3> points = new();
        /// <summary>Graph nodes passed, in order (for road-type queries).</summary>
        public readonly List<int> nodes = new();
        public float lengthMeters;
        /// <summary>Index of the first leg (stop i → i+1) that could not be routed, or -1.</summary>
        public int failedLeg = -1;
        public int uTurns;
    }

    // ── Snapping ────────────────────────────────────────────────────────

    public static bool HasEdge(RoadGraph graph, int from, int to)
    {
        foreach (var edge in graph.nodes[from].edges) if (edge.to == to) return true;
        return false;
    }

    /// <param name="drivesOnLeft">Driving side, or null to leave two-way stops undirected.</param>
    public static bool TrySnap(RoadGraph graph, Vector3 stopWorld, float maxSnapDistance, bool? drivesOnLeft, out StopSnap snap)
    {
        snap = default;
        if (graph == null ||
            !graph.TryProjectToNearestSegment(stopWorld, out Vector3 projected, out int a, out int b, out float distance) ||
            distance > maxSnapDistance)
            return false;

        Vector3 delta = graph.nodes[b].world - graph.nodes[a].world;
        snap.point = projected;
        snap.a = a;
        snap.b = b;
        snap.distance = distance;
        snap.t = Mathf.Clamp01(Vector3.Dot(projected - graph.nodes[a].world, delta) / Mathf.Max(0.0001f, delta.sqrMagnitude));
        if (!HasEdge(graph, b, a)) snap.direction = 1;
        else if (drivesOnLeft.HasValue) snap.direction = InferDirection(stopWorld - projected, delta, drivesOnLeft.Value);
        return true;
    }

    /// <summary>
    /// +1 when a stop offset <paramref name="lateral"/> from the centreline is on the
    /// kerb side for travel along <paramref name="segment"/>, -1 when it is on the
    /// other side, 0 when it is too close to the centreline to tell.
    /// </summary>
    public static int InferDirection(Vector3 lateral, Vector3 segment, bool drivesOnLeft)
    {
        lateral.y = 0f;
        if (lateral.magnitude < SideConfidenceMeters) return 0;
        Vector3 kerb = TrafficLane.KerbDirection(segment, drivesOnLeft);
        if (kerb.sqrMagnitude < 0.5f) return 0;
        return Vector3.Dot(lateral, kerb) >= 0f ? 1 : -1;
    }

    /// <summary>World-space direction of travel at a stop (zero when unknown).</summary>
    public static Vector3 TravelDirection(RoadGraph graph, StopSnap snap)
    {
        if (snap.direction == 0) return Vector3.zero;
        Vector3 delta = graph.nodes[snap.b].world - graph.nodes[snap.a].world;
        delta.y = 0f;
        return delta.sqrMagnitude < 1e-6f ? Vector3.zero : delta.normalized * snap.direction;
    }

    // ── Legs and paths ──────────────────────────────────────────────────

    static readonly List<int> exitBuffer = new(2), entryBuffer = new(2);

    static void Exits(RoadGraph graph, StopSnap s, List<int> result)
    {
        result.Clear();
        bool atA = s.t <= 0.0001f, atB = s.t >= 0.9999f;
        if (s.direction > 0) { result.Add(s.b); if (atA) result.Add(s.a); }
        else if (s.direction < 0) { result.Add(s.a); if (atB) result.Add(s.b); }
        else if (HasEdge(graph, s.b, s.a)) { result.Add(s.a); result.Add(s.b); }
        else { result.Add(s.b); if (atA) result.Add(s.a); }
    }

    static void Entries(RoadGraph graph, StopSnap s, List<int> result)
    {
        result.Clear();
        bool atA = s.t <= 0.0001f, atB = s.t >= 0.9999f;
        if (s.direction > 0) { result.Add(s.a); if (atB) result.Add(s.b); }
        else if (s.direction < 0) { result.Add(s.b); if (atA) result.Add(s.a); }
        else if (HasEdge(graph, s.b, s.a)) { result.Add(s.a); result.Add(s.b); }
        else { result.Add(s.a); if (atB) result.Add(s.b); }
    }

    /// <summary>
    /// Whether the bus can drive straight from one stop to the next along the
    /// segment they share, and in which direction (in <paramref name="from"/>'s
    /// orientation: +1 toward its b).
    /// </summary>
    static bool DirectAllowed(RoadGraph graph, StopSnap from, StopSnap to, out int moveDirection)
    {
        moveDirection = 0;
        float toT;
        int toDirection;
        if (to.a == from.a && to.b == from.b) { toT = to.t; toDirection = to.direction; }
        else if (to.a == from.b && to.b == from.a) { toT = 1f - to.t; toDirection = -to.direction; }
        else return false;

        float move = toT - from.t;
        if (Mathf.Abs(move) < 1e-5f) return true;
        moveDirection = move > 0f ? 1 : -1;
        if (moveDirection < 0 && !HasEdge(graph, from.b, from.a)) return false;
        if (from.direction != 0 && from.direction != moveDirection) return false;
        if (toDirection != 0 && toDirection != moveDirection) return false;
        return true;
    }

    /// <summary>
    /// Routes one leg. <paramref name="arrivalDirection"/> is the direction the bus is
    /// travelling at <paramref name="to"/>, in <paramref name="to"/>'s orientation
    /// (0 when it arrives on a node and so could leave either way).
    /// </summary>
    public static bool TryRouteLeg(RoadGraph graph, StopSnap from, StopSnap to,
        out List<Vector3> points, out List<int> nodes, out int arrivalDirection)
    {
        points = null;
        nodes = null;
        arrivalDirection = 0;
        if (graph == null) return false;
        float bestCost = float.MaxValue;

        if (DirectAllowed(graph, from, to, out int move))
        {
            points = new List<Vector3> { from.point, to.point };
            nodes = new List<int>();
            bestCost = Vector3.Distance(from.point, to.point);
            arrivalDirection = to.a == from.a ? move : -move;
        }

        Exits(graph, from, exitBuffer);
        Entries(graph, to, entryBuffer);
        foreach (int exit in exitBuffer)
        foreach (int entry in entryBuffer)
        {
            List<int> path = graph.FindPathAStar(exit, entry);
            if (path.Count == 0) continue;
            var candidate = new List<Vector3>(path.Count + 2) { from.point };
            foreach (int node in path) candidate.Add(graph.nodes[node].world);
            candidate.Add(to.point);
            float cost = PolylineLength(candidate) + UTurnPenaltyMeters * CountReversals(candidate);
            if (cost >= bestCost) continue;
            bestCost = cost;
            points = candidate;
            nodes = path;
            bool onNode = to.t <= 0.0001f || to.t >= 0.9999f;
            arrivalDirection = onNode ? 0 : entry == to.a ? 1 : -1;
        }
        return points != null;
    }

    public static bool TryBuildPath(RoadGraph graph, IList<StopSnap> stops, out RoutePath path)
    {
        path = new RoutePath();
        if (graph == null || stops == null || stops.Count < 2) return false;

        StopSnap from = stops[0];
        for (int i = 1; i < stops.Count; i++)
        {
            StopSnap to = stops[i];
            if (!TryRouteLeg(graph, from, to, out var legPoints, out var legNodes, out int arrival))
            {
                path.failedLeg = i - 1;
                return false;
            }
            foreach (var point in legPoints)
                if (path.points.Count == 0 || (path.points[path.points.Count - 1] - point).sqrMagnitude > 0.0001f)
                    path.points.Add(point);
            foreach (int node in legNodes)
                if (path.nodes.Count == 0 || path.nodes[path.nodes.Count - 1] != node)
                    path.nodes.Add(node);
            // Without a mapped direction, the bus leaves a stop the way it arrived.
            from = to;
            if (from.direction == 0) from.direction = arrival;
        }

        path.lengthMeters = PolylineLength(path.points);
        path.uTurns = CountReversals(path.points);
        return path.points.Count >= 2;
    }

    public static float PolylineLength(IList<Vector3> points)
    {
        float length = 0f;
        for (int i = 1; i < points.Count; i++) length += Vector3.Distance(points[i - 1], points[i]);
        return length;
    }

    /// <summary>Number of places a polyline doubles back on itself (U-turns).</summary>
    public static int CountReversals(IList<Vector3> points)
    {
        int reversals = 0;
        Vector3 previous = Vector3.zero;
        bool hasPrevious = false;
        for (int i = 1; i < points.Count; i++)
        {
            Vector3 segment = points[i] - points[i - 1];
            segment.y = 0f;
            if (segment.sqrMagnitude < 0.25f) continue; // ignore sub-half-metre joins
            segment.Normalize();
            if (hasPrevious && Vector3.Dot(previous, segment) < -0.9f) reversals++;
            previous = segment;
            hasPrevious = true;
        }
        return reversals;
    }

    // ── Corridors ───────────────────────────────────────────────────────

    /// <summary>Single-linkage clusters: stops chained within <paramref name="radius"/> of each other.</summary>
    public static List<List<int>> ClusterByRadius(IList<Vector3> points, float radius)
    {
        var clusters = new List<List<int>>();
        float r2 = radius * radius;
        var visited = new bool[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            if (visited[i]) continue;
            visited[i] = true;
            var cluster = new List<int> { i };
            for (int q = 0; q < cluster.Count; q++)
            {
                Vector3 p = points[cluster[q]];
                for (int j = 0; j < points.Count; j++)
                {
                    if (visited[j] || (points[j] - p).sqrMagnitude > r2) continue;
                    visited[j] = true;
                    cluster.Add(j);
                }
            }
            clusters.Add(cluster);
        }
        return clusters;
    }

    /// <summary>Principal horizontal axis of a set of stops (the corridor's main direction).</summary>
    public static Vector3 PrincipalAxis(IList<Vector3> points, IList<int> members)
    {
        if (members.Count < 2) return Vector3.forward;
        Vector3 mean = Vector3.zero;
        foreach (int m in members) mean += points[m];
        mean /= members.Count;
        float xx = 0f, xz = 0f, zz = 0f;
        foreach (int m in members)
        {
            Vector3 d = points[m] - mean;
            xx += d.x * d.x; xz += d.x * d.z; zz += d.z * d.z;
        }
        float angle = 0.5f * Mathf.Atan2(2f * xz, xx - zz);
        return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
    }

    /// <summary>
    /// Splits a corridor's stops by direction of travel along <paramref name="axis"/>.
    /// Stops of unknown direction serve both directions.
    /// </summary>
    public static void SplitByTravelDirection(IList<Vector3> travel, IList<int> members, Vector3 axis,
        List<int> along, List<int> against)
    {
        along.Clear();
        against.Clear();
        foreach (int m in members)
        {
            float d = Vector3.Dot(travel[m], axis);
            if (travel[m].sqrMagnitude < 1e-6f) { along.Add(m); against.Add(m); }
            else if (d >= 0f) along.Add(m);
            else against.Add(m);
        }
    }

    /// <summary>
    /// Drops near-duplicate stops (within <paramref name="mergeMeters"/>), keeping the
    /// one whose direction of travel is known.
    /// </summary>
    public static List<int> Deduplicate(IList<Vector3> points, IList<Vector3> travel, IList<int> members, float mergeMeters)
    {
        var ordered = new List<int>(members);
        // Directed stops first, so they win over an undirected duplicate.
        ordered.Sort((x, y) => (travel[y].sqrMagnitude > 1e-6f).CompareTo(travel[x].sqrMagnitude > 1e-6f));
        var kept = new List<int>();
        float m2 = mergeMeters * mergeMeters;
        foreach (int candidate in ordered)
        {
            bool duplicate = false;
            foreach (int k in kept)
                if ((points[k] - points[candidate]).sqrMagnitude <= m2) { duplicate = true; break; }
            if (!duplicate) kept.Add(candidate);
        }
        return kept;
    }

    /// <summary>
    /// Orders one direction of a corridor: start at the stop furthest back along
    /// <paramref name="axis"/>, then repeatedly take the nearest remaining stop.
    /// A stop behind the current one (against its travel, or against the axis
    /// when its travel is unknown) costs three times its distance, so the route
    /// runs along the corridor instead of zig-zagging.
    /// </summary>
    public static List<int> OrderCorridor(IList<Vector3> points, IList<Vector3> travel, IList<int> members, Vector3 axis)
    {
        var remaining = new List<int>(members);
        var ordered = new List<int>(members.Count);
        if (remaining.Count == 0) return ordered;

        int start = 0;
        for (int i = 1; i < remaining.Count; i++)
            if (Vector3.Dot(points[remaining[i]], axis) < Vector3.Dot(points[remaining[start]], axis)) start = i;
        int current = remaining[start];
        remaining.RemoveAt(start);
        ordered.Add(current);

        while (remaining.Count > 0)
        {
            Vector3 heading = travel[current].sqrMagnitude > 1e-6f ? travel[current] : axis;
            int best = 0;
            float bestCost = float.MaxValue;
            for (int i = 0; i < remaining.Count; i++)
            {
                Vector3 step = points[remaining[i]] - points[current];
                float cost = step.magnitude * (Vector3.Dot(step, heading) < 0f ? 3f : 1f);
                if (cost < bestCost) { bestCost = cost; best = i; }
            }
            current = remaining[best];
            remaining.RemoveAt(best);
            ordered.Add(current);
        }
        return ordered;
    }

    /// <summary>Splits an ordered corridor into near-equal consecutive routes of at most <paramref name="maxStops"/>.</summary>
    public static List<List<int>> ChunkCorridor(List<int> ordered, int maxStops)
    {
        var chunks = new List<List<int>>();
        if (ordered == null || ordered.Count == 0) return chunks;
        int max = Mathf.Max(2, maxStops);
        int parts = Mathf.CeilToInt(ordered.Count / (float)max);
        int size = Mathf.CeilToInt(ordered.Count / (float)parts);
        for (int start = 0; start < ordered.Count; start += size)
            chunks.Add(ordered.GetRange(start, Mathf.Min(size, ordered.Count - start)));
        return chunks;
    }

    // ── Difficulty ──────────────────────────────────────────────────────

    /// <summary>
    /// Share of the path (by length) on high-speed roads: motorway, trunk, or a
    /// limit of at least <see cref="HighwaySpeedKmh"/>. -1 when unknown.
    /// </summary>
    public static float HighSpeedFraction(RoadGraph graph, IList<int> nodes)
    {
        if (graph == null || nodes == null || nodes.Count < 2) return -1f;
        float total = 0f, fast = 0f;
        for (int i = 1; i < nodes.Count; i++)
        {
            RoadGraph.Edge edge = FindEdge(graph, nodes[i - 1], nodes[i]);
            if (edge == null) continue;
            float length = Vector3.Distance(graph.nodes[nodes[i - 1]].world, graph.nodes[nodes[i]].world);
            total += length;
            if (edge.roadType == RoadGraph.RoadType.Motorway || edge.roadType == RoadGraph.RoadType.Trunk ||
                edge.speedLimitKmh >= HighwaySpeedKmh)
                fast += length;
        }
        return total > 0f ? fast / total : -1f;
    }

    static RoadGraph.Edge FindEdge(RoadGraph graph, int from, int to)
    {
        foreach (var edge in graph.nodes[from].edges) if (edge.to == to) return edge;
        return null;
    }

    /// <summary>
    /// Route difficulty (section 3.7A): highway 2, suburban 3, urban dense 4, and
    /// one step harder (up to 5) for a hilly route.
    /// </summary>
    /// <param name="highSpeedFraction">From <see cref="HighSpeedFraction"/>; negative when the roads are unknown, in which case stop spacing decides.</param>
    /// <param name="hilliness">0..1, RMS grade where 1 = 10%.</param>
    public static int ClassifyDifficulty(float lengthKm, int stopCount, float highSpeedFraction, float hilliness)
    {
        float gapKm = stopCount > 1 ? lengthKm / (stopCount - 1) : lengthKm;
        bool roadsKnown = highSpeedFraction >= 0f;

        int difficulty;
        if (roadsKnown ? highSpeedFraction >= 0.5f : gapKm > 1.5f && lengthKm > 12f)
            difficulty = 2; // highway / express
        else if (gapKm < 0.4f || (roadsKnown && highSpeedFraction < 0.05f && gapKm < 0.6f))
            difficulty = 4; // urban dense: close stops on slow streets
        else
            difficulty = 3; // suburban

        if (hilliness > 0.5f) difficulty = Mathf.Min(5, difficulty + 1);
        return difficulty;
    }
}
