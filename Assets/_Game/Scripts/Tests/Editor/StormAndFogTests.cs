using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Covers storms and fog: when and where lightning strikes, how its flash and
/// thunder behave, the generated rain and thunder audio, the fog's drift, the
/// ground fog layer and its lamp light, the visibility readout, and how the
/// weather moves within a state and with the hour.
/// </summary>
public class StormAndFogTests
{
    // ── Lightning ────────────────────────────────────────────────────────

    [Test]
    public void LightningStrikesOnlyInStormsAndHeavyRain()
    {
        Assert.AreEqual(0f, LightningSystem.StrikesPerMinute(WeatherState.Clear, 1f, 7f, 0.5f));
        Assert.AreEqual(0f, LightningSystem.StrikesPerMinute(WeatherState.LightRain, 1f, 7f, 0.5f));
        Assert.AreEqual(0f, LightningSystem.StrikesPerMinute(WeatherState.Fog, 1f, 7f, 0.5f));
        Assert.AreEqual(0f, LightningSystem.StrikesPerMinute(WeatherState.HeavyRain, 0.4f, 7f, 0.5f), "a modest downpour stays quiet");
        Assert.AreEqual(0.5f, LightningSystem.StrikesPerMinute(WeatherState.HeavyRain, 0.9f, 7f, 0.5f), 1e-4f);
        Assert.AreEqual(7f, LightningSystem.StrikesPerMinute(WeatherState.Thunderstorm, 1f, 7f, 0.5f), 1e-4f);
        Assert.Less(LightningSystem.StrikesPerMinute(WeatherState.Thunderstorm, 0f, 7f, 0.5f), 7f, "a weaker storm strikes less often");
    }

    [Test]
    public void StrikesComeAtRandomButAverageTheRate()
    {
        Assert.AreEqual(float.PositiveInfinity, LightningSystem.NextGapSeconds(0f, 0.5f, 2f));
        Assert.AreEqual(2f, LightningSystem.NextGapSeconds(6f, 0f, 2f), "never closer than the minimum gap");

        // The mean of an exponential wait is 60 / rate seconds; the median is shorter.
        float sum = 0f;
        const int samples = 4000;
        for (int i = 0; i < samples; i++) sum += LightningSystem.NextGapSeconds(6f, (i + 0.5f) / samples, 0f);
        Assert.AreEqual(10f, sum / samples, 0.4f);
        Assert.Less(LightningSystem.NextGapSeconds(6f, 0.5f, 0f), 10f, "lulls and bursts: most waits are shorter than the mean");
    }

    [Test]
    public void EveryStrikeIsDifferent()
    {
        var random = new System.Random(4);
        int toGround = 0, near = 0, far = 0;
        float minBearing = 360f, maxBearing = 0f;
        for (int i = 0; i < 500; i++)
        {
            LightningSystem.Strike strike = LightningSystem.PlanStrike(random, 0.25f, 9f, 0.4f);
            Assert.That(strike.distanceKm, Is.InRange(0.25f, 9f));
            Assert.That(strike.strokeTimes.Length, Is.InRange(1, 4));
            Assert.AreEqual(strike.strokeTimes.Length, strike.strokePeaks.Length);
            Assert.AreEqual(0f, strike.strokeTimes[0]);
            for (int s = 1; s < strike.strokeTimes.Length; s++)
                Assert.That(strike.strokeTimes[s] - strike.strokeTimes[s - 1], Is.InRange(0.04f, 0.16f), "return strokes tens of ms apart");
            if (strike.toGround) { toGround++; Assert.GreaterOrEqual(strike.strokeTimes.Length, 2); }
            if (strike.distanceKm < 2f) near++;
            if (strike.distanceKm > 6f) far++;
            minBearing = Mathf.Min(minBearing, strike.bearingDegrees);
            maxBearing = Mathf.Max(maxBearing, strike.bearingDegrees);
        }
        Assert.That(toGround, Is.InRange(150, 250), "about 40% reach the ground");
        Assert.Greater(far, near, "more strikes far off than close by");
        Assert.Less(minBearing, 20f);
        Assert.Greater(maxBearing, 340f, "from every side");
    }

    [Test]
    public void AFlashFlickersWithEachStrokeAndDies()
    {
        var strike = new LightningSystem.Strike { strokeTimes = new[] { 0f, 0.1f }, strokePeaks = new[] { 1f, 0.7f } };
        Assert.AreEqual(0f, LightningSystem.FlashAt(strike, -0.01f));
        Assert.Greater(LightningSystem.FlashAt(strike, 0.008f), 0.7f, "the first stroke lights up in milliseconds");
        float between = LightningSystem.FlashAt(strike, 0.095f);
        float second = LightningSystem.FlashAt(strike, 0.108f);
        Assert.Greater(second, between * 2f, "the second stroke re-lights the sky");
        Assert.Less(LightningSystem.FlashAt(strike, LightningSystem.StrikeDuration(strike)), 0.02f, "and it is dark again");

        Assert.Greater(LightningSystem.BrightnessAt(0.5f), LightningSystem.BrightnessAt(5f));
        Assert.AreEqual(1f, LightningSystem.BrightnessAt(1f), 1e-4f);
    }

