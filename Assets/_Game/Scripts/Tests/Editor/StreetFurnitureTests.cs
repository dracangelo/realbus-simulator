using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Item = StreetFurnitureCatalog.Item;
using Layout = StreetFurnitureLayout;

/// <summary>
/// Street furniture: where lamps and signs go, the guardrail, the road surface
/// looks and the road-weather shader globals.
/// </summary>
public class StreetFurnitureTests
{
    // ------------------------------------------------------------------ helpers

    static OSMWay Way(long id, string highway, params long[] nodes)
    {
        var way = new OSMWay { id = id };
        way.nodeRefs.AddRange(nodes);
        way.tags["highway"] = highway;
        return way;
    }

    static Layout.WayInput Input(OSMWay way, Dictionary<long, Vector3> positions, bool leftTraffic = true)
        => new Layout.WayInput
        {
            way = way,
            points = way.nodeRefs.Select(id => positions[id]).ToList(),
            nodeIds = way.nodeRefs,
            width = way.GetRoadWidth(),
            leftTraffic = leftTraffic
        };

    static Layout.NodeIndex Index(Dictionary<long, Vector3> positions, params OSMWay[] ways)
        => Layout.NodeIndex.Build(ways, id => positions.TryGetValue(id, out var p) ? p : (Vector3?)null);

    static List<Layout.Placement> Plan(OSMWay way, Dictionary<long, Vector3> positions, Layout.NodeIndex index, bool leftTraffic = true)
    {
        var output = new List<Layout.Placement>();
        Layout.Plan(Input(way, positions, leftTraffic), index, output);
        return output;
    }

    /// <summary>A primary road running north through node 2, and the nodes either side.</summary>
    static Dictionary<long, Vector3> TJunction() => new()
    {
        [1] = new Vector3(0f, 0f, 0f),
        [2] = new Vector3(0f, 0f, 100f),
        [3] = new Vector3(0f, 0f, 200f),
        [4] = new Vector3(-100f, 0f, 100f),
        [5] = new Vector3(100f, 0f, 100f),
    };

    // ------------------------------------------------------------------ topology

    [Test]
    public void OverpassJsonKeepsRealNodeIdsSoWaysMeetAtJunctions()
    {
        const string json = "{\"elements\":[" +
            "{\"type\":\"way\",\"id\":1,\"tags\":{\"highway\":\"primary\"},\"nodes\":[10,11,12]," +
            "\"geometry\":[{\"lat\":-1.28,\"lon\":36.80},{\"lat\":-1.281,\"lon\":36.80},{\"lat\":-1.282,\"lon\":36.80}]}," +
            "{\"type\":\"way\",\"id\":2,\"tags\":{\"highway\":\"residential\"},\"nodes\":[20,11]," +
            "\"geometry\":[{\"lat\":-1.281,\"lon\":36.799},{\"lat\":-1.281,\"lon\":36.80}]}," +
            "{\"type\":\"way\",\"id\":3,\"tags\":{\"highway\":\"service\"}," +
            "\"geometry\":[{\"lat\":-1.29,\"lon\":36.81},{\"lat\":-1.291,\"lon\":36.81}]}]}";
        var data = OSMParser.ParseOverpassJson(json);

        Assert.That(data.ways.Count, Is.EqualTo(3));
        Assert.That(data.IsIntersectionNode(11), "the side street joins the primary at node 11");
        Assert.That(data.nodes.Count(n => n.id == 11), Is.EqualTo(1), "a shared node is stored once");
        Assert.That(data.ways[2].nodeRefs.All(id => id < 0), "a way without ids gets synthetic ones that cannot clash");

        var index = Layout.NodeIndex.Build(data.ways, id => data.nodeMap.TryGetValue(id, out var n)
            ? new Vector3((float)(n.lon * 111000.0), 0f, (float)(n.lat * 111000.0)) : (Vector3?)null);
        Assert.That(index.IsJunction(11));
        Assert.That(index.LegCount(11), Is.EqualTo(3));
    }

    // ------------------------------------------------------------------ ranks and lamp rules

    [Test]
    public void RoadRanksFollowTheHierarchyAndLinksYieldToTheirParent()
    {
        string[] order = { "motorway", "trunk", "primary", "secondary", "tertiary", "residential", "service" };
        for (int i = 1; i < order.Length; i++)
            Assert.That(Layout.Rank(order[i - 1]), Is.GreaterThan(Layout.Rank(order[i])), order[i]);
        Assert.That(Layout.Rank("motorway_link"), Is.LessThan(Layout.Rank("motorway")));
        Assert.That(Layout.Rank("footway"), Is.EqualTo(0));
    }

