using UnityEngine;

/// <summary>
/// How a traffic driver behaves. Real streets are not a fleet of identical
/// robots: some drivers crawl and leave a long gap, most go with the flow, and a
/// few speed, tailgate, run the amber and will not let a bus pull out.
/// </summary>
public enum DriverTemperament
{
    /// <summary>Under the limit, long gap, slow off the line, stops on amber, always lets the bus out.</summary>
    Cautious,
    /// <summary>Goes with the flow at the limit. Usually lets the bus out.</summary>
    Relaxed,
    /// <summary>A little over the limit, short gap, quick off the line, pushes the amber.</summary>
    Assertive,
    /// <summary>Speeds, tailgates, runs the amber (some run the first second of red), rarely yields, honks.</summary>
    Aggressive
}

/// <summary>
/// One driver's tunables. Every value is a scale or threshold applied where the
/// controllers use their own numbers, never written into them, so a body that is
/// recycled into a new car with a new driver cannot compound the old one, and
/// vehicle policies (bus handling) keep working underneath.
/// </summary>
[System.Serializable]
public struct DriverProfile
{
    public DriverTemperament temperament;
    [Tooltip("Cruise speed as a fraction of the road limit.")]
    public float speedFactor;
    [Tooltip("Scales the bumper gap kept behind a leader.")]
    public float gapScale;
    [Tooltip("Scales how hard the car pulls away.")]
    public float accelScale;
    [Tooltip("Seconds between the way ahead clearing and the car moving off.")]
    public float launchReactionSeconds;
    [Tooltip("Deceleration (m/s²) the driver will accept to stop for an amber. Lower = runs more ambers.")]
    public float amberStopDecel;
    [Tooltip("Seconds into a red this driver will still cross if already committed and close. 0 = never.")]
    public float redGraceSeconds;
    [Tooltip("Lets the player's bus pull out in front.")]
    public bool yieldsToBus;
    [Tooltip("Scales how readily the driver starts an overtake.")]
    public float overtakeEagerness;
    [Tooltip("Seconds stuck behind the bus before honking. Infinity = never.")]
    public float hornPatienceSeconds;

    /// <summary>The profile a car had before drivers varied: steady, at the limit, polite.</summary>
    public static DriverProfile Default => DriverBehaviour.Create(DriverTemperament.Relaxed, 0);

    public bool IsValid => speedFactor > 0f && gapScale > 0f && accelScale > 0f;
}

/// <summary>
/// Pure driver rules shared by the near-field controller and the spline tier, so
/// a car keeps its personality when it changes tier and the rules can be tested
/// without a scene.
/// </summary>
public static class DriverBehaviour
{
    public const float MinSpeedFactor = 0.75f;
    public const float MaxSpeedFactor = 1.3f;

    // ── Temperament mix by time of day ──────────────────────────────────────
    // Off-peak daytime: mostly relaxed. Rush hour: impatience goes up, so more
    // assertive and aggressive drivers. Late night: empty roads bring out the
    // speeders, while the cautious share stays.
    static readonly float[] DaytimeMix = { 0.22f, 0.50f, 0.20f, 0.08f };
    static readonly float[] RushMix    = { 0.12f, 0.38f, 0.32f, 0.18f };
    static readonly float[] NightMix   = { 0.18f, 0.34f, 0.23f, 0.25f };

    /// <summary>
    /// Share of each temperament (Cautious, Relaxed, Assertive, Aggressive) at
    /// a minute of the day. Sums to 1.
    /// </summary>
    public static float[] TemperamentMix(float minutesOfDay)
    {
        float rush = RushWeight(minutesOfDay);
        float night = NightWeight(minutesOfDay);
        var mix = new float[4];
        float sum = 0f;
        for (int i = 0; i < 4; i++)
        {
            float day = Mathf.Lerp(DaytimeMix[i], RushMix[i], rush);
            mix[i] = Mathf.Lerp(day, NightMix[i], night);
            sum += mix[i];
        }
        for (int i = 0; i < 4; i++) mix[i] /= sum;
        return mix;
    }

