using UnityEngine;

/// <summary>
/// Section 2.7: aerodynamic drag and crosswind.
///
/// Drag = 0.5 × Cd × frontalArea × airDensity × v², opposing the bus's motion
/// through the air. Head- and tailwind change that airspeed; the crosswind part
/// of the wind is handled separately as a side force at the centre of mass, so
/// it is not counted twice through the (much smaller) frontal area.
///
/// Wind comes from <see cref="WindSystem"/> when one is running, so weather
/// drives it; otherwise <see cref="windVelocity"/> can be set by hand.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class AerodynamicsSystem : MonoBehaviour
{
    public float dragCoefficient = 0.65f;
    [Tooltip("m². 2.55 m wide × 3.3 m tall.")]
    public float frontalArea = 8.5f;
    public float airDensity = 1.225f;
    [Tooltip("m². Side profile that the crosswind pushes on.")]
    public float sideArea = 36f;
    [Tooltip("Read the wind from WindSystem (weather) each physics step. Off: use windVelocity as set.")]
    public bool useWeatherWind = true;
    [Tooltip("World-space wind in m/s. Overwritten each step while useWeatherWind is on and a WindSystem exists.")]
    public Vector3 windVelocity;

    /// <summary>Last applied drag force (N, world space), for HUD and debugging.</summary>
    public Vector3 LastDragForce { get; private set; }
    /// <summary>Last applied crosswind force (N, world space).</summary>
    public Vector3 LastCrosswindForce { get; private set; }

    Rigidbody body;
    BusController bus;

    void Awake() { body = GetComponent<Rigidbody>(); bus = GetComponent<BusController>(); }

    public static Vector3 DragForce(Vector3 velocity, float coefficient, float area, float density)
    {
        return -0.5f * Mathf.Max(0f, coefficient) * Mathf.Max(0f, area)
            * Mathf.Max(0f, density) * velocity.magnitude * velocity;
    }

    /// <summary>
    /// Velocity the drag acts on: the bus's ground velocity less the wind along its
    /// length. The wind's sideways part is left to <see cref="CrosswindForce"/>.
    /// </summary>
    public static Vector3 DragAirVelocity(Vector3 groundVelocity, Vector3 wind, Vector3 right)
    {
        Vector3 crosswind = right * Vector3.Dot(wind, right);
        return groundVelocity - (wind - crosswind);
    }

    /// <summary>
    /// Lateral force from the wind blowing across the bus, along <paramref name="right"/>.
    /// Grows with the square of the crosswind speed and keeps its sign.
    /// </summary>
    public static Vector3 CrosswindForce(Vector3 wind, Vector3 right, float sideArea, float density)
    {
        float crosswind = Vector3.Dot(wind, right);
        return right * (0.5f * Mathf.Max(0f, density) * Mathf.Max(0f, sideArea) * crosswind * Mathf.Abs(crosswind));
    }

    void FixedUpdate()
    {
        if (body == null || body.isKinematic) return;

        if (useWeatherWind && WindSystem.Instance != null)
        {
            Vector2 wind = WindSystem.Instance.WindXZ; // X = east, Y = north
            windVelocity = new Vector3(wind.x, 0f, wind.y);
        }

        float cd = bus != null ? bus.dragCoefficient : dragCoefficient;
        float area = bus != null ? bus.frontalArea : frontalArea;
        float density = bus != null ? bus.airDensity : airDensity;
        Vector3 right = transform.right;

        LastDragForce = DragForce(DragAirVelocity(body.linearVelocity, windVelocity, right), cd, area, density);
        LastCrosswindForce = CrosswindForce(windVelocity, right, sideArea, density);
        // AddForce acts at the centre of mass, as section 2.7 specifies for the crosswind.
        body.AddForce(LastDragForce + LastCrosswindForce);
    }
}
