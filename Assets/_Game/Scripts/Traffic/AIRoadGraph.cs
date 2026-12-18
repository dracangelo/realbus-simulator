using UnityEngine;
using System.Collections.Generic;

public class AIRoadGraph : MonoBehaviour
{
    [System.Serializable]
    public class RoadNode
    {
        public string id = "N0";
        public Transform point;
        public int laneCount = 2;
        public float laneWidth = 3.3f;
        public float speedLimitKmh = 40f;
        public TrafficLight trafficLight;
        public int[] nextNodeIndices;
        public int[] outgoingLaneCounts;
        public float[] outgoingLaneWidths;
        public bool[] outgoingOneWays;
        /// <summary>True for a two-way link that is only one lane wide in total, so
        /// both directions share the same centred lane instead of each taking half
        /// a lane they do not have.</summary>
        public bool[] outgoingSharedLanes;
        /// <summary>Per-link speed limit. A node can join a motorway to a residential
        /// street; storing one node-wide value let a car carry the motorway limit
        /// onto the slow road after the turn.</summary>
        public float[] outgoingSpeedLimits;
        /// <summary>Signal controlling this directed link as it approaches its end.
        /// Signals are bound per approach where the scene provides them; the
        /// node-level <see cref="trafficLight"/> remains the fallback for scenes
        /// that only author one signal per junction.</summary>
        public TrafficLight[] outgoingTrafficLights;
    }

    [Header("Road Graph")]
    public RoadNode[] nodes;
    [Tooltip("True for a graph that serves one private circuit (a depot yard). Its own vehicles drive it, so the city traffic pool and the scene bootstrap must never bind it as the city graph - it is nearest the player exactly when the player is at that depot.")]
    public bool privateLaneCircuit;
    [Tooltip("Which side of a two-way road this graph's traffic keeps to. Synced from the active city's country when the graph is bound; defaulted to left because the shipped scene opens in Kenya.")]
    public bool drivesOnLeft = true;

    [Tooltip("Runtime floor for lane spacing. TrafficManager raises this to the widest traffic model it actually spawns, so a bus or wide car never hangs over the centre line or the pavement.")]
    [SerializeField] float minimumLaneWidth = MinLaneWidth;

    public int NodeCount => nodes != null ? nodes.Length : 0;

    /// <summary>The lane spacing currently enforced, including the model-fit floor.</summary>
    public float MinimumLaneWidth => Mathf.Max(MinLaneWidth, minimumLaneWidth);

    /// <summary>
    /// Raises lane spacing so the widest spawned vehicle fits inside one lane.
    /// Existing graph widths are only ever increased: narrowing a road again after
    /// the player has driven it would make the traffic jump sideways.
    /// </summary>
    public void SetMinimumLaneWidth(float width)
    {
        float clamped = Mathf.Clamp(width, MinLaneWidth, 6f);
        if (clamped <= MinimumLaneWidth)
            return;

        minimumLaneWidth = clamped;
        if (nodes == null)
            return;

        for (int i = 0; i < nodes.Length; i++)
        {
            RoadNode node = nodes[i];
            if (node == null) continue;
            if (node.laneWidth < clamped)
                node.laneWidth = clamped;

            // Per-link widths are what the graph actually reads for this directed
            // edge. Raising only the node fallback left narrow links narrow, so a
            // wide imported car still hung over the centre line on those roads.
            if (node.outgoingLaneWidths == null) continue;
            for (int link = 0; link < node.outgoingLaneWidths.Length; link++)
            {
                if (node.outgoingLaneWidths[link] < clamped)
                    node.outgoingLaneWidths[link] = clamped;
            }
        }
    }

    /// <summary>
    /// The side of the road traffic should use, resolved from the active city rather
    /// than only CityManager.activeCountry: the selected city and the selected country
    /// can disagree (the menu stores both), and ResolveCountry prefers the city.
    /// </summary>
    public static bool ResolveDrivesOnLeft()
    {
        var country = RoadSpawnResolver.ResolveCountry();
        if (country != null) return country.DrivesOnLeft;
        var manager = CityManager.Instance;
        if (manager != null && manager.activeCountry != null) return manager.activeCountry.DrivesOnLeft;
        return true;
    }

    /// <summary>
    /// Call when this graph is bound to a city, so the side is fixed before a
    /// vehicle is placed. Returns true when the side actually changed, which
    /// lets a live traffic pool re-seat its vehicles instead of leaving them
    /// on the opposite carriageway after a late city selection.
    /// </summary>
    public bool SyncDrivingSide()
    {
        bool resolved = ResolveDrivesOnLeft();
        if (resolved == drivesOnLeft) return false;
        drivesOnLeft = resolved;
        return true;
    }

    /// <summary>
    /// The largest public city graph in the scene. Depot yards create their own
    /// tiny <see cref="privateLaneCircuit"/> graph, so an arbitrary
    /// FindAnyObjectByType&lt;AIRoadGraph&gt; can return an eight-node yard loop while
    /// the player is standing at the depot. Every consumer that needs the city
    /// network should start here instead.
    /// </summary>
    /// <summary>
    /// True when the links carry their own lane counts. A graph baked into a scene
    /// before lanes were stored per direction has none: every link then falls back
    /// to the node's whole-road lane count on each side and reads as two-way, so a
    /// street drawn with one lane a side is driven as if it had two, and the
    /// asphalt rail drags every car in the outer lane sideways. Such a graph is
    /// rebuilt from the city's road data instead of being reused.
    /// </summary>
    public bool HasLinkLaneData => LinkLaneDataComplete(nodes);

    public static bool LinkLaneDataComplete(RoadNode[] graphNodes)
    {
        if (graphNodes == null) return false;
        int links = 0, described = 0;
        for (int i = 0; i < graphNodes.Length; i++)
        {
            var node = graphNodes[i];
            if (node == null || node.nextNodeIndices == null || node.nextNodeIndices.Length == 0) continue;
            links++;
            if (node.outgoingLaneCounts != null && node.outgoingLaneCounts.Length == node.nextNodeIndices.Length)
                described++;
        }
        return links > 0 && described >= links * .95f;
    }

