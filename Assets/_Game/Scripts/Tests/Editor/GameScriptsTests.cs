using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class GameScriptsTests
{
    [TearDown]
    public void TearDown()
    {
        ResetSingleton<ScheduleManager>();
        ResetSingleton<ScoreTracker>();
        ResetSingleton<PassengerManager>();
        ResetSingleton<FreeDriveSession>();
        ResetSingleton<GameState>();
        ResetSingleton<DriverShiftSystem>();
        ResetSingleton<ExtendedTrafficViolationSystem>();
        ResetSingleton<DynamicEventSystem>();
        ResetSingleton<WeatherSystem>();
        ResetSingleton<XPSystem>();
        ResetSingleton<UnlockManager>();
        ResetSingleton<BusFleetManager>();
        ResetSingleton<SaveManager>();
        PlayerPrefs.DeleteAll();
        PlayerPrefs.Save();

        foreach (var gameObject in Object.FindObjectsByType<GameObject>())
        {
            Object.DestroyImmediate(gameObject);
        }
    }

    [Test]
    public void SetupSchedule_SpacesStopsEvenly_AndArrivalThresholdsMatchExpectedBands()
    {
        var scheduleManager = CreateComponent<ScheduleManager>("ScheduleManager");
        var route = ScriptableObject.CreateInstance<BusRoute>();
        route.stops = new[]
        {
            new BusStopData { stopName = "A" },
            new BusStopData { stopName = "B" },
            new BusStopData { stopName = "C" },
            new BusStopData { stopName = "D" }
        };

        scheduleManager.SetupSchedule(route, 480f, 30f);

        Assert.That(scheduleManager.GetScheduledArrival(0), Is.EqualTo(480f));
        Assert.That(scheduleManager.GetScheduledArrival(1), Is.EqualTo(490f));
        Assert.That(scheduleManager.GetScheduledArrival(2), Is.EqualTo(500f));
        Assert.That(scheduleManager.GetScheduledArrival(3), Is.EqualTo(510f));

        scheduleManager.currentTimeMinutes = 488.5f;
        Assert.That(scheduleManager.RecordArrival(1), Is.EqualTo(PunctualityStatus.Early));

        scheduleManager.currentTimeMinutes = 500.5f;
        Assert.That(scheduleManager.RecordArrival(2), Is.EqualTo(PunctualityStatus.OnTime));

        scheduleManager.currentTimeMinutes = 512.5f;
        Assert.That(scheduleManager.RecordArrival(3), Is.EqualTo(PunctualityStatus.Late));

        scheduleManager.currentTimeMinutes = 515f;
        Assert.That(scheduleManager.RecordArrival(0), Is.EqualTo(PunctualityStatus.SeverelyLate));
    }

    [Test]
    public void SetupSchedule_ReplacesPreviousSchedule_AndUnknownStopDefaultsToOnTime()
    {
        var scheduleManager = CreateComponent<ScheduleManager>("ScheduleManager");
        var firstRoute = ScriptableObject.CreateInstance<BusRoute>();
        firstRoute.stops = new[]
        {
            new BusStopData { stopName = "A" },
            new BusStopData { stopName = "B" },
            new BusStopData { stopName = "C" }
        };

        var secondRoute = ScriptableObject.CreateInstance<BusRoute>();
        secondRoute.stops = new[]
        {
            new BusStopData { stopName = "X" },
            new BusStopData { stopName = "Y" }
        };

        scheduleManager.SetupSchedule(firstRoute, 480f, 20f);
        Assert.That(scheduleManager.GetScheduledArrival(2), Is.EqualTo(500f));

        scheduleManager.SetupSchedule(secondRoute, 600f, 15f);

        Assert.That(scheduleManager.GetScheduledArrival(0), Is.EqualTo(600f));
        Assert.That(scheduleManager.GetScheduledArrival(1), Is.EqualTo(615f));
        Assert.That(scheduleManager.GetScheduledArrival(2), Is.EqualTo(0f));

        scheduleManager.currentTimeMinutes = 700f;
        Assert.That(scheduleManager.RecordArrival(99), Is.EqualTo(PunctualityStatus.OnTime));
    }

    [Test]
    public void ScheduleManager_ReportsArrivalDeltaLatePenaltyAndEarlyWaitInSeconds()
    {
        var scheduleManager = CreateComponent<ScheduleManager>("ScheduleManager");
        scheduleManager.secondsPerGameMinute = 60f;

        var route = ScriptableObject.CreateInstance<BusRoute>();
        route.stops = new[]
        {
            new BusStopData { stopName = "A" },
            new BusStopData { stopName = "B" },
            new BusStopData { stopName = "C" }
        };

        scheduleManager.SetupSchedule(route, 480f, 20f);

        scheduleManager.currentTimeMinutes = 488.5f;
        Assert.That(scheduleManager.RecordArrival(1), Is.EqualTo(PunctualityStatus.Early));
        Assert.That(scheduleManager.GetArrivalDeltaSeconds(1), Is.EqualTo(-90f).Within(0.001f));
        Assert.That(scheduleManager.GetEarlyWaitSecondsRequired(1), Is.EqualTo(90f).Within(0.001f));

        scheduleManager.currentTimeMinutes = 501.5f;
        Assert.That(scheduleManager.RecordArrival(2), Is.EqualTo(PunctualityStatus.Late));
        Assert.That(scheduleManager.GetArrivalDeltaSeconds(2), Is.EqualTo(90f).Within(0.001f));
        // The canonical curve in GameplayRulesTests is 60 s grace then 2% per
        // 30 s: 90 s late is 2%, not the older 6% expectation.
        Assert.That(scheduleManager.GetLatePenaltyPercent(2), Is.EqualTo(2f).Within(0.001f));
    }

    [Test]
    public void ScoreTracker_AggregatesCategoryScores_AndReturnsExpectedStarRating()
    {
        var scoreTracker = CreateComponent<ScoreTracker>("ScoreTracker");

        scoreTracker.RecordStopArrival(PunctualityStatus.Early);
        scoreTracker.RecordCollision();
        scoreTracker.RecordRedLight();
        scoreTracker.UpdateEfficiencyScore(8f, 10f);
        scoreTracker.satisfactionScore = 80f;

        InvokePrivateMethod(scoreTracker, "UpdateTotalScore");

        Assert.That(scoreTracker.stopsCompleted, Is.EqualTo(1));
        Assert.That(scoreTracker.punctualityScore, Is.EqualTo(95f));
        Assert.That(scoreTracker.safetyScore, Is.EqualTo(75f));
        Assert.That(scoreTracker.efficiencyScore, Is.EqualTo(100f));
        Assert.That(scoreTracker.totalScore, Is.EqualTo(86.25f).Within(0.001f));
        Assert.That(scoreTracker.GetStarRating(), Is.EqualTo(4));
        Assert.That(scoreTracker.GetScoreSummary(), Does.Contain("Total: 86%"));
    }

    [Test]
    [TestCase(90f, 5)]
    [TestCase(89.99f, 4)]
    [TestCase(75f, 4)]
    [TestCase(74.99f, 3)]
    [TestCase(60f, 3)]
    [TestCase(59.99f, 2)]
    [TestCase(40f, 2)]
    [TestCase(39.99f, 1)]
    public void ScoreTracker_GetStarRating_UsesExpectedThresholds(float totalScore, int expectedStars)
    {
        var scoreTracker = CreateComponent<ScoreTracker>("ScoreTracker");
        scoreTracker.totalScore = totalScore;

        Assert.That(scoreTracker.GetStarRating(), Is.EqualTo(expectedStars));
    }

    [Test]
    public void ScoreTracker_UpdateEfficiencyScore_ClampsToExpectedRange()
    {
        var scoreTracker = CreateComponent<ScoreTracker>("ScoreTracker");

        scoreTracker.UpdateEfficiencyScore(0f, 10f);
        Assert.That(scoreTracker.efficiencyScore, Is.EqualTo(100f));

        scoreTracker.UpdateEfficiencyScore(20f, 10f);
        Assert.That(scoreTracker.efficiencyScore, Is.EqualTo(50f));

        scoreTracker.UpdateEfficiencyScore(1000f, 10f);
        Assert.That(scoreTracker.efficiencyScore, Is.EqualTo(1f).Within(0.001f));
    }

    [Test]
    public void ScoreTracker_GetScoreSummary_FormatsRoundedCategoryValues()
    {
        var scoreTracker = CreateComponent<ScoreTracker>("ScoreTracker");
        scoreTracker.totalScore = 84.6f;
        scoreTracker.punctualityScore = 94.2f;
        scoreTracker.satisfactionScore = 79.5f;
        scoreTracker.safetyScore = 74.6f;
        scoreTracker.efficiencyScore = 88.9f;

        Assert.That(
            scoreTracker.GetScoreSummary(),
            Is.EqualTo("Total: 85% | Punctuality: 94% | Satisfaction: 80% | Safety: 75% | Efficiency: 89%"));
    }

    [Test]
    public void ScoreTracker_Penalties_DoNotDropBelowZero()
    {
        var scoreTracker = CreateComponent<ScoreTracker>("ScoreTracker");

        for (int i = 0; i < 10; i++)
        {
            scoreTracker.RecordStopArrival(PunctualityStatus.SeverelyLate);
            scoreTracker.RecordCollision();
            scoreTracker.RecordRedLight();
        }

        Assert.That(scoreTracker.punctualityScore, Is.EqualTo(0f));
        Assert.That(scoreTracker.safetyScore, Is.EqualTo(0f));
    }

    [Test]
    public void MissionResult_Generate_UsesFallbackValues_WhenManagersAreMissing()
    {
        var result = MissionResult.Generate(null);

        Assert.That(result.routeName, Is.EqualTo("Unknown"));
        Assert.That(result.totalScore, Is.EqualTo(0f));
        Assert.That(result.starRating, Is.EqualTo(1));
        Assert.That(result.punctualityScore, Is.EqualTo(0f));
        Assert.That(result.satisfactionScore, Is.EqualTo(0f));
        Assert.That(result.safetyScore, Is.EqualTo(0f));
        Assert.That(result.efficiencyScore, Is.EqualTo(0f));
        Assert.That(result.totalPassengers, Is.EqualTo(0));
        Assert.That(result.totalFareKES, Is.EqualTo(0));
        Assert.That(result.totalDistanceKm, Is.EqualTo(0f));
        Assert.That(result.totalTimeMinutes, Is.EqualTo(0f));
        Assert.That(result.xpEarned, Is.EqualTo(0));
    }

    [Test]
    public void MissionResult_Generate_UsesLiveSessionState_AndCalculatesXp()
    {
        var route = ScriptableObject.CreateInstance<BusRoute>();
        route.routeName = "CBD - Westlands";

        var scoreTracker = CreateComponent<ScoreTracker>("ScoreTracker");
        SetSingleton(scoreTracker);
        scoreTracker.totalScore = 85f;
        scoreTracker.punctualityScore = 90f;
        scoreTracker.satisfactionScore = 80f;
        scoreTracker.safetyScore = 70f;
        scoreTracker.efficiencyScore = 75f;

        var passengerManager = CreateComponent<PassengerManager>("PassengerManager");
        SetSingleton(passengerManager);
        passengerManager.totalPassengersServed = 42;
        passengerManager.totalFareCollected = 123.6f;

        var freeDriveSession = CreateComponent<FreeDriveSession>("FreeDriveSession");
        SetSingleton(freeDriveSession);
        freeDriveSession.distanceDrivenKm = 12.5f;
        freeDriveSession.sessionTimeSeconds = 930f;

        // MissionResult reads the mission session clock, not the free-drive one:
        // a mission result is only generated while MissionManager owns the run.
        var missionManager = CreateComponent<MissionManager>("MissionManager");
        SetSingleton(missionManager);
        SetPrivateField(missionManager, "<DistanceDrivenKm>k__BackingField", 12.5f);
        SetPrivateField(missionManager, "<ElapsedSeconds>k__BackingField", 930f);

        var result = MissionResult.Generate(route);

        Assert.That(result.routeName, Is.EqualTo("NBO CBD - Westlands"));
        Assert.That(result.totalScore, Is.EqualTo(85f));
        Assert.That(result.starRating, Is.EqualTo(4));
        Assert.That(result.punctualityScore, Is.EqualTo(90f));
        Assert.That(result.satisfactionScore, Is.EqualTo(80f));
        Assert.That(result.safetyScore, Is.EqualTo(70f));
        Assert.That(result.efficiencyScore, Is.EqualTo(75f));
        Assert.That(result.totalPassengers, Is.EqualTo(42));
        Assert.That(result.totalFareKES, Is.EqualTo(124));
        Assert.That(result.totalDistanceKm, Is.EqualTo(12.5f));
        Assert.That(result.totalTimeMinutes, Is.EqualTo(15.5f));
        Assert.That(result.xpEarned, Is.EqualTo(510));
    }

    [Test]
    public void MissionResult_Generate_UsesMissionSettlementBreakdown_WhenAvailable()
    {
        var route = ScriptableObject.CreateInstance<BusRoute>();
        route.routeName = "Depot Loop";

        var gameState = CreateComponent<GameState>("GameState");
        SetSingleton(gameState);
        gameState.lastMissionSettlement.grossEarningsKES = 5000f;
        gameState.lastMissionSettlement.fuelRefuelCostKES = 1200f;
        gameState.lastMissionSettlement.maintenanceCostKES = 800f;
        gameState.lastMissionSettlement.netEarningsKES = 3000f;

        var passengerManager = CreateComponent<PassengerManager>("PassengerManager");
        SetSingleton(passengerManager);
        passengerManager.totalFareCollected = 5000f;

        var result = MissionResult.Generate(route);

        Assert.That(result.totalFareKES, Is.EqualTo(5000));
        Assert.That(result.fuelRefuelCostKES, Is.EqualTo(1200));
        Assert.That(result.maintenanceCostKES, Is.EqualTo(800));
        Assert.That(result.netEarningsKES, Is.EqualTo(3000));
    }

    [Test]
    public void MissionResult_SaveToPlayerPrefs_RoundTripsLatestMissionResult()
    {
        var result = new MissionResult
        {
            routeName = "Airport Express",
            totalScore = 88.5f,
            starRating = 4,
            punctualityScore = 92f,
            coinsEarned = 2450,
            xpEarned = 610,
            totalViolations = 1
        };

        result.SaveToPlayerPrefs();
        var loaded = MissionResult.LoadLastFromPlayerPrefs();

        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded.routeName, Is.EqualTo("Airport Express"));
        Assert.That(loaded.totalScore, Is.EqualTo(88.5f).Within(0.001f));
        Assert.That(loaded.starRating, Is.EqualTo(4));
        Assert.That(loaded.punctualityScore, Is.EqualTo(92f).Within(0.001f));
        Assert.That(loaded.coinsEarned, Is.EqualTo(2450));
        Assert.That(loaded.xpEarned, Is.EqualTo(610));
        Assert.That(loaded.totalViolations, Is.EqualTo(1));
    }

    [Test]
    public void MissionResult_Generate_IncludesDynamicEventSummary_WhenAvailable()
    {
        var route = ScriptableObject.CreateInstance<BusRoute>();
        route.routeName = "Eventful Route";

        var eventSystem = CreateComponent<DynamicEventSystem>("DynamicEventSystem");
        SetSingleton(eventSystem);

        var completed = GetPrivateField<List<DynamicEventRecord>>(eventSystem, "completedEvents");
        completed.Add(new DynamicEventRecord
        {
            type = DynamicEventType.PoliceCheckpoint,
            title = "CHECKPOINT",
            description = "Mandatory slow zone",
            triggered = true,
            resolved = true,
            complianceObserved = true
        });

        var result = MissionResult.Generate(route);

        Assert.That(result.dynamicEventsTriggered, Is.EqualTo(1));
        Assert.That(result.dynamicEventSummary, Does.Contain("CHECKPOINT OK"));
    }

    [Test]
    public void MissionResult_Generate_IncludesMissionModeMetadata_WhenMissionDataExists()
    {
        var route = ScriptableObject.CreateInstance<BusRoute>();
        route.routeName = "Storm Line";

        var missionData = ScriptableObject.CreateInstance<MissionData>();
        missionData.route = route;
        missionData.missionType = MissionArchetype.WeatherChallenge;
        missionData.requiredWeather = WeatherState.HeavyRain;
        missionData.scenarioBonusXP = 40;

        var missionManager = CreateComponent<MissionManager>("MissionManager");
        missionManager.missionData = missionData;
        missionManager.currentRoute = route;
        SetSingleton(missionManager);

        var scoreTracker = CreateComponent<ScoreTracker>("ScoreTracker");
        SetSingleton(scoreTracker);
        scoreTracker.totalScore = 84f;
        scoreTracker.punctualityScore = 88f;
        scoreTracker.satisfactionScore = 79f;
        scoreTracker.safetyScore = 91f;
        scoreTracker.efficiencyScore = 73f;

        var weatherSystem = CreateComponent<WeatherSystem>("WeatherSystem");
        SetSingleton(weatherSystem);
        weatherSystem.currentWeather = WeatherState.HeavyRain;

        var result = MissionResult.Generate(route);

        Assert.That(result.missionTypeLabel, Is.EqualTo("Weather Challenge"));
        Assert.That(result.missionObjectiveSummary, Does.Contain("Heavy Rain"));
        Assert.That(result.scenarioObjectivePassed, Is.True);
        Assert.That(result.scenarioObjectiveStatus, Does.Contain("Weather run cleared"));
        Assert.That(result.xpEarned, Is.EqualTo(258));
    }

    [Test]
    public void ScoreTracker_ApplyDynamicEventImpact_ReducesExpectedCategories()
    {
        var scoreTracker = CreateComponent<ScoreTracker>("ScoreTracker");

        scoreTracker.ApplyDynamicEventImpact(6f, 4f, "CHECKPOINT", true, 3f);

        Assert.That(scoreTracker.safetyScore, Is.EqualTo(94f));
        Assert.That(scoreTracker.punctualityScore, Is.EqualTo(96f));
        Assert.That(scoreTracker.efficiencyScore, Is.EqualTo(97f));
        Assert.That(scoreTracker.totalScore, Is.LessThan(100f));
    }

    [Test]
    public void FreeDriveSession_StartAndEndSession_ResetAndToggleState()
    {
        var session = CreateComponent<FreeDriveSession>("FreeDriveSession");
        session.sessionActive = false;
        session.distanceDrivenKm = 42f;
        session.sessionTimeSeconds = 99f;
        session.fuelLevel = 10f;

        session.StartSession();

        Assert.That(session.sessionActive, Is.True);
        Assert.That(session.distanceDrivenKm, Is.EqualTo(0f));
        Assert.That(session.sessionTimeSeconds, Is.EqualTo(0f));
        Assert.That(session.fuelLevel, Is.EqualTo(100f));

        session.EndSession();

        Assert.That(session.sessionActive, Is.False);
    }

    [Test]
    public void FreeDriveSession_StartSession_AbortsMissionAndClearsPassengerState()
    {
        var missionManager = CreateComponent<MissionManager>("MissionManager");
        SetSingleton(missionManager);
        missionManager.routeActive = true;
        missionManager.missionState = MissionState.InProgress;

        var passengerManager = CreateComponent<PassengerManager>("PassengerManager");
        SetSingleton(passengerManager);
        passengerManager.currentPassengers = 12;
        passengerManager.waitingAtCurrentStop = 5;
        passengerManager.lastBoardingCount = 3;
        passengerManager.stopRequestActive = true;
        passengerManager.stopRequestAcknowledged = true;

        var session = CreateComponent<FreeDriveSession>("FreeDriveSession");
        SetSingleton(session);

        session.StartSession();

        Assert.That(session.sessionActive, Is.True);
        Assert.That(missionManager.routeActive, Is.False);
        Assert.That(missionManager.missionState, Is.EqualTo(MissionState.NotStarted));
        Assert.That(passengerManager.currentPassengers, Is.EqualTo(0));
        Assert.That(passengerManager.waitingAtCurrentStop, Is.EqualTo(0));
        Assert.That(passengerManager.lastBoardingCount, Is.EqualTo(0));
        Assert.That(passengerManager.stopRequestActive, Is.False);
        Assert.That(passengerManager.stopRequestAcknowledged, Is.False);
    }

    [Test]
    public void FreeDriveSession_FormatsElapsedTime_AsMinutesAndSeconds()
    {
        var session = CreateComponent<FreeDriveSession>("FreeDriveSession");
        session.sessionTimeSeconds = 125f;

        Assert.That(session.GetFormattedTime(), Is.EqualTo("02:05"));
    }

    [Test]
    public void FreeDriveSession_ReturnsDefaultGpsString_WhenDependenciesAreMissing()
    {
        var session = CreateComponent<FreeDriveSession>("FreeDriveSession");

        Assert.That(session.GetCurrentGPSString(), Is.EqualTo("0.0000, 0.0000"));
    }

    [Test]
    public void PassengerData_TotalCapacity_AddsSeatedAndStandingCapacity()
    {
        var passengerData = ScriptableObject.CreateInstance<PassengerData>();
        passengerData.seatedCapacity = 40;
        passengerData.standingCapacity = 30;

        Assert.That(passengerData.totalCapacity, Is.EqualTo(70));
    }

    [Test]
    public void PassengerManager_GetProfit_SubtractsFuelCostFromIncome()
    {
        var passengerManager = CreateComponent<PassengerManager>("PassengerManager");
        passengerManager.sessionIncome = 1500f;
        passengerManager.totalDistanceKm = 20f;
        passengerManager.fuelCostPerKm = 12f;

        Assert.That(passengerManager.GetProfit(), Is.EqualTo(1260f));
    }

    [Test]
    public void FuelSystem_GetLoadFactor_ReachesRequestedEighteenPercentIncrease_AtFullPassengerLoad()
    {
        var passengerManager = CreateComponent<PassengerManager>("PassengerManager");
        SetSingleton(passengerManager);
        passengerManager.useCapacityOverride = true;
        passengerManager.maxBusCapacity = 80;
        passengerManager.currentPassengers = 80;

        var fuelSystem = CreateComponent<FuelSystem>("FuelSystem");
        fuelSystem.passengerManager = passengerManager;

        Assert.That(fuelSystem.GetLoadFactor(), Is.EqualTo(1.18f).Within(0.001f));
    }

    [Test]
    public void FuelSystem_AutoRefuelAtDepot_FillsTank_AndReturnsCost()
    {
        var gameState = CreateComponent<GameState>("GameState");
        SetSingleton(gameState);

        var fuelSystem = CreateComponent<FuelSystem>("FuelSystem");
        fuelSystem.tankCapacityLitres = 300f;
        fuelSystem.dieselPricePerLitreKES = 180f;
        SetPrivateField(fuelSystem, "currentFuelLitres", 120f);

        float cost = fuelSystem.AutoRefuelAtDepot();

        Assert.That(cost, Is.EqualTo(180f * 180f).Within(0.001f));
        Assert.That(fuelSystem.CurrentFuelLitres, Is.EqualTo(300f).Within(0.001f));
        Assert.That(gameState.vehicleState.fuelLitres, Is.EqualTo(300f).Within(0.001f));
        Assert.That(gameState.vehicleState.lowFuelWarningTriggered, Is.False);
        Assert.That(gameState.vehicleState.criticalFuelWarningTriggered, Is.False);
    }

    [Test]
    public void GameState_SelectCountry_ResetsCityAndRoute()
    {
        var gameState = CreateComponent<GameState>("GameState");
        var country = ScriptableObject.CreateInstance<CountryDefinition>();
        country.countryName = "Kenya";
        gameState.selectedCity = ScriptableObject.CreateInstance<CityDefinition>();
        gameState.selectedRoute = ScriptableObject.CreateInstance<BusRoute>();

        gameState.SelectCountry(country);

        Assert.That(gameState.selectedCountry, Is.SameAs(country));
        Assert.That(gameState.selectedCity, Is.Null);
        Assert.That(gameState.selectedRoute, Is.Null);
    }

    [Test]
    public void GameState_SelectCity_SetsCityAndClearsRoute()
    {
        var gameState = CreateComponent<GameState>("GameState");
        var city = ScriptableObject.CreateInstance<CityDefinition>();
        city.cityName = "Nairobi";
        gameState.selectedRoute = ScriptableObject.CreateInstance<BusRoute>();

        gameState.SelectCity(city);

        Assert.That(gameState.selectedCity, Is.SameAs(city));
        Assert.That(gameState.selectedRoute, Is.Null);
    }

    [Test]
    public void GameState_SelectRoute_SetsSelectedRoute()
    {
        var gameState = CreateComponent<GameState>("GameState");
        var route = ScriptableObject.CreateInstance<BusRoute>();
        route.routeName = "CBD Loop";

        gameState.SelectRoute(route);

        Assert.That(gameState.selectedRoute, Is.SameAs(route));
    }

    [Test]
    public void GameState_GetFuelPercent_UsesPersistentVehicleState()
    {
        var gameState = CreateComponent<GameState>("GameState");
        gameState.vehicleState.fuelCapacityLitres = 300f;
        gameState.vehicleState.fuelLitres = 60f;

        Assert.That(gameState.GetFuelPercent(), Is.EqualTo(20f));
    }

    [Test]
    public void MaintenanceSystem_GetWheelGripMultiplier_DropsAfterHalfWear()
    {
        var gameState = CreateComponent<GameState>("GameState");
        SetSingleton(gameState);
        gameState.vehicleState.axleTyreWearNormalized = new[] { 0.25f, 0.5f, 0.8f };

        var maintenanceSystem = CreateComponent<MaintenanceSystem>("MaintenanceSystem");

        Assert.That(maintenanceSystem.GetWheelGripMultiplier(0), Is.EqualTo(1f));
        Assert.That(maintenanceSystem.GetWheelGripMultiplier(4), Is.LessThan(1f));
    }

    [Test]
    public void DriverShiftSystem_PrepareRoute_StartsShift_Inspection_AndRota()
    {
        var gameState = CreateComponent<GameState>("GameState");
        SetSingleton(gameState);
        var shiftSystem = gameState.gameObject.AddComponent<DriverShiftSystem>();

        var route = ScriptableObject.CreateInstance<BusRoute>();
        route.estimatedTimeMinutes = 25f;

        shiftSystem.PrepareRoute(route, null);

        Assert.That(shiftSystem.shiftActive, Is.True);
        Assert.That(shiftSystem.inspectionCompleted, Is.True);
        Assert.That(shiftSystem.rotaSignedIn, Is.True);
        Assert.That(shiftSystem.plannedRouteCount, Is.InRange(2, 4));
    }

    [Test]
    public void DriverShiftSystem_CompleteRoute_BuildsShiftSummary_WhenShiftEnds()
    {
        var gameState = CreateComponent<GameState>("GameState");
        SetSingleton(gameState);
        var shiftSystem = gameState.gameObject.AddComponent<DriverShiftSystem>();

        var route = ScriptableObject.CreateInstance<BusRoute>();
        route.estimatedTimeMinutes = 20f;

        shiftSystem.PrepareRoute(route, null);
        shiftSystem.plannedRouteCount = 1;
        gameState.vehicleState.totalFuelConsumedLitres = 6f;

        var result = new MissionResult
        {
            routeName = "Depot Loop",
            punctualityScore = 88f,
            satisfactionScore = 84f,
            safetyScore = 92f,
            efficiencyScore = 81f,
            totalPassengers = 54,
            totalFareKES = 4200,
            netEarningsKES = 3100,
            totalDistanceKm = 18f,
            totalTimeMinutes = 23f
        };

        shiftSystem.CompleteRoute(route, result, true);
        Assert.That(shiftSystem.TryApplyShiftSummary(result), Is.False, "the bus is handed back in its bay before the summary");
        shiftSystem.RecordBayReturn(BayReturnOutcome.ReversedIn);
        bool applied = shiftSystem.TryApplyShiftSummary(result);

        Assert.That(shiftSystem.shiftCompleted, Is.True);
        Assert.That(applied, Is.True);
        Assert.That(result.isShiftSummary, Is.True);
        Assert.That(result.shiftRoutesCompleted, Is.EqualTo(1));
        Assert.That(result.shiftFuelConsumedLitres, Is.EqualTo(6f));
    }

    [Test]
    public void MissionResult_Generate_AppliesViolationPenalty_AndLowSatisfactionStarCap()
    {
        var gameState = CreateComponent<GameState>("GameState");
        SetSingleton(gameState);

        var route = ScriptableObject.CreateInstance<BusRoute>();
        route.routeName = "CBD";

        var scoreTracker = CreateComponent<ScoreTracker>("ScoreTracker");
        SetSingleton(scoreTracker);
        scoreTracker.totalScore = 92f;
        scoreTracker.punctualityScore = 90f;
        scoreTracker.satisfactionScore = 55f;
        scoreTracker.safetyScore = 92f;
        scoreTracker.efficiencyScore = 91f;

        var violationSystem = CreateComponent<ExtendedTrafficViolationSystem>("ViolationSystem");
        SetSingleton(violationSystem);
        violationSystem.RecordSignalViolation(false);

        var result = MissionResult.Generate(route);

        Assert.That(result.totalViolations, Is.GreaterThanOrEqualTo(1));
        Assert.That(result.starRating, Is.LessThanOrEqualTo(2));
        Assert.That(result.driverReputationRating, Is.LessThan(100f));
    }

    [Test]
    public void CityManager_GetCitiesForCountry_ReturnsCountryCities_OrEmptyArray()
    {
        var cityManager = CreateComponent<CityManager>("CityManager");
        var cityA = ScriptableObject.CreateInstance<CityDefinition>();
        var cityB = ScriptableObject.CreateInstance<CityDefinition>();
        var country = ScriptableObject.CreateInstance<CountryDefinition>();
        country.cities = new[] { cityA, cityB };

        var cities = cityManager.GetCitiesForCountry(country);
        var noCities = cityManager.GetCitiesForCountry(null);

        Assert.That(cities, Is.EqualTo(new[] { cityA, cityB }));
        Assert.That(noCities, Is.Empty);
    }

    [Test]
    public void CityManager_GetCountriesByContinent_FiltersAndIgnoresNullEntries()
    {
        var cityManager = CreateComponent<CityManager>("CityManager");
        var kenya = ScriptableObject.CreateInstance<CountryDefinition>();
        kenya.countryName = "Kenya";
        kenya.continent = "Africa";
        var japan = ScriptableObject.CreateInstance<CountryDefinition>();
        japan.countryName = "Japan";
        japan.continent = "Asia";
        var ghana = ScriptableObject.CreateInstance<CountryDefinition>();
        ghana.countryName = "Ghana";
        ghana.continent = "Africa";
        cityManager.allCountries = new CountryDefinition[] { kenya, null, japan, ghana };

        var africanCountries = cityManager.GetCountriesByContinent("Africa");
        var europeanCountries = cityManager.GetCountriesByContinent("Europe");

        Assert.That(africanCountries, Is.EqualTo(new[] { kenya, ghana }));
        Assert.That(europeanCountries, Is.Empty);
    }

    [Test]
    public void CityDefinition_BuildsStreamingAssetsPaths_FromConfiguredValues()
    {
        var city = ScriptableObject.CreateInstance<CityDefinition>();
        city.cityCode = "NBO";
        city.roadsFileName = "roads.xml";
        city.buildingsFileName = "buildings.xml";

        var expectedRoads = System.IO.Path.Combine(Application.streamingAssetsPath, "Cities", "NBO", "roads.xml");
        var expectedBuildings = System.IO.Path.Combine(Application.streamingAssetsPath, "Cities", "NBO", "buildings.xml");

        Assert.That(city.GetRoadsPath(), Is.EqualTo(expectedRoads));
        Assert.That(city.GetBuildingsPath(), Is.EqualTo(expectedBuildings));
    }

    [Test]
    public void CityDefinition_SeasonChecks_UseConfiguredMonthLists()
    {
        var city = ScriptableObject.CreateInstance<CityDefinition>();
        int currentMonth = System.DateTime.Now.Month;
        int nextMonth = currentMonth == 12 ? 1 : currentMonth + 1;

        city.rainySeasonMonths = new[] { currentMonth };
        city.snowSeasonMonths = new[] { nextMonth };

        Assert.That(city.IsRainySeason(), Is.True);
        Assert.That(city.IsSnowSeason(), Is.False);

        city.snowSeasonMonths = new[] { currentMonth };
        Assert.That(city.IsSnowSeason(), Is.True);
    }

    [Test]
    public void CityDefinition_SeasonChecks_ReturnFalse_ForNullOrEmptyMonths()
    {
        var city = ScriptableObject.CreateInstance<CityDefinition>();
        city.rainySeasonMonths = null;
        city.snowSeasonMonths = new int[0];

        Assert.That(city.IsRainySeason(), Is.False);
        Assert.That(city.IsSnowSeason(), Is.False);
    }

    [Test]
    public void AIRoadGraph_GetRandomNodeIndex_SkipsDeadEnds_WhenOutgoingConnectionRequired()
    {
        var graph = CreateLinearAirRoadGraph();
        graph.nodes[2].nextNodeIndices = new int[0];

        int picked = graph.GetRandomNodeIndex(requireOutgoingConnection: true, maxAttempts: 32);

        // Node 2 is the only dead end; nodes 0, 1 and 3 all have a valid outgoing
        // edge (3 points back to 2), so any of them is a valid pick.
        Assert.That(picked, Is.Not.EqualTo(2));
        Assert.That(graph.HasOutgoingConnection(picked), Is.True);
    }

    [Test]
    public void AIRoadGraph_BuildRandomNodeSequence_ReturnsConnectedValidNodes()
    {
        var graph = CreateLinearAirRoadGraph();

        int[] sequence = graph.BuildRandomNodeSequence(4, 0);

        Assert.That(sequence, Has.Length.EqualTo(4));
        Assert.That(sequence[0], Is.EqualTo(0));
        for (int i = 0; i < sequence.Length; i++)
            Assert.That(graph.IsValidNode(sequence[i]), Is.True);
        for (int i = 0; i < sequence.Length - 1; i++)
            Assert.That(graph.nodes[sequence[i]].nextNodeIndices, Does.Contain(sequence[i + 1]));
    }

    [Test]
    public void AIRoadGraph_GetRandomNextNode_DoesNotDoubleBackOnTwoWayChain()
    {
        var graph = CreateTwoWayAirRoadGraph();

        // At a mid-chain node the only alternatives are back where the car came from
        // and straight on. The incoming edge must never win that draw.
        for (int i = 0; i < 64; i++)
            Assert.That(graph.GetRandomNextNode(1, 0), Is.EqualTo(2));

        // A dead end has no alternative, so reversing is still allowed there.
        graph.nodes[3].nextNodeIndices = new[] { 2 };
        Assert.That(graph.GetRandomNextNode(3, 2), Is.EqualTo(2));
    }

    [Test]
    public void AIRoadGraph_GetRandomNextNode_WithoutPreviousNodeStillMovesForward()
    {
        var graph = CreateTwoWayAirRoadGraph();

        // Spawn code has no incoming edge yet; it must still pick a valid neighbour.
        int picked = graph.GetRandomNextNode(0, -1);
        Assert.That(picked, Is.EqualTo(1));
    }

    [Test]
    public void AIRoadGraph_TryFindNodePath_AvoidsBlockedNodes_WhenAlternateExists()
    {
        var graph = CreateComponent<AIRoadGraph>("AIRoadGraph");
        graph.nodes = new AIRoadGraph.RoadNode[4];

        for (int i = 0; i < graph.nodes.Length; i++)
        {
            var point = new GameObject($"GraphNode_{i}").transform;
            point.position = i switch
            {
                0 => new Vector3(0f, 0f, 0f),
                1 => new Vector3(10f, 0f, 0f),
                2 => new Vector3(0f, 0f, 10f),
                _ => new Vector3(10f, 0f, 10f)
            };

            graph.nodes[i] = new AIRoadGraph.RoadNode
            {
                id = $"N{i}",
                point = point,
                nextNodeIndices = i switch
                {
                    0 => new[] { 1, 2 },
                    1 => new[] { 3 },
                    2 => new[] { 3 },
                    _ => System.Array.Empty<int>()
                }
            };
        }

        bool found = graph.TryFindNodePath(0, 3, out var path, new HashSet<int> { 1 });

        Assert.That(found, Is.True);
        Assert.That(path, Is.EqualTo(new[] { 0, 2, 3 }));
    }

    [Test]
    public void PassengerSpawner_BuildRandomStopsFromRoadGraph_CreatesSyntheticStopsFromGraphNodes()
    {
        var graph = CreateLinearAirRoadGraph();
        var converter = CreateComponent<CoordinateConverter>("CoordinateConverter");
        converter.mapOrigin = ScriptableObject.CreateInstance<MapOrigin>();
        converter.mapOrigin.originLat = -1.2864;
        converter.mapOrigin.originLon = 36.8172;

        var passengerSpawner = CreateComponent<PassengerSpawner>("PassengerSpawner");
        passengerSpawner.roadGraph = graph;
        passengerSpawner.coordinateConverter = converter;
        passengerSpawner.generatedStopNamePrefix = "Synthetic";
        passengerSpawner.generatedStopWaitTimeSeconds = 12f;

        BusStopData[] stops = passengerSpawner.BuildRandomStopsFromRoadGraph(3, 0);

        Assert.That(stops, Has.Length.EqualTo(3));
        Assert.That(stops[0].stopName, Is.EqualTo("Synthetic 0000"));
        Assert.That(stops[0].waitTimeSeconds, Is.EqualTo(12f));
        for (int i = 0; i < stops.Length; i++)
        {
            Assert.That(stops[i].stopName, Does.StartWith("Synthetic "));
            Assert.That(stops[i].latitude, Is.Not.EqualTo(0d));
            Assert.That(stops[i].longitude, Is.Not.EqualTo(0d));
        }
    }

    [Test]
    public void PassengerSpawner_GetDensityMultiplierForCurrentTime_HitsRushHourPeak()
    {
        var scheduleManager = CreateComponent<ScheduleManager>("ScheduleManager");
        SetSingleton(scheduleManager);
        var passengerSpawner = CreateComponent<PassengerSpawner>("PassengerSpawner");

        scheduleManager.currentTimeMinutes = 7.5f * 60f;
        Assert.That(passengerSpawner.GetDensityMultiplierForCurrentTime(), Is.EqualTo(5f).Within(0.001f));

        scheduleManager.currentTimeMinutes = 12f * 60f;
        Assert.That(passengerSpawner.GetDensityMultiplierForCurrentTime(), Is.EqualTo(1f).Within(0.05f));
    }

    [Test]
    public void PassengerManager_ProcessAlighting_QueuesExitAnimation_AndClearsStopRequest()
    {
        var passengerManager = CreateComponent<PassengerManager>("PassengerManager");
        SetSingleton(passengerManager);

        var onboardPassengers = GetPrivateField<List<PassengerAgent>>(passengerManager, "onboardPassengers");
        var continuingPassenger = new PassengerAgent(0, 4, 90f, false);
        var alightingPassenger = new PassengerAgent(1, 2, 60f, false);
        alightingPassenger.PressStopRequest();
        onboardPassengers.Add(continuingPassenger);
        onboardPassengers.Add(alightingPassenger);

        passengerManager.currentPassengers = onboardPassengers.Count;
        passengerManager.stopRequestActive = true;
        passengerManager.stopRequestAcknowledged = true;

        int alighting = (int)InvokePrivateMethodWithResult(passengerManager, "ProcessAlighting", 2, false);
        InvokePrivateMethod(passengerManager, "ClearStopRequestsAtStop", 2);

        var exitingPassengers = GetPrivateField<List<PassengerAgent>>(passengerManager, "alightingPassengers");

        Assert.That(alighting, Is.EqualTo(1));
        Assert.That(onboardPassengers, Has.Count.EqualTo(1));
        Assert.That(exitingPassengers, Has.Count.EqualTo(1));
        Assert.That(exitingPassengers[0], Is.SameAs(alightingPassenger));
        Assert.That(alightingPassenger.isAlighting, Is.True);
        Assert.That(alightingPassenger.stopRequested, Is.False);
        Assert.That(passengerManager.stopRequestActive, Is.False);
        Assert.That(passengerManager.stopRequestAcknowledged, Is.False);
    }

    [Test]
    public void PassengerManager_RecalculateDwellTime_WheelchairBoarding_AddsExtraTimeAndArmsReset()
    {
        var passengerManager = CreateComponent<PassengerManager>("PassengerManager");
        SetSingleton(passengerManager);

        var busController = CreateComponent<BusController>("BusController");
        // busController is a public serialized field on PassengerManager; the old
        // private-field helper cannot see it.
        passengerManager.busController = busController;

        var onboardPassengers = GetPrivateField<List<PassengerAgent>>(passengerManager, "onboardPassengers");
        var wheelchairPassenger = new PassengerAgent(0, 3, 90f, true);
        onboardPassengers.Add(wheelchairPassenger);

        passengerManager.extraWheelchairDwellSeconds = 10f;
        passengerManager.lastBoardingCount = 1;
        passengerManager.lastAlightingCount = 0;
        passengerManager.hadWheelchairBoarding = true;

        InvokePrivateMethod(passengerManager, "RecalculateDwellTime");

        Assert.That(passengerManager.GetRequiredDwellTimeSeconds(), Is.EqualTo(12f).Within(0.001f));
        Assert.That(busController.kneelingSuspensionActive, Is.True);
        Assert.That(GetPrivateField<float>(passengerManager, "accessibilityResetTimer"), Is.EqualTo(12f).Within(0.001f));
    }

    [Test]
    public void PedestrianSpawner_BuildRandomCrossingsFromRoadGraph_GeneratesRuntimeCrossings()
    {
        var graph = CreateLinearAirRoadGraph();
        var trafficLight = CreateComponent<TrafficLight>("TrafficLight");
        graph.nodes[1].trafficLight = trafficLight;

        var pedestrianSpawner = CreateComponent<PedestrianSpawner>("PedestrianSpawner");
        pedestrianSpawner.roadGraph = graph;
        pedestrianSpawner.generatedCrossingCount = 2;
        pedestrianSpawner.crossingHalfWidth = 3f;
        pedestrianSpawner.useRandomGeneratedCrossings = true;
        // Pin the walk's start. It is a random start otherwise, and starts at
        // nodes 2 or 3 never reach the signalised node 1, which made this test
        // flaky: from node 0 the chain is deterministically 0 -> 1 -> 2.
        pedestrianSpawner.generatedCrossingStartNodeIndex = 0;

        var generated = (PedestrianSpawner.ZebraCrossing[])InvokePrivateMethodWithResult(
            pedestrianSpawner, "BuildRandomCrossingsFromRoadGraph");

        Assert.That(generated, Has.Length.EqualTo(2));
        for (int i = 0; i < generated.Length; i++)
        {
            Assert.That(generated[i].crossingId, Does.StartWith("RGX_"));
            Assert.That(generated[i].spawnA, Is.Not.Null);
            Assert.That(generated[i].spawnB, Is.Not.Null);
            Assert.That(Vector3.Distance(generated[i].spawnA.position, generated[i].spawnB.position), Is.GreaterThan(0.1f));

            // A crossing is gated by whichever endpoint carries a signal, and
            // must not invent one where neither endpoint has a signal.
            string[] ends = generated[i].crossingId.Substring("RGX_".Length).Split('_');
            int fromIndex = System.Int32.Parse(ends[0]);
            int toIndex = System.Int32.Parse(ends[1]);
            AITrafficLightReference(graph, out var fromLight, out var toLight, fromIndex, toIndex);
            TrafficLight expected = toLight != null ? toLight : fromLight;
            Assert.That(generated[i].controllingTrafficLight, Is.SameAs(expected));
        }

        // Both pairs of 0 -> 1 -> 2 include the signalised node, so the first
        // crossing is gated by it.
        Assert.That(generated[0].controllingTrafficLight, Is.SameAs(trafficLight));
    }

    static void AITrafficLightReference(AIRoadGraph graph, out TrafficLight fromLight, out TrafficLight toLight, int fromIndex, int toIndex)
    {
        fromLight = graph.nodes[fromIndex].trafficLight;
        toLight = graph.nodes[toIndex].trafficLight;
    }

    [Test]
    public void VehiclePool_UpdateSimulationTiers_PromotesAdditionalNearbyVehiclesUpToCap_WhenBusMovesCloser()
    {
        var graph = CreateComponent<AIRoadGraph>("AIRoadGraph");
        graph.nodes = new AIRoadGraph.RoadNode[20];

        for (int i = 0; i < graph.nodes.Length; i++)
        {
            var point = new GameObject($"TrafficNode_{i}").transform;
            point.position = i < 10
                ? new Vector3(40f + (i * 5f), 0f, 0f)
                : new Vector3(250f + ((i - 10) * 5f), 0f, 0f);

            graph.nodes[i] = new AIRoadGraph.RoadNode
            {
                id = $"TN{i}",
                point = point,
                laneCount = 2,
                laneWidth = 3.3f,
                speedLimitKmh = 40f,
                nextNodeIndices = new[] { (i + 1) % graph.nodes.Length }
            };
        }

        var prefab = new GameObject("VehiclePrefab");
        prefab.AddComponent<Rigidbody>();
        prefab.AddComponent<AIVehicleController>();
        prefab.AddComponent<SplineVehicle>();

        var vehiclePool = CreateComponent<VehiclePool>("VehiclePool");
        vehiclePool.enableTraffic = true;
        vehiclePool.roadGraph = graph;
        vehiclePool.allowAutoResolveRoadGraph = false;
        vehiclePool.poolSizePerScene = 20;
        vehiclePool.fullAiRadiusMeters = 200f;
        vehiclePool.splineRadiusMeters = 400f;
        vehiclePool.maxFullAiVehicles = 18;
        vehiclePool.prefabs = new[]
        {
            new VehiclePool.VehiclePrefabEntry
            {
                type = AIVehicleController.VehicleType.Car,
                prefab = prefab,
                weight = 1f
            }
        };

        InvokePrivateMethod(vehiclePool, "WarmPool");
        SetPrivateField(vehiclePool, "forcedActiveCount", 20);
        InvokePrivateMethod(vehiclePool, "ApplyDensityNow");

        var bus = new GameObject("PlayerBus").transform;
        bus.position = Vector3.zero;
        SetPrivateField(vehiclePool, "playerBus", bus);

        var spawnedVehicles = new List<Transform>();
        foreach (Transform child in vehiclePool.transform)
        {
            if (child.gameObject == prefab)
                continue;
            spawnedVehicles.Add(child);
        }

        Assert.That(spawnedVehicles, Has.Count.EqualTo(20));
        for (int i = 0; i < spawnedVehicles.Count; i++)
        {
            spawnedVehicles[i].position = i < 10
                ? new Vector3(50f + (i * 5f), 0f, 0f)
                : new Vector3(250f + ((i - 10) * 5f), 0f, 0f);
        }

        InvokePrivateMethod(vehiclePool, "UpdateSimulationTiers");
        vehiclePool.GetTierCounts(out int initialFullAi, out _, out _, out _);
        Assert.That(initialFullAi, Is.EqualTo(10));

        bus.position = new Vector3(125f, 0f, 0f);
        InvokePrivateMethod(vehiclePool, "UpdateSimulationTiers");
        vehiclePool.GetTierCounts(out int movedFullAi, out _, out _, out _);

        Assert.That(movedFullAi, Is.EqualTo(18));
    }

    [Test]
    public void MissionData_DefaultValues_AreInitializedAsExpected()
    {
        var missionData = ScriptableObject.CreateInstance<MissionData>();

        Assert.That(missionData.missionType, Is.EqualTo(MissionArchetype.ScheduledRoute));
        Assert.That(missionData.requiredWeather, Is.EqualTo(WeatherState.HeavyRain));
        Assert.That(missionData.requiredWeatherIntensity, Is.EqualTo(0.85f));
        Assert.That(missionData.minimumDynamicEvents, Is.EqualTo(0));
        Assert.That(missionData.maximumAllowedViolations, Is.EqualTo(2));
        Assert.That(missionData.minimumSafetyScore, Is.EqualTo(0.75f));
        Assert.That(missionData.scenarioBonusXP, Is.EqualTo(0));
        Assert.That(missionData.scheduledDepartureTime, Is.EqualTo(480f));
        Assert.That(missionData.targetDurationMinutes, Is.EqualTo(25f));
        Assert.That(missionData.minPassengersTarget, Is.EqualTo(30));
        Assert.That(missionData.stretchPassengersTarget, Is.EqualTo(45));
        Assert.That(missionData.punctualityTarget, Is.EqualTo(0.8f));
        // 0 means "derive 200-1000 XP from route difficulty"; MissionResult
        // performs that derivation. A hard 200 here would override the tooltip
        // contract and make every default mission worth the same XP.
        Assert.That(missionData.baseXP, Is.EqualTo(0));
        Assert.That(missionData.difficultyMultiplier, Is.EqualTo(1f));
        Assert.That(missionData.timeBonusXP, Is.EqualTo(50));
        Assert.That(missionData.missionName, Is.EqualTo("CBD to Westlands"));
        Assert.That(missionData.description, Is.EqualTo("Complete the full route on time."));
        Assert.That(missionData.starRating, Is.EqualTo(1));
    }

    [Test]
    public void MissionData_RushHourObjectiveText_ReflectsPeakTrafficScenario()
    {
        var missionData = ScriptableObject.CreateInstance<MissionData>();
        missionData.missionType = MissionArchetype.RushHourChaos;
        missionData.stretchPassengersTarget = 52;

        Assert.That(missionData.GetMissionTypeLabel(), Is.EqualTo("Rush Hour Chaos"));
        Assert.That(missionData.GetScenarioObjectiveText(), Does.Contain("peak traffic"));
        Assert.That(missionData.GetScenarioObjectiveText(), Does.Contain("52+ passengers"));
        Assert.That(missionData.GetEffectiveMinimumDynamicEvents(), Is.EqualTo(1));
    }

    [Test]
    public void BusRoute_AndBusStopData_Defaults_AreInitialized()
    {
        var route = ScriptableObject.CreateInstance<BusRoute>();
        var stop = new BusStopData();

        Assert.That(route.routeNumber, Is.EqualTo("NBO-1"));
        Assert.That(route.routeName, Is.EqualTo("NBO CBD - Westlands"));
        Assert.That(route.baseFare, Is.EqualTo(50f));
        Assert.That(stop.waitTimeSeconds, Is.EqualTo(10f));
    }

    [Test]
    public void TrafficLight_AdvanceState_CyclesRedGreenAmberAndQueriesMatch()
    {
        var trafficLight = CreateComponent<TrafficLight>("TrafficLight");

        Assert.That(trafficLight.IsRed(), Is.True);
        Assert.That(trafficLight.IsGreen(), Is.False);

        InvokePrivateMethod(trafficLight, "AdvanceState");
        Assert.That(trafficLight.currentState, Is.EqualTo(TrafficLight.LightState.Green));
        Assert.That(trafficLight.IsGreen(), Is.True);
        Assert.That(trafficLight.IsRed(), Is.False);

        InvokePrivateMethod(trafficLight, "AdvanceState");
        Assert.That(trafficLight.currentState, Is.EqualTo(TrafficLight.LightState.Amber));

        InvokePrivateMethod(trafficLight, "AdvanceState");
        Assert.That(trafficLight.currentState, Is.EqualTo(TrafficLight.LightState.Red));
    }

    [Test]
    [TestCase(TrafficLight.LightState.Red, 45f)]
    [TestCase(TrafficLight.LightState.Green, 35f)]
    [TestCase(TrafficLight.LightState.Amber, 5f)]
    public void TrafficLight_GetStateDuration_ReturnsConfiguredDuration(TrafficLight.LightState state, float expectedDuration)
    {
        var trafficLight = CreateComponent<TrafficLight>("TrafficLight");
        trafficLight.redDuration = 45f;
        trafficLight.greenDuration = 35f;
        trafficLight.amberDuration = 5f;

        var duration = (float)InvokePrivateMethodWithResult(trafficLight, "GetStateDuration", state);

        Assert.That(duration, Is.EqualTo(expectedDuration));
    }

    [Test]
    public void TrafficLight_ApplyPhaseOffset_CanAdvanceAcrossMultipleStates()
    {
        var trafficLight = CreateComponent<TrafficLight>("TrafficLight");
        trafficLight.redDuration = 45f;
        trafficLight.greenDuration = 35f;
        trafficLight.amberDuration = 5f;
        trafficLight.phaseOffset = 52f;

        InvokePrivateMethod(trafficLight, "ApplyPhaseOffset");

        Assert.That(trafficLight.currentState, Is.EqualTo(TrafficLight.LightState.Green));
        Assert.That(trafficLight.timeInState, Is.EqualTo(7f).Within(0.001f));
    }

    [Test]
    public void TrafficLight_UpdateVisuals_LightsOnlyTheActiveRenderer()
    {
        var trafficLight = CreateComponent<TrafficLight>("TrafficLight");
        trafficLight.redLight = CreateRenderer("RedLight");
        trafficLight.greenLight = CreateRenderer("GreenLight");
        trafficLight.amberLight = CreateRenderer("AmberLight");
        trafficLight.currentState = TrafficLight.LightState.Green;

        InvokePrivateMethod(trafficLight, "UpdateVisuals");

        // The lamp writes a MaterialPropertyBlock instead of instancing a material
        // per lens, so the colour lives in the block rather than renderer.material.
        AssertColorApproximately(LensColor(trafficLight.redLight), TrafficLight.Unlit);
        AssertColorApproximately(LensColor(trafficLight.greenLight), TrafficLight.LitGreen);
        AssertColorApproximately(LensColor(trafficLight.amberLight), TrafficLight.Unlit);

        // A junction controller drives this entry point; it must repaint at once.
        trafficLight.SetState(TrafficLight.LightState.Red);
        AssertColorApproximately(LensColor(trafficLight.redLight), TrafficLight.LitRed);
        AssertColorApproximately(LensColor(trafficLight.greenLight), TrafficLight.Unlit);
        AssertColorApproximately(LensColor(trafficLight.amberLight), TrafficLight.Unlit);
    }

    static Color LensColor(Renderer renderer)
    {
        var block = new MaterialPropertyBlock();
        renderer.GetPropertyBlock(block);
        return block.GetColor("_Color");
    }

    [Test]
    public void Json_Deserialize_ParsesNestedDataAndEscapedText()
    {
        const string json = "{\"name\":\"Nairobi\",\"active\":true,\"count\":3,\"ratio\":1.5,\"items\":[1,\"two\",null],\"nested\":{\"escaped\":\"Line\\nBreak\",\"unicode\":\"\\u263a\"}}";

        var result = Json.Deserialize(json) as Dictionary<string, object>;

        Assert.That(result, Is.Not.Null);
        Assert.That(result["name"], Is.EqualTo("Nairobi"));
        Assert.That(result["active"], Is.EqualTo(true));
        Assert.That(result["count"], Is.EqualTo(3L));
        Assert.That(result["ratio"], Is.EqualTo(1.5d));

        var items = result["items"] as List<object>;
        Assert.That(items, Is.Not.Null);
        Assert.That(items.Count, Is.EqualTo(3));
        Assert.That(items[0], Is.EqualTo(1L));
        Assert.That(items[1], Is.EqualTo("two"));
        Assert.That(items[2], Is.Null);

        var nested = result["nested"] as Dictionary<string, object>;
        Assert.That(nested, Is.Not.Null);
        Assert.That(nested["escaped"], Is.EqualTo("Line\nBreak"));
        Assert.That(nested["unicode"], Is.EqualTo("\u263a"));
    }

    [Test]
    public void Json_Deserialize_ReturnsNull_ForNullOrInvalidJson()
    {
        Assert.That(Json.Deserialize(null), Is.Null);
        Assert.That(Json.Deserialize("{invalid json"), Is.Null);
    }

    [Test]
    public void Json_Serialize_ProducesCompactJson_ForCollectionsAndObjects()
    {
        var payload = new Dictionary<string, object>
        {
            ["text"] = "Hello\nWorld",
            ["number"] = 2.5f,
            ["items"] = new ArrayList { 1, true, null },
            ["object"] = new SerializablePayload { Name = "Bus", Count = 2 }
        };

        var serialized = Json.Serialize(payload);

        Assert.That(serialized, Does.Contain("\"text\":\"Hello\\nWorld\""));
        Assert.That(serialized, Does.Contain("\"number\":2.5"));
        Assert.That(serialized, Does.Contain("\"items\":[1,true,null]"));
        Assert.That(serialized, Does.Contain("\"object\":{\"Name\":\"Bus\",\"Count\":2}"));
    }

    [Test]
    public void Json_Serialize_PrettyFormatsWithCustomIndent_AndHandlesEmptyCollections()
    {
        var payload = new Dictionary<string, object>
        {
            ["emptyArray"] = new ArrayList(),
            ["emptyObject"] = new Dictionary<string, object>(),
            ["value"] = "x"
        };

        var serialized = Json.Serialize(payload, true, "    ");

        Assert.That(serialized, Does.Contain("\n    \"emptyArray\": []"));
        Assert.That(serialized, Does.Contain("\n    \"emptyObject\": {}"));
        Assert.That(serialized, Does.Contain("\n    \"value\": \"x\""));
    }

    [Test]
    public void UITheme_Helpers_ReturnExpectedColorsAndFontFallback()
    {
        var alphaColor = UITheme.WithAlpha(UITheme.Accent, 0.25f);
        var parsed = UITheme.HEX("#FF9159");

        Assert.That(alphaColor.a, Is.EqualTo(0.25f).Within(0.001f));
        Assert.That(parsed, Is.EqualTo(UITheme.Accent));
        Assert.That(UITheme.GetContinentColor("Kenya"), Is.EqualTo(UITheme.Africa));
        Assert.That(UITheme.GetContinentColor("Japan"), Is.EqualTo(UITheme.Asia));
        Assert.That(UITheme.GetContinentColor("Unknown"), Is.EqualTo(UITheme.Accent));
        Assert.That(UITheme.GetFont(UITheme.FontWeight.Bold), Is.Null);
    }

    [Test]
    [TestCase(0, WeatherState.Clear)]
    [TestCase(2, WeatherState.PartlyCloudy)]
    [TestCase(3, WeatherState.Overcast)]
    [TestCase(45, WeatherState.Fog)]
    [TestCase(53, WeatherState.Drizzle)]
    [TestCase(62, WeatherState.LightRain)]
    [TestCase(65, WeatherState.HeavyRain)]
    [TestCase(73, WeatherState.Snow)]
    [TestCase(81, WeatherState.LightRain)]
    [TestCase(96, WeatherState.Thunderstorm)]
    [TestCase(999, WeatherState.Clear)]
    public void WeatherSystem_WmoCodeMapping_ReturnsExpectedState(int code, WeatherState expected)
    {
        // The mapping is public and static now: it has no instance state, and the
        // weather-cycle rules need to call it without a live scene component.
        var result = WeatherSystem.StateForWmoCode(code);

        Assert.That(result, Is.EqualTo(expected));
    }

    [Test]
    [TestCase(WeatherState.Clear, 0f)]
    [TestCase(WeatherState.PartlyCloudy, 0.2f)]
    [TestCase(WeatherState.Overcast, 0.4f)]
    [TestCase(WeatherState.Fog, 0.7f)]
    [TestCase(WeatherState.Drizzle, 0.3f)]
    [TestCase(WeatherState.LightRain, 0.5f)]
    [TestCase(WeatherState.HeavyRain, 0.85f)]
    [TestCase(WeatherState.Thunderstorm, 1f)]
    [TestCase(WeatherState.Snow, 0.6f)]
    [TestCase(WeatherState.Blizzard, 1f)]
    public void WeatherSystem_IntensityMapping_ReturnsExpectedValues(WeatherState state, float expected)
    {
        var weatherSystem = CreateComponent<WeatherSystem>("WeatherSystem");

        var result = (float)InvokePrivateMethodWithResult(weatherSystem, "GetIntensityForState", state);

        Assert.That(result, Is.EqualTo(expected).Within(0.001f));
    }

    [Test]
    public void WeatherSystem_ApplyWeather_UpdatesCurrentStateFields()
    {
        var weatherSystem = CreateComponent<WeatherSystem>("WeatherSystem");

        weatherSystem.ApplyWeather(WeatherState.HeavyRain, 0.85f, 14f);

        Assert.That(weatherSystem.currentWeather, Is.EqualTo(WeatherState.HeavyRain));
        Assert.That(weatherSystem.weatherIntensity, Is.EqualTo(0.85f));
        Assert.That(weatherSystem.temperature, Is.EqualTo(14f));
    }

    [Test]
    public void WeatherSystem_ApplySimulatedWeather_FallsBackToClear_WhenCityMissing()
    {
        var weatherSystem = CreateComponent<WeatherSystem>("WeatherSystem");
        SetPrivateField(weatherSystem, "activeCity", null);

        InvokePrivateMethod(weatherSystem, "ApplySimulatedWeather");

        Assert.That(weatherSystem.currentWeather, Is.EqualTo(WeatherState.Clear));
        Assert.That(weatherSystem.weatherIntensity, Is.EqualTo(0f));
        Assert.That(weatherSystem.temperature, Is.EqualTo(20f));
    }

    [Test]
    [TestCase(ClimateZone.Desert, false, false, false)]
    [TestCase(ClimateZone.Temperate, false, true, false)]
    [TestCase(ClimateZone.Tropical, true, false, false)]
    [TestCase(ClimateZone.Tropical, false, false, false)]
    [TestCase(ClimateZone.Subtropical, true, false, true)]
    public void WeatherSystem_SimulateWeatherForCity_ReturnsOnlyAllowedStatesForItsClimateRules(
        ClimateZone climateZone,
        bool rainySeason,
        bool snowSeason,
        bool hasMonsoon)
    {
        var weatherSystem = CreateComponent<WeatherSystem>("WeatherSystem");
        var city = ScriptableObject.CreateInstance<CityDefinition>();
        city.climateZone = climateZone;
        city.hasMonsoon = hasMonsoon;
        int currentMonth = System.DateTime.Now.Month;
        int otherMonth = currentMonth == 12 ? 1 : currentMonth + 1;
        city.rainySeasonMonths = rainySeason ? new[] { currentMonth } : new[] { otherMonth };
        city.snowSeasonMonths = snowSeason ? new[] { currentMonth } : new[] { otherMonth };

        var result = (WeatherState)InvokePrivateMethodWithResult(weatherSystem, "SimulateWeatherForCity", city);

        switch (climateZone)
        {
            case ClimateZone.Desert:
                Assert.That(
                    result == WeatherState.LightRain ||
                    result == WeatherState.Fog ||
                    result == WeatherState.PartlyCloudy ||
                    result == WeatherState.Windy ||
                    result == WeatherState.Clear,
                    Is.True);
                break;

            case ClimateZone.Temperate:
                Assert.That(
                    result == WeatherState.Snow ||
                    result == WeatherState.Overcast ||
                    result == WeatherState.LightRain ||
                    result == WeatherState.Clear,
                    Is.True);
                break;

            case ClimateZone.Tropical:
                if (rainySeason)
                {
                    Assert.That(
                        result == WeatherState.HeavyRain ||
                        result == WeatherState.LightRain ||
                        result == WeatherState.Overcast ||
                        result == WeatherState.PartlyCloudy,
                        Is.True);
                }
                else
                {
                    Assert.That(
                        result == WeatherState.LightRain ||
                        result == WeatherState.PartlyCloudy ||
                        result == WeatherState.Windy ||
                        result == WeatherState.Clear,
                        Is.True);
                    Assert.That(result, Is.Not.EqualTo(WeatherState.HeavyRain));
                }
                break;

            case ClimateZone.Subtropical:
                Assert.That(
                    result == WeatherState.HeavyRain ||
                    result == WeatherState.Thunderstorm ||
                    result == WeatherState.Overcast,
                    Is.True);
                break;
        }
    }

    [Test]
    public void WeatherSystem_ParseAndApplyWeather_DowngradesSnow_WhenCityOutOfSeason()
    {
        var weatherSystem = CreateComponent<WeatherSystem>("WeatherSystem");
        var city = ScriptableObject.CreateInstance<CityDefinition>();
        int currentMonth = System.DateTime.Now.Month;
        int otherMonth = currentMonth == 12 ? 1 : currentMonth + 1;
        city.snowSeasonMonths = new[] { otherMonth };
        SetPrivateField(weatherSystem, "activeCity", city);

        InvokePrivateMethod(weatherSystem, "ParseAndApplyWeather", "{\"weathercode\":73,\"temperature_2m\":5}");

        Assert.That(weatherSystem.currentWeather, Is.EqualTo(WeatherState.HeavyRain));
        Assert.That(weatherSystem.temperature, Is.EqualTo(5f).Within(0.001f));
        Assert.That(weatherSystem.weatherIntensity, Is.EqualTo(0.85f).Within(0.001f));
    }

    [Test]
    public void WeatherSystem_ParseAndApplyWeather_KeepsSnow_WhenCityInSeason()
    {
        var weatherSystem = CreateComponent<WeatherSystem>("WeatherSystem");
        var city = ScriptableObject.CreateInstance<CityDefinition>();
        int currentMonth = System.DateTime.Now.Month;
        city.snowSeasonMonths = new[] { currentMonth };
        SetPrivateField(weatherSystem, "activeCity", city);

        InvokePrivateMethod(weatherSystem, "ParseAndApplyWeather", "{\"weathercode\":73,\"temperature_2m\":-2.5}");

        Assert.That(weatherSystem.currentWeather, Is.EqualTo(WeatherState.Snow));
        Assert.That(weatherSystem.temperature, Is.EqualTo(-2.5f).Within(0.001f));
        Assert.That(weatherSystem.weatherIntensity, Is.EqualTo(0.6f).Within(0.001f));
    }

    [Test]
    public void WeatherSystem_ExtractHelpers_ParseNumbersAndFallbackToZero()
    {
        var weatherSystem = CreateComponent<WeatherSystem>("WeatherSystem");
        const string json = "{\"weathercode\":-45,\"temperature_2m\":23.75}";

        var parsedInt = (int)InvokePrivateMethodWithResult(weatherSystem, "ExtractInt", json, "weathercode");
        var parsedFloat = (float)InvokePrivateMethodWithResult(weatherSystem, "ExtractFloat", json, "temperature_2m");
        var missingInt = (int)InvokePrivateMethodWithResult(weatherSystem, "ExtractInt", json, "missing");
        var missingFloat = (float)InvokePrivateMethodWithResult(weatherSystem, "ExtractFloat", json, "missing");

        Assert.That(parsedInt, Is.EqualTo(-45));
        Assert.That(parsedFloat, Is.EqualTo(23.75f).Within(0.001f));
        Assert.That(missingInt, Is.EqualTo(0));
        Assert.That(missingFloat, Is.EqualTo(0f));
    }

    [Test]
    [TestCase(WeatherState.Drizzle, true, false)]
    [TestCase(WeatherState.LightRain, true, false)]
    [TestCase(WeatherState.HeavyRain, true, false)]
    [TestCase(WeatherState.Thunderstorm, true, false)]
    [TestCase(WeatherState.Snow, false, true)]
    [TestCase(WeatherState.Blizzard, false, true)]
    [TestCase(WeatherState.Clear, false, false)]
    public void WeatherSystem_PrecipitationFlags_MatchCurrentWeather(WeatherState state, bool isRaining, bool isSnowing)
    {
        var weatherSystem = CreateComponent<WeatherSystem>("WeatherSystem");
        weatherSystem.currentWeather = state;

        Assert.That(weatherSystem.IsRaining(), Is.EqualTo(isRaining));
        Assert.That(weatherSystem.IsSnowing(), Is.EqualTo(isSnowing));
    }

    [Test]
    [TestCase(WeatherState.LightRain, 0.85f)]
    [TestCase(WeatherState.HeavyRain, 0.70f)]
    [TestCase(WeatherState.Thunderstorm, 0.65f)]
    [TestCase(WeatherState.Snow, 0.50f)]
    [TestCase(WeatherState.Blizzard, 0.35f)]
    [TestCase(WeatherState.Fog, 0.90f)]
    [TestCase(WeatherState.Clear, 1.0f)]
    public void WeatherSystem_GetRoadGripMultiplier_ReturnsExpectedValues(WeatherState state, float expectedGrip)
    {
        var weatherSystem = CreateComponent<WeatherSystem>("WeatherSystem");
        weatherSystem.currentWeather = state;

        Assert.That(weatherSystem.GetRoadGripMultiplier(), Is.EqualTo(expectedGrip).Within(0.001f));
    }

    [Test]
    public void WeatherSystem_CurrentCompositeWeatherLabel_AppendsNight_WhenTimeOfDayReportsNight()
    {
        var weatherSystem = CreateComponent<WeatherSystem>("WeatherSystem");
        var timeOfDaySystem = CreateComponent<TimeOfDaySystem>("TimeOfDaySystem");
        SetSingleton(timeOfDaySystem);
        weatherSystem.currentWeather = WeatherState.Fog;
        typeof(TimeOfDaySystem)
            .GetField("<IsNight>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.SetValue(timeOfDaySystem, true);

        Assert.That(weatherSystem.CurrentCompositeWeatherLabel, Is.EqualTo("Fog Night"));
    }

    [Test]
    public void RainController_SetRain_LightRain_UpdatesAudioWetnessAndWipers()
    {
        var controller = CreateComponent<RainController>("RainController");
        controller.rainParticles = CreateParticleSystem("RainParticles");
        controller.rainAudio = controller.gameObject.AddComponent<AudioSource>();
        controller.lightRainClip = AudioClip.Create("light", 4410, 1, 44100, false);
        controller.roadMaterial = new Material(BuiltInShaders.Lit);
        controller.windscreenWipers = new GameObject("Wipers");

        controller.SetRain(WeatherState.LightRain, 0.5f);

        Assert.That(controller.rainAudio.clip, Is.SameAs(controller.lightRainClip));
        Assert.That(controller.rainAudio.volume, Is.EqualTo(0.3f).Within(0.001f));
        Assert.That(controller.rainAudio.loop, Is.True);
        Assert.That(GetPrivateField<float>(controller, "currentWetness"), Is.EqualTo(0.3f).Within(0.001f));
        Assert.That(controller.windscreenWipers.activeSelf, Is.True);
    }

    [Test]
    public void RainController_SetRain_Thunderstorm_UsesFallbackParticlesAndMaxWetness()
    {
        var controller = CreateComponent<RainController>("RainController");
        controller.rainParticles = CreateParticleSystem("FallbackRainParticles");
        controller.rainAudio = controller.gameObject.AddComponent<AudioSource>();
        controller.heavyRainClip = AudioClip.Create("heavy", 4410, 1, 44100, false);
        controller.roadMaterial = new Material(BuiltInShaders.Lit);
        controller.windscreenWipers = new GameObject("Wipers");

        controller.SetRain(WeatherState.Thunderstorm, 0.2f);

        Assert.That(controller.rainAudio.clip, Is.SameAs(controller.heavyRainClip));
        Assert.That(controller.rainAudio.volume, Is.EqualTo(1f).Within(0.001f));
        Assert.That(GetPrivateField<float>(controller, "currentWetness"), Is.EqualTo(1f).Within(0.001f));
        Assert.That(controller.windscreenWipers.activeSelf, Is.True);

        var emission = controller.rainParticles.emission;
        Assert.That(emission.rateOverTime.constant, Is.EqualTo(500f).Within(0.001f));
    }

    [Test]
    public void RainController_SetRain_Clear_DisablesWipersAndStopsAudio()
    {
        var controller = CreateComponent<RainController>("RainController");
        controller.rainAudio = controller.gameObject.AddComponent<AudioSource>();
        controller.lightRainClip = AudioClip.Create("light", 4410, 1, 44100, false);
        controller.roadMaterial = new Material(BuiltInShaders.Lit);
        controller.windscreenWipers = new GameObject("Wipers");

        controller.SetRain(WeatherState.LightRain, 0.5f);
        controller.SetRain(WeatherState.Clear, 0f);

        Assert.That(controller.rainAudio.isPlaying, Is.False);
        Assert.That(controller.windscreenWipers.activeSelf, Is.False);
    }

    [Test]
    public void SnowController_SetSnow_Blizzard_AccumulatesSnowAndSetsAudio()
    {
        var controller = CreateComponent<SnowController>("SnowController");
        controller.snowParticles = CreateParticleSystem("SnowParticles");
        controller.snowAudio = controller.gameObject.AddComponent<AudioSource>();
        controller.snowWindClip = AudioClip.Create("snow", 4410, 1, 44100, false);
        controller.groundMaterial = new Material(BuiltInShaders.Lit);

        controller.SetSnow(WeatherState.Blizzard, 0.4f);

        Assert.That(controller.snowAudio.clip, Is.SameAs(controller.snowWindClip));
        Assert.That(controller.snowAudio.volume, Is.EqualTo(1f).Within(0.001f));
        Assert.That(GetPrivateField<float>(controller, "currentSnowAccumulation"), Is.EqualTo(0.1f).Within(0.001f));

        var emission = controller.snowParticles.emission;
        Assert.That(emission.rateOverTime.constant, Is.EqualTo(300f).Within(0.001f));
    }

    [Test]
    public void SnowController_SetSnow_Clear_StopsAudio()
    {
        var controller = CreateComponent<SnowController>("SnowController");
        controller.snowAudio = controller.gameObject.AddComponent<AudioSource>();
        controller.snowWindClip = AudioClip.Create("snow", 4410, 1, 44100, false);
        controller.groundMaterial = new Material(BuiltInShaders.Lit);

        controller.SetSnow(WeatherState.Snow, 0.5f);
        controller.SetSnow(WeatherState.Clear, 0f);

        Assert.That(controller.snowAudio.isPlaying, Is.False);
    }

    [Test]
    public void FogController_SetFog_FogState_ConfiguresLinearFogTargets()
    {
        var controller = CreateComponent<FogController>("FogController");

        controller.SetFog(WeatherState.Fog, 0.5f);

        Assert.That(RenderSettings.fog, Is.True);
        Assert.That(RenderSettings.fogMode, Is.EqualTo(FogMode.Linear));
        Assert.That(GetPrivateField<float>(controller, "targetFogStart"), Is.EqualTo(8f).Within(0.001f));
        Assert.That(GetPrivateField<float>(controller, "targetFogEnd"), Is.EqualTo(80f).Within(0.001f));
        Assert.That(GetPrivateField<bool>(controller, "fogActive"), Is.True);
    }

    [Test]
    public void FogController_SetFog_Clear_SetsTargetsBackToClearValues()
    {
        var controller = CreateComponent<FogController>("FogController");

        controller.SetFog(WeatherState.Fog, 1f);
        controller.SetFog(WeatherState.Clear, 0f);

        Assert.That(GetPrivateField<float>(controller, "targetFogStart"), Is.EqualTo(controller.clearFogStart).Within(0.001f));
        Assert.That(GetPrivateField<float>(controller, "targetFogEnd"), Is.EqualTo(controller.clearFogEnd).Within(0.001f));
        Assert.That(GetPrivateField<Color>(controller, "targetFogColor"), Is.EqualTo(controller.clearFogColor));
    }

    [Test]
    public void SkyController_SetSky_Blizzard_UpdatesPrivateTargets()
    {
        var controller = CreateComponent<SkyController>("SkyController");

        controller.SetSky(WeatherState.Blizzard, 0.7f, -5f);

        Assert.That(GetPrivateField<float>(controller, "targetSunIntensity"), Is.EqualTo(controller.blizzardIntensity).Within(0.001f));
        Assert.That(GetPrivateField<float>(controller, "targetAmbientIntensity"), Is.EqualTo(controller.thunderAmbientIntensity).Within(0.001f));
        Assert.That(GetPrivateField<Color>(controller, "targetSkyColor"), Is.EqualTo(Color.Lerp(controller.snowSkyColor, controller.rainSkyColor, 0.5f)));
    }

    [Test]
    public void TimeOfDaySystem_ApplyTimeOfDayImmediate_ActivatesNightLightsAndObjects_AfterSunset()
    {
        var system = CreateComponent<TimeOfDaySystem>("TimeOfDaySystem");
        SetSingleton(system);
        var streetLight = CreateComponent<Light>("StreetLight");
        var headLight = CreateComponent<Light>("HeadLight");
        var interiorLight = CreateComponent<Light>("InteriorLight");
        var streetObject = new GameObject("StreetLampRoot");
        var busObject = new GameObject("HeadLampRoot");

        streetObject.SetActive(false);
        busObject.SetActive(false);
        system.streetLights = new[] { streetLight };
        system.busHeadLights = new[] { headLight };
        system.busInteriorLights = new[] { interiorLight };
        system.streetLightObjects = new[] { streetObject };
        system.busHeadLightObjects = new[] { busObject };
        system.currentTimeMinutes = system.sunsetMinutes + 30f;

        InvokePrivateMethod(system, "ApplyTimeOfDayImmediate");

        Assert.That(system.IsNight, Is.True);
        Assert.That(streetLight.enabled, Is.True);
        Assert.That(headLight.enabled, Is.True);
        Assert.That(interiorLight.enabled, Is.True);
        Assert.That(streetObject.activeSelf, Is.True);
        Assert.That(busObject.activeSelf, Is.True);
    }

    [Test]
    public void SkyController_SetSky_Clear_UsesClearTargets()
    {
        var controller = CreateComponent<SkyController>("SkyController");

        controller.SetSky(WeatherState.Clear, 0f, 20f);

        Assert.That(GetPrivateField<float>(controller, "targetSunIntensity"), Is.EqualTo(controller.clearSunIntensity).Within(0.001f));
        Assert.That(GetPrivateField<float>(controller, "targetAmbientIntensity"), Is.EqualTo(controller.clearAmbientIntensity).Within(0.001f));
        Assert.That(GetPrivateField<Color>(controller, "targetSkyColor"), Is.EqualTo(controller.clearSkyColor));
    }

    [Test]
    public void BusFleetManager_DefaultFleet_IncludesFiveTypes_AndStartsWithAnOwnedDrivableBusSelected()
    {
        var gameState = CreateComponent<GameState>("GameState");
        SetSingleton(gameState);

        var xpSystem = CreateComponent<XPSystem>("XPSystem");
        SetSingleton(xpSystem);
        xpSystem.EnsureInitialized();

        var fleetManager = CreateComponent<BusFleetManager>("BusFleetManager");
        SetSingleton(fleetManager);
        fleetManager.EnsureInitialized();

        var specs = fleetManager.GetAllBusSpecs();

        Assert.That(specs.Count, Is.GreaterThanOrEqualTo(5));

        // The built-in balanced fleet must survive model imports, and the default
        // selection must be an owned, drivable entry. Model-backed specs sort
        // ahead of the placeholder standard bus on purpose (see GetFirstOwnedBus),
        // so the first entry is not necessarily the "Standard Single-Decker".
        bool hasStandard = false;
        for (int i = 0; i < specs.Count; i++)
            if (specs[i] != null && specs[i].displayName != null &&
                specs[i].displayName.Contains("Single-Decker"))
                hasStandard = true;

        Assert.That(hasStandard, Is.True, "the built-in standard bus must stay in the fleet");
        Assert.That(fleetManager.IsBusOwned(specs[0]), Is.True);
        Assert.That(fleetManager.GetSelectedBusSpec(), Is.EqualTo(specs[0]));
        Assert.That(gameState.vehicleState.activeBusId, Is.EqualTo(specs[0].busId));
    }

    [Test]
    public void BusFleetManager_UnlocksElectricBus_ByRank_AndPersistsSelectionIntoGameState()
    {
        var gameState = CreateComponent<GameState>("GameState");
        SetSingleton(gameState);

        var xpSystem = CreateComponent<XPSystem>("XPSystem");
        SetSingleton(xpSystem);
        xpSystem.EnsureInitialized();
        xpSystem.AwardXP(4000, "Fleet Progress");

        var fleetManager = CreateComponent<BusFleetManager>("BusFleetManager");
        SetSingleton(fleetManager);
        fleetManager.EnsureInitialized();

        BusSpec electricSpec = null;
        var specs = fleetManager.GetAllBusSpecs();
        for (int i = 0; i < specs.Count; i++)
        {
            if (specs[i] != null && specs[i].IsElectric)
            {
                electricSpec = specs[i];
                break;
            }
        }

        Assert.That(electricSpec, Is.Not.Null);
        Assert.That(fleetManager.IsBusOwned(electricSpec), Is.True);
        Assert.That(fleetManager.TrySelectBus(electricSpec), Is.True);
        Assert.That(gameState.vehicleState.activeBusId, Is.EqualTo(electricSpec.busId));
        Assert.That(gameState.vehicleState.isElectricBus, Is.True);
        Assert.That(gameState.vehicleState.energyUnitLabel, Is.EqualTo("kWh"));
    }

    [Test]
    public void XPSystem_DefaultDefinitions_CoverTenRanks_AndExposeThresholds()
    {
        var xpSystem = CreateComponent<XPSystem>("XPSystem");
        SetSingleton(xpSystem);
        xpSystem.EnsureInitialized();

        Assert.That(xpSystem.RankDefinitions.Count, Is.EqualTo(10));
        Assert.That(xpSystem.GetRankDefinition(1).requiredTotalXP, Is.EqualTo(0));
        Assert.That(xpSystem.GetRankDefinition(10).requiredTotalXP, Is.EqualTo(18000));
    }

    [Test]
    public void UnlockManager_GetRoutesForCity_AddsGrandTour_AfterAllBaseRoutesAreCompleted()
    {
        var xpSystem = CreateComponent<XPSystem>("XPSystem");
        SetSingleton(xpSystem);
        xpSystem.EnsureInitialized();
        xpSystem.AwardXP(20000, "Test");

        var cityManager = CreateComponent<CityManager>("CityManager");
        SetSingleton(cityManager);

        var city = ScriptableObject.CreateInstance<CityDefinition>();
        city.cityName = "Nairobi";
        city.cityCode = "NBO";

        var routeA = ScriptableObject.CreateInstance<BusRoute>();
        routeA.routeNumber = "12";
        routeA.routeName = "CBD Loop";
        routeA.stops = new[] { new BusStopData { stopName = "A" }, new BusStopData { stopName = "B" } };

        var routeB = ScriptableObject.CreateInstance<BusRoute>();
        routeB.routeNumber = "24";
        routeB.routeName = "Museum Link";
        routeB.stops = new[] { new BusStopData { stopName = "C" }, new BusStopData { stopName = "D" } };

        city.availableRoutes = new[] { routeA, routeB };
        cityManager.allCities = new[] { city };

        var unlockManager = CreateComponent<UnlockManager>("UnlockManager");
        SetSingleton(unlockManager);

        unlockManager.RecordRouteCompletion(routeA, city);
        unlockManager.RecordRouteCompletion(routeB, city);

        var routes = unlockManager.GetRoutesForCity(city);

        Assert.That(routes.Count, Is.EqualTo(3));
        Assert.That(routes.Exists(route => route != null && route.isGrandTourRoute), Is.True);
    }

    [Test]
    public void SaveManager_ApplySaveData_RestoresXpBusSelectionAndEconomyState()
    {
        var gameState = CreateComponent<GameState>("GameState");
        SetSingleton(gameState);

        var xpSystem = CreateComponent<XPSystem>("XPSystem");
        SetSingleton(xpSystem);
        xpSystem.EnsureInitialized();

        var unlockManager = CreateComponent<UnlockManager>("UnlockManager");
        SetSingleton(unlockManager);

        var fleetManager = CreateComponent<BusFleetManager>("BusFleetManager");
        SetSingleton(fleetManager);
        fleetManager.EnsureInitialized();

        BusSpec electricSpec = null;
        var specs = fleetManager.GetAllBusSpecs();
        for (int i = 0; i < specs.Count; i++)
        {
            if (specs[i] != null && specs[i].IsElectric)
            {
                electricSpec = specs[i];
                break;
            }
        }

        Assert.That(electricSpec, Is.Not.Null);

        var saveManager = CreateComponent<SaveManager>("SaveManager");
        SetSingleton(saveManager);
        saveManager.EnsureInitialized();

        var saveData = new SaveData
        {
            playerXP = 5400,
            rank = 6,
            unlockedBuses = new[] { specs[0].busId, electricSpec.busId },
            selectedBusId = electricSpec.busId,
            economy = new PlayerEconomyData
            {
                balanceKES = 321000f,
                driverReputationRating = 88f
            },
            vehicleState = new VehiclePersistentState
            {
                activeBusId = electricSpec.busId,
                isElectricBus = true,
                energyUnitLabel = "kWh",
                fuelCapacityLitres = 420f,
                fuelLitres = 300f
            },
            lastMissionSettlement = new MissionSettlementData
            {
                netEarningsKES = 18200f
            }
        };

        saveManager.ApplySaveData(saveData, saveLocalBackup: true, pushCloud: false);

        Assert.That(xpSystem.CurrentRank, Is.EqualTo(6));
        Assert.That(fleetManager.GetSelectedBusSpec(), Is.EqualTo(electricSpec));
        Assert.That(gameState.economy.balanceKES, Is.EqualTo(321000f));
        Assert.That(gameState.vehicleState.isElectricBus, Is.True);
        Assert.That(gameState.lastMissionSettlement.netEarningsKES, Is.EqualTo(18200f));
        Assert.That(PlayerPrefs.GetString(SaveManager.LocalSavePrefsKey, string.Empty), Is.Not.Empty);
    }

    [Test]
    public void SaveManager_RecordMissionResult_AppendsMissionHistory_AndWritesLocalSave()
    {
        var gameState = CreateComponent<GameState>("GameState");
        SetSingleton(gameState);

        var xpSystem = CreateComponent<XPSystem>("XPSystem");
        SetSingleton(xpSystem);
        xpSystem.EnsureInitialized();

        var unlockManager = CreateComponent<UnlockManager>("UnlockManager");
        SetSingleton(unlockManager);

        var fleetManager = CreateComponent<BusFleetManager>("BusFleetManager");
        SetSingleton(fleetManager);
        fleetManager.EnsureInitialized();

        var saveManager = CreateComponent<SaveManager>("SaveManager");
        SetSingleton(saveManager);
        saveManager.EnsureInitialized();

        var city = ScriptableObject.CreateInstance<CityDefinition>();
        city.cityCode = "NBO";
        city.cityName = "Nairobi";

        var route = ScriptableObject.CreateInstance<BusRoute>();
        route.routeNumber = "11";
        route.routeName = "Airport Express";

        var result = new MissionResult
        {
            routeName = route.routeName,
            xpEarned = 320,
            starRating = 4,
            netEarningsKES = 9200,
            totalScore = 86f
        };

        saveManager.RecordMissionResult(result, route, city);

        string payload = PlayerPrefs.GetString(SaveManager.LocalSavePrefsKey, string.Empty);
        Assert.That(payload, Is.Not.Empty);

        var saved = JsonUtility.FromJson<SaveData>(payload);
        Assert.That(saved.missionHistory, Is.Not.Null);
        Assert.That(saved.missionHistory.Length, Is.EqualTo(1));
        Assert.That(saved.missionHistory[0].routeName, Is.EqualTo("Airport Express"));
        Assert.That(saved.missionHistory[0].cityCode, Is.EqualTo("NBO"));
    }

    [Test]
    public void SaveManager_MigratesVersionOnePayloadAndFillsMissingCollections()
    {
        var legacy = new SaveData
        {
            saveVersion = 1,
            playerXP = 125,
            unlockedCities = null,
            activeUpgrades = null,
            selectedCityCode = null,
            economy = null,
            vehicleState = new VehiclePersistentState { axleTyreWearNormalized = null },
            lastMissionSettlement = null
        };

        bool migrated = SaveManager.TryMigrateSaveData(legacy, out bool changed);

        Assert.That(migrated, Is.True);
        Assert.That(changed, Is.True);
        Assert.That(legacy.saveVersion, Is.EqualTo(SaveManager.CurrentSaveVersion));
        Assert.That(legacy.playerXP, Is.EqualTo(125));
        Assert.That(legacy.unlockedCities, Is.Empty);
        Assert.That(legacy.activeUpgrades, Is.Empty);
        Assert.That(legacy.selectedCityCode, Is.Empty);
        Assert.That(legacy.economy, Is.Not.Null);
        Assert.That(legacy.vehicleState.axleTyreWearNormalized, Has.Length.EqualTo(3));
        Assert.That(legacy.lastMissionSettlement, Is.Not.Null);
    }

    [Test]
    public void SaveManager_RejectsFutureSaveVersionWithoutChangingIt()
    {
        var future = new SaveData { saveVersion = SaveManager.CurrentSaveVersion + 1 };

        bool migrated = SaveManager.TryMigrateSaveData(future, out bool changed);

        Assert.That(migrated, Is.False);
        Assert.That(changed, Is.False);
        Assert.That(future.saveVersion, Is.EqualTo(SaveManager.CurrentSaveVersion + 1));
    }

    [Test]
    public void SaveManager_RecoversPreviousJournalSlotWhenNewestSlotIsDamaged()
    {
        var saveManager = CreateComponent<SaveManager>("SaveManager");
        SetSingleton(saveManager);
        var write = typeof(SaveManager).GetMethod("WriteLocalBackup", BindingFlags.Instance | BindingFlags.NonPublic);
        var load = typeof(SaveManager).GetMethod("LoadLocalBackup", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(write, Is.Not.Null);
        Assert.That(load, Is.Not.Null);

        write.Invoke(saveManager, new object[] { new SaveData { playerXP = 110 } });
        write.Invoke(saveManager, new object[] { new SaveData { playerXP = 220 } });

        // The second commit is sequence 2 and occupies slot 0. Damage only its
        // checksum; the intact sequence 1 in slot 1 must remain loadable.
        PlayerPrefs.SetString(SaveManager.LocalSaveSlot0PrefsKey,
            "{\"formatVersion\":1,\"sequence\":2,\"checksum\":\"damaged\",\"payload\":\"{}\"}");
        PlayerPrefs.SetString(SaveManager.LocalSavePrefsKey, string.Empty);

        var recovered = load.Invoke(saveManager, null) as SaveData;

        Assert.That(recovered, Is.Not.Null);
        Assert.That(recovered.playerXP, Is.EqualTo(110));
    }

    [Test]
    public void BusController_InfersWheelRolesFromNamesAndAxlePositions()
    {
        var bus = new GameObject("WheelFallbackBus");
        CreateWheel(bus.transform, "OuterRight", new Vector3(1f, 0f, -3f));
        CreateWheel(bus.transform, "FrontLeft", new Vector3(-1f, 0f, 3f));
        CreateWheel(bus.transform, "MiddleRight", new Vector3(1f, 0f, -1f));
        CreateWheel(bus.transform, "OuterLeft", new Vector3(-1f, 0f, -3f));
        CreateWheel(bus.transform, "FrontRight", new Vector3(1f, 0f, 3f));
        CreateWheel(bus.transform, "MiddleLeft", new Vector3(-1f, 0f, -1f));

        BusController controller = bus.AddComponent<BusController>();
        typeof(BusController).GetMethod("RepairWheelReferences", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(controller, null);

        Assert.That(controller.steerWheels, Has.Length.EqualTo(2));
        Assert.That(controller.steerWheels, Has.All.Matches<WheelCollider>(w => w.transform.localPosition.z > 0f));
        Assert.That(controller.driveWheels, Has.Length.EqualTo(4));
        Assert.That(controller.driveWheels, Has.All.Matches<WheelCollider>(w => w.transform.localPosition.z < 0f));
        Assert.That(controller.rearWheels, Has.Length.EqualTo(4));
        Assert.That(controller.allWheels[0].transform.localPosition.z, Is.GreaterThan(0f));
        Assert.That(controller.allWheels[1].transform.localPosition.z, Is.GreaterThan(0f));
    }

    static WheelCollider CreateWheel(Transform parent, string name, Vector3 localPosition)
    {
        var wheel = new GameObject(name);
        wheel.transform.SetParent(parent, false);
        wheel.transform.localPosition = localPosition;
        return wheel.AddComponent<WheelCollider>();
    }

    private static T CreateComponent<T>(string name) where T : Component
    {
        var gameObject = new GameObject(name);
        return gameObject.AddComponent<T>();
    }

    private static AIRoadGraph CreateLinearAirRoadGraph()
    {
        var graph = CreateComponent<AIRoadGraph>("AIRoadGraph");
        graph.nodes = new AIRoadGraph.RoadNode[4];

        for (int i = 0; i < graph.nodes.Length; i++)
        {
            var point = new GameObject($"Node_{i}").transform;
            point.position = new Vector3(i * 10f, 0f, 0f);

            graph.nodes[i] = new AIRoadGraph.RoadNode
            {
                id = $"N{i}",
                point = point,
                laneCount = 2,
                laneWidth = 3.3f,
                speedLimitKmh = 40f,
                nextNodeIndices = i < graph.nodes.Length - 1 ? new[] { i + 1 } : new[] { i - 1 }
            };
        }

        return graph;
    }

    /// <summary>A four-node street with a directed edge in both directions between
    /// every pair, the shape that used to make traffic U-turn at every node.</summary>
    private static AIRoadGraph CreateTwoWayAirRoadGraph()
    {
        var graph = CreateComponent<AIRoadGraph>("TwoWayAIRoadGraph");
        graph.nodes = new AIRoadGraph.RoadNode[4];

        for (int i = 0; i < graph.nodes.Length; i++)
        {
            var point = new GameObject($"TwoWayNode_{i}").transform;
            point.position = new Vector3(i * 12f, 0f, 0f);

            var next = new System.Collections.Generic.List<int>(2);
            if (i > 0) next.Add(i - 1);
            if (i < graph.nodes.Length - 1) next.Add(i + 1);

            graph.nodes[i] = new AIRoadGraph.RoadNode
            {
                id = $"T{i}",
                point = point,
                laneCount = 1,
                laneWidth = 3.1f,
                speedLimitKmh = 40f,
                nextNodeIndices = next.ToArray(),
                outgoingLaneCounts = next.Count == 2 ? new[] { 1, 1 } : new[] { 1 },
                outgoingLaneWidths = next.Count == 2 ? new[] { 3.1f, 3.1f } : new[] { 3.1f },
                outgoingOneWays = next.Count == 2 ? new[] { false, false } : new[] { false }
            };
        }

        return graph;
    }

    private static ParticleSystem CreateParticleSystem(string name)
    {
        var gameObject = new GameObject(name);
        return gameObject.AddComponent<ParticleSystem>();
    }

    private static Renderer CreateRenderer(string name)
    {
        var gameObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
        gameObject.name = name;
        return gameObject.GetComponent<Renderer>();
    }

    private static void InvokePrivateMethod(object target, string methodName)
    {
        var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(method, Is.Not.Null, $"Expected private method '{methodName}' to exist.");
        method.Invoke(target, null);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(method, Is.Not.Null, $"Expected private method '{methodName}' to exist.");
        method.Invoke(target, args);
    }

    private static object InvokePrivateMethodWithResult(object target, string methodName, params object[] args)
    {
        var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(method, Is.Not.Null, $"Expected private method '{methodName}' to exist.");
        return method.Invoke(target, args);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null, $"Expected private field '{fieldName}' to exist.");
        field.SetValue(target, value);
    }

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null, $"Expected private field '{fieldName}' to exist.");
        return (T)field.GetValue(target);
    }

    private static void SetSingleton<T>(T instance) where T : MonoBehaviour
    {
        var field = typeof(T).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null, $"Expected singleton backing field for '{typeof(T).Name}' to exist.");
        field.SetValue(null, instance);
    }

    private static void ResetSingleton<T>() where T : MonoBehaviour
    {
        var field = typeof(T).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        field?.SetValue(null, null);
    }

    private static void AssertColorApproximately(Color actual, Color expected, float tolerance = 0.001f)
    {
        Assert.That(actual.r, Is.EqualTo(expected.r).Within(tolerance));
        Assert.That(actual.g, Is.EqualTo(expected.g).Within(tolerance));
        Assert.That(actual.b, Is.EqualTo(expected.b).Within(tolerance));
        Assert.That(actual.a, Is.EqualTo(expected.a).Within(tolerance));
    }

    private class SerializablePayload
    {
        public string Name;
        public int Count { get; set; }
    }
}
