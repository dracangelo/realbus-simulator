using NUnit.Framework;
using UnityEngine;

public class BusPhysicsTests
{
    [Test]
    public void ParkingBrakePreservesFrontServiceBrakesAndReleasesRearBrakes()
    {
        var root = new GameObject("Brake test");
        try
        {
            var bus = root.AddComponent<BusController>();
            bus.allWheels = new WheelCollider[6];
            for (int index = 0; index < 6; index++)
            {
                var wheel = new GameObject("Wheel");
                wheel.transform.SetParent(root.transform);
                bus.allWheels[index] = wheel.AddComponent<WheelCollider>();
            }
            bus.rearWheels = new[] { bus.allWheels[2], bus.allWheels[3], bus.allWheels[4], bus.allWheels[5] };
            bus.brakeInput = 1f;
            bus.SetParkingBrake(true);
            // Air brakes build pressure over time; let the pedal reach full first.
            for (int step = 0; step < 200; step++) Invoke(bus, "UpdatePedals");
            Invoke(bus, "ApplyBrakes");
            Invoke(bus, "ApplyParkingBrake");
            // 36 000 Nm total service brake over six wheels; the parking brake
            // holds each rear wheel with the full figure.
            Assert.AreEqual(36000f, bus.maxBrakeTorque, 0.01f);
            Assert.AreEqual(6000f, bus.allWheels[0].brakeTorque, 0.01f);
            Assert.AreEqual(36000f, bus.allWheels[2].brakeTorque, 0.01f);
            bus.SetParkingBrake(false);
            bus.brakeInput = 0f;
            for (int step = 0; step < 200; step++) Invoke(bus, "UpdatePedals");
            Invoke(bus, "ApplyBrakes");
            Invoke(bus, "ApplyParkingBrake");
            Assert.AreEqual(0f, bus.allWheels[2].brakeTorque);
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void MobileReleaseClearsAllInputs()
    {
        var root = new GameObject("Input test");
        try
        {
            var bus = root.AddComponent<BusController>();
            bus.SetMobileInput(1f, 1f, -1f);
            bus.SetMobileInput(0f, 0f, 0f);
            Assert.AreEqual(0f, bus.throttleInput);
            Assert.AreEqual(0f, bus.brakeInput);
            Assert.AreEqual(0f, bus.steerInput);
        }
        finally { Object.DestroyImmediate(root); }
    }

    static void Invoke(BusController bus, string name)
    {
        typeof(BusController).GetMethod(name, System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic).Invoke(bus, null);
    }

    [Test]
    public void SteeringMirrorsAndInnerWheelTurnsFurther()
    {
        Vector2 right = BusController.AckermannAngles(30f, 6.2f, 2.1f);
        Vector2 left = BusController.AckermannAngles(-30f, 6.2f, 2.1f);
        Assert.Greater(right.y, right.x);
        Assert.AreEqual(-right.y, left.x, 0.001f);
        Assert.AreEqual(-right.x, left.y, 0.001f);
        Assert.AreEqual(Vector2.zero, BusController.AckermannAngles(0f, 6.2f, 2.1f));
    }

    [Test]
    public void AutomaticTransmissionHonorsThresholdsAndReverse()
    {
        var transmission = ScriptableObject.CreateInstance<TransmissionSystem>();
        try
        {
            Assert.IsFalse(transmission.UpdateAutomatic(1999f, 2500f));
            Assert.IsTrue(transmission.UpdateAutomatic(2000f, 2500f));
            Assert.AreEqual(1, transmission.currentGear);
            Assert.IsTrue(transmission.UpdateAutomatic(875f, 2500f));
            Assert.AreEqual(0, transmission.currentGear);
            transmission.currentGear = -1;
            Assert.IsFalse(transmission.UpdateAutomatic(2500f, 2500f));
            Assert.AreEqual(-4.5f, transmission.GetCurrentRatio());
        }
        finally { Object.DestroyImmediate(transmission); }
    }

    [Test]
    public void GearRatedTopSpeedLimitsThrottleAndForcesTheUpshift()
    {
        var transmission = ScriptableObject.CreateInstance<TransmissionSystem>();
        try
        {
            // First gear is rated to 12 km/h, so the gearbox shifts up instead of
            // holding the engine against a limit the bus has already reached.
            Assert.IsTrue(transmission.UpdateAutomatic(800f, 2500f, 12f));
            Assert.AreEqual(1, transmission.currentGear);
            Assert.AreEqual(1f, transmission.ThrottleFactorAtSpeed(20f), .001f,
                "below top gear an automatic shifts up rather than cutting power");

            // A manual gearbox has no shift to make, so the gear's limit is a real cut.
            transmission.automatic = false;
            transmission.currentGear = 0;
            Assert.AreEqual(1f, transmission.ThrottleFactorAtSpeed(6f), .001f);
            Assert.Less(transmission.ThrottleFactorAtSpeed(11.9f), .5f,
                "the throttle must be nearly shut as first gear reaches its limit");
            Assert.AreEqual(0f, transmission.ThrottleFactorAtSpeed(12f), .001f);

            // Reverse has one fixed ratio and its own 10 km/h limit.
            transmission.currentGear = -1;
            Assert.AreEqual(0f, transmission.ThrottleFactorAtSpeed(10f), .001f);
            Assert.AreEqual(1f, transmission.ThrottleFactorAtSpeed(4f), .001f);

            // Top gear is the bus's own top speed, so there is nothing left to shift to.
            transmission.automatic = true;
            transmission.currentGear = transmission.gearRatios.Length - 1;
            Assert.IsFalse(transmission.HasHigherGear());
            Assert.AreEqual(0f, transmission.ThrottleFactorAtSpeed(transmission.GetCurrentMaxSpeed()), .001f);
            Assert.AreEqual(1f, transmission.ThrottleFactorAtSpeed(transmission.GetCurrentMaxSpeed() - 20f), .001f);
        }
        finally { Object.DestroyImmediate(transmission); }
    }

    [Test]
    public void DragOpposesVelocityAndScalesWithSpeedSquared()
    {
        Vector3 first = AerodynamicsSystem.DragForce(Vector3.forward * 10f, 0.65f, 8.5f, 1.225f);
        Vector3 second = AerodynamicsSystem.DragForce(Vector3.forward * 20f, 0.65f, 8.5f, 1.225f);
        Assert.Less(first.z, 0f);
        Assert.AreEqual(first.z * 4f, second.z, 0.001f);
        Assert.AreEqual(Vector3.zero, AerodynamicsSystem.DragForce(Vector3.zero, 1f, 1f, 1f));
    }

    [Test]
    public void PassengerCenterIsMassWeighted()
    {
        Vector3 center = PassengerLoadDynamics.CombinedCenter(12000f, new Vector3(0f, 1.6f, 0f),
            6000f, new Vector3(0.3f, 2.2f, 0f));
        Assert.AreEqual(0.1f, center.x, 0.0001f);
        Assert.AreEqual(1.8f, center.y, 0.0001f);
    }

    [Test]
    public void ManualRetarderStaysOnOnLevelRoad()
    {
        var root = new GameObject("Retarder test");
        try
        {
            var bus = root.AddComponent<BusController>();
            bus.currentSpeedKmh = 50f;
            bus.ToggleRetarder();
            Invoke(bus, "UpdateAutoRetarder");
            Assert.IsTrue(bus.RetarderActive, "the auto logic must not release a retarder the driver switched on");
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void AutoRetarderEngagesOnDescentAndHonoursDriverSwitchOff()
    {
        var root = new GameObject("Retarder descent test");
        try
        {
            var bus = root.AddComponent<BusController>();
            var grade = typeof(BusController).GetField("<CurrentRoadGrade>k__BackingField",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            bus.currentSpeedKmh = 50f;
            grade.SetValue(bus, -0.08f);
            Invoke(bus, "UpdateAutoRetarder");
            Assert.IsTrue(bus.RetarderActive);

            bus.ToggleRetarder();
            Invoke(bus, "UpdateAutoRetarder");
            Assert.IsFalse(bus.RetarderActive, "switching it off mid-descent must stick");

            grade.SetValue(bus, 0f);
            Invoke(bus, "UpdateAutoRetarder");
            grade.SetValue(bus, -0.08f);
            Invoke(bus, "UpdateAutoRetarder");
            Assert.IsTrue(bus.RetarderActive, "a new descent re-arms the auto retarder");

            grade.SetValue(bus, 0f);
            Invoke(bus, "UpdateAutoRetarder");
            Assert.IsFalse(bus.RetarderActive, "an auto-engaged retarder releases when the descent ends");
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void RetarderBuildsWithSpeedThenHoldsFullTorque()
    {
        Assert.AreEqual(0f, BusController.RetarderWheelTorque(10500f, 0f, 35f), "no hold at a standstill");
        Assert.AreEqual(5250f, BusController.RetarderWheelTorque(10500f, 17.5f, 35f), 0.01f);
        Assert.AreEqual(10500f, BusController.RetarderWheelTorque(10500f, 35f, 35f), 0.01f);
        Assert.AreEqual(10500f, BusController.RetarderWheelTorque(10500f, 80f, 35f), 0.01f, "flat above full effect");
        Assert.AreEqual(5250f, BusController.RetarderWheelTorque(10500f, -17.5f, 35f), 0.01f, "opposes reverse too");

        // A 13.2 t city bus on 0.528 m wheels: 1-2 m/s² at 50 km/h, like a real retarder.
        var spec = ScriptableObject.CreateInstance<BusSpec>();
        try
        {
            float decel = BusController.RetarderWheelTorque(spec.retarderStrength, 50f, 35f) / (0.528f * 13200f);
            Assert.That(decel, Is.InRange(1f, 2f));
        }
        finally { Object.DestroyImmediate(spec); }
    }

    [Test]
    public void AutoRetarderHoldsTheSpeedTheDescentStartedAt()
    {
        Assert.AreEqual(0f, BusController.AutoRetarderShare(48f, 50f), "below the held speed it lets the bus run");
        Assert.AreEqual(1f, BusController.AutoRetarderShare(54f, 50f), "well above it, full torque");
        float atHold = BusController.AutoRetarderShare(50f, 50f);
        Assert.That(atHold, Is.InRange(0.2f, 0.5f), "at the held speed it balances a typical grade");

        var root = new GameObject("Retarder hold test");
        try
        {
            var bus = root.AddComponent<BusController>();
            var grade = typeof(BusController).GetField("<CurrentRoadGrade>k__BackingField",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var hold = typeof(BusController).GetField("retarderHoldKmh",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            bus.currentSpeedKmh = 46f;
            grade.SetValue(bus, -0.08f);
            Invoke(bus, "UpdateAutoRetarder");
            Assert.IsTrue(bus.RetarderActive);
            Assert.AreEqual(46f, (float)hold.GetValue(bus), 0.01f, "holds the speed it engaged at");
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void SteeringPicksInnerWheelBySideNotArrayOrder()
    {
        var root = new GameObject("Steer test");
        try
        {
            var bus = root.AddComponent<BusController>();
            var right = new GameObject("FR").AddComponent<WheelCollider>();
            var left = new GameObject("FL").AddComponent<WheelCollider>();
            right.transform.SetParent(root.transform);
            left.transform.SetParent(root.transform);
            right.transform.localPosition = new Vector3(1.05f, 0f, 3f);
            left.transform.localPosition = new Vector3(-1.05f, 0f, 3f);
            bus.steerWheels = new[] { right, left }; // deliberately right-first
            bus.steerInput = 1f;                      // turning right
            for (int step = 0; step < 200; step++) Invoke(bus, "ApplySteering");
            Assert.Greater(right.steerAngle, left.steerAngle, "the inner (right) wheel must steer further");
            Assert.Greater(left.steerAngle, 0f);
        }
        finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void CrosswindPushesSidewaysAndHeadwindAddsDrag()
    {
        Vector3 side = AerodynamicsSystem.CrosswindForce(Vector3.right * 10f, Vector3.right, 36f, 1.225f);
        Assert.AreEqual(0.5f * 1.225f * 36f * 100f, side.x, 0.01f);
        Assert.AreEqual(-side.x, AerodynamicsSystem.CrosswindForce(Vector3.left * 10f, Vector3.right, 36f, 1.225f).x, 0.01f);

        Vector3 still = AerodynamicsSystem.DragAirVelocity(Vector3.forward * 20f, Vector3.zero, Vector3.right);
        Vector3 headwind = AerodynamicsSystem.DragAirVelocity(Vector3.forward * 20f, Vector3.back * 5f, Vector3.right);
        Vector3 crosswind = AerodynamicsSystem.DragAirVelocity(Vector3.forward * 20f, Vector3.right * 5f, Vector3.right);
        Assert.AreEqual(25f, headwind.z, 0.0001f);
        Assert.AreEqual(still, crosswind, "crosswind is handled by the side force, not frontal drag");
    }

    [Test]
    public void BoardingRidersShiftCenterTowardTheirSide()
    {
        var boarding = new PassengerAgent(0, 1, 60f, false);
        boarding.BeginBoarding();
        Assert.AreEqual(0f, PassengerLoadDynamics.AboardWeight(boarding), "a rider on the platform does not load the bus");
        boarding.boardingLerp = 0.5f;
        Assert.AreEqual(0.5f, PassengerLoadDynamics.AboardWeight(boarding), 0.0001f);

        var seated = new PassengerAgent(0, 1, 60f, false) { busLocalPosition = new Vector3(0.8f, 1.1f, 0f) };
        Vector3 sum = Vector3.zero;
        float riders = PassengerLoadDynamics.AccumulateTracked(new[] { seated, seated }, 0.1f, ref sum);
        Assert.AreEqual(2f, riders, 0.0001f);
        Vector3 loadCenter = sum / riders;
        Assert.AreEqual(0.8f, loadCenter.x, 0.0001f);
        Assert.AreEqual(1.2f, loadCenter.y, 0.0001f);
        Vector3 combined = PassengerLoadDynamics.CombinedCenter(12000f, new Vector3(0f, 1.6f, 0f), 150f, loadCenter);
        Assert.Greater(combined.x, 0f, "riders on the right pull the centre of mass right");
        Assert.Less(combined.y, 1.6f);
    }

    [Test]
    public void AirBrakesBuildInTwoStagesAndReleaseQuickly()
    {
        const float dt = 0.02f;
        float pressure = 0f;
        // Fast first stage: a tap reaches normal-stop pressure in under 0.2 s...
        for (int step = 0; step < 10; step++)
            pressure = BusController.StepBrakePressure(pressure, 1f, dt, 0.3f, 0.18f, 1.3f, 0.35f);
        Assert.AreEqual(0.3f, pressure, 0.05f);
        // ...full pressure only once the pedal has been held for well over a second.
        float afterHalfSecond = pressure;
        for (int step = 0; step < 15; step++)
            afterHalfSecond = BusController.StepBrakePressure(afterHalfSecond, 1f, dt, 0.3f, 0.18f, 1.3f, 0.35f);
        Assert.Less(afterHalfSecond, 0.7f);
        float full = afterHalfSecond;
        for (int step = 0; step < 100; step++)
            full = BusController.StepBrakePressure(full, 1f, dt, 0.3f, 0.18f, 1.3f, 0.35f);
        Assert.AreEqual(1f, full, 0.0001f);
        float released = full;
        for (int step = 0; step < 18; step++)
            released = BusController.StepBrakePressure(released, 0f, dt, 0.3f, 0.18f, 1.3f, 0.35f);
        Assert.AreEqual(0f, released, 0.0001f);
    }

    [Test]
    public void ThrottleSpoolsUpAndClosesFaster()
    {
        float throttle = 0f;
        for (int step = 0; step < 20; step++) throttle = BusController.StepPedal(throttle, 1f, 0.02f, 0.9f, 0.25f);
        Assert.AreEqual(0.4f / 0.9f, throttle, 0.001f);
        for (int step = 0; step < 13; step++) throttle = BusController.StepPedal(throttle, 0f, 0.02f, 0.9f, 0.25f);
        Assert.AreEqual(0f, throttle, 0.0001f);
    }

    [Test]
    public void IdleCreepHoldsItsGradeAtRestAndFadesByCreepSpeed()
    {
        float atRest = BusController.CreepForce(12000f, 9.81f, 0.035f, 0f, 5f);
        Assert.AreEqual(12000f * 9.81f * 0.035f, atRest, 0.01f);
        Assert.AreEqual(atRest * 0.5f, BusController.CreepForce(12000f, 9.81f, 0.035f, 2.5f, 5f), 0.01f);
        Assert.AreEqual(0f, BusController.CreepForce(12000f, 9.81f, 0.035f, 5f, 5f));
        Assert.AreEqual(atRest, BusController.CreepForce(12000f, 9.81f, 0.035f, -2f, 5f), 0.01f,
            "rolling back against the selected gear gets the full creep");
    }

    [Test]
    public void EngineBrakingIsZeroAtIdleAndStrongerInLowGear()
    {
        Assert.AreEqual(0f, BusController.EngineBrakeWheelTorque(500f, 500f, 2500f, 160f, 3.5f, 4.1f));
        float first = BusController.EngineBrakeWheelTorque(2000f, 500f, 2500f, 160f, 3.5f, 4.1f);
        float top = BusController.EngineBrakeWheelTorque(2000f, 500f, 2500f, 160f, 0.68f, 4.1f);
        Assert.Greater(first, top * 5f);
        Assert.AreEqual(first, BusController.EngineBrakeWheelTorque(2000f, 500f, 2500f, 160f, -3.5f, 4.1f), 0.001f);
    }

    [Test]
    public void GearChangeDipsDriveAndRecovers()
    {
        Assert.AreEqual(0.45f, BusController.ShiftTorqueFactor(0.45f, 0.45f, 0.55f), 0.0001f);
        Assert.AreEqual(1f, BusController.ShiftTorqueFactor(0f, 0.45f, 0.55f));
        Assert.Greater(BusController.ShiftTorqueFactor(0.1f, 0.45f, 0.55f), BusController.ShiftTorqueFactor(0.3f, 0.45f, 0.55f));
    }

    [Test]
    public void RoadSurfacesRankByGripAndDrag()
    {
        var dry = new RoadConditions.RoadWeather();
        var asphalt = RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Asphalt, dry, 40f);
        var cobbles = RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Cobblestone, dry, 40f);
        var dirt = RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Dirt, dry, 40f);
        Assert.AreEqual(1f, asphalt.grip, 0.0001f);
        Assert.Greater(asphalt.grip, cobbles.grip);
        Assert.Greater(cobbles.grip, dirt.grip);
        Assert.Less(asphalt.rollingResistance, cobbles.rollingResistance);
        Assert.Less(cobbles.rollingResistance, dirt.rollingResistance);
        Assert.Greater(dirt.roughness, asphalt.roughness);
    }

    [Test]
    public void WeatherCutsGripMostWhereItShould()
    {
        var wet = new RoadConditions.RoadWeather { wetness = 1f };
        var asphalt = RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Asphalt, wet, 40f);
        var cobbles = RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Cobblestone, wet, 40f);
        var mud = RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Dirt, wet, 40f);
        Assert.Less(asphalt.grip, 1f);
        Assert.Less(cobbles.grip / 0.85f, asphalt.grip, "wet setts lose proportionally more than wet tarmac");
        Assert.Greater(mud.rollingResistance, RoadConditions.ProfileFor(RoadSurfaceDetector.RoadType.Dirt).dryRolling * 2f);

        var flooded = new RoadConditions.RoadWeather { wetness = 1f, standingWater = 1f };
        Assert.AreEqual(asphalt.grip, RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Asphalt, flooded, 40f).grip, 0.0001f,
            "no aquaplaning at city speed");
        Assert.Less(RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Asphalt, flooded, 90f).grip, asphalt.grip * 0.7f);

        var icy = new RoadConditions.RoadWeather { ice = 1f };
        Assert.AreEqual(RoadConditions.IceGrip, RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Asphalt, icy, 30f).grip, 0.0001f);
    }

    [Test]
    public void RoadsWetQuicklyDrySlowlyAndFreezeWhenCold()
    {
        var rain = RoadConditions.TargetFor(WeatherState.HeavyRain, 1f, 15f);
        Assert.AreEqual(1f, rain.wetness, 0.0001f);
        var road = new RoadConditions.RoadWeather();
        for (int step = 0; step < 50 * 60; step++) road = RoadConditions.Step(road, rain, 0.02f, 15f);
        Assert.AreEqual(1f, road.wetness, 0.0001f, "a minute of heavy rain soaks the road");

        var clear = RoadConditions.TargetFor(WeatherState.Clear, 0f, 15f);
        for (int step = 0; step < 50 * 60; step++) road = RoadConditions.Step(road, clear, 0.02f, 15f);
        Assert.Greater(road.wetness, 0.7f, "a minute after the rain stops the road is still wet");
        Assert.Less(road.standingWater, 0.01f, "standing water drains first");

        for (int step = 0; step < 50 * 90; step++) road = RoadConditions.Step(road, clear, 0.02f, -3f);
        Assert.Greater(road.ice, 0.5f, "a wet road below freezing turns to black ice");
    }

    [Test]
    public void RollingResistanceOpposesMotionAndCannotPushAStoppedBus()
    {
        Assert.AreEqual(-0.01f * 20000f, BusSurfaceLoads.RollingResistanceForce(0.01f, 20000f, 5f, 0.4f), 0.001f);
        Assert.AreEqual(0.01f * 20000f, BusSurfaceLoads.RollingResistanceForce(0.01f, 20000f, -5f, 0.4f), 0.001f);
        Assert.AreEqual(0f, BusSurfaceLoads.RollingResistanceForce(0.01f, 20000f, 0f, 0.4f), 0.0001f);
        Assert.AreEqual(0f, BusSurfaceLoads.RoughnessFraction(12.3f, 1.6f, 0.37f, 1f, 0f, 35f, 0.14f), "no ride input at a standstill");
        float rough = 0f;
        for (int i = 0; i < 200; i++)
            rough = Mathf.Max(rough, Mathf.Abs(BusSurfaceLoads.RoughnessFraction(i * 0.37f, 1.6f, 0.37f, 1f, 35f, 35f, 0.14f)));
        Assert.Greater(rough, 0.03f);
        Assert.LessOrEqual(rough, 0.14f);
    }

    [Test]
    public void OsmTagsSelectSurfaceAndRoughness()
    {
        Assert.AreEqual(RoadSurfaceDetector.RoadType.Dirt, RoadSurfaceType.FromOsm("compacted"));
        Assert.AreEqual(RoadSurfaceDetector.RoadType.Cobblestone, RoadSurfaceType.FromOsm("paving_stones"));
        Assert.AreEqual(RoadSurfaceDetector.RoadType.Asphalt, RoadSurfaceType.FromOsm(null));
        Assert.AreEqual(-1f, RoadSurfaceType.RoughnessFromOsmSmoothness(null));
        Assert.Greater(RoadSurfaceType.RoughnessFromOsmSmoothness("bad"), RoadSurfaceType.RoughnessFromOsmSmoothness("good"));
    }

    [Test]
    public void EngineHasTimelineTorqueCurveByDefault()
    {
        var engine = ScriptableObject.CreateInstance<EngineSystem>();
        try { Assert.AreEqual(1200f, engine.GetTorque(1200f), 0.001f); }
        finally { Object.DestroyImmediate(engine); }
    }
}