    public static AIRoadGraph FindCityGraph()
    {
        AIRoadGraph best = null;
        int bestNodes = 0;
        var graphs = Object.FindObjectsByType<AIRoadGraph>(FindObjectsInactive.Exclude);
        for (int i = 0; i < graphs.Length; i++)
        {
            AIRoadGraph graph = graphs[i];
            if (graph == null || graph.privateLaneCircuit || graph.NodeCount <= bestNodes)
                continue;
            best = graph;
            bestNodes = graph.NodeCount;
        }
        return best;
    }

    /// <summary>
    /// The public city graph whose road network is nearest to <paramref name="worldPoint"/>.
    /// Returns null when every public graph is farther away than
    /// <paramref name="maxDistanceMeters"/>, which lets callers decide whether a
    /// city spawn or route start is actually on a known road.
    /// </summary>
    public static AIRoadGraph FindCityGraphNear(Vector3 worldPoint, float maxDistanceMeters = 2500f)
    {
        AIRoadGraph best = null;
        float bestDistance = Mathf.Max(0f, maxDistanceMeters);
        var graphs = Object.FindObjectsByType<AIRoadGraph>(FindObjectsInactive.Exclude);
        for (int i = 0; i < graphs.Length; i++)
        {
            AIRoadGraph graph = graphs[i];
            if (graph == null || graph.privateLaneCircuit || graph.NodeCount == 0)
                continue;

            int nearest = graph.GetNearestNodeIndex(worldPoint);
            if (!graph.IsValidNode(nearest))
                continue;

            float distance = Vector3.Distance(worldPoint, graph.GetNodePosition(nearest));
            if (distance <= bestDistance)
            {
                best = graph;
                bestDistance = distance;
            }
        }
        return best;
    }

    /// <summary>Nearest public city graph, falling back to the largest city graph.</summary>
    public static AIRoadGraph ResolveCityGraph(Vector3 worldPoint, float maxDistanceMeters = 2500f)
    {
        return FindCityGraphNear(worldPoint, maxDistanceMeters) ?? FindCityGraph();
    }

    public bool IsValidNode(int index)
    {
        return nodes != null && index >= 0 && index < nodes.Length && nodes[index] != null && nodes[index].point != null;
    }

    public Vector3 GetNodePosition(int index)
    {
        return IsValidNode(index) ? nodes[index].point.position : Vector3.zero;
    }

    public float GetSpeedLimitKmh(int index)
    {
        if (!IsValidNode(index)) return 30f;
        return Mathf.Max(10f, nodes[index].speedLimitKmh);
    }

    /// <summary>
    /// Speed limit of one directed link. Falls back to the source node's value
    /// when the graph was authored before per-link limits existed.
    /// </summary>
    public float GetSpeedLimitKmh(int fromNode, int toNode)
    {
        if (!IsValidNode(fromNode)) return 30f;
        RoadNode node = nodes[fromNode];
        int link = FindLinkIndex(node, toNode);
        if (link >= 0 && node.outgoingSpeedLimits != null && link < node.outgoingSpeedLimits.Length)
            return Mathf.Max(10f, node.outgoingSpeedLimits[link]);
        return GetSpeedLimitKmh(fromNode);
    }

    public bool IsRedSignal(int index)
    {
        if (!IsValidNode(index)) return false;
        var tl = nodes[index].trafficLight;
        return tl != null && tl.IsRed();
    }

    /// <summary>
    /// The signal a vehicle on this directed link must obey as it reaches the
    /// junction. Per-approach binding wins; the destination node's signal is the
    /// fallback for a single-signal junction.
    /// </summary>
    public TrafficLight GetTrafficLight(int fromNode, int toNode)
    {
        if (IsValidNode(fromNode))
        {
            RoadNode node = nodes[fromNode];
            int link = FindLinkIndex(node, toNode);
            if (link >= 0 && node.outgoingTrafficLights != null &&
                link < node.outgoingTrafficLights.Length && node.outgoingTrafficLights[link] != null)
                return node.outgoingTrafficLights[link];
        }
        return IsValidNode(toNode) ? nodes[toNode].trafficLight : null;
    }

    public bool IsRedSignal(int fromNode, int toNode)
    {
        var tl = GetTrafficLight(fromNode, toNode);
        return tl != null && tl.IsRed();
    }

    /// <summary>
    /// Binds a scene signal to the approach whose direction it faces. A junction
    /// with one signal keeps the node-wide fallback so every approach still stops;
    /// a junction with several signals gets an independent phase per approach.
    /// </summary>
    public bool TryBindTrafficSignal(TrafficLight signal, float maxDistanceMeters = 25f)
    {
        if (signal == null || nodes == null || nodes.Length == 0) return false;

        int nodeIndex = GetNearestNodeIndex(signal.transform.position);
        if (!IsValidNode(nodeIndex)) return false;
        if (Vector3.Distance(GetNodePosition(nodeIndex), signal.transform.position) >
            Mathf.Max(1f, maxDistanceMeters)) return false;

        return BindTrafficSignalToNode(signal, nodeIndex);
    }

