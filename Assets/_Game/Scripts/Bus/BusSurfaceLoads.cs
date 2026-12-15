using UnityEngine;

/// <summary>
/// What the road surface does to the bus besides grip: rolling resistance and
/// ride roughness, both per wheel at its contact patch.
///
/// WheelColliders have no rolling resistance, so a bus used to coast almost
/// forever on the flat and lost nothing on gravel. Here each tyre drags with
/// Crr × its own load, so a laden bus drags more, gravel and mud sap speed, and
/// dropping two wheels onto the verge pulls the bus toward it.
///
/// Roughness pushes each wheel up and down from a noise field laid along each
/// side's wheel track, so the rear axles hit the bump the front axle just
/// crossed and the body pitches over it. Cobbles chatter, murram corrugations
/// shake the body, and potholed roads (OSM smoothness) ride badly. The effect
/// grows with speed and fades to nothing at a standstill.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class BusSurfaceLoads : MonoBehaviour
{
    public BusController bus;
    public RoadSurfaceFrictionController friction;

    [Header("Rolling resistance")]
    public bool rollingResistance = true;
    [Tooltip("Below this wheel speed (m/s) the drag fades out, so it can never push a stopped bus backwards.")]
    public float rollingFadeSpeed = 0.4f;

    [Header("Ride roughness")]
    public bool roughness = true;
    [Tooltip("Peak vertical force as a fraction of wheel load at roughness 1 and full speed effect.")]
    [Range(0f, 0.4f)] public float roughnessForceFraction = 0.14f;
    [Tooltip("Speed (km/h) at which the full roughness effect is felt.")]
    public float roughnessFullSpeedKmh = 35f;

    /// <summary>Total rolling resistance force last step (N), for HUD/debug.</summary>
    public float LastRollingResistanceN { get; private set; }

    Rigidbody body;
    // Signed distance the bus has travelled; each wheel samples the road at this
    // plus its own position along the bus.
    float travelled;

    void Awake() { body = GetComponent<Rigidbody>(); }

    public static float RollingResistanceForce(float coefficient, float wheelLoadN, float wheelSpeedMs, float fadeSpeed)
    {
        float magnitude = Mathf.Max(0f, coefficient) * Mathf.Max(0f, wheelLoadN)
            * Mathf.Clamp01(Mathf.Abs(wheelSpeedMs) / Mathf.Max(0.01f, fadeSpeed));
        return -Mathf.Sign(wheelSpeedMs) * magnitude;
    }

    /// <summary>
    /// Vertical road input at a point along a wheel's path, as a fraction of wheel
    /// load: zero-mean noise scaled by roughness and by speed (a slow bus rolls over
    /// bumps, a fast one is hit by them).
    /// </summary>
    public static float RoughnessFraction(float distanceMeters, float wavelength, float seed, float roughness01,
        float speedKmh, float fullSpeedKmh, float maxFraction)
    {
        float speedEffect = Mathf.Clamp(Mathf.Abs(speedKmh) / Mathf.Max(1f, fullSpeedKmh), 0f, 1.4f);
        if (speedEffect <= 0f || roughness01 <= 0f) return 0f;
        float x = distanceMeters / Mathf.Max(0.05f, wavelength);
        // Two octaves: the surface's own bump spacing plus a coarser undulation.
        float noise = (Mathf.PerlinNoise(x, seed) - 0.5f) * 2f * 0.7f
                    + (Mathf.PerlinNoise(x * 0.27f, seed + 17.3f) - 0.5f) * 2f * 0.3f;
        // PerlinNoise can stray slightly outside 0..1; keep the force within its cap.
        return Mathf.Clamp01(roughness01) * speedEffect * Mathf.Max(0f, maxFraction) * Mathf.Clamp(noise, -1f, 1f);
    }

    void FixedUpdate()
    {
        if (body == null || body.isKinematic) return;
        if (bus == null) bus = GetComponent<BusController>();
        if (friction == null) friction = GetComponent<RoadSurfaceFrictionController>();
        if (bus == null || bus.allWheels == null) return;

        var wheels = bus.allWheels;
        float dt = Time.fixedDeltaTime;
        travelled += Vector3.Dot(body.linearVelocity, transform.forward) * dt;
        float total = 0f;
        for (int i = 0; i < wheels.Length; i++)
        {
            WheelCollider wheel = wheels[i];
            if (wheel == null || !wheel.GetGroundHit(out WheelHit hit)) continue;

            RoadConditions.SurfaceCondition condition = friction != null
                ? friction.ConditionAt(i)
                : RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Asphalt, default, bus.currentSpeedKmh);
            float load = Mathf.Max(0f, hit.force);
            float wheelSpeed = Vector3.Dot(body.GetPointVelocity(hit.point), hit.forwardDir);

            if (rollingResistance)
            {
                float drag = RollingResistanceForce(condition.rollingResistance, load, wheelSpeed, rollingFadeSpeed);
                body.AddForceAtPosition(hit.forwardDir * drag, hit.point);
                total += Mathf.Abs(drag);
            }

            if (roughness)
            {
                Vector3 local = transform.InverseTransformPoint(wheel.transform.position);
                float seed = local.x < 0f ? 0.37f : 11.1f; // one track per side, off the noise lattice
                float fraction = RoughnessFraction(travelled + local.z, condition.bumpWavelength, seed,
                    condition.roughness, wheelSpeed * 3.6f, roughnessFullSpeedKmh, roughnessForceFraction);
                if (fraction != 0f)
                    body.AddForceAtPosition(hit.normal * (fraction * load), wheel.transform.position);
            }
        }
        LastRollingResistanceN = total;
    }
}
