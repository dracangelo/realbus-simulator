using NUnit.Framework;
using UnityEngine;
using Signal = TrafficLight.LightState;
using VType = AIVehicleController.VehicleType;

public class DriverBehaviourTests
{
    const float Midday = 12f * 60f;
    const float MorningRush = 7.5f * 60f;
    const float EveningRush = 17.5f * 60f;
    const float LateNight = 1f * 60f;
    const float MaxBrake = 6f;

    [Test]
    public void TemperamentMixAlwaysSumsToOne([Values(0f, 120f, 300f, 450f, 600f, 720f, 1050f, 1300f, 1439f)] float minutes)
    {
        float[] mix = DriverBehaviour.TemperamentMix(minutes);
        Assert.AreEqual(4, mix.Length);
        float sum = 0f;
        foreach (float share in mix)
        {
            Assert.Greater(share, 0f);
            sum += share;
        }
        Assert.AreEqual(1f, sum, 1e-4f);
    }

    [Test]
    public void RushHourHasMoreImpatientDriversThanMidday()
    {
        float Impatient(float minutes)
        {
            float[] mix = DriverBehaviour.TemperamentMix(minutes);
            return mix[(int)DriverTemperament.Assertive] + mix[(int)DriverTemperament.Aggressive];
        }

        Assert.Greater(Impatient(MorningRush), Impatient(Midday) + 0.15f);
        Assert.Greater(Impatient(EveningRush), Impatient(Midday) + 0.15f);
    }

    [Test]
    public void LateNightHasTheMostSpeeders()
    {
        int aggressive = (int)DriverTemperament.Aggressive;
        float night = DriverBehaviour.TemperamentMix(LateNight)[aggressive];
        Assert.Greater(night, DriverBehaviour.TemperamentMix(Midday)[aggressive]);
        Assert.Greater(night, DriverBehaviour.TemperamentMix(MorningRush)[aggressive]);
    }

    [Test]
    public void TimeWindowsAreWhereTheyShouldBe()
    {
        Assert.AreEqual(1f, DriverBehaviour.RushWeight(MorningRush), 1e-4f);
        Assert.AreEqual(1f, DriverBehaviour.RushWeight(EveningRush), 1e-4f);
        Assert.Less(DriverBehaviour.RushWeight(Midday), 0.1f);
        Assert.AreEqual(1f, DriverBehaviour.NightWeight(LateNight), 1e-4f);
        Assert.AreEqual(0f, DriverBehaviour.NightWeight(Midday), 1e-4f);
        Assert.AreEqual(0f, DriverBehaviour.NightWeight(EveningRush), 1e-4f);
        // Wraps across midnight.
        Assert.AreEqual(DriverBehaviour.NightWeight(LateNight), DriverBehaviour.NightWeight(LateNight + 1440f), 1e-4f);
    }

    [Test]
    public void HeavyVehiclesAreNeverAggressiveAndEmergencyIsAssertive()
    {
        for (int i = 0; i < 200; i++)
        {
            float roll = i / 200f;
            Assert.AreNotEqual(DriverTemperament.Aggressive, DriverBehaviour.PickTemperament(roll, LateNight, VType.Bus));
            Assert.AreNotEqual(DriverTemperament.Aggressive, DriverBehaviour.PickTemperament(roll, MorningRush, VType.Truck));
            Assert.AreEqual(DriverTemperament.Assertive, DriverBehaviour.PickTemperament(roll, Midday, VType.Emergency));
        }
    }

    [Test]
    public void CarsGetEveryTemperament()
    {
        var seen = new bool[4];
        for (int i = 0; i < 200; i++)
            seen[(int)DriverBehaviour.PickTemperament(i / 200f, MorningRush, VType.Car)] = true;
        CollectionAssert.AreEqual(new[] { true, true, true, true }, seen);
        Assert.AreEqual(DriverTemperament.Aggressive, DriverBehaviour.PickTemperament(1f, Midday, VType.Car));
    }

