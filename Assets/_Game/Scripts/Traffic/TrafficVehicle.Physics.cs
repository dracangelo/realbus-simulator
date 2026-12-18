using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The vehicle as a physical body, used near the player's bus: a rigid body of
/// the class's real mass on four raycast wheels with spring-damper suspension, an
/// anti-roll bar and tyres limited by a friction circle. The driver steers it
/// along its path by pure pursuit and drives and brakes it through the tyres, so
/// it skids when the road is slippery and is shoved, spun or stopped dead when
/// something hits it.
/// </summary>
public partial class TrafficVehicle
{
    bool crashed, wrecked;
    float crashUntil, flippedSeconds;

    readonly Vector3[] wheelLocal = new Vector3[4];
    readonly float[] compression = new float[4];
    readonly float[] wheelLoad = new float[4];
    readonly bool[] wheelGrounded = new bool[4];
    readonly RaycastHit[] wheelHit = new RaycastHit[4];
    float springRate, damperRate, restCompression, rayLength, wheelRadius, travel, wheelbase, maxSteer, steer;

    /// <summary>True for the seconds after a real collision, when it stops with its hazards on.</summary>
    public bool IsCrashed => crashed;
    /// <summary>On its side or roof, or knocked off its road for good: waiting to be cleared away.</summary>
    public bool IsWrecked => wrecked;
    /// <summary>The front-wheel steering angle, degrees, for visuals.</summary>
    public float SteerDegrees => steer * Mathf.Rad2Deg;

    void ConfigureWheels()
    {
        wheelbase = VehicleSpecs.Wheelbase(Class, Length);
        wheelRadius = VehicleSpecs.WheelRadius(Class, Length);
        travel = VehicleSpecs.SuspensionTravel(Class);
        float corner = Mass * .25f;
        springRate = VehicleDynamics.SpringRate(corner, VehicleSpecs.SuspensionFrequency(Class));
        damperRate = VehicleDynamics.DamperRate(corner, springRate, .4f);
        restCompression = corner * VehicleSpecs.Gravity / springRate;
        rayLength = wheelRadius + restCompression;
        // A motorcycle keeps itself upright; give it a stable stance the rider provides.
        float track = Class == VehicleClass.Motorcycle ? .35f : Mathf.Max(.4f, Width * .5f - .22f);
        float half = wheelbase * .5f;
        wheelLocal[0] = new Vector3(-track, wheelRadius, half);
        wheelLocal[1] = new Vector3(track, wheelRadius, half);
        wheelLocal[2] = new Vector3(-track, wheelRadius, -half);
        wheelLocal[3] = new Vector3(track, wheelRadius, -half);
        maxSteer = VehicleSpecs.MaxSteerDegrees(Class) * Mathf.Deg2Rad;
    }

    /// <summary>
    /// Makes the vehicle a physical body (near the bus) or moves it straight along
    /// its path again (far away). A crashed or wrecked vehicle stays physical.
    /// </summary>
    public void SetPhysical(bool physical)
    {
        if (!begun || body == null) return;
        if (physical && tier == Tier.Kinematic) EnterPhysical();
        else if (!physical && tier == Tier.Physical && CanLeavePhysics()) ExitPhysical();
    }

    /// <summary>
    /// The kinematic tier puts a body back on its lane line, pointing along it. Only
    /// a car already driving straight down its lane can take that without its
    /// corners swinging into whatever is beside it, so a car still sorting itself
    /// out after a knock stays a physical body until it has settled.
    /// </summary>
    bool CanLeavePhysics()
    {
        if (crashed || wrecked || Time.time < crashUntil + 8f || !HasRoute) return false;
        if (Mathf.Abs(lateral - laneShift) > .5f) return false;
        return Vector3.Angle(Flat(transform.forward), path.TangentAt(s)) < 8f;
    }

    /// <summary>
    /// Road-edge walls are there for the player's bus. A physical traffic car keeps
    /// to its lanes and is told to pass through them, so an edge mapped slightly
    /// into a lane cannot stop it dead.
    /// </summary>
    void IgnoreNearbyKerbs()
    {
        if (box == null || Time.time < nextKerbScan) return;
        nextKerbScan = Time.time + .5f;
        int count = Physics.OverlapSphereNonAlloc(transform.position, 28f, kerbScan, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider kerb = kerbScan[i];
            if (kerb == null || kerb.attachedRigidbody != null || !RoadKerb.Is(kerb)) continue;
            if (ignoredKerbs.Add(kerb.GetHashCode())) Physics.IgnoreCollision(box, kerb, true);
        }
    }

    const float StanleyGain = 1.6f;
    float nextDriftReport;
    /// <summary>Physical cars found well off their intended line, for diagnostics.</summary>
    public static int DriftReports { get; private set; }
    public static string LastDriftReport { get; private set; }
    float nextKerbScan;
    readonly HashSet<int> ignoredKerbs = new HashSet<int>();
    static readonly Collider[] kerbScan = new Collider[128];

