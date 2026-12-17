using UnityEngine;
using UnityEngine.InputSystem;
using System.Collections.Generic;

[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(TrafficParticipant))]
public class BusController : MonoBehaviour
{
    [Header("Steering")]
    public WheelCollider[] steerWheels;
    public float maxSteerAngle = 42f;
    public float steerSpeed = 0.1f;
    public float wheelbase = 6.2f;
    public float trackWidth = 2.1f;
    public float steerInput;
    public bool readKeyboard = true;
    public AudioSource engineAudio;
    public AudioSource hornAudio;
    float mobileThrottle, mobileBrake, mobileSteering;
    float shiftCooldown;
    private float currentSteerAngle = 0f;
    float[] absBrakePressure;

    [Header("Weight & Dynamics")]
    public float centerOfMassY = 1.6f;
    public float antiRollForce = 8000f;
    [Tooltip("Low-speed torque-converter assistance used to get a heavy bus moving from rest.")]
    [Min(0f)] public float launchAssistAcceleration = 0.85f;

    [Header("Pedal & Powertrain Response")]
    [Tooltip("Seconds for the throttle to go from closed to wide open: turbo spool and torque-converter take-up. Keys and touch buttons are on/off, so this is what makes a heavy bus pull away instead of jumping.")]
    [Min(0f)] public float throttleRiseSeconds = 0.9f;
    [Min(0f)] public float throttleFallSeconds = 0.25f;
    [Tooltip("Air brakes build pressure in two stages: quickly to this fraction (a normal stop)...")]
    [Range(0f, 1f)] public float brakeInitialPressure = 0.3f;
    [Min(0f)] public float brakeInitialSeconds = 0.18f;
    [Tooltip("...then more slowly to full pressure while the pedal is held, so a tap is a gentle stop and only a held pedal is an emergency stop.")]
    [Min(0f)] public float brakeFullPressureSeconds = 1.3f;
    [Min(0f)] public float brakeReleaseSeconds = 0.35f;
    [Tooltip("Idle creep in Drive/Reverse with both pedals released, as the steepest grade (rise/run) it can hold. An automatic bus creeps at walking pace in stop-and-go traffic.")]
    [Range(0f, 0.1f)] public float idleCreepGrade = 0.035f;
    [Tooltip("Creep fades out by this speed (km/h).")]
    [Min(0.5f)] public float idleCreepSpeedKmh = 5f;
    [Tooltip("Hold the bus on its brakes while the passenger doors are open and it is (nearly) stopped, like a real bus stop brake. Throttle releases it.")]
    public bool doorBrake = true;
    [Tooltip("Seconds of reduced drive while the automatic gearbox changes gear.")]
    [Min(0f)] public float shiftTorqueDipSeconds = 0.45f;
    [Tooltip("Fraction of drive torque lost at the start of a gear change.")]
    [Range(0f, 1f)] public float shiftTorqueDipDepth = 0.55f;
    [Tooltip("Engine drag torque at the crank at max RPM with the throttle closed. Multiplied through the gearbox, so a lower gear brakes harder.")]
    [Min(0f)] public float engineBrakeCrankTorque = 160f;
    [Tooltip("Fastest the front wheels can turn, in degrees per second. A bus steering box is slow; full lock takes over a second.")]
    [Min(1f)] public float maxSteerRateDegPerSec = 36f;

    /// <summary>Throttle actually applied this step, 0..1, after spool-up.</summary>
    public float ThrottlePedal { get; private set; }
    /// <summary>Service brake pressure this step, 0..1, after air-brake build-up.</summary>
    public float BrakePedal { get; private set; }
    float shiftDipTimer;

    [Header("Data")]
    public EngineSystem engineData;
    public TransmissionSystem transmissionData;
    public Transform modelRoot;
    public bool replaceModelFromSpec = false;

    [Header("Body")]
    [Tooltip("Measured body length in metres. Traffic perception uses this so a following car keeps a real bumper gap behind the bus.")]
    public float vehicleLength = 12f;
    [Tooltip("Measured body width in metres, used by traffic perception and passing clearance.")]
    public float vehicleWidth = 2.55f;

    [Header("Wheels")]
    public WheelCollider[] driveWheels;   // rear 4
    public WheelCollider[] allWheels;     // all 6
    public WheelCollider[] rearWheels;    // rear 4 for parking brake

    [Header("Braking")]
    public float maxBrakeTorque = 36000f;
    [Tooltip("Retarder torque at the driven wheels (Nm) once the bus is above retarderFullEffectKmh. " +
             "10 500 Nm gives a 13 t city bus about 1.5 m/s², in the 1-2 m/s² range of a real hydrodynamic retarder.")]
    public float retarderStrength = 10500f;
    [Tooltip("Speed (km/h) at which the retarder reaches full torque. Below it the torque fades toward zero: " +
             "a hydrodynamic retarder cannot hold a stopped bus.")]
    [Min(1f)] public float retarderFullEffectKmh = 35f;
    private bool retarderActive = false;
    [Tooltip("Retarder stalk position the driver selects, 1-3. The retarder applies this share of its full torque.")]
    [Range(1, 3)] public int retarderStage = 3;
    // Speed the auto-retarder holds on a descent: the speed it engaged at.
    private float retarderHoldKmh;
    // Set while the retarder is on because of a descent rather than the driver, so
    // the auto logic only ever releases what it engaged itself.
    private bool retarderAutoEngaged = false;
    // The driver switched the retarder off on a descent; respect that until the
    // descent ends instead of re-engaging on the next physics step.
    private bool retarderAutoSuppressed = false;
    private bool parkingBrakeActive = false;
    [Tooltip("Releases the parking brake when the driver applies throttle from a standstill. Route starts drop the bus in a depot bay with the brake on, so without this the bus cannot be driven out until the park-brake key is found.")]
    public bool releaseParkingBrakeOnThrottle = true;
    [Tooltip("Automatically engage the retarder when descending steeper than this grade (-0.06 = -6%) and above this speed.")]
    [Range(-0.2f, 0f)] public float autoRetarderEngageGrade = -0.06f;
    [Tooltip("Speed (km/h) above which the auto-retarder will engage on descents.")]
    [Min(0f)] public float autoRetarderMinSpeedKmh = 15f;

    [Header("Brake Fade")]
    public float brakeHeat = 0f;
    public float maxBrakeHeat = 100f;
    [Tooltip("Extra brake heat per second when braking on a descent (grade below this value).")]
    [Range(-0.2f, 0f)] public float descentBrakeFadeGrade = -0.04f;
    [Range(0f, 5f)] public float descentBrakeFadeMultiplier = 2f;
    private float brakeEffectiveness = 1f;
    /// <summary>Brake torque left by pad wear, set by <see cref="MaintenanceSystem"/> (1 = new pads).</summary>
    public float BrakeWearFactor { get; set; } = 1f;

    [Header("Hill Start")]
    [Tooltip("When stopped on an uphill steeper than this grade, hold the bus stationary for this many seconds after throttle is applied so it does not roll back.")]
    [Range(0f, 0.2f)] public float hillStartHoldGrade = 0.04f;
    [Range(0f, 3f)] public float hillStartHoldSeconds = 1.5f;
    private float hillStartHoldTimer;

