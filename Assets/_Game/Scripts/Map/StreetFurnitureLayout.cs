using System.Collections.Generic;
using UnityEngine;
using Item = StreetFurnitureCatalog.Item;

/// <summary>
/// Decides where street furniture stands: lamp posts along every lit road, and
/// the regulatory and warning signs a driver would expect from the road network
/// itself (STOP or GIVE WAY on the minor approach to a bigger road, roundabout
/// warnings, banned and mandatory turns at one-way streets, speed limits, bend
/// warnings, KEEP LEFT at median noses, merges at slip roads).
///
/// Pure: it reads OSM ways and their world-space points and writes
/// <see cref="Placement"/>s. Nothing here touches the scene, so every rule can be
/// checked in an EditMode test. <see cref="StreetFurnitureStreamer"/> filters the
/// plan against roads and buildings and instantiates it near the camera.
/// </summary>
public static class StreetFurnitureLayout
{
    public struct Placement
    {
        public Item item;
        /// <summary>Foot of the prop, in road-set space (world space when the roads were built).</summary>
        public Vector3 position;
        public Quaternion rotation;
        public float scale;
        /// <summary>Mirror across local X. A bend-right board mirrored is a bend-left board.</summary>
        public bool mirror;
        public long wayId;
        /// <summary>Stands inside its own way's ribbon (a median lamp or a KEEP LEFT nose).</summary>
        public bool onMedian;
        /// <summary>Controls a junction approach (STOP, GIVE WAY). Withdrawn where a signal stands.</summary>
        public bool junctionControl;
    }

    // ---------------------------------------------------------------- tuning

    public const float LampSetback = 0.9f;
    public const float SignSetback = 0.7f;
    /// <summary>No lamp stands closer than this to a junction node, so poles never land in a crossing.</summary>
    public const float LampJunctionClearance = 11f;
    /// <summary>
    /// Distance from the edge of the crossing road to the STOP or GIVE WAY board.
    /// Junction distances are measured from that edge, not from the node: a
    /// 6 m offset from the centre of a primary road is still on its asphalt.
    /// </summary>
    public const float ControlSignDistance = 4f;
    public const float TurnSignDistance = 12f;
    public const float RoundaboutWarningDistance = 45f;
    public const float SpeedSignAfterStart = 20f;
    public const float SpeedSignRepeat = 700f;
    public const float BendWindow = 50f;
    public const float BendThresholdDegrees = 45f;
    public const float BendWarningDistance = 60f;
    public const float MergeWarningDistance = 60f;
    public const float MinimumApproachLength = 14f;
    public const float ResidentialLampScale = 0.85f;

    // ---------------------------------------------------------------- road classes

    /// <summary>
    /// Priority of a road class. A link ranks one below its parent, so a slip road
    /// yields to the motorway it joins.
    /// </summary>
    public static int Rank(string highway)
    {
        switch (highway)
        {
            case "motorway": return 7;
            case "trunk": return 6;
            case "primary": return 5;
            case "motorway_link": return 6;
            case "secondary": return 4;
            case "trunk_link": return 5;
            case "primary_link": return 4;
            case "tertiary": return 3;
            case "secondary_link": return 3;
            case "tertiary_link": return 2;
            case "unclassified":
            case "residential": return 2;
            case "living_street":
            case "service":
            case "busway": return 1;
            default: return 0;
        }
    }

    static bool IsLink(string highway) => highway != null && highway.EndsWith("_link");

    static string BaseClass(string highway)
        => IsLink(highway) ? highway.Substring(0, highway.Length - "_link".Length) : highway;

    /// <summary>A two-way way that carries a central barrier, i.e. a divided road drawn as one ribbon.</summary>
    public static bool HasCentralMedian(OSMWay way)
        => way != null && !way.IsOneWay() && way.ShouldGenerateMedianBarrier();

    static string Tag(OSMWay way, string key)
        => way?.tags != null && way.tags.TryGetValue(key, out var value) ? value?.Trim().ToLowerInvariant() : null;

    static bool IsUnpaved(OSMWay way)
    {
        string surface = Tag(way, "surface");
        if (surface == null) return way.GetRoadType() == "track";
        return surface == "unpaved" || surface == "dirt" || surface == "earth" || surface == "ground" ||
               surface == "gravel" || surface == "fine_gravel" || surface == "compacted" || surface == "mud" ||
               surface == "sand" || surface == "grass" || surface == "pebblestone";
    }