    /// <summary>0..1 closeness to the 07:30 and 17:30 rush peaks.</summary>
    public static float RushWeight(float minutesOfDay, float morning = 450f, float evening = 1050f, float width = 80f)
    {
        float m = (minutesOfDay % 1440f + 1440f) % 1440f;
        float a = Circular(m, morning) / width;
        float b = Circular(m, evening) / width;
        return Mathf.Max(Mathf.Exp(-0.5f * a * a), Mathf.Exp(-0.5f * b * b));
    }

    /// <summary>1 from 23:00 to 04:00, 0 from 06:00 to 21:00, eased between.</summary>
    public static float NightWeight(float minutesOfDay) => RealismRules.NightWeight(minutesOfDay);

    static float Circular(float a, float b) { float d = Mathf.Abs(a - b) % 1440f; return Mathf.Min(d, 1440f - d); }

    /// <summary>
    /// Picks a temperament from the time-of-day mix with a 0..1 roll. Heavy and
    /// public-service vehicles are calmer: a bus or truck is never aggressive and
    /// an assertive roll becomes relaxed. Emergency vehicles are assertive.
    /// </summary>
    public static DriverTemperament PickTemperament(float roll01, float minutesOfDay,
        AIVehicleController.VehicleType type)
    {
        if (type == AIVehicleController.VehicleType.Emergency) return DriverTemperament.Assertive;

        float[] mix = TemperamentMix(minutesOfDay);
        float roll = Mathf.Clamp01(roll01);
        var picked = DriverTemperament.Aggressive;
        float cumulative = 0f;
        for (int i = 0; i < mix.Length; i++)
        {
            cumulative += mix[i];
            if (roll < cumulative) { picked = (DriverTemperament)i; break; }
        }

        if (type == AIVehicleController.VehicleType.Bus || type == AIVehicleController.VehicleType.Truck)
        {
            if (picked == DriverTemperament.Aggressive) picked = DriverTemperament.Assertive;
            else if (picked == DriverTemperament.Assertive) picked = DriverTemperament.Relaxed;
        }
        return picked;
    }

    /// <summary>
    /// A driver of this temperament. <paramref name="seed"/> jitters every value
    /// inside the temperament's band, so two aggressive drivers are not clones.
    /// Deterministic for a seed.
    /// </summary>
    public static DriverProfile Create(DriverTemperament temperament, int seed)
    {
        float r(int salt) => Hash01(seed, salt);
        var p = new DriverProfile { temperament = temperament };
        switch (temperament)
        {
            case DriverTemperament.Cautious:
                p.speedFactor = Mathf.Lerp(0.80f, 0.93f, r(1));
                p.gapScale = Mathf.Lerp(1.35f, 1.7f, r(2));
                p.accelScale = Mathf.Lerp(0.65f, 0.8f, r(3));
                p.launchReactionSeconds = Mathf.Lerp(1.1f, 1.8f, r(4));
                p.amberStopDecel = Mathf.Lerp(4.5f, 5.5f, r(5));
                p.redGraceSeconds = 0f;
                p.yieldsToBus = r(6) < 0.95f;
                p.overtakeEagerness = Mathf.Lerp(0.4f, 0.6f, r(7));
                p.hornPatienceSeconds = float.PositiveInfinity;
                break;
            case DriverTemperament.Relaxed:
                p.speedFactor = Mathf.Lerp(0.95f, 1.04f, r(1));
                p.gapScale = Mathf.Lerp(0.95f, 1.15f, r(2));
                p.accelScale = Mathf.Lerp(0.9f, 1.05f, r(3));
                p.launchReactionSeconds = Mathf.Lerp(0.7f, 1.1f, r(4));
                p.amberStopDecel = Mathf.Lerp(3.0f, 3.8f, r(5));
                p.redGraceSeconds = 0f;
                p.yieldsToBus = r(6) < 0.75f;
                p.overtakeEagerness = Mathf.Lerp(0.85f, 1.1f, r(7));
                p.hornPatienceSeconds = Mathf.Lerp(14f, 22f, r(8));
                break;
            case DriverTemperament.Assertive:
                p.speedFactor = Mathf.Lerp(1.04f, 1.14f, r(1));
                p.gapScale = Mathf.Lerp(0.7f, 0.85f, r(2));
                p.accelScale = Mathf.Lerp(1.1f, 1.25f, r(3));
                p.launchReactionSeconds = Mathf.Lerp(0.45f, 0.7f, r(4));
                p.amberStopDecel = Mathf.Lerp(1.8f, 2.5f, r(5));
                p.redGraceSeconds = 0f;
                p.yieldsToBus = r(6) < 0.3f;
                p.overtakeEagerness = Mathf.Lerp(1.25f, 1.5f, r(7));
                p.hornPatienceSeconds = Mathf.Lerp(6f, 10f, r(8));
                break;
            default: // Aggressive
                p.speedFactor = Mathf.Lerp(1.14f, 1.28f, r(1));
                p.gapScale = Mathf.Lerp(0.5f, 0.65f, r(2));
                p.accelScale = Mathf.Lerp(1.25f, 1.4f, r(3));
                p.launchReactionSeconds = Mathf.Lerp(0.25f, 0.45f, r(4));
                p.amberStopDecel = Mathf.Lerp(0.9f, 1.4f, r(5));
                // Not every aggressive driver runs a red. Those that do only take
                // the first second, which the junction's all-red clearance covers.
                p.redGraceSeconds = r(9) < 0.4f ? Mathf.Lerp(0.6f, 1.0f, r(10)) : 0f;
                p.yieldsToBus = r(6) < 0.05f;
                p.overtakeEagerness = Mathf.Lerp(1.6f, 2.0f, r(7));
                p.hornPatienceSeconds = Mathf.Lerp(2f, 4f, r(8));
                break;
        }
        return p;
    }

