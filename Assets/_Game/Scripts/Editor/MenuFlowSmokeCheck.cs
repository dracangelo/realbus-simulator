#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Batch-only regression for the menu-to-gameplay path: start in MainMenu, dispatch
/// a route with a bus, driver, fare and timetable, call <see cref="SceneLoader.LoadGame"/>,
/// then prove the assignment reaches gameplay and the world phase releases the card.
///
/// This exists because the traffic smoke opens GameScene directly, which enters
/// play mode with GameScene already active. That path ran the old
/// RuntimeInitializeOnLoadMethod(AfterSceneLoad) bootstrap and masked the real
/// bug: a menu transition is a scene load inside an already-running session, so
/// no bootstrap ran, WorldReadyLoadingScreen never existed and the loading card
/// stayed on screen for the whole drive.
/// </summary>
[InitializeOnLoad]
public static class MenuFlowSmokeCheck
{
    const string Flag = "RealBus.MenuFlowSmoke";
    const string RoutePathKey = "RealBus.MenuFlowSmoke.Route";
    const string AssignmentsExistedKey = "RealBus.MenuFlowSmoke.AssignmentsExisted";
    const string AssignmentsBackupKey = "RealBus.MenuFlowSmoke.AssignmentsBackup";
    const string ActiveRouteExistedKey = "RealBus.MenuFlowSmoke.ActiveRouteExisted";
    const string ActiveRouteBackupKey = "RealBus.MenuFlowSmoke.ActiveRouteBackup";
    const string RoutePath =
        "Assets/_Game/Routes/NBO_3rd_Parklands_Avenue_Aga_Kan_Hospital_Junction_-_Trufi_Stop_via_Stima_Plaza 1.asset";

    static double startedAt;
    static double loadRequestedAt = -1;
    static double worldPhaseAt = -1;
    static double deadlineAt = -1;
    static bool loadRequested;
    static bool finished;
    static string lastStatus;

    static MenuFlowSmokeCheck() { EditorApplication.update += Tick; }

    public static void Run()
    {
        if (!Application.isBatchMode)
        {
            Debug.LogError("MenuFlowSmokeCheck is a batch-only check; it exits Unity when finished.");
            return;
        }

        startedAt = 0;
        loadRequestedAt = worldPhaseAt = deadlineAt = -1;
        loadRequested = finished = false;
        lastStatus = null;
        SnapshotPreference(DispatcherManager.AssignmentsPrefsKey, AssignmentsExistedKey, AssignmentsBackupKey);
        SnapshotPreference(DispatcherManager.ActiveRoutePrefsKey, ActiveRouteExistedKey, ActiveRouteBackupKey);
        Debug.Log("MENU FLOW: opening MainMenu and entering play mode.");
        SessionState.SetString(RoutePathKey, RoutePath);
        SessionState.SetBool(Flag, true);
        EditorSceneManager.OpenScene("Assets/_Game/Scenes/MainMenu.unity");
        EditorApplication.EnterPlaymode();
    }