    [Test]
    public void ProfilesAreDeterministicAndOrderedByTemperament()
    {
        for (int t = 0; t < 4; t++)
        {
            var temperament = (DriverTemperament)t;
            var a = DriverBehaviour.Create(temperament, 77);
            var b = DriverBehaviour.Create(temperament, 77);
            Assert.AreEqual(a.speedFactor, b.speedFactor);
            Assert.AreEqual(a.gapScale, b.gapScale);
            Assert.AreEqual(a.yieldsToBus, b.yieldsToBus);
        }

        for (int seed = 0; seed < 300; seed++)
        {
            var cautious = DriverBehaviour.Create(DriverTemperament.Cautious, seed);
            var relaxed = DriverBehaviour.Create(DriverTemperament.Relaxed, seed);
            var assertive = DriverBehaviour.Create(DriverTemperament.Assertive, seed);
            var aggressive = DriverBehaviour.Create(DriverTemperament.Aggressive, seed);

            foreach (var p in new[] { cautious, relaxed, assertive, aggressive })
            {
                Assert.IsTrue(p.IsValid);
                Assert.That(p.speedFactor, Is.InRange(DriverBehaviour.MinSpeedFactor, DriverBehaviour.MaxSpeedFactor));
            }

            Assert.Less(cautious.speedFactor, relaxed.speedFactor);
            Assert.LessOrEqual(relaxed.speedFactor, assertive.speedFactor);
            Assert.LessOrEqual(assertive.speedFactor, aggressive.speedFactor);
            Assert.Greater(cautious.gapScale, relaxed.gapScale);
            Assert.Greater(assertive.gapScale, aggressive.gapScale);
            Assert.Greater(cautious.amberStopDecel, aggressive.amberStopDecel);
            Assert.Greater(cautious.launchReactionSeconds, aggressive.launchReactionSeconds);
            Assert.AreEqual(0f, cautious.redGraceSeconds);
            Assert.AreEqual(0f, relaxed.redGraceSeconds);
            Assert.AreEqual(0f, assertive.redGraceSeconds);
            Assert.LessOrEqual(aggressive.redGraceSeconds, 1f, "red-runners only take the first second, inside the all-red");
        }
    }

    [Test]
    public void YieldingAndRedRunningRatesMatchTemperament()
    {
        const int n = 2000;
        int cautiousYield = 0, aggressiveYield = 0, redRunners = 0;
        for (int seed = 0; seed < n; seed++)
        {
            if (DriverBehaviour.Create(DriverTemperament.Cautious, seed).yieldsToBus) cautiousYield++;
            var aggressive = DriverBehaviour.Create(DriverTemperament.Aggressive, seed);
            if (aggressive.yieldsToBus) aggressiveYield++;
            if (aggressive.redGraceSeconds > 0f) redRunners++;
        }
        Assert.Greater(cautiousYield / (float)n, 0.9f);
        Assert.Less(aggressiveYield / (float)n, 0.1f);
        Assert.That(redRunners / (float)n, Is.InRange(0.3f, 0.5f));
    }

    [Test]
    public void GreenAlwaysGoesAndAStoppedCarNeverLeavesOnAmberOrRed()
    {
        var aggressive = Runner();
        Assert.IsFalse(DriverBehaviour.MustStopForSignal(Signal.Green, 0f, 5f, 0f, aggressive, MaxBrake));
        Assert.IsTrue(DriverBehaviour.MustStopForSignal(Signal.Amber, 0f, 5f, 0f, aggressive, MaxBrake));
        Assert.IsTrue(DriverBehaviour.MustStopForSignal(Signal.Red, 0.1f, 5f, 0f, aggressive, MaxBrake));
    }

    [Test]
    public void AmberSplitsCautiousAndAggressiveDrivers()
    {
        // 10 m/s, 25 m out: a 2 m/s² stop.
        var cautious = DriverBehaviour.Create(DriverTemperament.Cautious, 3);
        var relaxed = DriverBehaviour.Create(DriverTemperament.Relaxed, 3);
        var aggressive = DriverBehaviour.Create(DriverTemperament.Aggressive, 3);
        Assert.IsTrue(DriverBehaviour.MustStopForSignal(Signal.Amber, 0.5f, 25f, 10f, cautious, MaxBrake));
        Assert.IsTrue(DriverBehaviour.MustStopForSignal(Signal.Amber, 0.5f, 25f, 10f, relaxed, MaxBrake));
        Assert.IsFalse(DriverBehaviour.MustStopForSignal(Signal.Amber, 0.5f, 25f, 10f, aggressive, MaxBrake));
    }

    [Test]
    public void AmberTooCloseToStopIsRunByEveryone()
    {
        // 14 m/s, 10 m out needs ~9.8 m/s², beyond the car.
        var cautious = DriverBehaviour.Create(DriverTemperament.Cautious, 9);
        Assert.IsFalse(DriverBehaviour.MustStopForSignal(Signal.Amber, 3f, 10f, 14f, cautious, MaxBrake));
    }