    static bool IsRough(OSMWay way)
    {
        string smoothness = Tag(way, "smoothness");
        return smoothness == "bad" || smoothness == "very_bad" || smoothness == "horrible" ||
               smoothness == "very_horrible" || smoothness == "impassable";
    }

    static bool IsSlipperySurface(OSMWay way)
    {
        string surface = Tag(way, "surface");
        return surface == "sett" || surface == "cobblestone" || surface == "unhewn_cobblestone" ||
               surface == "mud" || surface == "grass" || surface == "sand";
    }

    // ---------------------------------------------------------------- lamps

    public enum LampSide { None, Nearside, BothStaggered, Median }

    public struct LampRule
    {
        public Item item;
        public LampSide side;
        public float spacing;
        public float scale;
    }

    /// <summary>
    /// Which lamp, on which side, how far apart. <c>lit=no</c> and unpaved roads
    /// stay dark unless tagged <c>lit=yes</c>; yards and tracks stay dark.
    /// </summary>
    public static LampRule LampRuleFor(OSMWay way)
    {
        var none = new LampRule { side = LampSide.None };
        if (way == null || !way.IsRoad()) return none;

        string lit = Tag(way, "lit");
        if (lit == "no") return none;
        bool forcedLit = lit == "yes" || lit == "24/7" || lit == "automatic";

        string highway = way.GetRoadType();
        string baseClass = BaseClass(highway);
        bool median = HasCentralMedian(way);
        bool oneWay = way.IsOneWay();

        if (IsUnpaved(way) && !forcedLit) return none;

        switch (baseClass)
        {
            case "motorway":
            case "trunk":
                if (median) return new LampRule { item = Item.LampHighwayDouble, side = LampSide.Median, spacing = 42f, scale = 1f };
                if (oneWay || IsLink(highway))
                    return new LampRule { item = Item.LampHighwaySingle, side = LampSide.Nearside, spacing = 40f, scale = 1f };
                return new LampRule { item = Item.LampHighwaySingle, side = LampSide.BothStaggered, spacing = 44f, scale = 1f };

            case "primary":
            case "secondary":
                if (median) return new LampRule { item = Item.LampDoubleArm, side = LampSide.Median, spacing = 34f, scale = 1f };
                if (way.GetRoadWidth() >= 11f && !oneWay)
                    return new LampRule { item = Item.LampSingleArm, side = LampSide.BothStaggered, spacing = 36f, scale = 1f };
                return new LampRule { item = Item.LampSingleArm, side = LampSide.Nearside, spacing = 34f, scale = 1f };

            case "tertiary":
                return new LampRule { item = Item.LampCityDouble, side = LampSide.Nearside, spacing = 38f, scale = 1f };

            case "residential":
            case "unclassified":
            case "living_street":
                return new LampRule { item = Item.LampSingleArm, side = LampSide.Nearside, spacing = 42f, scale = ResidentialLampScale };

            default:
                // Service roads, tracks and anything unknown are only lit when the map says so.
                return forcedLit
                    ? new LampRule { item = Item.LampSingleArm, side = LampSide.Nearside, spacing = 40f, scale = ResidentialLampScale }
                    : none;
        }
    }

    // ---------------------------------------------------------------- junction topology

    /// <summary>One road leaving a node.</summary>
    public struct Leg
    {
        public long wayId;
        public int rank;
        /// <summary>Horizontal unit vector from the node toward the next node of this leg.</summary>
        public Vector3 direction;
        /// <summary>Traffic may drive from the node along this leg.</summary>
        public bool canExit;
        public bool roundabout;
        public bool oneWay;
        public bool median;
        public bool link;
        /// <summary>Half the asphalt width of this leg's way.</summary>
        public float halfWidth;
    }

    /// <summary>Every road leg at every node of a road set.</summary>
    public sealed class NodeIndex
    {
        readonly Dictionary<long, List<Leg>> legs = new();

        public int NodeCount => legs.Count;

        public IReadOnlyList<Leg> LegsAt(long nodeId)
            => legs.TryGetValue(nodeId, out var list) ? list : (IReadOnlyList<Leg>)System.Array.Empty<Leg>();

        public int LegCount(long nodeId) => legs.TryGetValue(nodeId, out var list) ? list.Count : 0;

        /// <summary>Half width of the widest other road at a node: where its asphalt ends, seen from <paramref name="wayId"/>.</summary>
        public float CrossingHalfWidth(long nodeId, long wayId)
        {
            float widest = 0f;
            if (legs.TryGetValue(nodeId, out var list))
                foreach (var leg in list)
                    if (leg.wayId != wayId) widest = Mathf.Max(widest, leg.halfWidth);
            return widest;
        }

