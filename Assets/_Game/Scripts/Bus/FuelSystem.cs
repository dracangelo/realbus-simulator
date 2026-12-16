using UnityEngine;

public class FuelSystem : MonoBehaviour
{
    public const float DefaultTankCapacityLitres = 300f;
    public const float FuelWarningPercent = 20f;
    public const float CriticalWarningPercent = 5f;

    [Tooltip("Extra load from auxiliaries such as the A/C compressor (1 = none).")]
    public float auxiliaryLoadFactor = 1f;

    [Header("References")]
    public BusController busController;
    public PassengerManager passengerManager;
    public FreeDriveSession freeDriveSession;

    [Header("Consumption")]
    public float cityBaseLPer100Km = 35f;
    public float motorwayBaseLPer100Km = 28f;
    public float motorwaySpeedThresholdKmh = 62f;
    public float optimalCruiseRpm = 1350f;
    [Tooltip("Burn with the engine idling, per hour: a 12 m diesel city bus idles at about 2.5 L/h. Auxiliaries (A/C) add to it.")]
    public float idlePerHour = DieselIdleLitresPerHour;

    public const float DieselIdleLitresPerHour = 2.6f;
    /// <summary>An electric bus has no idle burn; this is the draw of its lights, doors and controls, kWh per hour.</summary>
    public const float ElectricAuxiliaryKwhPerHour = 1.8f;

    [Header("Economy")]
    public float dieselPricePerLitreKES = 180f;
    public float tankCapacityLitres = DefaultTankCapacityLitres;
    public string energyUnitLabel = "L";

    [Header("Runtime")]
    [SerializeField] float currentFuelLitres = DefaultTankCapacityLitres;
    [SerializeField] float lastConsumptionLPer100Km = 0f;

    public float TotalConsumedLitres { get; private set; }
    public float CurrentFuelLitres => currentFuelLitres;
    public float CurrentFuelPercent => Mathf.Clamp01(currentFuelLitres / Mathf.Max(1f, tankCapacityLitres)) * 100f;
    public float LastConsumptionLPer100Km => lastConsumptionLPer100Km;
    public bool IsWarningActive => CurrentFuelPercent <= FuelWarningPercent;
    public bool IsCriticalActive => CurrentFuelPercent <= CriticalWarningPercent;

    void Awake()
    {
        if (busController == null)
            busController = GetComponent<BusController>() ?? FindAnyObjectByType<BusController>();
        if (passengerManager == null)
            passengerManager = FindAnyObjectByType<PassengerManager>();
        if (freeDriveSession == null)
            freeDriveSession = FindAnyObjectByType<FreeDriveSession>();

        LoadFromGameState();
        SyncSessionFuelDisplay();
    }

    public void ApplyBusSpec(BusSpec spec)
    {
        if (spec == null)
            return;

        float preservedPercent = CurrentFuelPercent / 100f;
        BusUpgradeModifiers modifiers = UpgradeManager.EnsureExists().GetModifiers(spec.busId);
        tankCapacityLitres = Mathf.Max(1f, spec.energyCapacityUnits * modifiers.energyCapacity);
        cityBaseLPer100Km = Mathf.Max(1f, spec.cityConsumptionPer100Km * modifiers.energyConsumption);
        motorwayBaseLPer100Km = Mathf.Max(1f, spec.motorwayConsumptionPer100Km * modifiers.energyConsumption);
        motorwaySpeedThresholdKmh = Mathf.Max(1f, spec.motorwaySpeedThresholdKmh);
        optimalCruiseRpm = Mathf.Max(1f, spec.optimalCruiseRpm);
        dieselPricePerLitreKES = Mathf.Max(0f, spec.unitPriceKES);
        energyUnitLabel = string.IsNullOrWhiteSpace(spec.energyUnitLabel) ? "L" : spec.energyUnitLabel;
        idlePerHour = energyUnitLabel == "L" ? DieselIdleLitresPerHour : ElectricAuxiliaryKwhPerHour;
        currentFuelLitres = Mathf.Clamp(preservedPercent * tankCapacityLitres, 0f, tankCapacityLitres);
        PersistFuelUsage(0f);
        SyncSessionFuelDisplay();
    }

