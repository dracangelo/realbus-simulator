using UnityEngine;

public class MaintenanceSystem : MonoBehaviour
{
    [Header("References")]
    public BusController busController;
    public PassengerManager passengerManager;

    [Header("Wear Rates")]
    public float brakeWearPerHeavyBrakeSecond = 0.0001f;
    public float brakeWearPerRetarderSecond = 0.000018f;
    public float tyreWearPerKm = 0.00055f;
    public float tyreSlipWearMultiplier = 0.0004f;
    public float engineHoursPerSecond = 1f / 3600f;

    [Header("Service Costs")]
    public float brakeServiceCostKES = 28000f;
    public float tyreServiceCostPerAxleKES = 22000f;
    public float engineServiceCostPerHourKES = 380f;

    /// <summary>Flat labour fee for a garage service. Parts were already paid
    /// for mission by mission, so the garage only charges for the work.</summary>
    public const float GarageServiceLabourKES = 1500f;

    [Header("Runtime")]
    [SerializeField, Range(0f, 1f)] float brakeWearNormalized = 0.08f;
    [SerializeField] float[] axleTyreWearNormalized = new float[] { 0.06f, 0.08f, 0.08f };
    [SerializeField] float engineHours = 12f;

    // Wear done during the current mission, billed and cleared at settlement.
    float pendingBrakeWear;
    readonly float[] pendingTyreWear = new float[3];
    float pendingEngineHours;
    bool wasMissionActive;

    float[] initialForwardStiffness;
    float[] initialSidewaysStiffness;
    GameState loadedFromState;

    public float BrakeWearNormalized => brakeWearNormalized;
    public float EngineHours => engineHours;
    public float BrakeConditionPercent => (1f - brakeWearNormalized) * 100f;
    public float EngineConditionPercent => Mathf.Clamp01(1f - (engineHours / 250f)) * 100f;
    /// <summary>Axles the bus actually has (2 or 3), from its wheels.</summary>
    public int AxleCount => AxleCountForWheels(WheelCount());

    void Awake()
    {
        if (busController == null)
            busController = GetComponent<BusController>() ?? FindAnyObjectByType<BusController>();
        if (passengerManager == null)
            passengerManager = FindAnyObjectByType<PassengerManager>();

        EnsureAxleArray();
        EnsureStateLoaded();
        CacheWheelBaseFriction();
        ApplyTyreGripPenalty();
        ApplyBrakeWear();
    }

    /// <summary>
    /// Loads persisted wear from the active <see cref="GameState"/> at most once
    /// per GameState instance. Unlike a one-shot load in Awake, this also works
    /// when the state is queried before Awake runs (for example in EditMode
    /// tests) or after the GameState singleton is replaced.
    /// </summary>
    void EnsureStateLoaded()
    {
        GameState state = GameState.Instance;
        if (state == null || state.vehicleState == null || loadedFromState == state)
            return;
        LoadFromGameState();
        loadedFromState = state;
    }

    void FixedUpdate()
    {
        // A new mission starts a fresh bill, so wear from an abandoned run is not carried into it.
        bool missionActive = MissionManager.Instance != null && MissionManager.Instance.routeActive;
        if (missionActive && !wasMissionActive) ClearPendingWear();
        wasMissionActive = missionActive;

        if (!IsDriveActive() || busController == null)
            return;

        float brakeBefore = brakeWearNormalized;
        float tyre0 = axleTyreWearNormalized[0], tyre1 = axleTyreWearNormalized[1], tyre2 = axleTyreWearNormalized[2];
        float hoursBefore = engineHours;

        TrackBrakeWear();
        TrackTyreWear();
        TrackEngineHours();

        // Only mission driving is billed; free drive wears the bus without a charge.
        if (missionActive)
        {
            pendingBrakeWear += brakeWearNormalized - brakeBefore;
            pendingTyreWear[0] += axleTyreWearNormalized[0] - tyre0;
            pendingTyreWear[1] += axleTyreWearNormalized[1] - tyre1;
            pendingTyreWear[2] += axleTyreWearNormalized[2] - tyre2;
            pendingEngineHours += engineHours - hoursBefore;
        }

        ApplyTyreGripPenalty();
        ApplyBrakeWear();
        PersistState();
    }

