using UnityEngine;

/// <summary>
/// What the road does to a heavy bus tyre: grip, sliding grip, rolling resistance
/// and roughness for each surface, and how weather changes them.
///
/// Everything here is pure, so the model can be checked without a scene. The
/// numbers are relative to dry asphalt (grip 1) except rolling resistance, which
/// is the usual coefficient Crr (resisting force = Crr × wheel load).
///
/// Weather does not act on the road instantly: <see cref="Step"/> lets a road wet
/// up over tens of seconds, stay damp for minutes after the rain stops, gather and
/// melt snow, and freeze into ice when it is wet below 0 °C.
/// </summary>
public static class RoadConditions
{
    /// <summary>State of the road surface under the current weather, each 0..1.</summary>
    [System.Serializable]
    public struct RoadWeather
    {
        [Tooltip("Damp to soaked.")] public float wetness;
        [Tooltip("Water film deep enough to aquaplane on; drains soon after heavy rain.")] public float standingWater;
        [Tooltip("Packed snow on the road.")] public float snowCover;
        [Tooltip("Glaze / black ice.")] public float ice;
        [Tooltip("Oil, rubber and dust that builds up on a dry road. The first rain lifts it into a greasy film; steady rain washes it away.")]
        public float residue;
    }

    /// <summary>Tyre-road behaviour at one wheel.</summary>
    [System.Serializable]
    public struct SurfaceCondition
    {
        [Tooltip("Peak grip relative to dry asphalt.")] public float grip;
        [Tooltip("Grip once the tyre is sliding, relative to its own peak.")] public float slideRatio;
        [Tooltip("Rolling resistance coefficient Crr.")] public float rollingResistance;
        [Tooltip("0 smooth .. 1 very rough.")] public float roughness;
        [Tooltip("Metres between bumps the tyre feels.")] public float bumpWavelength;
    }

    public struct SurfaceProfile
    {
        public float dryGrip, wetGrip, dryRolling, wetRolling, roughness, bumpWavelength;
        public bool aquaplanes;
        [Tooltip("A sealed surface that holds an oil film (asphalt, setts), not loose earth.")]
        public bool paved;
    }

    // Packed snow and glaze ice, relative to dry asphalt (~0.9 μ for a bus tyre).
    public const float SnowGrip = 0.35f;
    public const float IceGrip = 0.14f;
    public const float SnowRollingResistance = 0.025f;
    /// <summary>
    /// Share of grip a fully greasy road loses when it first gets wet. Traffic
    /// police everywhere warn about the first rain after a dry spell: oil and
    /// rubber float up into a film before the rain is heavy enough to wash it off.
    /// </summary>
    public const float FirstRainSlickness = 0.28f;

    public static SurfaceProfile ProfileFor(RoadSurfaceDetector.RoadType type)
    {
        switch (type)
        {
            case RoadSurfaceDetector.RoadType.Cobblestone:
                // Polished setts are notorious in the wet.
                return new SurfaceProfile { dryGrip = 0.85f, wetGrip = 0.5f, dryRolling = 0.014f, wetRolling = 0.016f,
                    roughness = 0.55f, bumpWavelength = 0.6f, aquaplanes = true, paved = true };
            case RoadSurfaceDetector.RoadType.Dirt:
                // Murram / gravel: loose when dry, mud when wet. Water soaks in
                // rather than standing as a film, so it does not aquaplane.
                return new SurfaceProfile { dryGrip = 0.65f, wetGrip = 0.38f, dryRolling = 0.035f, wetRolling = 0.08f,
                    roughness = 0.85f, bumpWavelength = 1.6f, aquaplanes = false, paved = false };
            default:
                return new SurfaceProfile { dryGrip = 1f, wetGrip = 0.7f, dryRolling = 0.0075f, wetRolling = 0.009f,
                    roughness = 0.06f, bumpWavelength = 2.5f, aquaplanes = true, paved = true };
        }
    }

