using NUnit.Framework;
using UnityEngine;

/// <summary>5.8.2: the shared control hub, its systems, and the dashboard and HUD helpers.</summary>
public class DashboardControlsTests
{
    GameObject root;
    BusControls hub;

    [SetUp]
    public void SetUp()
    {
        root = new GameObject("DashboardTestBus");
        var bus = root.AddComponent<BusController>();
        hub = BusControls.For(bus);
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(root);
        TimeOfDaySystem.InteriorLightOverride = -1;
    }

    // ── The hub: one entry point, every surface reads the same state ─────

    [Test]
    public void ForAddsEverySystemOnce()
    {
        Assert.NotNull(hub.Doors); Assert.NotNull(hub.Lights); Assert.NotNull(hub.Wipers);
        Assert.NotNull(hub.Brakes); Assert.NotNull(hub.Climate); Assert.NotNull(hub.Tickets);
        Assert.AreSame(hub, BusControls.For(root.GetComponent<BusController>()));
        Assert.AreEqual(1, root.GetComponents<LightSystem>().Length);
    }

    [Test]
    public void HudAndDashboardOperateTheSameHazardState()
    {
        BusControl seen = BusControl.Horn; ControlSource from = ControlSource.Keyboard; bool raised = false;
        hub.Used += (control, source, changed) => { seen = control; from = source; raised = changed; };

        Assert.IsTrue(hub.Activate(BusControl.Hazard, ControlSource.Hud));
        Assert.IsTrue(hub.Lights.Hazard);
        Assert.AreEqual("ON", hub.StateLabel(BusControl.Hazard));
        Assert.AreEqual(BusControl.Hazard, seen); Assert.AreEqual(ControlSource.Hud, from); Assert.IsTrue(raised);

        hub.Activate(BusControl.Hazard, ControlSource.Dashboard);
        Assert.IsFalse(hub.Lights.Hazard, "the dashboard switch turns off what the HUD turned on");
        Assert.AreEqual("OFF", hub.StateLabel(BusControl.Hazard));
    }

    [Test]
    public void IndicatorsToggleAndSwapSides()
    {
        hub.Activate(BusControl.IndicatorLeft, ControlSource.Hud);
        Assert.AreEqual(-1, hub.Lights.Indicator);
        hub.Activate(BusControl.IndicatorRight, ControlSource.Hud);
        Assert.AreEqual(1, hub.Lights.Indicator, "the other stalk direction replaces the signal");
        hub.Activate(BusControl.IndicatorRight, ControlSource.Keyboard);
        Assert.AreEqual(0, hub.Lights.Indicator, "the same direction again cancels");
    }

    [Test]
    public void WipersCycleThroughEveryMode()
    {
        Assert.AreEqual(WiperMode.Auto, hub.Wipers.Mode);
        string[] labels = new string[5];
        for (int i = 0; i < 5; i++) { labels[i] = hub.StateLabel(BusControl.Wipers); hub.Activate(BusControl.Wipers, ControlSource.Dashboard); }
        CollectionAssert.AreEqual(new[] { "AUTO", "INT", "LOW", "HIGH", "OFF" }, labels);
        Assert.AreEqual(WiperMode.Auto, hub.Wipers.Mode, "round to auto again");
    }

    [Test]
    public void InteriorSwitchDrivesTheSaloonLightOverride()
    {
        hub.Activate(BusControl.InteriorLights, ControlSource.Dashboard);
        Assert.AreEqual(InteriorLightMode.On, hub.Lights.Interior);
        Assert.AreEqual(1, TimeOfDaySystem.InteriorLightOverride);
        hub.Activate(BusControl.InteriorLights, ControlSource.Dashboard);
        Assert.AreEqual(0, TimeOfDaySystem.InteriorLightOverride);
        hub.Activate(BusControl.InteriorLights, ControlSource.Dashboard);
        Assert.AreEqual(-1, TimeOfDaySystem.InteriorLightOverride, "back to automatic");
    }

    [Test]
    public void AirConAddsFuelLoadWhileOn()
    {
        var fuel = root.AddComponent<FuelSystem>();
        hub.Activate(BusControl.AirCon, ControlSource.Hud);
        Assert.IsTrue(hub.IsLit(BusControl.AirCon));
        Assert.AreEqual(ClimateSystem.FuelLoadFactor, fuel.auxiliaryLoadFactor, 1e-5f);
        hub.Activate(BusControl.AirCon, ControlSource.Hud);
        Assert.AreEqual(1f, fuel.auxiliaryLoadFactor, 1e-5f);
    }

    // ── Pure rules ──────────────────────────────────────────────────────

    [Test]
    public void RetarderStagesStepOffOneTwoThree()
    {
        Assert.AreEqual(1, BrakeSystem.NextRetarderLevel(0));
        Assert.AreEqual(2, BrakeSystem.NextRetarderLevel(1));
        Assert.AreEqual(3, BrakeSystem.NextRetarderLevel(2));
        Assert.AreEqual(0, BrakeSystem.NextRetarderLevel(3));
        Assert.AreEqual(0f, BusController.RetarderStageShare(0));
        Assert.AreEqual(1f / 3f, BusController.RetarderStageShare(1), 1e-5f);
        Assert.AreEqual(1f, BusController.RetarderStageShare(3));
        Assert.AreEqual(1f, BusController.RetarderStageShare(7), "clamped");
    }