    /// <summary>Brake torque left by pad wear (1 = new, 0.75 = fully worn).</summary>
    public float BrakeEffectivenessMultiplier => RealismRules.BrakeWearEffectiveness(brakeWearNormalized);

    public float GetAxleWearNormalized(int axleIndex)
    {
        EnsureAxleArray();
        EnsureStateLoaded();
        if (axleIndex < 0 || axleIndex >= axleTyreWearNormalized.Length)
            return 0f;
        return axleTyreWearNormalized[axleIndex];
    }

    public float GetAxleConditionPercent(int axleIndex)
    {
        return (1f - GetAxleWearNormalized(axleIndex)) * 100f;
    }

    public float GetWheelGripMultiplier(int wheelIndex)
    {
        int axleIndex = SlotForWheel(wheelIndex, WheelCount());
        float wear = GetAxleWearNormalized(axleIndex);
        return RealismRules.TyreGrip(wear);
    }

    /// <summary>
    /// Bills the wear done since the last settlement (parts used up on this
    /// mission) and clears the tally. Wear itself stays on the bus until it is
    /// serviced in the garage.
    /// </summary>
    public float ChargeWearSinceLastSettlement()
    {
        float cost = WearCostKES(pendingBrakeWear, pendingTyreWear, pendingEngineHours,
            brakeServiceCostKES, tyreServiceCostPerAxleKES, engineServiceCostPerHourKES);
        ClearPendingWear();
        PersistState();
        return cost;
    }

    void ClearPendingWear()
    {
        pendingBrakeWear = 0f;
        pendingEngineHours = 0f;
        for (int i = 0; i < pendingTyreWear.Length; i++) pendingTyreWear[i] = 0f;
    }

    /// <summary>Test hook: adds wear as if it happened during a mission.</summary>
    public void AddMissionWearForTesting(float brakeWear, float tyreWearPerSlot, float hours)
    {
        EnsureAxleArray();
        EnsureStateLoaded();
        brakeWearNormalized = Mathf.Clamp01(brakeWearNormalized + brakeWear);
        pendingBrakeWear += brakeWear;
        for (int i = 0; i < axleTyreWearNormalized.Length; i++)
        {
            axleTyreWearNormalized[i] = Mathf.Clamp01(axleTyreWearNormalized[i] + tyreWearPerSlot);
            pendingTyreWear[i] += tyreWearPerSlot;
        }
        engineHours += hours;
        pendingEngineHours += hours;
        PersistState();
    }

    /// <summary>
    /// KES for a quantity of wear: brake wear at the pad price, tyre wear per
    /// axle at the tyre price, and engine running at a share of the hourly
    /// service price. Negative inputs count as no wear.
    /// </summary>
    public static float WearCostKES(float brakeWear, float[] tyreWearPerSlot, float engineHoursRun,
        float brakeCost, float tyreCostPerAxle, float engineCostPerHour)
    {
        float tyre = 0f;
        if (tyreWearPerSlot != null)
            foreach (float wear in tyreWearPerSlot) tyre += Mathf.Max(0f, wear);
        return Mathf.Max(0f, brakeWear) * brakeCost
            + tyre * tyreCostPerAxle
            + Mathf.Max(0f, engineHoursRun) * engineCostPerHour * 0.02f;
    }

    /// <summary>Whether a saved bus has any wear a garage service would fix.</summary>
    public static bool NeedsService(VehiclePersistentState state)
    {
        if (state == null) return false;
        if (state.brakeWearNormalized > 0.005f || state.engineHours > 0.05f) return true;
        if (state.workshopDefects != null && state.workshopDefects.Length > 0) return true;
        if (!state.doorFunctionOperational || !state.exteriorLightsOperational) return true;
        if (state.axleTyreWearNormalized != null)
            foreach (float wear in state.axleTyreWearNormalized)
                if (wear > 0.005f) return true;
        return false;
    }

