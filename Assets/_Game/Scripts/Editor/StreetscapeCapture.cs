#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Batch-only: plays GameScene, moves the bus 450 m along its route
/// (REALBUS_CAPTURE_ALONG), waits for the street to fill, and captures the
/// exterior view at noon, dusk and night, then a driver's view of the nearest
/// STOP or GIVE WAY board, so streetscape changes can be compared without the
/// editor UI. Logs street furniture counts (lines starting with CAPTURE).
/// Run with <c>-executeMethod StreetscapeCapture.Run</c>. Output:
/// REALBUS_CAPTURE_DIR (default /tmp/realbus-streetscape): day.png, dusk.png,
/// night.png, sign.png.
/// </summary>
[InitializeOnLoad]
public static class StreetscapeCapture
{
    const string Key = "RealBus.StreetscapeCapture";
    static double started;
    static int stage;
    static float stageAt;

    static StreetscapeCapture() { EditorApplication.update += Tick; }

    public static void Run()
    {
        if (!Application.isBatchMode) return;
        SessionState.SetBool(Key, true);
        SessionState.SetInt(Key + ".stage", 0);
        EditorSceneManager.OpenScene("Assets/_Game/Scenes/GameScene.unity");
        EditorApplication.EnterPlaymode();
    }

    static string Dir()
    {
        string dir = System.Environment.GetEnvironmentVariable("REALBUS_CAPTURE_DIR");
        if (string.IsNullOrEmpty(dir)) dir = "/tmp/realbus-streetscape";
        System.IO.Directory.CreateDirectory(dir);
        return dir;
    }

    static void Tick()
    {
        if (!SessionState.GetBool(Key, false) || !EditorApplication.isPlaying) return;
        if (started == 0) started = EditorApplication.timeSinceStartup;
        double elapsed = EditorApplication.timeSinceStartup - started;
        if (elapsed > 420) { Debug.LogError("CAPTURE timed out"); Finish(3); return; }

        var bus = MissionManager.Instance != null ? MissionManager.Instance.busController : null;
        var city = Object.FindAnyObjectByType<LiveCityStreamer>();
        var clock = TimeOfDaySystem.Instance;
        switch (stage)
        {
            case 0:
                if (bus == null || clock == null || city == null || !city.InitialPassComplete || elapsed < 45) return;
                clock.followScheduleManager = false;
                clock.advanceTimeAutomatically = false;
                SetTime(clock, 13f * 60f);
                MoveOntoRoute(bus);
                MobileCameraController.Instance?.SetPreset(BusCameraPreset.Exterior);
                Next(); return;
            case 1:
                if (Time.time - stageAt < 25f) return;
                Capture("day.png");
                SetTime(clock, 18.6f * 60f);
                Next(); return;
            case 2:
                if (Time.time - stageAt < 4f) return;
                Capture("dusk.png");
                SetTime(clock, 21.5f * 60f);
                Next(); return;
            case 3:
                if (Time.time - stageAt < 4f) return;
                Capture("night.png");
                LogStats();
                SetTime(clock, 13f * 60f);
                Next(); return;
            case 4:
                if (Time.time - stageAt < 3f) return;
                CaptureNearestJunctionSign(bus);
                Finish(0); return;
        }
    }

    static void Next() { stage++; stageAt = Time.time; }

    /// <summary>Puts the bus on the route's own path a few hundred metres from the depot.</summary>
    static void MoveOntoRoute(BusController bus)
    {
        float wanted = 450f;
        string env = System.Environment.GetEnvironmentVariable("REALBUS_CAPTURE_ALONG");
        if (!string.IsNullOrEmpty(env)) float.TryParse(env, out wanted);
        var route = MissionManager.Instance != null ? MissionManager.Instance.currentRoute : null;
        var path = route != null ? route.pathPoints : null;
        if (path == null || path.Length < 2) { Debug.Log("CAPTURE no route path; staying at the depot"); return; }
        float travelled = 0f;
        for (int i = 1; i < path.Length; i++)
        {
            float step = Vector3.Distance(path[i - 1], path[i]);
            if (travelled + step < wanted || step < .5f) { travelled += step; continue; }
            Vector3 at = Vector3.Lerp(path[i - 1], path[i], Mathf.Clamp01((wanted - travelled) / step));
            Vector3 forward = path[i] - path[i - 1]; forward.y = 0f;
            bus.Teleport(at + Vector3.up * 1.2f, Quaternion.LookRotation(forward.normalized, Vector3.up));
            bus.SetParkingBrake(true);
            Debug.Log($"CAPTURE moved bus {wanted:0} m along the route to {at}");
            return;
        }
    }

