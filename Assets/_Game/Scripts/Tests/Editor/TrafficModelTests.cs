using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// The traffic model: car following, lane changing, the rules at lights and
/// junctions, overtaking, vehicle weight and tyres, the path a car drives and
/// the road topology it reads.
/// </summary>
public class TrafficModelTests
{
    // ------------------------------------------------------------ helpers

    static readonly List<GameObject> created = new List<GameObject>();

    [TearDown]
    public void CleanUp()
    {
        foreach (var go in created) if (go != null) Object.DestroyImmediate(go);
        created.Clear();
        RoadTopology.ClearCache();
    }

    /// <summary>A graph from node positions and two-way links; every link two lanes wide in total (one each way).</summary>
    static AIRoadGraph Graph(bool drivesOnLeft, Vector3[] positions, (int a, int b)[] roads, int lanesEachWay = 1, float limitKmh = 50f)
    {
        var root = new GameObject("Traffic model graph");
        created.Add(root);
        var graph = root.AddComponent<AIRoadGraph>();
        graph.drivesOnLeft = drivesOnLeft;
        graph.nodes = new AIRoadGraph.RoadNode[positions.Length];
        var links = new List<int>[positions.Length];
        for (int i = 0; i < positions.Length; i++)
        {
            var point = new GameObject($"Node_{i}").transform;
            point.SetParent(root.transform, false);
            point.localPosition = positions[i];
            graph.nodes[i] = new AIRoadGraph.RoadNode { point = point, laneCount = lanesEachWay, speedLimitKmh = limitKmh };
            links[i] = new List<int>();
        }
        foreach (var (a, b) in roads) { links[a].Add(b); links[b].Add(a); }
        for (int i = 0; i < positions.Length; i++)
        {
            int n = links[i].Count;
            graph.nodes[i].nextNodeIndices = links[i].ToArray();
            graph.nodes[i].outgoingLaneCounts = Fill(n, lanesEachWay);
            graph.nodes[i].outgoingLaneWidths = Fill(n, 3.3f);
            graph.nodes[i].outgoingOneWays = Fill(n, false);
            graph.nodes[i].outgoingSharedLanes = Fill(n, false);
            graph.nodes[i].outgoingSpeedLimits = Fill(n, limitKmh);
        }
        return graph;
    }

    static T[] Fill<T>(int n, T value) { var a = new T[n]; for (int i = 0; i < n; i++) a[i] = value; return a; }

    // ------------------------------------------------------------ IDM

    [Test]
    public void FreeRoadCarReachesItsDesiredSpeedAndHoldsIt()
    {
        float v = 0f;
        for (int i = 0; i < 600; i++) v += Idm.Acceleration(v, 14f, float.PositiveInfinity, 0f, 2.6f, 2.5f, 1.6f, 2f) * .05f;
        Assert.That(v, Is.EqualTo(14f).Within(.3f));
    }

    [Test]
    public void CarApproachingAStoppedCarStopsBehindItWithoutHardBraking()
    {
        float v = 14f, x = 0f, obstacle = 120f, worst = 0f;
        for (int i = 0; i < 2000; i++)
        {
            float a = Mathf.Max(-7.5f, Idm.Acceleration(v, 14f, obstacle - x, v, 2.6f, 2.5f, 1.6f, 2f));
            worst = Mathf.Min(worst, a);
            v = Mathf.Max(0f, v + a * .05f);
            x += v * .05f;
        }
        Assert.That(obstacle - x, Is.InRange(1.5f, 3f), "stops at about the minimum gap");
        Assert.That(worst, Is.GreaterThan(-4.5f), "seen from far off, it is a calm stop");
    }

    [Test]
    public void StopLineStopIsShortOfTheLine()
    {
        float v = 12f, x = 0f;
        for (int i = 0; i < 2000; i++)
        {
            float a = Mathf.Max(-7.5f, Idm.StopAt(v, 14f, 80f - x, 2.6f, 2.5f, 1.6f));
            v = Mathf.Max(0f, v + a * .05f);
            x += v * .05f;
        }
        Assert.That(80f - x, Is.InRange(0f, 1.2f));
    }

