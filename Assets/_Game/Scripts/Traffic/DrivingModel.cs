using UnityEngine;

/// <summary>
/// The Intelligent Driver Model (Treiber, Hennecke and Helbing, 2000): the
/// standard model of how a driver follows the car ahead. It accelerates towards
/// a desired speed, keeps a safe time gap, and brakes in proportion to how fast
/// the gap is closing, so a queue forms and dissolves the way real traffic does.
/// A red light or a stop line is the same thing as a stationary car ahead.
/// </summary>
public static class Idm
{
    const float Delta = 4f;

    /// <summary>
    /// Acceleration, m/s², for a driver at speed <paramref name="v"/> wanting
    /// <paramref name="v0"/>, with <paramref name="gap"/> metres of clear road to
    /// the obstacle ahead closing at <paramref name="approachRate"/> m/s.
    /// Pass <see cref="float.PositiveInfinity"/> as the gap for a free road.
    /// </summary>
    public static float Acceleration(float v, float v0, float gap, float approachRate,
        float maxAccel, float comfortBraking, float timeHeadway, float minGap)
    {
        v = Mathf.Max(0f, v);
        float a = Mathf.Max(.1f, maxAccel);
        float b = Mathf.Max(.1f, comfortBraking);
        float free = v0 <= .1f ? -1f - v : 1f - Mathf.Pow(v / v0, Delta);
        if (float.IsPositiveInfinity(gap)) return a * free;

        float desiredGap = minGap + Mathf.Max(0f, v * timeHeadway + v * approachRate / (2f * Mathf.Sqrt(a * b)));
        float ratio = desiredGap / Mathf.Max(gap, .05f);
        return a * (free - ratio * ratio);
    }

    /// <summary>Acceleration to come to rest at a line <paramref name="distance"/> metres ahead.</summary>
    public static float StopAt(float v, float v0, float distance, float maxAccel, float comfortBraking,
        float timeHeadway)
        => Acceleration(v, v0, distance, v, maxAccel, comfortBraking, timeHeadway * .5f, .5f);

    /// <summary>
    /// The speed at which a driver following at <paramref name="gap"/> metres is in
    /// equilibrium: neither accelerating nor braking. Used to start a spawned car
    /// at a speed that fits the traffic it appears in.
    /// </summary>
    public static float EquilibriumSpeed(float v0, float gap, float timeHeadway, float minGap)
    {
        if (float.IsPositiveInfinity(gap)) return v0;
        float lo = 0f, hi = Mathf.Max(.1f, v0);
        for (int i = 0; i < 24; i++)
        {
            float mid = (lo + hi) * .5f;
            float free = 1f - Mathf.Pow(mid / v0, Delta);
            float ratio = (minGap + mid * timeHeadway) / Mathf.Max(gap, .05f);
            if (free - ratio * ratio > 0f) lo = mid; else hi = mid;
        }
        return lo;
    }
}

/// <summary>
/// MOBIL, "Minimizing Overall Braking Induced by Lane changes" (Kesting, Treiber
/// and Helbing, 2007): a driver changes lane when it gains them more than a
/// threshold, after counting the braking it would force on others (weighted by
/// politeness), and never when it would make the car behind in the new lane brake
/// harder than is safe.
/// </summary>
public static class Mobil
{
    /// <summary>
    /// Whether to change lane. Accelerations are the IDM values for each driver
    /// before and after the change. <paramref name="bias"/> is the legal pull
    /// towards a lane (keep to the kerb lane unless overtaking).
    /// </summary>
    public static bool ShouldChange(float selfNow, float selfAfter,
        float newFollowerNow, float newFollowerAfter, float oldFollowerNow, float oldFollowerAfter,
        float politeness, float threshold, float bias, float safeBraking, out float incentive)
    {
        incentive = float.NegativeInfinity;
        if (newFollowerAfter < -Mathf.Abs(safeBraking)) return false;
        incentive = selfAfter - selfNow
            + politeness * ((newFollowerAfter - newFollowerNow) + (oldFollowerAfter - oldFollowerNow))
            + bias;
        return incentive > threshold;
    }

    /// <summary>The safety half of MOBIL on its own: a gap is safe when the car behind need not brake harder than this.</summary>
    public static bool IsSafe(float newFollowerAfter, float safeBraking) => newFollowerAfter >= -Mathf.Abs(safeBraking);
}

/// <summary>
/// The rules of the road the traffic follows, as pure decisions: what to do at
/// an amber light, whether a gap in priority traffic is big enough, whether an
/// overtake can be finished before oncoming traffic arrives, and how fast a bend
/// can be taken. Kept free of scene objects so every rule is unit-tested.
/// </summary>
public static class TrafficRules
{
    /// <summary>Distance, metres, a driver needs to stop from <paramref name="v"/> braking at <paramref name="braking"/>.</summary>
    public static float StoppingDistance(float v, float braking, float reactionTime = 0f)
        => Mathf.Max(0f, v) * Mathf.Max(0f, reactionTime) + v * v / (2f * Mathf.Max(.1f, braking));