    void EnterPhysical()
    {
        tier = Tier.Physical;
        body.isKinematic = false;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.linearVelocity = (HasRoute ? path.TangentAt(s) : transform.forward) * speed;
        body.angularVelocity = Vector3.zero;
        // Pairs ignored earlier lapse when either collider is switched off (pooling,
        // streamed tiles), so start the kerb list afresh.
        ignoredKerbs.Clear();
        nextKerbScan = 0f;
        IgnoreNearbyKerbs();
        for (int i = 0; i < 4; i++) compression[i] = restCompression;
        steer = 0f;
        nextThink = 0f;
    }

    void ExitPhysical()
    {
        if (body != null)
        {
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.None;
        }
        tier = Tier.Kinematic;
        if (!HasRoute) return;
        s = path.Project(transform.position, s, 10f, 10f, out lateral);
        laneShift = Mathf.Clamp(lateral, -4f, 4f);
        lateral = laneShift;
        ProbeGround(true);
    }

    void FixedUpdate()
    {
        if (!begun || tier != Tier.Physical || body == null || body.isKinematic || !HasRoute) return;
        float dt = Time.fixedDeltaTime;
        s = path.Project(body.position, s, 8f, 16f, out lateral);
        IgnoreNearbyKerbs();
        if (!crashed && Mathf.Abs(lateral - laneShift) > 1.2f && Time.time > nextDriftReport)
        {
            nextDriftReport = Time.time + 5f;
            DriftReports++;
            LastDriftReport = $"{name} off its line by {lateral - laneShift:F2} (lateral={lateral:F2} shift={laneShift:F2} target={lateralTarget:F2}) " +
                $"speed={speed:F1} steer={steer * Mathf.Rad2Deg:F0} yawErr={Vector3.SignedAngle(path.TangentAt(s), Flat(transform.forward), Vector3.up):F0} " +
                $"s={s:F1}/{path.Length:F0} piece={path.PieceAt(s)} link={CurrentFrom}->{CurrentTo} lane={CurrentLane} stop={stopReason} at {transform.position}";
        }
        Vector3 forward = transform.forward;
        float forwardSpeed = Vector3.Dot(body.linearVelocity, forward);
        speed = Mathf.Max(0f, forwardSpeed);
        UpdateCrashState(dt);
        Think(dt);
        MoveLaneShift(dt);
        MaintainRoute();
        Drive(dt, forward);
    }

    void Drive(float dt, Vector3 forward)
    {
        // Steering: Stanley tracking of the line it means to drive. The lane-change
        // drift of that line (laneShift easing towards lateralTarget) is fed in as
        // extra heading, so a lane change is a smooth diagonal, not a lurch.
        float lookahead = Mathf.Clamp(3.5f + speed * .8f, 5f, 22f);
        float shiftAhead = Mathf.MoveTowards(laneShift, lateralTarget, LateralRate * lookahead / Mathf.Max(2f, speed));
        float wanted = 0f;
        if (!crashed && !wrecked)
        {
            Vector3 tangent = path.TangentAt(s);
            float headingError = Vector3.SignedAngle(Flat(forward), tangent, Vector3.up) * Mathf.Deg2Rad +
                                 Mathf.Atan((shiftAhead - laneShift) / lookahead);
            float preview = s + Mathf.Clamp(speed * .25f, .3f, 2.5f); // the steering takes a moment to act
            wanted = VehicleDynamics.StanleySteer(headingError, lateral - laneShift, speed,
                path.SignedCurvatureAt(preview), wheelbase, StanleyGain, maxSteer);
        }
        steer = Mathf.MoveTowards(steer, wanted, 1.4f * dt);

        var surface = RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Asphalt, RoadConditions.Current, speed * 3.6f);
        float tyreGrip = surface.grip > 0f ? surface.grip : 1f;
        float slide = surface.slideRatio > 0f ? surface.slideRatio : .75f;

        // Suspension.
        int grounded = 0;
        Vector3 up = transform.up;
        for (int i = 0; i < 4; i++)
        {
            Vector3 origin = transform.TransformPoint(wheelLocal[i]);
            if (!TryGround(origin, -up, rayLength, out wheelHit[i]))
            {
                wheelGrounded[i] = false;
                compression[i] = 0f;
                wheelLoad[i] = 0f;
                continue;
            }
            wheelGrounded[i] = true;
            grounded++;
            float x = Mathf.Clamp(rayLength - wheelHit[i].distance, 0f, restCompression + travel);
            float xRate = (x - compression[i]) / dt;
            compression[i] = x;
            float load = VehicleDynamics.SuspensionForce(x, xRate, springRate, damperRate);
            float bump = restCompression + travel * .6f;
            if (x > bump) load += springRate * 4f * (x - bump);
            wheelLoad[i] = load;
        }
        if (grounded == 0) return;
        AntiRoll(0, 1);
        AntiRoll(2, 3);

        // Drive and brakes: the driver's acceleration, plus what holds it on a hill.
        float total = Mass * command - Mass * Vector3.Dot(Physics.gravity, forward);
        bool hold = command <= 0f && speed < .3f;
        float share = total / grounded;
        float corner = Mass * .25f;
        Quaternion steering = Quaternion.AngleAxis(steer * Mathf.Rad2Deg, up);

