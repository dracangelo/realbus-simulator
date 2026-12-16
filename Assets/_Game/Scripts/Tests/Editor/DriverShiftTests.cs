using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class DriverShiftTests
{
    GameObject root;
    GameState state;
    DriverShiftSystem shift;

    [SetUp]
    public void SetUp()
    {
        root = new GameObject("ShiftTestRoot");
        state = root.AddComponent<GameState>();
        SetInstance(typeof(GameState), state);
        shift = root.AddComponent<DriverShiftSystem>();
        SetInstance(typeof(DriverShiftSystem), shift);
    }

    [TearDown]
    public void TearDown()
    {
        SetInstance(typeof(GameState), null);
        SetInstance(typeof(DriverShiftSystem), null);
        Object.DestroyImmediate(root);
    }

    static void SetInstance(System.Type type, object value)
    {
        var field = type.GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        field?.SetValue(null, value);
    }

    static MissionResult Trip(string name, float score, int net) => new MissionResult
    {
        routeName = name,
        punctualityScore = score,
        satisfactionScore = score,
        safetyScore = score,
        efficiencyScore = score,
        totalPassengers = 40,
        totalFareKES = net + 500,
        netEarningsKES = net,
        totalDistanceKm = 10f,
        totalTimeMinutes = 20f,
    };

    BusRoute TwoTripRoute()
    {
        var route = ScriptableObject.CreateInstance<BusRoute>();
        route.routeName = "Kencom - Westlands";
        route.estimatedTimeMinutes = 40f; // 75 / 40 rounds to 2 trips
        return route;
    }

    [Test]
    public void BreakSitsInTheMiddleOfTheDuty()
    {
        Assert.AreEqual(1, DriverShiftSystem.BreakSlotFor(2));
        Assert.AreEqual(2, DriverShiftSystem.BreakSlotFor(3));
        Assert.AreEqual(2, DriverShiftSystem.BreakSlotFor(4));
        Assert.IsTrue(DriverShiftSystem.BreakFallsAfter(1, 1, 2));
        Assert.IsFalse(DriverShiftSystem.BreakFallsAfter(2, 2, 2), "no break after the last trip");
        Assert.IsFalse(DriverShiftSystem.BreakFallsAfter(1, 2, 3));
    }

    [Test]
    public void FullDutyWithBreakAndReverseParkPaysTheAllowance()
    {
        var route = TwoTripRoute();
        state.economy.balanceKES = 10000f;

        shift.PrepareRoute(route, null);
        Assert.AreEqual(2, shift.plannedRouteCount);
        Assert.AreEqual(1, shift.CurrentTripNumber);
        Assert.That(shift.dutyNumber, Is.InRange(10, 99));
        shift.OnTripStarted();
        shift.CompleteRoute(route, Trip("Trip A", 90f, 3000), true);

        Assert.IsTrue(shift.shiftActive);
        Assert.IsTrue(shift.scheduledBreakDue, "break falls after trip 1 of 2");
        Assert.AreEqual(2, shift.CurrentTripNumber);
        Assert.IsTrue(shift.TakeScheduledBreak());
        Assert.AreEqual(1, shift.breaksTaken);
        Assert.AreEqual(20f + DriverShiftSystem.BreakMinutes, shift.elapsedShiftMinutes, 0.01f);

        shift.PrepareRoute(route, null);
        Assert.AreEqual(0, shift.missedBreaks);
        shift.OnTripStarted();
        var last = Trip("Trip B", 80f, 2000);
        shift.CompleteRoute(route, last, true);

        Assert.IsTrue(shift.awaitingBayReturn);
        Assert.IsFalse(shift.TryApplyShiftSummary(last), "summary waits for the bus to be handed back");
        shift.RecordBayReturn(BayReturnOutcome.ReversedIn);
        Assert.IsTrue(shift.TryApplyShiftSummary(last));

        int allowance = DriverShiftSystem.CompletionAllowanceKES + DriverShiftSystem.ReverseParkBonusKES;
        Assert.IsTrue(last.isShiftSummary);
        Assert.AreEqual(allowance, last.shiftAllowanceKES);
        Assert.AreEqual(5000 + allowance, last.netEarningsKES);
        Assert.AreEqual(10000f + allowance, state.economy.balanceKES, 0.01f);
        Assert.AreEqual(2, last.shiftTrips.Count);
        Assert.AreEqual("Trip A", last.shiftTrips[0].routeName);
        Assert.AreEqual(85f, last.totalScore, 0.01f);
        Assert.AreEqual(4, last.starRating);
        Assert.AreEqual(1, last.shiftBreaksTaken);
        Assert.AreEqual(nameof(BayReturnOutcome.ReversedIn), last.shiftBayOutcome);
        Assert.IsTrue(last.returnedToCorrectBay);
    }

    [Test]
    public void SkippedBreakAndMissedBayForfeitTheAllowance()
    {
        var route = TwoTripRoute();
        state.economy.balanceKES = 10000f;

        shift.PrepareRoute(route, null);
        shift.CompleteRoute(route, Trip("Trip A", 90f, 3000), true);
        Assert.IsTrue(shift.scheduledBreakDue);

        shift.PrepareRoute(route, null); // drives on without the break
        Assert.AreEqual(1, shift.missedBreaks);
        Assert.IsFalse(shift.scheduledBreakDue);

        var last = Trip("Trip B", 90f, 2000);
        shift.CompleteRoute(route, last, true);
        shift.RecordBayReturn(BayReturnOutcome.Missed);
        Assert.IsTrue(shift.TryApplyShiftSummary(last));

        Assert.AreEqual(0, last.shiftAllowanceKES);
        Assert.AreEqual(10000f, state.economy.balanceKES, 0.01f);
        Assert.AreEqual(90f - DriverShiftSystem.MissedBayPenalty, last.totalScore, 0.01f);
        Assert.IsFalse(last.returnedToCorrectBay);
        Assert.AreEqual(1, last.shiftMissedBreaks);
    }

    [Test]
    public void AllowanceRules()
    {
        Assert.AreEqual(1300, DriverShiftSystem.ShiftAllowanceKES(true, 0, BayReturnOutcome.ReversedIn));
        Assert.AreEqual(1000, DriverShiftSystem.ShiftAllowanceKES(true, 0, BayReturnOutcome.NoseIn));
        Assert.AreEqual(300, DriverShiftSystem.ShiftAllowanceKES(true, 1, BayReturnOutcome.ReversedIn));
        Assert.AreEqual(0, DriverShiftSystem.ShiftAllowanceKES(false, 0, BayReturnOutcome.Missed));
        Assert.AreEqual(1000, DriverShiftSystem.ShiftAllowanceKES(true, 0, BayReturnOutcome.NotAssessed));
    }

    [Test]
    public void InspectionWritesWornPartsUpForTheWorkshop()
    {
        state.vehicleState.brakeWearNormalized = 0.7f;               // 30% brakes
        state.vehicleState.axleTyreWearNormalized = new[] { 0.2f, 0f, 0.6f }; // rear 40%
        state.vehicleState.tyreAxleCount = 2;
        state.vehicleState.doorFunctionOperational = false;

        shift.RunPreDriveInspection();

        var check = shift.lastInspection;
        Assert.IsFalse(check.brakeConditionPassed);
        Assert.IsFalse(check.tyreConditionPassed);
        Assert.AreEqual(40f, check.lowestTyreConditionPercent, 0.01f);
        Assert.IsFalse(check.doorFunctionPassed);
        Assert.IsTrue(check.exteriorLightsPassed);
        CollectionAssert.AreEquivalent(new[] { "Tyres", "Brakes", "Doors" }, state.vehicleState.workshopDefects);

        shift.RunPreDriveInspection();
        Assert.AreEqual(3, state.vehicleState.workshopDefects.Length, "a defect is written up once");

        var rows = ShiftInspectionCard.RowsFor(check);
        Assert.AreEqual(ShiftInspectionCard.Severity.Defect, rows[0].severity);
        StringAssert.Contains("WRITTEN UP", rows[1].value);
        Assert.AreEqual(ShiftInspectionCard.Severity.Ok, rows[4].severity);

        state.economy.balanceKES = 5000f;
        Assert.IsTrue(MaintenanceSystem.ServiceInGarage(state, 1500f));
        Assert.AreEqual(0, state.vehicleState.workshopDefects.Length);
        Assert.IsTrue(state.vehicleState.doorFunctionOperational);
    }

    [Test]
    public void WorkshopListAloneNeedsAService()
    {
        var vehicle = new VehiclePersistentState { brakeWearNormalized = 0f, engineHours = 0f, axleTyreWearNormalized = new float[3] };
        Assert.IsFalse(MaintenanceSystem.NeedsService(vehicle));
        MaintenanceSystem.ReportDefect(vehicle, "Lights");
        MaintenanceSystem.ReportDefect(vehicle, "lights");
        Assert.AreEqual(1, vehicle.workshopDefects.Length);
        Assert.IsTrue(MaintenanceSystem.NeedsService(vehicle));
    }

    [Test]
    public void FuelTopUpShowsAsFixedNotDefect()
    {
        var rows = ShiftInspectionCard.RowsFor(new ShiftInspectionChecklist { fuelPercent = 12f, fuelToppedUp = true, fuelLevelPassed = true });
        Assert.AreEqual(ShiftInspectionCard.Severity.Fixed, rows[2].severity);
        StringAssert.Contains("FILLED AT PUMP", rows[2].value);
    }

    [Test]
    public void BayParkingIsJudgedByPositionAndHeading()
    {
        Vector3 bay = new Vector3(10f, 0f, 5f);
        Vector3 outward = Vector3.forward;

        Assert.AreEqual(BayReturnOutcome.ReversedIn, ShiftBayReturn.EvaluateBayPark(bay + new Vector3(0.5f, 0.3f, -1.5f), Quaternion.Euler(0f, 8f, 0f) * outward, bay, outward));
        Assert.AreEqual(BayReturnOutcome.NoseIn, ShiftBayReturn.EvaluateBayPark(bay, -outward, bay, outward));
        Assert.AreEqual(BayReturnOutcome.Pending, ShiftBayReturn.EvaluateBayPark(bay + Vector3.right * 1.5f, outward, bay, outward), "straddling the line");
        Assert.AreEqual(BayReturnOutcome.Pending, ShiftBayReturn.EvaluateBayPark(bay + Vector3.forward * 3f, outward, bay, outward), "sticking out of the bay");
        Assert.AreEqual(BayReturnOutcome.Pending, ShiftBayReturn.EvaluateBayPark(bay, Vector3.right, bay, outward), "across the bay");
    }

    [Test]
    public void BusArrivesPartWayAlongTheEntryLaneFacingIn()
    {
        ShiftBayReturn.EntryPose(new[] { new Vector3(0f, 0f, 0f), new Vector3(-30f, 0f, 0f) }, out Vector3 position, out Vector3 forward);
        Assert.AreEqual(-10f, position.x, 0.01f);
        Assert.AreEqual(-1f, forward.x, 0.001f);

        ShiftBayReturn.EntryPose(new[] { Vector3.zero, new Vector3(0f, 0f, 12f) }, out position, out _);
        Assert.AreEqual(12f * 0.45f, position.z, 0.01f, "a short lane: the bus stops short of its end");
    }

    [Test]
    public void SummaryLinesReadTheShift()
    {
        var result = new MissionResult
        {
            netEarningsKES = 6300, shiftAllowanceKES = 1300, shiftIncidentCount = 1,
            shiftBreaksTaken = 1, shiftMissedBreaks = 0, shiftBayOutcome = nameof(BayReturnOutcome.ReversedIn),
            totalTimeMinutes = 82f, shiftDurationMinutes = 75f,
        };
        Assert.AreEqual("Trips KES 5,000  +  Shift allowance KES 1,300  =  KES 6,300", MissionResultUI.ShiftPayLine(result));
        string status = MissionResultUI.ShiftStatusLine(result);
        StringAssert.Contains("Breaks 1/1", status);
        StringAssert.Contains("Bay: reversed in", status);
        StringAssert.Contains("Duty 1:22 of 1:15 (+7 min overtime)", status);

        result.shiftTrips.Add(new ShiftTripRecord { routeName = "Kencom - Westlands", punctuality = 92f, satisfaction = 88f, incidents = 0, fuelLitres = 14.2f, netKES = 3210 });
        result.shiftTrips.Add(new ShiftTripRecord { routeName = "Westlands - Kencom", punctuality = 75f, satisfaction = 70f, incidents = 1, fuelLitres = 13.0f, netKES = 1790 });
        string table = MissionResultUI.ShiftTripTable(result);
        Assert.AreEqual(2, table.Split('\n').Length);
        StringAssert.StartsWith("1  Kencom - Westlands", table);
        StringAssert.Contains("KES 3,210", table);

        StringAssert.Contains("Break due before trip 2", MissionResultUI.BetweenTripsLine(true, false, 2, 3, 2));
        StringAssert.Contains("break comes after trip 2", MissionResultUI.BetweenTripsLine(false, false, 2, 3, 2));
        Assert.AreEqual(0f, MissionResultUI.LitresPer100Km(5f, 0f));
        Assert.AreEqual(40f, MissionResultUI.LitresPer100Km(4f, 10f), 0.01f);
    }

    [Test]
    public void DutyCardLabels()
    {
        Assert.AreEqual(DriverShiftSystem.DutyNumberFor("Route 46", 480f), DriverShiftSystem.DutyNumberFor("Route 46", 480f));
        Assert.That(DriverShiftSystem.DutyNumberFor("", 0f), Is.InRange(10, 99));
        Assert.AreEqual("07:45", DriverShiftSystem.ClockLabel(465f));
        Assert.AreEqual("00:10", DriverShiftSystem.ClockLabel(1450f));
    }
}
