using NUnit.Framework;

public class FuelMaintenanceTests
{
    [Test]
    public void StarRowLightsTheRatingAndClamps()
    {
        var go = new UnityEngine.GameObject("Stars", typeof(UnityEngine.RectTransform), typeof(StarRatingGraphic));
        try
        {
            var stars = go.GetComponent<StarRatingGraphic>();
            stars.SetLitStars(3);
            Assert.AreEqual(3, stars.LitStars);
            stars.SetLitStars(9);
            Assert.AreEqual(5, stars.LitStars);
            var vh = new UnityEngine.UI.VertexHelper();
            StarRatingGraphic.AddStar(vh, UnityEngine.Vector2.zero, 10f, 4f, UnityEngine.Color.white);
            Assert.AreEqual(11, vh.currentVertCount);
            Assert.AreEqual(30, vh.currentIndexCount);
            vh.Dispose();
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    [Test]
    public void EveryBundledBusHasTwoAxlesAndThreeAxleLayoutsStillWork()
    {
        Assert.AreEqual(2, MaintenanceSystem.AxleCountForWheels(4));
        Assert.AreEqual(3, MaintenanceSystem.AxleCountForWheels(6));
        Assert.AreEqual(3, MaintenanceSystem.AxleCountForWheels(0), "unknown wheels keep the three-slot layout");
    }

    [Test]
    public void TwoAxleRearTyresAreTheRearSlotNotTheMiddle()
    {
        Assert.AreEqual(0, MaintenanceSystem.SlotForWheel(0, 4));
        Assert.AreEqual(0, MaintenanceSystem.SlotForWheel(1, 4));
        Assert.AreEqual(2, MaintenanceSystem.SlotForWheel(2, 4));
        Assert.AreEqual(2, MaintenanceSystem.SlotForWheel(3, 4));
        Assert.AreEqual(1, MaintenanceSystem.SlotForWheel(2, 6));
        Assert.AreEqual(2, MaintenanceSystem.SlotForWheel(5, 6));
    }

    [Test]
    public void TwoAxleBusHasNoMiddleSlotToWearOrBill()
    {
        Assert.IsTrue(MaintenanceSystem.SlotInUse(0, 2));
        Assert.IsFalse(MaintenanceSystem.SlotInUse(1, 2));
        Assert.IsTrue(MaintenanceSystem.SlotInUse(2, 2));
        Assert.IsTrue(MaintenanceSystem.SlotInUse(1, 3));
    }

    [Test]
    public void FuelWarningBandsAtTwentyAndFivePercent()
    {
        Assert.AreEqual(0, HUDManager.EnergyWarningLevel(21f));
        Assert.AreEqual(1, HUDManager.EnergyWarningLevel(20f));
        Assert.AreEqual(1, HUDManager.EnergyWarningLevel(5.1f));
        Assert.AreEqual(2, HUDManager.EnergyWarningLevel(5f));
        Assert.AreEqual(2, HUDManager.EnergyWarningLevel(0f));
    }

    [Test]
    public void EarningsLineAddsUpToTakeHome()
    {
        var result = new MissionResult { netEarningsKES = 2630, fuelRefuelCostKES = 2160, maintenanceCostKES = 610 };
        string line = MissionResultUI.EarningsBreakdown(result);
        StringAssert.Contains("Fares KES 5,400", line);
        StringAssert.Contains("Depot refuel KES 2,160", line);
        StringAssert.Contains("Service KES 610", line);
        StringAssert.EndsWith("KES 2,630", line.Trim());

        var noRefuel = new MissionResult { netEarningsKES = 900, fuelRefuelCostKES = 0, maintenanceCostKES = 100 };
        StringAssert.DoesNotContain("refuel", MissionResultUI.EarningsBreakdown(noRefuel));
    }

    [Test]
    public void WornBrakesKeepFullTorqueUntilHalfWornThenLoseAQuarter()
    {
        Assert.AreEqual(1f, RealismRules.BrakeWearEffectiveness(0f), 1e-5f);
        Assert.AreEqual(1f, RealismRules.BrakeWearEffectiveness(0.5f), 1e-5f);
        Assert.AreEqual(0.875f, RealismRules.BrakeWearEffectiveness(0.75f), 1e-5f);
        Assert.AreEqual(0.75f, RealismRules.BrakeWearEffectiveness(1f), 1e-5f);
        Assert.AreEqual(0.75f, RealismRules.BrakeWearEffectiveness(3f), 1e-5f);
    }

    [Test]
    public void WearCostPricesBrakesTyresAndEngineHours()
    {
        float cost = MaintenanceSystem.WearCostKES(0.01f, new[] { 0.002f, 0f, 0.004f }, 0.5f, 28000f, 22000f, 380f);
        // 0.01*28000 + 0.006*22000 + 0.5*380*0.02
        Assert.AreEqual(280f + 132f + 3.8f, cost, 0.01f);
        Assert.AreEqual(0f, MaintenanceSystem.WearCostKES(-1f, new[] { -0.5f }, -2f, 28000f, 22000f, 380f));
    }

    [Test]
    public void MissionBillCoversOnlyThatMissionAndWearStaysOnTheBus()
    {
        var go = new UnityEngine.GameObject("Maintenance");
        try
        {
            var maintenance = go.AddComponent<MaintenanceSystem>();
            float brakeBefore = maintenance.BrakeWearNormalized;
            float rearBefore = maintenance.GetAxleWearNormalized(2);

            maintenance.AddMissionWearForTesting(0.01f, 0.002f, 0.5f);
            float expected = MaintenanceSystem.WearCostKES(0.01f, new[] { 0.002f, 0.002f, 0.002f }, 0.5f,
                maintenance.brakeServiceCostKES, maintenance.tyreServiceCostPerAxleKES, maintenance.engineServiceCostPerHourKES);

            Assert.AreEqual(expected, maintenance.ChargeWearSinceLastSettlement(), 0.01f);
            Assert.AreEqual(brakeBefore + 0.01f, maintenance.BrakeWearNormalized, 1e-5f, "wear is not reset by the mission bill");
            Assert.AreEqual(rearBefore + 0.002f, maintenance.GetAxleWearNormalized(2), 1e-5f);
            Assert.AreEqual(0f, maintenance.ChargeWearSinceLastSettlement(), "the same wear is never billed twice");
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    [Test]
    public void GarageServiceResetsWearForTheLabourFee()
    {
        var go = new UnityEngine.GameObject("GameState");
        try
        {
            var state = go.AddComponent<GameState>();
            state.economy.balanceKES = 10000f;
            state.vehicleState.brakeWearNormalized = 0.6f;
            state.vehicleState.axleTyreWearNormalized = new[] { 0.3f, 0f, 0.7f };
            state.vehicleState.engineHours = 40f;

            Assert.IsTrue(MaintenanceSystem.NeedsService(state.vehicleState));
            Assert.IsTrue(MaintenanceSystem.ServiceInGarage(state, 1500f));
            Assert.AreEqual(8500f, state.economy.balanceKES, 0.01f);
            Assert.AreEqual(0f, state.vehicleState.brakeWearNormalized);
            Assert.AreEqual(0f, state.vehicleState.engineHours);
            CollectionAssert.AreEqual(new[] { 0f, 0f, 0f }, state.vehicleState.axleTyreWearNormalized);

            Assert.IsFalse(MaintenanceSystem.NeedsService(state.vehicleState));
            Assert.IsFalse(MaintenanceSystem.ServiceInGarage(state, 1500f), "nothing to service, nothing charged");
            Assert.AreEqual(8500f, state.economy.balanceKES, 0.01f);

            state.vehicleState.brakeWearNormalized = 0.4f;
            state.economy.balanceKES = 1000f;
            Assert.IsFalse(MaintenanceSystem.ServiceInGarage(state, 1500f), "cannot pay, no service");
            Assert.AreEqual(0.4f, state.vehicleState.brakeWearNormalized);
            Assert.AreEqual(1000f, state.economy.balanceKES, 0.01f);
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }
}