    /// <summary>Picks a temperament for the time of day and builds the driver.</summary>
    public static DriverProfile Roll(float roll01, int seed, float minutesOfDay,
        AIVehicleController.VehicleType type)
        => Create(PickTemperament(roll01, minutesOfDay, type), seed);

    /// <summary>Cruise factor clamped to what any driver will actually do.</summary>
    public static float ClampSpeedFactor(float factor) => Mathf.Clamp(factor, MinSpeedFactor, MaxSpeedFactor);

    // ── Signals ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Whether this driver stops for the signal ahead.
    /// Green: go. Amber: stop when the stop is gentle enough for this driver, go
    /// when it would need harder braking than they accept (or than the car can do).
    /// A car that is stationary never moves off on amber. Red: stop, except a
    /// red-runner who is already close and moving in the first instant of red.
    /// The caller latches a "go" so a driver who committed on amber does not
    /// brake inside the junction when the lamp turns red under them.
    /// </summary>
    public static bool MustStopForSignal(TrafficLight.LightState state, float secondsInState,
        float distanceToStopLine, float speedMs, DriverProfile driver, float maxBrakeMs2)
    {
        if (state == TrafficLight.LightState.Green) return false;
        if (speedMs < 0.5f) return true;
        // Over the line at speed: the car is in the junction and clears it. Over the
        // line at a crawl is a stop that overshot by a few centimetres, not a licence
        // to roll through the red.
        if (distanceToStopLine <= 0f) return speedMs < 3f;

        float needed = speedMs * speedMs / (2f * Mathf.Max(0.1f, distanceToStopLine));
        if (state == TrafficLight.LightState.Amber)
        {
            if (needed > Mathf.Max(0.5f, maxBrakeMs2) * 0.9f) return false;
            return needed <= Mathf.Max(0.1f, driver.amberStopDecel);
        }

        // Red.
        bool runner = driver.redGraceSeconds > 0f && secondsInState <= driver.redGraceSeconds &&
                      speedMs > 4f && distanceToStopLine < speedMs * 1.5f;
        return !runner;
    }

    // ── The player's bus pulling out ─────────────────────────────────────────

