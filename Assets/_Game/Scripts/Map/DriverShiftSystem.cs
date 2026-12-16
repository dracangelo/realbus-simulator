using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public class ShiftInspectionChecklist
{
    public bool tyreConditionPassed = true;
    public bool brakeConditionPassed = true;
    public bool fuelLevelPassed = true;
    public bool doorFunctionPassed = true;
    public bool exteriorLightsPassed = true;
    /// <summary>The tank was low at the walk-round and was filled at the depot pump.</summary>
    public bool fuelToppedUp;
    public float lowestTyreConditionPercent = 100f;
    public float brakeConditionPercent = 100f;
    public float fuelPercent = 100f;

    public int DefectCount
    {
        get
        {
            int defects = 0;
            if (!tyreConditionPassed) defects++;
            if (!brakeConditionPassed) defects++;
            if (!fuelLevelPassed) defects++;
            if (!doorFunctionPassed) defects++;
            if (!exteriorLightsPassed) defects++;
            return defects;
        }
    }
}

/// <summary>How the bus was handed back at the end of a shift.</summary>
public enum BayReturnOutcome
{
    Pending,
    /// <summary>Reversed into the bay: nose out, ready for the next pull-out.</summary>
    ReversedIn,
    /// <summary>Parked in the bay nose first.</summary>
    NoseIn,
    /// <summary>Left at the gate, or the time ran out.</summary>
    Missed,
    /// <summary>No depot to return to (the yard could not be placed).</summary>
    NotAssessed
}

/// <summary>One trip of a shift, as it appears in the shift summary.</summary>
[System.Serializable]
public class ShiftTripRecord
{
    public string routeName;
    public float minutes;
    public float punctuality;
    public float satisfaction;
    public int incidents;
    public float fuelLitres;
    public int netKES;
}

/// <summary>
/// A working day rather than a single run: a duty card with 2-4 trips, a
/// walk-round inspection before the first one, a scheduled break, and the bus
/// handed back in its bay at the end, followed by a shift summary.
/// </summary>
public class DriverShiftSystem : MonoBehaviour
{
    public static DriverShiftSystem Instance { get; private set; }

    public const float BreakMinutes = 15f;
    public const float MissedBreakPenalty = 8f;
    public const float MissedBayPenalty = 5f;
    public const int CompletionAllowanceKES = 1000;
    public const int ReverseParkBonusKES = 300;

    [Header("Shift State")]
    public bool shiftActive = false;
    public bool shiftCompleted = false;
    public bool shiftSummaryPending = false;
    public bool inspectionCompleted = false;
    public bool rotaSignedIn = false;
    public bool scheduledBreakDue = false;
    public float shiftDurationMinutes = 60f;
    public float elapsedShiftMinutes = 0f;
    public int plannedRouteCount = 3;
    public int routesCompleted = 0;
    public string assignedDriverId = string.Empty;
    public string assignedDriverName = string.Empty;
    public int breaksTaken = 0;
    public int missedBreaks = 0;
    public string assignedDepotBayId = "BAY-1";
    public bool returnedToCorrectBay = true;

    [Header("Duty Card")]
    public int dutyNumber = 10;
    [Tooltip("Timetable minutes past midnight the driver signs on.")]
    public float signOnMinutes = 465f;
    [Tooltip("The break is due after this trip.")]
    public int breakAfterTrip = 1;
    public bool awaitingBayReturn;
    public BayReturnOutcome bayOutcome = BayReturnOutcome.Pending;

    [Header("Inspection")]
    public ShiftInspectionChecklist lastInspection = new ShiftInspectionChecklist();
    public string[] lastInspectionDefects = new string[0];

    [Header("Shift Summary")]
    public int totalPassengersServed = 0;
    public float totalGrossEarningsKES = 0f;
    public float totalNetEarningsKES = 0f;
    public float totalDistanceKm = 0f;
    public float totalFuelConsumedLitres = 0f;
    public int totalIncidents = 0;
    public float averagePunctualityScore = 100f;
    public float averageSatisfactionScore = 100f;
    public float averageSafetyScore = 100f;
    public float averageEfficiencyScore = 100f;
    public List<ShiftTripRecord> trips = new List<ShiftTripRecord>();