        /// <summary>Junction: three or more road legs meet (a plain way split has two).</summary>
        public bool IsJunction(long nodeId) => LegCount(nodeId) >= 3;

        /// <summary>
        /// Builds the index. <paramref name="positionOf"/> returns a node's world
        /// position or null if it is unknown (outside the loaded area).
        /// </summary>
        public static NodeIndex Build(IEnumerable<OSMWay> ways, System.Func<long, Vector3?> positionOf)
        {
            var index = new NodeIndex();
            if (ways == null || positionOf == null) return index;

            foreach (var way in ways)
            {
                if (way == null || !way.IsRoad() || way.nodeRefs == null || way.nodeRefs.Count < 2) continue;
                string highway = way.GetRoadType();
                int rank = Rank(highway);
                int dirSign = way.GetOneWayDirectionSign();
                bool oneWay = way.IsOneWay();
                if (oneWay && dirSign == 0) dirSign = 1;
                bool roundabout = Tag(way, "junction") == "roundabout" || Tag(way, "junction") == "circular";
                bool median = HasCentralMedian(way);
                bool link = IsLink(highway);
                float halfWidth = way.GetRoadWidth() * 0.5f;

                int count = way.nodeRefs.Count;
                for (int i = 0; i < count; i++)
                {
                    long nodeId = way.nodeRefs[i];
                    Vector3? here = positionOf(nodeId);
                    if (!here.HasValue) continue;

                    // A leg toward the previous node and one toward the next. A closed
                    // way's first and last node are the same node, so each end adds the
                    // one leg it has and the node still ends up with two.
                    for (int step = -1; step <= 1; step += 2)
                    {
                        int j = i + step;
                        if (j < 0 || j >= count) continue;
                        Vector3? there = positionOf(way.nodeRefs[j]);
                        if (!there.HasValue) continue;
                        Vector3 direction = there.Value - here.Value;
                        direction.y = 0f;
                        if (direction.sqrMagnitude < 1e-6f) continue;

                        bool canExit = !oneWay || step == dirSign;
                        if (!index.legs.TryGetValue(nodeId, out var list))
                            index.legs[nodeId] = list = new List<Leg>(4);
                        list.Add(new Leg
                        {
                            wayId = way.id, rank = rank, direction = direction.normalized, canExit = canExit,
                            roundabout = roundabout, oneWay = oneWay, median = median, link = link,
                            halfWidth = halfWidth
                        });
                    }
                }
            }
            return index;
        }
    }

    // ---------------------------------------------------------------- polyline

    /// <summary>A way's points with arc length, for "N metres before the node" placement.</summary>
    sealed class Polyline
    {
        public readonly List<Vector3> points;
        public readonly float[] s;
        public float Length => s[s.Length - 1];

        public Polyline(IList<Vector3> source)
        {
            points = new List<Vector3>(source);
            s = new float[points.Count];
            for (int i = 1; i < points.Count; i++)
                s[i] = s[i - 1] + Flat(points[i] - points[i - 1]).magnitude;
        }

        public void Sample(float distance, out Vector3 point, out Vector3 tangent)
        {
            distance = Mathf.Clamp(distance, 0f, Length);
            int i = 1;
            while (i < points.Count - 1 && s[i] < distance) i++;
            float segment = Mathf.Max(1e-4f, s[i] - s[i - 1]);
            float t = Mathf.Clamp01((distance - s[i - 1]) / segment);
            point = Vector3.Lerp(points[i - 1], points[i], t);
            tangent = Flat(points[i] - points[i - 1]);
            if (tangent.sqrMagnitude < 1e-8f) tangent = Vector3.forward;
            tangent.Normalize();
        }
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    /// <summary>Right of travel, horizontally.</summary>
    static Vector3 RightOf(Vector3 travel) => Vector3.Cross(Vector3.up, travel).normalized;

    /// <summary>The kerb a driver passes on their own side: the left one where traffic keeps left.</summary>
    public static Vector3 NearsideOf(Vector3 travel, bool leftTraffic)
        => leftTraffic ? -RightOf(travel) : RightOf(travel);

    /// <summary>A rotation that turns local +X onto <paramref name="direction"/> while staying upright.</summary>
    public static Quaternion ArmToward(Vector3 direction)
    {
        direction = Flat(direction);
        if (direction.sqrMagnitude < 1e-8f) return Quaternion.identity;
        direction.Normalize();
        return Quaternion.LookRotation(Vector3.Cross(direction, Vector3.up), Vector3.up);
    }