    [Test]
    public void IndicatorFlashesAtOneAndAHalfHertz()
    {
        Assert.IsTrue(LightSystem.BlinkPhase(0f));
        Assert.IsTrue(LightSystem.BlinkPhase(0.3f));
        Assert.IsFalse(LightSystem.BlinkPhase(0.34f));
        Assert.IsTrue(LightSystem.BlinkPhase(0.67f), "next flash");
    }

    [Test]
    public void IndicatorCancelsAfterTheTurnIsUnwound()
    {
        bool armed = false;
        Assert.IsFalse(LightSystem.ShouldAutoCancel(1, 0.02f, ref armed), "centred before the turn: stays on");
        Assert.IsFalse(LightSystem.ShouldAutoCancel(1, -0.6f, ref armed), "steering the other way does not arm it");
        Assert.IsFalse(LightSystem.ShouldAutoCancel(1, 0.6f, ref armed));
        Assert.IsTrue(armed);
        Assert.IsFalse(LightSystem.ShouldAutoCancel(1, 0.2f, ref armed), "still unwinding");
        Assert.IsTrue(LightSystem.ShouldAutoCancel(1, 0.03f, ref armed));
        Assert.IsFalse(LightSystem.ShouldAutoCancel(0, 0.6f, ref armed));
        Assert.IsFalse(armed);
    }

    [Test]
    public void WiperModesSetArmSpeed()
    {
        Assert.AreEqual(0.4f, WiperSystem.IntensityFor(WiperMode.Auto, 0.4f), 1e-5f, "auto follows the rain sensor");
        Assert.AreEqual(0f, WiperSystem.IntensityFor(WiperMode.Off, 1f));
        Assert.Less(WiperSystem.IntensityFor(WiperMode.Intermittent, 0f), WiperSystem.IntensityFor(WiperMode.Low, 0f));
        Assert.AreEqual(1f, WiperSystem.IntensityFor(WiperMode.High, 0f));
    }

    [Test]
    public void HotCabinSoursWithoutAirConAndRecoversWithIt()
    {
        Assert.AreEqual(0f, ClimateSystem.ComfortDriftPerSecond(22f, false), "a mild day costs nothing");
        Assert.Less(ClimateSystem.ComfortDriftPerSecond(30f, false), 0f);
        Assert.Greater(ClimateSystem.ComfortDriftPerSecond(30f, true), 0f);
        Assert.Less(ClimateSystem.ComfortDriftPerSecond(34f, false), ClimateSystem.ComfortDriftPerSecond(30f, false), "worse as it heats up");
        Assert.AreEqual(ClimateSystem.ComfortDriftPerSecond(34f, false), ClimateSystem.ComfortDriftPerSecond(40f, false), "capped at sweltering");
    }

    [Test]
    public void KneelOnlyWhenNearlyStopped()
    {
        Assert.IsTrue(DoorSystem.CanKneel(false, 0f));
        Assert.IsFalse(DoorSystem.CanKneel(false, 20f));
        Assert.IsTrue(DoorSystem.CanKneel(true, 20f), "raising is always allowed");
    }

    [Test]
    public void SaloonSwitchOverridesDusk()
    {
        Assert.AreEqual(0.4f, TimeOfDaySystem.InteriorLightFactor(0.4f, -1), 1e-5f);
        Assert.AreEqual(1f, TimeOfDaySystem.InteriorLightFactor(0f, 1));
        Assert.AreEqual(0f, TimeOfDaySystem.InteriorLightFactor(1f, 0));
    }

    [Test]
    public void TapNudgeRisesHoldsAndReturns()
    {
        Assert.AreEqual(0f, MobileCameraController.NudgeWeight(-1f));
        Assert.AreEqual(0f, MobileCameraController.NudgeWeight(0f), 1e-5f);
        float peak = MobileCameraController.NudgeWeight(0.3f);
        Assert.Greater(peak, 0.2f);
        Assert.LessOrEqual(peak, 0.5f, "a nudge, not a look-at");
        Assert.AreEqual(peak, MobileCameraController.NudgeWeight(0.4f), 1e-5f, "holds");
        Assert.Less(MobileCameraController.NudgeWeight(0.8f), peak);
        Assert.AreEqual(0f, MobileCameraController.NudgeWeight(2f), "back where the driver was looking");
    }

