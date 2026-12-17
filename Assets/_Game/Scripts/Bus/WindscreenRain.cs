using UnityEngine;

/// <summary>
/// Rain on the windscreen, cleared by the wipers.
///
/// Drops gather on the glass as it rains, faster at speed because the bus drives
/// into the rain. Every pass of a blade clears the strip it sweeps. Left unwiped
/// in a downpour, the glass runs with a sheet of water you can barely see
/// through, so the wiper switch matters. When the rain stops the glass dries over
/// most of a minute.
///
/// How the clearing works: an "exposure" clock counts up with the rain (rate ×
/// time). The arc the blades sweep is split into <see cref="Bins"/> angle bins,
/// and as an arm passes over a bin the bin stores the clock. A spot on the glass
/// has had (clock − its bin's stored value) of rain since it was last wiped, or
/// the whole clock if no blade reaches it. The shader (RealBus/WindscreenRain)
/// draws photographed drops (Resources/Rain) and decides drop by drop whether
/// that is enough rain for the drop to be there, so drops build up in a random
/// order and vanish under the blade; each wipe reshuffles which ones return.
///
/// The glass is drawn only while the camera is inside the bus, which is the only
/// place the driver sees it from.
/// </summary>
[DisallowMultipleComponent]
public class WindscreenRain : MonoBehaviour
{
    public const int Bins = 64;
    public const string ShaderName = "RealBus/WindscreenRain";
    public const string ShaderResource = "Shaders/RealBusWindscreenRain";
    public const string DropsResource = "Rain/WindscreenDrops";
    public const string MistResource = "Rain/WindscreenMist";
    /// <summary>How readily each drop size gathers: the fine mist fills in quickly, large drops slowly.</summary>
    public const float MistCatchRate = 0.5f, DropCatchRate = 0.15f;

    public BusController bus;

    [Tooltip("Speed at which the glass collects twice the rain it does standing still.")]
    public float speedForDoubleRain = 60f;
    [Tooltip("Seconds for a wet windscreen to dry once the rain has stopped.")]
    public float dryingSeconds = 45f;
    [Tooltip("Draw the drops only while the camera is inside the bus.")]
    public bool onlyFromInside = true;
    [Tooltip("Glass covered by one repeat of the large-drop texture, metres.")]
    public float dropTileMetres = 0.7f;
    [Tooltip("Glass covered by one repeat of the fine-drop texture, metres.")]
    public float mistTileMetres = 0.25f;

    [Header("State")]
    [Tooltip("Rain collected since the glass was last dry.")]
    public float exposure;
    [Tooltip("0 dry .. 1 wet. Fades the drops in as it starts raining and out as the glass dries.")]
    public float glassWet;

    readonly float[] wipeExposure = new float[Bins];
    BusWipers wipers;
    GameObject glass;
    Material material;
    Bounds cabin;
    float lastAngle;
    bool haveAngle;

    static readonly int WipeExposureId = Shader.PropertyToID("_WipeExposure");
    static readonly int ExposureId = Shader.PropertyToID("_Exposure");
    static readonly int GlassWetId = Shader.PropertyToID("_GlassWet");
    static readonly int StreakId = Shader.PropertyToID("_Streak");
    static readonly int Pivot0Id = Shader.PropertyToID("_Pivot0");
    static readonly int Pivot1Id = Shader.PropertyToID("_Pivot1");
    static readonly int WipeId = Shader.PropertyToID("_Wipe");
    static readonly int RectId = Shader.PropertyToID("_Rect");

    void Awake()
    {
        if (bus == null) bus = GetComponent<BusController>();
    }