    [Test]
    public void LampRulesMatchTheRoadClass()
    {
        var divided = Way(1, "primary", 1, 2); divided.tags["lanes"] = "4";
        Assert.That(Layout.LampRuleFor(divided).item, Is.EqualTo(Item.LampDoubleArm));
        Assert.That(Layout.LampRuleFor(divided).side, Is.EqualTo(Layout.LampSide.Median));

        var motorway = Way(2, "motorway", 1, 2); motorway.tags["oneway"] = "yes";
        Assert.That(Layout.LampRuleFor(motorway).item, Is.EqualTo(Item.LampHighwaySingle));
        Assert.That(Layout.LampRuleFor(motorway).side, Is.EqualTo(Layout.LampSide.Nearside));

        Assert.That(Layout.LampRuleFor(Way(3, "tertiary", 1, 2)).item, Is.EqualTo(Item.LampCityDouble));

        var residential = Layout.LampRuleFor(Way(4, "residential", 1, 2));
        Assert.That(residential.item, Is.EqualTo(Item.LampSingleArm));
        Assert.That(residential.scale, Is.EqualTo(Layout.ResidentialLampScale));

        var dark = Way(5, "residential", 1, 2); dark.tags["lit"] = "no";
        Assert.That(Layout.LampRuleFor(dark).side, Is.EqualTo(Layout.LampSide.None));
        var murram = Way(6, "unclassified", 1, 2); murram.tags["surface"] = "dirt";
        Assert.That(Layout.LampRuleFor(murram).side, Is.EqualTo(Layout.LampSide.None));
        Assert.That(Layout.LampRuleFor(Way(7, "service", 1, 2)).side, Is.EqualTo(Layout.LampSide.None));
        var litYard = Way(8, "service", 1, 2); litYard.tags["lit"] = "yes";
        Assert.That(Layout.LampRuleFor(litYard).side, Is.EqualTo(Layout.LampSide.Nearside));
    }

    [Test]
    public void ResidentialLampsStandEvenlyOnTheNearsideKerbWithArmsOverTheRoad()
    {
        var positions = new Dictionary<long, Vector3> { [1] = Vector3.zero, [2] = new Vector3(0f, 0f, 300f) };
        var way = Way(1, "residential", 1, 2);
        var lamps = Plan(way, positions, Index(positions, way)).Where(p => StreetFurnitureCatalog.IsLamp(p.item)).ToList();

        Assert.That(lamps.Count, Is.EqualTo(7)); // 21 m, then every 42 m along 300 m
        float kerb = way.GetRoadWidth() * 0.5f + Layout.LampSetback;
        for (int i = 0; i < lamps.Count; i++)
        {
            // Travelling north with traffic on the left, the nearside kerb is to the west.
            Assert.That(lamps[i].position.x, Is.EqualTo(-kerb).Within(1e-3f));
            Vector3 arm = lamps[i].rotation * Vector3.right;
            Assert.That(arm.x, Is.EqualTo(1f).Within(1e-3f), "arm reaches over the road");
            Assert.That(arm.y, Is.EqualTo(0f).Within(1e-3f), "lamp stays upright");
            if (i > 0) Assert.That(lamps[i].position.z - lamps[i - 1].position.z, Is.EqualTo(42f).Within(1e-3f));
        }

        var right = Plan(way, positions, Index(positions, way), leftTraffic: false).Where(p => StreetFurnitureCatalog.IsLamp(p.item));
        Assert.That(right.All(p => p.position.x > 0f), "keep-right traffic puts the row on the east kerb");
    }

    [Test]
    public void LampsKeepOutOfJunctions()
    {
        var positions = TJunction();
        var main = Way(1, "residential", 1, 2, 3);
        var side = Way(2, "residential", 4, 2);
        var lamps = Plan(main, positions, Index(positions, main, side)).Where(p => StreetFurnitureCatalog.IsLamp(p.item));
        Assert.That(lamps, Is.Not.Empty);
        foreach (var lamp in lamps)
            Assert.That(Mathf.Abs(lamp.position.z - 100f), Is.GreaterThanOrEqualTo(Layout.LampJunctionClearance - 1e-3f));
    }

