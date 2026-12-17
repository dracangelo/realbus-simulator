using UnityEngine;

/// <summary>
/// The rules behind the cinematic post-processing, kept free of any renderer so
/// they can be tested: which effects a device can afford, and the colour grade
/// for the sun and the weather right now.
///
/// The look is film-like rather than gamey. ACES tone mapping rolls bright skies
/// and headlights off softly instead of clipping them. A gentle S-curve of
/// contrast and a touch of saturation give the street depth. Golden hour warms,
/// night goes cool with street lights blooming, and rain and fog flatten and grey
/// the picture, as they do through a real lens.
/// </summary>
public static class CinematicLook
{
    /// <summary>How much post-processing a device runs.</summary>
    public enum Tier
    {
        /// <summary>None at all: the Very Low quality level, or the effects switched off.</summary>
        Off,
        /// <summary>Low-end phones: an LDR colour grade, fast bloom and a vignette.</summary>
        Lite,
        /// <summary>Phones on High: HDR with ACES, fast bloom, vignette.</summary>
        Mobile,
        /// <summary>Desktop: adds ambient occlusion and full-quality bloom.</summary>
        Full,
        /// <summary>Desktop Ultra: adds a fine film grain.</summary>
        Ultra
    }

    /// <summary>
    /// The tier for a quality level. A phone that the adaptive scaler has already
    /// had to slow down drops a tier, so post-processing is never what pushes it
    /// below its frame rate.
    /// </summary>
    public static Tier TierFor(int qualityLevel, bool mobile, float adaptiveScale, bool enabled)
    {
        if (!enabled || qualityLevel <= 0) return Tier.Off;
        Tier tier;
        if (mobile) tier = qualityLevel >= 3 ? Tier.Mobile : Tier.Lite;
        else tier = qualityLevel >= 5 ? Tier.Ultra : qualityLevel >= 3 ? Tier.Full : Tier.Mobile;
        if (adaptiveScale < .8f && tier > Tier.Lite) tier--;
        return tier;
    }

    /// <summary>HDR rendering (and with it ACES) from the Mobile tier up.</summary>
    public static bool UsesHdr(Tier tier) => tier >= Tier.Mobile;
    public static bool UsesAmbientOcclusion(Tier tier) => tier >= Tier.Full;
    public static bool UsesGrain(Tier tier) => tier >= Tier.Ultra;
    public static bool UsesFastBloom(Tier tier) => tier <= Tier.Mobile;

    /// <summary>One frame's grade. Units follow the post-processing stack: temperature,
    /// tint, saturation and contrast run -100 to 100; exposure is in EV.</summary>
    public struct Grade
    {
        public float temperature, tint, saturation, contrast, exposure;
        public float bloomIntensity, bloomThreshold, vignette;

        public static Grade Lerp(Grade a, Grade b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Grade
            {
                temperature = Mathf.Lerp(a.temperature, b.temperature, t),
                tint = Mathf.Lerp(a.tint, b.tint, t),
                saturation = Mathf.Lerp(a.saturation, b.saturation, t),
                contrast = Mathf.Lerp(a.contrast, b.contrast, t),
                exposure = Mathf.Lerp(a.exposure, b.exposure, t),
                bloomIntensity = Mathf.Lerp(a.bloomIntensity, b.bloomIntensity, t),
                bloomThreshold = Mathf.Lerp(a.bloomThreshold, b.bloomThreshold, t),
                vignette = Mathf.Lerp(a.vignette, b.vignette, t),
            };
        }
    }

    /// <summary>Designer controls, kept on the CinematicLook asset.</summary>
    public struct Style
    {
        public float warmth, saturation, contrast, exposure, bloom, vignette;
        public static Style Neutral => new Style { bloom = 1f, vignette = 1f };
    }

    /// <summary>How golden the light is: strongest with the sun a few degrees up, gone by 20 degrees.</summary>
    public static float GoldenHour(float sunElevationDegrees)
    {
        if (sunElevationDegrees < -4f) return 0f;
        return Mathf.Clamp01(1f - Mathf.Abs(sunElevationDegrees - 6f) / 14f);
    }

