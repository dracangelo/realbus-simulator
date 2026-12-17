using NUnit.Framework;
using UnityEngine;

public class TrafficRealismTests
{
    static LaneFrame Frame(Vector3 start, Vector3 end)
    {
        Vector3 d = end - start; d.y = 0f;
        return new LaneFrame(start, end, d.normalized, d.magnitude, 0f, 3.2f);
    }

    [Test]
    public void StandingCarCannotTurn()
    {
        Vector3 heading = VehicleKinematics.SteerHeading(Vector3.forward, Vector3.right, 0f, 4.5f, 7f, .5f);
        Assert.AreEqual(0f, Vector3.Angle(Vector3.forward, heading), 1e-3f,
            "a car waiting at a junction must not spin towards its line");
    }

    [Test]
    public void TurnRateFollowsTurningCircleAndGrip()
    {
        // Walking pace: limited by the turning circle.
        Assert.AreEqual(2f / VehicleKinematics.MinTurnRadius(4.5f), VehicleKinematics.MaxYawRate(2f, 4.5f), 1e-4f);
        // Motorway pace: limited by tyre grip, far gentler.
        Assert.AreEqual(VehicleKinematics.LateralGrip / 30f, VehicleKinematics.MaxYawRate(30f, 4.5f), 1e-4f);
        // A bus turns wider than a car.
        Assert.Less(VehicleKinematics.MaxYawRate(4f, 12f), VehicleKinematics.MaxYawRate(4f, 4.5f));
    }

    [Test]
    public void SteeringNeverOvershootsAndStepsAreBounded()
    {
        Vector3 desired = Quaternion.Euler(0f, 10f, 0f) * Vector3.forward;
        Vector3 heading = VehicleKinematics.SteerHeading(Vector3.forward, desired, 10f, 4.5f, 50f, 1f);
        Assert.AreEqual(0f, Vector3.Angle(desired, heading), .01f, "a large step lands on the line, never past it");

        Vector3 small = VehicleKinematics.SteerHeading(Vector3.forward, Vector3.right, 10f, 4.5f, 7f, .02f);
        float turned = Vector3.Angle(Vector3.forward, small) * Mathf.Deg2Rad;
        Assert.LessOrEqual(turned, VehicleKinematics.MaxYawRate(10f, 4.5f) * .02f + 1e-4f);
        Assert.Greater(Vector3.Dot(small, Vector3.right), 0f, "turns the right way");
    }

    [Test]
    public void SteeringPointCarriesIntoTheExitRoad()
    {
        LaneFrame current = Frame(Vector3.zero, new Vector3(0f, 0f, 20f));
        LaneFrame exit = Frame(new Vector3(0f, 0f, 20f), new Vector3(30f, 0f, 20f));
        // 18 m along, 8 m lookahead: 6 m onto the exit road, not the stop line.
        Vector3 aim = VehicleKinematics.PursuitPoint(current, 18f, 8f, exit);
        Assert.AreEqual(new Vector3(6f, 0f, 20f).x, aim.x, 1e-4f);
        Assert.AreEqual(20f, aim.z, 1e-4f);
        // Without a planned exit it stops at the end of the lane, as before.
        Vector3 end = VehicleKinematics.PursuitPoint(current, 18f, 8f, default);
        Assert.AreEqual(20f, end.z, 1e-4f);
        Assert.AreEqual(0f, end.x, 1e-4f);
        // Well before the junction the exit is irrelevant.
        Assert.AreEqual(13f, VehicleKinematics.PursuitPoint(current, 5f, 8f, exit).z, 1e-4f);
    }

    [Test]
    public void PastEndMeasuresAlongTheLane()
    {
        LaneFrame lane = Frame(Vector3.zero, new Vector3(0f, 0f, 20f));
        Assert.AreEqual(-5f, VehicleKinematics.PastEnd(lane, new Vector3(3f, 0f, 15f)), 1e-4f);
        Assert.AreEqual(1f, VehicleKinematics.PastEnd(lane, new Vector3(-4f, 0f, 21f)), 1e-4f);
    }

    [Test]
    public void TrafficHasRealWeight()
    {
        float car = VehicleKinematics.MassFor(AIVehicleController.VehicleType.Car, 4.5f, 1.9f);
        Assert.That(car, Is.InRange(1100f, 1700f));
        Assert.Greater(VehicleKinematics.MassFor(AIVehicleController.VehicleType.Truck, 6.4f, 2.3f), 3000f);
        Assert.Greater(VehicleKinematics.MassFor(AIVehicleController.VehicleType.Bus, 8.5f, 2.5f), car * 2f);
        Assert.Less(VehicleKinematics.MassFor(AIVehicleController.VehicleType.Motorcycle, 2.1f, .8f), 400f);
        // A 12-tonne bus nudging a car at walking pace is a crash for the car, a
        // parking scrape is not.
        Assert.Greater(VehicleKinematics.ImpactDeltaV(new Vector3(0f, 0f, 1400f * 2.5f), car), VehicleKinematics.CrashDeltaV);
        Assert.Less(VehicleKinematics.ImpactDeltaV(new Vector3(0f, 0f, 1400f * .5f), car), VehicleKinematics.CrashDeltaV);
    }

    [Test]
    public void WideModelsAreCappedAtTheirClassWidth()
    {
        // The microbus download is a stubby van: scaled to bus length it was 3.8 m wide.
        Vector3 van = new Vector3(3.77f, 3.63f, 8.5f);
        float scale = TrafficModelRules.NormalisingScale(van, AIVehicleController.VehicleType.Bus);
        Assert.AreEqual(TrafficModelRules.MaxWidthMeters(AIVehicleController.VehicleType.Bus), van.x * scale, 1e-3f);
        Assert.Less(van.z * scale, TrafficModelRules.TargetLengthMeters(AIVehicleController.VehicleType.Bus));
        // A normal saloon still comes out at class length.
        Vector3 saloon = new Vector3(1.8f, 1.4f, 4.6f);
        Assert.AreEqual(TrafficModelRules.TargetLengthMeters(AIVehicleController.VehicleType.Car),
            saloon.z * TrafficModelRules.NormalisingScale(saloon, AIVehicleController.VehicleType.Car), 1e-3f);
        // No class is wider than a real lane allows.
        foreach (AIVehicleController.VehicleType type in System.Enum.GetValues(typeof(AIVehicleController.VehicleType)))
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
            float alongMeters = Vector3.Dot(spot - anchor, along);
            float back = Vector3.Dot(spot - anchor, outward);
            Assert.Greater(Mathf.Abs(alongMeters), 1.6f, "beside the mission queue, not in it");
            Assert.Greater(back, 0f, "on the pavement side, never towards the road");
        }
    }
}