        for (int i = 0; i < 4; i++)
        {
            if (!wheelGrounded[i]) continue;
            RaycastHit hit = wheelHit[i];
            Vector3 origin = transform.TransformPoint(wheelLocal[i]);
            float load = Mathf.Max(0f, wheelLoad[i]);
            body.AddForceAtPosition(up * load, origin);

            Vector3 normal = hit.normal;
            Vector3 wheelForward = i < 2 ? steering * forward : forward;
            wheelForward = Vector3.ProjectOnPlane(wheelForward, normal).normalized;
            Vector3 wheelRight = Vector3.Cross(normal, wheelForward);
            Vector3 v = body.GetPointVelocity(hit.point);
            float lateralSpeed = Vector3.Dot(v, wheelRight);
            float rolling = Vector3.Dot(v, wheelForward);

            float fy = VehicleDynamics.LateralForce(lateralSpeed, corner, load, tyreGrip, slide, dt);
            float fx = hold ? VehicleDynamics.BrakeForce(float.MaxValue, rolling, corner, dt)
                : share >= 0f ? share
                : VehicleDynamics.BrakeForce(-share, rolling, corner, dt);
            fx = VehicleDynamics.LongitudinalForce(fx, fy, load, tyreGrip);
            // Tyre forces act at the hub, which keeps a cornering car from tripping over its own wheels.
            body.AddForceAtPosition(wheelForward * fx + wheelRight * fy, origin);
        }
    }

    void AntiRoll(int left, int right)
    {
        if (!wheelGrounded[left] || !wheelGrounded[right]) return;
        float transfer = (compression[left] - compression[right]) * springRate * .6f;
        wheelLoad[left] += transfer;
        wheelLoad[right] -= transfer;
    }

    void UpdateCrashState(float dt)
    {
        if (transform.up.y < .45f) flippedSeconds += dt; else flippedSeconds = 0f;
        if (flippedSeconds > 2.5f && !wrecked) { wrecked = true; crashed = true; }
        if (!crashed || wrecked || Time.time < crashUntil) return;
        // Back on its road and pointing the right way: drive on. Otherwise it waits to be cleared.
        bool onRoad = Mathf.Abs(lateral) < 4.5f && Vector3.Angle(Flat(transform.forward), path.TangentAt(s)) < 50f;
        if (!onRoad) { wrecked = true; return; }
        crashed = false;
        laneShift = Mathf.Clamp(lateral, -2.5f, 2.5f);
        lateralTarget = 0f;
    }

    void OnCollisionEnter(Collision collision)
    {
        if (!begun || tier != Tier.Physical) return;
        float deltaV = VehicleDynamics.ImpactDeltaV(collision.impulse.magnitude, Mass);
        bool withPlayer = collision.rigidbody != null && collision.rigidbody.GetComponent<BusController>() != null;
        if (deltaV < VehicleDynamics.CrashDeltaV)
        {
            if (withPlayer && deltaV > .5f) TrafficHorn.TryHonk(transform.position, false, Seed);
            return;
        }
        if (!crashed)
        {
            var other = collision.collider;
            var otherCar = other.attachedRigidbody != null ? other.attachedRigidbody.GetComponent<TrafficVehicle>() : null;
            Vector3 closest = other.ClosestPoint(transform.position);
            Vector3 laneCentre = path.OffsetPoint(s, laneShift);
            Vector3 toHit = closest - laneCentre; toHit.y = 0f;
            Transform road = other.transform.parent != null ? other.transform.parent.parent : null;
            LastCrashReport = $"{name} hit {other.name} [{(road != null ? road.name : "-")}] hitFromLane={Vector3.Dot(toHit, path.RightAt(s)):F2} ({(otherCar != null ? (otherCar.IsPhysical ? "physical car" : "kinematic car") : other.attachedRigidbody != null ? "body" : "static")}) " +
                $"dv={deltaV:F1} speed={speed:F1} lateral={lateral:F2} lane={CurrentLane} overtake={overtake} shifting={IsShiftingLane} " +
                $"stop={stopReason} piece={path.PieceAt(s)} at {transform.position}";
        }
        Crash(deltaV, withPlayer);
    }

    /// <summary>What the most recent crash hit, for diagnostics and soak runs.</summary>
    public static string LastCrashReport { get; private set; }

    /// <summary>A real collision: stop, hazards on, and stay put while it is sorted out.</summary>
    public void Crash(float deltaV, bool withPlayer)
    {
        if (!crashed) CrashesThisSession++;
        crashed = true;
        crashUntil = Mathf.Max(crashUntil, Time.time + VehicleDynamics.CrashSeconds(deltaV));
        overtake = OvertakeState.None;
        overtakeTarget = null;
        pendingLane = -1;
        laneShift = lateralTarget = Mathf.Clamp(lateral, -4f, 4f);
        if (withPlayer) TrafficHorn.TryHonk(transform.position, true, Seed);
    }
}