    /// <summary>How much it is night: fully below civil twilight, none once the sun is up.</summary>
    public static float Night(float sunElevationDegrees) => 1f - Mathf.InverseLerp(-6f, 4f, sunElevationDegrees);

    /// <summary>How wet the air is: rain of any kind, by its strength.</summary>
    public static float Wetness(WeatherState weather, float intensity)
    {
        switch (weather)
        {
            case WeatherState.Drizzle: return .45f * intensity;
            case WeatherState.LightRain: return .7f * intensity;
            case WeatherState.HeavyRain:
            case WeatherState.Thunderstorm: return intensity;
            default: return 0f;
        }
    }

    public static float Haze(WeatherState weather, float intensity)
    {
        switch (weather)
        {
            case WeatherState.Fog: return intensity;
            case WeatherState.Overcast: return .35f * intensity;
            case WeatherState.Snow:
            case WeatherState.Blizzard: return .6f * intensity;
            default: return 0f;
        }
    }

    /// <summary>
    /// The grade for this moment. <paramref name="hdr"/> matters because ACES darkens
    /// the mid-tones a little, which the HDR tiers make back with exposure.
    /// </summary>
    public static Grade For(float sunElevationDegrees, WeatherState weather, float weatherIntensity,
        float lightningFlash, bool hdr, Style style)
    {
        float golden = GoldenHour(sunElevationDegrees);
        float night = Night(sunElevationDegrees);
        float wet = Wetness(weather, Mathf.Clamp01(weatherIntensity));
        float haze = Haze(weather, Mathf.Clamp01(weatherIntensity));
        float dull = Mathf.Max(wet, haze);

        var g = new Grade
        {
            // A clear day: a little warm and crisp. ACES already adds contrast and
            // saturation, so the base stays gentle or skies go hard blue and
            // shadows crush to black.
            temperature = 5f,
            tint = 0f,
            saturation = -4f,
            contrast = 4f,
            exposure = hdr ? .3f : 0f,
            bloomIntensity = 1.1f,
            bloomThreshold = hdr ? 1.1f : .85f,
            vignette = .24f,
        };

        // Golden hour: warm, glowing, a touch brighter.
        g.temperature += 24f * golden;
        g.tint += 3f * golden;
        g.saturation += 8f * golden;
        g.bloomIntensity += 1.2f * golden;
        g.exposure += .1f * golden;

        // Night: cool moonlight, deeper blacks, street lamps and headlights glowing.
        g.temperature = Mathf.Lerp(g.temperature, -14f, night);
        g.saturation -= 12f * night;
        g.contrast += 8f * night;
        g.exposure += (hdr ? .45f : .2f) * night;
        g.bloomIntensity += 2.6f * night;
        g.bloomThreshold -= .2f * night;
        g.vignette += .08f * night;

        // Rain and fog: flat, grey and cool, but wet streets throw the lights back.
        g.saturation -= 22f * dull;
        g.contrast -= 10f * wet + 20f * haze;
        g.temperature -= 6f * dull;
        g.bloomIntensity += 1.2f * wet * night + .6f * haze;
        g.vignette -= .06f * haze;

        // A lightning strike floods the frame for an instant.
        g.exposure += 1.4f * Mathf.Clamp01(lightningFlash);

        g.temperature += style.warmth;
        g.saturation += style.saturation;
        g.contrast += style.contrast;
        g.exposure += style.exposure;
        g.bloomIntensity *= Mathf.Max(0f, style.bloom);
        g.vignette *= Mathf.Max(0f, style.vignette);

        g.temperature = Mathf.Clamp(g.temperature, -100f, 100f);
        g.tint = Mathf.Clamp(g.tint, -100f, 100f);
        g.saturation = Mathf.Clamp(g.saturation, -100f, 100f);
        g.contrast = Mathf.Clamp(g.contrast, -100f, 100f);
        g.exposure = Mathf.Clamp(g.exposure, -3f, 3f);
        g.bloomIntensity = Mathf.Max(0f, g.bloomIntensity);
        g.bloomThreshold = Mathf.Clamp(g.bloomThreshold, .5f, 2f);
        g.vignette = Mathf.Clamp(g.vignette, 0f, .6f);
        return g;
    }
}
