using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// People standing at the bus stops near the bus: the detailed figures from
/// Resources/PedestriansGenerated (built by the pedestrian importer from your
/// downloads), waiting for other routes beside the queue the mission spawns. They
/// stand on the pavement side of each stop facing the road, so a stop reads as a
/// stop from down the street.
///
/// They are detailed scans, so only the stops close to the bus get them and the
/// count follows the quality tier. Each stop's people are chosen from its position,
/// so driving away and back finds the same faces at the same stop.
/// </summary>
public class StopCrowd : MonoBehaviour
{
    public static StopCrowd Instance { get; private set; }

    [Tooltip("Stops within this distance of the bus have people.")]
    public float populateRadius = 110f;
    [Tooltip("A figure past this distance from the camera is hidden.")]
    public float drawDistance = 75f;
    [Tooltip("Most standing figures at once, before the quality tier.")]
    public int maxFigures = 12;

    const string ResourceFolder = "PedestriansGenerated";

    readonly Dictionary<int, List<GameObject>> placed = new Dictionary<int, List<GameObject>>();
    readonly Dictionary<GameObject, Stack<GameObject>> spare = new Dictionary<GameObject, Stack<GameObject>>();
    readonly Dictionary<GameObject, GameObject> sourceOf = new Dictionary<GameObject, GameObject>();
    readonly List<int> stale = new List<int>();
    GameObject[] people;
    int budget, live;
    float nextScan;

    public int ActiveCount => live;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void Start()
    {
        people = System.Array.FindAll(Resources.LoadAll<GameObject>(ResourceFolder),
            person => person != null && !TrafficPoliceOfficer.IsOfficerModel(person.name));
        budget = CrowdPerformancePolicy.BudgetForQuality(QualitySettings.GetQualityLevel(),
            Application.isMobilePlatform, Mathf.Max(1, maxFigures));
        if (people == null || people.Length == 0) enabled = false;
    }

    void Update()
    {
        var bus = MissionManager.Instance != null ? MissionManager.Instance.busController : null;
        if (bus == null) return;
        Vector3 player = bus.transform.position;
        if (Time.time >= nextScan)
        {
            nextScan = Time.time + 1f;
            Refresh(player);
        }
        Camera view = Camera.main;
        Vector3 eye = view != null ? view.transform.position : player;
        float drawSqr = drawDistance * drawDistance;
        foreach (var list in placed.Values)
            foreach (var figure in list)
            {
                bool show = (figure.transform.position - eye).sqrMagnitude <= drawSqr;
                if (figure.activeSelf != show) figure.SetActive(show);
            }
    }

    void Refresh(Vector3 player)
    {
        float radiusSqr = populateRadius * populateRadius;
        var near = new HashSet<int>();
        foreach (var anchor in BusStopPlatformRegistry.All)
        {
            Vector3 d = anchor.position - player; d.y = 0f;
            if (d.sqrMagnitude > radiusSqr) continue;
            near.Add(KeyOf(anchor.position));
        }

        stale.Clear();
        foreach (int key in placed.Keys) if (!near.Contains(key)) stale.Add(key);
        foreach (int key in stale) Clear(key);

        foreach (var anchor in BusStopPlatformRegistry.All)
        {
            int key = KeyOf(anchor.position);
            if (!near.Contains(key) || placed.ContainsKey(key)) continue;
            Populate(key, anchor);
        }
    }

    void Populate(int key, BusStopPlatformRegistry.Anchor anchor)
    {
        var list = new List<GameObject>();
        placed[key] = list;
        var random = new System.Random(key);
        int count = Mathf.Min(1 + random.Next(3), budget - live);
        for (int i = 0; i < count; i++)
        {
            Vector3 spot = StopCrowdLayout.Spot(anchor.position, anchor.outward, anchor.along, i, random);
            if (!Clear(spot)) continue;
            GameObject source = people[random.Next(people.Length)];
            GameObject figure = Take(source);
            float yaw = Quaternion.LookRotation(-anchor.outward).eulerAngles.y + (float)(random.NextDouble() * 70.0 - 35.0);
            figure.transform.SetPositionAndRotation(Ground(spot), Quaternion.Euler(0f, yaw, 0f));
            figure.transform.localScale = Vector3.one * (float)(0.96 + random.NextDouble() * 0.08);
            list.Add(figure);
            live++;
        }
    }

    void Clear(int key)
    {
        if (!placed.TryGetValue(key, out var list)) return;
        foreach (var figure in list)
        {
            figure.SetActive(false);
            if (sourceOf.TryGetValue(figure, out var source)) spare[source].Push(figure);
            live--;
        }
        placed.Remove(key);
    }

    GameObject Take(GameObject source)
    {
        if (!spare.TryGetValue(source, out var stack)) spare[source] = stack = new Stack<GameObject>();
        GameObject figure = stack.Count > 0 ? stack.Pop() : Instantiate(source, transform);
        sourceOf[figure] = source;
        figure.SetActive(true);
        return figure;
    }

    /// <summary>A spot is usable when nothing solid (a shelter post, a bin, a parked car) stands on it.</summary>
    static bool Clear(Vector3 spot)
    {
        return !Physics.CheckCapsule(spot + Vector3.up * .4f, spot + Vector3.up * 1.6f, .28f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }

    static Vector3 Ground(Vector3 spot)
    {
        if (Physics.Raycast(spot + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 6f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return hit.point;
        return spot;
    }

    static int KeyOf(Vector3 position) => Mathf.RoundToInt(position.x * 2f) * 73856093 ^ Mathf.RoundToInt(position.z * 2f) * 19349663;
}

/// <summary>Where the extra people stand at a stop. Pure, so it can be tested.</summary>
public static class StopCrowdLayout
{
    /// <summary>
    /// Clear of the mission queue (five abreast, ±1.1 m along the kerb from the
    /// anchor): either end of it, a little back from the kerb.
    /// </summary>
    public static Vector3 Spot(Vector3 anchor, Vector3 outward, Vector3 along, int index, System.Random random)
    {
        outward.y = 0f; along.y = 0f;
        outward = outward.sqrMagnitude > 1e-4f ? outward.normalized : Vector3.right;
        along = along.sqrMagnitude > 1e-4f ? along.normalized : Vector3.Cross(outward, Vector3.up);
        float side = index % 2 == 0 ? 1f : -1f;
        float alongMeters = side * (2.2f + index / 2 * 1.1f + (float)random.NextDouble() * .6f);
        float back = .5f + (float)random.NextDouble() * 1.1f;
        return anchor + along * alongMeters + outward * back;
    }
}
