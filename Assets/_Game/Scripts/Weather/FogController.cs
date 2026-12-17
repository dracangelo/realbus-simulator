using UnityEngine;

/// <summary>
/// The weather's fog.
///
///  • Distance fog: Unity's linear fog, closing in with each weather so the
///    player sees less far ahead in rain and far less in fog
///    (<see cref="CurrentVisibility"/>, shown on the HUD when it matters).
///  • Dynamic fog: the visibility breathes over a minute or two and changes as
///    the bus drives into and out of fog banks a few hundred metres across, most
///    of all in fog itself.
///  • Ground fog: a shallow layer lying on the road (<see cref="GroundFog"/>),
///    thick in fog, thin in rain, and on its own on still, damp mornings around
///    dawn before the sun burns it off. Drawn by <see cref="AtmosphericFog"/> on
///    the camera, which also lights the fog with the headlamps and street lamps.
///  • Lightning lights the fog up (<see cref="LightningSystem.Flash"/>).
/// </summary>
public class FogController : MonoBehaviour
{
    public static FogController Instance { get; private set; }

    [Header("Visibility Distances (metres)")]
    public float clearVisibility       = 2000f;
    public float overcastVisibility    = 1200f;
    public float drizzleVisibility     =  800f;
    public float lightRainVisibility   =  500f;
    public float heavyRainVisibility   =  250f;
    public float thunderVisibility     =  150f;
    public float lightFogVisibility    =  120f;
    public float heavyFogVisibility    =   40f;
    public float snowVisibility        =  400f;
    public float blizzardVisibility    =   60f;

    [Header("Clear Fog Start/End (for tests)")]
    public float clearFogStart = 200f;
    public float clearFogEnd = 2000f;

    [Header("Fog Colors")]
    public Color clearFogColor    = new Color(0.78f, 0.84f, 0.92f);
    [Tooltip("Overcast is a grey ceiling, not a dim clear day: the distance has to lose its blue with the sky.")]
    public Color overcastFogColor = new Color(0.62f, 0.64f, 0.66f);
    public Color rainFogColor     = new Color(0.35f, 0.38f, 0.44f);
    public Color thunderFogColor  = new Color(0.15f, 0.15f, 0.20f);
    public Color fogFogColor      = new Color(0.72f, 0.72f, 0.72f);
    public Color snowFogColor     = new Color(0.85f, 0.87f, 0.92f);
    public Color blizzardFogColor = new Color(0.70f, 0.72f, 0.78f);

    [Header("Time of Day")]
    [Tooltip("Fog is lit by the sky, so it darkens at night. Resolved automatically when unset.")]
    public TimeOfDaySystem timeOfDay;
    public Color nightFogTint = new Color(0.03f, 0.04f, 0.09f, 1f);
    [Range(0f, 1f)] public float nightFogStrength = 0.75f;

    [Header("Dynamic Fog")]
    [Tooltip("How far visibility swings either way in fog, with time and from bank to bank.")]
    [Range(0f, 0.8f)] public float fogDrift = 0.45f;
    [Tooltip("The same for every other weather.")]
    [Range(0f, 0.5f)] public float weatherDrift = 0.15f;
    [Tooltip("Seconds for the fog to thicken and thin again.")]
    public float driftPeriodSeconds = 90f;
    [Tooltip("Rough size of a fog bank, metres.")]
    public float fogBankMetres = 450f;

    [Header("Ground Fog")]
    [Tooltip("The shallow layer of fog on the road, drawn on the camera by AtmosphericFog.")]
    public bool groundFogEnabled = true;
    [Tooltip("Light the fog with headlamps and street lamps (beams you can see).")]
    public bool volumetricLights = true;

    [Header("Transition Speed")]
    public float lerpSpeed = 0.4f;
    public float maxFogDensity = 0.03f;

    private float targetFogStart;
    private float targetFogEnd;
    private float targetFogDensity;
    private Color targetFogColor;
    private bool fogActive;
    Coroutine fadeRoutine;
    bool blending;
    WeatherState fogState = WeatherState.Clear;
    float fogIntensity;
    Color baseColour;
    bool baseColourSet;
    float groundFogTarget;
    AtmosphericFog effect;