    /// <summary>
    /// Garage service: new pads and tyres and an engine service, for a flat
    /// labour fee. Returns false, changing nothing, when nothing is worn or
    /// the balance cannot cover the fee.
    /// </summary>
    public static bool ServiceInGarage(GameState gameState, float labourKES = GarageServiceLabourKES)
    {
        if (gameState == null || gameState.vehicleState == null || gameState.economy == null) return false;
        var state = gameState.vehicleState;
        if (!NeedsService(state)) return false;
        labourKES = Mathf.Max(0f, labourKES);
        if (gameState.economy.balanceKES < labourKES) return false;

        gameState.economy.balanceKES -= labourKES;
        state.brakeWearNormalized = 0f;
        state.engineHours = 0f;
        if (state.axleTyreWearNormalized == null || state.axleTyreWearNormalized.Length != 3)
            state.axleTyreWearNormalized = new float[3];
        for (int i = 0; i < state.axleTyreWearNormalized.Length; i++)
            state.axleTyreWearNormalized[i] = 0f;
        state.doorFunctionOperational = true;
        state.exteriorLightsOperational = true;
        state.workshopDefects = new string[0];
        return true;
    }

    /// <summary>Adds a defect to the workshop list once (case-insensitive).</summary>
    public static void ReportDefect(VehiclePersistentState state, string defect)
    {
        if (state == null || string.IsNullOrWhiteSpace(defect)) return;
        var list = state.workshopDefects ?? new string[0];
        foreach (string existing in list)
            if (string.Equals(existing, defect, System.StringComparison.OrdinalIgnoreCase)) return;
        var grown = new string[list.Length + 1];
        list.CopyTo(grown, 0);
        grown[list.Length] = defect;
        state.workshopDefects = grown;
    }

    void ApplyBrakeWear()
    {
        if (busController != null)
            busController.BrakeWearFactor = BrakeEffectivenessMultiplier;
    }

    void TrackBrakeWear()
    {
        if (busController.currentSpeedKmh < 0.1f) return;
        float heavyBrakeFactor = Mathf.Pow(Mathf.Clamp01(busController.brakeInput), 1.4f);
        float speedFactor = Mathf.Clamp(busController.currentSpeedKmh / 80f, 0.15f, 1.35f);
        float heatFactor = 1f + Mathf.Clamp01(busController.brakeHeat / Mathf.Max(1f, busController.maxBrakeHeat));

        brakeWearNormalized += Time.fixedDeltaTime * heavyBrakeFactor * speedFactor * heatFactor * brakeWearPerHeavyBrakeSecond;

        if (busController.RetarderActive && busController.brakeInput < 0.2f)
            brakeWearNormalized += Time.fixedDeltaTime * speedFactor * brakeWearPerRetarderSecond;

        brakeWearNormalized = Mathf.Clamp01(brakeWearNormalized);
    }

    void TrackTyreWear()
    {
        EnsureAxleArray();
        var wheels = busController.allWheels;
        if (wheels == null)
            return;

        float distanceKm = (busController.currentSpeedKmh / 3600f) * Time.fixedDeltaTime;
        int wheelCount = wheels.Length;

        for (int slot = 0; slot < axleTyreWearNormalized.Length; slot++)
        {
            float slipWear = 0f;
            int onSlot = 0;
            for (int wheelIndex = 0; wheelIndex < wheelCount; wheelIndex++)
            {
                if (SlotForWheel(wheelIndex, wheelCount) != slot) continue;
                WheelCollider wheel = wheels[wheelIndex];
                if (wheel == null) continue;
                if (wheel.GetGroundHit(out WheelHit hit))
                    slipWear += Mathf.Abs(hit.forwardSlip) + Mathf.Abs(hit.sidewaysSlip);
                onSlot++;
            }
            // No wheels on this position (the middle of a two-axle bus): nothing wears.
            if (onSlot == 0) continue;

            float averageSlip = slipWear / onSlot;
            axleTyreWearNormalized[slot] += (distanceKm * tyreWearPerKm) + (averageSlip * tyreSlipWearMultiplier * Time.fixedDeltaTime);
            axleTyreWearNormalized[slot] = Mathf.Clamp01(axleTyreWearNormalized[slot]);
        }
    }

    void TrackEngineHours()
    {
        if (!busController.FuelDepleted && busController.currentRPM > 0f)
            engineHours += Time.fixedDeltaTime * engineHoursPerSecond;
    }

    void CacheWheelBaseFriction()
    {
        if (busController == null || busController.allWheels == null)
            return;

        initialForwardStiffness = new float[busController.allWheels.Length];
        initialSidewaysStiffness = new float[busController.allWheels.Length];

        for (int i = 0; i < busController.allWheels.Length; i++)
        {
            var wheel = busController.allWheels[i];
            if (wheel == null)
                continue;

            initialForwardStiffness[i] = wheel.forwardFriction.stiffness;
            initialSidewaysStiffness[i] = wheel.sidewaysFriction.stiffness;
        }
    }