    [Test]
    public void MedianLampsStandOnTheCentreLineAndStaggeredLampsAlternate()
    {
        var positions = new Dictionary<long, Vector3> { [1] = Vector3.zero, [2] = new Vector3(0f, 0f, 300f) };
        var divided = Way(1, "trunk", 1, 2); divided.tags["lanes"] = "4";
        var median = Plan(divided, positions, Index(positions, divided)).Where(p => StreetFurnitureCatalog.IsLamp(p.item)).ToList();
        Assert.That(median, Is.Not.Empty);
        Assert.That(median.All(p => p.item == Item.LampHighwayDouble && p.onMedian && Mathf.Abs(p.position.x) < 1e-3f));

        var wide = Way(2, "trunk", 1, 2); wide.tags["lanes"] = "2";
        var staggered = Plan(wide, positions, Index(positions, wide)).Where(p => StreetFurnitureCatalog.IsLamp(p.item)).ToList();
        Assert.That(staggered.Count, Is.GreaterThan(4));
        for (int i = 1; i < staggered.Count; i++)
            Assert.That(Mathf.Sign(staggered[i].position.x), Is.Not.EqualTo(Mathf.Sign(staggered[i - 1].position.x)));
    }

    // ------------------------------------------------------------------ junction signs

    [Test]
    public void MinorRoadMeetingAPrimaryGetsAStopSignFacingTheApproachingDriver()
    {
        var positions = TJunction();
        var primary = Way(1, "primary", 1, 2, 3);
        var side = Way(2, "residential", 4, 2);
        var index = Index(positions, primary, side);

        var stop = Plan(side, positions, index).Where(p => p.item == Item.SignStop).ToList();
        Assert.That(stop.Count, Is.EqualTo(1));
        Assert.That(stop[0].junctionControl);
        float primaryEdge = primary.GetRoadWidth() * 0.5f;
        Assert.That(stop[0].position.x, Is.EqualTo(-(primaryEdge + Layout.ControlSignDistance)).Within(1e-3f),
            "measured from the primary's kerb, not its centre line");
        Assert.That(stop[0].position.z, Is.GreaterThan(100f), "left-hand traffic heading east keeps the north kerb");
        Vector3 face = stop[0].rotation * Vector3.back;
        Assert.That(face.x, Is.EqualTo(-1f).Within(1e-3f), "the board faces west, toward the driver");

        Assert.That(Plan(primary, positions, index).Any(p => p.item == Item.SignStop || p.item == Item.SignGiveWay), Is.False,
            "the major road has priority and no control sign");
    }

    [Test]
    public void MinorRoadMeetingATertiaryGivesWay()
    {
        var positions = TJunction();
        var tertiary = Way(1, "tertiary", 1, 2, 3);
        var side = Way(2, "residential", 4, 2);
        var signs = Plan(side, positions, Index(positions, tertiary, side));
        Assert.That(signs.Count(p => p.item == Item.SignGiveWay), Is.EqualTo(1));
        Assert.That(signs.Any(p => p.item == Item.SignStop), Is.False);
    }

    [Test]
    public void RoundaboutEntriesGiveWayAndAreAnnouncedAhead()
    {
        var positions = TJunction();
        var ring = Way(1, "primary", 1, 2, 3); ring.tags["junction"] = "roundabout"; ring.tags["oneway"] = "yes";
        var entry = Way(2, "secondary", 4, 2);
        var index = Index(positions, ring, entry);
        var signs = Plan(entry, positions, index);
        Assert.That(signs.Count(p => p.item == Item.SignGiveWay), Is.EqualTo(1));
        var warning = signs.Single(p => p.item == Item.SignRoundabout);
        Assert.That(warning.position.x, Is.EqualTo(-(ring.GetRoadWidth() * 0.5f + Layout.RoundaboutWarningDistance)).Within(1e-3f));
        Assert.That(Plan(ring, positions, index).Any(p => StreetFurnitureCatalog.IsSign(p.item)), Is.False,
            "traffic on the ring has priority");
    }

