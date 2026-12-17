using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lightning and thunder.
///
/// Strikes come at random, as a storm's do: the wait between them is drawn from
/// an exponential distribution (a Poisson process), so there are lulls and
/// bursts rather than a metronome, and the rate follows the storm's strength.
/// Each strike is planned at random too (<see cref="PlanStrike"/>):
///
///  • where: a bearing all round and a distance from a few hundred metres to
///    about nine kilometres, more of them far than near;
///  • what: a flash inside the cloud that only lights the sky, or a bolt to the
///    ground you can see, drawn as a jagged branching channel;
///  • how: one to four return strokes a few tens of milliseconds apart, the
///    flicker real lightning has.
///
/// The flash lights the city (a directional light from the strike's side), the
/// clouds and sky (<see cref="Flash"/>, read by SkyEnvironmentController) and the
/// fog (FogController, AtmosphericFog). The thunder follows after the time sound
/// takes to cover the distance, three seconds a kilometre: a crack overhead for
/// a close strike, a low roll for a far one (WeatherAudio).
///
/// A downpour that is not yet a thunderstorm now and then flickers and grumbles
/// in the distance. Added by RainController.
/// </summary>
[DisallowMultipleComponent]
public class LightningSystem : MonoBehaviour
{
    public static LightningSystem Instance { get; private set; }

    /// <summary>How brightly lightning lights the sky right now: 0, up to about 1.5 for a close strike.</summary>
    public static float Flash { get; private set; }

    [Header("How often")]
    [Tooltip("Strikes a minute in a full thunderstorm.")]
    public float stormStrikesPerMinute = 7f;
    [Tooltip("Distant strikes a minute in heavy rain that is not yet a thunderstorm.")]
    public float heavyRainStrikesPerMinute = 0.5f;
    [Tooltip("Shortest wait between strikes.")]
    public float minGapSeconds = 2f;

    [Header("Where")]
    public float nearestStrikeKm = 0.25f;
    public float furthestStrikeKm = 9f;
    [Range(0f, 1f), Tooltip("Share of strikes that reach the ground as a visible bolt; the rest flash inside the cloud.")]
    public float cloudToGroundShare = 0.4f;

    [Header("Flash")]
    public Color flashColor = new Color(0.82f, 0.87f, 1f);
    [Tooltip("Directional light intensity of a strike about a kilometre away.")]
    public float flashLightIntensity = 2.6f;

    [Header("Bolt")]
    [Tooltip("Bolts are drawn this far out (or inside the camera's far plane); their size on screen follows the strike's real distance.")]
    public float boltDistanceMetres = 650f;
    public Color boltGlowColor = new Color(0.62f, 0.72f, 1f);

    [Header("Thunder")]
    [Range(0f, 1f)] public float thunderVolume = 1f;

    // ── Rules (pure) ─────────────────────────────────────────────────────

    /// <summary>One planned strike.</summary>
    public struct Strike
    {
        public float distanceKm;
        public float bearingDegrees;
        public bool toGround;
        /// <summary>Seconds after the first stroke that each stroke flashes.</summary>
        public float[] strokeTimes;
        /// <summary>Peak brightness of each stroke, before distance.</summary>
        public float[] strokePeaks;
        public int seed;
    }

    /// <summary>Strikes a minute for the weather; none outside heavy rain and storms.</summary>
    public static float StrikesPerMinute(WeatherState state, float intensity, float stormRate, float heavyRainRate)
    {
        float i = Mathf.Clamp01(intensity);
        if (state == WeatherState.Thunderstorm) return Mathf.Max(0f, stormRate) * Mathf.Lerp(0.45f, 1f, i);
        if (state == WeatherState.HeavyRain && i > 0.6f) return Mathf.Max(0f, heavyRainRate);
        return 0f;
    }

    /// <summary>
    /// Seconds until the next strike for a rate and a uniform random number: an
    /// exponential wait, so strikes bunch and pause like a real storm's.
    /// </summary>
    public static float NextGapSeconds(float strikesPerMinute, float random01, float minGap)
    {
        if (strikesPerMinute <= 0f) return float.PositiveInfinity;
        float u = Mathf.Clamp(random01, 0f, 0.9999f);
        return Mathf.Max(minGap, -Mathf.Log(1f - u) * 60f / strikesPerMinute);
    }