    [Test]
    public void APlatoonSurvivesItsLeaderBrakingHard()
    {
        // Ten cars at their equilibrium gap at 50 km/h; the leader brakes to a stop at 6 m/s².
        const int n = 10;
        float v0 = 13.9f, T = 1.5f, s0 = 2f, length = 4.5f;
        var x = new float[n]; var v = new float[n];
        float gap = 2f + v0 * T;
        for (int i = 0; i < n; i++) { x[i] = -i * (gap + length); v[i] = v0; }
        float smallest = float.MaxValue;
        for (int step = 0; step < 1200; step++)
        {
            var a = new float[n];
            a[0] = v[0] > 0f ? -6f : 0f;
            for (int i = 1; i < n; i++)
            {
                float g = x[i - 1] - x[i] - length;
                a[i] = Mathf.Max(-7.5f, Idm.Acceleration(v[i], v0, g, v[i] - v[i - 1], 2.6f, 2.5f, T, s0));
                smallest = Mathf.Min(smallest, g);
            }
            for (int i = 0; i < n; i++) { v[i] = Mathf.Max(0f, v[i] + a[i] * .05f); x[i] += v[i] * .05f; }
        }
        Assert.That(smallest, Is.GreaterThan(.5f), "nobody runs into the car ahead");
    }

    [Test]
    public void EquilibriumSpeedIsWhereFollowingNeitherSpeedsUpNorSlows()
    {
        float speed = Idm.EquilibriumSpeed(14f, 20f, 1.5f, 2f);
        Assert.That(speed, Is.InRange(5f, 14f));
        Assert.That(Idm.Acceleration(speed, 14f, 20f, 0f, 2.6f, 2.5f, 1.5f, 2f), Is.EqualTo(0f).Within(.05f));
    }

    // ------------------------------------------------------------ MOBIL

    [Test]
    public void LaneChangeOnlyWhenItGainsAndIsSafe()
    {
        Assert.IsTrue(Mobil.ShouldChange(-1f, 1f, 0f, -.2f, 0f, .1f, .35f, .2f, 0f, 3f, out _), "a clear lane beside a slow leader");
        Assert.IsFalse(Mobil.ShouldChange(-1f, 1f, 0f, -4f, 0f, 0f, .35f, .2f, 0f, 3f, out _), "cutting in front of a car that must brake hard");
        Assert.IsFalse(Mobil.ShouldChange(0f, .1f, 0f, 0f, 0f, 0f, .35f, .2f, 0f, 3f, out _), "not worth the bother");
        Assert.IsTrue(Mobil.ShouldChange(0f, 0f, 0f, 0f, 0f, 0f, .35f, .2f, .3f, 3f, out _), "back to the kerb lane when nothing is gained or lost");
    }

    // ------------------------------------------------------------ rules

    [Test]
    public void AmberStopsThoseWhoCanAndWavesOnThoseWhoCannot()
    {
        Assert.IsTrue(TrafficRules.StopForAmber(13.9f, 60f, 2.5f, 1f), "well back: stop");
        Assert.IsFalse(TrafficRules.StopForAmber(13.9f, 8f, 2.5f, 1f), "too close to stop safely: carry on");
    }

    [Test]
    public void RedIsAStopWheneverTheCarCanStop()
    {
        Assert.IsTrue(TrafficRules.CanStopBefore(13.9f, 30f, 7.5f));
        Assert.IsFalse(TrafficRules.CanStopBefore(13.9f, 5f, 7.5f));
    }

    [Test]
    public void GapsAreAcceptedOnlyAtTheCriticalGap()
    {
        Assert.IsTrue(TrafficRules.GapAccepted(6f, 5f));
        Assert.IsFalse(TrafficRules.GapAccepted(3f, 5f));
        Assert.That(TrafficRules.TimeToArrive(50f, 10f), Is.EqualTo(5f).Within(1e-4f));
        Assert.That(TrafficRules.TimeToArrive(50f, 0f), Is.EqualTo(float.PositiveInfinity));
    }