    [Header("Aerodynamics")]
    public float dragCoefficient = 0.65f;
    public float frontalArea = 8.5f;
    public float airDensity = 1.225f;

    [Header("State")]
    public float currentRPM = 800f;
    public float throttleInput = 0f;
    public float brakeInput = 0f;
    public float currentSpeedKmh = 0f;
    public bool kneelingSuspensionActive = false;
    /// <summary>
    /// Set while a loading overlay is still covering the world. Every drive input is
    /// held at zero, so a held key or a touch that was already down cannot roll the
    /// bus out from behind the title card.
    /// </summary>
    public bool inputLocked = false;

    [Header("Kneeling Suspension")]
    public float kneelingDropMeters = 0.08f;
    public float kneelingLerpSpeed = 4f;

    float[] originalSuspensionTargets;
    private Rigidbody rb;
    private EngineSystem runtimeEngineInstance;
    private TransmissionSystem runtimeTransmissionInstance;
    private GameObject activeModelInstance;
    private Vector3 modelRootBaseLocalPosition;
    private bool modelRootPositionCaptured;

    public bool ServiceBrakeInterlock { get; set; }
    public bool FuelDepleted { get; set; }
    public float AssistThrottleLimit { get; set; } = 1f;
    public float AssistBrakeFloor { get; set; }
    public Transform dockingReference;
    public bool RetarderActive => retarderActive;
    public bool ParkingBrakeActive => parkingBrakeActive;
    public Rigidbody Rigidbody => rb;
    /// <summary>Current road grade at the bus position (rise / run, -1..1), baked from the city grade profile.</summary>
    public float CurrentRoadGrade { get; private set; }

    public void Teleport(Vector3 position, Quaternion rotation)
    {
        // Update the physics pose too: interpolation can otherwise restore the
        // old rigidbody pose after a Transform-only route-start teleport.
        var body = rb != null ? rb : GetComponent<Rigidbody>();
        if (body != null)
        {
            body.position = position;
            body.rotation = rotation;
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.WakeUp();
        }
        transform.SetPositionAndRotation(position, rotation);
        Physics.SyncTransforms();
    }

