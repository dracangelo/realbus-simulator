using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class DispatchAssignment
{
    public string routeKey = string.Empty;
    public string busId = string.Empty;
    public string driverId = string.Empty;
    public float fareKES = 50f;
    public float departureTimeMinutes = 480f;
    public float targetDurationMinutes = 25f;
}

[Serializable]
public class DispatchDriver
{
    public string id;
    public string displayName;

    public DispatchDriver(string id, string displayName)
    {
        this.id = id;
        this.displayName = displayName;
    }
}

/// <summary>Stores per-route service assignments and activates them for the next player shift.</summary>
public class DispatcherManager : MonoBehaviour
{
    public const string AssignmentsPrefsKey = "dispatcher.assignments.v1";
    public const string ActiveRoutePrefsKey = "dispatcher.active_route.v1";

    [Serializable]
    sealed class AssignmentList
    {
        public List<DispatchAssignment> items = new List<DispatchAssignment>();
    }

    static readonly DispatchDriver[] DriverRoster =
    {
        new DispatchDriver("drv-asha", "Asha Mwangi"),
        new DispatchDriver("drv-kamau", "Kamau Njoroge"),
        new DispatchDriver("drv-zawadi", "Zawadi Otieno"),
        new DispatchDriver("drv-baraka", "Baraka Mushi")
    };

    public static DispatcherManager Instance { get; private set; }
    public IReadOnlyList<DispatchDriver> Drivers => DriverRoster;
    public DispatchAssignment ActiveAssignment { get; private set; }

    readonly List<DispatchAssignment> assignments = new List<DispatchAssignment>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap() => EnsureExists();