    void Update()
    {
        if (wipers == null && !TryGetComponent(out wipers)) return;
        if (!wipers.Built) return;
        if (glass == null && !Build()) return;

        WeatherSystem weather = WeatherSystem.Instance;
        float rain = weather != null ? RoadConditions.RainfallRate(weather.currentWeather, weather.weatherIntensity) : 0f;
        float speed = bus != null ? Mathf.Abs(bus.currentSpeedKmh) : 0f;
        float dt = Time.deltaTime;

        exposure += ExposureRate(rain, speed, speedForDoubleRain) * dt;
        glassWet = rain > 0f
            ? Mathf.MoveTowards(glassWet, 1f, dt / 3f)
            : Mathf.MoveTowards(glassWet, 0f, dt / Mathf.Max(0.1f, dryingSeconds));
        if (glassWet <= 0f && rain <= 0f && exposure > 0f)
        {
            // Dry glass: start the next shower clean.
            exposure = 0f;
            System.Array.Clear(wipeExposure, 0, Bins);
        }

        float angle = wipers.CurrentAngle;
        MarkSwept(wipeExposure, haveAngle ? lastAngle : angle, angle, wipers.parkedAngle, wipers.sweepDegrees, exposure);
        lastAngle = angle;
        haveAngle = true;

        bool show = glassWet > 0.001f && (!onlyFromInside || CameraInsideCabin());
        if (glass.activeSelf != show) glass.SetActive(show);
        if (!show) return;

        material.SetFloatArray(WipeExposureId, wipeExposure);
        material.SetFloat(ExposureId, exposure);
        material.SetFloat(GlassWetId, glassWet);
        material.SetFloat(StreakId, Mathf.InverseLerp(30f, 90f, speed));
    }

    // ── Rules (pure, mirrored by the shader) ─────────────────────────────

    /// <summary>Rain the glass collects per second: the rainfall, more of it the faster the bus drives into it.</summary>
    public static float ExposureRate(float rainfall01, float speedKmh, float speedForDouble = 60f)
        => Mathf.Clamp01(rainfall01) * (1f + Mathf.Max(0f, speedKmh) / Mathf.Max(1f, speedForDouble));

    /// <summary>Angle bin of a blade angle, or −1 off the swept arc.</summary>
    public static int BinFor(float angle, float parked, float sweep)
    {
        if (Mathf.Abs(sweep) < 0.01f) return -1;
        float t = (angle - parked) / sweep;
        if (t < 0f || t > 1f) return -1;
        return Mathf.Min(Bins - 1, Mathf.FloorToInt(t * Bins));
    }

    /// <summary>Stamps <paramref name="value"/> into every bin a blade crossed moving from one angle to another.</summary>
    public static void MarkSwept(float[] bins, float fromAngle, float toAngle, float parked, float sweep, float value)
    {
        if (bins == null || Mathf.Abs(sweep) < 0.01f) return;
        float t0 = Mathf.Clamp01((Mathf.Min(fromAngle, toAngle) - parked) / sweep);
        float t1 = Mathf.Clamp01((Mathf.Max(fromAngle, toAngle) - parked) / sweep);
        if (sweep < 0f) { float swap = t0; t0 = t1; t1 = swap; }
        int first = Mathf.Min(bins.Length - 1, Mathf.FloorToInt(t0 * bins.Length));
        int last = Mathf.Min(bins.Length - 1, Mathf.FloorToInt(t1 * bins.Length));
        for (int i = first; i <= last; i++) bins[i] = value;
    }

    /// <summary>
    /// Rain a spot of glass (bus-local x, y) has had since a blade last crossed it:
    /// the least over the arms that reach it, or all of it where none does.
    /// </summary>
    public static float RainSinceWiped(Vector2 spot, Vector2[] pivots, float parked, float sweep,
        float bladeInner, float bladeOuter, float[] bins, float exposure)
    {
        float since = exposure;
        if (pivots == null || bins == null) return since;
        foreach (Vector2 pivot in pivots)
        {
            Vector2 d = spot - pivot;
            float r = d.magnitude;
            if (r < bladeInner || r > bladeOuter) continue;
            // An arm at angle a about Z points along (−sin a, cos a).
            float angle = Mathf.Atan2(-d.x, d.y) * Mathf.Rad2Deg;
            int bin = BinFor(angle, parked, sweep);
            if (bin < 0) continue;
            since = Mathf.Min(since, exposure - bins[bin]);
        }
        return since;
    }