    float routeFuelCounterAtStart = 0f;
    float punctualityScoreAccumulator = 0f;
    float satisfactionScoreAccumulator = 0f;
    float safetyScoreAccumulator = 0f;
    float efficiencyScoreAccumulator = 0f;
    bool missedBreakBeforeThisTrip;
    float preTripRefuelCostKES;

    /// <summary>The trip being driven (or about to be), 1-based.</summary>
    public int CurrentTripNumber => Mathf.Clamp(routesCompleted + 1, 1, Mathf.Max(1, plannedRouteCount));
    public bool IsFirstTripOfShift => routesCompleted == 0;
    public float SignOffMinutes => signOnMinutes + shiftDurationMinutes;
    public float OvertimeMinutes => Mathf.Max(0f, elapsedShiftMinutes - shiftDurationMinutes);
    /// <summary>"DUTY 14 • TRIP 2/3".</summary>
    public string DutyLabel => $"DUTY {dutyNumber} • TRIP {CurrentTripNumber}/{plannedRouteCount}";

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    public void PrepareRoute(BusRoute route, MissionData missionData)
    {
        if (DispatcherManager.Instance != null &&
            DispatcherManager.Instance.TryGetActiveAssignment(route, out DispatchAssignment assignment))
            SetAssignedDriver(assignment.driverId, DispatcherManager.GetDriverName(assignment.driverId));

        if (shiftCompleted)
            ResetShiftState();

        if (!shiftActive)
            StartShift(route, missionData);

        if (!inspectionCompleted)
            RunPreDriveInspection();

        if (!rotaSignedIn)
            SignInToRota();

        // Driving on with the break still owed is a drivers' hours breach. It is
        // charged once the trip's scoring has started (OnTripStarted): the score
        // tracker resets when the trip begins and would wipe it if applied here.
        missedBreakBeforeThisTrip = false;
        if (scheduledBreakDue)
        {
            missedBreaks++;
            scheduledBreakDue = false;
            missedBreakBeforeThisTrip = true;
        }
    }

    /// <summary>
    /// Called once the trip's scoring has begun. Charges a skipped break to this
    /// trip and starts the trip's fuel counter.
    /// </summary>
    public void OnTripStarted()
    {
        routeFuelCounterAtStart = GameState.Instance != null ? GameState.Instance.vehicleState.totalFuelConsumedLitres : 0f;
        if (!missedBreakBeforeThisTrip) return;
        missedBreakBeforeThisTrip = false;
        ScoreTracker.Instance?.ApplyShiftBreakPenalty(MissedBreakPenalty);
        SubtitleManager.EnsureExists().Show("Control",
            "You drove on without your break. That is logged as a drivers' hours breach.", 5f);
    }

    public void SetAssignedDriver(string driverId, string displayName)
    {
        assignedDriverId = driverId ?? string.Empty;
        assignedDriverName = displayName ?? string.Empty;
    }

