using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Places street lights along every built road and switches them on at night.
///
/// Street lights are baked into the road mesh build: after each OSM way is turned
/// into a road ribbon, <see cref="PlaceLightsAlongRoad"/> stamps light poles at a
/// fixed interval along the centreline. Each pole carries a <see cref="Light"/>
/// whose <see cref="Light.enabled"/> follows the time-of-day twilight fade and camera radius.
///
/// The imported pack asset (<c>Resources/StreetLights/StreetLight</c>) is a
/// presentation scene rather than a single lamp: it ships a 55 m ground plane, two
/// lamp posts, three realtime spot lights and a camera. Instancing it raw along every
/// road put hundreds of cameras and thousands of lights in the city, which is what
/// made the first minutes of play crawl. <see cref="BuildTemplate"/> extracts one lamp
/// subtree once and every placement clones that clean template instead.
/// </summary>
public class StreetLightManager : MonoBehaviour
{
    public static StreetLightManager Instance { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void EnsureInstance()
    {
        if (Instance != null) return;
        var existing = UnityEngine.Object.FindAnyObjectByType<StreetLightManager>();
        if (existing != null) { Instance = existing; return; }
        var go = new GameObject("StreetLightManager");
        Instance = go.AddComponent<StreetLightManager>();
        DontDestroyOnLoad(go);
    }
    [Header("Street Light Prefab")]
    [Tooltip("FBX/prefab for the street light pole. A Light component is added at runtime if missing.")]
    public GameObject streetLightPrefab;

    [Header("Placement")]
    [Tooltip("Metres between street lights along each road.")]
    [Min(5f)] public float spacingMeters = 40f;
    [Tooltip("Lamp height for the generated fallback pole. Imported models use their own measured height.")]
    public float lightHeightMeters = 7f;
    [Tooltip("Only place lights on road types that carry traffic at night.")]
    public bool onlyMajorRoads = false;
    [Tooltip("Budget for one road set. Without a ceiling a dense city asks for thousands of poles and lights.")]
    public int maxStreetLights = 700;

    [Header("Night Behaviour")]
    [Tooltip("Light intensity after dark (TimeOfDaySystem.nightStreetLightIntensity is the fallback).")]
    public float nightIntensity = 1.15f;
    [Tooltip("Light colour after dark - warm sodium-style street lighting.")]
    public Color nightLightColor = new Color(1f, 0.92f, 0.78f, 1f);
    [Tooltip("Light colour in daylight (lights are off, but the emissive texture may still read).")]
    public Color dayLightColor = Color.white;
    [Tooltip("Only lamps this close to the camera are switched on. Distant lamps keep their mesh but cost no light.")]
    public float activeLightRadiusMeters = 320f;

    [Header("References")]
    public TimeOfDaySystem timeOfDay;

    // Every placed street light, so they can all be toggled together at dusk/dawn.
    readonly List<Light> _streetLights = new();
    bool _timeOfDaySubscribed;
    float _nextLightRefresh;
    Transform _lightFocus;
    int _placed;

    // The cleaned, single-lamp template every placement clones.
    GameObject _template;
    Vector3 _lampHeadLocal;
    Vector3 _armLocal = Vector3.right;
    bool _templateBuilt;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        // Auto-load the street light prefab from Resources if not assigned.
        if (streetLightPrefab == null)
        {
            streetLightPrefab = Resources.Load<GameObject>("StreetLights/StreetLight");
            if (streetLightPrefab == null)
                Debug.LogWarning("[StreetLightManager] No street light prefab found at Resources/StreetLights/StreetLight.");
        }
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        UnsubscribeTimeOfDay();
    }