    void FixedUpdate()
    {
        if (!IsDriveActive() || busController == null)
            return;

        busController.FuelDepleted = currentFuelLitres <= 0f;
        if (currentFuelLitres <= 0f)
        {
            SyncSessionFuelDisplay();
            return;
        }
        float distanceKm = Mathf.Max(0f, busController.currentSpeedKmh / 3600f) * Time.fixedDeltaTime;

        float baseLPer100Km = busController.currentSpeedKmh >= motorwaySpeedThresholdKmh
            ? motorwayBaseLPer100Km
            : cityBaseLPer100Km;
        float loadFactor = GetLoadFactor();
        float rpmEfficiencyFactor = GetRpmEfficiencyFactor();
        float roadGradientFactor = GetRoadGradientFactor();
        float auxiliary = Mathf.Max(1f, auxiliaryLoadFactor);
        lastConsumptionLPer100Km = distanceKm > 0f
            ? baseLPer100Km * loadFactor * rpmEfficiencyFactor * roadGradientFactor * auxiliary
            : 0f;
        float fuelUsed = Mathf.Min(currentFuelLitres,
            FuelForStep(distanceKm, lastConsumptionLPer100Km, idlePerHour * auxiliary, Time.fixedDeltaTime));

        TotalConsumedLitres += Mathf.Min(currentFuelLitres, fuelUsed);
        currentFuelLitres = Mathf.Max(0f, currentFuelLitres - fuelUsed);
        busController.FuelDepleted = currentFuelLitres <= 0f;
        PersistFuelUsage(fuelUsed);
        SyncSessionFuelDisplay();

        if (currentFuelLitres <= 0f)
            busController.throttleInput = 0f;
    }

    /// <summary>
    /// Fuel for one step: the distance burn, but never less than the idle burn. A
    /// bus waiting at a stop, crawling in a jam or idling with the A/C on still
    /// uses fuel; at speed the distance burn is far above the idle floor.
    /// </summary>
    public static float FuelForStep(float distanceKm, float litresPer100Km, float idlePerHour, float deltaSeconds)
    {
        float moving = Mathf.Max(0f, litresPer100Km) / 100f * Mathf.Max(0f, distanceKm);
        float idle = Mathf.Max(0f, idlePerHour) * Mathf.Max(0f, deltaSeconds) / 3600f;
        return Mathf.Max(moving, idle);
    }

    public float GetLoadFactor()
    {
        if (passengerManager == null)
            passengerManager = FindAnyObjectByType<PassengerManager>();

        if (passengerManager == null)
            return 1f;

        return RealismRules.LoadFactor(passengerManager.currentPassengers, passengerManager.GetMaxCapacity());
    }

    public float GetBaseConsumptionLPer100Km()
    {
        if (busController == null)
            return cityBaseLPer100Km;

        return busController.currentSpeedKmh >= motorwaySpeedThresholdKmh
            ? motorwayBaseLPer100Km
            : cityBaseLPer100Km;
    }

    public string GetFuelWarningLabel()
    {
        if (IsCriticalActive)
            return "CRITICAL";
        if (IsWarningActive)
            return "LOW";
        return string.Empty;
    }

    public float GetRpmEfficiencyFactor()
    {
        if (busController == null)
            return 1f;

        float rpmDeltaRatio = Mathf.Abs(busController.currentRPM - optimalCruiseRpm) / Mathf.Max(1f, optimalCruiseRpm);
        return Mathf.Clamp(0.92f + (rpmDeltaRatio * 0.38f), 0.88f, 1.35f);
    }

    public float GetRoadGradientFactor()
    {
        // Use the baked road grade (section 3.3 / 3.4) instead of the rough
        // forward-vector approximation, so uphill sections cost more fuel and
        // downhill sections recover some.
        float grade = RoadGradeLookup.GetGradeAtBus();
        float slope = Mathf.Clamp(grade, -0.18f, 0.18f);
        return Mathf.Clamp(1f + (slope * 2.1f), 0.82f, 1.38f);
    }