    /// <summary>
    /// Walk-round check before the first trip. A low tank is filled at the depot
    /// pump (billed with the trip); worn tyres or brakes, a door fault or a light
    /// fault are written up for the workshop, which clears them at the next
    /// garage service.
    /// </summary>
    public void RunPreDriveInspection()
    {
        var vehicleState = GameState.Instance != null ? GameState.Instance.vehicleState : null;
        var maintenanceSystem = FindAnyObjectByType<MaintenanceSystem>();
        var fuelSystem = FindAnyObjectByType<FuelSystem>();
        var batterySystem = FindAnyObjectByType<BatterySystem>();

        float lowestTyreCondition = 100f;
        float brakeCondition = 100f;
        if (maintenanceSystem != null)
        {
            // Wear slots are front, middle, rear; a two-axle bus has no middle slot.
            int axles = maintenanceSystem.AxleCount;
            for (int slot = 0; slot < 3; slot++)
                if (MaintenanceSystem.SlotInUse(slot, axles))
                    lowestTyreCondition = Mathf.Min(lowestTyreCondition, maintenanceSystem.GetAxleConditionPercent(slot));
            brakeCondition = maintenanceSystem.BrakeConditionPercent;
        }
        else if (vehicleState != null)
        {
            for (int slot = 0; slot < 3 && vehicleState.axleTyreWearNormalized != null && slot < vehicleState.axleTyreWearNormalized.Length; slot++)
                if (MaintenanceSystem.SlotInUse(slot, vehicleState.tyreAxleCount))
                    lowestTyreCondition = Mathf.Min(lowestTyreCondition, (1f - vehicleState.axleTyreWearNormalized[slot]) * 100f);
            brakeCondition = (1f - vehicleState.brakeWearNormalized) * 100f;
        }

        float fuelPercent = batterySystem != null ? batterySystem.CurrentChargePercent
            : fuelSystem != null ? fuelSystem.CurrentFuelPercent : 100f;
        float warning = batterySystem != null ? BatterySystem.ChargeWarningPercent : FuelSystem.FuelWarningPercent;

        lastInspection = new ShiftInspectionChecklist
        {
            lowestTyreConditionPercent = lowestTyreCondition,
            brakeConditionPercent = brakeCondition,
            fuelPercent = fuelPercent,
            tyreConditionPassed = lowestTyreCondition >= 55f,
            brakeConditionPassed = brakeCondition >= 50f,
            fuelLevelPassed = fuelPercent >= warning,
            doorFunctionPassed = vehicleState == null || vehicleState.doorFunctionOperational,
            exteriorLightsPassed = vehicleState == null || vehicleState.exteriorLightsOperational,
        };

        if (!lastInspection.fuelLevelPassed && (fuelSystem != null || batterySystem != null))
        {
            preTripRefuelCostKES += batterySystem != null ? batterySystem.AutoRechargeAtDepot() : fuelSystem.AutoRefuelAtDepot();
            lastInspection.fuelToppedUp = true;
            lastInspection.fuelLevelPassed = true;
        }

        var defects = new List<string>();
        if (!lastInspection.tyreConditionPassed) defects.Add("Tyres");
        if (!lastInspection.brakeConditionPassed) defects.Add("Brakes");
        if (!lastInspection.doorFunctionPassed) defects.Add("Doors");
        if (!lastInspection.exteriorLightsPassed) defects.Add("Lights");
        lastInspectionDefects = defects.ToArray();
        foreach (string defect in defects)
            MaintenanceSystem.ReportDefect(vehicleState, defect);

        inspectionCompleted = true;
    }

    /// <summary>KES spent filling the tank at the walk-round; billed once, with the trip.</summary>
    public float ConsumePreTripRefuelCost()
    {
        float cost = preTripRefuelCostKES;
        preTripRefuelCostKES = 0f;
        return cost;
    }

    public void SignInToRota()
    {
        rotaSignedIn = true;
    }

    /// <summary>Takes the break that is due: the shift clock moves on by the break.</summary>
    public bool TakeScheduledBreak(float breakMinutes = BreakMinutes)
    {
        if (!scheduledBreakDue)
            return false;

        scheduledBreakDue = false;
        breaksTaken++;
        elapsedShiftMinutes += breakMinutes;
        return true;
    }

    /// <summary>Whether the break falls after this many completed trips.</summary>
    public static bool BreakFallsAfter(int tripsCompleted, int breakAfterTrip, int plannedTrips)
        => tripsCompleted == breakAfterTrip && tripsCompleted < plannedTrips;

    /// <summary>The trip after which the break is scheduled: the middle of the duty.</summary>
    public static int BreakSlotFor(int plannedTrips) => Mathf.Max(1, (plannedTrips + 1) / 2);