    // ---------------------------------------------------------------- planning

    public struct WayInput
    {
        public OSMWay way;
        /// <summary>The way's node positions, in road-set space, one per entry of <see cref="nodeIds"/>.</summary>
        public IList<Vector3> points;
        public IList<long> nodeIds;
        public float width;
        public bool leftTraffic;
    }

    /// <summary>Lamps and signs for one way. Appends to <paramref name="output"/>.</summary>
    public static void Plan(in WayInput input, NodeIndex nodes, List<Placement> output)
    {
        if (input.way == null || input.points == null || input.points.Count < 2 || output == null) return;
        if (input.nodeIds != null && input.nodeIds.Count != input.points.Count) return;
        var line = new Polyline(input.points);
        if (line.Length < 1f) return;

        PlanLamps(input, line, nodes, output);
        if (nodes != null && input.nodeIds != null)
        {
            PlanJunctionSigns(input, line, nodes, output);
            PlanWayEndSigns(input, line, nodes, output);
            PlanCornerBollards(input, nodes, output);
        }
        PlanSpeedSigns(input, line, output);
        PlanBendWarnings(input, line, output);
        PlanSurfaceWarnings(input, line, output);
    }

    public static void PlanLamps(in WayInput input, List<Placement> output, NodeIndex nodes = null)
    {
        if (input.points == null || input.points.Count < 2) return;
        PlanLamps(input, new Polyline(input.points), nodes, output);
    }

    static void PlanLamps(in WayInput input, Polyline line, NodeIndex nodes, List<Placement> output)
    {
        LampRule rule = LampRuleFor(input.way);
        if (rule.side == LampSide.None || line.Length < 20f) return;

        // Arc length of every junction node on this way, so poles keep out of crossings.
        var junctions = new List<(float s, float clearance)>();
        if (nodes != null && input.nodeIds != null)
            for (int i = 0; i < input.nodeIds.Count; i++)
                if (nodes.IsJunction(input.nodeIds[i]))
                    junctions.Add((line.s[i], Mathf.Max(LampJunctionClearance, nodes.CrossingHalfWidth(input.nodeIds[i], input.way.id) + 4f)));

        float halfWidth = input.width * 0.5f;
        float spacing = Mathf.Max(12f, rule.spacing);
        int index = 0;
        for (float distance = spacing * 0.5f; distance < line.Length - 4f; distance += spacing * (rule.side == LampSide.BothStaggered ? 0.5f : 1f), index++)
        {
            bool nearJunction = false;
            foreach (var junction in junctions)
                if (Mathf.Abs(junction.s - distance) < junction.clearance) { nearJunction = true; break; }
            if (nearJunction) continue;

            line.Sample(distance, out Vector3 centre, out Vector3 travel);
            Vector3 nearside = NearsideOf(travel, input.leftTraffic);

            if (rule.side == LampSide.Median)
            {
                // Double-arm mast on the centre line, arms out over both carriageways.
                output.Add(new Placement
                {
                    item = rule.item, position = centre, rotation = ArmToward(RightOf(travel)),
                    scale = rule.scale, wayId = input.way.id, onMedian = true
                });
                continue;
            }

            // Staggered lamps alternate kerbs; single-side lamps stand on the nearside
            // of the way's own direction so a split street keeps its row.
            Vector3 side = rule.side == LampSide.BothStaggered && (index & 1) == 1 ? -nearside : nearside;
            output.Add(new Placement
            {
                item = rule.item, position = centre + side * (halfWidth + LampSetback),
                rotation = ArmToward(-side), scale = rule.scale, wayId = input.way.id
            });
        }
    }