    [Test]
    public void OneWayStreetsProduceBannedAndMandatoryTurns()
    {
        var positions = TJunction();
        // The side road from the west ends at the T. North is to its left, south to its right.
        var side = Way(2, "residential", 4, 2);
        // A one-way street running south to north: from the junction it may only be driven north.
        var northbound = Way(1, "residential", 1, 2, 3); northbound.tags["oneway"] = "yes";
        Assert.That(Plan(side, positions, Index(positions, northbound, side)).Any(p => p.item == Item.SignTurnLeft),
            "only the left turn (north) is open");

        // Add a street straight on to the east: right is still against the flow, straight is fine.
        var east = Way(3, "residential", 2, 5);
        var signs = Plan(side, positions, Index(positions, northbound, side, east));
        Assert.That(signs.Any(p => p.item == Item.SignNoRightTurn));
        Assert.That(signs.Any(p => p.item == Item.SignTurnLeft), Is.False);

        // Two-way everywhere: no restriction at all.
        var twoWay = Way(1, "residential", 1, 2, 3);
        Assert.That(Plan(side, positions, Index(positions, twoWay, side)).Any(p =>
            p.item == Item.SignNoLeftTurn || p.item == Item.SignNoRightTurn || p.item == Item.SignTurnLeft || p.item == Item.SignTurnRight), Is.False);
    }

    [Test]
    public void SlipRoadsJoiningAMotorwayMergeInsteadOfStopping()
    {
        var positions = TJunction();
        var motorway = Way(1, "motorway", 1, 2, 3); motorway.tags["oneway"] = "yes";
        var link = Way(2, "motorway_link", 4, 2);
        var signs = Plan(link, positions, Index(positions, motorway, link));
        Assert.That(signs.Count(p => p.item == Item.SignMerge), Is.EqualTo(1));
        Assert.That(signs.Any(p => p.item == Item.SignStop || p.item == Item.SignGiveWay), Is.False);
    }

    [Test]
    public void KeepLeftMarksTheMedianNoseAndIsMirroredWhereTrafficKeepsRight()
    {
        var positions = new Dictionary<long, Vector3> { [1] = Vector3.zero, [2] = new Vector3(0f, 0f, 300f) };
        var divided = Way(1, "primary", 1, 2); divided.tags["lanes"] = "4";
        var left = Plan(divided, positions, Index(positions, divided)).Where(p => p.item == Item.SignKeepLeft).ToList();
        Assert.That(left.Count, Is.EqualTo(2), "one nose at each end");
        Assert.That(left.All(p => p.onMedian && !p.mirror));
        var right = Plan(divided, positions, Index(positions, divided), leftTraffic: false).Where(p => p.item == Item.SignKeepLeft);
        Assert.That(right.All(p => p.mirror));
    }

    // ------------------------------------------------------------------ speed, bends, surface

    [Test]
    public void PostedLimitsAreSignedAtTheStartAndRepeated()
    {
        var positions = new Dictionary<long, Vector3> { [1] = Vector3.zero, [2] = new Vector3(0f, 0f, 1000f) };
        var road = Way(1, "secondary", 1, 2); road.tags["maxspeed"] = "50";
        var signs = Plan(road, positions, Index(positions, road)).Where(p => p.item == Item.SignSpeed50).ToList();
        Assert.That(signs.Count, Is.EqualTo(4), "20 m in and 720 m in, both directions");

        road.tags["maxspeed"] = "80";
        Assert.That(Plan(road, positions, Index(positions, road)).Any(p => p.item >= Item.SignSpeed30 && p.item <= Item.SignSpeed50), Is.False,
            "no board exists for 80, so none is invented");
    }

    [Test]
    public void BendsAreFoundWithTheirDirection()
    {
        var straight = new List<Vector3> { Vector3.zero, new Vector3(0f, 0f, 100f), new Vector3(0f, 0f, 200f) };
        Assert.That(Layout.FindBends(straight), Is.Empty);

        var rightTurn = new List<Vector3> { Vector3.zero, new Vector3(0f, 0f, 100f), new Vector3(10f, 0f, 110f), new Vector3(20f, 0f, 112f), new Vector3(120f, 0f, 112f) };
        var bends = Layout.FindBends(rightTurn);
        Assert.That(bends.Count, Is.EqualTo(1));
        Assert.That(bends[0].turn, Is.GreaterThan(Layout.BendThresholdDegrees));

        var leftTurn = rightTurn.Select(p => new Vector3(-p.x, p.y, p.z)).ToList();
        Assert.That(Layout.FindBends(leftTurn)[0].turn, Is.LessThan(-Layout.BendThresholdDegrees));
    }