    [Test]
    public void OvertakesNeedTimeRoomAndAClearOncomingLane()
    {
        float seconds = TrafficRules.OvertakeSeconds(8f, 8f, 10f, 12f, 4.5f, 2.6f, 13.9f, out float distance);
        Assert.That(seconds, Is.InRange(3f, 15f));
        Assert.That(distance, Is.GreaterThan(40f));
        Assert.That(TrafficRules.OvertakeSeconds(13.9f, 13.9f, 10f, 4.5f, 4.5f, 2.6f, 13.9f, out _),
            Is.EqualTo(float.PositiveInfinity), "cannot pass a car already at the limit without speeding");
        Assert.IsTrue(TrafficRules.OncomingClear(seconds, distance, 600f, 14f));
        Assert.IsFalse(TrafficRules.OncomingClear(seconds, distance, distance + 30f, 14f));
        Assert.IsTrue(TrafficRules.WorthOvertaking(5f, 13f, 13.9f));
        Assert.IsFalse(TrafficRules.WorthOvertaking(12.5f, 13f, 13.9f));
    }

    [Test]
    public void CornersAreTakenSlowerAndBrakedForInTime()
    {
        float tight = TrafficRules.CurveSpeed(1f / 10f, 2.2f);
        float gentle = TrafficRules.CurveSpeed(1f / 200f, 2.2f);
        Assert.That(tight, Is.LessThan(5f));
        Assert.That(gentle, Is.GreaterThan(20f));
        Assert.That(TrafficRules.SpeedToSlowTo(tight, 50f, 2.5f), Is.GreaterThan(tight));
    }

    [Test]
    public void BiggerRoadsHavePriority()
    {
        float main = TrafficRules.RoadRank(60f, 4), side = TrafficRules.RoadRank(30f, 2);
        Assert.IsTrue(TrafficRules.IsMinorApproach(side, main));
        Assert.IsFalse(TrafficRules.IsMinorApproach(main, side));
        Assert.IsFalse(TrafficRules.IsMinorApproach(main, main), "equal roads: neither is minor");
    }

    // ------------------------------------------------------------ weight and tyres

    [Test]
    public void VehiclesWeighWhatTheirClassWeighs()
    {
        float moto = VehicleSpecs.MassKg(VehicleClass.Motorcycle, 2.1f, .8f);
        float car = VehicleSpecs.MassKg(VehicleClass.Car, 4.5f, 1.8f);
        float truck = VehicleSpecs.MassKg(VehicleClass.Truck, 7f, 2.3f);
        float bus = VehicleSpecs.MassKg(VehicleClass.Bus, 12f, 2.5f);
        Assert.That(moto, Is.LessThan(car));
        Assert.That(car, Is.InRange(950f, 2700f));
        Assert.That(truck, Is.GreaterThan(3 * car));
        Assert.That(bus, Is.GreaterThan(8000f));
        Assert.That(VehicleSpecs.MaxBraking(VehicleClass.Bus), Is.LessThan(VehicleSpecs.MaxBraking(VehicleClass.Car)));
        Assert.That(VehicleSpecs.MaxAcceleration(VehicleClass.Truck), Is.LessThan(VehicleSpecs.MaxAcceleration(VehicleClass.Car)));
    }

    [Test]
    public void SuspensionCarriesTheCarAtItsDesignFrequency()
    {
        float corner = 350f;
        float k = VehicleDynamics.SpringRate(corner, 1.6f);
        Assert.That(Mathf.Sqrt(k / corner) / (2f * Mathf.PI), Is.EqualTo(1.6f).Within(.01f));
        float rest = corner * VehicleSpecs.Gravity / k;
        Assert.That(VehicleDynamics.SuspensionForce(rest, 0f, k, VehicleDynamics.DamperRate(corner, k, .4f)),
            Is.EqualTo(corner * VehicleSpecs.Gravity).Within(1f));
        Assert.That(VehicleDynamics.SuspensionForce(0f, -5f, k, 1000f), Is.EqualTo(0f), "a spring only pushes");
    }