    /// <summary>
    /// Signs on each approach to a junction along this way: who yields, and which
    /// turns a one-way street forbids.
    /// </summary>
    static void PlanJunctionSigns(in WayInput input, Polyline line, NodeIndex nodes, List<Placement> output)
    {
        OSMWay way = input.way;
        int rank = Rank(way.GetRoadType());
        if (rank < 1) return;
        bool roundaboutWay = Tag(way, "junction") == "roundabout" || Tag(way, "junction") == "circular";
        if (roundaboutWay) return; // traffic on the ring has priority; its entries carry the signs

        int dirSign = way.GetOneWayDirectionSign();
        if (way.IsOneWay() && dirSign == 0) dirSign = 1;

        for (int i = 0; i < input.nodeIds.Count; i++)
        {
            long nodeId = input.nodeIds[i];
            if (!nodes.IsJunction(nodeId)) continue;

            // Arriving forward (from the previous node) and backward (from the next one).
            for (int travel = 1; travel >= -1; travel -= 2)
            {
                if (dirSign != 0 && travel != dirSign) continue;
                bool hasApproach = travel > 0 ? i > 0 : i < input.nodeIds.Count - 1;
                if (!hasApproach) continue;

                float nodeS = line.s[i];
                float approachLength = travel > 0 ? nodeS - PreviousJunctionS(input, line, nodes, i) : NextJunctionS(input, line, nodes, i) - nodeS;
                if (approachLength < MinimumApproachLength) continue;

                line.Sample(nodeS - travel * 1f, out _, out Vector3 tangent);
                Vector3 arrival = tangent * travel;
                // Measure from where the crossing road's asphalt ends.
                float edge = nodes.CrossingHalfWidth(nodeId, input.way.id);
                PlanApproach(input, line, nodes, output, nodeId, nodeS - travel * edge, travel, arrival, rank, approachLength - edge);
            }
        }
    }

    static float PreviousJunctionS(in WayInput input, Polyline line, NodeIndex nodes, int i)
    {
        for (int j = i - 1; j >= 0; j--)
            if (nodes.IsJunction(input.nodeIds[j])) return line.s[j];
        return 0f;
    }

    static float NextJunctionS(in WayInput input, Polyline line, NodeIndex nodes, int i)
    {
        for (int j = i + 1; j < input.nodeIds.Count; j++)
            if (nodes.IsJunction(input.nodeIds[j])) return line.s[j];
        return line.Length;
    }

    static void PlanApproach(in WayInput input, Polyline line, NodeIndex nodes, List<Placement> output,
        long nodeId, float edgeS, int travel, Vector3 arrival, int rank, float approachLength)
    {
        var legs = nodes.LegsAt(nodeId);
        int bestOther = 0;
        bool roundabout = false;
        bool joinsMajorAsLink = false;
        foreach (var leg in legs)
        {
            if (leg.wayId == input.way.id) continue;
            bestOther = Mathf.Max(bestOther, leg.rank);
            roundabout |= leg.roundabout;
            joinsMajorAsLink |= leg.rank >= 6 && !leg.link;
        }

        // A slip road that runs into a motorway merges; it is not a junction with a STOP line.
        if (IsLink(input.way.GetRoadType()) && joinsMajorAsLink)
        {
            if (approachLength >= MergeWarningDistance + 10f)
                AddSign(input, line, output, Item.SignMerge, edgeS - travel * MergeWarningDistance, travel, false);
            return;
        }

        if (roundabout)
        {
            AddSign(input, line, output, Item.SignGiveWay, edgeS - travel * ControlSignDistance, travel, true);
            if (approachLength >= RoundaboutWarningDistance + 10f)
                AddSign(input, line, output, Item.SignRoundabout, edgeS - travel * RoundaboutWarningDistance, travel, false);
            return;
        }

        if (bestOther > rank)
        {
            Item control = bestOther >= 5 ? Item.SignStop : Item.SignGiveWay;
            AddSign(input, line, output, control, edgeS - travel * ControlSignDistance, travel, true);
        }

        if (approachLength >= TurnSignDistance + 4f && TryTurnRestriction(input, legs, nodeId, arrival, out Item turnSign))
            AddSign(input, line, output, turnSign, edgeS - travel * TurnSignDistance, travel, false);
    }

