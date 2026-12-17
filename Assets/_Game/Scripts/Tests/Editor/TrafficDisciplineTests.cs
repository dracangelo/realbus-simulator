using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Traffic keeping to its own side of the road, and the bus being steerable from
/// the touch buttons.
/// </summary>
public class TrafficDisciplineTests
{
    GameObject root;
    AIRoadGraph graph;

    [TearDown]
    public void TearDown()
    {
        if (root != null) Object.DestroyImmediate(root);
    }

    GameObject Point(string name, Vector3 at)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        go.transform.position = at;
        return go;
    }

    /// <summary>
    /// A dual carriageway mapped the OSM way: two one-way lines <paramref name="gap"/>
    /// metres apart. Northbound runs A(0,0,0) -> B(0,0,60); southbound runs
    /// C(x,0,60) -> D(x,0,0), with x on the northbound traffic's offside (its right
    /// when traffic keeps left).
    /// </summary>
    void BuildDualCarriageway(float gap, bool drivesOnLeft, int lanes = 2, float laneWidth = 3.3f,
        bool opposingOnKerbSide = false)
    {
        root = new GameObject("Dual carriageway");
        graph = root.AddComponent<AIRoadGraph>();
        graph.drivesOnLeft = drivesOnLeft;
        float offside = drivesOnLeft ? 1f : -1f;
        if (opposingOnKerbSide) offside = -offside;
        float x = gap * offside;
        var a = Point("A", Vector3.zero);
        var b = Point("B", new Vector3(0f, 0f, 60f));
        var c = Point("C", new Vector3(x, 0f, 60f));
        var d = Point("D", new Vector3(x, 0f, 0f));
        AIRoadGraph.RoadNode Link(GameObject from, int to) => new AIRoadGraph.RoadNode
        {
            point = from.transform, nextNodeIndices = new[] { to },
            outgoingLaneCounts = new[] { lanes }, outgoingLaneWidths = new[] { laneWidth },
            outgoingOneWays = new[] { true }, outgoingSharedLanes = new[] { false }
        };
        AIRoadGraph.RoadNode End(GameObject at) => new AIRoadGraph.RoadNode
        {
            point = at.transform, nextNodeIndices = new int[0], outgoingLaneCounts = new int[0],
            outgoingLaneWidths = new float[0], outgoingOneWays = new bool[0], outgoingSharedLanes = new bool[0]
        };
        graph.nodes = new[] { Link(a, 1), End(b), Link(c, 3), End(d) };
    }

    /// <summary>World x of every lane centre of a link (both links run along z).</summary>
    float[] LaneCentresX(int from, int to)
    {
        int lanes = graph.GetLaneCount(from, to);
        var xs = new float[lanes];
        for (int lane = 0; lane < lanes; lane++)
            xs[lane] = TrafficLane.Frame(graph, from, to, lane).PointAt(.5f).x;
        return xs;
    }

    void AssertCarriagewaysDoNotOverlap(float gap, bool drivesOnLeft)
    {
        float width = graph.GetLaneWidth(0, 1);
        float[] north = LaneCentresX(0, 1);
        float[] south = LaneCentresX(2, 3);
        foreach (float n in north)
            foreach (float s in south)
                Assert.That(Mathf.Abs(n - s), Is.GreaterThanOrEqualTo(width - .01f),
                    $"gap {gap} left={drivesOnLeft}: northbound lane at {n:F2} overlaps southbound lane at {s:F2}");

        // Each direction keeps to its own side of the pair, like halves of one road.
        float offside = drivesOnLeft ? 1f : -1f;
        float middle = gap * offside * .5f;
        foreach (float n in north) Assert.That((n - middle) * offside, Is.LessThan(0f));
        foreach (float s in south) Assert.That((s - middle) * offside, Is.GreaterThan(0f));
    }

    [TestCase(0f, true)]
    [TestCase(2.2f, true)]
    [TestCase(4f, true)]
    [TestCase(6f, true)]
    [TestCase(4f, false)]
    [TestCase(6f, false)]
    public void CloseOpposingCarriageways_KeepTheirLanesApart(float gap, bool drivesOnLeft)
    {
        BuildDualCarriageway(gap, drivesOnLeft);
        AssertCarriagewaysDoNotOverlap(gap, drivesOnLeft);
        Assert.That(graph.SeparatedLinkCount, Is.EqualTo(2));
    }

    [Test]
    public void WellSeparatedCarriageways_AreLeftAlone()
    {
        BuildDualCarriageway(12f, true);
        Assert.That(graph.SeparatedLinkCount, Is.Zero);
        Assert.That(graph.GetLaneCount(0, 1), Is.EqualTo(2));
        Assert.That(graph.GetLaneBias(0, 1), Is.Zero);
        Assert.That(TrafficLane.Offset(graph, 0, 1, 0), Is.EqualTo(-1.65f).Within(.01f));
    }

    [Test]
    public void OneWayLineOnTheKerbSide_IsNotTreatedAsTheOpposingCarriageway()
    {
        // Traffic keeping left meets oncoming traffic on its right. A line on its
        // left going the other way is a different road, and nothing moves.
        BuildDualCarriageway(4f, true, opposingOnKerbSide: true);
        Assert.That(graph.SeparatedLinkCount, Is.Zero);
    }

    [Test]
    public void SeparationFollowsTheDrivingSide()
    {
        BuildDualCarriageway(4f, true);
        Assert.That(graph.SeparatedLinkCount, Is.EqualTo(2));
        // Same lines, traffic now keeps right: the southbound line is on the
        // northbound traffic's kerb side, so the pair is no longer opposing.
        graph.drivesOnLeft = false;
        Assert.That(graph.SeparatedLinkCount, Is.Zero);
    }

    [Test]
    public void RoadClamp_HoldsABodyInsideItsOwnCarriagewayBand()
    {
        BuildDualCarriageway(4f, true);
        // A car shoved across into the southbound carriageway's lane.
        Vector3 shoved = new Vector3(3.5f, 0f, 30f);
        Vector3 clamped = TrafficLane.ClampToRoad(graph, 0, 1, -1, shoved, 1f);
        float southLane = LaneCentresX(2, 3)[0];
        Assert.That(clamped.x, Is.LessThan(southLane - graph.GetLaneWidth(2, 3) * .5f));
    }

    [Test]
    public void OpposingCarriagewayFit_KeepsAsManyLanesAsTheGapAllows()
    {
        Assert.That(AIRoadGraph.OpposingCarriagewayFit(20f, 3.3f, 3.3f, 3.3f, 2, out _, out _), Is.False);
        Assert.That(AIRoadGraph.OpposingCarriagewayFit(6f, 3.3f, 3.3f, 3.3f, 2, out float wide, out int both), Is.True);
        Assert.That(both, Is.EqualTo(2));
        Assert.That(wide + 3.3f, Is.LessThanOrEqualTo(3f + .01f), "band must end at its share of the gap");
        Assert.That(AIRoadGraph.OpposingCarriagewayFit(4f, 3.3f, 3.3f, 3.3f, 2, out _, out int one), Is.True);
        Assert.That(one, Is.EqualTo(1));
    }

    // ── Lane preference ─────────────────────────────────────────────────────

    void BuildStraight(bool oneWay, int lanes, bool drivesOnLeft)
    {
        root = new GameObject("Straight");
        graph = root.AddComponent<AIRoadGraph>();
        graph.drivesOnLeft = drivesOnLeft;
        var a = Point("A", Vector3.zero);
        var b = Point("B", new Vector3(0f, 0f, 80f));
        AIRoadGraph.RoadNode Link(GameObject from, int to) => new AIRoadGraph.RoadNode
        {
            point = from.transform, nextNodeIndices = new[] { to },
            outgoingLaneCounts = new[] { lanes }, outgoingLaneWidths = new[] { 3.3f },
            outgoingOneWays = new[] { oneWay }, outgoingSharedLanes = new[] { false }
        };
        // A one-way street has no link back; a two-way one has both directions.
        var end = new AIRoadGraph.RoadNode
        {
            point = b.transform, nextNodeIndices = new int[0], outgoingLaneCounts = new int[0],
            outgoingLaneWidths = new float[0], outgoingOneWays = new bool[0], outgoingSharedLanes = new bool[0]
        };
        graph.nodes = new[] { Link(a, 1), oneWay ? end : Link(b, 0) };
    }

    static float KerbDistance(AIRoadGraph g, int lane)
    {
        // Lateral of the lane toward the kerb: larger is nearer the kerb.
        return TrafficLane.Offset(g, 0, 1, lane) * TrafficLane.SideSign(g.DrivesOnLeft);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SameDriver_PicksTheSamePlaceFromTheKerb_OnOneWayAndTwoWayRoads(bool drivesOnLeft)
    {
        for (int seed = 0; seed < 100; seed += 7)
        {
            BuildStraight(false, 4, drivesOnLeft);
            int twoWay = TrafficLane.PickLaneForVehicle(graph, 0, 1, AIVehicleController.VehicleType.Car, 1f, seed);
            int twoWayRank = KerbRank(graph, twoWay);
            Object.DestroyImmediate(root);

            BuildStraight(true, 4, drivesOnLeft);
            int oneWay = TrafficLane.PickLaneForVehicle(graph, 0, 1, AIVehicleController.VehicleType.Car, 1f, seed);
            Assert.That(KerbRank(graph, oneWay), Is.EqualTo(twoWayRank), $"seed {seed}");
            Object.DestroyImmediate(root);
        }
        root = null;
    }

    /// <summary>0 for the kerb lane, counting toward the centre of the road.</summary>
    static int KerbRank(AIRoadGraph g, int lane)
    {
        int lanes = g.GetLaneCount(0, 1);
        int rank = 0;
        float mine = KerbDistance(g, lane);
        for (int other = 0; other < lanes; other++)
            if (KerbDistance(g, other) > mine + .01f) rank++;
        return rank;
    }

    [Test]
    public void BusesKeepToTheKerbLane_OnBothKindsOfRoad()
    {
        foreach (bool oneWay in new[] { false, true })
        {
            BuildStraight(oneWay, 2, true);
            int lane = TrafficLane.PickLaneForVehicle(graph, 0, 1, AIVehicleController.VehicleType.Bus, 1f, 3);
            Assert.That(KerbRank(graph, lane), Is.Zero, oneWay ? "one-way" : "two-way");
            Object.DestroyImmediate(root);
        }
        root = null;
    }

    // ── Touch steering ──────────────────────────────────────────────────────

    static float Hold(bool left, bool right, float seconds, float start = 0f)
    {
        float steer = start;
        for (float t = 0f; t < seconds - 1e-4f; t += 1f / 60f)
            steer = MobileControlsUI.StepButtonSteering(steer, left, right, 1f / 60f, .5f, .3f);
        return steer;
    }

    [Test]
    public void HeldSteerButton_ReachesFullLock()
    {
        Assert.That(Hold(false, true, .5f), Is.EqualTo(1f).Within(.02f));
        Assert.That(Hold(true, false, .6f), Is.EqualTo(-1f));
    }

    [Test]
    public void TappedSteerButton_IsASmallCorrection()
    {
        float tap = Hold(false, true, .1f);
        Assert.That(tap, Is.GreaterThan(.1f).And.LessThan(.3f));
    }

    [Test]
    public void ReleasedSteerButton_ReturnsToCentre()
    {
        Assert.That(Hold(false, false, .3f, 1f), Is.EqualTo(0f).Within(.02f));
        // Pressing the other way passes back through centre at the quicker rate.
        Assert.That(Hold(true, false, .3f, 1f), Is.LessThanOrEqualTo(.02f));
    }

    [TestCase(20f, 14f)]
    [TestCase(12f, 11f)]
    public void Bus_TakesACityJunctionAtTurningSpeed(float speedKmh, float maxRadius)
    {
        float angle = BusController.SafeSteeringLimit(42f, 6.2f, speedKmh);
        float radius = 6.2f / Mathf.Tan(angle * Mathf.Deg2Rad);
        Assert.That(radius, Is.LessThanOrEqualTo(maxRadius));
    }
}