    static void Tick()
    {
        if (!SessionState.GetBool(Flag, false)) return;
        if (finished) return;
        // EditorApplication.update also runs outside play mode; the flow only
        // exists once the menu scene is actually playing.
        if (!EditorApplication.isPlaying) return;

        if (startedAt <= 0)
        {
            startedAt = EditorApplication.timeSinceStartup;
            Debug.Log($"MENU FLOW: play mode is up in '{SceneManager.GetActiveScene().name}', driving the menu.");
        }
        double now = EditorApplication.timeSinceStartup;

        if (!loadRequested)
        {
            SceneLoader loader = SceneLoader.Instance;
            GameState state = GameState.Instance;
            if (loader == null)
            {
                SceneLoader[] found = Object.FindObjectsByType<SceneLoader>(FindObjectsInactive.Include);
                if (found.Length > 0)
                {
                    var names = new System.Text.StringBuilder();
                    foreach (SceneLoader candidate in found)
                        names.Append(candidate != null
                            ? $"{candidate.gameObject.name}(active={candidate.gameObject.activeInHierarchy}) "
                            : "null ");
                    Debug.LogWarning(
                        $"MENU FLOW: SceneLoader.Instance is null but {found.Length} component(s) exist: {names}");
                    loader = found[0];
                }
                else
                {
                    loader = SceneLoader.EnsureExists();
                }
            }

            if (loader == null || state == null)
            {
                if (now - startedAt > 60)
                    Fail($"menu never produced SceneLoader/GameState (loader={loader != null} state={state != null})");
                return;
            }

            BusRoute route = AssetDatabase.LoadAssetAtPath<BusRoute>(SessionState.GetString(RoutePathKey, RoutePath));
            if (route == null)
            {
                Fail($"route asset not found at '{SessionState.GetString(RoutePathKey, RoutePath)}'");
                return;
            }

            DispatcherManager dispatcher = DispatcherManager.EnsureExists();
            DispatchAssignment assignment = dispatcher.GetOrCreateDraft(route, state.selectedCity);
            IReadOnlyList<DispatchDriver> drivers = dispatcher.Drivers;
            if (drivers.Count > 1) assignment.driverId = drivers[1].id;
            assignment.fareKES = Mathf.Clamp(route.baseFare + 7f, 1f, 2000f);
            assignment.departureTimeMinutes = 555f;
            assignment.targetDurationMinutes = Mathf.Clamp(route.estimatedTimeMinutes + 11f, 5f, 180f);
            if (!dispatcher.TryDispatch(route, assignment, state.selectedCity, out string dispatchError))
            {
                Fail($"dispatcher rejected the smoke assignment: {dispatchError}");
                return;
            }
            Debug.Log($"MENU FLOW: dispatched '{route.routeName}' with bus={assignment.busId}, " +
                $"driver={assignment.driverId}, fare={assignment.fareKES:F0}, " +
                $"departure={assignment.departureTimeMinutes:F0}, duration={assignment.targetDurationMinutes:F0}; loading gameplay.");
            loader.LoadGame();
            loadRequested = true;
            loadRequestedAt = now;
            deadlineAt = now + 240;
            return;
        }

        Scene active = SceneManager.GetActiveScene();
        bool inGameplay = active.IsValid() && active.name == "GameScene";

        if (inGameplay && worldPhaseAt < 0)
        {
            WorldReadyLoadingScreen world = WorldReadyLoadingScreen.Instance;
            if (world != null)
            {
                worldPhaseAt = now;
                Debug.Log(
                    $"MENU FLOW: WorldReadyLoadingScreen bootstrapped {now - loadRequestedAt:0.0}s after LoadGame(); " +
                    $"card visible={LoadingScreenUI.Instance != null && LoadingScreenUI.Instance.IsVisible}.");
            }
            else if (now - loadRequestedAt > 30)
            {
                Fail("GameScene activated but WorldReadyLoadingScreen was never created - the loading card cannot be released.");
                return;
            }
        }

        if (worldPhaseAt >= 0)
        {
            bool inProgress = LoadingScreenUI.GameplayLoadInProgress;
            bool cardVisible = LoadingScreenUI.Instance != null && LoadingScreenUI.Instance.IsVisible;
            string status = $"inProgress={inProgress} cardVisible={cardVisible} world={WorldReadyLoadingScreen.Instance != null}";
            if (status != lastStatus)
            {
                lastStatus = status;
                Debug.Log($"MENU FLOW: {status} at {now - loadRequestedAt:0.0}s.");
            }

            if (!inProgress && WorldReadyLoadingScreen.Instance == null)
            {
                if (!DispatchScheduleSettled() && now - loadRequestedAt < 90f)
                    return;
                bool assignmentPassed = AuditDispatchAssignment();
                bool passed = !cardVisible && assignmentPassed;
                Debug.Log(
                    $"MENU FLOW PASS: card released {now - loadRequestedAt:0.0}s after LoadGame(); " +
                    $"worldPhase={worldPhaseAt - loadRequestedAt:0.0}s scene={active.name} cardVisible={cardVisible} " +
                    $"dispatchPassed={assignmentPassed} passed={passed}.");
                Finish(passed);
                return;
            }
        }

        if (now >= deadlineAt)
        {
            Fail(
                $"timed out after {now - loadRequestedAt:0}s; scene={active.name} " +
                $"world={WorldReadyLoadingScreen.Instance != null} " +
                $"inProgress={LoadingScreenUI.GameplayLoadInProgress} " +
                $"cardVisible={LoadingScreenUI.Instance != null && LoadingScreenUI.Instance.IsVisible}");
        }
    }

