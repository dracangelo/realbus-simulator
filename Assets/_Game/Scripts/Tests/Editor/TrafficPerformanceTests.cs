using NUnit.Framework;
using UnityEngine;

public class TrafficPerformanceTests
{
    [Test]
    public void ActiveVehicleTargetTracksTheDailyCurveWithinTheBudget()
    {
        int quiet = TrafficPerformancePolicy.ActiveVehicleTarget(
            120, RealismRules.DailyTrafficVolume(3f * 60f), 12,
            TrafficPerformancePolicy.MinActiveFraction, TrafficPerformancePolicy.MaxActiveFraction);
        int daytime = TrafficPerformancePolicy.ActiveVehicleTarget(
            120, RealismRules.DailyTrafficVolume(12f * 60f), 12,
            TrafficPerformancePolicy.MinActiveFraction, TrafficPerformancePolicy.MaxActiveFraction);
        int rush = TrafficPerformancePolicy.ActiveVehicleTarget(
            120, RealismRules.DailyTrafficVolume(7.5f * 60f), 12,
            TrafficPerformancePolicy.MinActiveFraction, TrafficPerformancePolicy.MaxActiveFraction);

        Assert.That(quiet, Is.LessThan(daytime), "night traffic should be visibly lighter than midday");
        Assert.That(daytime, Is.LessThan(rush), "rush-hour traffic should be visibly denser than midday");
        Assert.That(quiet, Is.GreaterThanOrEqualTo(12), "quiet hours retain a meaningful traffic floor");
        Assert.That(rush, Is.EqualTo(90), "rush hour stays within the 75% cap of a 120-car pool");
    }

    [Test]
    public void RoadSurfaceInsetReservesRoomForTheWholeVehicle()
    {
        var roads = new RoadSurfaceIndex();
        roads.Add(Vector3.zero, Vector3.forward * 20f, 6f, 1);

        Assert.That(roads.ContainsWithInset(new Vector3(1.5f, 0f, 10f), 1f), Is.True,
            "the full body still fits when its centre is 1.5 m from the road centre");
        Assert.That(roads.ContainsWithInset(new Vector3(2.1f, 0f, 10f), 1f), Is.False,
            "the body must be rejected when its centre leaves less than the requested road margin");
        Assert.That(roads.ContainsWithInset(new Vector3(0f, 0f, 10f), 3.1f), Is.False,
            "a vehicle wider than the road cannot be treated as safely on asphalt");
    }

    [Test]
    public void ActiveFleetStaysWellBelowThePoolAtEveryHour()
    {
        Assert.That(TrafficPerformancePolicy.MinActiveFraction, Is.LessThan(TrafficPerformancePolicy.MaxActiveFraction));
        Assert.That(TrafficPerformancePolicy.MaxActiveFraction, Is.LessThanOrEqualTo(0.75f),
            "the active fleet stays well below the old 147 bodies on the road");
        Assert.That(TrafficPerformancePolicy.PoolSize(true), Is.LessThanOrEqualTo(144));
        Assert.That(TrafficPerformancePolicy.PoolSize(false), Is.LessThan(TrafficPerformancePolicy.PoolSize(true)));
        Assert.That(TrafficPerformancePolicy.MinActiveVehicles(true), Is.LessThanOrEqualTo(16));
        Assert.That(TrafficPerformancePolicy.MinActiveVehicles(false), Is.LessThan(TrafficPerformancePolicy.MinActiveVehicles(true)));

        int rushActive = Mathf.RoundToInt(TrafficPerformancePolicy.MaxActiveFraction * TrafficPerformancePolicy.PoolSize(true));
        Assert.That(rushActive, Is.LessThanOrEqualTo(108),
            "a rush-hour street stays well below the old 147-car active fleet");
    }

    [Test]
    public void PhysicsRingStaysInsideTheSplineRingAndTheDespawnBand()
    {
        Assert.That(TrafficPerformancePolicy.FullAiRadiusMeters,
            Is.LessThan(TrafficPerformancePolicy.SplineRadiusMeters));
        Assert.That(TrafficPerformancePolicy.SplineRadiusMeters,
            Is.LessThan(TrafficPerformancePolicy.HardDespawnDistanceMeters));
        Assert.That(TrafficPerformancePolicy.VisibleDespawnDistanceMeters,
            Is.LessThan(TrafficPerformancePolicy.HardDespawnDistanceMeters));
        Assert.That(TrafficPerformancePolicy.MaxFullAiVehicles, Is.LessThan(20),
            "full physics is the expensive tier and must be a minority of the fleet");
        Assert.That(TrafficPerformancePolicy.FullAiCeiling, Is.GreaterThanOrEqualTo(
            TrafficPerformancePolicy.MaxFullAiVehicles));
    }