    void ApplyTyreGripPenalty()
    {
        // The surface controller is the sole friction writer when composed systems are present.
        if (busController != null && busController.GetComponent<RoadSurfaceFrictionController>() != null) return;
        if (busController == null || busController.allWheels == null)
            return;

        if (initialForwardStiffness == null || initialForwardStiffness.Length != busController.allWheels.Length)
            CacheWheelBaseFriction();

        for (int i = 0; i < busController.allWheels.Length; i++)
        {
            var wheel = busController.allWheels[i];
            if (wheel == null)
                continue;

            float gripMultiplier = GetWheelGripMultiplier(i);

            var forward = wheel.forwardFriction;
            forward.stiffness = initialForwardStiffness[i] * gripMultiplier;
            wheel.forwardFriction = forward;

            var sideways = wheel.sidewaysFriction;
            sideways.stiffness = initialSidewaysStiffness[i] * gripMultiplier;
            wheel.sidewaysFriction = sideways;
        }
    }

    void LoadFromGameState()
    {
        if (GameState.Instance == null || GameState.Instance.vehicleState == null)
            return;

        var state = GameState.Instance.vehicleState;
        brakeWearNormalized = Mathf.Clamp01(state.brakeWearNormalized);
        engineHours = Mathf.Max(0f, state.engineHours);

        if (state.axleTyreWearNormalized != null && state.axleTyreWearNormalized.Length == axleTyreWearNormalized.Length)
        {
            for (int i = 0; i < axleTyreWearNormalized.Length; i++)
                axleTyreWearNormalized[i] = Mathf.Clamp01(state.axleTyreWearNormalized[i]);
        }
    }

    void PersistState()
    {
        if (GameState.Instance == null || GameState.Instance.vehicleState == null)
            return;

        var state = GameState.Instance.vehicleState;
        state.brakeWearNormalized = brakeWearNormalized;
        state.engineHours = engineHours;
        if (WheelCount() > 0) state.tyreAxleCount = AxleCount;

        if (state.axleTyreWearNormalized == null || state.axleTyreWearNormalized.Length != axleTyreWearNormalized.Length)
            state.axleTyreWearNormalized = new float[axleTyreWearNormalized.Length];

        for (int i = 0; i < axleTyreWearNormalized.Length; i++)
            state.axleTyreWearNormalized[i] = axleTyreWearNormalized[i];
    }

    void EnsureAxleArray()
    {
        if (axleTyreWearNormalized == null || axleTyreWearNormalized.Length != 3)
            axleTyreWearNormalized = new float[] { 0.06f, 0.08f, 0.08f };
    }

    int WheelCount() => busController != null && busController.allWheels != null ? busController.allWheels.Length : 0;

    /// <summary>
    /// Axles for a wheel count: wheels come in pairs, a bus has two or three.
    /// An unknown count (no bus yet) is read as three, the layout the slots
    /// were designed around.
    /// </summary>
    public static int AxleCountForWheels(int wheelCount)
        => wheelCount <= 0 ? 3 : Mathf.Clamp((wheelCount + 1) / 2, 2, 3);

    /// <summary>
    /// Wear slot for a wheel. Wheels are ordered front to back in pairs. A
    /// three-axle bus uses front, middle and rear; a two-axle bus maps its rear
    /// pair to the rear slot, so its drive tyres are not reported as a middle axle.
    /// </summary>
    public static int SlotForWheel(int wheelIndex, int wheelCount)
    {
        int axles = AxleCountForWheels(wheelCount);
        int axle = Mathf.Clamp(wheelIndex / 2, 0, axles - 1);
        if (axles >= 3) return axle;
        return axle == 0 ? 0 : 2;
    }

    /// <summary>Whether a wear slot belongs to an axle the bus has.</summary>
    public static bool SlotInUse(int slot, int axleCount) => axleCount >= 3 || slot != 1;

    bool IsDriveActive()
    {
        if (FreeDriveSession.Instance != null && FreeDriveSession.Instance.sessionActive)
            return true;
        if (MissionManager.Instance != null && MissionManager.Instance.routeActive)
            return true;
        return false;
    }
}