    [Test]
    public void WaybillListsTheTripFacts()
    {
        string slip = TicketMachine.WaybillText(36, 2, 3, 41, 2050f, 17, "Kencom", 9 * 60 + 5);
        StringAssert.Contains("DUTY 36", slip);
        StringAssert.Contains("TRIP 2/3", slip);
        StringAssert.Contains("TICKETS     41", slip);
        StringAssert.Contains("KES 2,050", slip);
        StringAssert.Contains("NEXT        KENCOM", slip);
        StringAssert.DoesNotContain("DUTY", TicketMachine.WaybillText(0, 0, 0, 0, 0f, 0, null, -1f), "no shift, no duty line");
    }

    [Test]
    public void DashboardKnobsPointAtTheirDetents()
    {
        Assert.AreEqual(60f, CockpitDashboard.RotaryAngle(BusControl.Retarder, 0, WiperMode.Off));
        Assert.AreEqual(-60f, CockpitDashboard.RotaryAngle(BusControl.Retarder, 3, WiperMode.Off));
        Assert.AreEqual(60f, CockpitDashboard.RotaryAngle(BusControl.Wipers, 0, WiperMode.Off));
        Assert.AreEqual(-60f, CockpitDashboard.RotaryAngle(BusControl.Wipers, 0, WiperMode.High));
        Assert.AreEqual(8, CockpitDashboard.Layout.Length);
    }

    [Test]
    public void DashboardTapRayHitsOnlyTheSwitchItCrosses()
    {
        Vector3 centre = Vector3.zero, size = new Vector3(0.06f, 0.09f, 0.04f);
        Assert.IsTrue(CockpitDashboard.RayHitsBox(new Vector3(0f, 0f, -1f), Vector3.forward, centre, size, out float d));
        Assert.AreEqual(0.98f, d, 1e-4f);
        Assert.IsFalse(CockpitDashboard.RayHitsBox(new Vector3(0.1f, 0f, -1f), Vector3.forward, centre, size, out _));
        Assert.IsFalse(CockpitDashboard.RayHitsBox(new Vector3(0f, 0f, 1f), Vector3.forward, centre, size, out _), "behind the ray");
    }

    [Test]
    public void DashboardLcdReadsBodyCondition()
    {
        Assert.AreEqual("BODY OK", CockpitDashboard.LcdText(0f));
        Assert.AreEqual("BODY 25%", CockpitDashboard.LcdText(0.25f));
    }

    [Test]
    public void HudPressPunchDipsAndSettles()
    {
        Assert.AreEqual(1f, MobileControlsUI.PressPunchScale(0f), 1e-5f);
        Assert.AreEqual(0.86f, MobileControlsUI.PressPunchScale(0.06f), 1e-4f);
        Assert.Greater(MobileControlsUI.PressPunchScale(0.22f), 1f, "springs past rest");
        Assert.AreEqual(1f, MobileControlsUI.PressPunchScale(0.3f));
    }

    // ── Traffic reading the indicator ──────────────────────────────────

    [Test]
    public void TrafficSeesABusSignallingIntoItsLane()
    {
        // Left-hand traffic: the stop is on the left, so a bus pulling out signals right.
        Vector3 car = Vector3.zero, forward = Vector3.forward;
        Vector3 bus = new Vector3(-3.2f, 0f, 14f);
        Assert.IsTrue(DriverBehaviour.IsBusSignallingIntoLane(car, forward, bus, forward, Vector3.zero, 12f, 1.75f, 1));
        Assert.IsFalse(DriverBehaviour.IsBusSignallingIntoLane(car, forward, bus, forward, Vector3.zero, 12f, 1.75f, -1), "signalling away");
        Assert.IsFalse(DriverBehaviour.IsBusSignallingIntoLane(car, forward, bus, forward, Vector3.zero, 12f, 1.75f, 0));
        Assert.IsFalse(DriverBehaviour.IsBusSignallingIntoLane(car, forward, bus, -forward, Vector3.zero, 12f, 1.75f, 1), "facing the other way");
        Assert.IsFalse(DriverBehaviour.IsBusSignallingIntoLane(car, forward, new Vector3(-3.2f, 0f, 90f), forward, Vector3.zero, 12f, 1.75f, 1), "too far ahead");
        Assert.IsFalse(DriverBehaviour.IsBusSignallingIntoLane(car, forward, new Vector3(-0.3f, 0f, 14f), forward, Vector3.zero, 12f, 1.75f, 1), "already in the lane");
    }

    [Test]
    public void SignalWinsOverAllButAggressiveDrivers()
    {
        var assertive = DriverBehaviour.Create(DriverTemperament.Assertive, 1); assertive.yieldsToBus = false;
        var aggressive = DriverBehaviour.Create(DriverTemperament.Aggressive, 1); aggressive.yieldsToBus = false;
        Assert.IsFalse(DriverBehaviour.YieldsToBus(assertive, false));
        Assert.IsTrue(DriverBehaviour.YieldsToBus(assertive, true));
        Assert.IsFalse(DriverBehaviour.YieldsToBus(aggressive, true));
        Assert.Greater(DriverBehaviour.SignalPatienceSeconds(DriverBehaviour.Create(DriverTemperament.Cautious, 1)),
            DriverBehaviour.SignalPatienceSeconds(assertive));
    }
}