    [Test]
    public void BoltChannelRunsFromCloudToGroundJaggedly()
    {
        var top = new Vector3(0f, 300f, 600f);
        var bottom = new Vector3(0f, -40f, 600f);
        var path = LightningSystem.ChannelPath(new System.Random(9), top, bottom, Vector3.right, 6, 0.16f);
        Assert.AreEqual(65, path.Count);
        Assert.AreEqual(top, path[0]);
        Assert.AreEqual(bottom, path[path.Count - 1]);
        float maxSide = 0f;
        foreach (Vector3 p in path) maxSide = Mathf.Max(maxSide, Mathf.Abs(p.x));
        Assert.Greater(maxSide, 5f, "it zig-zags");
        Assert.Less(maxSide, 340f * 0.5f, "but stays a channel, not a scribble");
    }

    [Test]
    public void ThunderArrivesThreeSecondsAKilometreLater()
    {
        Assert.AreEqual(0f, WeatherAudio.ThunderDelaySeconds(0f));
        Assert.AreEqual(2.915f, WeatherAudio.ThunderDelaySeconds(1f), 0.01f);
        Assert.AreEqual(14.58f, WeatherAudio.ThunderDelaySeconds(5f), 0.05f);
    }

    // ── Audio ────────────────────────────────────────────────────────────

    [Test]
    public void CloseThunderCracksAndFarThunderRumbles()
    {
        float[] near = WeatherAudio.Thunder(0.4f, 3);
        float[] far = WeatherAudio.Thunder(7f, 3);
        Assert.Greater(far.Length, near.Length, "a far roll lasts longer");
        Assert.Greater(Brightness(near, 0, WeatherAudio.SampleRate / 4), Brightness(far, 0, WeatherAudio.SampleRate / 4) * 1.5f,
            "a close strike opens with a crack");
        Assert.Less(Peak(far), Peak(near) + 1e-4f);
        Assert.Less(Mathf.Abs(near[near.Length - 1]), 0.01f, "the tail fades out");
        CollectionAssert.AreEqual(WeatherAudio.Thunder(2f, 5), WeatherAudio.Thunder(2f, 5), "deterministic per seed");
    }

    [Test]
    public void RainLoopsWithoutAClickAndHeavierRainIsBrighter()
    {
        float[] light = WeatherAudio.RainLoop(2f, 0.2f, 1);
        float[] heavy = WeatherAudio.RainLoop(2f, 1f, 1);
        Assert.AreEqual(2 * WeatherAudio.SampleRate, light.Length);
        Assert.LessOrEqual(Peak(heavy), 0.76f);
        // The jump across the loop point is no bigger than an ordinary sample step.
        float typicalStep = 0f;
        for (int i = 1; i < heavy.Length; i++) typicalStep += Mathf.Abs(heavy[i] - heavy[i - 1]);
        typicalStep /= heavy.Length - 1;
        Assert.Less(Mathf.Abs(heavy[0] - heavy[heavy.Length - 1]), typicalStep * 6f);
        Assert.Greater(Brightness(heavy, 0, heavy.Length), Brightness(light, 0, light.Length), "a downpour is a brighter wash");
    }

    /// <summary>Mean absolute sample-to-sample change, relative to level: high for bright noise.</summary>
    static float Brightness(float[] data, int from, int to)
    {
        float diff = 0f, level = 0f;
        for (int i = from + 1; i < to && i < data.Length; i++)
        {
            diff += Mathf.Abs(data[i] - data[i - 1]);
            level += Mathf.Abs(data[i]);
        }
        return level > 1e-6f ? diff / level : 0f;
    }

    static float Peak(float[] data)
    {
        float max = 0f;
        foreach (float v in data) max = Mathf.Max(max, Mathf.Abs(v));
        return max;
    }

    // ── Fog ──────────────────────────────────────────────────────────────