    [Test]
    public void OnlyRedRunnersTakeTheFirstInstantOfRedWhenCommitted()
    {
        var polite = DriverBehaviour.Create(DriverTemperament.Relaxed, 1);
        var runner = Runner();

        Assert.IsTrue(DriverBehaviour.MustStopForSignal(Signal.Red, 0.3f, 10f, 12f, polite, MaxBrake));
        Assert.IsFalse(DriverBehaviour.MustStopForSignal(Signal.Red, 0.3f, 10f, 12f, runner, MaxBrake));
        Assert.IsTrue(DriverBehaviour.MustStopForSignal(Signal.Red, 1.5f, 10f, 12f, runner, MaxBrake), "grace is over");
        Assert.IsTrue(DriverBehaviour.MustStopForSignal(Signal.Red, 0.3f, 30f, 12f, runner, MaxBrake), "too far back to be committed");
        Assert.IsTrue(DriverBehaviour.MustStopForSignal(Signal.Red, 0.3f, 3f, 3f, runner, MaxBrake), "too slow to be committed");
    }

    [Test]
    public void OvershootingTheLineAtACrawlStillStops()
    {
        var runner = Runner();
        Assert.IsTrue(DriverBehaviour.MustStopForSignal(Signal.Red, 5f, -0.3f, 1f, runner, MaxBrake));
        Assert.IsFalse(DriverBehaviour.MustStopForSignal(Signal.Red, 5f, -1f, 9f, runner, MaxBrake), "in the junction at speed: clear it");
    }

    [Test]
    public void BusPullingOutAheadIsDetected()
    {
        Vector3 car = Vector3.zero;
        Vector3 forward = Vector3.forward;
        const float busLength = 12f;
        const float halfLane = 1.75f;
        var busAtKerb = new Vector3(3.5f, 0f, 12f);
        var pullingIn = new Vector3(-1.5f, 0f, 3f);

        Assert.IsTrue(DriverBehaviour.IsBusMergingAhead(car, forward, busAtKerb, pullingIn, busLength, halfLane));
        // Mirror: kerb on the other side (left-hand traffic).
        Assert.IsTrue(DriverBehaviour.IsBusMergingAhead(car, forward, new Vector3(-3.5f, 0f, 12f), new Vector3(1.5f, 0f, 3f), busLength, halfLane));

        Assert.IsFalse(DriverBehaviour.IsBusMergingAhead(car, forward, busAtKerb, Vector3.zero, busLength, halfLane), "parked");
        Assert.IsFalse(DriverBehaviour.IsBusMergingAhead(car, forward, busAtKerb, new Vector3(0f, 0f, 3f), busLength, halfLane), "driving straight along the kerb");
        Assert.IsFalse(DriverBehaviour.IsBusMergingAhead(car, forward, busAtKerb, new Vector3(1.5f, 0f, 3f), busLength, halfLane), "pulling away from the lane");
        Assert.IsFalse(DriverBehaviour.IsBusMergingAhead(car, forward, new Vector3(3.5f, 0f, -15f), pullingIn, busLength, halfLane), "behind the car");
        Assert.IsFalse(DriverBehaviour.IsBusMergingAhead(car, forward, new Vector3(3.5f, 0f, 70f), pullingIn, busLength, halfLane), "far ahead");
        Assert.IsFalse(DriverBehaviour.IsBusMergingAhead(car, forward, new Vector3(0.5f, 0f, 12f), pullingIn, busLength, halfLane), "already in the lane");
        Assert.IsFalse(DriverBehaviour.IsBusMergingAhead(car, forward, busAtKerb, new Vector3(-3f, 0f, 14f), busLength, halfLane), "too fast to be pulling out of a stop");
    }

    [Test]
    public void CautiousDriversNeverHonkAndAggressiveOnesHonkQuickly()
    {
        for (int seed = 0; seed < 100; seed++)
        {
            Assert.IsFalse(DriverBehaviour.ShouldHonk(DriverBehaviour.Create(DriverTemperament.Cautious, seed), 1000f));
            var aggressive = DriverBehaviour.Create(DriverTemperament.Aggressive, seed);
            Assert.IsFalse(DriverBehaviour.ShouldHonk(aggressive, 1f));
            Assert.IsTrue(DriverBehaviour.ShouldHonk(aggressive, 4f));
        }
    }

    static DriverProfile Runner()
    {
        for (int seed = 0; seed < 1000; seed++)
        {
            var p = DriverBehaviour.Create(DriverTemperament.Aggressive, seed);
            if (p.redGraceSeconds > 0f) return p;
        }
        Assert.Fail("no red-runner among 1000 aggressive drivers");
        return default;
    }
}
