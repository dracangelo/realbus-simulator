using NUnit.Framework;
using UnityEngine;

public class RealismPolishTests
{
    static readonly Bounds Body = new Bounds(new Vector3(0f, 1.6f, 0f), new Vector3(2.5f, 3.2f, 12f));

    [Test]
    public void Cockpit_RightHandDriveSitsTheDriverOnTheRight()
    {
        Vector3 rhd = MobileCameraController.CockpitEyeLocal(Body, true);
        Vector3 lhd = MobileCameraController.CockpitEyeLocal(Body, false);
        Assert.That(rhd.x, Is.GreaterThan(0f), "Kenyan buses are right-hand drive");
        Assert.That(lhd.x, Is.LessThan(0f));
        Assert.That(rhd.x, Is.EqualTo(-lhd.x).Within(1e-4f), "the same seat, mirrored");
        Assert.That(rhd.y, Is.EqualTo(lhd.y));
        Assert.That(rhd.z, Is.LessThan(Body.max.z), "behind the windscreen");
        Assert.That(Mathf.Abs(rhd.x), Is.LessThan(Body.extents.x), "inside the cab");
    }

    [Test]
    public void Cockpit_FollowsAnOffCentreBody()
    {
        var shifted = new Bounds(new Vector3(.4f, 1.6f, 0f), Body.size);
        Assert.That(MobileCameraController.CockpitEyeLocal(shifted, true).x,
            Is.EqualTo(MobileCameraController.CockpitEyeLocal(Body, true).x + .4f).Within(1e-4f));
    }

    [Test]
    public void Fuel_AStationaryBusStillIdles()
    {
        float minute = FuelSystem.FuelForStep(0f, 0f, FuelSystem.DieselIdleLitresPerHour, 60f);
        Assert.That(minute, Is.EqualTo(FuelSystem.DieselIdleLitresPerHour / 60f).Within(1e-5f));
        Assert.That(FuelSystem.FuelForStep(0f, 0f, FuelSystem.DieselIdleLitresPerHour * 1.2f, 60f), Is.GreaterThan(minute),
            "the A/C costs fuel at a stop too");
    }

    [Test]
    public void Fuel_AtSpeedTheDistanceBurnDominates()
    {
        // 50 km/h for one second at 35 L/100 km.
        float km = 50f / 3600f;
        float moving = FuelSystem.FuelForStep(km, 35f, FuelSystem.DieselIdleLitresPerHour, 1f);
        Assert.That(moving, Is.EqualTo(.35f * km).Within(1e-6f));
        Assert.That(moving, Is.GreaterThan(FuelSystem.DieselIdleLitresPerHour / 3600f));
        Assert.That(FuelSystem.FuelForStep(-1f, -5f, -1f, -1f), Is.Zero, "nonsense input burns nothing");
    }

    [Test]
    public void Fuel_AnHourAtAStopIsAboutTwoAndAHalfLitres()
    {
        float total = 0f;
        for (int i = 0; i < 3600 * 50; i++)
            total += FuelSystem.FuelForStep(0f, 0f, FuelSystem.DieselIdleLitresPerHour, .02f);
        Assert.That(total, Is.InRange(2.3f, 2.9f));
    }
}
