using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Pools the visible passengers and hands each one a <see cref="PassengerVisual"/>
/// made from an imported person: the rigged passenger and the scanned people built
/// from Assets/unity models/pedestrians (or an assigned prefab).
///
/// A rigged model can sit, so seated passengers always get one of those; a static
/// scan stands on the platform or in the aisle. When a passenger who was drawn as
/// a scan sits down, the scan goes back to the pool and a seated model takes over.
/// With no imported people at all nothing is drawn, and that is logged.
///
/// The pool is deliberately not a second passenger simulation: it only reads the
/// lists owned by <see cref="PassengerManager"/> and never changes their state.
/// </summary>
public class PassengerVisualPool : MonoBehaviour
{
    public PassengerManager passengers;
    public BusController bus;
    [Tooltip("Optional extra passenger model; the imported people from the catalogs are always used too.")]
    public GameObject passengerPrefab;
    public int visualBudget = CrowdPerformancePolicy.MaxPassengerProxies;
    [Tooltip("The imported people are detailed scans: keep the drawn count modest so a phone does not draw a full bus of them.")]
    public int maxImportedVisuals = 32;

    readonly Dictionary<PassengerAgent, PassengerVisual> visible =
        new Dictionary<PassengerAgent, PassengerVisual>();
    readonly Stack<PassengerVisual> spareSitters = new Stack<PassengerVisual>();
    readonly Stack<PassengerVisual> spareStanders = new Stack<PassengerVisual>();
    readonly HashSet<PassengerAgent> used = new HashSet<PassengerAgent>();
    readonly List<PassengerAgent> expired = new List<PassengerAgent>();

    Camera viewer;
    float viewerRefresh;
    bool loggedFirstDraw;

    public int SpareCount => spareSitters.Count + spareStanders.Count;

    /// <summary>Every imported person a passenger can be drawn as.</summary>
    public static List<GameObject> LoadPassengerModels(GameObject extra)
    {
        var models = new List<GameObject>();
        if (extra != null) models.Add(extra);
        var catalog = Resources.Load<LiveCityCatalog>("LiveCityCatalog");
        if (catalog != null && catalog.entries != null)
            foreach (var entry in catalog.entries)
                if (entry != null && entry.kind == LiveCityCatalog.Kind.Pedestrian && entry.prefab != null && !models.Contains(entry.prefab))
                    models.Add(entry.prefab);
        foreach (var person in Resources.LoadAll<GameObject>("PedestriansGenerated"))
            if (person != null && !models.Contains(person) && !TrafficPoliceOfficer.IsOfficerModel(person.name)) models.Add(person);
        return models;
    }

    void Start()
    {
        if (passengers == null) passengers = PassengerManager.Instance;
        if (bus == null) bus = FindAnyObjectByType<BusController>();
        if (passengers == null || bus == null)
        {
            enabled = false;
            return;
        }

        int requested = visualBudget <= 0 ? CrowdPerformancePolicy.MaxPassengerProxies : visualBudget;
        int tierBudget = CrowdPerformancePolicy.BudgetForQuality(
            QualitySettings.GetQualityLevel(), Application.isMobilePlatform, requested);
        tierBudget = Mathf.Min(tierBudget, Mathf.Max(1, maxImportedVisuals));
        visualBudget = Mathf.Clamp(tierBudget, 1, CrowdPerformancePolicy.MaxPassengerProxies);

        Build(LoadPassengerModels(passengerPrefab), visualBudget);
        viewer = Camera.main;
    }

    /// <summary>
    /// Makes <paramref name="budget"/> visuals from the models: about three in five
    /// from models that can sit (most passengers on a bus are seated), the rest from
    /// the standing scans, cycling through each group so the bus is a mix of people.
    /// </summary>
    public void Build(List<GameObject> models, int budget)
    {
        var sitters = new List<PassengerVisual>();
        var standers = new List<PassengerVisual>();
        foreach (var model in models)
        {
            // One probe per model tells which group it belongs to; it becomes the first visual of that model.
            PassengerVisual probe = PassengerVisual.Create(model, transform);
            if (probe == null) continue;
            Park(probe);
            (probe.CanSit ? sitters : standers).Add(probe);
        }
        if (sitters.Count + standers.Count == 0)
        {
            Debug.LogError("[PassengerVisualPool] No imported passenger models, so passengers are not drawn. " +
                "Run Tools > RealBus > Build Everything to build them from Assets/unity models.");
            return;
        }

        int sitterTarget = sitters.Count == 0 ? 0 : standers.Count == 0 ? budget : Mathf.CeilToInt(budget * .6f);
        int standerTarget = budget - sitterTarget;
        Fill(sitters, sitterTarget, spareSitters);
        Fill(standers, standerTarget, spareStanders);

        Debug.Log($"[PassengerVisualPool] budget={budget}: {spareSitters.Count} seated-capable from {sitters.Count} rigged models, " +
                  $"{spareStanders.Count} standing from {standers.Count} scans; quality={QualitySettings.GetQualityLevel()}, mobile={Application.isMobilePlatform}");
    }

    void Fill(List<PassengerVisual> probes, int target, Stack<PassengerVisual> into)
    {
        if (probes.Count == 0) return;
        for (int i = 0; i < probes.Count; i++)
        {
            if (i < target) into.Push(probes[i]);
            else if (Application.isPlaying) Destroy(probes[i].gameObject); // more models than slots
            else DestroyImmediate(probes[i].gameObject);
        }
        for (int i = probes.Count; i < target; i++)
        {
            PassengerVisual visual = PassengerVisual.Create(probes[i % probes.Count].SourceModel, transform);
            if (visual == null) break;
            Park(visual);
            into.Push(visual);
        }
    }