    public void CompleteRoute(BusRoute route, MissionResult result, bool endedAtDepot)
    {
        if (!shiftActive || result == null)
            return;

        routesCompleted++;
        float tripMinutes = Mathf.Max(1f, result.totalTimeMinutes);
        elapsedShiftMinutes += tripMinutes;
        totalPassengersServed += result.totalPassengers;
        totalGrossEarningsKES += result.totalFareKES;
        totalNetEarningsKES += result.netEarningsKES;
        totalDistanceKm += result.totalDistanceKm;

        float fuelCounter = GameState.Instance != null ? GameState.Instance.vehicleState.totalFuelConsumedLitres : 0f;
        float tripFuel = Mathf.Max(0f, fuelCounter - routeFuelCounterAtStart);
        routeFuelCounterAtStart = fuelCounter;
        totalFuelConsumedLitres += tripFuel;

        // The score tracker's counts restart with every trip.
        int routeIncidents = ScoreTracker.Instance != null
            ? Mathf.Max(0, ScoreTracker.Instance.CollisionCount) + Mathf.Max(0, ScoreTracker.Instance.RedLightViolationCount)
            : Mathf.Max(0, result.collisions + result.redLightViolations);
        totalIncidents += routeIncidents;

        trips.Add(new ShiftTripRecord
        {
            routeName = result.routeName,
            minutes = tripMinutes,
            punctuality = result.punctualityScore,
            satisfaction = result.satisfactionScore,
            incidents = routeIncidents,
            fuelLitres = tripFuel,
            netKES = result.netEarningsKES,
        });

        punctualityScoreAccumulator += result.punctualityScore;
        satisfactionScoreAccumulator += result.satisfactionScore;
        safetyScoreAccumulator += result.safetyScore;
        efficiencyScoreAccumulator += result.efficiencyScore;

        averagePunctualityScore = punctualityScoreAccumulator / routesCompleted;
        averageSatisfactionScore = satisfactionScoreAccumulator / routesCompleted;
        averageSafetyScore = safetyScoreAccumulator / routesCompleted;
        averageEfficiencyScore = efficiencyScoreAccumulator / routesCompleted;

        if (BreakFallsAfter(routesCompleted, breakAfterTrip, plannedRouteCount))
            scheduledBreakDue = true;

        // The duty ends when its trips are done. Running past the planned time is
        // overtime, shown on the summary, rather than a reason to cut a trip.
        if (routesCompleted >= plannedRouteCount)
        {
            shiftActive = false;
            shiftCompleted = true;
            shiftSummaryPending = true;
            scheduledBreakDue = false;
            // The bus still has to be handed back in its bay before the summary.
            awaitingBayReturn = true;
            bayOutcome = BayReturnOutcome.Pending;
        }
    }

    /// <summary>Records how the bus was handed back; the summary can then be shown.</summary>
    public void RecordBayReturn(BayReturnOutcome outcome)
    {
        if (outcome == BayReturnOutcome.Pending) return;
        awaitingBayReturn = false;
        bayOutcome = outcome;
        returnedToCorrectBay = outcome != BayReturnOutcome.Missed;
    }

    /// <summary>
    /// Shift pay on top of the trips' takings: a completion allowance for a full
    /// duty with every break taken, and a bonus for reversing into the bay so the
    /// bus is ready to pull straight out next time.
    /// </summary>
    public static int ShiftAllowanceKES(bool allTripsDone, int missedBreakCount, BayReturnOutcome outcome)
    {
        int pay = 0;
        if (allTripsDone && missedBreakCount == 0) pay += CompletionAllowanceKES;
        if (outcome == BayReturnOutcome.ReversedIn) pay += ReverseParkBonusKES;
        return pay;
    }

    /// <summary>Shift score: the four trip averages, less the bay penalty if the bus was left at the gate.</summary>
    public static float ShiftScore(float punctuality, float satisfaction, float safety, float efficiency, BayReturnOutcome outcome)
    {
        float score = (punctuality + satisfaction + safety + efficiency) / 4f;
        if (outcome == BayReturnOutcome.Missed) score -= MissedBayPenalty;
        return Mathf.Clamp(score, 0f, 100f);
    }

    public static int StarsForScore(float score)
    {
        if (score >= 90f) return 5;
        if (score >= 75f) return 4;
        if (score >= 60f) return 3;
        if (score >= 40f) return 2;
        return 1;
    }

