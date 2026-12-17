using UnityEngine;

/// <summary>
/// How a road vehicle may move, shared by both traffic tiers.
///
/// Traffic used to move straight at its steering point and turn the body after it
/// at a fixed rate, so whenever the point swung - a junction, a lane change, the
/// kerb rail - the car slid along a line it was not facing. Worse, near the end of
/// a link the point collapsed onto the stop line and a car waiting there spun on
/// the spot towards its lane offset: the "cars driving sideways" seen at every
/// junction. These rules make a car behave like one: it travels the way it faces,
/// it can only turn while it is rolling, never tighter than its turning circle
/// and never harder than its tyres grip, and its steering point carries on into
/// the next road instead of stopping at the junction.
/// </summary>
public static class VehicleKinematics
{
    /// <summary>Sideways acceleration dry tyres hold, about 0.7 g.</summary>
    public const float LateralGrip = 7f;
    /// <summary>Yaw rate a car may use to creep round when its line is behind it (a dead-end turn).</summary>
    public const float CreepYawRate = .45f;

    /// <summary>Tightest turning circle radius, kerb to kerb, for a body this long.</summary>
    public static float MinTurnRadius(float lengthMeters) => Mathf.Max(5f, lengthMeters * .9f);

    /// <summary>
    /// Fastest a vehicle can turn at this speed: its turning circle at low speed,
    /// its tyre grip at high speed, and nothing at all while it stands still.
    /// </summary>
    public static float MaxYawRate(float speedMs, float lengthMeters, float grip = LateralGrip)
    {
        float speed = Mathf.Abs(speedMs);
        if (speed < .05f) return 0f;
        return Mathf.Min(speed / MinTurnRadius(lengthMeters), grip / speed);
    }

    /// <summary>
    /// Turns <paramref name="heading"/> towards <paramref name="desired"/> for one
    /// step, no faster than <see cref="MaxYawRate"/>. A line far behind the body is
    /// a dead-end turn, which a rolling car may creep round a little faster.
    /// </summary>
    public static Vector3 SteerHeading(Vector3 heading, Vector3 desired, float speedMs, float lengthMeters,
        float responsiveness, float dt)
    {
        heading.y = 0f;
        desired.y = 0f;
        if (heading.sqrMagnitude < 1e-6f) return desired.sqrMagnitude > 1e-6f ? desired.normalized : Vector3.forward;
        heading.Normalize();
        if (desired.sqrMagnitude < 1e-6f || dt <= 0f) return heading;
        desired.Normalize();

        float error = Vector3.SignedAngle(heading, desired, Vector3.up) * Mathf.Deg2Rad;
        float limit = MaxYawRate(speedMs, lengthMeters);
        if (Mathf.Abs(error) > 1.75f && Mathf.Abs(speedMs) > .3f) limit = Mathf.Max(limit, CreepYawRate);
        float rate = Mathf.Clamp(error * Mathf.Max(.1f, responsiveness), -limit, limit);
        float step = rate * dt;
        if (Mathf.Abs(step) > Mathf.Abs(error)) step = error;
        return Quaternion.AngleAxis(step * Mathf.Rad2Deg, Vector3.up) * heading;
    }

    /// <summary>
    /// The steering point <paramref name="lookahead"/> metres beyond
    /// <paramref name="alongMeters"/> on the current lane. When that runs past the
    /// end of the lane it continues onto <paramref name="next"/>, so a car turns
    /// through a junction on a curve rather than homing in on the stop line.
    /// </summary>
    public static Vector3 PursuitPoint(LaneFrame current, float alongMeters, float lookahead, LaneFrame next)
    {
        float reach = Mathf.Max(0f, alongMeters) + Mathf.Max(0f, lookahead);
        if (reach <= current.Length || !next.IsValid)
            return current.Start + current.Direction * Mathf.Min(current.Length, reach);
        return next.Start + next.Direction * Mathf.Min(next.Length, reach - current.Length);
    }

    /// <summary>Signed metres past the end line of a lane (negative before it).</summary>
    public static float PastEnd(LaneFrame frame, Vector3 position)
    {
        Vector3 flat = position - frame.End;
        flat.y = 0f;
        return Vector3.Dot(flat, frame.Direction);
    }

    /// <summary>
    /// Kerb weight in kilograms for a traffic body of this class and size. A
    /// rigidbody left at Unity's default 1 kg bounced off the 12-tonne bus like a
    /// toy and shrugged off every other knock.
    /// </summary>
    public static float MassFor(AIVehicleController.VehicleType type, float lengthMeters, float widthMeters)
    {
        float length = Mathf.Max(1f, lengthMeters);
        float footprint = length * Mathf.Max(1f, widthMeters);
        switch (type)
        {
            case AIVehicleController.VehicleType.Motorcycle: return 230f;
            case AIVehicleController.VehicleType.Truck: return Mathf.Clamp(5200f * length / 6.4f, 3000f, 16000f);
            case AIVehicleController.VehicleType.Bus: return Mathf.Clamp(4200f * length / 8.5f, 3200f, 14000f);
            case AIVehicleController.VehicleType.Emergency: return Mathf.Clamp(170f * footprint, 1800f, 4500f);
            default: return Mathf.Clamp(160f * footprint, 950f, 2700f);
        }
    }

    /// <summary>
    /// The change of speed, in m/s, a collision impulse gives a body of this mass:
    /// what decides whether a knock is a scrape or a crash for the driver.
    /// </summary>
    public static float ImpactDeltaV(Vector3 impulse, float mass) => impulse.magnitude / Mathf.Max(1f, mass);

    /// <summary>A knock above this change of speed stops the driver: a crash, not a scrape.</summary>
    public const float CrashDeltaV = 1.6f;
}
