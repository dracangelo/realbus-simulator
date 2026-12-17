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
///
/// Puddles are where the road shader draws them (<see cref="RoadPuddles"/>): a
/// wheel in one holds deeper water, aquaplanes sooner, and the water drags at
/// that wheel, so hitting a puddle with one side tugs the bus toward it.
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
    [Tooltip("Dry time for a road to gather a full film of oil and rubber.")]
    public float residueBuildSeconds = 1200f;
    [Tooltip("Downpour time to rinse that film off. Drizzle takes many times longer.")]
    public float residueWashSeconds = 120f;

    [Header("Puddles")]
    [Tooltip("Drag of the water each tyre pushes aside. Off for a test rig on a flat road.")]
    public bool puddleDrag = true;
    [Tooltip("Width of the tread under water, metres.")]
    public float tyreWidth = 0.3f;

    [Header("State")]
    public RoadConditions.RoadWeather roadWeather;
    public RoadConditions.SurfaceCondition[] perWheelCondition;
    [Tooltip("Puddle cover under each wheel, 0..1.")]
    public float[] perWheelPuddle;

    /// <summary>Lowest tyre grip of any grounded wheel, relative to dry asphalt (maintenance included).</summary>
    public float LowestGrip { get; private set; } = 1f;
    /// <summary>Worst wheel slip as a share of the slip where the tyre lets go; above 1 a tyre is sliding.</summary>
    public float SlipLevel { get; private set; }
    /// <summary>Deepest puddle under any wheel, 0..1.</summary>
    public float PuddleUnderWheels { get; private set; }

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
        // The road draws its puddles from the same map the wheels sample.
        RoadPuddles.PublishMap();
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
        if (perWheelPuddle == null || perWheelPuddle.Length != wheels.Length)
            perWheelPuddle = new float[wheels.Length];
        CacheBaseCurves(wheels);

        float speed = busController.currentSpeedKmh;
        Rigidbody body = busController.Rigidbody;
        float lowestGrip = float.MaxValue, slip = 0f, deepest = 0f;
        for (int i = 0; i < wheels.Length; i++)
        {
            var wc = wheels[i];
            if (wc == null) continue;
            bool grounded = wc.GetGroundHit(out WheelHit hit);

            RoadSurfaceDetector.RoadType type = RoadSurfaceDetector.RoadType.Asphalt;
            float roughness = -1f;
            if (surfaceDetector != null)
            {
                if (surfaceDetector.perWheelRoadTypes != null && i < surfaceDetector.perWheelRoadTypes.Length)
                    type = surfaceDetector.perWheelRoadTypes[i];
                if (surfaceDetector.perWheelRoughnessOverride != null && i < surfaceDetector.perWheelRoughnessOverride.Length)
                    roughness = surfaceDetector.perWheelRoughnessOverride[i];
            }

            // Water stands as puddles only on a sealed road; earth soaks it up.
            float puddle = grounded && roadWeather.standingWater > 0.001f && RoadConditions.ProfileFor(type).paved
                ? RoadPuddles.PuddleAt(hit.point, roadWeather.standingWater) : 0f;
            perWheelPuddle[i] = puddle;
            deepest = Mathf.Max(deepest, puddle);

            RoadConditions.RoadWeather wheelWeather = roadWeather;
            wheelWeather.standingWater = RoadPuddles.WheelWater(roadWeather.standingWater, puddle);
            var condition = RoadConditions.Evaluate(type, wheelWeather, speed, roughness);
            perWheelCondition[i] = condition;

            float grip = Mathf.Clamp(condition.grip, 0.05f, 2f);
            if (maintenanceSystem != null)
                grip *= maintenanceSystem.GetWheelGripMultiplier(i);
            if (grounded)
            {
                lowestGrip = Mathf.Min(lowestGrip, grip);
                slip = Mathf.Max(slip, SlipRatio(hit, baseForward[i], baseSideways[i]));
                if (puddleDrag && body != null && puddle > 0f)
                    ApplyPuddleDrag(body, hit.point, RoadPuddles.DepthMetres(roadWeather.standingWater, puddle));
            }

            var fwd = baseForward[i];
            fwd.stiffness = dryForwardGrip * grip;
            fwd.asymptoteValue = baseForward[i].asymptoteValue * condition.slideRatio;
            wc.forwardFriction = fwd;

            var side = baseSideways[i];
            side.stiffness = drySidewaysGrip * grip;
            side.asymptoteValue = baseSideways[i].asymptoteValue * condition.slideRatio;
            wc.sidewaysFriction = side;
        }
        LowestGrip = lowestGrip == float.MaxValue ? 1f : lowestGrip;
        SlipLevel = slip;
        PuddleUnderWheels = deepest;
    }

    /// <summary>
    /// How far a tyre is toward letting go: its slip over the slip at the peak of
    /// its friction curve, the worse of rolling and sideways. Above 1 it slides.
    /// </summary>
    public static float SlipRatio(WheelHit hit, WheelFrictionCurve forward, WheelFrictionCurve sideways)
        => SlipRatio(hit.forwardSlip, hit.sidewaysSlip, forward.extremumSlip, sideways.extremumSlip);

    public static float SlipRatio(float forwardSlip, float sidewaysSlip, float forwardPeakSlip, float sidewaysPeakSlip)
    {
        float f = Mathf.Abs(forwardSlip) / Mathf.Max(0.01f, forwardPeakSlip);
        float s = Mathf.Abs(sidewaysSlip) / Mathf.Max(0.01f, sidewaysPeakSlip);
        return Mathf.Max(f, s);
    }

    void ApplyPuddleDrag(Rigidbody body, Vector3 contact, float depthMetres)
    {
        Vector3 velocity = body.GetPointVelocity(contact);
        velocity.y = 0f;
        float speed = velocity.magnitude;
        if (speed < 0.5f) return;
        float drag = RoadPuddles.DragNewtons(depthMetres, speed, tyreWidth);
        body.AddForceAtPosition(-velocity / speed * drag, contact, ForceMode.Force);
    }

    void UpdateRoadWeather(float deltaTime)
    {
        WeatherSystem weather = WeatherSystem.Instance;
        WeatherState state = weather != null ? weather.currentWeather : WeatherState.Clear;
        float intensity = weather != null ? weather.weatherIntensity : 0f;
        float temperature = weather != null ? weather.temperature : 20f;
        var target = RoadConditions.TargetFor(state, intensity, temperature);
        // Rain falling now, for the rings in the puddles.
        RoadConditions.PublishRain(RoadConditions.RainfallRate(state, intensity));

        // A session that starts in the rain starts on a wet road.
        if (!roadWeatherInitialised)
        {
            roadWeather = target;
            roadWeatherInitialised = true;
            return;
        }
        roadWeather = RoadConditions.Step(roadWeather, target, deltaTime, temperature,
            wettingSeconds, dryingSeconds, waterDrainSeconds, snowSettleSeconds, snowMeltSeconds,
            residueBuildSeconds, residueWashSeconds);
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
