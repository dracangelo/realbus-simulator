using UnityEngine;

/// <summary>
/// Adds a small idle life to static POI pedestrians whose imported models have no
/// usable animation controller. Only people near the player are updated, and each
/// pose is sampled a few times a second instead of driving an Animator.
/// </summary>
public sealed class AmbientCrowdIdleMotion : MonoBehaviour
{
    static Transform cachedViewer;
    static float nextViewerLookup;

    const float TickInterval = 0.2f;
    const float VisibleDistance = 90f;
    const float BobHeight = 0.012f;
    const float TurnDegrees = 2.4f;

    Vector3 baseLocalPosition;
    Quaternion baseLocalRotation;
    float phase;
    float nextTick;

    void Awake()
    {
        baseLocalPosition = transform.localPosition;
        baseLocalRotation = transform.localRotation;
        phase = Random.value * Mathf.PI * 2f;
    }

    void OnEnable()
    {
        baseLocalPosition = transform.localPosition;
        baseLocalRotation = transform.localRotation;
    }

    void Update()
    {
        if (Time.time < nextTick) return;
        nextTick = Time.time + TickInterval;

        Transform viewer = ResolveViewer();
        if (viewer == null || (viewer.position - transform.position).sqrMagnitude > VisibleDistance * VisibleDistance)
            return;

        float t = Time.time + phase;
        float breath = Mathf.Sin(t * 1.25f) * BobHeight;
        float look = Mathf.Sin(t * 0.48f) * TurnDegrees;
        float lean = Mathf.Sin(t * 0.73f + 0.8f) * 0.8f;
        transform.localPosition = baseLocalPosition + Vector3.up * breath;
        transform.localRotation = baseLocalRotation * Quaternion.Euler(lean, look, 0f);
    }

    static Transform ResolveViewer()
    {
        if (cachedViewer != null) return cachedViewer;
        if (Time.unscaledTime < nextViewerLookup) return null;
        nextViewerLookup = Time.unscaledTime + 1f;
        BusController bus = MissionManager.Instance != null ? MissionManager.Instance.busController : null;
        if (bus == null || !bus.isActiveAndEnabled)
            bus = FindAnyObjectByType<BusController>();
        cachedViewer = bus != null ? bus.transform : null;
        return cachedViewer;
    }
}