    /// <summary>
    /// True when the player's bus, ahead and to the side of this car, is pulling
    /// into its lane: moving slowly, not already in the lane, and closing on the
    /// lane line. This reads the movement; <see cref="IsBusSignallingIntoLane"/> reads the indicator.
    /// Positions and velocities are planar world values.
    /// </summary>
    public static bool IsBusMergingAhead(Vector3 carPosition, Vector3 carForward,
        Vector3 busPosition, Vector3 busVelocity, float busLength, float laneHalfWidth)
    {
        Vector3 forward = Flat(carForward);
        if (forward.sqrMagnitude < 1e-4f) return false;
        forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward);

        Vector3 offset = Flat(busPosition - carPosition);
        float ahead = Vector3.Dot(offset, forward);
        float lateral = Vector3.Dot(offset, right);
        float half = Mathf.Max(1f, busLength) * 0.5f;

        // The bus's rear must be ahead of the car's nose region, and not far off.
        if (ahead + half < 2f || ahead - half > 40f) return false;
        float absLateral = Mathf.Abs(lateral);
        if (absLateral < laneHalfWidth * 0.8f || absLateral > laneHalfWidth + 6f) return false;

        Vector3 velocity = Flat(busVelocity);
        float speed = velocity.magnitude;
        if (speed < 0.4f || speed > 30f / 3.6f) return false;