    /// <summary>
    /// Turns a one-way street forbids from this approach. Only left or only right
    /// allowed (and no straight on) is a mandatory-turn sign; one side wholly
    /// against the flow of its one-way streets is a banned-turn sign.
    /// </summary>
    public static bool TryTurnRestriction(in WayInput input, IReadOnlyList<Leg> legs, long nodeId, Vector3 arrival, out Item sign)
    {
        sign = default;
        if (legs == null) return false;
        arrival = Flat(arrival);
        if (arrival.sqrMagnitude < 1e-8f) return false;
        arrival.Normalize();

        int leftAllowed = 0, leftBanned = 0, rightAllowed = 0, rightBanned = 0, straightAllowed = 0;
        foreach (var leg in legs)
        {
            if (leg.rank < 1) continue;
            // The leg we arrive on points back where we came from: that is a U-turn.
            if (leg.wayId == input.way.id && Vector3.Dot(leg.direction, arrival) < -0.7f) continue;

            float angle = Vector3.SignedAngle(arrival, leg.direction, Vector3.up);
            if (Mathf.Abs(angle) < 30f) { if (leg.canExit) straightAllowed++; continue; }
            if (Mathf.Abs(angle) > 160f) continue;
            if (angle > 0f) { if (leg.canExit) rightAllowed++; else rightBanned++; }
            else { if (leg.canExit) leftAllowed++; else leftBanned++; }
        }

        if (straightAllowed == 0 && leftAllowed > 0 && rightAllowed == 0 && rightBanned > 0) { sign = Item.SignTurnLeft; return true; }
        if (straightAllowed == 0 && rightAllowed > 0 && leftAllowed == 0 && leftBanned > 0) { sign = Item.SignTurnRight; return true; }
        if (leftBanned > 0 && leftAllowed == 0 && (rightAllowed > 0 || straightAllowed > 0)) { sign = Item.SignNoLeftTurn; return true; }
        if (rightBanned > 0 && rightAllowed == 0 && (leftAllowed > 0 || straightAllowed > 0)) { sign = Item.SignNoRightTurn; return true; }
        return false;
    }

    /// <summary>
    /// Signs at the ends of a way: KEEP LEFT where a median begins, TWO-WAY where
    /// a one-way street opens out, and the parking sign at a car park aisle.
    /// </summary>
    static void PlanWayEndSigns(in WayInput input, Polyline line, NodeIndex nodes, List<Placement> output)
    {
        OSMWay way = input.way;
        int last = input.nodeIds.Count - 1;
        if (line.Length < 30f) return;

        if (HasCentralMedian(way))
        {
            for (int end = 0; end <= 1; end++)
            {
                long nodeId = input.nodeIds[end == 0 ? 0 : last];
                bool medianContinues = false;
                foreach (var leg in nodes.LegsAt(nodeId))
                    if (leg.wayId != way.id && leg.median) { medianContinues = true; break; }
                if (medianContinues) continue;

                int travel = end == 0 ? 1 : -1;
                float nose = nodes.CrossingHalfWidth(nodeId, way.id) + 2f;
                if (nose * 2f > line.Length) continue;
                float distance = end == 0 ? nose : line.Length - nose;
                line.Sample(distance, out Vector3 centre, out Vector3 tangent);
                // The keep-left board points traffic to the left of the nose; where
                // traffic keeps right the same board is mirrored.
                output.Add(new Placement
                {
                    item = Item.SignKeepLeft, position = centre, rotation = Quaternion.LookRotation(tangent * travel, Vector3.up),
                    scale = 1f, mirror = !input.leftTraffic, wayId = way.id, onMedian = true
                });
            }
        }

        if (!way.IsOneWay() && Rank(way.GetRoadType()) >= 2)
        {
            for (int end = 0; end <= 1; end++)
            {
                long nodeId = input.nodeIds[end == 0 ? 0 : last];
                var legs = nodes.LegsAt(nodeId);
                if (legs.Count != 2) continue;
                bool fromOneWay = false;
                foreach (var leg in legs)
                    if (leg.wayId != way.id && leg.oneWay && !leg.canExit) fromOneWay = true;
                if (!fromOneWay) continue;
                int travel = end == 0 ? 1 : -1;
                AddSign(input, line, output, Item.SignTwoWay, end == 0 ? 15f : line.Length - 15f, travel, false);
            }
        }

        if (way.GetRoadType() == "service" && Tag(way, "service") == "parking_aisle")
            AddSign(input, line, output, Item.SignParking, 5f, way.IsOneWay() && way.GetOneWayDirectionSign() < 0 ? -1 : 1, false);
    }

    static void PlanSpeedSigns(in WayInput input, Polyline line, List<Placement> output)
    {
        OSMWay way = input.way;
        if (Rank(way.GetRoadType()) < 3) return;
        if (!way.TryGetSpeedLimitKmh(out float limit)) return;
        Item sign;
        if (Mathf.Abs(limit - 30f) < 0.5f) sign = Item.SignSpeed30;
        else if (Mathf.Abs(limit - 40f) < 0.5f) sign = Item.SignSpeed40;
        else if (Mathf.Abs(limit - 50f) < 0.5f) sign = Item.SignSpeed50;
        else return; // no board in the packs for 60, 80 or 100

        if (line.Length < 120f) return;
        int dirSign = way.GetOneWayDirectionSign();
        if (way.IsOneWay() && dirSign == 0) dirSign = 1;

        for (float distance = SpeedSignAfterStart; distance < line.Length - 40f; distance += SpeedSignRepeat)
        {
            if (dirSign >= 0) AddSign(input, line, output, sign, distance, 1, false);
            if (dirSign <= 0) AddSign(input, line, output, sign, line.Length - distance, -1, false);
        }
    }