    /// <summary>
    /// At a red light a driver always stops, unless physics says they cannot:
    /// the light changed when they were already too close to stop even braking hard.
    /// </summary>
    public static bool CanStopBefore(float v, float distanceToLine, float maxBraking)
        => StoppingDistance(v, maxBraking) <= distanceToLine + .5f;

    /// <summary>
    /// At amber the law asks a driver to stop unless it is unsafe to: they stop if
    /// they can do it without braking harder than about one and a half times their
    /// normal braking; otherwise they carry on through.
    /// </summary>
    public static bool StopForAmber(float v, float distanceToLine, float comfortBraking, float reactionTime)
    {
        if (v < .5f) return true;
        float room = distanceToLine - v * Mathf.Max(0f, reactionTime);
        if (room <= .5f) return false;
        return v * v / (2f * room) <= comfortBraking * 1.6f;
    }

    /// <summary>Seconds until a vehicle reaches a point <paramref name="distance"/> metres away; infinite if it is not coming.</summary>
    public static float TimeToArrive(float distance, float speed)
    {
        if (distance <= 0f) return 0f;
        if (speed < .5f) return float.PositiveInfinity;
        return distance / speed;
    }

    /// <summary>A driver joining or crossing priority traffic goes only when the gap is at least their critical gap.</summary>
    public static bool GapAccepted(float secondsUntilConflict, float criticalGap)
        => secondsUntilConflict >= criticalGap;

    /// <summary>
    /// Seconds and distance an overtake takes: the driver accelerates from
    /// <paramref name="vSelf"/> towards <paramref name="vMax"/> until it has gained
    /// the gap behind, both bodies and a safe gap ahead on the car being passed.
    /// Returns infinity when it cannot gain at all within the limit.
    /// </summary>
    public static float OvertakeSeconds(float vSelf, float vLead, float gapBehind, float leadLength,
        float selfLength, float accel, float vMax, out float distanceTravelled)
    {
        distanceTravelled = 0f;
        float gapAhead = Mathf.Max(6f, vLead * 1f);
        float needed = Mathf.Max(0f, gapBehind) + leadLength + selfLength + gapAhead;
        float v = Mathf.Max(0f, vSelf);
        float gained = 0f;
        const float step = .1f;
        for (float t = 0f; t < 25f; t += step)
        {
            v = Mathf.Min(vMax, v + accel * step);
            gained += (v - vLead) * step;
            distanceTravelled += v * step;
            if (gained >= needed) return t + step;
        }
        distanceTravelled = float.PositiveInfinity;
        return float.PositiveInfinity;
    }

    /// <summary>
    /// The opposing lane is clear for an overtake when an oncoming vehicle
    /// <paramref name="oncomingDistance"/> metres ahead cannot reach the point where
    /// the overtaker returns to its lane until a safety margin after it has done so.
    /// </summary>
    public static bool OncomingClear(float overtakeSeconds, float overtakeDistance,
        float oncomingDistance, float oncomingSpeed, float marginSeconds = 3f)
    {
        if (float.IsPositiveInfinity(overtakeSeconds)) return false;
        float oncomingTravel = Mathf.Max(0f, oncomingSpeed) * (overtakeSeconds + marginSeconds);
        return oncomingDistance > overtakeDistance + oncomingTravel + 15f;
    }

    /// <summary>
    /// Whether overtaking a vehicle on a two-way road is worth it at all: it must be
    /// clearly slower than the overtaker wants to go and than the limit allows, so
    /// the pass can be made without speeding.
    /// </summary>
    public static bool WorthOvertaking(float leadSpeed, float desiredSpeed, float speedLimit)
        => leadSpeed < desiredSpeed - 3f && leadSpeed < speedLimit * .8f;

    /// <summary>The highest speed a bend of this curvature (1/radius) can be taken at.</summary>
    public static float CurveSpeed(float curvature, float lateralAcceleration)
        => curvature < 1e-4f ? float.PositiveInfinity : Mathf.Sqrt(Mathf.Max(.1f, lateralAcceleration) / curvature);

    /// <summary>The speed from which a driver can still slow to <paramref name="targetSpeed"/> over <paramref name="distance"/> metres.</summary>
    public static float SpeedToSlowTo(float targetSpeed, float distance, float braking)
        => Mathf.Sqrt(targetSpeed * targetSpeed + 2f * Mathf.Max(.1f, braking) * Mathf.Max(0f, distance));

    /// <summary>
    /// How important a road is, for priority at junctions without lights: the
    /// faster and wider road is the major road and the side road gives way.
    /// </summary>
    public static float RoadRank(float speedLimitKmh, int totalLanes)
        => speedLimitKmh + 10f * Mathf.Max(1, totalLanes);

    /// <summary>An approach must give way when another approach outranks it by a clear margin.</summary>
    public static bool IsMinorApproach(float myRank, float highestOtherRank)
        => highestOtherRank > myRank + 4f;
}