    [Test]
    public void FogDriftsMostInFogAndNotAtAllInClearAir()
    {
        Assert.AreEqual(1f, FogController.DriftFactor(WeatherState.Clear, 1f, 1f, 0.45f, 0.15f));
        float fogHigh = FogController.DriftFactor(WeatherState.Fog, 1f, 1f, 0.45f, 0.15f);
        float fogLow = FogController.DriftFactor(WeatherState.Fog, -1f, -1f, 0.45f, 0.15f);
        float rainHigh = FogController.DriftFactor(WeatherState.HeavyRain, 1f, 1f, 0.45f, 0.15f);
        Assert.AreEqual(1.45f, fogHigh, 1e-4f);
        Assert.AreEqual(0.55f, fogLow, 1e-4f, "a bank closes the view in");
        Assert.AreEqual(1.15f, rainHigh, 1e-4f);
        Assert.AreEqual(1f, FogController.DriftFactor(WeatherState.Fog, 0f, 0f, 0.45f, 0.15f));
    }

    [Test]
    public void GroundFogLiesInFogAndOnStillDampMornings()
    {
        Assert.Greater(FogController.GroundFogFor(WeatherState.Fog, 1f, 12f, 0f), 0.9f);
        Assert.Greater(FogController.GroundFogFor(WeatherState.Fog, 0f, 12f, 0f), 0.5f);
        Assert.AreEqual(0f, FogController.GroundFogFor(WeatherState.Clear, 0f, 14f, 1f), "no ground fog on a clear afternoon");
        Assert.AreEqual(0f, FogController.GroundFogFor(WeatherState.Windy, 0f, 6f, 1f), "wind stirs it away");
        float dawnDamp = FogController.GroundFogFor(WeatherState.Clear, 0f, 6f, 1f);
        float dawnDry = FogController.GroundFogFor(WeatherState.Clear, 0f, 6f, 0f);
        Assert.AreEqual(0.4f, dawnDamp, 1e-4f, "a still, damp dawn has its own layer");
        Assert.Less(dawnDry, dawnDamp);
        Assert.AreEqual(0f, FogController.GroundFogFor(WeatherState.Clear, 0f, 9.5f, 1f), "burnt off by mid-morning");
        Assert.Greater(FogController.GroundFogFor(WeatherState.HeavyRain, 1f, 12f, 1f), 0f);
    }

    [Test]
    public void GroundFogThinsWithHeightAndThickensAlongTheRoad()
    {
        // Looking level from a cab 2.5 m up through 100 m of layer...
        float level = AtmosphericFog.LayerOpticalDepth(0.11f, 1.8f, 2.5f, 0f, 100f);
        Assert.AreEqual(0.11f * Mathf.Exp(-2.5f / 1.8f) * 100f, level, 1e-4f);
        // ...the road surface ahead (looking down) is far more fogged than the sky (looking up).
        float down = AtmosphericFog.LayerOpticalDepth(0.11f, 1.8f, 2.5f, -0.05f, 50f);
        float up = AtmosphericFog.LayerOpticalDepth(0.11f, 1.8f, 2.5f, 0.3f, 800f);
        Assert.Greater(down, up * 3f);
        Assert.Greater(AtmosphericFog.LayerOpticalDepth(0.11f, 1.8f, 0.5f, 0f, 100f), level, "lower down it is thicker");
        Assert.AreEqual(0f, AtmosphericFog.LayerOpticalDepth(0f, 1.8f, 2.5f, -0.1f, 100f));
    }

    [Test]
    public void LightningLightsTheFogAndClouds()
    {
        Color fog = new Color(0.2f, 0.2f, 0.25f, 1f);
        Assert.AreEqual(fog, FogController.LitByLightning(fog, 0f));
        Color lit = FogController.LitByLightning(fog, 1f);
        Assert.Greater(lit.b, fog.b);
        Assert.AreEqual(fog.a, lit.a);

        Color cloud = new Color(0.1f, 0.1f, 0.12f, 0.6f);
        Color litCloud = SkyEnvironmentController.LitByLightning(cloud, 1f);
        Assert.Greater(litCloud.grayscale, cloud.grayscale * 3f);
        Assert.AreEqual(cloud.a, litCloud.a, "the cloud's cover is unchanged");
    }

    [Test]
    public void VisibilityShowsOnTheHudOnlyWhenItIsShort()
    {
        Assert.AreEqual(string.Empty, HUDManager.VisibilityReadout(2000f));
        Assert.AreEqual(string.Empty, HUDManager.VisibilityReadout(1000f));
        Assert.AreEqual("  ·  VIS 250 m", HUDManager.VisibilityReadout(262f));
        Assert.AreEqual("  ·  VIS 40 m", HUDManager.VisibilityReadout(41f));
        Assert.AreEqual("  ·  VIS 10 m", HUDManager.VisibilityReadout(3f));
    }

    // ── Dynamic weather ──────────────────────────────────────────────────