    /// <summary>
    /// Sharp curves on fast roads: more than 45 degrees of turn within 50 m on a
    /// road posted at 60 km/h or more, or any trunk road or motorway.
    /// </summary>
    static void PlanBendWarnings(in WayInput input, Polyline line, List<Placement> output)
    {
        OSMWay way = input.way;
        int rank = Rank(way.GetRoadType());
        bool fast = way.TryGetSpeedLimitKmh(out float limit) ? limit >= 60f : rank >= 6;
        if (!fast || line.Length < BendWindow + BendWarningDistance) return;

        var bends = FindBends(line.points);
        int dirSign = way.GetOneWayDirectionSign();
        if (way.IsOneWay() && dirSign == 0) dirSign = 1;
        bool overtakingRisk = !way.IsOneWay() && !HasCentralMedian(way) && rank >= 4;

        foreach (var (start, end, turn) in bends)
        {
            // Bend right going forward is a bend left coming back.
            if (dirSign >= 0 && start - BendWarningDistance >= 10f)
            {
                AddSign(input, line, output, Item.SignBendRight, start - BendWarningDistance, 1, false, mirror: turn < 0f);
                if (overtakingRisk && start - BendWarningDistance - 25f >= 10f)
                    AddSign(input, line, output, Item.SignNoOvertaking, start - BendWarningDistance - 25f, 1, false);
            }
            if (dirSign <= 0 && end + BendWarningDistance <= line.Length - 10f)
            {
                AddSign(input, line, output, Item.SignBendRight, end + BendWarningDistance, -1, false, mirror: turn > 0f);
                if (overtakingRisk && end + BendWarningDistance + 25f <= line.Length - 10f)
                    AddSign(input, line, output, Item.SignNoOvertaking, end + BendWarningDistance + 25f, -1, false);
            }
        }
    }

    /// <summary>
    /// Curves along a polyline as (start, end, signed turn in degrees, positive =
    /// right). Each curve is reported once; a following curve must start at
    /// least 100 m after the previous one ends.
    /// </summary>
    public static List<(float start, float end, float turn)> FindBends(IList<Vector3> points)
    {
        var bends = new List<(float, float, float)>();
        if (points == null || points.Count < 3) return bends;
        var line = new Polyline(points);
        int count = points.Count;

        float resumeAt = 0f;
        for (int i = 1; i < count - 1; i++)
        {
            if (line.s[i] < resumeAt) continue;
            // Sum the corners within the window, so a curve drawn as several
            // shallow corners counts as the one bend a driver feels.
            float turn = 0f;
            int last = i;
            for (int j = i; j < count - 1 && line.s[j] - line.s[i] <= BendWindow; j++)
            {
                Vector3 a = Flat(points[j] - points[j - 1]);
                Vector3 b = Flat(points[j + 1] - points[j]);
                if (a.sqrMagnitude < 1e-6f || b.sqrMagnitude < 1e-6f) continue;
                float corner = Vector3.SignedAngle(a, b, Vector3.up);
                turn += corner;
                if (Mathf.Abs(corner) > 0.5f) last = j;
            }
            if (Mathf.Abs(turn) < BendThresholdDegrees) continue;

            bends.Add((line.s[i], line.s[last], turn));
            resumeAt = line.s[last] + 100f;
        }
        return bends;
    }

    /// <summary>UNEVEN ROAD at the entries of rough or unpaved roads, SLIPPERY on setts, mud and grass.</summary>
    static void PlanSurfaceWarnings(in WayInput input, Polyline line, List<Placement> output)
    {
        OSMWay way = input.way;
        if (Rank(way.GetRoadType()) < 1 || line.Length < 40f) return;
        Item? sign = IsSlipperySurface(way) ? Item.SignSlippery
                   : IsUnpaved(way) || IsRough(way) ? Item.SignUnevenRoad
                   : (Item?)null;
        if (!sign.HasValue) return;

        int dirSign = way.GetOneWayDirectionSign();
        if (way.IsOneWay() && dirSign == 0) dirSign = 1;
        if (dirSign >= 0) AddSign(input, line, output, sign.Value, 8f, 1, false);
        if (dirSign <= 0) AddSign(input, line, output, sign.Value, line.Length - 8f, -1, false);
    }