    void Update()
    {
        if (timeOfDay == null) timeOfDay = TimeOfDaySystem.Instance;
        if (timeOfDay == null) return;

        if (!_timeOfDaySubscribed)
        {
            _timeOfDaySubscribed = true;
            // TimeOfDaySystem doesn't expose an event, so poll once per frame.
            // The cost is a single boolean read and a Light.enabled write only when it changes.
        }

        // Toggling thousands of lights every frame is wasted work: only lamps near
        // the camera can contribute a pixel, and the set of nearby lamps changes at
        // walking pace. Refresh a few times per second instead.
        if (Time.unscaledTime < _nextLightRefresh) return;
        _nextLightRefresh = Time.unscaledTime + .35f;

        float nightFactor = timeOfDay.ArtificialLightFactor;
        bool needsLight = nightFactor > 0.005f;
        if (needsLight && _lightFocus == null) _lightFocus = ResolveLightFocus();
        float radiusSqr = activeLightRadiusMeters * activeLightRadiusMeters;
        Vector3 focus = _lightFocus != null ? _lightFocus.position : Vector3.zero;
        bool haveFocus = _lightFocus != null;

        for (int i = _streetLights.Count - 1; i >= 0; i--)
        {
            Light light = _streetLights[i];
            if (light == null)
            {
                _streetLights.RemoveAt(i);
                continue;
            }

            bool inRange = needsLight && (!haveFocus ||
                (light.transform.position - focus).sqrMagnitude <= radiusSqr);
            if (light.enabled != inRange) light.enabled = inRange;
            Color targetColor = inRange ? nightLightColor : dayLightColor;
            if (light.color != targetColor) light.color = targetColor;
            float targetIntensity = nightIntensity * nightFactor;
            if (inRange && Mathf.Abs(light.intensity - targetIntensity) > 0.01f)
                light.intensity = targetIntensity;
        }
    }

    /// <summary>
    /// Call when the road hierarchy is rebuilt. The old poles are destroyed with their
    /// parent, so the placement budget and the lamp list have to start empty or a
    /// reload would silently run out of budget three roads into the new city.
    /// </summary>
    public void BeginRoadSet()
    {
        _placed = 0;
        _streetLights.Clear();
    }

    static Transform ResolveLightFocus()
    {
        var camera = Camera.main;
        if (camera != null) return camera.transform;

        var mission = MissionManager.Instance;
        if (mission != null && mission.busController != null)
            return mission.busController.transform;

        var bus = Object.FindAnyObjectByType<BusController>();
        return bus != null ? bus.transform : null;
    }

    /// <summary>
    /// Call from <see cref="OSMRoadMeshBuilder"/> after each road way is built.
    /// Places street lights spaced evenly (40m apart) along the baked centreline points.
    /// </summary>
    public void PlaceLightsAlongRoad(List<Vector3> points, OSMWay way, float roadWidth, Transform parent = null)
    {
        if (points == null || points.Count < 2) return;
        if (_placed >= maxStreetLights) return;

        GameObject template = EnsureTemplate();
        if (template == null) return;

        if (onlyMajorRoads && !IsMajorRoad(way)) return;

        float spacing = Mathf.Max(10f, spacingMeters);
        float halfWidth = roadWidth * 0.5f;

        // Calculate total road length
        float totalRoadLength = 0f;
        for (int i = 1; i < points.Count; i++)
            totalRoadLength += Vector3.Distance(points[i - 1], points[i]);

        // Don't clutter tiny intersection connectors or micro-segments under 20m
        if (totalRoadLength < 20f) return;

        // Offset lights to the left of the driving direction so they stand
        // clear of the bus lane on left-traffic countries (and vice versa).
        bool leftTraffic = RoadSpawnResolver.ResolveCountry()?.DrivesOnLeft == true;
        float sideSign = leftTraffic ? -1f : 1f;

        // Walk along the road polyline placing lights spaced exactly `spacing` meters apart
        float targetDist = spacing * 0.5f;
        float currentDist = 0f;
        int lightIndex = 0;

        for (int i = 1; i < points.Count && _placed < maxStreetLights; i++)
        {
            Vector3 from = points[i - 1];
            Vector3 to = points[i];
            float segLen = Vector3.Distance(from, to);
            if (segLen < 0.01f) continue;

            Vector3 direction = (to - from) / segLen;
            Vector3 lateral = Vector3.Cross(Vector3.up, direction).normalized * sideSign * (halfWidth + 1.2f);
            Vector3 towardRoad = -lateral.normalized;

            while (targetDist <= currentDist + segLen && _placed < maxStreetLights)
            {
                float t = Mathf.Clamp01((targetDist - currentDist) / segLen);
                Vector3 position = Vector3.Lerp(from, to, t) + lateral;
                position.y = Mathf.Lerp(from.y, to.y, t) + 0.02f;

                Quaternion rotation = _armLocal.sqrMagnitude > .01f
                    ? Quaternion.FromToRotation(_armLocal, towardRoad)
                    : Quaternion.LookRotation(direction, Vector3.up);

                var pole = Instantiate(template, position, rotation, parent);
                pole.name = $"StreetLight_{way.id}_{lightIndex++}";
                pole.transform.localScale = Vector3.one;
                pole.SetActive(true);

                Transform head = pole.transform.Find("LampHead");
                Light light = head != null ? head.GetComponent<Light>() : null;
                if (light == null)
                {
                    light = pole.AddComponent<Light>();
                    light.type = LightType.Point;
                    light.range = 22f;
                    light.transform.localPosition = _lampHeadLocal;
                }

                light.color = nightLightColor;
                light.intensity = nightIntensity;
                light.enabled = false;

                _streetLights.Add(light);
                _placed++;

                targetDist += spacing;
            }

            currentDist += segLen;
        }
    }