    public static DispatcherManager EnsureExists()
    {
        if (Instance != null) return Instance;
        DispatcherManager existing = FindAnyObjectByType<DispatcherManager>();
        if (existing != null) return existing;
        return new GameObject("DispatcherManager").AddComponent<DispatcherManager>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
        LoadAssignments();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public static string RouteKey(BusRoute route, CityDefinition city = null)
    {
        if (route == null) return string.Empty;
        string cityCode = city != null ? city.cityCode : route.sourceCityCode;
        if (string.IsNullOrWhiteSpace(cityCode))
            cityCode = GameState.Instance?.selectedCity != null ? GameState.Instance.selectedCity.cityCode : "city";
        return $"{cityCode.Trim().ToUpperInvariant()}::{route.GetProgressionId(cityCode).Trim().ToUpperInvariant()}";
    }

    public DispatchAssignment GetOrCreateDraft(BusRoute route, CityDefinition city = null)
    {
        EnsureInitialized();
        if (route == null) return null;
        DispatchAssignment saved = Find(RouteKey(route, city));
        if (saved != null) return Copy(saved);

        BusSpec bus = BusFleetManager.EnsureExists().GetSelectedDrivableBusSpec();
        return new DispatchAssignment
        {
            routeKey = RouteKey(route, city),
            busId = bus != null ? bus.busId : string.Empty,
            driverId = DriverRoster[0].id,
            fareKES = Mathf.Clamp(route.baseFare, 1f, 2000f),
            departureTimeMinutes = 480f,
            targetDurationMinutes = Mathf.Clamp(route.estimatedTimeMinutes, 5f, 180f)
        };
    }

    public bool TryGetAssignment(BusRoute route, out DispatchAssignment assignment, CityDefinition city = null)
    {
        EnsureInitialized();
        assignment = Copy(Find(RouteKey(route, city)));
        return assignment != null;
    }

    public void RemoveAssignment(BusRoute route, CityDefinition city = null)
    {
        EnsureInitialized();
        string key = RouteKey(route, city);
        if (string.IsNullOrWhiteSpace(key)) return;
        assignments.RemoveAll(item => item != null &&
            string.Equals(item.routeKey, key, StringComparison.OrdinalIgnoreCase));
        SaveAssignments();
        if (string.Equals(PlayerPrefs.GetString(ActiveRoutePrefsKey, string.Empty), key, StringComparison.OrdinalIgnoreCase))
        {
            PlayerPrefs.DeleteKey(ActiveRoutePrefsKey);
            ActiveAssignment = null;
        }
        PlayerPrefs.Save();
    }

    public bool TryDispatch(BusRoute route, DispatchAssignment draft, CityDefinition city, out string error)
    {
        error = Validate(route, draft, city);
        if (!string.IsNullOrEmpty(error)) return false;

        BusFleetManager fleet = BusFleetManager.EnsureExists();
        BusSpec bus = fleet.GetBusSpecById(draft.busId);
        if (!fleet.TrySelectBus(bus))
        {
            error = "That bus is not in your owned fleet.";
            return false;
        }

        draft.routeKey = RouteKey(route, city);
        draft.fareKES = Mathf.Clamp(draft.fareKES, 1f, 2000f);
        draft.departureTimeMinutes = Mathf.Repeat(draft.departureTimeMinutes, 1440f);
        draft.targetDurationMinutes = Mathf.Clamp(draft.targetDurationMinutes, 5f, 180f);
        Save(draft);
        ActiveAssignment = Copy(draft);
        PlayerPrefs.SetString(ActiveRoutePrefsKey, draft.routeKey);
        PlayerPrefs.Save();
        GameState.Instance?.SelectRoute(route);
        DriverShiftSystem.Instance?.SetAssignedDriver(draft.driverId, GetDriverName(draft.driverId));
        return true;
    }

    public bool TryGetActiveAssignment(BusRoute route, out DispatchAssignment assignment)
    {
        EnsureInitialized();
        assignment = null;
        if (route == null) return false;
        string key = RouteKey(route);
        string activeKey = PlayerPrefs.GetString(ActiveRoutePrefsKey, string.Empty);
        if (!string.Equals(activeKey, key, StringComparison.OrdinalIgnoreCase)) return false;
        assignment = Copy(Find(key));
        if (assignment != null) ActiveAssignment = Copy(assignment);
        return assignment != null;
    }

    public float GetFareForRoute(BusRoute route)
    {
        return TryGetAssignment(route, out DispatchAssignment assignment)
            ? assignment.fareKES
            : route != null ? Mathf.Max(0f, route.baseFare) : 0f;
    }

    public static string GetDriverName(string driverId)
    {
        for (int i = 0; i < DriverRoster.Length; i++)
            if (string.Equals(DriverRoster[i].id, driverId, StringComparison.OrdinalIgnoreCase))
                return DriverRoster[i].displayName;
        return string.Empty;
    }

    static string Validate(BusRoute route, DispatchAssignment draft, CityDefinition city)
    {
        if (route == null || route.GetStopCount() < 2) return "Choose a route with at least two stops.";
        if (draft == null) return "Complete the service assignment.";
        BusFleetManager fleet = BusFleetManager.EnsureExists();
        BusSpec bus = fleet.GetBusSpecById(draft.busId);
        if (bus == null || bus.drivablePrefab == null || !fleet.IsBusOwned(bus)) return "Choose an owned, driveable bus.";
        if (string.IsNullOrWhiteSpace(GetDriverName(draft.driverId))) return "Choose an available driver.";
        if (float.IsNaN(draft.fareKES) || float.IsInfinity(draft.fareKES) || draft.fareKES < 1f || draft.fareKES > 2000f)
            return "Set a fare between KES 1 and KES 2,000.";
        if (float.IsNaN(draft.departureTimeMinutes) || float.IsInfinity(draft.departureTimeMinutes) ||
            draft.departureTimeMinutes < 0f || draft.departureTimeMinutes >= 1440f)
            return "Set a departure time within the service day.";
        if (float.IsNaN(draft.targetDurationMinutes) || float.IsInfinity(draft.targetDurationMinutes) ||
            draft.targetDurationMinutes < 5f || draft.targetDurationMinutes > 180f)
            return "Set a trip duration from 5 to 180 minutes.";
        return string.Empty;
    }

    void EnsureInitialized()
    {
        if (Instance == null) EnsureExists();
    }

    void LoadAssignments()
    {
        assignments.Clear();
        string json = PlayerPrefs.GetString(AssignmentsPrefsKey, string.Empty);
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                AssignmentList data = JsonUtility.FromJson<AssignmentList>(json);
                if (data?.items != null)
                    foreach (DispatchAssignment item in data.items)
                        if (item != null && !string.IsNullOrWhiteSpace(item.routeKey)) assignments.Add(item);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"DispatcherManager: Ignoring damaged dispatch assignments ({exception.GetType().Name}).");
            }
        }

        string activeKey = PlayerPrefs.GetString(ActiveRoutePrefsKey, string.Empty);
        ActiveAssignment = Copy(Find(activeKey));
    }

    void Save(DispatchAssignment assignment)
    {
        DispatchAssignment existing = Find(assignment.routeKey);
        if (existing != null) assignments.Remove(existing);
        assignments.Add(Copy(assignment));
        SaveAssignments();
        PlayerPrefs.Save();
    }

    void SaveAssignments()
    {
        PlayerPrefs.SetString(AssignmentsPrefsKey, JsonUtility.ToJson(new AssignmentList { items = assignments }));
    }

    DispatchAssignment Find(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        for (int i = 0; i < assignments.Count; i++)
            if (string.Equals(assignments[i].routeKey, key, StringComparison.OrdinalIgnoreCase)) return assignments[i];
        return null;
    }

    static DispatchAssignment Copy(DispatchAssignment source)
    {
        if (source == null) return null;
        return new DispatchAssignment
        {
            routeKey = source.routeKey,
            busId = source.busId,
            driverId = source.driverId,
            fareKES = source.fareKES,
            departureTimeMinutes = source.departureTimeMinutes,
            targetDurationMinutes = source.targetDurationMinutes
        };
    }
}