    [Test]
    public void TyresGripUpToTheirLimitThenSlide()
    {
        float load = 3500f;
        float small = VehicleDynamics.LateralForce(.2f, 350f, load, 1f, .7f, .02f);
        float big = VehicleDynamics.LateralForce(5f, 350f, load, 1f, .7f, .02f);
        Assert.That(small, Is.LessThan(0f), "pushes against the slip");
        Assert.That(Mathf.Abs(big), Is.EqualTo(load * .7f).Within(1f), "past the limit it slides at the sliding grip");
        Assert.That(Mathf.Abs(VehicleDynamics.LateralForce(5f, 350f, load, .3f, .7f, .02f)), Is.LessThan(Mathf.Abs(big)), "less on ice");
        Assert.That(VehicleDynamics.LongitudinalForce(10000f, load * .9f, load, 1f), Is.LessThan(load * .5f), "a cornering tyre has little left for braking");
        Assert.That(VehicleDynamics.BrakeForce(1e6f, .1f, 350f, .02f), Is.EqualTo(-1750f).Within(1f), "a brake only takes away the speed there is");
    }

    [Test]
    public void StanleySteeringHoldsTheLine()
    {
        // On the line, straight: nothing to do.
        Assert.That(VehicleDynamics.StanleySteer(0f, 0f, 10f, 0f, 2.7f, 1.6f, .6f), Is.EqualTo(0f).Within(1e-5f));
        // Right of the line: steer left, harder at low speed than at high speed.
        float slow = VehicleDynamics.StanleySteer(0f, 1f, 2f, 0f, 2.7f, 1.6f, .6f);
        float fast = VehicleDynamics.StanleySteer(0f, 1f, 20f, 0f, 2.7f, 1.6f, .6f);
        Assert.That(slow, Is.LessThan(fast));
        Assert.That(fast, Is.LessThan(0f));
        // A right-hand bend of 12 m radius needs atan(L/R) of right lock before any error builds.
        float bend = VehicleDynamics.StanleySteer(0f, 0f, 6f, 1f / 12f, 2.7f, 1.6f, .6f);
        Assert.That(bend, Is.EqualTo(Mathf.Atan(2.7f / 12f)).Within(1e-4f));
        // Pointing left of the path: steer right. Never past full lock.
        Assert.That(VehicleDynamics.StanleySteer(.2f, 0f, 8f, 0f, 2.7f, 1.6f, .6f), Is.EqualTo(.2f).Within(1e-5f));
        Assert.That(VehicleDynamics.StanleySteer(2f, -5f, 1f, .3f, 2.7f, 1.6f, .6f), Is.EqualTo(.6f).Within(1e-5f));
    }

    [Test]
    public void PurePursuitSteersTowardsItsTarget()
    {
        float right = VehicleDynamics.PurePursuitSteer(new Vector3(2f, 0f, 10f), 2.7f, .6f);
        float left = VehicleDynamics.PurePursuitSteer(new Vector3(-2f, 0f, 10f), 2.7f, .6f);
        Assert.That(right, Is.GreaterThan(0f));
        Assert.That(left, Is.EqualTo(-right).Within(1e-5f));
        Assert.That(VehicleDynamics.PurePursuitSteer(new Vector3(0f, 0f, 10f), 2.7f, .6f), Is.EqualTo(0f));
        Assert.That(VehicleDynamics.PurePursuitSteer(new Vector3(5f, 0f, 1f), 2.7f, .6f), Is.EqualTo(.6f), "never past full lock");
    }

    [Test]
    public void OnlyARealKnockIsACrash()
    {
        float car = 1400f;
        Assert.That(VehicleDynamics.ImpactDeltaV(1400f, car), Is.LessThan(VehicleDynamics.CrashDeltaV), "a 1 m/s nudge");
        Assert.That(VehicleDynamics.ImpactDeltaV(7000f, car), Is.GreaterThan(VehicleDynamics.CrashDeltaV), "5 m/s is a crash");
        Assert.That(VehicleDynamics.CrashSeconds(10f), Is.GreaterThan(VehicleDynamics.CrashSeconds(2f)));
    }