    static void AddSign(in WayInput input, Polyline line, List<Placement> output, Item item, float distance,
        int travel, bool junctionControl, bool mirror = false)
    {
        if (distance < 0f || distance > line.Length) return;
        line.Sample(distance, out Vector3 centre, out Vector3 tangent);
        Vector3 direction = tangent * travel;
        Vector3 nearside = NearsideOf(direction, input.leftTraffic);
        output.Add(new Placement
        {
            item = item,
            position = centre + nearside * (input.width * 0.5f + SignSetback),
            // Boards face local -Z: pointing +Z along travel turns the face toward the driver.
            rotation = Quaternion.LookRotation(direction, Vector3.up),
            scale = 1f, mirror = mirror, wayId = input.way.id, junctionControl = junctionControl
        });
    }

    // ---------------------------------------------------------------- road works

    /// <summary>
    /// A lane closure on the nearside lane: ROAD WORKS well ahead, a taper of cones
    /// into the lane, then jersey barriers along the closed stretch.
    /// <paramref name="kerb"/> is the nearside kerb point where the closure starts.
    /// </summary>
    public static List<Placement> PlanWorkZone(Vector3 kerb, Vector3 travel, float laneWidth, bool leftTraffic, float length = 40f)
    {
        var output = new List<Placement>();
        travel = Flat(travel);
        if (travel.sqrMagnitude < 1e-6f) return output;
        travel.Normalize();
        Vector3 inward = -NearsideOf(travel, leftTraffic);
        Quaternion facing = Quaternion.LookRotation(travel, Vector3.up);
        laneWidth = Mathf.Clamp(laneWidth, 2.6f, 4.2f);

        output.Add(new Placement { item = Item.SignRoadWorks, position = kerb - travel * 70f - inward * SignSetback, rotation = facing, scale = 1f });

        // Cone taper: from the kerb into the lane over 18 m.
        const int taperCones = 7;
        for (int i = 0; i < taperCones; i++)
        {
            float t = i / (float)(taperCones - 1);
            Vector3 p = kerb - travel * (18f * (1f - t)) + inward * (0.4f + t * (laneWidth - 0.5f));
            output.Add(new Placement { item = Item.Cone, position = p, rotation = facing, scale = 1f });
        }

        // Jersey barriers end to end along the closed lane, then cones to close it.
        for (float d = 2f; d <= length; d += 5.5f)
            output.Add(new Placement { item = Item.JerseyBarrier, position = kerb + travel * d + inward * (laneWidth - 0.4f), rotation = facing, scale = 1f });
        for (int i = 0; i < 3; i++)
        {
            Vector3 p = kerb + travel * (length + 3f + i * 1.5f) + inward * (laneWidth - 0.5f) * (1f - i / 3f);
            output.Add(new Placement { item = Item.Cone, position = p, rotation = facing, scale = 1f });
        }
        return output;
    }

    /// <summary>Bollards at the kerb on the corners of busy crossroads, keeping cars off the footway.</summary>
    public static void PlanCornerBollards(in WayInput input, NodeIndex nodes, List<Placement> output)
    {
        if (nodes == null || input.nodeIds == null || input.points == null || input.points.Count < 2) return;
        if (Rank(input.way.GetRoadType()) < 4) return;
        var line = new Polyline(input.points);
        for (int i = 0; i < input.nodeIds.Count; i++)
        {
            if (nodes.LegCount(input.nodeIds[i]) < 4) continue;
            for (int travel = 1; travel >= -1; travel -= 2)
            {
                float approach = travel > 0 ? line.s[i] : line.Length - line.s[i];
                float edge = nodes.CrossingHalfWidth(input.nodeIds[i], input.way.id);
                if (approach < edge + 12f) continue;
                for (int b = 0; b < 3; b++)
                {
                    float distance = line.s[i] - travel * (edge + 1.5f + b * 1.4f);
                    line.Sample(distance, out Vector3 centre, out Vector3 tangent);
                    Vector3 nearside = NearsideOf(tangent * travel, input.leftTraffic);
                    output.Add(new Placement
                    {
                        item = Item.Bollard, position = centre + nearside * (input.width * 0.5f + 0.45f),
                        rotation = Quaternion.LookRotation(tangent * travel, Vector3.up), scale = 1f, wayId = input.way.id
                    });
                }
            }
        }
    }
}