        // Positive when the bus is moving toward this car's lane line.
        float closing = -Mathf.Sign(lateral) * Vector3.Dot(velocity, right);
        return closing > 0.2f;
    }

    /// <summary>
    /// True when the player's bus, waiting or creeping ahead and to the side of this
    /// car and facing the same way, has its indicator on toward this car's lane:
    /// the signal a driver sees before the bus moves. <paramref name="busSignal"/>
    /// is -1 left, 1 right, 0 none.
    /// </summary>
    public static bool IsBusSignallingIntoLane(Vector3 carPosition, Vector3 carForward,
        Vector3 busPosition, Vector3 busForward, Vector3 busVelocity, float busLength, float laneHalfWidth, int busSignal)
    {
        if (busSignal == 0) return false;
        Vector3 forward = Flat(carForward), busHeading = Flat(busForward);
        if (forward.sqrMagnitude < 1e-4f || busHeading.sqrMagnitude < 1e-4f) return false;
        forward.Normalize(); busHeading.Normalize();
        if (Vector3.Dot(forward, busHeading) < 0.7f) return false;
        if (Flat(busVelocity).magnitude > 30f / 3.6f) return false;

        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Vector3 offset = Flat(busPosition - carPosition);
        float ahead = Vector3.Dot(offset, forward);
        float lateral = Vector3.Dot(offset, right);
        float half = Mathf.Max(1f, busLength) * 0.5f;
        if (ahead + half < 2f || ahead - half > 40f) return false;
        float absLateral = Mathf.Abs(lateral);
        if (absLateral < laneHalfWidth * 0.8f || absLateral > laneHalfWidth + 6f) return false;

        // A bus on this car's left must signal right to come across, and vice versa.
        int towardCar = lateral < 0f ? 1 : -1;
        return busSignal == towardCar;
    }

    /// <summary>
    /// Whether this driver lets the bus out. A signal wins over most drivers who
    /// would otherwise keep going; the aggressive ones still refuse.
    /// </summary>
    public static bool YieldsToBus(DriverProfile driver, bool busSignalling)
        => driver.yieldsToBus || (busSignalling && driver.temperament != DriverTemperament.Aggressive);

    /// <summary>How long a driver holds back for a signalling bus that does not move.</summary>
    public static float SignalPatienceSeconds(DriverProfile driver) => driver.temperament switch
    {
        DriverTemperament.Cautious => 10f,
        DriverTemperament.Relaxed => 7f,
        DriverTemperament.Assertive => 4f,
        _ => 2f,
    };

    // ── Passing a stopped bus or matatu ─────────────────────────────────────

    /// <summary>Seconds a driver sits behind a stopped bus before going round it.</summary>
    public static float PassStoppedPatienceSeconds(DriverProfile driver) => driver.temperament switch
    {
        DriverTemperament.Cautious => 9f,
        DriverTemperament.Relaxed => 5f,
        DriverTemperament.Assertive => 3f,
        _ => 1.5f,
    };

    /// <summary>
    /// Clear oncoming road needed ahead to go round a stopped vehicle: the length of
    /// the pass itself, plus the distance an oncoming car covers while this car is
    /// out of its lane (moving across, alongside, and back). An aggressive driver
    /// accepts a gap a cautious one would not. Metres.
    /// </summary>
    public static float OncomingClearanceMeters(DriverProfile driver, float passLengthMeters,
        float passSpeedMs, float oncomingSpeedMs)
    {
        float margin = driver.temperament switch
        {
            DriverTemperament.Cautious => 1.35f,
            DriverTemperament.Relaxed => 1.1f,
            DriverTemperament.Assertive => 0.9f,
            _ => 0.7f,
        };
        float outOfLaneSeconds = Mathf.Max(0f, passLengthMeters) / Mathf.Max(1f, passSpeedMs) + 2.5f;
        return Mathf.Max(0f, passLengthMeters) + outOfLaneSeconds * Mathf.Max(0f, oncomingSpeedMs) * margin;
    }

    /// <summary>
    /// Road length a pass needs: the gap to the stopped vehicle, its length and this
    /// car's, and room to pull back in ahead of it. Metres.
    /// </summary>
    public static float PassLengthMeters(float gapMeters, float obstructionLength, float ownLength)
        => Mathf.Max(0f, gapMeters) + Mathf.Max(1f, obstructionLength) + Mathf.Max(1f, ownLength) + 6f;

    /// <summary>
    /// Lateral shift from this car's lane line onto the first oncoming lane of a
    /// two-way road, given this link's lane offsets (signed, same frame).
    /// </summary>
    public static float OncomingLaneShift(float ownLaneOffset, float innerLaneOffset)
        => -ownLaneOffset - innerLaneOffset;

    // ── Signalling ───────────────────────────────────────────────────────────

    /// <summary>Signed turn at a junction: positive to the right, negative to the left, degrees.</summary>
    public static float SignedTurnAngle(Vector3 incoming, Vector3 outgoing)
    {
        incoming.y = 0f; outgoing.y = 0f;
        if (incoming.sqrMagnitude < 1e-4f || outgoing.sqrMagnitude < 1e-4f) return 0f;
        return Vector3.SignedAngle(incoming, outgoing, Vector3.up);
    }

    /// <summary>
    /// The indicator a driver shows: a lane change under way wins (toward the new
    /// line), otherwise a real turn at the coming junction once close enough to
    /// matter. -1 left, 1 right, 0 none.
    /// </summary>
    public static int SignalFor(float lateralMoveMeters, float signedTurnDegrees, float metersToJunction, float speedKmh)
    {
        if (Mathf.Abs(lateralMoveMeters) > 0.3f) return lateralMoveMeters > 0f ? 1 : -1;
        if (Mathf.Abs(signedTurnDegrees) < 30f) return 0;
        float signalFrom = Mathf.Max(30f, speedKmh / 3.6f * 3f);
        return metersToJunction <= signalFrom ? (signedTurnDegrees > 0f ? 1 : -1) : 0;
    }

    /// <summary>Whether a driver stuck behind the bus has run out of patience.</summary>
    public static bool ShouldHonk(DriverProfile driver, float secondsStuck)
        => !float.IsInfinity(driver.hornPatienceSeconds) && secondsStuck >= driver.hornPatienceSeconds;

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    static float Hash01(int seed, int salt)
    {
        unchecked
        {
            uint h = (uint)seed * 0x9E3779B1u + (uint)salt * 0x85EBCA77u + 0x165667B1u;
            h ^= h >> 15; h *= 0x2C1B3C6Du;
            h ^= h >> 12; h *= 0x297A2D39u;
            h ^= h >> 15;
            return (h & 0xFFFFFF) / (float)0xFFFFFF;
        }
    }
}