    public bool BindTrafficSignalToNode(TrafficLight signal, int nodeIndex)
    {
        if (signal == null || !IsValidNode(nodeIndex)) return false;

        Vector3 nodePosition = GetNodePosition(nodeIndex);
        Vector3 toSignal = signal.transform.position - nodePosition;
        toSignal.y = 0f;

        // Find every directed link that enters this junction. The signal is on
        // the stop-line side of the junction, so the approach it belongs to has
        // the strongest dot product with the vector from the junction to the signal.
        int bestSource = -1;
        int bestLink = -1;
        float bestDot = -2f;
        for (int source = 0; source < nodes.Length; source++)
        {
            if (source == nodeIndex || !IsValidNode(source)) continue;
            RoadNode candidate = nodes[source];
            int link = FindLinkIndex(candidate, nodeIndex);
            if (link < 0) continue;
            if (candidate.outgoingTrafficLights != null &&
                link < candidate.outgoingTrafficLights.Length &&
                candidate.outgoingTrafficLights[link] != null) continue;

            Vector3 approach = GetNodePosition(source) - nodePosition;
            approach.y = 0f;
            float dot = toSignal.sqrMagnitude > .0001f && approach.sqrMagnitude > .0001f
                ? Vector3.Dot(toSignal.normalized, approach.normalized)
                : 1f;
            if (dot > bestDot)
            {
                bestDot = dot;
                bestSource = source;
                bestLink = link;
            }
        }

        if (bestSource >= 0)
        {
            RoadNode sourceNode = nodes[bestSource];
            EnsureSignalArray(sourceNode);
            sourceNode.outgoingTrafficLights[bestLink] = signal;
        }

        // Keep a junction-wide fallback for any approach without its own signal,
        // and for graphs that only ever author one signal per junction.
        if (nodes[nodeIndex].trafficLight == null)
            nodes[nodeIndex].trafficLight = signal;

        return bestSource >= 0 || nodes[nodeIndex].trafficLight != null;
    }

    /// <summary>
    /// Removes every binding to <paramref name="signal"/>. Used when a junction
    /// turns out not to have a usable phase for both axes: a lamp left bound with
    /// no controller driving it would hold that approach at red forever.
    /// </summary>
    public void UnbindTrafficSignal(TrafficLight signal)
    {
        if (signal == null || nodes == null) return;
        for (int i = 0; i < nodes.Length; i++)
        {
            RoadNode node = nodes[i];
            if (node == null) continue;
            if (node.trafficLight == signal) node.trafficLight = null;
            if (node.outgoingTrafficLights == null) continue;
            for (int slot = 0; slot < node.outgoingTrafficLights.Length; slot++)
                if (node.outgoingTrafficLights[slot] == signal) node.outgoingTrafficLights[slot] = null;
        }
    }

    static void EnsureSignalArray(RoadNode node)
    {
        if (node.nextNodeIndices == null) return;
        int required = node.nextNodeIndices.Length;
        if (node.outgoingTrafficLights != null && node.outgoingTrafficLights.Length >= required) return;

        var expanded = new TrafficLight[required];
        if (node.outgoingTrafficLights != null)
            System.Array.Copy(node.outgoingTrafficLights, expanded, node.outgoingTrafficLights.Length);
        node.outgoingTrafficLights = expanded;
    }

    public int GetRandomNextNode(int currentIndex)
    {
        return GetRandomNextNode(currentIndex, -1);
    }

    /// <summary>
    /// Picks the next node of a directed edge, refusing an immediate reversal while
    /// the junction offers any other way out.
    ///
    /// A two-way OSM road is two opposite directed edges between the same pair of
    /// nodes. A uniform pick among a chain node's two outgoing edges therefore turned
    /// half the traffic around at every node: cars crossed the centre line, drove back
    /// into the player head-on, and lurched as the controller tried to face a target
    /// behind them. The node just left is excluded whenever there is an alternative;
    /// a genuine dead end still reverses, because there is no other edge.
    /// </summary>
    public int GetRandomNextNode(int currentIndex, int previousNodeIndex)
    {
        if (!IsValidNode(currentIndex)) return -1;
        var next = nodes[currentIndex].nextNodeIndices;
        if (next == null || next.Length == 0) return -1;

        int reverse = -1;
        for (int i = 0; i < next.Length; i++)
            if (next[i] == previousNodeIndex && IsValidNode(next[i])) reverse = next[i];

        bool haveIncoming = IsValidNode(previousNodeIndex);
        Vector3 currentPosition = GetNodePosition(currentIndex);
        Vector3 incoming = haveIncoming
            ? currentPosition - GetNodePosition(previousNodeIndex)
            : Vector3.zero;
        incoming.y = 0f;
        if (incoming.sqrMagnitude > .0001f) incoming.Normalize();
        else haveIncoming = false;

        // Dot of an eligible edge with the incoming direction; -2 marks an edge
        // that must not be picked (the node just left or an invalid node).
        float Dot(int candidate)
        {
            if (!IsValidNode(candidate) || candidate == currentIndex || candidate == previousNodeIndex) return -2f;
            if (!haveIncoming) return 1f;
            Vector3 outgoing = GetNodePosition(candidate) - currentPosition;
            outgoing.y = 0f;
            if (outgoing.sqrMagnitude <= .0001f) return 1f;
            return Mathf.Clamp(Vector3.Dot(incoming, outgoing.normalized), -1f, 1f);
        }

        float Weight(float dot) => Mathf.Lerp(.08f, 1f, (dot + 1f) * .5f);

        int Pick(float minDot)
        {
            float totalWeight = 0f;
            for (int i = 0; i < next.Length; i++)
            {
                float dot = Dot(next[i]);
                if (dot < minDot) continue;
                totalWeight += Weight(dot);
            }
            if (totalWeight <= 0f) return -1;

            float roll = Random.Range(0f, totalWeight);
            float accumulated = 0f;
            for (int i = 0; i < next.Length; i++)
            {
                float dot = Dot(next[i]);
                if (dot < minDot) continue;
                accumulated += Weight(dot);
                if (roll <= accumulated) return next[i];
            }
            return -1;
        }

        // Prefer edges that carry the car forward. An edge pointing back down the
        // road reverses the directed link, and the lane offset is laid out relative
        // to that link: the offset mirrors onto the opposite carriageway while the
        // body still faces its old way, so the car slides across the centre line.
        // A reversal is kept only when the junction genuinely offers nothing else
        // (a cul-de-sac), where `reverse` is the way out.
        bool hasForward = false;
        for (int i = 0; i < next.Length; i++)
        {
            float dot = Dot(next[i]);
            if (dot >= -.2f) { hasForward = true; break; }
        }

        int chosen = hasForward ? Pick(-.2f) : Pick(-1.5f);
        if (chosen < 0) chosen = reverse;
        return chosen;
    }