    [Test]
    public void DriversDifferButHeavyVehiclesAreAlwaysSteady()
    {
        int cautious = 0, assertive = 0;
        for (int seed = 0; seed < 400; seed++)
        {
            var style = DriverStyle.Roll(seed, VehicleClass.Car);
            if (style.kind == DriverStyle.Kind.Cautious) cautious++;
            if (style.kind == DriverStyle.Kind.Assertive) assertive++;
            Assert.That(style.timeHeadway, Is.InRange(1f, 3f));
        }
        Assert.That(cautious, Is.InRange(60, 140));
        Assert.That(assertive, Is.InRange(40, 120));
        var bus = DriverStyle.For(DriverStyle.Kind.Assertive, VehicleClass.Bus, .5f);
        var car = DriverStyle.For(DriverStyle.Kind.Assertive, VehicleClass.Car, .5f);
        Assert.That(bus.timeHeadway, Is.GreaterThan(car.timeHeadway));
        Assert.That(bus.overtakeWillingness, Is.LessThan(car.overtakeWillingness));
    }

    // ------------------------------------------------------------ topology and path

    [Test]
    public void ACrossroadsIsAJunctionAndABendIsNot()
    {
        // 0 - 1 - 2 west-east main road; 3 north of 1; 4 a bend after 2.
        var graph = Graph(true, new[]
        {
            new Vector3(-80f, 0f, 0f), Vector3.zero, new Vector3(80f, 0f, 0f), new Vector3(0f, 0f, 80f), new Vector3(140f, 0f, 60f),
        }, new[] { (0, 1), (1, 2), (1, 3), (2, 4) });
        var topology = RoadTopology.For(graph);
        Assert.IsTrue(topology.IsJunction(1));
        Assert.IsFalse(topology.IsJunction(2));
        Assert.That(topology.Setback(1, 0), Is.InRange(4f, 14f), "a stop line short of the crossing road");
        Assert.That(topology.Setback(2, 1), Is.GreaterThan(1f), "a bend starts its arc before the corner");
        Assert.That(topology.Incoming(1).Count, Is.EqualTo(3));
        Assert.AreSame(topology, RoadTopology.For(graph), "cached");
    }

    [Test]
    public void TheSideRoadGivesWayToTheMainRoad()
    {
        var root = Graph(true, new[] { new Vector3(-80f, 0f, 0f), Vector3.zero, new Vector3(80f, 0f, 0f), new Vector3(0f, 0f, 80f) },
            new[] { (0, 1), (1, 2), (1, 3) });
        // The main road is two lanes each way at 60.
        for (int n = 0; n < 3; n++)
        {
            var node = root.nodes[n];
            for (int i = 0; i < node.nextNodeIndices.Length; i++)
                if (node.nextNodeIndices[i] != 3) { node.outgoingLaneCounts[i] = 2; node.outgoingSpeedLimits[i] = 60f; }
        }
        var topology = RoadTopology.For(root);
        Assert.IsTrue(topology.IsMinorApproach(3, 1));
        Assert.IsFalse(topology.IsMinorApproach(0, 1));
    }

    [Test]
    public void PathKeepsToTheLeftLaneAndCurvesRoundTheCorner()
    {
        // South to north, then a right turn to the east.
        var graph = Graph(true, new[] { new Vector3(0f, 0f, -100f), Vector3.zero, new Vector3(100f, 0f, 0f) },
            new[] { (0, 1), (1, 2) });
        var path = new RoutePath();
        path.Build(graph, RoadTopology.For(graph), new List<int> { 0, 1, 2 }, new List<int> { 0, 0 });
        Assert.That(path.LinkCount, Is.EqualTo(2));

        // On the first link, heading north, keep left: x < 0.
        Vector3 early = path.PointAt(20f);
        Assert.That(early.x, Is.EqualTo(-1.65f).Within(.05f));
        // On the second link, heading east, keep left: z > 0.
        Vector3 late = path.PointAt(path.Length - 10f);
        Assert.That(late.z, Is.EqualTo(1.65f).Within(.05f));

        // No jumps anywhere along it.
        for (int i = 1; i < path.PointCount; i++)
            Assert.That(Vector3.Distance(path.Point(i - 1), path.Point(i)), Is.LessThan(RoutePath.LinkStep + .01f));
        // The corner is a curve, and slower than the straight.
        Assert.That(path.LinkStart(1), Is.GreaterThan(path.LinkEnd(0) + 1f));
        Assert.That(path.CurveSpeed(path.LinkEnd(0) - 1f, 20f, 2.2f, 2.5f), Is.LessThan(path.CurveSpeed(5f, 10f, 2.2f, 2.5f)));
        Assert.That(path.PieceAt(path.LinkEnd(0) + .5f), Is.LessThan(0), "in the curve");
        Assert.That(path.PieceAt(5f), Is.EqualTo(0));
    }