    static bool AuditDispatchAssignment()
    {
        MissionManager mission = MissionManager.Instance;
        if (mission == null || mission.currentRoute == null || DispatcherManager.Instance == null ||
            !DispatcherManager.Instance.TryGetActiveAssignment(mission.currentRoute, out DispatchAssignment assignment))
        {
            Debug.LogError("MENU FLOW: active dispatch assignment did not reach GameScene.");
            return false;
        }

        DriverShiftSystem shift = DriverShiftSystem.Instance;
        ScheduleManager schedule = ScheduleManager.Instance;
        float expectedLastArrival = assignment.departureTimeMinutes + assignment.targetDurationMinutes;
        float actualLastArrival = schedule != null
            ? schedule.GetScheduledArrival(Mathf.Max(0, mission.currentRoute.stops.Length - 1))
            : 0f;
        bool busPassed = BusFleetManager.Instance != null && BusFleetManager.Instance.GetSelectedBusId() == assignment.busId;
        bool driverPassed = shift != null && shift.assignedDriverId == assignment.driverId;
        bool farePassed = Mathf.Approximately(DispatcherManager.Instance.GetFareForRoute(mission.currentRoute), assignment.fareKES);
        bool schedulePassed = Mathf.Abs(actualLastArrival - expectedLastArrival) < 0.01f;
        bool passed = busPassed && driverPassed && farePassed && schedulePassed;
        Debug.Log($"MENU FLOW dispatchAudit bus={busPassed} driver={driverPassed} fare={farePassed} " +
            $"schedule={schedulePassed} assigned={assignment.busId}/{assignment.driverId}/KES{assignment.fareKES:F0}/" +
            $"{assignment.departureTimeMinutes:F0}+{assignment.targetDurationMinutes:F0}m actualLast={actualLastArrival:F1} passed={passed}");
        return passed;
    }

    static bool DispatchScheduleSettled()
    {
        MissionManager mission = MissionManager.Instance;
        if (mission == null || !mission.routeActive || mission.currentRoute == null || ScheduleManager.Instance == null)
            return false;
        int lastStop = Mathf.Max(0, mission.currentRoute.stops.Length - 1);
        return ScheduleManager.Instance.GetScheduledArrival(lastStop) > 0f;
    }

    static void Fail(string reason)
    {
        Debug.LogError($"MENU FLOW FAIL: {reason}");
        Finish(false);
    }

    static void Finish(bool passed)
    {
        finished = true;
        SessionState.SetBool(Flag, false);
        RestorePreference(DispatcherManager.AssignmentsPrefsKey, AssignmentsExistedKey, AssignmentsBackupKey);
        RestorePreference(DispatcherManager.ActiveRoutePrefsKey, ActiveRouteExistedKey, ActiveRouteBackupKey);
        PlayerPrefs.Save();
        EditorApplication.Exit(passed ? 0 : 2);
    }

    static void SnapshotPreference(string key, string existedSessionKey, string valueSessionKey)
    {
        bool existed = PlayerPrefs.HasKey(key);
        SessionState.SetBool(existedSessionKey, existed);
        SessionState.SetString(valueSessionKey, existed ? PlayerPrefs.GetString(key) : string.Empty);
    }

    static void RestorePreference(string key, string existedSessionKey, string valueSessionKey)
    {
        if (SessionState.GetBool(existedSessionKey, false))
            PlayerPrefs.SetString(key, SessionState.GetString(valueSessionKey, string.Empty));
        else
            PlayerPrefs.DeleteKey(key);
        SessionState.EraseString(valueSessionKey);
        SessionState.EraseBool(existedSessionKey);
    }
}
#endif