    public int GetRandomNodeIndex(bool requireOutgoingConnection = true, int maxAttempts = 64)
    {
        if (nodes == null || nodes.Length == 0)
            return -1;

        int attempts = Mathf.Max(1, maxAttempts);
        for (int i = 0; i < attempts; i++)
        {
            int candidate = Random.Range(0, nodes.Length);
            if (!IsValidNode(candidate))
                continue;
            if (requireOutgoingConnection && !HasOutgoingConnection(candidate))
                continue;
            return candidate;
        }

        for (int i = 0; i < nodes.Length; i++)
        {
            if (!IsValidNode(i))
                continue;
            if (requireOutgoingConnection && !HasOutgoingConnection(i))
                continue;
            return i;
        }

        return -1;
    }

    public bool HasOutgoingConnection(int index)
    {
        if (!IsValidNode(index))
            return false;

        var next = nodes[index].nextNodeIndices;
        if (next == null || next.Length == 0)
            return false;

        for (int i = 0; i < next.Length; i++)
            if (IsValidNode(next[i]))
                return true;

        return false;
    }

    public int[] BuildRandomNodeSequence(int desiredLength, int startNodeIndex = -1)
    {
        if (nodes == null || nodes.Length == 0)
            return System.Array.Empty<int>();

        int length = Mathf.Max(2, desiredLength);
        int start = IsValidNode(startNodeIndex) && HasOutgoingConnection(startNodeIndex)
            ? startNodeIndex
            : GetRandomNodeIndex(requireOutgoingConnection: true);

        if (!IsValidNode(start))
            return System.Array.Empty<int>();

        var sequence = new List<int>(length) { start };
        int cursor = start;

        for (int i = 1; i < length; i++)
        {
            int next = GetRandomConnectedNode(cursor, sequence.Count > 1 ? sequence[sequence.Count - 2] : -1);
            if (!IsValidNode(next))
                break;

            sequence.Add(next);
            cursor = next;
        }

        return sequence.Count >= 2 ? sequence.ToArray() : System.Array.Empty<int>();
    }

    int GetRandomConnectedNode(int currentIndex, int avoidNode = -1)
    {
        return GetRandomNextNode(currentIndex, avoidNode);
    }

    /// <summary>
    /// Node-level fallback used only where no directed link is known. Directed
    /// placement always goes through <see cref="TrafficLane"/>; this keeps the
    /// single-carriageway centring convention for callers that have one node.
    /// </summary>
    public float GetLaneOffset(int nodeIndex, int laneIndex)
    {
        if (!IsValidNode(nodeIndex)) return 0f;
        int lanes = Mathf.Max(1, nodes[nodeIndex].laneCount);
        laneIndex = Mathf.Clamp(laneIndex, 0, lanes - 1);
        float width = Mathf.Max(MinimumLaneWidth, nodes[nodeIndex].laneWidth);

        float centered = laneIndex - (lanes - 1) * 0.5f;
        return centered * width;
    }

    /// <summary>
    /// Lanes traffic may use on this directed link. Normally the OSM count; fewer
    /// where this carriageway is drawn overlapping the opposing one and cannot fit
    /// all its lanes on its own side (see <see cref="GetLaneBias"/>).
    /// </summary>
    public int GetLaneCount(int fromNode, int toNode)
    {
        if (!IsValidNode(fromNode)) return 1;
        RoadNode node = nodes[fromNode];
        int link = FindLinkIndex(node, toNode);
        if (link < 0 || node.outgoingLaneCounts == null || link >= node.outgoingLaneCounts.Length)
            return Mathf.Max(1, node.laneCount);
        int drawn = Mathf.Max(1, node.outgoingLaneCounts[link]);
        EnsureCarriagewaySeparation();
        int[] fit = separatedLanes != null ? separatedLanes[fromNode] : null;
        return fit != null && link < fit.Length && fit[link] > 0 ? Mathf.Min(drawn, fit[link]) : drawn;
    }

    /// <summary>
    /// Sideways shift of this link's lane band from its OSM centreline, in metres,
    /// positive to the right of travel. Zero except on a one-way carriageway drawn
    /// so close to the opposing carriageway that their lanes would overlap.
    /// </summary>
    public float GetLaneBias(int fromNode, int toNode)
    {
        if (!IsValidNode(fromNode)) return 0f;
        int link = FindLinkIndex(nodes[fromNode], toNode);
        if (link < 0) return 0f;
        EnsureCarriagewaySeparation();
        float[] bias = separatedBias != null ? separatedBias[fromNode] : null;
        return bias != null && link < bias.Length ? bias[link] : 0f;
    }

    // ── Opposing carriageways drawn too close together ───────────────────────
    //
    // OSM maps a dual carriageway as two one-way ways, one per carriageway. In a
    // dense city centre the two lines are often only a few metres apart, while each
    // carriageway's lanes are laid out centred on its own line at full lane width.
    // Both bands then cover the same strip of tarmac and cars heading opposite ways
    // drive through each other. That is what made traffic look like it used every
    // side of the road. Each such link gets its lanes moved onto its own side of
    // the gap between the two lines (fewer lanes if they do not fit), exactly how
    // a single two-way road keeps each direction on its own half.

    RoadNode[] separatedFor;
    float separatedFloor = -1f;
    bool separatedLeft;
    float[][] separatedBias;
    int[][] separatedLanes;

    int separatedCount;

    /// <summary>Links this graph shifted or narrowed off an opposing carriageway.</summary>
    public int SeparatedLinkCount
    {
        get { EnsureCarriagewaySeparation(); return separatedCount; }
    }

    void EnsureCarriagewaySeparation()
    {
        if (separatedFor == nodes && separatedLeft == drivesOnLeft &&
            Mathf.Approximately(separatedFloor, MinimumLaneWidth))
            return;
        separatedFor = nodes;
        separatedLeft = drivesOnLeft;
        separatedFloor = MinimumLaneWidth;
        separatedBias = null;
        separatedLanes = null;
        separatedCount = 0;
        if (nodes == null || nodes.Length == 0 || privateLaneCircuit) return;
        BuildCarriagewaySeparation();
    }

