using UnityEngine;

public class SignalViolationDetector : MonoBehaviour
{
    public TrafficLight trafficLight;
    public float detectionWidth = 8f;
    public float detectionDepth = 3f;
    public float frontBumperOffsetMeters = 6f;
    BusController busController;
    Vector3 previous;
    bool sampled;

    void Start() { busController = FindAnyObjectByType<BusController>(); }
    void FixedUpdate()
    {
        if (busController == null || trafficLight == null) return;
        // The line is judged at the front axle, as an enforcement camera does.
        Vector3 point = busController.transform.TransformPoint(new Vector3(0f, 0f, FrontAxleLocalZ(busController, frontBumperOffsetMeters)));
        Vector3 current = transform.InverseTransformPoint(point);
        bool active = MissionManager.Instance != null && MissionManager.Instance.routeActive;
        if (sampled && active && Mathf.Abs(current.y) < 4f &&
            GameplayRules.CrossedStopLine(previous.x, previous.z, current.x, current.z, detectionWidth))
        {
            if (trafficLight.IsRed())
            {
                if (ExtendedTrafficViolationSystem.Instance != null)
                    ExtendedTrafficViolationSystem.Instance.RecordSignalViolation(true);
                else ScoreTracker.Instance?.RecordRedLight();
            }
            else if (trafficLight.currentState == TrafficLight.LightState.Amber &&
                     ViolationRules.IsAmberViolation(trafficLight.SecondsInState))
            {
                ExtendedTrafficViolationSystem.Instance?.RecordSignalViolation(false);
            }
        }
        previous = current;
        sampled = true;
    }
    void OnDisable() { sampled = false; }

    static BusController axleBus;
    static float axleZ;

    /// <summary>
    /// The front axle's distance ahead of the bus origin: the foremost wheel
    /// collider, or <paramref name="fallback"/> for a bus without wheel colliders.
    /// Measured once per bus and shared by every stop line.
    /// </summary>
    public static float FrontAxleLocalZ(BusController bus, float fallback)
    {
        if (bus == null) return fallback;
        if (bus == axleBus) return axleZ;
        float best = float.NegativeInfinity;
        foreach (var wheel in bus.GetComponentsInChildren<WheelCollider>(true))
            best = Mathf.Max(best, bus.transform.InverseTransformPoint(wheel.transform.position).z);
        axleBus = bus;
        axleZ = float.IsNegativeInfinity(best) ? fallback : best;
        return axleZ;
    }
    void OnDrawGizmos()
    {
        Gizmos.color = Color.red;
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(detectionWidth, 1f, 0.1f));
        Gizmos.matrix = Matrix4x4.identity;
    }
}
