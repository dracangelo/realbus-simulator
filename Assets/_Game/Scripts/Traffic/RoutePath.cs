using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The line one vehicle drives: its lane line along each link of its route,
/// joined at every node by a smooth curve from the lane it is in to the lane it
/// is turning into. Distances along it are metres; the vehicle's position is a
/// distance along the path plus a sideways offset from it.
/// </summary>
public sealed class RoutePath
{
    /// <summary>Spacing of samples along a straight lane line.</summary>
    public const float LinkStep = 4f;
    /// <summary>Spacing of samples round a junction or bend curve.</summary>
    public const float CurveStep = 1.5f;

    readonly List<Vector3> points = new List<Vector3>(96);
    readonly List<float> distances = new List<float>(96);
    readonly List<Vector3> tangents = new List<Vector3>(96);
    readonly List<int> segmentLink = new List<int>(96);
    float[] linkStart = new float[8];
    float[] linkEnd = new float[8];
    int linkCount;

    public float Length => distances.Count > 0 ? distances[distances.Count - 1] : 0f;
    public int PointCount => points.Count;
    public int LinkCount => linkCount;
    public Vector3 Point(int index) => points[index];
    public float DistanceOf(int index) => distances[index];

    /// <summary>Where link <paramref name="link"/>'s lane line starts, after the curve out of the node behind it.</summary>
    public float LinkStart(int link) => link >= 0 && link < linkCount ? linkStart[link] : 0f;
    /// <summary>Where link <paramref name="link"/>'s lane line ends: the stop line or the start of the curve round the node ahead.</summary>
    public float LinkEnd(int link) => link >= 0 && link < linkCount ? linkEnd[link] : Length;

    /// <summary>
    /// Rebuilds the path along <paramref name="nodes"/> (link i runs from
    /// nodes[i] to nodes[i+1]) keeping lane <paramref name="lanes"/>[i] on each link.
    /// </summary>
    public void Build(AIRoadGraph graph, RoadTopology topology, IReadOnlyList<int> nodes, IReadOnlyList<int> lanes)
    {
        points.Clear(); distances.Clear(); tangents.Clear(); segmentLink.Clear();
        linkCount = Mathf.Max(0, nodes.Count - 1);
        if (linkStart.Length < linkCount) { linkStart = new float[linkCount * 2]; linkEnd = new float[linkCount * 2]; }
        if (graph == null || linkCount == 0) return;

        Vector3 previousEnd = Vector3.zero, previousDirection = Vector3.forward;
        for (int i = 0; i < linkCount; i++)
        {
            int from = nodes[i], to = nodes[i + 1];
            Vector3 a = graph.GetNodePosition(from), b = graph.GetNodePosition(to);
            Vector3 flat = b - a; flat.y = 0f;
            float length = flat.magnitude;
            Vector3 direction = length > .01f ? flat / length : previousDirection;
            Vector3 right = Vector3.Cross(Vector3.up, direction);
            float offset = TrafficLane.Offset(graph, from, to, i < lanes.Count ? lanes[i] : 0);

            float startBack = i == 0 ? 0f : Setback(graph, topology, nodes, lanes, i - 1);
            // The last node keeps its approach-side setback, so its stop line is where
            // it will be once the route is extended past it: a line that jumped back
            // when the route grew would leave a car waiting at it suddenly "over" it.
            float endBack = i == linkCount - 1
                ? (topology != null ? topology.Setback(to, from) : 0f)
                : Setback(graph, topology, nodes, lanes, i);
            // The two curves at either end of a short link must not overlap.
            float room = length * .9f;
            if (startBack + endBack > room && startBack + endBack > 0f)
            {
                float scale = room / (startBack + endBack);
                startBack *= scale; endBack *= scale;
            }

            Vector3 start = a + direction * startBack + right * offset;
            Vector3 end = b - direction * endBack + right * offset;
            start.y = Mathf.Lerp(a.y, b.y, length > .01f ? startBack / length : 0f);
            end.y = Mathf.Lerp(a.y, b.y, length > .01f ? 1f - endBack / length : 1f);

            if (i > 0) AddCurve(previousEnd, previousDirection, start, direction, i - 1);
            linkStart[i] = points.Count > 0 ? Length + Vector3.Distance(Flat(points[points.Count - 1]), Flat(start)) : 0f;
            AddLine(start, end, i);
            linkEnd[i] = Length;
            previousEnd = end;
            previousDirection = direction;
        }
        BuildTangents();
    }