    int DrawnLaneCount(RoadNode node, int link)
    {
        return node.outgoingLaneCounts != null && link < node.outgoingLaneCounts.Length
            ? Mathf.Max(1, node.outgoingLaneCounts[link]) : Mathf.Max(1, node.laneCount);
    }

    bool LinkIsOneWay(RoadNode node, int link)
    {
        return node.outgoingOneWays != null && link < node.outgoingOneWays.Length && node.outgoingOneWays[link];
    }

    void BuildCarriagewaySeparation()
    {
        const float cell = 24f;
        const float maxSearch = 16f;
        var links = new List<(int from, int link)>();
        var grid = new Dictionary<long, List<int>>();
        for (int i = 0; i < nodes.Length; i++)
        {
            RoadNode node = nodes[i];
            if (node == null || node.point == null || node.nextNodeIndices == null) continue;
            for (int k = 0; k < node.nextNodeIndices.Length; k++)
            {
                int to = node.nextNodeIndices[k];
                if (!IsValidNode(to) || nodes[to].point == null || !LinkIsOneWay(node, k)) continue;
                Vector3 a = node.point.position, b = nodes[to].point.position;
                int id = links.Count;
                links.Add((i, k));
                int x0 = Mathf.FloorToInt(Mathf.Min(a.x, b.x) / cell), x1 = Mathf.FloorToInt(Mathf.Max(a.x, b.x) / cell);
                int z0 = Mathf.FloorToInt(Mathf.Min(a.z, b.z) / cell), z1 = Mathf.FloorToInt(Mathf.Max(a.z, b.z) / cell);
                for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    long key = ((long)x << 32) ^ (uint)z;
                    if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>(4);
                    list.Add(id);
                }
            }
        }
        if (links.Count == 0) return;