    /// <summary>
    /// Rescues the bus if it somehow drops through the world into the void, placing it safely on the road.
    /// </summary>
    public void RecoverFromVoidFall()
    {
        Vector3 recoverPos = transform.position;
        recoverPos.y = 1.5f;

        // Try raycasting down from above to find the road surface
        Vector3 castStart = new Vector3(recoverPos.x, 300f, recoverPos.z);
        if (Physics.Raycast(castStart, Vector3.down, out RaycastHit hit, 500f, ~0, QueryTriggerInteraction.Ignore))
        {
            recoverPos = hit.point + Vector3.up * 0.8f;
        }
        else if (MissionManager.Instance != null && MissionManager.Instance.currentRoute != null &&
                 MissionManager.Instance.currentRoute.stops != null && MissionManager.Instance.currentRoute.stops.Length > 0 &&
                 GPSManager.Instance != null)
        {
            // Fallback to route start
            recoverPos = GPSManager.Instance.GpsToWorld(
                MissionManager.Instance.currentRoute.stops[0].latitude,
                MissionManager.Instance.currentRoute.stops[0].longitude);
            recoverPos.y += 1.2f;
        }

        Teleport(recoverPos, transform.rotation);
        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }
        Debug.LogWarning($"BusController: Recovered bus from void fall! Placed safely at {recoverPos}.");
    }

    void Awake()
    {
        // The player's bus has to be visible to the same perception rules as AI
        // traffic, or cars only react to each other and drive straight through it.
        if (!TryGetComponent(out TrafficParticipant participant))
            participant = gameObject.AddComponent<TrafficParticipant>();
        participant.RefreshOwner();
    }

    void Start()
    {
        rb = GetComponent<Rigidbody>();
        if (rb == null)
            return;

        RepairWheelReferences();

        if (rb.mass <= 0.01f)
            rb.mass = 12000f;
        if (runtimeTransmissionInstance == null && transmissionData != null)
            ApplyRuntimeTransmission(transmissionData);
        // AerodynamicsSystem (or ApplyAerodynamics below) already owns drag.
        // The old 0.15/s damping adds ~15 kN resistance at 30 km/h to a 12 t
        // bus, enough to stall acceleration just after the first upshift.
        rb.linearDamping = 0f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        // A heavier bus needs a couple more solver passes to keep the wheel contacts
        // from jittering under load, and a raised angular ceiling so a kerb strike
        // does not get clipped into a hard spin.
        rb.solverIterations = Mathf.Max(rb.solverIterations, 10);
        rb.maxAngularVelocity = Mathf.Max(rb.maxAngularVelocity, 10f);
        rb.centerOfMass = new Vector3(0f, centerOfMassY, 0f);
        ConfigureSuspensionForVehicleMass();

        if (!TryGetComponent(out BusStabilityAssist stability))
            stability = gameObject.AddComponent<BusStabilityAssist>();
        stability.Bind(this, rb);

        // Drag and crosswind (section 2.7). The component reads the weather's wind;
        // ApplyAerodynamics below only stands in if it is later disabled.
        if (!TryGetComponent(out AerodynamicsSystem _))
            gameObject.AddComponent<AerodynamicsSystem>();

        // Surface grip, rolling resistance and ride roughness. Editor setup tools
        // add the first two to production buses; make sure every bus has all three.
        if (!TryGetComponent(out RoadSurfaceDetector detector))
            detector = gameObject.AddComponent<RoadSurfaceDetector>();
        if (detector.busController == null) detector.busController = this;
        if (!TryGetComponent(out RoadSurfaceFrictionController friction))
            friction = gameObject.AddComponent<RoadSurfaceFrictionController>();
        if (friction.busController == null) friction.busController = this;
        if (friction.surfaceDetector == null) friction.surfaceDetector = detector;
        if (!TryGetComponent(out BusSurfaceLoads surfaceLoads))
            surfaceLoads = gameObject.AddComponent<BusSurfaceLoads>();
        surfaceLoads.bus = this;
        surfaceLoads.friction = friction;

        CaptureModelRootBasePosition();
    }

    void RepairWheelReferences()
    {
        WheelCollider[] discovered = GetComponentsInChildren<WheelCollider>(true);
        if (discovered.Length == 0) return;

        SortWheelsByAxle(discovered);
        if (CountWheels(allWheels) == 0) allWheels = discovered;

        WheelCollider[] frontAxle = SelectAxle(discovered, front: true);
        WheelCollider[] rearAxles = SelectAxle(discovered, front: false);

        if (CountWheels(steerWheels) < 2)
        {
            WheelCollider[] labelled = SelectNamedWheels(discovered, "steer");
            if (labelled.Length < 2) labelled = SelectNamedWheels(discovered, "front");
            steerWheels = labelled.Length >= 2 ? labelled : frontAxle;
        }

        if (CountWheels(driveWheels) < 2)
        {
            WheelCollider[] labelled = SelectNamedWheels(discovered, "drive", "powered");
            driveWheels = labelled.Length >= 2 ? labelled :
                (rearAxles.Length >= 2 ? rearAxles : discovered);
        }

        if (CountWheels(rearWheels) < 2)
        {
            WheelCollider[] labelled = SelectNamedWheels(discovered, "rear");
            rearWheels = labelled.Length >= 2 ? labelled :
                (rearAxles.Length >= 2 ? rearAxles : driveWheels);
        }
    }

    /// <summary>
    /// Wheel order in imported hierarchies is not a role contract. Keep the axle
    /// pairs adjacent for anti-roll setup, ordered from front to rear and then
    /// across the bus. Role fallback below uses names first and root-space position
    /// second, so a different FBX child order cannot steer or drive the wrong axle.
    /// </summary>
    void SortWheelsByAxle(WheelCollider[] wheels)
    {
        System.Array.Sort(wheels, (left, right) =>
        {
            if (left == null) return right == null ? 0 : 1;
            if (right == null) return -1;
            Vector3 a = transform.InverseTransformPoint(left.transform.position);
            Vector3 b = transform.InverseTransformPoint(right.transform.position);
            int axleA = Mathf.RoundToInt(a.z / .5f);
            int axleB = Mathf.RoundToInt(b.z / .5f);
            if (axleA != axleB) return axleB.CompareTo(axleA);
            return a.x.CompareTo(b.x);
        });
    }

    WheelCollider[] SelectAxle(WheelCollider[] wheels, bool front)
    {
        float frontmost = float.NegativeInfinity;
        float rearmost = float.PositiveInfinity;
        for (int i = 0; i < wheels.Length; i++)
        {
            if (wheels[i] == null) continue;
            float z = transform.InverseTransformPoint(wheels[i].transform.position).z;
            frontmost = Mathf.Max(frontmost, z);
            rearmost = Mathf.Min(rearmost, z);
        }

        if (float.IsInfinity(frontmost) || float.IsInfinity(rearmost))
            return System.Array.Empty<WheelCollider>();

        var selected = new List<WheelCollider>();
        for (int i = 0; i < wheels.Length; i++)
        {
            WheelCollider wheel = wheels[i];
            if (wheel == null) continue;
            float z = transform.InverseTransformPoint(wheel.transform.position).z;
            if (front ? frontmost - z <= .35f : frontmost - z > .35f)
                selected.Add(wheel);
        }

        // A front fallback is the foremost axle; the rear fallback is every axle
        // behind it, which covers common six-wheel bus layouts as well as four-wheel
        // imports. If all colliders occupy one axle, leave it intact as the fallback.
        if (!front && selected.Count < 2)
        {
            selected.Clear();
            for (int i = 0; i < wheels.Length; i++)
            {
                WheelCollider wheel = wheels[i];
                if (wheel == null) continue;
                float z = transform.InverseTransformPoint(wheel.transform.position).z;
                if (z - rearmost <= .35f) selected.Add(wheel);
            }
        }

        if (selected.Count < 2 && wheels.Length >= 2)
        {
            selected.Clear();
            if (front)
            {
                selected.Add(wheels[0]);
                selected.Add(wheels[1]);
            }
            else
            {
                selected.Add(wheels[wheels.Length - 2]);
                selected.Add(wheels[wheels.Length - 1]);
            }
        }
        return selected.ToArray();
    }

    static WheelCollider[] SelectNamedWheels(WheelCollider[] wheels, params string[] tokens)
    {
        var selected = new List<WheelCollider>();
        for (int i = 0; i < wheels.Length; i++)
        {
            WheelCollider wheel = wheels[i];
            if (wheel == null) continue;
            string name = wheel.name;
            for (int token = 0; token < tokens.Length; token++)
            {
                if (name.IndexOf(tokens[token], System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                selected.Add(wheel);
                break;
            }
        }
        return selected.ToArray();
    }

    void OnDestroy()
    {
        if (runtimeEngineInstance != null)
            Destroy(runtimeEngineInstance);
        if (runtimeTransmissionInstance != null)
            Destroy(runtimeTransmissionInstance);
    }

    void Update()
    {
        // A loading overlay owns the bus until the world is playable. This has to be
        // checked before the keyboard read: the overlay covers the touch pedals but
        // a physical keyboard (or a held touch that was already down) would still
        // send input straight through the title card.
        if (inputLocked)
        {
            mobileThrottle = mobileBrake = mobileSteering = 0f;
            throttleInput = brakeInput = steerInput = 0f;
        }
        else if (readKeyboard)
        {
            var keyboard = Keyboard.current;
            throttleInput = Mathf.Max(mobileThrottle, keyboard != null && keyboard.wKey.isPressed ? 1f : 0f);
            brakeInput = Mathf.Max(mobileBrake, keyboard != null && keyboard.sKey.isPressed ? 1f : 0f);
            float keyboardSteer = keyboard == null ? 0f :
                (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
            steerInput = Mathf.Abs(mobileSteering) > 0.01f ? mobileSteering : keyboardSteer;
            if (keyboard != null)
            {
                if (transmissionData != null && keyboard.eKey.wasPressedThisFrame) ManualShift(up: true);
                if (transmissionData != null && keyboard.qKey.wasPressedThisFrame) ManualShift(up: false);
                // Same functions the HUD buttons and the dashboard switches call.
                var controls = BusControls.For(this);
                if (keyboard.rKey.wasPressedThisFrame) controls.Activate(BusControl.Retarder, ControlSource.Keyboard);
                if (keyboard.pKey.wasPressedThisFrame) controls.Activate(BusControl.ParkingBrake, ControlSource.Keyboard);
                if (keyboard.hKey.wasPressedThisFrame) controls.Activate(BusControl.Horn, ControlSource.Keyboard);
                if (keyboard.commaKey.wasPressedThisFrame) controls.Activate(BusControl.IndicatorLeft, ControlSource.Keyboard);
                if (keyboard.periodKey.wasPressedThisFrame) controls.Activate(BusControl.IndicatorRight, ControlSource.Keyboard);
                if (keyboard.slashKey.wasPressedThisFrame) controls.Activate(BusControl.Hazard, ControlSource.Keyboard);
                if (keyboard.kKey.wasPressedThisFrame) controls.Activate(BusControl.Kneel, ControlSource.Keyboard);
                if (keyboard.lKey.wasPressedThisFrame) controls.Activate(BusControl.InteriorLights, ControlSource.Keyboard);
                if (keyboard.xKey.wasPressedThisFrame) SelectReverse(! (transmissionData != null && transmissionData.currentGear < 0));
            }
        }
        if (engineAudio != null && engineData != null)
            engineAudio.pitch = Mathf.Lerp(0.6f, 2f, Mathf.InverseLerp(engineData.idleRPM, engineData.maxRPM, currentRPM));

        UpdateKneelingVisuals(Time.deltaTime);
    }

    void FixedUpdate()
    {
        if (rb == null || engineData == null || transmissionData == null)
            return;

        // Fall protection: If the bus falls through the world (e.g. before roads stream in or during an anomalous physics pop),
        // recover safely back to road elevation rather than falling into the void infinitely.
        if (transform.position.y < -25f)
        {
            RecoverFromVoidFall();
        }

        // Section 3.4: read the baked road grade once per physics step so every
        // downstream system (retarder, brake fade, hill start, HUD, fuel) agrees.
        CurrentRoadGrade = RoadGradeLookup.GetGradeAtBus();

        // Enforced here as well as in Update: a mobile control that writes the input
        // fields directly must not be able to drive the bus while the loading card
        // still covers the world. FixedUpdate runs after every Update, so this is the
        // last word before the drive maths reads the pedals.
        if (inputLocked)
        {
            mobileThrottle = mobileBrake = mobileSteering = 0f;
            throttleInput = brakeInput = steerInput = 0f;
        }

        // A route start owns the interlock during briefing, countdown and stops.
        // It must never remain latched while the mission is actively driving.
        MissionManager activeMission = MissionManager.Instance;
        if (ServiceBrakeInterlock && ((activeMission != null && activeMission.missionState == MissionState.InProgress) ||
            (FreeDriveSession.Instance != null && FreeDriveSession.Instance.sessionActive)))
            ServiceBrakeInterlock = false;

        currentSpeedKmh = rb.linearVelocity.magnitude * 3.6f;
        UpdatePedals();
        UpdateParkingBrakeRelease();
        UpdateRPM();
        shiftCooldown -= Time.fixedDeltaTime;
        shiftDipTimer = Mathf.Max(0f, shiftDipTimer - Time.fixedDeltaTime);
        if (shiftCooldown <= 0f && transmissionData.UpdateAutomatic(currentRPM, engineData.maxRPM, currentSpeedKmh))
        {
            shiftCooldown = 0.75f;
            shiftDipTimer = shiftTorqueDipSeconds;
            UpdateRPM();
        }
        UpdateBrakeFade();
        ApplyThrottle();
        ApplySteering();
        ApplyBrakes();

        UpdateAutoRetarder();
        ApplyRetarder();
        ApplyParkingBrake();

        // Section 3.4: hill-start hold. When stopped on an uphill steeper than the
        // threshold and the driver applies throttle, hold the bus stationary for
        // hillStartHoldSeconds so it does not roll backward before torque builds.
        if (CurrentRoadGrade > hillStartHoldGrade &&
            currentSpeedKmh < 1f &&
            throttleInput > 0.1f &&
            !parkingBrakeActive)
        {
            hillStartHoldTimer = hillStartHoldSeconds;
        }
        if (hillStartHoldTimer > 0f)
        {
            hillStartHoldTimer -= Time.fixedDeltaTime;
            foreach (var wheel in allWheels)
                if (wheel != null) wheel.brakeTorque = Mathf.Max(wheel.brakeTorque, maxBrakeTorque);
        }

        if (DoorBrakeHolding)
            foreach (var wheel in allWheels)
                if (wheel != null) wheel.brakeTorque = Mathf.Max(wheel.brakeTorque, maxBrakeTorque);

        ApplyAntiRoll();
        UpdateKneelingSuspension();
        ApplyAerodynamics();
    }

    void ApplyThrottle()
    {
        int count = CountWheels(driveWheels);
        if (count == 0) return;
        // WheelCollider takes Nm. Dividing by radius would instead produce force (N).
        float torque = engineData.GetTorque(currentRPM) * transmissionData.GetCurrentRatio()
            * transmissionData.differentialRatio / count;
        float throttle = currentRPM >= engineData.maxRPM ? 0f : Mathf.Min(Mathf.Clamp01(ThrottlePedal), Mathf.Clamp01(AssistThrottleLimit));
        torque *= ShiftTorqueFactor(shiftDipTimer, shiftTorqueDipSeconds, shiftTorqueDipDepth);
        // Each gear has a rated top speed. Without this the table on the transmission
        // asset was decorative: first gear and reverse could be wound out to the
        // engine's rev limit, which is not how the bus is geared.
        throttle *= transmissionData.ThrottleFactorAtSpeed(currentSpeedKmh);
        bool driveAllowed = !parkingBrakeActive && !ServiceBrakeInterlock && !FuelDepleted && brakeInput <= 0f;
        float launchTraction = 1f;
        foreach (var wheel in driveWheels)
        {
            if (wheel == null) continue;
            float traction = 1f;
            if (driveAllowed && throttle > 0f && DriverAssistsActive &&
                wheel.GetGroundHit(out WheelHit hit) && Mathf.Abs(hit.forwardSlip) > 0.25f)
            {
                // Reduce torque only on the wheel that is spinning. This keeps a
                // low-grip wheel from wasting engine torque while leaving the
                // other driven wheels available to pull the bus away.
                traction = Mathf.Lerp(1f, 0.25f, Mathf.InverseLerp(0.25f, 0.85f, Mathf.Abs(hit.forwardSlip)));
            }
            launchTraction = Mathf.Min(launchTraction, traction);
            wheel.motorTorque = driveAllowed ? torque * throttle * traction : 0f;
        }

        // Heavy buses use a torque converter to provide strong launch torque.
        // This also prevents WheelCollider static-friction stalls at route spawn.
        // Gear index 0 is first/Drive in TransmissionSystem; negative is Reverse.
        if (driveAllowed && throttle > .01f && currentSpeedKmh < 6f && HasGroundedDriveWheel())
        {
            float fade = 1f - currentSpeedKmh / 6f;
            float direction = transmissionData.currentGear < 0 ? -1f : 1f;
            rb.AddForce(transform.forward * (direction * rb.mass * launchAssistAcceleration * throttle * fade * launchTraction), ForceMode.Force);
        }

        ApplyIdleCreep(driveAllowed, count);
    }

    /// <summary>
    /// Torque-converter creep: in Drive or Reverse with both pedals released, an
    /// automatic bus edges forward at walking pace. This is most of how a bus moves
    /// in stop-and-go traffic: ease off the brake, roll up a few metres, brake again.
    /// The brake overpowers it, and it fades out by <see cref="idleCreepSpeedKmh"/>.
    /// </summary>
    void ApplyIdleCreep(bool driveAllowed, int driveWheelCount)
    {
        if (!driveAllowed || ThrottlePedal > 0.02f || BrakePedal > 0.05f || inputLocked || DoorBrakeHolding) return;
        float direction = transmissionData.currentGear < 0 ? -1f : 1f;
        float speedInGearDirection = Vector3.Dot(rb.linearVelocity, transform.forward) * 3.6f * direction;
        float force = CreepForce(rb.mass, Physics.gravity.magnitude, idleCreepGrade, speedInGearDirection, idleCreepSpeedKmh);
        if (force <= 0f) return;
        foreach (var wheel in driveWheels)
            if (wheel != null) wheel.motorTorque += direction * force * wheel.radius / driveWheelCount;
    }

    /// <summary>Creep force (N): enough to hold <paramref name="gradeCapacity"/> at rest, fading to zero at the creep speed.</summary>
    public static float CreepForce(float mass, float gravity, float gradeCapacity, float speedInGearDirectionKmh, float creepSpeedKmh)
    {
        float fade = Mathf.Clamp01(1f - speedInGearDirectionKmh / Mathf.Max(0.5f, creepSpeedKmh));
        return Mathf.Max(0f, mass) * Mathf.Max(0f, gravity) * Mathf.Max(0f, gradeCapacity) * fade;
    }

    /// <summary>Drive torque left during a gear change: dips at the shift, recovers over its duration.</summary>
    public static float ShiftTorqueFactor(float remainingSeconds, float durationSeconds, float depth)
    {
        if (durationSeconds <= 0f || remainingSeconds <= 0f) return 1f;
        return 1f - Mathf.Clamp01(depth) * Mathf.Clamp01(remainingSeconds / durationSeconds);
    }

    /// <summary>Moves a pedal toward the driver's demand at a limited rate.</summary>
    public static float StepPedal(float current, float demand, float deltaTime, float riseSeconds, float fallSeconds)
    {
        demand = Mathf.Clamp01(demand);
        float seconds = demand > current ? riseSeconds : fallSeconds;
        if (seconds <= 0f) return demand;
        return Mathf.MoveTowards(current, demand, deltaTime / seconds);
    }

    /// <summary>
    /// Air-brake pressure: a quick first stage up to <paramref name="initialPressure"/>,
    /// a slower climb to full, and a quick release.
    /// </summary>
    public static float StepBrakePressure(float current, float demand, float deltaTime, float initialPressure,
        float initialSeconds, float fullSeconds, float releaseSeconds)
    {
        demand = Mathf.Clamp01(demand);
        if (demand <= current)
            return releaseSeconds <= 0f ? demand : Mathf.MoveTowards(current, demand, deltaTime / releaseSeconds);

        float stage = Mathf.Clamp01(initialPressure);
        float rate = current < stage
            ? (initialSeconds <= 0f ? float.PositiveInfinity : stage / initialSeconds)
            : (fullSeconds <= 0f ? float.PositiveInfinity : (1f - stage) / fullSeconds);
        float next = Mathf.MoveTowards(current, demand, rate * deltaTime);
        // Do not let one step carry the fast first stage past its own ceiling.
        if (current < stage && next > stage && fullSeconds > 0f) next = Mathf.Min(next, stage);
        return next;
    }

    /// <summary>Engine drag at the wheels (Nm): crank drag above idle, multiplied through the selected gear.</summary>
    public static float EngineBrakeWheelTorque(float rpm, float idleRpm, float maxRpm, float crankTorqueAtMax,
        float gearRatio, float differentialRatio)
    {
        float revs = Mathf.InverseLerp(idleRpm, maxRpm, rpm);
        return Mathf.Max(0f, crankTorqueAtMax) * revs * Mathf.Abs(gearRatio) * Mathf.Max(0f, differentialRatio);
    }

    void UpdatePedals()
    {
        if (inputLocked)
        {
            ThrottlePedal = BrakePedal = 0f;
            return;
        }
        float dt = Time.fixedDeltaTime;
        ThrottlePedal = StepPedal(ThrottlePedal, throttleInput, dt, throttleRiseSeconds, throttleFallSeconds);
        BrakePedal = StepBrakePressure(BrakePedal, brakeInput, dt, brakeInitialPressure,
            brakeInitialSeconds, brakeFullPressureSeconds, brakeReleaseSeconds);
    }

    void ManualShift(bool up)
    {
        int before = transmissionData.currentGear;
        if (up) transmissionData.ShiftUp(); else transmissionData.ShiftDown();
        if (transmissionData.currentGear != before) shiftDipTimer = shiftTorqueDipSeconds;
    }

    /// <summary>
    /// Sizes suspension for the actual vehicle mass. The imported four-wheel
    /// prefabs previously used car-strength springs, allowing a 12-ton chassis
    /// to bottom out on its BoxCollider and stall against the road.
    /// </summary>
    public void ConfigureSuspensionForVehicleMass()
    {
        int wheelCount = CountWheels(allWheels);
        if (rb == null || wheelCount == 0) return;

        float loadPerWheel = rb.mass * Physics.gravity.magnitude / wheelCount;
        foreach (WheelCollider wheel in allWheels)
        {
            if (wheel == null) continue;
            float desiredCompression = Mathf.Max(0.06f, wheel.suspensionDistance * 0.45f);
            float requiredSpring = Mathf.Clamp(loadPerWheel / desiredCompression, 60000f, 320000f);
            JointSpring spring = wheel.suspensionSpring;
            spring.spring = Mathf.Max(spring.spring, requiredSpring);
            // Damp the supported chassis mass, not the much lighter wheel.
            spring.damper = Mathf.Max(spring.damper, 2f * Mathf.Sqrt(spring.spring * rb.mass / wheelCount) * 0.65f);
            spring.targetPosition = Mathf.Clamp(spring.targetPosition, 0.45f, 0.6f);
            wheel.suspensionSpring = spring;
        }
        // Configure substeps once and recalculate loads after mass/COM changes.
        foreach (WheelCollider wheel in allWheels)
            if (wheel != null) { wheel.ConfigureVehicleSubsteps(5f, 12, 15); wheel.ResetSprungMasses(); break; }
    }

    bool HasGroundedDriveWheel()
    {
        if (driveWheels == null) return false;
        foreach (WheelCollider wheel in driveWheels)
            if (wheel != null && wheel.isGrounded) return true;
        return false;
    }

    public static int CountWheels(WheelCollider[] wheels)
    {
        int count = 0;
        if (wheels != null) foreach (var wheel in wheels) if (wheel != null) count++;
        return count;
    }

    void ApplyBrakes()
    {
        int count = CountWheels(allWheels);
        if (count == 0) return;
        if (absBrakePressure == null || absBrakePressure.Length != allWheels.Length)
        {
            absBrakePressure = new float[allWheels.Length];
            for (int i = 0; i < absBrakePressure.Length; i++) absBrakePressure[i] = 1f;
        }
        float baseBrake = maxBrakeTorque * (ServiceBrakeInterlock ? 1f : Mathf.Max(Mathf.Clamp01(BrakePedal), Mathf.Clamp01(AssistBrakeFloor))) * brakeEffectiveness * Mathf.Clamp01(BrakeWearFactor) / count;
        for (int i = 0; i < allWheels.Length; i++)
        {
            WheelCollider wheel = allWheels[i];
            if (wheel == null) continue;
            float pressureTarget = 1f;
            if (DriverAssistsActive && baseBrake > 0f && currentSpeedKmh > 5f && wheel.GetGroundHit(out WheelHit hit))
            {
                float slip = Mathf.Abs(hit.forwardSlip);
                if (slip > 0.28f)
                    pressureTarget = Mathf.Lerp(1f, 0.55f, Mathf.InverseLerp(0.28f, 0.8f, slip));
            }
            // ABS releases pressure quickly when a tyre starts to lock, then
            // reapplies it more slowly as the tyre regains grip.
            float pressureRate = pressureTarget < absBrakePressure[i] ? 18f : 3.5f;
            absBrakePressure[i] = Mathf.MoveTowards(absBrakePressure[i], pressureTarget,
                pressureRate * Time.fixedDeltaTime);
            wheel.brakeTorque = baseBrake * absBrakePressure[i];
        }
    }

    /// <summary>
    /// Bus stop brake: doors open, (nearly) stopped and no throttle. Keeps idle creep
    /// from rolling the bus away from the kerb while passengers board.
    /// </summary>
    public bool DoorBrakeHolding
    {
        get
        {
            if (!doorBrake || currentSpeedKmh > 3f || throttleInput > 0.05f) return false;
            PassengerManager passengers = PassengerManager.Instance;
            return passengers != null && passengers.doorsOpen &&
                   (passengers.busController == null || passengers.busController == this);
        }
    }

    bool DriverAssistsActive => SettingsManager.Instance == null || SettingsManager.Instance.Current.drivingAssists;

    /// <summary>
    /// Section 3.4: automatic retarder engagement on descents. When the bus is
    /// rolling downhill steeper than the threshold and above the minimum speed,
    /// the retarder engages without driver input so the bus does not overspeed.
    /// Only an auto-engaged retarder is auto-released: a retarder the driver
    /// switched on stays on, including on level road.
    /// </summary>
    void UpdateAutoRetarder()
    {
        bool onDescent = currentSpeedKmh > autoRetarderMinSpeedKmh && CurrentRoadGrade < autoRetarderEngageGrade;
        bool descentOver = currentSpeedKmh <= autoRetarderMinSpeedKmh * 0.5f ||
                           CurrentRoadGrade > autoRetarderEngageGrade + 0.02f;

        if (descentOver) retarderAutoSuppressed = false;

        if (!retarderActive && onDescent && !retarderAutoSuppressed)
        {
            retarderActive = true;
            retarderAutoEngaged = true;
            // Downhill speed control: hold the speed the descent started at rather
            // than dragging the bus down to a crawl at full retarder torque.
            retarderHoldKmh = currentSpeedKmh;
        }
        else if (retarderActive && retarderAutoEngaged && descentOver)
        {
            retarderActive = false;
            retarderAutoEngaged = false;
        }
    }

    /// <summary>
    /// Wheel torque of a hydrodynamic retarder: full <paramref name="strength"/>
    /// from <paramref name="fullEffectKmh"/> up, fading linearly to zero at a
    /// standstill. Pure, so the curve can be tested.
    /// </summary>
    public static float RetarderWheelTorque(float strength, float speedKmh, float fullEffectKmh)
        => Mathf.Max(0f, strength) * Mathf.Clamp01(Mathf.Abs(speedKmh) / Mathf.Max(1f, fullEffectKmh));

    /// <summary>
    /// Share of retarder torque the automatic downhill control applies: none
    /// 2 km/h below the held speed, all of it 4 km/h above, so the bus settles
    /// just above the speed it started the descent at.
    /// </summary>
    public static float AutoRetarderShare(float speedKmh, float holdKmh)
        => Mathf.Clamp01((speedKmh - holdKmh + 2f) / 6f);

    void ApplyRetarder()
    {
        int count = CountWheels(driveWheels);
        if (count == 0 || ThrottlePedal > 0.02f) return;
        // Engine braking only above idle, so it never fights idle creep at rest.
        float resistance = EngineBrakeWheelTorque(currentRPM, engineData.idleRPM, engineData.maxRPM,
            engineBrakeCrankTorque, transmissionData.GetCurrentRatio(), transmissionData.differentialRatio);
        if (retarderActive)
        {
            float share = retarderAutoEngaged ? AutoRetarderShare(currentSpeedKmh, retarderHoldKmh) : RetarderStageShare(retarderStage);
            resistance += share * RetarderWheelTorque(retarderStrength, currentSpeedKmh, retarderFullEffectKmh);
        }
        // Passive brakes oppose wheel rotation in both forward and reverse and cannot propel the bus.
        foreach (var wheel in driveWheels)
            if (wheel != null) wheel.brakeTorque += resistance / count;
    }

    void ApplyParkingBrake()
    {
        if (!parkingBrakeActive || rearWheels == null) return;
        foreach (var wheel in rearWheels)
            if (wheel != null) wheel.brakeTorque = Mathf.Max(wheel.brakeTorque, maxBrakeTorque);
    }

    /// <summary>
    /// Modern bus behaviour: asking for drive releases the park brake. A route
    /// starts with the bus parked in a depot bay ("release park brake and proceed"),
    /// and the brake also gates throttle completely, so a player who never finds
    /// the park-brake control was simply stuck in the bay. The manual P toggle still
    /// works, and the brake is never released while the service brake is applied or
    /// the bus is already rolling.
    /// </summary>
    void UpdateParkingBrakeRelease()
    {
        if (ShouldReleaseParkingBrake(throttleInput, brakeInput, currentSpeedKmh)) SetParkingBrake(false);
    }

    /// <summary>
    /// The release rule on its own, so it can be stated and tested without a
    /// physics step: the driver is asking for drive, is not braking, is not already
    /// rolling, and nothing else (fuel, service interlock, the option itself) holds
    /// the bus.
    /// </summary>
    public bool ShouldReleaseParkingBrake(float throttle, float brake, float speedKmh)
        => releaseParkingBrakeOnThrottle && parkingBrakeActive
           && throttle > 0.05f && brake <= 0.05f && speedKmh <= 1f
           && !FuelDepleted && !ServiceBrakeInterlock;

    void UpdateBrakeFade()
    {
        float rate = BrakePedal > 0.5f && currentSpeedKmh > 1f
            ? maxBrakeHeat / 60f * Mathf.Clamp01(BrakePedal) : -maxBrakeHeat / 60f;

        // Section 3.4: brake fade on descents. Holding the service brake on a
        // downhill builds heat faster, so a long descent can fade the brakes
        // unless the driver uses the retarder instead.
        if (BrakePedal > 0.5f && CurrentRoadGrade < descentBrakeFadeGrade)
            rate *= descentBrakeFadeMultiplier;

        brakeHeat = Mathf.Clamp(brakeHeat + rate * Time.fixedDeltaTime, 0f, Mathf.Max(1f, maxBrakeHeat));
        brakeEffectiveness = Mathf.Lerp(1f, 0.7f, brakeHeat / Mathf.Max(1f, maxBrakeHeat));
    }

    void UpdateRPM()
    {
        float rpm = 0f;
        int count = CountWheels(driveWheels);
        if (driveWheels != null) foreach (var wheel in driveWheels)
            if (wheel != null) rpm += Mathf.Abs(wheel.rpm);
        currentRPM = Mathf.Clamp(rpm / Mathf.Max(1, count) * Mathf.Abs(transmissionData.GetCurrentRatio())
            * transmissionData.differentialRatio, engineData.idleRPM, engineData.maxRPM);
    }

    public static Vector2 AckermannAngles(float angle, float wheelbase, float track)
    {
        if (Mathf.Abs(angle) < 0.001f) return Vector2.zero;
        float radius = Mathf.Max(0.1f, wheelbase) / Mathf.Tan(Mathf.Abs(angle) * Mathf.Deg2Rad);
        float inner = Mathf.Atan(Mathf.Max(0.1f, wheelbase) / Mathf.Max(0.1f, radius - track * 0.5f)) * Mathf.Rad2Deg;
        float outer = Mathf.Atan(Mathf.Max(0.1f, wheelbase) / (radius + track * 0.5f)) * Mathf.Rad2Deg;
        return angle > 0f ? new Vector2(outer, inner) : new Vector2(-inner, -outer);
    }

    void ApplySteering()
    {
        float limit = SafeSteeringLimit(maxSteerAngle, wheelbase, currentSpeedKmh);
        float smoothed = Mathf.Lerp(currentSteerAngle, limit * Mathf.Clamp(steerInput, -1f, 1f),
            1f - Mathf.Pow(1f - Mathf.Clamp01(steerSpeed), Time.fixedDeltaTime / 0.02f));
        // The steering box sets a top rate on top of the smoothing.
        currentSteerAngle = Mathf.MoveTowards(currentSteerAngle, smoothed, maxSteerRateDegPerSec * Time.fixedDeltaTime);
        Vector2 angles = AckermannAngles(currentSteerAngle, wheelbase, trackWidth);
        if (steerWheels == null) return;
        // AckermannAngles returns (left, right). Pick each wheel's side from where it
        // actually sits, so an inspector array in a different order still steers the
        // inner wheel further. Wheels on the centreline fall back to array order.
        for (int i = 0; i < steerWheels.Length; i++)
        {
            WheelCollider wheel = steerWheels[i];
            if (wheel == null) continue;
            float lateral = transform.InverseTransformPoint(wheel.transform.position).x;
            bool left = Mathf.Abs(lateral) > 0.05f ? lateral < 0f : i % 2 == 0;
            wheel.steerAngle = left ? angles.x : angles.y;
        }
    }

    /// <summary>Lateral acceleration, m/s², the speed-sensitive steering limit allows.</summary>
    public const float MaxSteeringLateralAccel = 3f;

    public static float SafeSteeringLimit(float parkingAngle, float axleDistance, float speedKmh)
    {
        // Limit commanded lateral acceleration to about 0.3 g, what a city bus
        // driver uses through a junction. Retain the full parking angle at walking
        // speed instead of allowing 30-degree turns at urban traffic speeds, which
        // can overturn a tall bus. The old 0.2 g left a 15 m turning circle at
        // 20 km/h, wider than the junctions the routes take.
        float speed = Mathf.Abs(speedKmh) / 3.6f;
        float dynamicLimit = Mathf.Atan(MaxSteeringLateralAccel * Mathf.Max(1f, axleDistance) /
            Mathf.Max(1f, speed * speed)) * Mathf.Rad2Deg;
        return Mathf.Min(Mathf.Abs(parkingAngle), dynamicLimit);
    }

    void ApplyAntiRoll()
    {
        if (allWheels == null) return;
        for (int i = 0; i + 1 < allWheels.Length; i += 2)
            ApplyAntiRollPair(allWheels[i], allWheels[i + 1]);
    }

    void ApplyAntiRollPair(WheelCollider left, WheelCollider right)
    {
        if (left == null || right == null) return;
        WheelHit hitL, hitR;
        float travelL = 1f, travelR = 1f;

        bool groundedL = left.GetGroundHit(out hitL);
        bool groundedR = right.GetGroundHit(out hitR);

        if (groundedL)
            travelL = (-left.transform.InverseTransformPoint(hitL.point).y
                      - left.radius) / Mathf.Max(0.001f, left.suspensionDistance);

        if (groundedR)
            travelR = (-right.transform.InverseTransformPoint(hitR.point).y
                      - right.radius) / Mathf.Max(0.001f, right.suspensionDistance);

        float force = (Mathf.Clamp(travelL, 0f, 1f) - Mathf.Clamp(travelR, 0f, 1f)) * antiRollForce;

        if (groundedL)
            rb.AddForceAtPosition(left.transform.up * -force, left.transform.position);
        if (groundedR)
            rb.AddForceAtPosition(right.transform.up * force, right.transform.position);
    }

    void ApplyAerodynamics()
    {
        // Dedicated component owns drag when present; retain compatibility with existing prefabs.
        if (TryGetComponent<AerodynamicsSystem>(out var aerodynamics) && aerodynamics.enabled) return;
        rb.AddForce(AerodynamicsSystem.DragForce(rb.linearVelocity, dragCoefficient, frontalArea, airDensity));
    }

    public void SetSteerInput(float value)
    {
        mobileSteering = inputLocked ? 0f : Mathf.Clamp(value, -1f, 1f);
        steerInput = mobileSteering;
    }

    public void SetMobileInput(float throttle, float brake, float steering)
    {
        // Refuse at the source as well as in Update/FixedUpdate: a control cluster
        // that writes after the bus's own Update must not be able to push the
        // pedals while the loading card is up.
        mobileThrottle = inputLocked ? 0f : Mathf.Clamp01(throttle);
        mobileBrake = inputLocked ? 0f : Mathf.Clamp01(brake);
        SetSteerInput(steering);
        throttleInput = mobileThrottle;
        brakeInput = mobileBrake;
    }
    public void SetParkingBrake(bool active) { parkingBrakeActive = active; }
    public void SelectReverse(bool reverse)
    {
        if (transmissionData != null && currentSpeedKmh < 1f)
            transmissionData.currentGear = reverse ? -1 : 0;
    }

    public void ToggleRetarder()
    {
        retarderActive = !retarderActive;
        // Either way the driver now owns the retarder. Switching it off mid-descent
        // holds the auto logic back until that descent is over.
        retarderAutoSuppressed = !retarderActive && retarderAutoEngaged;
        retarderAutoEngaged = false;
    }

    public void HonkHorn()
    {
        // Not every bus is set up with a horn source: give it the synthesised one.
        if (hornAudio == null)
        {
            var hornObject = new GameObject("Horn");
            hornObject.transform.SetParent(transform, false);
            hornObject.transform.localPosition = new Vector3(0f, 1f, vehicleLength * 0.45f);
            hornAudio = hornObject.AddComponent<AudioSource>();
            hornAudio.playOnAwake = false;
            hornAudio.spatialBlend = 0.6f;
        }
        if (hornAudio.clip == null)
            hornAudio.clip = SoundLibrary.GetOr(SoundLibrary.HornBus,
                ProceduralAudio.ToClip("BusHorn", ProceduralAudio.CarHorn(0.7f, 277f, 349f, 0.8f), false));
        hornAudio.Play();
    }

    public bool HornSounding => hornAudio != null && hornAudio.isPlaying;

    /// <summary>The retarder as the driver sees it: 0 off, or the stalk stage 1-3 it is applying.</summary>
    public int RetarderLevel => retarderActive ? (retarderAutoEngaged ? 3 : Mathf.Clamp(retarderStage, 1, 3)) : 0;

    /// <summary>Share of full retarder torque at a stalk stage: a third per stage.</summary>
    public static float RetarderStageShare(int stage) => Mathf.Clamp(stage, 0, 3) / 3f;

    /// <summary>
    /// Sets the retarder stalk: 0 releases it, 1-3 engages it at that stage. Like
    /// <see cref="ToggleRetarder"/>, the driver then owns it and the downhill
    /// automatic stays out of the way.
    /// </summary>
    public void SetRetarderLevel(int level)
    {
        level = Mathf.Clamp(level, 0, 3);
        if (level > 0) retarderStage = level;
        bool active = level > 0;
        retarderAutoSuppressed = !active && retarderAutoEngaged;
        retarderActive = active;
        retarderAutoEngaged = false;
    }

    public void RequestKneelingSuspension(bool active)
    {
        kneelingSuspensionActive = active;
    }

    public void ApplyBusSpec(BusSpec spec)
    {
        if (spec == null)
            return;

        maxSteerAngle = Mathf.Max(1f, spec.maxSteerAngle);
        steerSpeed = Mathf.Max(0.01f, spec.steerSpeed);
        centerOfMassY = spec.centerOfMassY;
        antiRollForce = Mathf.Max(0f, spec.antiRollForce);
        maxBrakeTorque = Mathf.Max(0f, spec.maxBrakeTorque);
        retarderStrength = Mathf.Max(0f, spec.retarderStrength);
        dragCoefficient = Mathf.Max(0f, spec.dragCoefficient);
        frontalArea = Mathf.Max(0.1f, spec.frontalArea);
        airDensity = Mathf.Max(0.1f, spec.airDensity);
        vehicleLength = Mathf.Max(1f, spec.bodyLengthMeters > 0f ? spec.bodyLengthMeters : 12f);
        vehicleWidth = Mathf.Max(1f, spec.bodyWidthMeters > 0f ? spec.bodyWidthMeters : 2.55f);

        // The participant caches the bus's body size. Refresh it after the spec
        // changes so following and passing rules use the real model.
        if (TryGetComponent(out TrafficParticipant participant))
            participant.RefreshOwner();

        if (rb == null)
            rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.mass = Mathf.Max(1f, spec.rigidbodyMassKg);
            rb.centerOfMass = new Vector3(0f, centerOfMassY, 0f);
            ConfigureSuspensionForVehicleMass();
        }

        ApplyRuntimeEngine(spec.engineProfile);
        ApplyRuntimeTransmission(spec.transmissionProfile);

        BusUpgradeModifiers modifiers = UpgradeManager.EnsureExists().GetModifiers(spec.busId);
        ApplyUpgradeModifiers(modifiers);

        if (replaceModelFromSpec && spec.modelPrefab != null)
            ReplaceModel(spec.modelPrefab);
    }

    public void ApplyUpgradeModifiers(BusUpgradeModifiers modifiers)
    {
        maxBrakeTorque *= Mathf.Max(0.01f, modifiers.brakeTorque);
        steerSpeed *= Mathf.Max(0.01f, modifiers.steeringResponse);

        if (engineData == null || Mathf.Approximately(modifiers.engineTorque, 1f))
            return;

        AnimationCurve source = engineData.torqueCurve;
        if (source == null)
            return;

        Keyframe[] keys = source.keys;
        float multiplier = Mathf.Max(0.01f, modifiers.engineTorque);
        for (int i = 0; i < keys.Length; i++)
        {
            keys[i].value *= multiplier;
            keys[i].inTangent *= multiplier;
            keys[i].outTangent *= multiplier;
        }
        engineData.torqueCurve = new AnimationCurve(keys);
    }

    void ApplyRuntimeEngine(EngineSystem source)
    {
        if (runtimeEngineInstance != null)
            Destroy(runtimeEngineInstance);

        runtimeEngineInstance = source != null ? Instantiate(source) : null;
        engineData = runtimeEngineInstance != null ? runtimeEngineInstance : source;
        if (engineData != null)
            currentRPM = Mathf.Max(350f, engineData.idleRPM);
    }

    void ApplyRuntimeTransmission(TransmissionSystem source)
    {
        if (runtimeTransmissionInstance != null)
            Destroy(runtimeTransmissionInstance);

        runtimeTransmissionInstance = source != null ? Instantiate(source) : null;
        transmissionData = runtimeTransmissionInstance != null ? runtimeTransmissionInstance : source;
        if (transmissionData != null)
            transmissionData.currentGear = 0;
    }

    void ReplaceModel(GameObject modelPrefab)
    {
        Transform parent = modelRoot != null ? modelRoot : transform;
        if (activeModelInstance != null)
            Destroy(activeModelInstance);

        activeModelInstance = Instantiate(modelPrefab, parent);
        ImportedVehicleVisualRepair.DisableEmbeddedCameras(activeModelInstance.transform);
        activeModelInstance.transform.localPosition = Vector3.zero;
        activeModelInstance.transform.localRotation = Quaternion.identity;
        activeModelInstance.transform.localScale = Vector3.one;
    }

    void CaptureModelRootBasePosition()
    {
        if (modelRoot != null)
        {
            modelRootBaseLocalPosition = modelRoot.localPosition;
            modelRootPositionCaptured = true;
        }
    }

    void UpdateKneelingSuspension()
    {
        if (allWheels == null) return;
        if (originalSuspensionTargets == null || originalSuspensionTargets.Length != allWheels.Length)
        {
            originalSuspensionTargets = new float[allWheels.Length];
            for (int i = 0; i < allWheels.Length; i++)
                if (allWheels[i] != null) originalSuspensionTargets[i] = allWheels[i].suspensionSpring.targetPosition;
        }
        for (int i = 0; i < allWheels.Length; i++)
        {
            var wheel = allWheels[i];
            if (wheel == null) continue;
            var spring = wheel.suspensionSpring;
            float drop = kneelingSuspensionActive ? kneelingDropMeters / Mathf.Max(0.01f, wheel.suspensionDistance) : 0f;
            float target = Mathf.Lerp(spring.targetPosition, Mathf.Clamp01(originalSuspensionTargets[i] + drop), Time.fixedDeltaTime * kneelingLerpSpeed);
            if (!Mathf.Approximately(target, spring.targetPosition))
            {
                spring.targetPosition = target;
                wheel.suspensionSpring = spring;
            }
        }
    }

    void UpdateKneelingVisuals(float deltaTime)
    {
        if (modelRoot == null || CountWheels(allWheels) > 0)
            return;

        if (!modelRootPositionCaptured)
            CaptureModelRootBasePosition();

        Vector3 targetLocal = modelRootBaseLocalPosition + Vector3.down * (kneelingSuspensionActive ? kneelingDropMeters : 0f);
        modelRoot.localPosition = Vector3.Lerp(modelRoot.localPosition, targetLocal, deltaTime * kneelingLerpSpeed);
    }
}