    /// <summary>
    /// The imported pack is a whole presentation scene. Pick the tallest single lamp
    /// subtree, drop the ground plane and every camera/light it carries, and cache the
    /// result as a hidden template. A missing pack falls back to a generated pole so
    /// a city without the import still has street lighting.
    /// </summary>
    GameObject EnsureTemplate()
    {
        if (_templateBuilt) return _template;
        _templateBuilt = true;
        _template = streetLightPrefab != null
            ? BuildTemplate(streetLightPrefab)
            : BuildFallbackTemplate();
        return _template;
    }

    GameObject BuildTemplate(GameObject source)
    {
        GameObject sample = Instantiate(source);
        sample.name = "StreetLightSource";
        try
        {
            // The source is a presentation scene: it carries a camera, spot lights
            // and a large ground plane. Silence and move it before measuring so it
            // cannot render into the scene for the frame the template is built.
            foreach (var camera in sample.GetComponentsInChildren<Camera>(true))
                camera.enabled = false;
            foreach (var listener in sample.GetComponentsInChildren<AudioListener>(true))
                listener.enabled = false;
            foreach (var light in sample.GetComponentsInChildren<Light>(true))
                light.enabled = false;
            sample.transform.position = new Vector3(0f, -10000f, 0f);

            Transform lamp = SelectTallestLamp(sample.transform);
            if (lamp == null)
                return BuildFallbackTemplate();

            var root = new GameObject("StreetLightTemplate");
            root.hideFlags = HideFlags.DontSave;
            var copy = Instantiate(lamp.gameObject, root.transform, false);
            copy.name = "LampModel";

            // The source scene's presentation lights and cameras are not part of a
            // street lamp. Disable them on the copy before anything clones it.
            foreach (var camera in copy.GetComponentsInChildren<Camera>(true))
                camera.enabled = false;
            foreach (var listener in copy.GetComponentsInChildren<AudioListener>(true))
                listener.enabled = false;
            foreach (var light in copy.GetComponentsInChildren<Light>(true))
                light.enabled = false;
            foreach (var collider in copy.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;

            // The copy is still active so renderer bounds are meaningful; the root is
            // hidden once the lamp has been moved onto its own base and measured.
            MeasureLamp(copy.transform, root.transform, out _lampHeadLocal, out _armLocal);
            AddLamp(root.transform, _lampHeadLocal);
            root.SetActive(false);
            return root;
        }
        finally
        {
            Destroy(sample);
        }
    }

    static Transform SelectTallestLamp(Transform root)
    {
        Transform best = null;
        float bestHeight = 0f;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            if (!TryMeasureBounds(child, out Bounds bounds)) continue;
            // A flat, wide mesh at the root is the pack's presentation ground.
            if (bounds.size.y < .15f && Mathf.Max(bounds.size.x, bounds.size.z) > 4f) continue;
            if (bounds.size.y <= bestHeight) continue;
            bestHeight = bounds.size.y;
            best = child;
        }
        return best;
    }

