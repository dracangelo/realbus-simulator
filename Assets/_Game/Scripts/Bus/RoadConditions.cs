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
    }

    // Packed snow and glaze ice, relative to dry asphalt (~0.9 μ for a bus tyre).
    public const float SnowGrip = 0.35f;
    public const float IceGrip = 0.14f;
    public const float SnowRollingResistance = 0.025f;

    public static SurfaceProfile ProfileFor(RoadSurfaceDetector.RoadType type)
    {
        switch (type)
        {
            case RoadSurfaceDetector.RoadType.Cobblestone:
                // Polished setts are notorious in the wet.
                return new SurfaceProfile { dryGrip = 0.85f, wetGrip = 0.5f, dryRolling = 0.014f, wetRolling = 0.016f,
                    roughness = 0.55f, bumpWavelength = 0.6f, aquaplanes = true };
            case RoadSurfaceDetector.RoadType.Dirt:
                // Murram / gravel: loose when dry, mud when wet. Water soaks in
                // rather than standing as a film, so it does not aquaplane.
                return new SurfaceProfile { dryGrip = 0.65f, wetGrip = 0.38f, dryRolling = 0.035f, wetRolling = 0.08f,
                    roughness = 0.85f, bumpWavelength = 1.6f, aquaplanes = false };
            default:
                return new SurfaceProfile { dryGrip = 1f, wetGrip = 0.7f, dryRolling = 0.0075f, wetRolling = 0.009f,
                    roughness = 0.06f, bumpWavelength = 2.5f, aquaplanes = true };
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

        var target = new RoadWeather { wetness = rain, standingWater = water, snowCover = snow };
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
        float snowSettleSeconds = 150f, float snowMeltSeconds = 600f)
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
    static RoadWeather published = new RoadWeather { wetness = -1f };

    /// <summary>Pushes the road state to the shaders; skips writes that would not show.</summary>
    public static void PublishToShaders(RoadWeather weather)
    {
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
