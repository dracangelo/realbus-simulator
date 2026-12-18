using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What the traffic needs to know about the road graph that the graph itself
/// does not store: which links come into each node, which nodes are real
/// junctions rather than a bend in one road (OSM puts a node every few metres
/// along a curve), how far back from the node a junction's stop line sits, and
/// which approach is the major road. Built once per graph and cached.
/// </summary>
public sealed class RoadTopology
{
    static readonly Dictionary<AIRoadGraph, RoadTopology> cache = new Dictionary<AIRoadGraph, RoadTopology>();

    readonly AIRoadGraph graph;
    readonly AIRoadGraph.RoadNode[] builtFor;
    readonly List<int>[] incoming;
    readonly int[] neighbourCount;
    readonly float[] junctionSetback;

    /// <summary>Radius of the arc traffic follows round a bend that is not a junction.</summary>
    public const float BendRadius = 14f;

    public static RoadTopology For(AIRoadGraph graph)
    {
        if (graph == null) return null;
        if (cache.TryGetValue(graph, out var topology) && topology.builtFor == graph.nodes) return topology;
        topology = new RoadTopology(graph);
        cache[graph] = topology;
        return topology;
    }

    /// <summary>Forgets cached topology, for graphs that were rebuilt or destroyed.</summary>
    public static void ClearCache() => cache.Clear();

    RoadTopology(AIRoadGraph graph)
    {
        this.graph = graph;
        builtFor = graph.nodes;
        int count = graph.NodeCount;
        incoming = new List<int>[count];
        neighbourCount = new int[count];
        junctionSetback = new float[count];
        var neighbours = new HashSet<int>[count];
        for (int i = 0; i < count; i++) { incoming[i] = new List<int>(2); neighbours[i] = new HashSet<int>(); }

        for (int from = 0; from < count; from++)
        {
            if (!graph.IsValidNode(from)) continue;
            int[] next = graph.nodes[from].nextNodeIndices;
            if (next == null) continue;
            foreach (int to in next)
            {
                if (to < 0 || to >= count || to == from || !graph.IsValidNode(to)) continue;
                incoming[to].Add(from);
                neighbours[from].Add(to);
                neighbours[to].Add(from);
            }
        }

        for (int node = 0; node < count; node++)
        {
            neighbourCount[node] = neighbours[node].Count;
            if (neighbourCount[node] < 3) continue;
            float widest = 0f;
            foreach (int other in neighbours[node])
            {
                widest = Mathf.Max(widest, graph.GetRoadHalfWidth(node, other));
                widest = Mathf.Max(widest, graph.GetRoadHalfWidth(other, node));
            }
            junctionSetback[node] = Mathf.Clamp(widest + 1.5f, 4f, 14f);
        }
    }

    public AIRoadGraph Graph => graph;

    /// <summary>Nodes with a link into <paramref name="node"/>.</summary>
    public IReadOnlyList<int> Incoming(int node)
        => node >= 0 && node < incoming.Length ? incoming[node] : (IReadOnlyList<int>)System.Array.Empty<int>();

    /// <summary>A junction joins three or more roads; a node with two neighbours is just a bend or a join.</summary>
    public bool IsJunction(int node) => node >= 0 && node < neighbourCount.Length && neighbourCount[node] >= 3;

    /// <summary>A dead end: the only way on is back.</summary>
    public bool IsDeadEnd(int node) => node >= 0 && node < neighbourCount.Length && neighbourCount[node] <= 1;

    /// <summary>
    /// How far from <paramref name="node"/> traffic on the link towards
    /// <paramref name="otherNode"/> stops being on that link's lane line: the stop
    /// line at a junction, or the start of the arc round a bend. Never more than
    /// a little under half the link, so two setbacks cannot overlap.
    /// </summary>
    public float Setback(int node, int otherNode)
    {
        if (!graph.IsValidNode(node) || !graph.IsValidNode(otherNode)) return 0f;
        float linkLength = Flat(graph.GetNodePosition(node) - graph.GetNodePosition(otherNode)).magnitude;
        float limit = linkLength * .42f;

        if (IsJunction(node)) return Mathf.Min(junctionSetback[node], limit);
        if (neighbourCount[node] < 2) return 0f;

        // A bend: the arc of BendRadius starts R·tan(turn/2) from the corner.
        int otherSide = -1;
        foreach (int candidate in Neighbours(node))
            if (candidate != otherNode) { otherSide = candidate; break; }
        if (otherSide < 0) return 0f;
        Vector3 a = Flat(graph.GetNodePosition(otherNode) - graph.GetNodePosition(node));
        Vector3 b = Flat(graph.GetNodePosition(otherSide) - graph.GetNodePosition(node));
        if (a.sqrMagnitude < .01f || b.sqrMagnitude < .01f) return 0f;
        float between = Vector3.Angle(a, b);
        float turn = 180f - between;
        if (turn < 3f) return 0f;
        float setback = BendRadius * Mathf.Tan(turn * .5f * Mathf.Deg2Rad);
        return Mathf.Min(Mathf.Min(setback, 12f), limit);
    }

    IEnumerable<int> Neighbours(int node)
    {
        var seen = new HashSet<int>();
        int[] next = graph.nodes[node].nextNodeIndices;
        if (next != null)
            foreach (int to in next)
                if (to != node && graph.IsValidNode(to) && seen.Add(to)) yield return to;
        foreach (int from in incoming[node])
            if (seen.Add(from)) yield return from;
    }

    /// <summary>Priority rank of the road arriving along <paramref name="fromNode"/> → <paramref name="node"/>.</summary>
    public float ApproachRank(int fromNode, int node)
    {
        int lanes = graph.GetLaneCount(fromNode, node) +
                    (graph.IsOneWay(fromNode, node) ? 0 : graph.GetLaneCount(node, fromNode));
        return TrafficRules.RoadRank(graph.GetSpeedLimitKmh(fromNode, node), lanes);
    }

    /// <summary>
    /// Whether traffic arriving along <paramref name="fromNode"/> → <paramref name="node"/>
    /// must give way to another approach to the same junction.
    /// </summary>
    public bool IsMinorApproach(int fromNode, int node)
    {
        if (!IsJunction(node)) return false;
        float mine = ApproachRank(fromNode, node);
        float highest = 0f;
        foreach (int other in Incoming(node))
            if (other != fromNode) highest = Mathf.Max(highest, ApproachRank(other, node));
        return TrafficRules.IsMinorApproach(mine, highest);
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
}