    static void SetTime(TimeOfDaySystem clock, float minutes)
    {
        clock.currentTimeMinutes = minutes;
        clock.SetTimeOfDay(minutes);
    }

    static void LogStats()
    {
        int lights = 0, enabledLights = 0;
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
        {
            if (l.type == LightType.Directional) continue;
            lights++; if (l.enabled) enabledLights++;
        }
        Debug.Log($"CAPTURE stats nonDirectionalLights={lights} enabled={enabledLights} frame={Time.frameCount}");
        var furniture = StreetFurnitureStreamer.Instance;
        if (furniture != null)
        {
            var counts = new System.Text.StringBuilder();
            foreach (StreetFurnitureCatalog.Item item in System.Enum.GetValues(typeof(StreetFurnitureCatalog.Item)))
            {
                int n = furniture.CountPlanned(item);
                if (n > 0) counts.Append($" {item}={n}");
            }
            Debug.Log($"CAPTURE furniture planned={furniture.PlannedCount} spawned={furniture.SpawnedCount} realtime={furniture.RealtimeLightCount}{counts}");
        }
        int rails = 0;
        foreach (var filter in Object.FindObjectsByType<MeshFilter>())
            if (filter.name == "Guardrail") rails++;
        Debug.Log($"CAPTURE guardrails={rails}");
    }

    static void Capture(string name)
    {
        Camera camera = Camera.main;
        if (camera == null) return;
        var target = RenderTexture.GetTemporary(1600, 900, 24, RenderTextureFormat.Default, RenderTextureReadWrite.Linear, 1);
        var previousTarget = camera.targetTexture;
        var previousActive = RenderTexture.active;
        var image = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
            image.Apply();
            string path = System.IO.Path.Combine(Dir(), name);
            System.IO.File.WriteAllBytes(path, image.EncodeToPNG());
            Debug.Log($"CAPTURE wrote {path}");
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(image);
        }
    }

    /// <summary>
    /// A driver's view of the nearest STOP or GIVE WAY board: 14 m before it, in
    /// the lane beside it, so its facing and kerb position can be checked.
    /// </summary>
    static void CaptureNearestJunctionSign(BusController bus)
    {
        var furniture = StreetFurnitureStreamer.Instance;
        Camera camera = Camera.main;
        if (furniture == null || camera == null || bus == null) return;
        Transform best = null;
        float bestSqr = float.MaxValue;
        foreach (Transform t in furniture.GetComponentsInChildren<Transform>())
        {
            if (t.name != "SignStop" && t.name != "SignGiveWay") continue;
            float d = (t.position - bus.transform.position).sqrMagnitude;
            if (d < bestSqr) { bestSqr = d; best = t; }
        }
        if (best == null) { Debug.Log("CAPTURE no junction sign spawned near the bus"); return; }
        float side = RoadSpawnResolver.ResolveCountry()?.DrivesOnLeft ?? true ? 1f : -1f;
        Vector3 eye = best.position - best.forward * 14f + best.right * (side * 2.6f) + Vector3.up * 2.2f;
        camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(best.position + Vector3.up * 1.8f - eye));
        Capture("sign.png");
        Debug.Log($"CAPTURE sign {best.name} at {best.position} distance {Mathf.Sqrt(bestSqr):0} m");
    }

    static void Finish(int code)
    {
        SessionState.SetBool(Key, false);
        EditorApplication.Exit(code);
    }
}
#endif