    public float GetMissingFuelLitres()
    {
        return Mathf.Max(0f, tankCapacityLitres - currentFuelLitres);
    }

    /// <summary>Price of a given amount of fuel at the current unit price.</summary>
    public float PriceForLitres(float litres)
    {
        return Mathf.Max(0f, litres) * Mathf.Max(0f, dieselPricePerLitreKES);
    }

    /// <summary>
    /// Adds fuel without charging for it. Returns the amount actually accepted,
    /// which is less than <paramref name="litres"/> when the tank is nearly full.
    /// Drive-in stations call this every frame with a small amount and deduct the
    /// price themselves, so a part fill never pays for fuel that did not fit.
    /// </summary>
    public float Refuel(float litres)
    {
        float added = Mathf.Min(Mathf.Max(0f, litres), GetMissingFuelLitres());
        if (added <= 0f)
            return 0f;

        currentFuelLitres = Mathf.Min(tankCapacityLitres, currentFuelLitres + added);
        if (busController != null && currentFuelLitres > 0f) busController.FuelDepleted = false;
        PersistFuelUsage(0f);
        SyncSessionFuelDisplay();
        return added;
    }

    public float AutoRefuelAtDepot()
    {
        float litresNeeded = GetMissingFuelLitres();
        if (litresNeeded <= 0.01f)
            return 0f;

        float added = Refuel(litresNeeded);
        float cost = PriceForLitres(added);

        if (GameState.Instance != null)
        {
            GameState.Instance.vehicleState.fuelCapacityLitres = tankCapacityLitres;
            GameState.Instance.vehicleState.fuelLitres = currentFuelLitres;
            GameState.Instance.vehicleState.energyUnitLabel = energyUnitLabel;
            GameState.Instance.vehicleState.isElectricBus = false;
            GameState.Instance.vehicleState.lowFuelWarningTriggered = false;
            GameState.Instance.vehicleState.criticalFuelWarningTriggered = false;
        }

        SyncSessionFuelDisplay();
        return cost;
    }

    void LoadFromGameState()
    {
        if (GameState.Instance == null || GameState.Instance.vehicleState == null)
        {
            currentFuelLitres = tankCapacityLitres;
            if (busController != null) busController.FuelDepleted = false;
            return;
        }

        var state = GameState.Instance.vehicleState;
        tankCapacityLitres = Mathf.Max(1f, state.fuelCapacityLitres);
        currentFuelLitres = Mathf.Clamp(state.fuelLitres, 0f, tankCapacityLitres);
        state.energyUnitLabel = string.IsNullOrWhiteSpace(state.energyUnitLabel) ? "L" : state.energyUnitLabel;
        state.isElectricBus = false;
    }

    void PersistFuelUsage(float fuelUsed)
    {
        if (GameState.Instance == null || GameState.Instance.vehicleState == null)
            return;

        var state = GameState.Instance.vehicleState;
        state.fuelCapacityLitres = tankCapacityLitres;
        state.fuelLitres = currentFuelLitres;
        state.totalFuelConsumedLitres += Mathf.Max(0f, fuelUsed);
        state.energyUnitLabel = energyUnitLabel;
        state.isElectricBus = false;
        state.lowFuelWarningTriggered = CurrentFuelPercent <= FuelWarningPercent;
        state.criticalFuelWarningTriggered = CurrentFuelPercent <= CriticalWarningPercent;
    }

    void SyncSessionFuelDisplay()
    {
        if (freeDriveSession == null)
            freeDriveSession = FindAnyObjectByType<FreeDriveSession>();
        if (freeDriveSession == null)
            return;

        freeDriveSession.fuelCapacityLitres = tankCapacityLitres;
        freeDriveSession.fuelLevel = CurrentFuelPercent;
    }

    bool IsDriveActive()
    {
        if (freeDriveSession != null && freeDriveSession.sessionActive)
            return true;
        if (MissionManager.Instance != null && MissionManager.Instance.routeActive)
            return true;
        return false;
    }
}