    [Test]
    public void SplineCadenceOnlyCoarsensDistantVehicles()
    {
        Assert.That(TrafficPerformancePolicy.SplineUpdateInterval(40f), Is.EqualTo(0f),
            "near traffic still updates every frame");
        Assert.That(TrafficPerformancePolicy.SplineUpdateInterval(
            TrafficPerformancePolicy.CoarseSimulationDistanceMeters),
            Is.EqualTo(TrafficPerformancePolicy.CoarseUpdateIntervalSeconds));
        Assert.That(TrafficPerformancePolicy.SplineUpdateInterval(
            TrafficPerformancePolicy.FarSimulationDistanceMeters),
            Is.EqualTo(TrafficPerformancePolicy.FarUpdateIntervalSeconds));

        float previous = 0f;
        for (float distance = 0f; distance <= 800f; distance += 40f)
        {
            float interval = TrafficPerformancePolicy.SplineUpdateInterval(distance);
            Assert.That(interval, Is.GreaterThanOrEqualTo(previous),
                "the update interval must never get cheaper as a car gets closer");
            previous = interval;
        }
    }

    [Test]
    public void DensityFillRehomesAnythingOutsideTheSplineBand()
    {
        Assert.That(TrafficPerformancePolicy.DensitySpawnBandMeters,
            Is.EqualTo(TrafficPerformancePolicy.SplineRadiusMeters),
            "a body re-homed past the spline band would be retired on the next tier tick");
        Assert.That(TrafficPerformancePolicy.DensitySpawnBandMeters,
            Is.LessThan(TrafficPerformancePolicy.HardDespawnDistanceMeters));

        Assert.That(VehiclePool.NeedsDensityRehome(
            TrafficPerformancePolicy.DensitySpawnBandMeters - 1f), Is.False);
        Assert.That(VehiclePool.NeedsDensityRehome(
            TrafficPerformancePolicy.DensitySpawnBandMeters + 1f), Is.True,
            "the density fill must move a far body into the band, not switch it on where it stands");
        Assert.That(VehiclePool.NeedsDensityRehome(
            TrafficPerformancePolicy.HardDespawnDistanceMeters), Is.True);
    }

    [Test]
    public void ConsumeStepWaitsForTheIntervalThenKeepsTheWholeStep()
    {
        float accumulated = 0f;
        Assert.That(SplineVehicle.ConsumeStep(ref accumulated, 0.02f, 0.05f), Is.EqualTo(0f));
        Assert.That(SplineVehicle.ConsumeStep(ref accumulated, 0.02f, 0.05f), Is.EqualTo(0f));
        Assert.That(SplineVehicle.ConsumeStep(ref accumulated, 0.02f, 0.05f),
            Is.EqualTo(0.06f).Within(1e-4f), "the accumulated time is simulated, not dropped");
        Assert.That(accumulated, Is.EqualTo(0f));

        float everyFrame = 0f;
        Assert.That(SplineVehicle.ConsumeStep(ref everyFrame, 0.016f, 0f), Is.EqualTo(0.016f),
            "a zero interval keeps the original per-frame update");
    }