        float offside = drivesOnLeft ? 1f : -1f;
        var seen = new HashSet<int>();
        for (int id = 0; id < links.Count; id++)
        {
            var (from, link) = links[id];
            RoadNode node = nodes[from];
            int to = node.nextNodeIndices[link];
            Vector3 a = node.point.position, b = nodes[to].point.position;
            Vector3 dir = b - a; dir.y = 0f;
            float length = dir.magnitude;
            if (length < 2f) continue;
            dir /= length;
            Vector3 right = Vector3.Cross(Vector3.up, dir);
            float width = GetLaneWidth(from, to);
            int drawn = DrawnLaneCount(node, link);
            float half = drawn * width * .5f;

            // The tightest point along the link decides: carriageways often converge.
            float tightest = float.MaxValue, otherHalf = 0f;
            for (int s = 1; s <= 3; s++)
            {
                Vector3 p = a + dir * (length * s * .25f);
                int cx = Mathf.FloorToInt(p.x / cell), cz = Mathf.FloorToInt(p.z / cell);
                seen.Clear();
                for (int x = cx - 1; x <= cx + 1; x++)
                for (int z = cz - 1; z <= cz + 1; z++)
                {
                    if (!grid.TryGetValue(((long)x << 32) ^ (uint)z, out var list)) continue;
                    foreach (int other in list)
                    {
                        if (other == id || !seen.Add(other)) continue;
                        var (oFrom, oLink) = links[other];
                        RoadNode oNode = nodes[oFrom];
                        int oTo = oNode.nextNodeIndices[oLink];
                        // The same two nodes the other way round is one street, not a
                        // second carriageway: OSM draws a dual carriageway as two ways
                        // on their own nodes.
                        if (oFrom == to && oTo == from) continue;
                        Vector3 c = oNode.point.position, d = nodes[oTo].point.position;
                        Vector3 oDir = d - c; oDir.y = 0f;
                        float oLength = oDir.magnitude;
                        if (oLength < 2f) continue;
                        oDir /= oLength;
                        if (Vector3.Dot(dir, oDir) > -.85f) continue;
                        Vector3 flat = p - c; flat.y = 0f;
                        float t = Vector3.Dot(flat, oDir) / oLength;
                        if (t < 0f || t > 1f) continue;
                        Vector3 across = c + oDir * (t * oLength) - p; across.y = 0f;
                        float gap = Vector3.Dot(across, right) * offside;
                        // Only the carriageway on the offside is the opposing one; a
                        // line on the kerb side is some other road.
                        if (gap < -.05f || gap > maxSearch) continue;
                        if (gap < tightest)
                        {
                            tightest = gap;
                            otherHalf = DrawnLaneCount(oNode, oLink) * GetLaneWidth(oFrom, oTo) * .5f;
                        }
                    }
                }
            }
            if (tightest == float.MaxValue) continue;

            if (!OpposingCarriagewayFit(Mathf.Max(0f, tightest), half, otherHalf, width, drawn,
                    out float centre, out int lanes))
                continue;
            separatedBias ??= new float[nodes.Length][];
            separatedLanes ??= new int[nodes.Length][];
            int slots = node.nextNodeIndices.Length;
            separatedBias[from] ??= new float[slots];
            separatedLanes[from] ??= new int[slots];
            separatedBias[from][link] = centre * offside;
            separatedLanes[from][link] = lanes;
            separatedCount++;
        }
    }

    /// <summary>
    /// Where a one-way carriageway's lanes go when the opposing carriageway's line is
    /// <paramref name="gap"/> metres away on the offside. The gap is shared in
    /// proportion to each carriageway's drawn half-width; this one's lanes run from
    /// its share of the gap back toward its own kerb, and as many lanes as fit on its
    /// own drawn ribbon are kept (a lane may overhang it by up to 0.3 m). <paramref name="centre"/> is the lane band's centre,
    /// measured from this link's centreline toward the offside. Returns false when the
    /// two carriageways do not overlap and nothing needs moving.
    /// </summary>
    public static bool OpposingCarriagewayFit(float gap, float half, float otherHalf, float laneWidth,
        int drawnLanes, out float centre, out int lanes)
    {
        centre = 0f;
        lanes = Mathf.Max(1, drawnLanes);
        if (half <= 0f || laneWidth <= 0f || gap >= half + otherHalf - .05f) return false;
        float edge = gap * half / Mathf.Max(.01f, half + Mathf.Max(0f, otherHalf));
        float room = edge + half;
        lanes = Mathf.Clamp(Mathf.FloorToInt(room / laneWidth + .3f), 1, Mathf.Max(1, drawnLanes));
        float band = lanes * laneWidth;
        // Hug the gap edge whenever the lanes fit: the outer lane may then reach a
        // little past this line's own drawn edge, which is still tarmac a car fits
        // on. Only a single lane with no room for it is centred in what room there is.
        centre = band <= room + .3f ? edge - band * .5f : (edge - half) * .5f;
        return true;
    }

    /// <summary>
    /// True when this directed link is a one-way carriageway. Lane changes and
    /// overtakes are only safe there; on a two-way link the next lateral lane
    /// would be the oncoming carriageway, which is how traffic ended up
    /// straddling the centre line whenever it tried to pass a stopped bus.
    /// </summary>
    public bool IsOneWay(int fromNode, int toNode)
    {
        if (!IsValidNode(fromNode)) return false;
        RoadNode node = nodes[fromNode];
        for (int i = 0; node.nextNodeIndices != null && i < node.nextNodeIndices.Length; i++)
            if (node.nextNodeIndices[i] == toNode && node.outgoingOneWays != null && i < node.outgoingOneWays.Length)
                return node.outgoingOneWays[i];
        return false;
    }

    public bool DrivesOnLeft => drivesOnLeft;

    /// <summary>
    /// Angle of the turn a vehicle is actually about to make, in degrees: the
    /// incoming link against the exit it has already planned to take. Approach
    /// speed uses this instead of the shallowest exit at the junction, which can be
    /// a side street the car is not going to use - and so let it take a right angle
    /// at cruise speed.
    /// </summary>
    public float GetTurnAngle(int fromNode, int toNode, int nextNode)
    {
        if (!IsValidNode(fromNode) || !IsValidNode(toNode) || !IsValidNode(nextNode)) return 0f;
        Vector3 incoming = GetNodePosition(toNode) - GetNodePosition(fromNode);
        Vector3 outgoing = GetNodePosition(nextNode) - GetNodePosition(toNode);
        incoming.y = 0f;
        outgoing.y = 0f;
        if (incoming.sqrMagnitude < .0001f || outgoing.sqrMagnitude < .0001f) return 0f;
        return Vector3.Angle(incoming, outgoing);
    }

    /// <summary>
    /// Angle of the most likely legal continuation at a junction, in degrees.
    /// The next-node picker weights straight-ahead exits above turns, so this
    /// gives the controller a useful pre-junction speed signal without slowing
    /// every car for a side street it is not going to take. A dead end returns
    /// 180 degrees so the approach is treated as a slow turnaround.
    /// </summary>
    public float GetLikelyTurnAngle(int nodeIndex, Vector3 incomingDirection, int previousNodeIndex = -1)
    {
        if (!IsValidNode(nodeIndex)) return 0f;
        incomingDirection.y = 0f;
        if (incomingDirection.sqrMagnitude < .0001f) return 0f;

        var node = nodes[nodeIndex];
        if (node.nextNodeIndices == null || node.nextNodeIndices.Length == 0)
            return 180f;

        Vector3 current = GetNodePosition(nodeIndex);
        float shallowest = float.MaxValue;
        for (int i = 0; i < node.nextNodeIndices.Length; i++)
        {
            int candidate = node.nextNodeIndices[i];
            if (!IsValidNode(candidate) || candidate == nodeIndex || candidate == previousNodeIndex)
                continue;

            Vector3 outgoing = GetNodePosition(candidate) - current;
            outgoing.y = 0f;
            if (outgoing.sqrMagnitude < .0001f) continue;
            float angle = Vector3.Angle(incomingDirection, outgoing);
            if (angle < shallowest) shallowest = angle;
        }

        return shallowest < float.MaxValue ? shallowest : 180f;
    }

    /// <summary>
    /// Smallest lane the traffic geometry will place a vehicle in. OSM lane tags are
    /// advisory and a narrow residential street is still driven down its middle by a
    /// 2 m wide car, so the offset never collapses below this.
    /// </summary>
    public const float MinLaneWidth = 2.9f;

    /// <summary>The resolved spacing of one directed link, including the model-fit floor.</summary>
    public float GetLaneWidth(int fromNode, int toNode)
    {
        if (!IsValidNode(fromNode) || !IsValidNode(toNode)) return MinimumLaneWidth;
        RoadNode node = nodes[fromNode];
        int link = FindLinkIndex(node, toNode);
        float width = link >= 0 && node.outgoingLaneWidths != null && link < node.outgoingLaneWidths.Length
            ? node.outgoingLaneWidths[link] : node.laneWidth;
        return Mathf.Max(MinimumLaneWidth, width);
    }

    /// <summary>
    /// Half-width of the asphalt available to this directed link. OSM's
    /// asymmetric lane counts are rendered with the wider side's envelope on
    /// both sides, so the opposite direction's count is part of the fit.
    /// Controllers use this as a hard rail when a collision or a sharp turn
    /// leaves a body wide of its lane line.
    /// </summary>
    public float GetRoadHalfWidth(int fromNode, int toNode)
    {
        if (!IsValidNode(fromNode) || !IsValidNode(toNode)) return 0f;
        float laneWidth = GetLaneWidth(fromNode, toNode);
        int ownLanes = GetLaneCount(fromNode, toNode);
        if (IsSharedLane(fromNode, toNode))
            return laneWidth * .5f;
        // A separated carriageway's band is centred on GetLaneBias, not the line.
        if (IsOneWay(fromNode, toNode))
            return ownLanes * laneWidth * .5f;

        int oppositeLanes = IsValidNode(toNode) ? GetLaneCount(toNode, fromNode) : ownLanes;
        int sideLanes = Mathf.Max(1, Mathf.Max(ownLanes, oppositeLanes));
        return sideLanes * laneWidth;
    }

    public bool IsSharedLane(int fromNode, int toNode)
    {
        if (!IsValidNode(fromNode)) return false;
        var node = nodes[fromNode];
        int link = FindLinkIndex(node, toNode);
        return link >= 0 && node.outgoingSharedLanes != null &&
               link < node.outgoingSharedLanes.Length && node.outgoingSharedLanes[link];
    }

    static int FindLinkIndex(RoadNode node, int toNode)
    {
        if (node == null || node.nextNodeIndices == null) return -1;
        for (int i = 0; i < node.nextNodeIndices.Length; i++)
            if (node.nextNodeIndices[i] == toNode) return i;
        return -1;
    }

    /// <summary>Signed lateral offset of one lane line from the OSM centreline.</summary>
    public float GetLaneOffset(int fromNode, int toNode, int laneIndex)
    {
        // Delegated so there is exactly one lane-geometry implementation in the
        // project. Controllers, spawn placement, stops, queues and probes all read
        // the same numbers from the same function.
        return TrafficLane.Offset(this, fromNode, toNode, laneIndex);
    }

    /// <summary>
    /// Appends every road node within <paramref name="radius"/> of a world point.
    /// The traffic pool uses this to spawn into the streets around the bus instead
    /// of sampling the whole city and rejecting candidates outside the band.
    /// </summary>
    public void CollectNodesWithin(Vector3 center, float radius, List<int> results, bool requireOutgoingConnection = true)
    {
        if (results == null) return;
        if (nodes == null || nodes.Length == 0) return;
        float radiusSqr = Mathf.Max(0f, radius) * Mathf.Max(0f, radius);
        for (int i = 0; i < nodes.Length; i++)
        {
            if (!IsValidNode(i)) continue;
            if (requireOutgoingConnection && !HasOutgoingConnection(i)) continue;
            Vector3 offset = nodes[i].point.position - center;
            offset.y = 0f;
            if (offset.sqrMagnitude <= radiusSqr) results.Add(i);
        }
    }

    public int GetNearestNodeIndex(Vector3 worldPos)
    {
        if (nodes == null || nodes.Length == 0) return -1;
        int best = -1;
        float bestSqr = float.MaxValue;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (!IsValidNode(i)) continue;
            float sqr = (nodes[i].point.position - worldPos).sqrMagnitude;
            if (sqr < bestSqr)
            {
                bestSqr = sqr;
                best = i;
            }
        }
        return best;
    }

    public List<int> GetNodesWithinRadius(Vector3 worldPos, float radiusMeters)
    {
        var results = new List<int>();
        if (nodes == null || nodes.Length == 0)
            return results;

        float radiusSqr = Mathf.Max(0.1f, radiusMeters) * Mathf.Max(0.1f, radiusMeters);
        for (int i = 0; i < nodes.Length; i++)
        {
            if (!IsValidNode(i))
                continue;

            if ((nodes[i].point.position - worldPos).sqrMagnitude <= radiusSqr)
                results.Add(i);
        }

        return results;
    }

    public bool TryFindPathWorld(Vector3 startWorld, Vector3 endWorld, out List<Vector3> worldPath, ISet<int> blockedNodes = null)
    {
        worldPath = null;

        int startIndex = GetNearestReachableNodeIndex(startWorld, blockedNodes);
        int endIndex = GetNearestReachableNodeIndex(endWorld, blockedNodes);
        if (!IsValidNode(startIndex) || !IsValidNode(endIndex))
            return false;

        if (!TryFindNodePath(startIndex, endIndex, out var nodePath, blockedNodes))
            return false;

        worldPath = new List<Vector3>(nodePath.Count + 2) { startWorld };
        for (int i = 0; i < nodePath.Count; i++)
        {
            Vector3 point = nodes[nodePath[i]].point.position;
            if ((point - worldPath[worldPath.Count - 1]).sqrMagnitude > 1f)
                worldPath.Add(point);
        }

        if ((endWorld - worldPath[worldPath.Count - 1]).sqrMagnitude > 1f)
            worldPath.Add(endWorld);

        return worldPath.Count >= 2;
    }

    public bool TryFindNodePath(int startIndex, int endIndex, out List<int> nodePath, ISet<int> blockedNodes = null)
    {
        nodePath = null;
        if (!IsValidNode(startIndex) || !IsValidNode(endIndex))
            return false;
        if (IsBlocked(startIndex, blockedNodes) || IsBlocked(endIndex, blockedNodes))
            return false;

        var openSet = new List<int> { startIndex };
        var cameFrom = new Dictionary<int, int>();
        var gScore = new Dictionary<int, float> { [startIndex] = 0f };
        var fScore = new Dictionary<int, float> { [startIndex] = Heuristic(startIndex, endIndex) };
        var closedSet = new HashSet<int>();

        while (openSet.Count > 0)
        {
            int current = GetBestNode(openSet, fScore);
            if (current == endIndex)
            {
                nodePath = ReconstructPath(cameFrom, current);
                return nodePath.Count > 0;
            }

            openSet.Remove(current);
            closedSet.Add(current);

            var nextNodes = nodes[current].nextNodeIndices;
            if (nextNodes == null)
                continue;

            for (int i = 0; i < nextNodes.Length; i++)
            {
                int neighbor = nextNodes[i];
                if (!IsValidNode(neighbor) || IsBlocked(neighbor, blockedNodes) || closedSet.Contains(neighbor))
                    continue;

                float tentativeG = gScore[current] + Vector3.Distance(nodes[current].point.position, nodes[neighbor].point.position);
                if (!gScore.TryGetValue(neighbor, out float existingG) || tentativeG < existingG)
                {
                    cameFrom[neighbor] = current;
                    gScore[neighbor] = tentativeG;
                    fScore[neighbor] = tentativeG + Heuristic(neighbor, endIndex);
                    if (!openSet.Contains(neighbor))
                        openSet.Add(neighbor);
                }
            }
        }

        return false;
    }

    int GetNearestReachableNodeIndex(Vector3 worldPos, ISet<int> blockedNodes)
    {
        if (nodes == null || nodes.Length == 0)
            return -1;

        int best = -1;
        float bestSqr = float.MaxValue;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (!IsValidNode(i) || IsBlocked(i, blockedNodes))
                continue;

            float sqr = (nodes[i].point.position - worldPos).sqrMagnitude;
            if (sqr < bestSqr)
            {
                bestSqr = sqr;
                best = i;
            }
        }

        return best;
    }

    static int GetBestNode(List<int> openSet, Dictionary<int, float> fScore)
    {
        int bestIndex = openSet[0];
        float bestValue = fScore.TryGetValue(bestIndex, out float initial) ? initial : float.MaxValue;
        for (int i = 1; i < openSet.Count; i++)
        {
            int candidate = openSet[i];
            float score = fScore.TryGetValue(candidate, out float value) ? value : float.MaxValue;
            if (score < bestValue)
            {
                bestValue = score;
                bestIndex = candidate;
            }
        }

        return bestIndex;
    }

    float Heuristic(int fromIndex, int toIndex)
    {
        return Vector3.Distance(nodes[fromIndex].point.position, nodes[toIndex].point.position);
    }

    static List<int> ReconstructPath(Dictionary<int, int> cameFrom, int current)
    {
        var path = new List<int> { current };
        while (cameFrom.TryGetValue(current, out int previous))
        {
            current = previous;
            path.Add(current);
        }

        path.Reverse();
        return path;
    }

    static bool IsBlocked(int nodeIndex, ISet<int> blockedNodes)
    {
        return blockedNodes != null && blockedNodes.Contains(nodeIndex);
    }

    /// <summary>
    /// Rebuilds an AIRoadGraph target component from a RoadGraph source, populating
    /// nodes with the correct 3D road surface elevation from RoadElevationLookup.
    /// </summary>
    public static void RebuildFromRoadGraph(AIRoadGraph target, RoadGraph source)
    {
        if (target == null || source == null || source.nodes == null)
            return;

        for (int i = target.transform.childCount - 1; i >= 0; i--)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
                Object.DestroyImmediate(target.transform.GetChild(i).gameObject);
            else
                Object.Destroy(target.transform.GetChild(i).gameObject);
#else
            Object.Destroy(target.transform.GetChild(i).gameObject);
#endif
        }

        float roadY = OSMRoadMeshBuilder.Instance != null ? OSMRoadMeshBuilder.Instance.roadYOffset : 0.25f;

        var nodes = new RoadNode[source.nodes.Count];
        for (int i = 0; i < source.nodes.Count; i++)
        {
            var sourceNode = source.nodes[i];
            var pointGo = new GameObject($"Node_{i:0000}");
            pointGo.transform.SetParent(target.transform, false);

            float? bakedElevation = null;
            try { bakedElevation = RoadElevationLookup.GetElevation(sourceNode.lat, sourceNode.lon); }
            catch { }

            float elevation = bakedElevation ?? roadY;
            elevation = Mathf.Max(elevation, roadY - 0.5f);
            pointGo.transform.position = new Vector3(sourceNode.world.x, elevation, sourceNode.world.z);

            float speedLimit = 30f;
            if (sourceNode.edges != null)
            {
                for (int edgeIndex = 0; edgeIndex < sourceNode.edges.Count; edgeIndex++)
                    speedLimit = Mathf.Max(speedLimit, sourceNode.edges[edgeIndex].speedLimitKmh);
            }

            int edgeCount = sourceNode.edges != null ? sourceNode.edges.Count : 0;
            int[] nextNodeIndices = new int[edgeCount];
            int[] laneCounts = new int[edgeCount];
            float[] laneWidths = new float[edgeCount];
            bool[] oneWays = new bool[edgeCount];
            bool[] sharedLanes = new bool[edgeCount];
            float[] speedLimits = new float[edgeCount];

            if (sourceNode.edges != null)
            {
                for (int edgeIndex = 0; edgeIndex < edgeCount; edgeIndex++)
                {
                    var edge = sourceNode.edges[edgeIndex];
                    nextNodeIndices[edgeIndex] = edge.to;
                    laneCounts[edgeIndex] = Mathf.Max(1, edge.laneCount);
                    laneWidths[edgeIndex] = Mathf.Max(MinLaneWidth, edge.laneWidth);
                    oneWays[edgeIndex] = edge.oneWay;
                    sharedLanes[edgeIndex] = edge.sharedLane;
                    speedLimits[edgeIndex] = Mathf.Max(10f, edge.speedLimitKmh);
                }
            }

            nodes[i] = new RoadNode
            {
                id = $"N{i:0000}",
                point = pointGo.transform,
                laneCount = laneCounts.Length > 0 ? laneCounts[0] : 1,
                laneWidth = laneWidths.Length > 0 ? laneWidths[0] : MinLaneWidth,
                speedLimitKmh = speedLimit,
                trafficLight = null,
                nextNodeIndices = nextNodeIndices,
                outgoingLaneCounts = laneCounts,
                outgoingLaneWidths = laneWidths,
                outgoingOneWays = oneWays,
                outgoingSharedLanes = sharedLanes,
                outgoingSpeedLimits = speedLimits
            };
        }

        target.nodes = nodes;
        target.SyncDrivingSide();
    }

    /// <summary>
    /// Builds or rebuilds an AIRoadGraph directly from runtime OSMData.
    /// Guarantees that any city with loaded OSM data has a 100% matched traffic graph.
    /// </summary>
    public static AIRoadGraph BuildFromOSMData(OSMData osmData, Transform parent = null)
    {
        if (osmData == null || osmData.ways == null || osmData.nodeMap == null) return null;

        var converter = CoordinateConverter.Instance ?? Object.FindAnyObjectByType<CoordinateConverter>();
        var roadGraph = RoadGraph.BuildFromOSMData(osmData, converter);
        if (roadGraph == null || roadGraph.nodes.Count == 0) return null;

        var airGraph = FindCityGraph();
        if (airGraph == null)
        {
            var go = new GameObject("AIRoadGraph");
            if (parent != null) go.transform.SetParent(parent, false);
            airGraph = go.AddComponent<AIRoadGraph>();
        }

        RebuildFromRoadGraph(airGraph, roadGraph);
        return airGraph;
    }
}