    [Test]
    public void AHoldingStateBreathes()
    {
        Assert.AreEqual(0f, WeatherSystem.DriftedIntensity(WeatherState.Clear, 0f, 1f, 0.25f), "clear sky has nothing to drift");
        Assert.AreEqual(1f, WeatherSystem.DriftedIntensity(WeatherState.HeavyRain, 0.85f, 1f, 0.25f), "a cloudburst");
        Assert.AreEqual(0.6f, WeatherSystem.DriftedIntensity(WeatherState.HeavyRain, 0.85f, -1f, 0.25f), 1e-4f, "then it eases");
        Assert.AreEqual(0.15f, WeatherSystem.DriftedIntensity(WeatherState.Drizzle, 0.3f, -1f, 0.25f), 1e-4f, "never so light it stops reading as rain");
    }

    [Test]
    public void WeatherKeepsHours()
    {
        Assert.AreEqual(WeatherState.Fog,
            WeatherSystem.TimeOfDaySuggestion(WeatherState.Clear, WeatherState.Overcast, 6f, true, false, 0.1f), "fog forms at dawn");
        Assert.AreEqual(WeatherState.Clear,
            WeatherSystem.TimeOfDaySuggestion(WeatherState.Clear, WeatherState.Overcast, 6f, false, false, 0.1f), "not in the desert");
        Assert.AreEqual(WeatherState.Clear,
            WeatherSystem.TimeOfDaySuggestion(WeatherState.Clear, WeatherState.Overcast, 15f, true, false, 0.1f), "not in the afternoon");
        WeatherState late = WeatherSystem.TimeOfDaySuggestion(WeatherState.Fog, WeatherState.Fog, 11f, true, false, 0.7f);
        Assert.AreNotEqual(WeatherState.Fog, late, "fog burns off by mid-morning");

        Assert.AreEqual(WeatherState.Thunderstorm,
            WeatherSystem.TimeOfDaySuggestion(WeatherState.HeavyRain, WeatherState.LightRain, 16f, true, true, 0.2f),
            "rainy-season afternoons build storms");
        Assert.AreEqual(WeatherState.HeavyRain,
            WeatherSystem.TimeOfDaySuggestion(WeatherState.HeavyRain, WeatherState.LightRain, 16f, true, false, 0.2f), "not in the dry season");
        Assert.AreEqual(WeatherState.HeavyRain,
            WeatherSystem.TimeOfDaySuggestion(WeatherState.HeavyRain, WeatherState.LightRain, 9f, true, true, 0.2f), "nor in the morning");

        Assert.IsTrue(WeatherSystem.IsHumidClimate(ClimateZone.Tropical));
        Assert.IsFalse(WeatherSystem.IsHumidClimate(ClimateZone.Desert));
    }

    [Test]
    public void EveryWeatherCanBeReachedFromEveryOther()
    {
        // Walk the neighbour rules: from any state the sky must be able to get to
        // any other (the variety the dynamic weather promises).
        var states = (WeatherState[])System.Enum.GetValues(typeof(WeatherState));
        foreach (WeatherState from in states)
        {
            var seen = new System.Collections.Generic.HashSet<WeatherState> { from };
            var frontier = new System.Collections.Generic.Queue<WeatherState>();
            frontier.Enqueue(from);
            while (frontier.Count > 0)
            {
                WeatherState s = frontier.Dequeue();
                foreach (WeatherState suggestion in states)
                for (float roll = 0.005f; roll < 1f; roll += 0.01f)
                {
                    WeatherState next = WeatherSystem.ChooseNextWeather(s, suggestion, roll);
                    if (seen.Add(next)) frontier.Enqueue(next);
                }
            }
            Assert.AreEqual(states.Length, seen.Count, $"from {from} only reached {string.Join(", ", seen)}");
        }
    }

    // ── Shaders and resources ────────────────────────────────────────────

    [TestCase(AtmosphericFog.ShaderName)]
    [TestCase("RealBus/LightningBolt")]
    public void StormAndFogShadersCompile(string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        Assert.IsNotNull(shader, shaderName);
        UnityEditor.ShaderUtil.CompilePass(new Material(shader), 0, true);
        foreach (var message in UnityEditor.ShaderUtil.GetShaderMessages(shader))
            Assert.AreNotEqual(UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error, message.severity,
                $"{shaderName}: {message.message} (line {message.line})");
        Assert.IsFalse(UnityEditor.ShaderUtil.ShaderHasError(shader), shaderName);
    }

    [Test]
    public void StormAndFogShadersShipInResources()
    {
        Assert.IsNotNull(Resources.Load<Shader>(AtmosphericFog.ShaderResource));
        Assert.IsNotNull(Resources.Load<Shader>("Shaders/RealBusLightningBolt"));
    }
}