    /// <summary>
    /// How far before node nodes[link+1] the lane line of link <paramref name="link"/>
    /// gives way to the curve: the junction's stop line, the arc round a bend, or
    /// long enough to drift across when the lane offset changes at the node.
    /// </summary>
    static float Setback(AIRoadGraph graph, RoadTopology topology, IReadOnlyList<int> nodes, IReadOnlyList<int> lanes, int link)
    {
        int from = nodes[link], at = nodes[link + 1];
        int next = link + 2 < nodes.Count ? nodes[link + 2] : -1;
        // A junction's stop line depends only on the approach, never on the way out
        // (which can change as the route is replanned); a bend needs the arc's room.
        float back = topology != null ? topology.Setback(at, from) : 0f;
        if (topology != null && next >= 0 && !topology.IsJunction(at)) back = Mathf.Max(back, topology.Setback(at, next));
        if (next >= 0)
        {
            if (next == from) back = Mathf.Max(back, 4f); // a U-turn needs room to swing
            float offsetIn = TrafficLane.Offset(graph, from, at, link < lanes.Count ? lanes[link] : 0);
            float offsetOut = TrafficLane.Offset(graph, at, next, link + 1 < lanes.Count ? lanes[link + 1] : 0);
            Vector3 inDir = Flat(graph.GetNodePosition(at) - graph.GetNodePosition(from)).normalized;
            Vector3 outDir = Flat(graph.GetNodePosition(next) - graph.GetNodePosition(at)).normalized;
            if (Vector3.Dot(inDir, outDir) > .95f)
                back = Mathf.Max(back, Mathf.Abs(offsetOut - offsetIn) * 4f);
        }
        return Mathf.Max(back, 1f);
    }

    void AddPoint(Vector3 point, int link)
    {
        if (points.Count > 0)
        {
            float step = Vector3.Distance(Flat(points[points.Count - 1]), Flat(point));
            if (step < .05f) return;
            distances.Add(distances[distances.Count - 1] + step);
            segmentLink.Add(link);
        }
        else distances.Add(0f);
        points.Add(point);
    }

    void AddLine(Vector3 start, Vector3 end, int link)
    {
        float length = Vector3.Distance(Flat(start), Flat(end));
        int steps = Mathf.Max(1, Mathf.CeilToInt(length / LinkStep));
        if (points.Count == 0) AddPoint(start, link);
        else AddPoint(start, ~(link - 1)); // the joint from the curve onto the lane line belongs to the curve
        for (int k = 1; k <= steps; k++) AddPoint(Vector3.Lerp(start, end, k / (float)steps), link);
    }

    /// <summary>A cubic Bézier that leaves along one lane and arrives along the next, close to a circular arc.</summary>
    void AddCurve(Vector3 p0, Vector3 d0, Vector3 p3, Vector3 d1, int link)
    {
        float chord = Vector3.Distance(Flat(p0), Flat(p3));
        if (chord < .05f) return;
        float turn = Vector3.Angle(d0, d1) * Mathf.Deg2Rad;
        float handle = turn < .02f ? chord / 3f
            : chord * (2f / 3f) * Mathf.Tan(turn * .25f) / Mathf.Max(.05f, Mathf.Sin(turn * .5f));
        handle = Mathf.Clamp(handle, chord * .2f, chord * 1.2f);
        Vector3 p1 = p0 + d0 * handle, p2 = p3 - d1 * handle;
        p1.y = Mathf.Lerp(p0.y, p3.y, 1f / 3f); p2.y = Mathf.Lerp(p0.y, p3.y, 2f / 3f);
        float estimate = chord + handle * turn * .5f;
        int steps = Mathf.Max(2, Mathf.CeilToInt(estimate / CurveStep));
        for (int k = 1; k < steps; k++)
        {
            float t = k / (float)steps, u = 1f - t;
            AddPoint(u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3, ~link);
        }
    }

