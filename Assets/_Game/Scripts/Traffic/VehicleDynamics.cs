using UnityEngine;

/// <summary>
/// The physics of a traffic vehicle near the bus, as pure functions: a
/// spring-damper suspension per wheel, tyres whose grip is limited by the
/// friction circle (so a car can brake or turn hard, but not both at once, and
/// skids when pushed past it, on wet roads sooner), pure-pursuit steering, and
/// rolling and air resistance. The body itself is a Unity rigidbody with the
/// vehicle's real mass, so collisions are resolved by the physics engine and a
/// 12 t bus shoves a 1.3 t car, not the other way round.
/// </summary>
public static class VehicleDynamics
{
    /// <summary>Spring rate, N/m, for one corner carrying <paramref name="cornerMass"/> at <paramref name="frequencyHz"/>.</summary>
    public static float SpringRate(float cornerMass, float frequencyHz)
    {
        float w = 2f * Mathf.PI * Mathf.Max(.2f, frequencyHz);
        return Mathf.Max(1f, cornerMass) * w * w;
    }

    /// <summary>Damper rate, N·s/m, for a damping ratio (0.3–0.5 is a road car).</summary>
    public static float DamperRate(float cornerMass, float springRate, float dampingRatio)
        => 2f * Mathf.Clamp(dampingRatio, 0f, 2f) * Mathf.Sqrt(Mathf.Max(1f, springRate) * Mathf.Max(1f, cornerMass));

    /// <summary>
    /// Force the suspension pushes the body up with. A spring can only push: a
    /// wheel in the air gives no force, and a damper never pulls the body down
    /// onto the road harder than the spring is holding it up.
    /// </summary>
    public static float SuspensionForce(float compression, float compressionSpeed, float springRate, float damperRate)
    {
        if (compression <= 0f) return 0f;
        return Mathf.Max(0f, springRate * compression + damperRate * compressionSpeed);
    }

    /// <summary>
    /// Sideways tyre force at one wheel. Within the grip limit the tyre stops the
    /// sideways slide of its share of the car's mass over one physics step;
    /// beyond it the tyre slides and gives only its sliding grip. The result is a
    /// car that tracks its wheels, and a car that skids when hit or cornered too fast.
    /// </summary>
    public static float LateralForce(float lateralSpeed, float cornerMass, float wheelLoad, float grip,
        float slideRatio, float dt)
    {
        if (wheelLoad <= 0f || dt <= 0f) return 0f;
        float wanted = -lateralSpeed * Mathf.Max(1f, cornerMass) / dt * .85f;
        float peak = Mathf.Max(0f, grip) * wheelLoad;
        if (Mathf.Abs(wanted) <= peak) return wanted;
        return Mathf.Sign(wanted) * peak * Mathf.Clamp01(slideRatio);
    }

    /// <summary>
    /// Drive or braking force at one wheel, limited to what the friction circle
    /// leaves after the sideways force: a tyre already cornering at its limit
    /// cannot also brake at its limit.
    /// </summary>
    public static float LongitudinalForce(float requested, float lateralForce, float wheelLoad, float grip)
    {
        float peak = Mathf.Max(0f, grip) * Mathf.Max(0f, wheelLoad);
        float remaining = Mathf.Sqrt(Mathf.Max(0f, peak * peak - lateralForce * lateralForce));
        return Mathf.Clamp(requested, -remaining, remaining);
    }

    /// <summary>
    /// Braking force that stops a wheel's share of the car without pushing it
    /// backwards: the brake can only take away the speed the wheel has.
    /// </summary>
    public static float BrakeForce(float brakeForce, float forwardSpeed, float cornerMass, float dt)
    {
        float stopping = Mathf.Abs(forwardSpeed) * Mathf.Max(1f, cornerMass) / Mathf.Max(1e-3f, dt);
        return -Mathf.Sign(forwardSpeed) * Mathf.Min(Mathf.Abs(brakeForce), stopping);
    }

    /// <summary>
    /// Road-wheel steering angle (radians, positive to the right) that puts a car
    /// with this wheelbase on an arc through <paramref name="localTarget"/>, given in
    /// the car's own frame from its rear axle.
    /// </summary>
    public static float PurePursuitSteer(Vector3 localTarget, float wheelbase, float maxSteerRadians)
    {
        float distanceSq = localTarget.x * localTarget.x + localTarget.z * localTarget.z;
        if (distanceSq < .01f) return 0f;
        float curvature = 2f * localTarget.x / distanceSq;
        float angle = Mathf.Atan(Mathf.Max(.5f, wheelbase) * curvature);
        return Mathf.Clamp(angle, -maxSteerRadians, maxSteerRadians);
    }

    /// <summary>
    /// Stanley path-tracking steer angle, radians, positive to the right: the
    /// steering the path's own curvature needs (feed-forward), plus the heading
    /// error, plus a cross-track term that fades with speed. Unlike pure pursuit it
    /// does not start a turn early, so a car stays on its line through short
    /// junction curves instead of cutting across them.
    /// </summary>
    /// <param name="headingError">Signed angle from the car's heading to the path's, radians (positive: the path bears right).</param>
    /// <param name="crossTrack">Signed offset from the line it should be on, metres (positive: the car is right of it).</param>
    /// <param name="curvature">Signed curvature of the path just ahead, 1/m (positive: bending right).</param>
    public static float StanleySteer(float headingError, float crossTrack, float speed, float curvature,
        float wheelbase, float gain, float maxSteerRadians)
    {
        float feedForward = Mathf.Atan(wheelbase * curvature);
        float correction = -Mathf.Atan(gain * crossTrack / (Mathf.Max(0f, speed) + 1.5f));
        return Mathf.Clamp(feedForward + headingError + correction, -maxSteerRadians, maxSteerRadians);
    }

    /// <summary>Air resistance, N, at speed <paramref name="v"/>.</summary>
    public static float AeroDrag(float v, float frontalArea, float dragCoefficient)
        => .5f * 1.2f * dragCoefficient * frontalArea * v * Mathf.Abs(v);

    /// <summary>Rolling resistance, N, for a vehicle of this mass.</summary>
    public static float RollingResistance(float massKg, float coefficient = .012f)
        => massKg * VehicleSpecs.Gravity * coefficient;

    /// <summary>Change of speed, m/s, a collision impulse gives a body of this mass.</summary>
    public static float ImpactDeltaV(float impulse, float massKg)
        => Mathf.Abs(impulse) / Mathf.Max(1f, massKg);

    /// <summary>A hit that changes a body's speed by more than this is a crash, not a nudge.</summary>
    public const float CrashDeltaV = 1.8f;

    /// <summary>Seconds a driver sits after a crash of this severity before moving on.</summary>
    public static float CrashSeconds(float deltaV) => Mathf.Clamp(5f + deltaV * 2.5f, 6f, 25f);
}