    /// <summary>How bright a strike looks from <paramref name="distanceKm"/>, about 1 at a kilometre.</summary>
    public static float BrightnessAt(float distanceKm) => 1.5f / (0.5f + Mathf.Max(0.05f, distanceKm));

    /// <summary>Plans a strike from a seeded random stream.</summary>
    public static Strike PlanStrike(System.Random random, float nearestKm, float furthestKm, float toGroundShare)
    {
        float u = (float)random.NextDouble();
        var strike = new Strike
        {
            // Area grows with distance, so far strikes outnumber near ones.
            distanceKm = Mathf.Lerp(nearestKm, furthestKm, Mathf.Sqrt(u)),
            bearingDegrees = (float)random.NextDouble() * 360f,
            toGround = random.NextDouble() < toGroundShare,
            seed = random.Next(),
        };
        int strokes = strike.toGround ? 2 + random.Next(3) : 1 + random.Next(3);
        strike.strokeTimes = new float[strokes];
        strike.strokePeaks = new float[strokes];
        float time = 0f;
        for (int s = 0; s < strokes; s++)
        {
            strike.strokeTimes[s] = time;
            strike.strokePeaks[s] = s == 0 ? 1f : Mathf.Lerp(0.45f, 0.9f, (float)random.NextDouble());
            time += Mathf.Lerp(0.04f, 0.16f, (float)random.NextDouble());
        }
        return strike;
    }

    /// <summary>
    /// Flash level of a strike's strokes at <paramref name="t"/> seconds after the
    /// first: each stroke rises in a few milliseconds and dies away over tens.
    /// </summary>
    public static float FlashAt(Strike strike, float t)
    {
        if (strike.strokeTimes == null) return 0f;
        float level = 0f;
        for (int s = 0; s < strike.strokeTimes.Length; s++)
        {
            float local = t - strike.strokeTimes[s];
            if (local < 0f) continue;
            level = Mathf.Max(level, strike.strokePeaks[s] * Mathf.Clamp01(local / 0.006f) * Mathf.Exp(-local / 0.045f));
        }
        return level;
    }

    /// <summary>Seconds after the first stroke until a strike's light has gone.</summary>
    public static float StrikeDuration(Strike strike)
        => strike.strokeTimes == null || strike.strokeTimes.Length == 0 ? 0f : strike.strokeTimes[strike.strokeTimes.Length - 1] + 0.3f;

    /// <summary>
    /// The jagged path of a channel from <paramref name="top"/> to <paramref name="bottom"/>,
    /// by repeatedly displacing midpoints sideways (along <paramref name="side"/>)
    /// by less at each finer level.
    /// </summary>
    public static List<Vector3> ChannelPath(System.Random random, Vector3 top, Vector3 bottom, Vector3 side, int levels, float roughness)
    {
        var points = new List<Vector3> { top, bottom };
        float offset = (top - bottom).magnitude * roughness;
        Vector3 depth = Vector3.Cross(side, (bottom - top).normalized).normalized;
        for (int level = 0; level < levels; level++)
        {
            var next = new List<Vector3>(points.Count * 2);
            for (int i = 0; i < points.Count - 1; i++)
            {
                next.Add(points[i]);
                Vector3 mid = (points[i] + points[i + 1]) * 0.5f;
                mid += side * (((float)random.NextDouble() * 2f - 1f) * offset);
                mid += depth * (((float)random.NextDouble() * 2f - 1f) * offset * 0.5f);
                next.Add(mid);
            }
            next.Add(points[points.Count - 1]);
            points = next;
            offset *= 0.55f;
        }
        return points;
    }

    // ── Runtime ──────────────────────────────────────────────────────────

    Light flashLight;
    AudioSource[] thunderSources;
    int nextSource;
    readonly List<AudioClip> nearThunder = new List<AudioClip>(), farThunder = new List<AudioClip>();
    int thunderClipsMade;
    const int ThunderVariants = 3;
    /// <summary>The pools hold the recordings from Resources, which are shared and must not be destroyed.</summary>
    bool recordedThunder;

    Material boltMaterial;
    Mesh boltMesh;
    GameObject boltObject;