    void BuildTangents()
    {
        int count = points.Count;
        for (int i = 0; i < count; i++)
        {
            Vector3 a = points[Mathf.Max(0, i - 1)], b = points[Mathf.Min(count - 1, i + 1)];
            Vector3 t = Flat(b - a);
            tangents.Add(t.sqrMagnitude > 1e-6f ? t.normalized : (i > 0 ? tangents[i - 1] : Vector3.forward));
        }
    }

    int SegmentAt(float s)
    {
        int count = distances.Count;
        if (count < 2) return 0;
        if (s <= 0f) return 0;
        if (s >= distances[count - 1]) return count - 2;
        int lo = 0, hi = count - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (distances[mid] <= s) lo = mid; else hi = mid;
        }
        return lo;
    }

    public Vector3 PointAt(float s)
    {
        if (points.Count == 0) return Vector3.zero;
        if (points.Count == 1) return points[0];
        int i = SegmentAt(s);
        float span = distances[i + 1] - distances[i];
        float t = span > 1e-5f ? (s - distances[i]) / span : 0f;
        if (s > Length) // extrapolate a little past the end along the last segment
            return points[i + 1] + tangents[i + 1] * (s - Length);
        return Vector3.LerpUnclamped(points[i], points[i + 1], Mathf.Max(0f, t));
    }

    public Vector3 TangentAt(float s)
    {
        if (tangents.Count == 0) return Vector3.forward;
        if (tangents.Count == 1) return tangents[0];
        int i = SegmentAt(s);
        float span = distances[i + 1] - distances[i];
        float t = span > 1e-5f ? Mathf.Clamp01((s - distances[i]) / span) : 0f;
        Vector3 tangent = Vector3.Slerp(tangents[i], tangents[i + 1], t);
        return tangent.sqrMagnitude > 1e-6f ? tangent.normalized : tangents[i];
    }

    /// <summary>Unit vector to the right of the direction of travel at <paramref name="s"/>.</summary>
    public Vector3 RightAt(float s) => Vector3.Cross(Vector3.up, TangentAt(s));

    /// <summary>A point <paramref name="lateral"/> metres to the right of the path at <paramref name="s"/>.</summary>
    public Vector3 OffsetPoint(float s, float lateral) => PointAt(s) + RightAt(s) * lateral;

    /// <summary>
    /// Which link the path is on at <paramref name="s"/>: link i's lane line gives
    /// i, the curve after link i gives ~i (a negative number).
    /// </summary>
    public int PieceAt(float s)
    {
        if (segmentLink.Count == 0) return 0;
        return segmentLink[Mathf.Min(segmentLink.Count - 1, SegmentAt(s))];
    }

    /// <summary>
    /// Nearest point on the path to <paramref name="position"/>, searching
    /// distances from hint-back to hint+ahead. Returns the distance along the
    /// path; <paramref name="lateral"/> is the signed offset to the right of it.
    /// </summary>
    public float Project(Vector3 position, float hint, float back, float ahead, out float lateral)
    {
        lateral = 0f;
        int count = points.Count;
        if (count == 0) return 0f;
        if (count == 1) { lateral = Vector3.Dot(Flat(position - points[0]), Vector3.Cross(Vector3.up, tangents[0])); return 0f; }

        int first = SegmentAt(hint - Mathf.Max(0f, back));
        int last = SegmentAt(hint + Mathf.Max(0f, ahead));
        float bestSqr = float.MaxValue, bestS = hint;
        Vector3 p = Flat(position);
        for (int i = first; i <= last; i++)
        {
            Vector3 a = Flat(points[i]), b = Flat(points[i + 1]);
            Vector3 ab = b - a;
            float lengthSqr = ab.sqrMagnitude;
            float t = lengthSqr > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / lengthSqr) : 0f;
            Vector3 closest = a + ab * t;
            float sqr = (p - closest).sqrMagnitude;
            if (sqr >= bestSqr) continue;
            bestSqr = sqr;
            bestS = distances[i] + (distances[i + 1] - distances[i]) * t;
        }
        // Past either end the projection runs along the end segment's line.
        if (bestS >= Length - 1e-3f) bestS = Length + Vector3.Dot(p - Flat(points[count - 1]), tangents[count - 1]);
        else if (bestS <= 1e-3f && first == 0) bestS = Mathf.Min(0f, Vector3.Dot(p - Flat(points[0]), tangents[0]));
        lateral = Vector3.Dot(p - Flat(PointAt(bestS)), RightAt(bestS));
        return bestS;
    }

    /// <summary>
    /// The fastest speed (m/s) a vehicle at <paramref name="s"/> may go and still
    /// slow to every curve within <paramref name="lookahead"/> metres at
    /// <paramref name="braking"/> m/s², taking each curve at
    /// <paramref name="lateralAcceleration"/>.
    /// </summary>
    public float CurveSpeed(float s, float lookahead, float lateralAcceleration, float braking)
    {
        int count = points.Count;
        if (count < 3) return float.PositiveInfinity;
        int first = Mathf.Max(1, SegmentAt(s));
        float limit = float.PositiveInfinity;
        for (int i = first; i < count - 1; i++)
        {
            float distance = distances[i] - s;
            if (distance > lookahead) break;
            float curvature = CurvatureAt(i);
            if (curvature < 1e-4f) continue;
            float corner = TrafficRules.CurveSpeed(curvature, lateralAcceleration);
            limit = Mathf.Min(limit, TrafficRules.SpeedToSlowTo(corner, Mathf.Max(0f, distance), braking));
        }
        return limit;
    }

    /// <summary>Curvature (1/m) at point <paramref name="i"/>, from the turn between its two segments.</summary>
    public float CurvatureAt(int i)
    {
        if (i <= 0 || i >= points.Count - 1) return 0f;
        // Short curve samples sit next to longer lane-line samples; measure the
        // turn over at least a few metres so a joint does not read as a hairpin.
        int a = i - 1, b = i + 1;
        while (a > 0 && distances[i] - distances[a] < 2.5f) a--;
        while (b < points.Count - 1 && distances[b] - distances[i] < 2.5f) b++;
        Vector3 inDir = Flat(points[i] - points[a]), outDir = Flat(points[b] - points[i]);
        float span = (distances[b] - distances[a]) * .5f;
        if (span < .1f || inDir.sqrMagnitude < 1e-6f || outDir.sqrMagnitude < 1e-6f) return 0f;
        return Vector3.Angle(inDir, outDir) * Mathf.Deg2Rad / span;
    }

    /// <summary>Signed curvature at distance <paramref name="s"/>, 1/m, positive bending right, measured over a few metres.</summary>
    public float SignedCurvatureAt(float s, float span = 2f)
    {
        if (points.Count < 2) return 0f;
        Vector3 before = TangentAt(s - span), after = TangentAt(s + span);
        return Vector3.SignedAngle(before, after, Vector3.up) * Mathf.Deg2Rad / (2f * span);
    }

    /// <summary>Total heading change in degrees between two distances.</summary>
    public float HeadingChange(float from, float to)
    {
        if (points.Count < 2 || to <= from) return 0f;
        float total = 0f;
        Vector3 previous = TangentAt(from);
        for (float s = from + 3f; s < to; s += 3f)
        {
            Vector3 tangent = TangentAt(s);
            total += Vector3.Angle(previous, tangent);
            previous = tangent;
        }
        total += Vector3.Angle(previous, TangentAt(to));
        return total;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
}