    static void Park(PassengerVisual visual)
    {
        foreach (var animator in visual.GetComponentsInChildren<Animator>(true))
            animator.cullingMode = AnimatorCullingMode.CullCompletely;
        visual.gameObject.SetActive(false);
    }

    void LateUpdate()
    {
        if (passengers == null || bus == null)
            return;

        if (viewer == null || !viewer.isActiveAndEnabled)
        {
            viewerRefresh -= Time.unscaledDeltaTime;
            if (viewerRefresh <= 0f)
            {
                viewer = Camera.main;
                viewerRefresh = 1f;
            }
        }

        Vector3 viewerPosition = viewer != null ? viewer.transform.position : bus.transform.position;
        used.Clear();
        Draw(passengers.OnboardPassengers, false, viewerPosition);
        Draw(passengers.AlightingPassengers, false, viewerPosition);
        Draw(passengers.WaitingPassengers, true, viewerPosition);

        expired.Clear();
        foreach (var entry in visible)
        {
            if (!used.Contains(entry.Key))
                expired.Add(entry.Key);
        }

        for (int i = 0; i < expired.Count; i++)
        {
            PassengerAgent agent = expired[i];
            if (!visible.TryGetValue(agent, out PassengerVisual visual))
                continue;

            Return(visual);
            visible.Remove(agent);
        }
    }

    void Draw(IReadOnlyList<PassengerAgent> agents, bool waiting, Vector3 viewerPosition)
    {
        for (int i = 0; i < agents.Count; i++)
        {
            PassengerAgent agent = agents[i];
            if (agent == null)
                continue;

            used.Add(agent);
            PassengerVisualState state = PassengerVisual.ResolveState(agent, waiting);
            bool needsSeat = state == PassengerVisualState.Seated;
            if (visible.TryGetValue(agent, out PassengerVisual visual) && needsSeat && !visual.CanSit)
            {
                // A scan cannot sit: hand it back and draw this passenger with a seated model.
                Return(visual);
                visible.Remove(agent);
                visual = null;
            }
            if (visual == null)
            {
                visual = Take(needsSeat);
                if (visual == null)
                    continue;
                visible.Add(agent, visual);
                visual.gameObject.SetActive(true);
            }

            visual.Bind(agent, state, waiting);

            Vector3 position = waiting ? WaitingPosition(i) : OnboardPosition(agent);
            visual.transform.position = position;
            visual.transform.rotation = waiting
                ? FacingBus(position)
                : bus.transform.rotation;

            float distance = Vector3.Distance(viewerPosition, position);
            visual.Tick(Time.deltaTime, distance, CrowdPerformancePolicy.UsesFullAnimation(distance));

            if (!loggedFirstDraw)
            {
                loggedFirstDraw = true;
                Debug.Log($"[PassengerVisualPool] first draw: state={state}, waiting={waiting}, " +
                          $"distance={distance:F1}m, model={visual.SourceModel?.name}, rig={(visual.UsesAnimator ? "animator" : visual.HasLegRig ? "legs" : "static")}");
            }
        }
    }

    Vector3 WaitingPosition(int index)
    {
        // The queue is laid out in the stop's own kerb frame. The old version
        // offset the road-centre GPS point along world +X, which put the queue in
        // a traffic lane whenever the street did not happen to run north-south.
        return BusStopPlatformRegistry.LayoutSlot(passengers.WaitingPlatformWorld,
            passengers.WaitingPlatformOutward, passengers.WaitingPlatformAlong, index);
    }

    Vector3 OnboardPosition(PassengerAgent agent)
    {
        Vector3 local = agent.busLocalPosition;
        float footOffset = agent.isSeated ? 0.55f : 0.9f;
        if (agent.isBoarding)
            footOffset *= Mathf.Clamp01(agent.boardingLerp);
        // The door point is roughly 1.05 m above the floor in bus space; keep the
        // exiting proxy's feet near the floor instead of floating at hip height.
        if (agent.isAlighting)
            footOffset = 0.9f;
        local.y -= footOffset;
        return bus.transform.TransformPoint(local);
    }

    Quaternion FacingBus(Vector3 position)
    {
        Vector3 toBus = bus.transform.position - position;
        toBus.y = 0f;
        return toBus.sqrMagnitude > 0.001f
            ? Quaternion.LookRotation(toBus.normalized, Vector3.up)
            : bus.transform.rotation;
    }

    /// <summary>A spare visual: a seated-capable one when the passenger sits, otherwise a standing scan first.</summary>
    PassengerVisual Take(bool needsSeat)
    {
        if (needsSeat) return spareSitters.Count > 0 ? spareSitters.Pop() : null;
        if (spareStanders.Count > 0) return spareStanders.Pop();
        return spareSitters.Count > 0 ? spareSitters.Pop() : null;
    }

    void Return(PassengerVisual visual)
    {
        visual.Release();
        visual.gameObject.SetActive(false);
        (visual.CanSit ? spareSitters : spareStanders).Push(visual);
    }

    /// <summary>Plays a reaction on a few nearby passengers. Limiting the fan-out keeps
    /// a full bus from retriggering every proxy for one subtitle line.</summary>
    public void TriggerReaction(string triggerName)
    {
        if (string.IsNullOrWhiteSpace(triggerName))
            return;

        int triggered = 0;
        foreach (PassengerVisual visual in visible.Values)
        {
            if (visual == null || !visual.gameObject.activeInHierarchy)
                continue;

            visual.PlayReaction(triggerName);
            triggered++;
            if (triggered >= 4)
                break;
        }
    }
}