    public static SurfaceCondition Evaluate(RoadSurfaceDetector.RoadType type, RoadWeather weather, float speedKmh,
        float roughnessOverride = -1f)
    {
        SurfaceProfile profile = ProfileFor(type);
        float wet = Mathf.Clamp01(weather.wetness);
        float snow = Mathf.Clamp01(weather.snowCover);
        float ice = Mathf.Clamp01(weather.ice);

        float grip = Mathf.Lerp(profile.dryGrip, profile.wetGrip, wet);
        float slide = Mathf.Lerp(1f, 0.8f, wet);
        float rolling = Mathf.Lerp(profile.dryRolling, profile.wetRolling, wet);
        if (profile.paved) grip *= FirstRainFactor(weather.residue, wet);
        if (profile.aquaplanes) grip *= AquaplaningFactor(weather.standingWater, speedKmh);

        grip = Mathf.Lerp(grip, Mathf.Min(grip, SnowGrip), snow);
        slide = Mathf.Lerp(slide, 0.85f, snow);
        rolling += SnowRollingResistance * snow;

        grip = Mathf.Lerp(grip, Mathf.Min(grip, IceGrip), ice);
        slide = Mathf.Lerp(slide, 0.7f, ice);

        float roughness = roughnessOverride >= 0f ? roughnessOverride : profile.roughness;
        return new SurfaceCondition
        {
            grip = grip,
            slideRatio = slide,
            rollingResistance = rolling,
            // Packed snow fills the gaps between setts and ruts.
            roughness = Mathf.Clamp01(roughness * (1f - 0.4f * snow)),
            bumpWavelength = profile.bumpWavelength,
        };
    }