    readonly System.Random random = new System.Random();
    float nextStrikeTime = -1f;
    bool hasStrike;
    Strike current;
    float currentStart;

    struct PendingThunder { public float at; public float distanceKm; public float pan; }
    readonly List<PendingThunder> pendingThunder = new List<PendingThunder>();

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) { Instance = null; Flash = 0f; }
        if (boltMaterial != null) Destroy(boltMaterial);
        if (boltMesh != null) Destroy(boltMesh);
        if (boltObject != null) Destroy(boltObject);
        if (!recordedThunder)
        {
            foreach (var clip in nearThunder) if (clip != null) Destroy(clip);
            foreach (var clip in farThunder) if (clip != null) Destroy(clip);
        }
    }

    void Update()
    {
        WeatherSystem weather = WeatherSystem.Instance;
        float rate = weather != null
            ? StrikesPerMinute(weather.currentWeather, weather.weatherIntensity, stormStrikesPerMinute, heavyRainStrikesPerMinute)
            : 0f;
        float now = Time.time;

        if (rate > 0f)
        {
            // Make the thunder ready a clip a frame, before it is needed.
            if (thunderClipsMade < ThunderVariants * 2) MakeNextThunderClip();
            if (nextStrikeTime < 0f) nextStrikeTime = now + NextGapSeconds(rate, (float)random.NextDouble(), minGapSeconds) * 0.5f;
            if (now >= nextStrikeTime && !hasStrike)
            {
                BeginStrike(PlanStrike(random, nearestStrikeKm, furthestStrikeKm, cloudToGroundShare));
                nextStrikeTime = now + NextGapSeconds(rate, (float)random.NextDouble(), minGapSeconds);
            }
        }
        else nextStrikeTime = -1f;

        UpdateStrike(now);
        PlayDueThunder(now);
    }

    /// <summary>Strikes now, whatever the weather. For a scripted moment or a test scene.</summary>
    public void StrikeNow(float distanceKm = -1f)
    {
        Strike strike = PlanStrike(random, nearestStrikeKm, furthestStrikeKm, cloudToGroundShare);
        if (distanceKm > 0f) strike.distanceKm = distanceKm;
        BeginStrike(strike);
    }

    void BeginStrike(Strike strike)
    {
        current = strike;
        currentStart = Time.time;
        hasStrike = true;
        EnsureFlashLight();

        Camera camera = Camera.main;
        if (strike.toGround && camera != null) BuildBolt(camera, strike);

        float relative = camera != null ? Mathf.DeltaAngle(camera.transform.eulerAngles.y, strike.bearingDegrees) : 0f;
        pendingThunder.Add(new PendingThunder
        {
            at = Time.time + WeatherAudio.ThunderDelaySeconds(strike.distanceKm),
            distanceKm = strike.distanceKm,
            pan = Mathf.Sin(relative * Mathf.Deg2Rad) * 0.6f,
        });
    }

    void UpdateStrike(float now)
    {
        float level = 0f;
        if (hasStrike)
        {
            float t = now - currentStart;
            level = FlashAt(current, t) * BrightnessAt(current.distanceKm);
            if (t > StrikeDuration(current)) hasStrike = false;
        }
        Flash = Mathf.Min(level, 1.6f);

        if (flashLight != null)
        {
            flashLight.enabled = level > 0.003f;
            if (flashLight.enabled)
            {
                flashLight.intensity = flashLightIntensity * level;
                Vector3 toStrike = Quaternion.Euler(0f, current.bearingDegrees, 0f) * Vector3.forward;
                // Lit from the strike's side and from high up, as the whole cloud glows.
                flashLight.transform.rotation = Quaternion.LookRotation((-toStrike * 0.6f + Vector3.down).normalized, Vector3.up);
            }
        }

        if (boltObject != null)
        {
            bool show = hasStrike && current.toGround && level > 0.01f;
            if (boltObject.activeSelf != show) boltObject.SetActive(show);
            if (show)
            {
                // Rain and fog between the camera and the bolt dim it.
                float visibility = FogController.Instance != null ? FogController.Instance.TargetVisibility : 2000f;
                float clarity = Mathf.Lerp(0.3f, 1f, Mathf.Clamp01(visibility / 600f));
                boltMaterial.SetFloat("_Intensity", Mathf.Min(3f, level * 2.2f) * clarity);
            }
        }
    }

    void PlayDueThunder(float now)
    {
        for (int i = pendingThunder.Count - 1; i >= 0; i--)
        {
            PendingThunder thunder = pendingThunder[i];
            if (now < thunder.at) continue;
            pendingThunder.RemoveAt(i);
            PlayThunder(thunder.distanceKm, thunder.pan);
        }
    }

    void PlayThunder(float distanceKm, float pan)
    {
        List<AudioClip> pool = distanceKm < 2f ? nearThunder : farThunder;
        if (pool.Count == 0) pool = nearThunder.Count > 0 ? nearThunder : farThunder;
        if (pool.Count == 0) return;
        EnsureThunderSources();
        AudioSource source = thunderSources[nextSource];
        nextSource = (nextSource + 1) % thunderSources.Length;
        source.clip = pool[random.Next(pool.Count)];
        source.panStereo = pan;
        source.pitch = Mathf.Lerp(0.9f, 1.08f, (float)random.NextDouble());
        source.volume = thunderVolume * Mathf.Lerp(1f, 0.35f, Mathf.InverseLerp(nearestStrikeKm, furthestStrikeKm, distanceKm));
        source.Play();
    }

    void MakeNextThunderClip()
    {
        if (thunderClipsMade == 0 && UseRecordedThunder()) return;
        int index = thunderClipsMade++;
        bool near = index < ThunderVariants;
        float km = near ? 0.6f + index * 0.3f : 2.5f + (index - ThunderVariants) * 2f;
        AudioClip clip = ProceduralAudio.ToClip(near ? "Generated Thunder Near" : "Generated Thunder Far",
            WeatherAudio.Thunder(km, 101 + index), false);
        (near ? nearThunder : farThunder).Add(clip);
    }

    /// <summary>
    /// Fills the pools with the recorded clap and rumbles when they are in the
    /// build. Returns false, leaving the pools empty, when any is missing, so the
    /// storm never mixes a recording with a synthesised roll.
    /// </summary>
    bool UseRecordedThunder()
    {
        AudioClip near = SoundLibrary.Get(SoundLibrary.ThunderNear);
        if (near == null) return false;
        var far = new List<AudioClip>();
        foreach (string name in SoundLibrary.ThunderFar)
        {
            AudioClip clip = SoundLibrary.Get(name);
            if (clip == null) return false;
            far.Add(clip);
        }
        nearThunder.Add(near);
        farThunder.AddRange(far);
        recordedThunder = true;
        thunderClipsMade = ThunderVariants * 2;
        return true;
    }

    void EnsureThunderSources()
    {
        if (thunderSources != null) return;
        thunderSources = new AudioSource[3];
        var profile = RealBusAudioManager.Instance != null ? RealBusAudioManager.Instance.productionProfile : null;
        for (int i = 0; i < thunderSources.Length; i++)
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0f;
            if (profile != null) source.outputAudioMixerGroup = profile.ambienceGroup;
            thunderSources[i] = source;
        }
    }

    void EnsureFlashLight()
    {
        if (flashLight != null) return;
        var go = new GameObject("Lightning Flash");
        go.transform.SetParent(transform, false);
        flashLight = go.AddComponent<Light>();
        flashLight.type = LightType.Directional;
        flashLight.color = flashColor;
        flashLight.shadows = LightShadows.None;
        flashLight.renderMode = LightRenderMode.ForcePixel;
        flashLight.enabled = false;
    }

    // ── Bolt ─────────────────────────────────────────────────────────────

    void BuildBolt(Camera camera, Strike strike)
    {
        if (boltMaterial == null)
        {
            Shader shader = Resources.Load<Shader>("Shaders/RealBusLightningBolt");
            if (shader == null) shader = Shader.Find("RealBus/LightningBolt");
            if (shader == null || !shader.isSupported) return;
            boltMaterial = new Material(shader) { name = "Lightning Bolt (runtime)" };
            boltMaterial.SetColor("_Color", boltGlowColor);
            boltMesh = new Mesh { name = "Lightning Bolt" };
            boltMesh.MarkDynamic();
            // Unparented: the mesh is built in world space.
            boltObject = new GameObject("Lightning Bolt");
            boltObject.AddComponent<MeshFilter>().sharedMesh = boltMesh;
            var renderer = boltObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = boltMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }

        var rng = new System.Random(strike.seed);
        Vector3 eye = camera.transform.position;
        Vector3 toStrike = Quaternion.Euler(0f, strike.bearingDegrees, 0f) * Vector3.forward;
        Vector3 side = Vector3.Cross(Vector3.up, toStrike).normalized;
        float drawAt = Mathf.Min(boltDistanceMetres, camera.farClipPlane * 0.85f);
        // Keep the bolt's size on screen: a cloud base about 1.5 km up, seen from the real distance.
        float elevation = Mathf.Clamp(Mathf.Atan2(1.5f, strike.distanceKm) * Mathf.Rad2Deg, 7f, 60f);
        float height = drawAt * Mathf.Tan(elevation * Mathf.Deg2Rad);
        Vector3 foot = eye + toStrike * drawAt + Vector3.down * 40f;
        Vector3 top = eye + toStrike * drawAt + side * ((float)rng.NextDouble() - 0.5f) * height * 0.4f + Vector3.up * height;
        float width = drawAt * Mathf.Lerp(0.02f, 0.008f, Mathf.InverseLerp(0.3f, 8f, strike.distanceKm));

        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var colours = new List<Color32>();
        var triangles = new List<int>();
        List<Vector3> main = ChannelPath(rng, top, foot, side, 7, 0.16f);
        AddRibbon(main, eye, width, 1f, 1f, vertices, uvs, colours, triangles);

        int branches = 2 + rng.Next(4);
        for (int b = 0; b < branches; b++)
        {
            int from = rng.Next(main.Count / 8, main.Count * 3 / 4);
            Vector3 start = main[from];
            float sideways = ((float)rng.NextDouble() < 0.5f ? -1f : 1f) * Mathf.Lerp(0.15f, 0.45f, (float)rng.NextDouble());
            Vector3 end = start + (Vector3.down * Mathf.Lerp(0.15f, 0.4f, (float)rng.NextDouble()) + side * sideways) * height;
            List<Vector3> branch = ChannelPath(rng, start, end, side, 5, 0.18f);
            AddRibbon(branch, eye, width * 0.6f, Mathf.Lerp(0.35f, 0.6f, (float)rng.NextDouble()), 0f, vertices, uvs, colours, triangles);
        }

        boltMesh.Clear();
        boltMesh.SetVertices(vertices);
        boltMesh.SetUVs(0, uvs);
        boltMesh.SetColors(colours);
        boltMesh.SetTriangles(triangles, 0);
        boltMesh.RecalculateBounds();
        boltObject.SetActive(false);
    }

    /// <summary>A camera-facing strip along a path, its strength tapering from <paramref name="startStrength"/>.</summary>
    static void AddRibbon(List<Vector3> path, Vector3 eye, float width, float startStrength, float endFraction,
        List<Vector3> vertices, List<Vector2> uvs, List<Color32> colours, List<int> triangles)
    {
        int first = vertices.Count;
        for (int i = 0; i < path.Count; i++)
        {
            Vector3 along = (i < path.Count - 1 ? path[i + 1] - path[i] : path[i] - path[i - 1]).normalized;
            Vector3 view = (path[i] - eye).normalized;
            Vector3 across = Vector3.Cross(along, view).normalized * (width * 0.5f);
            float fraction = i / (float)(path.Count - 1);
            float strength = startStrength * Mathf.Lerp(1f, endFraction, fraction);
            byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(strength) * 255f);
            vertices.Add(path[i] - across);
            vertices.Add(path[i] + across);
            uvs.Add(new Vector2(0f, fraction));
            uvs.Add(new Vector2(1f, fraction));
            colours.Add(new Color32(255, 255, 255, a));
            colours.Add(new Color32(255, 255, 255, a));
            if (i == 0) continue;
            int v = first + i * 2;
            triangles.Add(v - 2); triangles.Add(v - 1); triangles.Add(v);
            triangles.Add(v - 1); triangles.Add(v + 1); triangles.Add(v);
        }
    }
}