    /// <summary>0..1 how thick the fog lying on the road is now.</summary>
    public float GroundFog { get; private set; }

    /// <summary>How far ahead the player can see now, in metres (the distance fog's end).</summary>
    public float CurrentVisibility => fogActive ? RenderSettings.fogEndDistance : clearVisibility;

    /// <summary>Visibility multiplier from the fog's drift at the camera now (1 = as the weather says).</summary>
    public float Drift { get; private set; } = 1f;

    /// <summary>
    /// True while weather fog owns <see cref="RenderSettings.fog"/>. The clear-sky
    /// haze asks this before it applies, so the two do not overwrite each other.
    /// </summary>
    public bool WeatherFogActive => fogActive;

    /// <summary>The colour the fog is currently fading toward; also what the smoke check reports.</summary>
    public Color TargetFogColor => targetFogColor;

    /// <summary>The visibility the fog is fading toward, in metres.</summary>
    public float TargetVisibility => targetFogEnd;

    void Awake()
    {
        if (Instance != null && Instance != this) return;
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Start()
    {
        RenderSettings.fog     = false;
        RenderSettings.fogMode = FogMode.Linear;

        targetFogStart = clearFogStart;
        targetFogEnd   = clearFogEnd;
        targetFogDensity = 0f;
        targetFogColor = clearFogColor;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        Camera camera = Camera.main;
        Vector3 eye = camera != null ? camera.transform.position : Vector3.zero;

        // Thicker and thinner with time, and from one bank to the next as the bus drives.
        float timeNoise = Mathf.PerlinNoise(Time.time / Mathf.Max(1f, driftPeriodSeconds), 0.37f) * 2f - 1f;
        float placeNoise = Mathf.PerlinNoise(eye.x / Mathf.Max(10f, fogBankMetres) + 11.3f,
                                             eye.z / Mathf.Max(10f, fogBankMetres) + 5.1f) * 2f - 1f;
        Drift = DriftFactor(fogState, timeNoise, placeNoise, fogDrift, weatherDrift);

        TimeOfDaySystem clock = timeOfDay != null ? timeOfDay : TimeOfDaySystem.Instance;
        float hour = clock != null ? clock.currentTimeMinutes / 60f : 12f;
        groundFogTarget = groundFogEnabled
            ? GroundFogFor(fogState, fogIntensity, hour, RoadConditions.Current.wetness) * Mathf.Clamp(2f - Drift, 0.5f, 1.5f)
            : 0f;
        GroundFog = Mathf.MoveTowards(GroundFog, Mathf.Clamp01(groundFogTarget), dt / 20f);
        UpdateEffect(camera);

        if (!fogActive) return;

        RenderSettings.fogStartDistance = Mathf.Lerp(
            RenderSettings.fogStartDistance, targetFogStart * Drift, dt * lerpSpeed);

        RenderSettings.fogEndDistance = Mathf.Lerp(
            RenderSettings.fogEndDistance,   targetFogEnd * Drift,   dt * lerpSpeed);

        RenderSettings.fogDensity = Mathf.Lerp(
            RenderSettings.fogDensity, targetFogDensity / Drift, dt * lerpSpeed);

        if (!baseColourSet) { baseColour = RenderSettings.fogColor; baseColourSet = true; }
        baseColour = Color.Lerp(baseColour, CurrentTint(), dt * lerpSpeed * 0.5f);
        RenderSettings.fogColor = LitByLightning(baseColour, LightningSystem.Flash);
    }

    /// <summary>The fog as a lightning flash lights it: brighter and colder for a moment.</summary>
    public static Color LitByLightning(Color fogColour, float flash)
    {
        if (flash <= 0f) return fogColour;
        Color lit = fogColour + new Color(0.55f, 0.6f, 0.7f) * (Mathf.Clamp(flash, 0f, 1.6f) * 0.45f);
        lit.a = fogColour.a;
        return lit;
    }

    /// <summary>
    /// Visibility multiplier from two noises in -1..1, one drifting with time and
    /// one with place: fog swings most, rain and haze a little, clear air not at all.
    /// </summary>
    public static float DriftFactor(WeatherState state, float timeNoise, float placeNoise, float fogAmount, float otherAmount)
    {
        float amount = state == WeatherState.Fog ? fogAmount : state == WeatherState.Clear ? 0f : otherAmount;
        float noise = Mathf.Clamp(timeNoise, -1f, 1f) * 0.6f + Mathf.Clamp(placeNoise, -1f, 1f) * 0.4f;
        return Mathf.Clamp(1f + amount * noise, 0.45f, 1.6f);
    }

    /// <summary>
    /// How thick the fog lying on the road is, 0..1: thick in fog, a little in rain
    /// and snow, and on still damp mornings a layer of its own that forms before
    /// dawn and has burnt off by about nine.
    /// </summary>
    public static float GroundFogFor(WeatherState state, float intensity, float hour, float roadWetness)
    {
        float i = Mathf.Clamp01(intensity);
        float fog;
        switch (state)
        {
            case WeatherState.Fog: fog = Mathf.Lerp(0.55f, 1f, i); break;
            case WeatherState.Drizzle: fog = 0.15f; break;
            case WeatherState.LightRain: fog = 0.12f; break;
            case WeatherState.HeavyRain: fog = 0.2f; break;
            case WeatherState.Thunderstorm: fog = 0.25f; break;
            case WeatherState.Overcast: fog = 0.06f; break;
            case WeatherState.Snow: fog = 0.1f; break;
            case WeatherState.Blizzard: fog = 0.3f; break;
            default: fog = 0f; break;
        }
        bool still = state == WeatherState.Clear || state == WeatherState.PartlyCloudy || state == WeatherState.Overcast;
        if (still)
        {
            float h = Mathf.Repeat(hour, 24f);
            float dawn = 1f - Mathf.Clamp01(Mathf.Abs(h - 6f) / 3f);
            fog = Mathf.Max(fog, 0.4f * dawn * Mathf.Lerp(0.4f, 1f, Mathf.Clamp01(roadWetness)));
        }
        return fog;
    }

    /// <summary>Puts the ground fog and lit-fog pass on the camera and keeps it fed.</summary>
    void UpdateEffect(Camera camera)
    {
        if (camera == null) return;
        if (effect == null || effect.gameObject != camera.gameObject)
        {
            effect = camera.GetComponent<AtmosphericFog>();
            if (effect == null) effect = camera.gameObject.AddComponent<AtmosphericFog>();
        }
        float visibility = CurrentVisibility;
        TimeOfDaySystem clock = timeOfDay != null ? timeOfDay : TimeOfDaySystem.Instance;
        float night = clock != null ? clock.ArtificialLightFactor : 0f;
        effect.groundFog = GroundFog;
        effect.visibility = visibility;
        effect.lightBeams = volumetricLights && night > 0.05f && visibility < 900f ? Mathf.Clamp01(night * 1.2f) : 0f;
        effect.enabled = effect.groundFog > 0.005f || effect.lightBeams > 0.005f;
    }

    /// <summary>
    /// The weather's fog colour as it looks at the current time of day. Fog is lit by
    /// the sky: the same fog that reads as haze at noon has to go nearly black at
    /// night, and it picks up the sunrise/sunset tint on the way through.
    /// </summary>
    public static Color TintForDaylight(Color fogColor, Color skyTint, float daylight01, Color nightTint, float nightStrength)
    {
        float daylight = Mathf.Clamp01(daylight01);
        Color night = Color.Lerp(fogColor, nightTint, Mathf.Clamp01(nightStrength));
        Color day = Color.Lerp(fogColor, skyTint, 0.35f);
        return Color.Lerp(night, day, daylight);
    }

    Color CurrentTint()
    {
        if (timeOfDay == null) timeOfDay = TimeOfDaySystem.Instance;
        if (timeOfDay == null) return targetFogColor;
        return TintForDaylight(targetFogColor, timeOfDay.GetSkyTint(), timeOfDay.GetDaylightFactor(), nightFogTint, nightFogStrength);
    }

    public void SetFog(WeatherState state, float intensity)
    {
        fogState = state;
        fogIntensity = intensity;
        if (fadeRoutine != null) { StopCoroutine(fadeRoutine); fadeRoutine = null; }
        switch (state)
        {
            case WeatherState.Clear:
                targetFogStart = clearFogStart;
                targetFogEnd = clearFogEnd;
                targetFogDensity = 0f;
                targetFogColor = clearFogColor;
                if (!blending) fadeRoutine = StartCoroutine(FadeOutFog(3f));
                return;

            case WeatherState.PartlyCloudy:
                SetLinear(clearVisibility * 0.8f, Color.Lerp(clearFogColor, overcastFogColor, 0.45f));
                break;

            case WeatherState.Overcast:
                SetLinear(overcastVisibility, overcastFogColor);
                break;

            case WeatherState.Windy:
                // A gusty dry day is still hazy, but not as closed in as an overcast.
                SetLinear(clearVisibility * 0.72f, Color.Lerp(clearFogColor, overcastFogColor, 0.55f));
                break;

            case WeatherState.Drizzle:
                SetLinear(drizzleVisibility, Color.Lerp(clearFogColor, rainFogColor, 0.4f));
                break;

            case WeatherState.LightRain:
                SetLinear(lightRainVisibility, rainFogColor);
                break;

            case WeatherState.HeavyRain:
                SetLinear(
                    Mathf.Lerp(lightRainVisibility, heavyRainVisibility, intensity),
                    Color.Lerp(rainFogColor, thunderFogColor, intensity * 0.4f));
                break;

            case WeatherState.Thunderstorm:
                SetLinear(thunderVisibility, thunderFogColor);
                break;

            case WeatherState.Fog:
                SetLinear(
                    Mathf.Lerp(lightFogVisibility, heavyFogVisibility, intensity),
                    fogFogColor);
                break;

            case WeatherState.Snow:
                SetLinear(snowVisibility, snowFogColor);
                break;

            case WeatherState.Blizzard:
                SetLinear(blizzardVisibility, blizzardFogColor);
                break;
        }
    }

    public void BlendWeather(WeatherState from, float fromIntensity, WeatherState to, float toIntensity, float t)
    {
        blending = true;
        SetFog(from, fromIntensity);
        float start = targetFogStart, end = targetFogEnd, density = targetFogDensity;
        Color tint = targetFogColor;
        SetFog(to, toIntensity);
        blending = false;
        if (fadeRoutine != null) { StopCoroutine(fadeRoutine); fadeRoutine = null; }
        targetFogStart = Mathf.Lerp(start, targetFogStart, t);
        targetFogEnd = Mathf.Lerp(end, targetFogEnd, t);
        targetFogDensity = Mathf.Lerp(density, targetFogDensity, t);
        targetFogColor = Color.Lerp(tint, targetFogColor, t);
        fogActive = true; RenderSettings.fog = true;
    }

    // ── Helpers ──────────────────────────────────────────────────────

    void SetLinear(float visibility, Color color)
    {
        fogActive = true;
        RenderSettings.fog     = true;
        RenderSettings.fogMode = FogMode.Linear;

        // Fog starts at 10% of visibility, ends at 100%
        targetFogStart = visibility * 0.10f;
        targetFogEnd   = visibility;
        targetFogDensity = Mathf.Lerp(0.001f, maxFogDensity, Mathf.InverseLerp(clearVisibility, heavyFogVisibility, visibility));
        targetFogColor = color;
    }

    System.Collections.IEnumerator FadeOutFog(float duration)
    {
        float elapsed = 0f;
        float startEnd = RenderSettings.fogEndDistance;
        // Clear weather hands the fog over to the city's distance haze, so it fades
        // toward the haze instead of to a plainer 2 km and snapping back at the end.
        var haze = CinematicAtmosphereController.Instance;
        float targetEnd = haze != null && haze.enableAtmosphericHaze ? haze.hazeEndDistance : clearVisibility;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / duration;
            RenderSettings.fogEndDistance = Mathf.Lerp(startEnd, targetEnd, t);
            yield return null;
        }

        fogActive = false;
        baseColourSet = false;
        RenderSettings.fogStartDistance = clearFogStart;
        RenderSettings.fogEndDistance = clearFogEnd;
        RenderSettings.fogColor = CurrentTint();
        RenderSettings.fogDensity = 0f;
        RenderSettings.fog = false;

        // Hand the fog back now that the weather has cleared. Without this the first
        // shower removed the city's distance haze for the rest of the session, and
        // the scene kept running on whatever the weather left behind.
        CinematicAtmosphereController.Instance?.ApplyAtmosphericHaze();
    }
}
