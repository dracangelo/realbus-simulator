using NUnit.Framework;
using UnityEngine;

/// <summary>Denser streets, AI indicators, passing a stopped bus, matatus and the rush-hour jam.</summary>
public class TrafficEnhancementTests
{
    // ── Density ─────────────────────────────────────────────────────────

    [Test]
    public void SpawnsFavourTheStreetsInSight()
    {
        Assert.AreEqual(1f, TrafficPerformancePolicy.SpawnAcceptance(40f));
        Assert.AreEqual(1f, TrafficPerformancePolicy.SpawnAcceptance(TrafficPerformancePolicy.NearSpawnRadiusMeters));
        Assert.AreEqual(TrafficPerformancePolicy.FarSpawnAcceptance,
            TrafficPerformancePolicy.SpawnAcceptance(TrafficPerformancePolicy.DensitySpawnBandMeters), 1e-5f);
        Assert.Greater(TrafficPerformancePolicy.SpawnAcceptance(220f), TrafficPerformancePolicy.SpawnAcceptance(350f));
    }

    [Test]
    public void PeakFleetIsDenserButStillUnderTheOldSpikeFleet()
    {
        int pool = TrafficPerformancePolicy.PoolSize(true);
        int quiet = TrafficPerformancePolicy.ActiveVehicleTarget(pool, RealismRules.DailyTrafficVolume(3f * 60f),
            TrafficPerformancePolicy.MinActiveVehicles(true), TrafficPerformancePolicy.MinActiveFraction, TrafficPerformancePolicy.MaxActiveFraction);
        int peak = TrafficPerformancePolicy.ActiveVehicleTarget(pool, RealismRules.DailyTrafficVolume(7.5f * 60f),
            TrafficPerformancePolicy.MinActiveVehicles(true), TrafficPerformancePolicy.MinActiveFraction, TrafficPerformancePolicy.MaxActiveFraction);
        Assert.Greater(quiet, 40, "more than the old 36 at the quietest hour");
        Assert.Greater(peak, 84, "more than the old 84 at the peak");
        Assert.Less(peak, 147, "still under the fleet that caused frame spikes");
    }

    // ── Rush hour ───────────────────────────────────────────────────────

    [Test]
    public void TrafficCrawlsOnlyAtThePeaks()
    {
        float midday = RealismRules.DailyTrafficVolume(12f * 60f);
        float morning = RealismRules.DailyTrafficVolume(7.5f * 60f);
        float night = RealismRules.DailyTrafficVolume(3f * 60f);
        Assert.AreEqual(1f, RushHour.SpeedFactor(midday), 1e-5f, "an ordinary day flows freely");
        Assert.AreEqual(1f, RushHour.SpeedFactor(night), 1e-5f);
        Assert.AreEqual(RushHour.PeakSpeedFactor, RushHour.SpeedFactor(morning), 0.05f, "the peak crawls");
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
        float share = manned / (float)total;
        Assert.That(share, Is.InRange(0.2f, 0.47f));
        Vector3 junction = new Vector3(123f, 0f, -456f);
        Assert.AreEqual(RushHour.IsPoliceJunction(junction, 4), RushHour.IsPoliceJunction(junction, 4), "stable day to day");
    }

    [Test]
    public void OfficerFacesTheTrafficHeHolds()
    {
        Vector3 officer = new Vector3(-6f, 0f, -6f), centre = Vector3.zero;
        Assert.AreEqual(Vector3.right, TrafficPoliceOfficer.FacingFor(true, officer, centre), "axis A moving: hold the cross street");
        Assert.AreEqual(Vector3.forward, TrafficPoliceOfficer.FacingFor(false, officer, centre));
        Assert.AreEqual(Vector3.left, TrafficPoliceOfficer.FacingFor(true, new Vector3(6f, 0f, 2f), centre));
    }

    [Test]
    public void PoliceControlLengthensTheJunctionsCycle()
    {
        var go = new GameObject("Junction");
        try
        {
            var junction = go.AddComponent<TrafficSignalJunction>();
            Assert.IsFalse(junction.PoliceControlled);
            junction.SetPoliceControl(true);
            Assert.IsTrue(junction.PoliceControlled);
            float normal = TrafficSignalJunction.CycleLength(junction.greenSeconds, junction.amberSeconds, junction.allRedSeconds);
            float police = TrafficSignalJunction.CycleLength(junction.greenSeconds * RushHour.PoliceGreenScale, junction.amberSeconds, junction.allRedSeconds);
            Assert.Greater(police, normal * 1.8f, "long phases to clear the queues");
            junction.SetPoliceControl(false);
            Assert.IsFalse(junction.PoliceControlled);
        }
        finally { Object.DestroyImmediate(go); }
    }

    // ── Passing a stopped bus ───────────────────────────────────────────

    [Test]
    public void ImpatienceFollowsTemperament()
    {
        float cautious = DriverBehaviour.PassStoppedPatienceSeconds(DriverBehaviour.Create(DriverTemperament.Cautious, 1));
        float relaxed = DriverBehaviour.PassStoppedPatienceSeconds(DriverBehaviour.Create(DriverTemperament.Relaxed, 1));
        float aggressive = DriverBehaviour.PassStoppedPatienceSeconds(DriverBehaviour.Create(DriverTemperament.Aggressive, 1));
        Assert.Greater(cautious, relaxed);
        Assert.Greater(relaxed, aggressive);
    }

