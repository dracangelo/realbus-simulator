using UnityEngine;

/// <summary>
/// Sets each WheelCollider's tyre grip from the surface under it and the state of
/// the road, using <see cref="RoadConditions"/>.
///
/// Grip is anchored to a heavy-vehicle tyre on dry asphalt (about 0.9 μ peak),
/// not the 1.3–1.5 the bus used to run on, which let a 12-tonne bus brake and
/// corner like a car. The road wets, dries, gathers snow and ices over with the
/// weather (<see cref="roadWeather"/>), so a road stays slick for a while after
/// the rain stops, and grip drops further at speed in standing water.
/// </summary>
[DefaultExecutionOrder(-20)]
public class RoadSurfaceFrictionController : MonoBehaviour
{
    [Header("References")]
    public BusController busController;
    public RoadSurfaceDetector surfaceDetector;
    MaintenanceSystem maintenanceSystem;

    [Header("Dry asphalt tyre grip")]
    [Tooltip("Peak longitudinal friction on dry asphalt, applied as WheelCollider stiffness. Bus tyres reach about 0.85–0.95.")]
    public float dryForwardGrip = 0.9f;
    [Tooltip("Peak lateral friction on dry asphalt. Slightly below longitudinal for a tall, heavy tyre.")]
    public float drySidewaysGrip = 0.82f;

    [Header("Road weather response (seconds)")]
    public float wettingSeconds = 45f;
    public float dryingSeconds = 300f;
    public float waterDrainSeconds = 40f;
    public float snowSettleSeconds = 150f;
    public float snowMeltSeconds = 600f;

    [Header("State")]
    public RoadConditions.RoadWeather roadWeather;
    public RoadConditions.SurfaceCondition[] perWheelCondition;

    WheelFrictionCurve[] baseForward, baseSideways;
    bool roadWeatherInitialised;

    void Start()
    {
        // Explicit null checks: Unity's fake-null objects defeat ?? in the editor.
        if (busController == null) busController = GetComponent<BusController>();
        if (busController == null) busController = FindAnyObjectByType<BusController>();
        if (surfaceDetector == null) surfaceDetector = GetComponent<RoadSurfaceDetector>();
        if (surfaceDetector == null) surfaceDetector = FindAnyObjectByType<RoadSurfaceDetector>();
        if (maintenanceSystem == null)
            maintenanceSystem = FindAnyObjectByType<MaintenanceSystem>();
    }

    /// <summary>Condition at wheel <paramref name="index"/> (dry asphalt if unknown).</summary>
    public RoadConditions.SurfaceCondition ConditionAt(int index)
    {
        return perWheelCondition != null && index >= 0 && index < perWheelCondition.Length
            ? perWheelCondition[index]
            : RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Asphalt, roadWeather, 0f);
    }

    void FixedUpdate()
    {
        if (busController == null || busController.allWheels == null) return;
        if (maintenanceSystem == null) maintenanceSystem = busController.GetComponent<MaintenanceSystem>();

        UpdateRoadWeather(Time.fixedDeltaTime);
        // The road surfaces render the same state the tyres feel.
        RoadConditions.PublishToShaders(roadWeather);

        var wheels = busController.allWheels;
        if (perWheelCondition == null || perWheelCondition.Length != wheels.Length)
            perWheelCondition = new RoadConditions.SurfaceCondition[wheels.Length];
        CacheBaseCurves(wheels);

        float speed = busController.currentSpeedKmh;
        for (int i = 0; i < wheels.Length; i++)
        {
            var wc = wheels[i];
            if (wc == null) continue;

            RoadSurfaceDetector.RoadType type = RoadSurfaceDetector.RoadType.Asphalt;
            float roughness = -1f;
            if (surfaceDetector != null)
            {
                if (surfaceDetector.perWheelRoadTypes != null && i < surfaceDetector.perWheelRoadTypes.Length)
                    type = surfaceDetector.perWheelRoadTypes[i];
                if (surfaceDetector.perWheelRoughnessOverride != null && i < surfaceDetector.perWheelRoughnessOverride.Length)
                    roughness = surfaceDetector.perWheelRoughnessOverride[i];
            }

            var condition = RoadConditions.Evaluate(type, roadWeather, speed, roughness);
            perWheelCondition[i] = condition;

            float grip = Mathf.Clamp(condition.grip, 0.05f, 2f);
            if (maintenanceSystem != null)
                grip *= maintenanceSystem.GetWheelGripMultiplier(i);

            var fwd = baseForward[i];
            fwd.stiffness = dryForwardGrip * grip;
            fwd.asymptoteValue = baseForward[i].asymptoteValue * condition.slideRatio;
            wc.forwardFriction = fwd;

            var side = baseSideways[i];
            side.stiffness = drySidewaysGrip * grip;
            side.asymptoteValue = baseSideways[i].asymptoteValue * condition.slideRatio;
            wc.sidewaysFriction = side;
        }
    }

    void UpdateRoadWeather(float deltaTime)
    {
        WeatherSystem weather = WeatherSystem.Instance;
        WeatherState state = weather != null ? weather.currentWeather : WeatherState.Clear;
        float intensity = weather != null ? weather.weatherIntensity : 0f;
        float temperature = weather != null ? weather.temperature : 20f;
        var target = RoadConditions.TargetFor(state, intensity, temperature);

        // A session that starts in the rain starts on a wet road.
        if (!roadWeatherInitialised)
        {
            roadWeather = target;
            roadWeatherInitialised = true;
            return;
        }
        roadWeather = RoadConditions.Step(roadWeather, target, deltaTime, temperature,
            wettingSeconds, dryingSeconds, waterDrainSeconds, snowSettleSeconds, snowMeltSeconds);
    }

    /// <summary>
    /// The prefab's own curve shapes are the baseline. Stiffness and sliding grip
    /// are rebuilt from it every step, so changes never compound.
    /// </summary>
    void CacheBaseCurves(WheelCollider[] wheels)
    {
        if (baseForward != null && baseForward.Length == wheels.Length) return;
        baseForward = new WheelFrictionCurve[wheels.Length];
        baseSideways = new WheelFrictionCurve[wheels.Length];
        for (int i = 0; i < wheels.Length; i++)
        {
            if (wheels[i] == null) continue;
            baseForward[i] = wheels[i].forwardFriction;
            baseSideways[i] = wheels[i].sidewaysFriction;
        }
    }
}