    [Test]
    public void PrepareStripsWheelCollidersAndMeshCollidersButKeepsAnAuthoredBox()
    {
        var root = new GameObject("TrafficBody");
        try
        {
            root.AddComponent<Rigidbody>();
            var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "Visual";
            visual.transform.SetParent(root.transform, false);
            Object.DestroyImmediate(visual.GetComponent<Collider>());

            var wheel = visual.AddComponent<WheelCollider>();
            var mesh = visual.AddComponent<MeshCollider>();
            mesh.sharedMesh = visual.GetComponent<MeshFilter>().sharedMesh;
            var authoredBox = root.AddComponent<BoxCollider>();
            authoredBox.size = new Vector3(1.8f, 1.4f, 4.2f);

            TrafficBodyOptimizer.Report report = TrafficBodyOptimizer.Prepare(root);

            Assert.That(report.wheelCollidersRemoved, Is.EqualTo(1));
            Assert.That(report.meshCollidersRemoved, Is.EqualTo(1));
            Assert.That(root.GetComponentsInChildren<WheelCollider>(true), Is.Empty);
            Assert.That(root.GetComponentsInChildren<MeshCollider>(true), Is.Empty);
            Assert.That(root.GetComponentsInChildren<BoxCollider>(true).Length, Is.EqualTo(1),
                "an authored box is already the simplified shape");
            Assert.That(report.boxColliderAdded, Is.False);
            Assert.That(authoredBox.size, Is.EqualTo(new Vector3(1.8f, 1.4f, 4.2f)));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void PrepareAddsOneBoxColliderWhenOnlyAMeshColliderExisted()
    {
        var root = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            root.name = "TrafficBody";
            Object.DestroyImmediate(root.GetComponent<BoxCollider>());
            var mesh = root.AddComponent<MeshCollider>();
            mesh.sharedMesh = root.GetComponent<MeshFilter>().sharedMesh;

            TrafficBodyOptimizer.Report report = TrafficBodyOptimizer.Prepare(root);

            Assert.That(report.meshCollidersRemoved, Is.EqualTo(1));
            Assert.That(report.boxColliderAdded, Is.True);
            var box = root.GetComponent<BoxCollider>();
            Assert.That(box, Is.Not.Null);
            Assert.That(box.size.x, Is.EqualTo(1f).Within(0.01f));
            Assert.That(box.size.y, Is.EqualTo(1f).Within(0.01f));
            Assert.That(box.size.z, Is.EqualTo(1f).Within(0.01f));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void PrepareDisablesAnimatorAndAudioButKeepsTriggerVolumes()
    {
        var root = new GameObject("TrafficBody");
        try
        {
            var animator = root.AddComponent<Animator>();
            var audioSource = root.AddComponent<AudioSource>();
            var triggerGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            triggerGo.name = "StopTrigger";
            triggerGo.transform.SetParent(root.transform, false);
            Object.DestroyImmediate(triggerGo.GetComponent<BoxCollider>());
            var trigger = triggerGo.AddComponent<MeshCollider>();
            trigger.sharedMesh = triggerGo.GetComponent<MeshFilter>().sharedMesh;
            trigger.convex = true;
            trigger.isTrigger = true;

            TrafficBodyOptimizer.Report report = TrafficBodyOptimizer.Prepare(root);

            Assert.That(report.animatorsDisabled, Is.EqualTo(1));
            Assert.That(report.audioSourcesDisabled, Is.EqualTo(1));
            Assert.That(animator.enabled, Is.False);
            Assert.That(audioSource.enabled, Is.False);
            Assert.That(report.meshCollidersRemoved, Is.EqualTo(0),
                "a trigger volume is gameplay, not a collision mesh");
            Assert.That(triggerGo.GetComponent<MeshCollider>(), Is.Not.Null);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void PrepareAddsThePresentationCullOnlyWhenTheBodyHasLights()
    {
        var plain = new GameObject("PlainTraffic");
        var lit = new GameObject("LitTraffic");
        try
        {
            Assert.That(TrafficBodyOptimizer.Prepare(plain).lightsFound, Is.EqualTo(0));
            Assert.That(plain.GetComponent<TrafficPresentationCull>(), Is.Null,
                "a car with no lamp rig pays nothing");

            var light = lit.AddComponent<Light>();
            light.type = LightType.Point;
            TrafficBodyOptimizer.Report report = TrafficBodyOptimizer.Prepare(lit);
            Assert.That(report.lightsFound, Is.EqualTo(1));
            Assert.That(lit.GetComponent<TrafficPresentationCull>(), Is.Not.Null);

            TrafficBodyOptimizer.Prepare(lit);
            Assert.That(lit.GetComponents<TrafficPresentationCull>().Length, Is.EqualTo(1),
                "preparing the same body twice must not stack cullers");
        }
        finally
        {
            Object.DestroyImmediate(plain);
            Object.DestroyImmediate(lit);
        }
    }

    [Test]
    public void PrepareLeavesThePlayerVehicleAlone()
    {
        var root = new GameObject("PlayerBus");
        try
        {
            root.AddComponent<Rigidbody>();
            var wheel = root.AddComponent<WheelCollider>();
            var audioSource = root.AddComponent<AudioSource>();

            TrafficBodyOptimizer.Report report = TrafficBodyOptimizer.Prepare(root, isPlayerVehicle: true);

            Assert.That(report.Changed, Is.False);
            Assert.That(root.GetComponent<WheelCollider>(), Is.SameAs(wheel),
                "the bus the player drives keeps its wheel colliders");
            Assert.That(audioSource.enabled, Is.True);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void PrepareIsIdempotent()
    {
        var root = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            root.name = "TrafficBody";
            Object.DestroyImmediate(root.GetComponent<BoxCollider>());
            var mesh = root.AddComponent<MeshCollider>();
            mesh.sharedMesh = root.GetComponent<MeshFilter>().sharedMesh;

            TrafficBodyOptimizer.Report first = TrafficBodyOptimizer.Prepare(root);
            TrafficBodyOptimizer.Report second = TrafficBodyOptimizer.Prepare(root);

            Assert.That(first.Changed, Is.True);
            Assert.That(second.Changed, Is.False);
            Assert.That(root.GetComponents<BoxCollider>().Length, Is.EqualTo(1));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }
}