    [Test]
    public void FastRoadsWarnOfBendsAndMirrorTheBoardForLeftBends()
    {
        var points = new Dictionary<long, Vector3>
        {
            [1] = Vector3.zero, [2] = new Vector3(0f, 0f, 150f), [3] = new Vector3(10f, 0f, 160f),
            [4] = new Vector3(20f, 0f, 162f), [5] = new Vector3(200f, 0f, 162f),
        };
        var road = Way(1, "primary", 1, 2, 3, 4, 5); road.tags["maxspeed"] = "80";
        var signs = Plan(road, points, Index(points, road)).Where(p => p.item == Item.SignBendRight).ToList();
        Assert.That(signs.Count, Is.EqualTo(2), "one warning per direction");
        Assert.That(signs.Count(p => p.mirror), Is.EqualTo(1), "coming back the bend is a left bend");

        road.tags["maxspeed"] = "50";
        Assert.That(Plan(road, points, Index(points, road)).Any(p => p.item == Item.SignBendRight), Is.False);
    }

    [Test]
    public void UnpavedRoadsWarnOfAnUnevenSurface()
    {
        var positions = new Dictionary<long, Vector3> { [1] = Vector3.zero, [2] = new Vector3(0f, 0f, 120f) };
        var murram = Way(1, "unclassified", 1, 2); murram.tags["surface"] = "unpaved";
        Assert.That(Plan(murram, positions, Index(positions, murram)).Count(p => p.item == Item.SignUnevenRoad), Is.EqualTo(2));
    }

    // ------------------------------------------------------------------ road works

    [Test]
    public void WorkZoneClosesTheNearsideLane()
    {
        var zone = Layout.PlanWorkZone(new Vector3(-5f, 0f, 0f), Vector3.forward, 3.4f, leftTraffic: true);
        Assert.That(zone.Count(p => p.item == Item.SignRoadWorks), Is.EqualTo(1));
        Assert.That(zone.Single(p => p.item == Item.SignRoadWorks).position.z, Is.LessThan(-50f), "announced well ahead");
        var barriers = zone.Where(p => p.item == Item.JerseyBarrier).ToList();
        Assert.That(barriers.Count, Is.GreaterThan(4));
        // Kerb at x = -5, road to the east: the barriers stand inside the lane.
        Assert.That(barriers.All(p => p.position.x > -5f && p.position.x < -5f + 3.4f));
        var cones = zone.Where(p => p.item == Item.Cone).ToList();
        Assert.That(cones.First().position.x, Is.LessThan(cones[6].position.x), "the taper leads in from the kerb");
    }

    // ------------------------------------------------------------------ guardrail

    [Test]
    public void GuardrailsLineMotorwaysAndBridgesOnly()
    {
        Assert.That(GuardrailBuilder.Wants(Way(1, "motorway", 1, 2)));
        Assert.That(GuardrailBuilder.Wants(Way(2, "motorway_link", 1, 2)));
        Assert.That(GuardrailBuilder.Wants(Way(3, "primary", 1, 2)), Is.False);
        var bridge = Way(4, "primary", 1, 2); bridge.tags["bridge"] = "yes";
        Assert.That(GuardrailBuilder.Wants(bridge));
        var footbridge = Way(5, "footway", 1, 2); footbridge.tags["bridge"] = "yes";
        Assert.That(GuardrailBuilder.Wants(footbridge), Is.False);
    }

    [Test]
    public void GuardrailMeshRunsBesideBothEdgesAtRailHeight()
    {
        var points = new List<Vector3> { Vector3.zero, new Vector3(0f, 0f, 60f) };
        Mesh mesh = GuardrailBuilder.BuildMesh(points, 10f, 1, null);
        try
        {
            Assert.That(mesh, Is.Not.Null);
            Bounds bounds = mesh.bounds;
            Assert.That(bounds.min.x, Is.LessThan(-5f - GuardrailBuilder.Setback + 0.01f));
            Assert.That(bounds.max.x, Is.GreaterThan(5f + GuardrailBuilder.Setback - 0.01f));
            Assert.That(bounds.max.x, Is.LessThan(5f + GuardrailBuilder.Setback + 0.4f));
            Assert.That(bounds.max.y, Is.InRange(0.75f, 0.85f));
            Assert.That(mesh.normals.Length, Is.EqualTo(mesh.vertexCount));
        }
        finally { Object.DestroyImmediate(mesh); }

        var resampled = GuardrailBuilder.Resample(points, GuardrailBuilder.SampleSpacing);
        for (int i = 1; i < resampled.Count; i++)
            Assert.That(Vector3.Distance(resampled[i - 1], resampled[i]), Is.LessThanOrEqualTo(GuardrailBuilder.SampleSpacing + 1e-3f));
    }