    [Test]
    public void OncomingGapCoversThePassAndTheApproachingCar()
    {
        var cautious = DriverBehaviour.Create(DriverTemperament.Cautious, 1);
        var aggressive = DriverBehaviour.Create(DriverTemperament.Aggressive, 1);
        float pass = DriverBehaviour.PassLengthMeters(4f, 12f, 4.5f);
        Assert.AreEqual(26.5f, pass, 1e-4f, "gap + bus + car + room to pull back in");
        Assert.AreEqual(pass, DriverBehaviour.OncomingClearanceMeters(cautious, pass, 6.7f, 0f), 1e-4f, "nothing coming: just the pass");
        float careful = DriverBehaviour.OncomingClearanceMeters(cautious, pass, 6.7f, 12f);
        float bold = DriverBehaviour.OncomingClearanceMeters(aggressive, pass, 6.7f, 12f);
        Assert.Greater(careful, bold, "an aggressive driver takes a tighter gap");
        Assert.Greater(bold, pass + 40f, "but still not a suicidal one");
    }

    [Test]
    public void OncomingShiftCrossesTheCentreLine()
    {
        // Left-hand traffic, 3.5 m lanes: the own lane sits 1.75 m left of the
        // centre line (negative offset), so the oncoming lane is 3.5 m to the right.
        Assert.AreEqual(3.5f, DriverBehaviour.OncomingLaneShift(-1.75f, -1.75f), 1e-5f);
        Assert.AreEqual(7f, DriverBehaviour.OncomingLaneShift(-5.25f, -1.75f), 1e-5f, "from the second lane out");
        Assert.AreEqual(-3.5f, DriverBehaviour.OncomingLaneShift(1.75f, 1.75f), 1e-5f, "right-hand traffic mirrors it");
    }

    // ── Indicators ──────────────────────────────────────────────────────

    [Test]
    public void TurnsAreSignedRightPositive()
    {
        Assert.AreEqual(90f, DriverBehaviour.SignedTurnAngle(Vector3.forward, Vector3.right), 1e-3f);
        Assert.AreEqual(-90f, DriverBehaviour.SignedTurnAngle(Vector3.forward, Vector3.left), 1e-3f);
        Assert.AreEqual(0f, DriverBehaviour.SignedTurnAngle(Vector3.forward, Vector3.forward), 1e-3f);
    }

    [Test]
    public void DriversSignalTurnsAndLaneChanges()
    {
        Assert.AreEqual(1, DriverBehaviour.SignalFor(2f, 0f, 500f, 40f), "moving right a lane");
        Assert.AreEqual(-1, DriverBehaviour.SignalFor(-2f, 90f, 10f, 40f), "the lane change wins over the turn");
        Assert.AreEqual(1, DriverBehaviour.SignalFor(0f, 85f, 25f, 30f), "turning right at the junction ahead");
        Assert.AreEqual(-1, DriverBehaviour.SignalFor(0f, -85f, 25f, 30f));
        Assert.AreEqual(0, DriverBehaviour.SignalFor(0f, 85f, 200f, 30f), "too early to signal");
        Assert.AreEqual(0, DriverBehaviour.SignalFor(0f, 12f, 10f, 30f), "a bend is not a turn");
        Assert.AreEqual(0, DriverBehaviour.SignalFor(0.1f, 0f, 500f, 40f), "lane-keeping wobble");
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

    // ── Matatus ─────────────────────────────────────────────────────────

    [Test]
    public void MostMinibusesAreMatatus()
    {
        int matatus = 0;
        for (int slot = 0; slot < 2000; slot++) if (MatatuRules.IsMatatu(slot)) matatus++;
        Assert.That(matatus / 2000f, Is.InRange(0.68f, 0.82f));
        Assert.AreEqual(MatatuRules.IsMatatu(17), MatatuRules.IsMatatu(17), "stable per pool slot");
    }

    [Test]
    public void MatatuDriversAreImpatient()
    {
        for (int i = 0; i < 20; i++)
        {
            var driver = MatatuRules.Driver(i / 20f, i);
            Assert.That(driver.temperament, Is.EqualTo(DriverTemperament.Aggressive).Or.EqualTo(DriverTemperament.Assertive));
            Assert.IsFalse(driver.yieldsToBus, "a matatu never lets the bus out");
            Assert.LessOrEqual(driver.hornPatienceSeconds, 2.5f);
            Assert.LessOrEqual(driver.launchReactionSeconds, 0.35f);
        }
    }

    [Test]
    public void MatatusStopForFaresAndSometimesTakeTheBusStop()
    {
        Assert.AreEqual(180f, MatatuRules.NextStopAfterMeters(0f));
        Assert.AreEqual(450f, MatatuRules.NextStopAfterMeters(1f));
        Assert.Greater(MatatuRules.HoldSeconds(0f, true), MatatuRules.HoldSeconds(1f, false) - 1.5f, "a real stop is worth waiting at");
        Assert.IsTrue(MatatuRules.TakesPlayerStop(0.1f));
        Assert.IsFalse(MatatuRules.TakesPlayerStop(0.9f));
        Assert.IsTrue(MatatuRules.StopInReach(50f, 3f));
        Assert.IsFalse(MatatuRules.StopInReach(10f, 3f), "too close to pull in");
        Assert.IsFalse(MatatuRules.StopInReach(50f, 20f), "a stop on another street");
        Assert.AreEqual(MatatuRules.PaintFor(5), MatatuRules.PaintFor(5));
    }
}