    [Test]
    public void ProjectionFindsTheDistanceAndOffsetOfAPoint()
    {
        var graph = Graph(false, new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 100f), new Vector3(0f, 0f, 200f) },
            new[] { (0, 1), (1, 2) });
        var path = new RoutePath();
        path.Build(graph, RoadTopology.For(graph), new List<int> { 0, 1, 2 }, new List<int> { 0, 0 });
        Vector3 probe = path.OffsetPoint(130f, 2f);
        float s = path.Project(probe, 120f, 30f, 30f, out float lateral);
        Assert.That(s, Is.EqualTo(130f).Within(.05f));
        Assert.That(lateral, Is.EqualTo(2f).Within(.05f));
        Assert.That(path.PointAt(10f).x, Is.EqualTo(1.65f).Within(.05f), "keep right where traffic drives on the right");
    }

    [Test]
    public void TrafficVehicleStartsInItsLaneFacingAlongTheRoad()
    {
        var graph = Graph(true, new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 120f), new Vector3(0f, 0f, 240f) },
            new[] { (0, 1), (1, 2) });
        var go = new GameObject("Test car");
        created.Add(go);
        var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        body.transform.SetParent(go.transform, false);
        body.transform.localScale = new Vector3(1.8f, 1.4f, 4.4f);
        body.transform.localPosition = new Vector3(0f, .7f, 0f);
        Object.DestroyImmediate(body.GetComponent<Collider>());
        var car = go.AddComponent<TrafficVehicle>();
        car.Configure(VehicleClass.Car, 4.4f, 1.8f, 1.4f);
        Assert.IsTrue(car.Begin(graph, 0, 1, 0, new Vector3(0f, 0f, 50f), 10f, DriverStyle.Normal, 7));
        Assert.That(go.transform.position.x, Is.EqualTo(-1.65f).Within(.1f), "keep left");
        Assert.That(go.transform.position.z, Is.EqualTo(50f).Within(.5f));
        Assert.That(Vector3.Angle(go.transform.forward, Vector3.forward), Is.LessThan(2f));
        Assert.That(car.Mass, Is.InRange(950f, 2700f));
        Assert.IsTrue(car.GetComponent<Rigidbody>().isKinematic, "far from the bus it starts on its path, not as a loose body");
        Assert.That(car.RouteNodes.Count, Is.GreaterThanOrEqualTo(3), "it has planned ahead");
        Assert.That(car.GetComponent<BoxCollider>().bounds.min.y, Is.GreaterThan(.15f), "the body clears the road");
    }

    static TrafficVehicle TestCar(string name)
    {
        var go = new GameObject(name);
        created.Add(go);
        var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        body.transform.SetParent(go.transform, false);
        body.transform.localScale = new Vector3(1.8f, 1.4f, 4.4f);
        body.transform.localPosition = new Vector3(0f, .7f, 0f);
        Object.DestroyImmediate(body.GetComponent<Collider>());
        var car = go.AddComponent<TrafficVehicle>();
        car.Configure(VehicleClass.Car, 4.4f, 1.8f, 1.4f);
        return car;
    }

    [Test]
    public void YardTrafficJoinsTheStreetGoingTheWayItsLaneFlows()
    {
        // Street along +z. A yard on the -x side (outward +x) is on the left of
        // northbound travel: that lane runs north where traffic keeps left.
        Vector3 north = Vector3.forward;
        Assert.AreEqual(1f, DepotTrafficSpawner.StreetFlowSign(north, Vector3.right, true));
        Assert.AreEqual(-1f, DepotTrafficSpawner.StreetFlowSign(north, Vector3.right, false));
        Assert.AreEqual(-1f, DepotTrafficSpawner.StreetFlowSign(north, Vector3.left, true));
        Assert.AreEqual(1f, DepotTrafficSpawner.StreetFlowSign(north, Vector3.left, false));
    }

    [Test]
    public void ACarIsNeverTurnedRoundAtADeadEnd()
    {
        var graph = Graph(true, new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 60f), new Vector3(0f, 0f, 120f) },
            new[] { (0, 1), (1, 2) });
        var car = TestCar("Dead end car");
        Assert.IsTrue(car.Begin(graph, 0, 1, 0, new Vector3(0f, 0f, 20f), 8f, DriverStyle.Normal, 3));
        var route = car.RouteNodes;
        Assert.That(route[route.Count - 1], Is.EqualTo(2), "the route ends at the end of the road");
        for (int i = 2; i < route.Count; i++)
            Assert.AreNotEqual(route[i - 2], route[i], "no U-turn in the width of the road");
    }

    [Test]
    public void ThroughTrafficRarelyTakesAShortDeadEndStub()
    {
        // A fork at node 1: both branches bend 30 degrees, but the right-hand one
        // stops after 80 m while the other carries on.
        var graph = Graph(true, new[]
        {
            new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 100f),
            new Vector3(50f, 0f, 187f), new Vector3(100f, 0f, 274f), new Vector3(150f, 0f, 361f),
            new Vector3(-40f, 0f, 169f),
        }, new[] { (0, 1), (1, 2), (2, 3), (3, 4), (1, 5) });
        int intoStub = 0;
        for (int seed = 1; seed <= 40; seed++)
        {
            var car = TestCar($"Fork car {seed}");
            Assert.IsTrue(car.Begin(graph, 0, 1, 0, new Vector3(0f, 0f, 30f), 8f, DriverStyle.Normal, seed));
            if (car.RouteNodes.Count > 2 && car.RouteNodes[2] == 5) intoStub++;
            car.End();
        }
        Assert.That(intoStub, Is.LessThanOrEqualTo(3), "through traffic keeps to the road that goes somewhere");
    }

    // ------------------------------------------------------------ the rest of the street

    [Test]
    public void WideModelsAreCappedAtTheirClassWidth()
    {
        Vector3 van = new Vector3(3.77f, 3.63f, 8.5f);
        float scale = TrafficModelRules.NormalisingScale(van, VehicleClass.Bus);
        Assert.AreEqual(TrafficModelRules.MaxWidthMeters(VehicleClass.Bus), van.x * scale, 1e-3f);
        Assert.Less(van.z * scale, TrafficModelRules.TargetLengthMeters(VehicleClass.Bus));
        Vector3 saloon = new Vector3(1.8f, 1.4f, 4.6f);
        Assert.AreEqual(TrafficModelRules.TargetLengthMeters(VehicleClass.Car),
            saloon.z * TrafficModelRules.NormalisingScale(saloon, VehicleClass.Car), 1e-3f);
        foreach (VehicleClass type in System.Enum.GetValues(typeof(VehicleClass)))
            Assert.LessOrEqual(TrafficModelRules.MaxWidthMeters(type), 2.55f);
    }

    [Test]
    public void OnlyStandingPeopleOfABudgetAreUsed()
    {
        Assert.IsNull(PedestrianModelRules.Rejection(new Vector3(.57f, 1.88f, .71f), 30450), "the scanned man");
        Assert.IsNotNull(PedestrianModelRules.Rejection(new Vector3(1.82f, 2.03f, 1.17f), 722125), "722k triangles");
        Assert.IsNotNull(PedestrianModelRules.Rejection(new Vector3(1.7f, 1.75f, .3f), 20000), "a T-pose");
        Assert.IsNotNull(PedestrianModelRules.Rejection(new Vector3(.84f, .92f, .22f), 60000), "wrong import scale");
    }

    [Test]
    public void StopCrowdStandsClearOfTheQueueOnThePavement()
    {
        Vector3 anchor = new Vector3(10f, 0f, 10f), outward = Vector3.right, along = Vector3.forward;
        var random = new System.Random(7);
        for (int i = 0; i < 6; i++)
        {
            Vector3 spot = StopCrowdLayout.Spot(anchor, outward, along, i, random);
            Assert.Greater(Mathf.Abs(Vector3.Dot(spot - anchor, along)), 1.6f, "beside the mission queue, not in it");
            Assert.Greater(Vector3.Dot(spot - anchor, outward), 0f, "on the pavement side, never towards the road");
        }
    }

    [Test]
    public void TrafficCrawlsOnlyAtThePeaks()
    {
        float midday = RealismRules.DailyTrafficVolume(12f * 60f);
        float morning = RealismRules.DailyTrafficVolume(7.5f * 60f);
        float night = RealismRules.DailyTrafficVolume(3f * 60f);
        Assert.AreEqual(1f, RushHour.SpeedFactor(midday), 1e-5f);
        Assert.AreEqual(1f, RushHour.SpeedFactor(night), 1e-5f);
        Assert.AreEqual(RushHour.PeakSpeedFactor, RushHour.SpeedFactor(morning), 0.05f);
        Assert.Greater(RushHour.LaunchReactionScale(morning), 1.4f, "queues are slow to move off");
        Assert.AreEqual(1f, RushHour.LaunchReactionScale(midday), 1e-5f);
    }

    [Test]
    public void PoliceComeOutAtThePeaksOnly()
    {
        Assert.IsTrue(RushHour.PoliceOnDuty(RealismRules.DailyTrafficVolume(7.5f * 60f)));
        Assert.IsTrue(RushHour.PoliceOnDuty(RealismRules.DailyTrafficVolume(17.5f * 60f)));
        Assert.IsFalse(RushHour.PoliceOnDuty(RealismRules.DailyTrafficVolume(12f * 60f)));
        Assert.IsFalse(RushHour.PoliceOnDuty(RealismRules.DailyTrafficVolume(23f * 60f)));
    }

    [Test]
    public void AboutOneJunctionInThreeIsManned()
    {
        Assert.IsFalse(RushHour.IsPoliceJunction(Vector3.zero, 2), "a two-light junction is never manned");
        int manned = 0, total = 0;
        for (int x = -20; x < 20; x++)
            for (int z = -20; z < 20; z++)
            {
                total++;
                if (RushHour.IsPoliceJunction(new Vector3(x * 61.3f, 0f, z * 47.9f), 4)) manned++;
            }
        Assert.That(manned / (float)total, Is.InRange(0.2f, 0.47f));
    }

    [Test]
    public void OfficerFacesTheTrafficHeHolds()
    {
        Vector3 officer = new Vector3(-6f, 0f, -6f), centre = Vector3.zero;
        Assert.AreEqual(Vector3.right, TrafficPoliceOfficer.FacingFor(true, officer, centre));
        Assert.AreEqual(Vector3.forward, TrafficPoliceOfficer.FacingFor(false, officer, centre));
        Assert.AreEqual(Vector3.left, TrafficPoliceOfficer.FacingFor(true, new Vector3(6f, 0f, 2f), centre));
    }

    [Test]
    public void PoliceControlLengthensTheJunctionsCycle()
    {
        var go = new GameObject("Junction");
        created.Add(go);
        var junction = go.AddComponent<TrafficSignalJunction>();
        junction.SetPoliceControl(true);
        Assert.IsTrue(junction.PoliceControlled);
        float normal = TrafficSignalJunction.CycleLength(junction.greenSeconds, junction.amberSeconds, junction.allRedSeconds);
        float police = TrafficSignalJunction.CycleLength(junction.greenSeconds * RushHour.PoliceGreenScale, junction.amberSeconds, junction.allRedSeconds);
        Assert.Greater(police, normal * 1.8f);
        junction.SetPoliceControl(false);
        Assert.IsFalse(junction.PoliceControlled);
    }

    [Test]
    public void LampsFlashTheSignalledSideOrBothForHazards()
    {
        Assert.AreEqual((true, false), TrafficVehicleLamps.IndicatorLamps(-1, false, true));
        Assert.AreEqual((false, true), TrafficVehicleLamps.IndicatorLamps(1, false, true));
        Assert.AreEqual((true, true), TrafficVehicleLamps.IndicatorLamps(0, true, true));
        Assert.AreEqual((false, false), TrafficVehicleLamps.IndicatorLamps(1, true, false), "the dark half of the flash");
        Assert.AreEqual((false, false), TrafficVehicleLamps.IndicatorLamps(0, false, true));
    }
}