    // ------------------------------------------------------------------ lamp measurement

    [Test]
    public void MeasureLampFindsTheFootArmAndHead()
    {
        // A 7 m pole at (3, 0, 3) with a 2 m arm toward +Z at the top.
        var vertices = new List<Vector3>();
        for (float y = 0f; y <= 7f; y += 0.25f)
            for (int k = 0; k < 4; k++)
                vertices.Add(new Vector3(3f + 0.1f * Mathf.Cos(k * Mathf.PI / 2f), y, 3f + 0.1f * Mathf.Sin(k * Mathf.PI / 2f)));
        for (float z = 0f; z <= 2f; z += 0.1f)
        {
            vertices.Add(new Vector3(3f, 7f, 3f + z));
            vertices.Add(new Vector3(3f, 6.8f, 3f + z));
        }

        Assert.That(StreetFurnitureCatalog.MeasureLamp(vertices, false, out Vector3 foot, out Vector3 arm, out var heads, out float height));
        Assert.That(height, Is.EqualTo(7f).Within(1e-3f));
        Assert.That(Vector3.Distance(foot, new Vector3(3f, 0f, 3f)), Is.LessThan(0.05f));
        Assert.That(arm.z, Is.GreaterThan(0.99f));
        Assert.That(heads.Count, Is.EqualTo(1));
        Assert.That(heads[0].z, Is.GreaterThan(4.5f));
        Assert.That(heads[0].y, Is.EqualTo(6.8f).Within(1e-3f), "light leaves from the underside");
    }

    // ------------------------------------------------------------------ surfaces and weather

    [Test]
    public void RoadSurfaceLooksFollowTagsAndClass()
    {
        var concrete = new Dictionary<string, string> { ["surface"] = "concrete" };
        Assert.That(RoadSurfaceLibrary.LookFor("primary", concrete, 1), Is.EqualTo(RoadSurfaceLibrary.Look.Concrete));
        var dirt = new Dictionary<string, string> { ["surface"] = "dirt" };
        Assert.That(RoadSurfaceLibrary.LookFor("unclassified", dirt, 1), Is.EqualTo(RoadSurfaceLibrary.Look.Dirt));
        var broken = new Dictionary<string, string> { ["smoothness"] = "very_bad" };
        Assert.That(RoadSurfaceLibrary.LookFor("residential", broken, 1), Is.EqualTo(RoadSurfaceLibrary.Look.Cracked));

        int fresh = 0;
        for (long id = 0; id < 400; id++)
            if (RoadSurfaceLibrary.LookFor("motorway", new Dictionary<string, string>(), id) == RoadSurfaceLibrary.Look.Fresh) fresh++;
        Assert.That(fresh, Is.InRange(300, 380), "most motorway is fresh, some is not");
        Assert.That(RoadSurfaceLibrary.LookFor("residential", null, 42), Is.EqualTo(RoadSurfaceLibrary.LookFor("residential", null, 42)),
            "the same way always gets the same look");
    }

    [Test]
    public void RoadWeatherReachesTheAsphaltShader()
    {
        RoadConditions.PublishToShaders(new RoadConditions.RoadWeather { wetness = 0.7f, standingWater = 0.2f, snowCover = 0f, ice = 0.1f });
        Assert.That(Shader.GetGlobalFloat(RoadConditions.WetnessId), Is.EqualTo(0.7f).Within(1e-4f));
        Assert.That(Shader.GetGlobalFloat(RoadConditions.WaterId), Is.EqualTo(0.2f).Within(1e-4f));
        Assert.That(Shader.GetGlobalFloat(RoadConditions.IceId), Is.EqualTo(0.1f).Within(1e-4f));
        RoadConditions.PublishToShaders(new RoadConditions.RoadWeather { wetness = 1.4f });
        Assert.That(Shader.GetGlobalFloat(RoadConditions.WetnessId), Is.EqualTo(1f).Within(1e-4f), "clamped");
        RoadConditions.PublishToShaders(default);
    }
}