    /// <summary>Share of drop sites that hold a drop after this much rain, for a drop size's catch rate.</summary>
    public static float Coverage(float rainSinceWiped, float catchRate)
        => 1f - Mathf.Exp(-Mathf.Max(0f, rainSinceWiped) * Mathf.Max(0f, catchRate));

    // ── Building ─────────────────────────────────────────────────────────

    bool CameraInsideCabin()
    {
        Camera camera = Camera.main;
        if (camera == null) return false;
        Vector3 local = transform.InverseTransformPoint(camera.transform.position);
        return cabin.Contains(local);
    }

    bool Build()
    {
        Shader shader = Resources.Load<Shader>(ShaderResource);
        if (shader == null) shader = Shader.Find(ShaderName);
        if (shader == null || !shader.isSupported)
        {
            enabled = false;
            Debug.LogWarning("WindscreenRain: RealBus/WindscreenRain shader is missing or unsupported; no drops on the glass.");
            return false;
        }
        Texture2D drops = Resources.Load<Texture2D>(DropsResource);
        Texture2D mist = Resources.Load<Texture2D>(MistResource);
        if (drops == null || mist == null)
        {
            enabled = false;
            Debug.LogWarning("WindscreenRain: Resources/Rain drop textures are missing (run tools/build_rain_textures.py); no drops on the glass.");
            return false;
        }

        Bounds body = VehicleBodyFrame.LocalVisualBounds(transform);
        cabin = body;
        cabin.Expand(new Vector3(-0.05f, -0.05f, 0.1f));

        Rect rect = wipers.GlassRect;
        float z = wipers.GlassZ + 0.012f;   // just behind the blades, which sit at +0.03
        var mesh = new Mesh { name = "Windscreen Rain" };
        mesh.vertices = new[]
        {
            new Vector3(rect.xMin, rect.yMin, z), new Vector3(rect.xMax, rect.yMin, z),
            new Vector3(rect.xMin, rect.yMax, z), new Vector3(rect.xMax, rect.yMax, z),
        };
        mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
        mesh.RecalculateBounds();

        material = new Material(shader) { name = "Windscreen Rain (instance)" };
        material.SetTexture("_DropTex", drops);
        material.SetTexture("_MistTex", mist);
        material.SetFloat("_DropTile", dropTileMetres);
        material.SetFloat("_MistTile", mistTileMetres);
        material.SetFloat("_DropCatch", DropCatchRate);
        material.SetFloat("_MistCatch", MistCatchRate);
        material.SetFloatArray(WipeExposureId, wipeExposure);
        Vector2 p0 = wipers.PivotXY(0);
        Vector2 p1 = wipers.PivotCount > 1 ? wipers.PivotXY(1) : p0;
        material.SetVector(Pivot0Id, p0);
        material.SetVector(Pivot1Id, p1);
        material.SetVector(WipeId, new Vector4(wipers.parkedAngle, wipers.sweepDegrees, wipers.BladeInner, wipers.BladeOuter));
        material.SetVector(RectId, new Vector4(rect.xMin, rect.yMin, rect.xMax, rect.yMax));

        // "Wiper" prefix: VehicleBodyFrame leaves it out of the body's bounds.
        glass = new GameObject("WiperGlass_Rain");
        glass.transform.SetParent(transform, false);
        glass.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = glass.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        glass.SetActive(false);
        return true;
    }

    void OnDestroy()
    {
        if (material != null) Destroy(material);
        if (glass != null)
        {
            var filter = glass.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null) Destroy(filter.sharedMesh);
        }
    }
}