    /// <summary>
    /// Grip left when a water film builds under the tyre. Negligible at city
    /// speeds; from about 55 km/h a heavy downpour starts lifting the tyre, and at
    /// 100 km/h half the grip is gone.
    /// </summary>
    public static float AquaplaningFactor(float standingWater, float speedKmh)
    {
        float speedFactor = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(55f, 100f, Mathf.Abs(speedKmh)));
        return 1f - 0.5f * Mathf.Clamp01(standingWater) * speedFactor;
    }

    /// <summary>
    /// Grip left by the greasy film of a first rain: none lost on a clean or a dry
    /// road, most lost on a road that is properly wet but not yet washed clean.
    /// </summary>
    public static float FirstRainFactor(float residue, float wetness)
        => 1f - FirstRainSlickness * Mathf.Clamp01(residue) * Mathf.Clamp01(wetness);

    /// <summary>
    /// How fast rain rinses the film off, relative to a downpour: running water
    /// does the work, so drizzle barely cleans the road and keeps it greasy for
    /// a long time while a storm has it clean in a couple of minutes.
    /// </summary>
    public static float WashFlow(RoadWeather target)
        => Mathf.Clamp01(target.standingWater + 0.1f * target.wetness);

    /// <summary>The road state a weather would settle to if it lasted.</summary>
    public static RoadWeather TargetFor(WeatherState state, float intensity, float temperatureC)
    {
        float strength = Mathf.Lerp(0.5f, 1f, Mathf.Clamp01(intensity));
        float rain = 0f, water = 0f, snow = 0f;
        switch (state)
        {
            case WeatherState.Fog: rain = 0.2f; break;
            case WeatherState.Drizzle: rain = 0.45f; break;
            case WeatherState.LightRain: rain = 0.75f; water = 0.15f; break;
            case WeatherState.HeavyRain: rain = 1f; water = 0.7f; break;
            case WeatherState.Thunderstorm: rain = 1f; water = 1f; break;
            case WeatherState.Snow: snow = 0.7f; break;
            case WeatherState.Blizzard: snow = 1f; break;
        }
        rain *= strength; water *= strength; snow *= strength;

        // Dry weather that lasted would leave the road coated; rain or snow that
        // lasted would leave it rinsed.
        float residue = rain > 0.05f || snow > 0.05f ? 0f : 1f;
        var target = new RoadWeather { wetness = rain, standingWater = water, snowCover = snow, residue = residue };
        if (temperatureC <= 0f)
        {
            // Rain on a frozen road glazes over.
            target.ice = rain;
        }
        else if (snow > 0f)
        {
            // Above freezing, snow falls as slush: wet road, little cover.
            target.wetness = Mathf.Max(target.wetness, 0.7f * snow);
            target.snowCover = 0.35f * snow;
        }
        return target;
    }

    /// <summary>
    /// Moves the road toward <paramref name="target"/>. Roads wet faster than
    /// they dry, water drains before the road dries, snow settles then lingers
    /// until it melts, and a wet road below freezing turns to ice.
    /// </summary>
    public static RoadWeather Step(RoadWeather current, RoadWeather target, float deltaTime, float temperatureC,
        float wettingSeconds = 45f, float dryingSeconds = 300f, float drainSeconds = 40f,
        float snowSettleSeconds = 150f, float snowMeltSeconds = 600f,
        float residueBuildSeconds = 1200f, float residueWashSeconds = 120f)
    {
        float dt = Mathf.Max(0f, deltaTime);
        bool freezing = temperatureC <= 0f;

        float previousSnow = current.snowCover;
        current.snowCover = Approach(current.snowCover, target.snowCover, dt, snowSettleSeconds,
            freezing ? snowMeltSeconds * 6f : snowMeltSeconds);
        // Melting snow leaves the road wet behind it.
        float meltWater = !freezing && current.snowCover < previousSnow ? current.snowCover * 0.8f : 0f;

        // Water locked up as ice barely evaporates, so a frozen road dries far slower.
        current.wetness = Approach(current.wetness, Mathf.Max(target.wetness, meltWater), dt, wettingSeconds,
            freezing ? dryingSeconds * 4f : dryingSeconds);
        current.standingWater = Approach(current.standingWater, target.standingWater, dt, wettingSeconds * 2f, drainSeconds);

        // A wet road below freezing becomes black ice even after the rain stops.
        float iceTarget = freezing ? Mathf.Max(target.ice, current.wetness) : 0f;
        current.ice = Approach(current.ice, iceTarget, dt, 60f, 120f);

        // The film only builds on a dry road and only rinses off in running water.
        if (target.residue > current.residue)
        {
            if (current.wetness < 0.15f)
                current.residue = Mathf.MoveTowards(current.residue, target.residue, dt / Mathf.Max(0.01f, residueBuildSeconds));
        }
        else
        {
            float flow = WashFlow(target);
            current.residue = Mathf.MoveTowards(current.residue, target.residue, dt * flow / Mathf.Max(0.01f, residueWashSeconds));
        }
        return current;
    }

    static float Approach(float value, float target, float dt, float riseSeconds, float fallSeconds)
    {
        float seconds = Mathf.Max(0.01f, target > value ? riseSeconds : fallSeconds);
        return Mathf.MoveTowards(value, target, dt / seconds);
    }

    // Shader globals read by RealBus/Asphalt, so every road look shows the state
    // the tyres are driving on.
    public static readonly int WetnessId = Shader.PropertyToID("_RealBusRoadWetness");
    public static readonly int WaterId = Shader.PropertyToID("_RealBusRoadWater");
    public static readonly int SnowId = Shader.PropertyToID("_RealBusRoadSnow");
    public static readonly int IceId = Shader.PropertyToID("_RealBusRoadIce");
    public static readonly int RainRateId = Shader.PropertyToID("_RealBusRainRate");
    static float publishedRain = -1f;

    /// <summary>
    /// How hard rain is falling, 0..1, for the puddle ripples and the windscreen.
    /// Snow and fog are not rain; a storm is the heaviest.
    /// </summary>
    public static float RainfallRate(WeatherState state, float intensity)
    {
        float i = Mathf.Clamp01(intensity);
        switch (state)
        {
            case WeatherState.Drizzle: return Mathf.Lerp(0.12f, 0.25f, i);
            case WeatherState.LightRain: return Mathf.Lerp(0.3f, 0.5f, i);
            case WeatherState.HeavyRain: return Mathf.Lerp(0.65f, 0.85f, i);
            case WeatherState.Thunderstorm: return Mathf.Lerp(0.85f, 1f, i);
            default: return 0f;
        }
    }

    /// <summary>Pushes the rainfall rate to the shaders.</summary>
    public static void PublishRain(float rate)
    {
        rate = Mathf.Clamp01(rate);
        if (Mathf.Abs(rate - publishedRain) < .004f) return;
        publishedRain = rate;
        Shader.SetGlobalFloat(RainRateId, rate);
    }
    static RoadWeather published = new RoadWeather { wetness = -1f };

    /// <summary>
    /// The road state the player's bus is driving on, as last published. Traffic
    /// and the HUD read it so the whole city agrees on how wet the road is.
    /// </summary>
    public static RoadWeather Current { get; private set; }

    /// <summary>Pushes the road state to the shaders; skips writes that would not show.</summary>
    public static void PublishToShaders(RoadWeather weather)
    {
        Current = weather;
        if (Mathf.Abs(weather.wetness - published.wetness) < .004f &&
            Mathf.Abs(weather.standingWater - published.standingWater) < .004f &&
            Mathf.Abs(weather.snowCover - published.snowCover) < .004f &&
            Mathf.Abs(weather.ice - published.ice) < .004f) return;
        published = weather;
        Shader.SetGlobalFloat(WetnessId, Mathf.Clamp01(weather.wetness));
        Shader.SetGlobalFloat(WaterId, Mathf.Clamp01(weather.standingWater));
        Shader.SetGlobalFloat(SnowId, Mathf.Clamp01(weather.snowCover));
        Shader.SetGlobalFloat(IceId, Mathf.Clamp01(weather.ice));
    }
}