    /// <summary>
    /// Moves the chosen lamp so its pole base is the template origin, and returns the
    /// lamp head position plus the horizontal arm direction in template space.
    /// </summary>
    static void MeasureLamp(Transform lamp, Transform template, out Vector3 headLocal, out Vector3 armLocal)
    {
        headLocal = new Vector3(0f, 6f, 0f);
        armLocal = Vector3.right;

        if (!TryMeasureBounds(lamp, out Bounds bounds))
            return;

        // The pole is the tallest renderer; the arm and lamp head are the shallow
        // band at its top. Their horizontal offset from the pole is the arm axis.
        Renderer poleRenderer = null;
        float poleHeight = 0f;
        foreach (var renderer in lamp.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            if (renderer.bounds.size.y > poleHeight)
            {
                poleHeight = renderer.bounds.size.y;
                poleRenderer = renderer;
            }
        }

        Vector3 poleCentre = poleRenderer != null ? poleRenderer.bounds.center : bounds.center;
        Vector3 poleBase = new Vector3(poleCentre.x, bounds.min.y, poleCentre.z);
        // Root the pole's foot at the template origin; the whole subtree moves with it.
        lamp.position -= poleBase - template.position;

        // Measure again after the move: the head tests compare against fresh bounds.
        if (!TryMeasureBounds(lamp, out Bounds shifted))
            return;

        Vector3 headSum = Vector3.zero;
        int headCount = 0;
        foreach (var renderer in lamp.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null || renderer == poleRenderer) continue;
            Bounds r = renderer.bounds;
            if (r.size.y > poleHeight * .45f) continue;      // another vertical pole
            if (r.center.y < shifted.min.y + shifted.size.y * .6f) continue; // not the head
            headSum += r.center;
            headCount++;
        }

        if (headCount > 0)
        {
            Vector3 headCentre = headSum / headCount;
            headLocal = headCentre - template.position;
            headLocal.y = Mathf.Clamp(headLocal.y, 3f, shifted.size.y);
            Vector3 flat = new Vector3(headLocal.x, 0f, headLocal.z);
            if (flat.sqrMagnitude > .04f) armLocal = flat.normalized;
        }
        else
        {
            headLocal = new Vector3(0f, shifted.size.y - .5f, 0f);
        }
    }

    static bool TryMeasureBounds(Transform root, out Bounds bounds)
    {
        bounds = default;
        bool has = false;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            if (!has)
            {
                bounds = renderer.bounds;
                has = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }
        return has;
    }

    void AddLamp(Transform template, Vector3 headLocal)
    {
        var lamp = new GameObject("LampHead");
        lamp.transform.SetParent(template, false);
        lamp.transform.localPosition = headLocal;
        var light = lamp.AddComponent<Light>();
        light.type = LightType.Point;
        light.range = 22f;
        light.intensity = nightIntensity;
        light.color = nightLightColor;
        light.enabled = false;
        light.shadows = LightShadows.None;
    }

    GameObject BuildFallbackTemplate()
    {
        var root = new GameObject("StreetLightFallback");
        root.SetActive(false);
        root.hideFlags = HideFlags.DontSave;

        float height = Mathf.Max(3f, lightHeightMeters);
        var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        pole.name = "Pole";
        // CreatePrimitive adds a collider; disabling it keeps clones collider-free
        // without a deferred Destroy that the already-cloned copies would miss.
        var poleCollider = pole.GetComponent<Collider>();
        if (poleCollider != null) poleCollider.enabled = false;
        pole.transform.SetParent(root.transform, false);
        pole.transform.localScale = new Vector3(.14f, height * .5f, .14f);
        pole.transform.localPosition = new Vector3(0f, height * .5f, 0f);

        var arm = GameObject.CreatePrimitive(PrimitiveType.Cube);
        arm.name = "Arm";
        var armCollider = arm.GetComponent<Collider>();
        if (armCollider != null) armCollider.enabled = false;
        arm.transform.SetParent(root.transform, false);
        arm.transform.localScale = new Vector3(1.6f, .09f, .09f);
        arm.transform.localPosition = new Vector3(.8f, height - .15f, 0f);

        _lampHeadLocal = new Vector3(1.55f, height - .35f, 0f);
        _armLocal = Vector3.right;
        AddLamp(root.transform, _lampHeadLocal);
        return root;
    }

    static bool IsMajorRoad(OSMWay way)
    {
        string type = way.GetRoadType();
        return type == "motorway" || type == "trunk" || type == "primary" ||
               type == "secondary" || type == "tertiary";
    }

    void UnsubscribeTimeOfDay()
    {
        _timeOfDaySubscribed = false;
    }
}