    public bool TryApplyShiftSummary(MissionResult result)
    {
        if (!shiftSummaryPending || awaitingBayReturn || result == null)
            return false;

        int allowance = ShiftAllowanceKES(routesCompleted >= plannedRouteCount, missedBreaks, bayOutcome);
        if (allowance > 0 && GameState.Instance != null && GameState.Instance.economy != null)
            GameState.Instance.economy.balanceKES += allowance;

        result.isShiftSummary = true;
        result.routeName = $"DUTY {dutyNumber}";
        result.punctualityScore = averagePunctualityScore;
        result.satisfactionScore = averageSatisfactionScore;
        result.safetyScore = averageSafetyScore;
        result.efficiencyScore = averageEfficiencyScore;
        result.totalScore = ShiftScore(averagePunctualityScore, averageSatisfactionScore, averageSafetyScore, averageEfficiencyScore, bayOutcome);
        result.starRating = StarsForScore(result.totalScore);
        result.totalPassengers = totalPassengersServed;
        result.totalFareKES = Mathf.RoundToInt(totalGrossEarningsKES);
        result.netEarningsKES = Mathf.RoundToInt(totalNetEarningsKES) + allowance;
        result.totalDistanceKm = totalDistanceKm;
        result.totalTimeMinutes = elapsedShiftMinutes;
        result.shiftRoutesCompleted = routesCompleted;
        result.shiftPlannedRoutes = plannedRouteCount;
        result.shiftFuelConsumedLitres = totalFuelConsumedLitres;
        result.shiftIncidentCount = totalIncidents;
        result.returnedToCorrectBay = returnedToCorrectBay;
        result.shiftBreaksTaken = breaksTaken;
        result.shiftMissedBreaks = missedBreaks;
        result.shiftBayOutcome = bayOutcome.ToString();
        result.shiftAllowanceKES = allowance;
        result.shiftDurationMinutes = shiftDurationMinutes;
        result.shiftTrips = new List<ShiftTripRecord>(trips);

        shiftSummaryPending = false;
        return true;
    }

    void StartShift(BusRoute route, MissionData missionData)
    {
        ResetShiftState();
        shiftActive = true;

        float routeMinutes = Mathf.Max(15f,
            missionData != null ? missionData.targetDurationMinutes :
            route != null && route.estimatedTimeMinutes > 0f ? route.estimatedTimeMinutes :
            25f);

        plannedRouteCount = Mathf.Clamp(Mathf.RoundToInt(75f / routeMinutes), 2, 4);
        shiftDurationMinutes = Mathf.Clamp((routeMinutes * plannedRouteCount) + ((plannedRouteCount - 1) * 10f), 30f, 90f);
        breakAfterTrip = BreakSlotFor(plannedRouteCount);

        // The duty card: signed on a quarter of an hour before the first departure,
        // which is when the walk-round happens.
        float departure = missionData != null ? missionData.scheduledDepartureTime : 480f;
        signOnMinutes = Mathf.Repeat(departure - 15f, 1440f);
        dutyNumber = DutyNumberFor(route != null ? route.routeName : string.Empty, departure);
    }

    /// <summary>A stable two-digit duty number for a route and departure.</summary>
    public static int DutyNumberFor(string routeName, float departureMinutes)
    {
        unchecked
        {
            int hash = 17;
            foreach (char c in routeName ?? string.Empty) hash = hash * 31 + c;
            hash = hash * 31 + Mathf.RoundToInt(departureMinutes);
            return 10 + (int)((uint)hash % 90u);
        }
    }

    /// <summary>"07:45" for minutes past midnight.</summary>
    public static string ClockLabel(float minutes)
    {
        int total = Mathf.RoundToInt(Mathf.Repeat(minutes, 1440f));
        return $"{total / 60 % 24:00}:{total % 60:00}";
    }

    void ResetShiftState()
    {
        shiftActive = false;
        shiftCompleted = false;
        shiftSummaryPending = false;
        inspectionCompleted = false;
        rotaSignedIn = false;
        scheduledBreakDue = false;
        awaitingBayReturn = false;
        bayOutcome = BayReturnOutcome.Pending;
        missedBreakBeforeThisTrip = false;
        elapsedShiftMinutes = 0f;
        routesCompleted = 0;
        breaksTaken = 0;
        missedBreaks = 0;
        returnedToCorrectBay = true;
        lastInspection = new ShiftInspectionChecklist();
        lastInspectionDefects = new string[0];
        totalPassengersServed = 0;
        totalGrossEarningsKES = 0f;
        totalNetEarningsKES = 0f;
        totalDistanceKm = 0f;
        totalFuelConsumedLitres = 0f;
        totalIncidents = 0;
        averagePunctualityScore = 100f;
        averageSatisfactionScore = 100f;
        averageSafetyScore = 100f;
        averageEfficiencyScore = 100f;
        punctualityScoreAccumulator = 0f;
        satisfactionScoreAccumulator = 0f;
        safetyScoreAccumulator = 0f;
        efficiencyScoreAccumulator = 0f;
        trips.Clear();
        routeFuelCounterAtStart = GameState.Instance != null ? GameState.Instance.vehicleState.totalFuelConsumedLitres : 0f;
    }
}
