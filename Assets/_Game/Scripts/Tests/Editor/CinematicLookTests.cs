using NUnit.Framework;

public class CinematicLookTests
{
    static CinematicLook.Grade Clear(float sun, bool hdr = true)
        => CinematicLook.For(sun, WeatherState.Clear, 0f, 0f, hdr, CinematicLook.Style.Neutral);

    [Test]
    public void TierIsOffWhenDisabledOrAtTheLowestQuality()
    {
        Assert.AreEqual(CinematicLook.Tier.Off, CinematicLook.TierFor(4, false, 1f, false));
        Assert.AreEqual(CinematicLook.Tier.Off, CinematicLook.TierFor(0, false, 1f, true));
        Assert.AreEqual(CinematicLook.Tier.Off, CinematicLook.TierFor(0, true, 1f, true));
    }

    [Test]
    public void TierFollowsQualityAndPlatform()
    {
        Assert.AreEqual(CinematicLook.Tier.Lite, CinematicLook.TierFor(2, true, 1f, true), "phone default quality");
        Assert.AreEqual(CinematicLook.Tier.Mobile, CinematicLook.TierFor(3, true, 1f, true), "phone recommended quality");
        Assert.AreEqual(CinematicLook.Tier.Mobile, CinematicLook.TierFor(5, true, 1f, true), "phones never get the desktop tiers");
        Assert.AreEqual(CinematicLook.Tier.Mobile, CinematicLook.TierFor(2, false, 1f, true));
        Assert.AreEqual(CinematicLook.Tier.Full, CinematicLook.TierFor(4, false, 1f, true), "desktop recommended quality");
        Assert.AreEqual(CinematicLook.Tier.Ultra, CinematicLook.TierFor(5, false, 1f, true));
    }

    [Test]
    public void AStrugglingDeviceDropsOneTierButKeepsTheLook()
    {
        Assert.AreEqual(CinematicLook.Tier.Lite, CinematicLook.TierFor(3, true, .7f, true));
        Assert.AreEqual(CinematicLook.Tier.Lite, CinematicLook.TierFor(2, true, .6f, true), "never below Lite");
        Assert.AreEqual(CinematicLook.Tier.Full, CinematicLook.TierFor(5, false, .75f, true));
        Assert.AreEqual(CinematicLook.Tier.Full, CinematicLook.TierFor(4, false, .85f, true), "a light scale-down keeps the tier");
    }

    [Test]
    public void CostlyEffectsOnlyOnTheTiersThatCanAffordThem()
    {
        Assert.IsFalse(CinematicLook.UsesHdr(CinematicLook.Tier.Lite));
        Assert.IsTrue(CinematicLook.UsesHdr(CinematicLook.Tier.Mobile));
        Assert.IsFalse(CinematicLook.UsesAmbientOcclusion(CinematicLook.Tier.Mobile));
        Assert.IsTrue(CinematicLook.UsesAmbientOcclusion(CinematicLook.Tier.Full));
        Assert.IsFalse(CinematicLook.UsesGrain(CinematicLook.Tier.Full));
        Assert.IsTrue(CinematicLook.UsesGrain(CinematicLook.Tier.Ultra));
        Assert.IsTrue(CinematicLook.UsesFastBloom(CinematicLook.Tier.Mobile));
        Assert.IsFalse(CinematicLook.UsesFastBloom(CinematicLook.Tier.Full));
    }

    [Test]
    public void GoldenHourIsWarmerAndGlowsMoreThanNoon()
    {
        var noon = Clear(60f);
        var golden = Clear(6f);
        Assert.Greater(golden.temperature, noon.temperature + 15f);
        Assert.Greater(golden.bloomIntensity, noon.bloomIntensity);
        Assert.Greater(golden.saturation, noon.saturation);
        Assert.AreEqual(0f, CinematicLook.GoldenHour(30f), 1e-4f);
        Assert.AreEqual(0f, CinematicLook.GoldenHour(-10f), 1e-4f);
    }

    [Test]
    public void NightIsCoolWithStrongerGlowAroundLights()
    {
        var noon = Clear(60f);
        var night = Clear(-20f);
        Assert.Less(night.temperature, 0f);
        Assert.Greater(night.bloomIntensity, noon.bloomIntensity + 2f);
        Assert.Less(night.bloomThreshold, noon.bloomThreshold);
        Assert.Greater(night.vignette, noon.vignette);
    }

    [Test]
    public void RainAndFogFlattenAndCoolThePicture()
    {
        var clear = Clear(40f);
        var rain = CinematicLook.For(40f, WeatherState.HeavyRain, 1f, 0f, true, CinematicLook.Style.Neutral);
        var fog = CinematicLook.For(40f, WeatherState.Fog, 1f, 0f, true, CinematicLook.Style.Neutral);
        Assert.Less(rain.saturation, clear.saturation - 15f);
        Assert.Less(rain.contrast, clear.contrast);
        Assert.Less(rain.temperature, clear.temperature);
        Assert.Less(fog.contrast, rain.contrast, "fog is the flattest");
        var drizzle = CinematicLook.For(40f, WeatherState.Drizzle, 1f, 0f, true, CinematicLook.Style.Neutral);
        Assert.Greater(drizzle.saturation, rain.saturation, "light rain dulls less than a downpour");
    }

    [Test]
    public void WetNightStreetsGlowMoreThanDryOnes()
    {
        var dry = Clear(-20f);
        var wet = CinematicLook.For(-20f, WeatherState.HeavyRain, 1f, 0f, true, CinematicLook.Style.Neutral);
        Assert.Greater(wet.bloomIntensity, dry.bloomIntensity);
    }

    [Test]
    public void LightningRaisesExposure()
    {
        var calm = CinematicLook.For(-20f, WeatherState.Thunderstorm, 1f, 0f, true, CinematicLook.Style.Neutral);
        var flash = CinematicLook.For(-20f, WeatherState.Thunderstorm, 1f, 1f, true, CinematicLook.Style.Neutral);
        Assert.AreEqual(calm.exposure + 1.4f, flash.exposure, 1e-3f);
    }

    [Test]
    public void StyleShiftsTheGradeAndValuesStayInRange()
    {
        var style = CinematicLook.Style.Neutral;
        style.warmth = 10f;
        style.bloom = 0f;
        var plain = Clear(30f);
        var styled = CinematicLook.For(30f, WeatherState.Clear, 0f, 0f, true, style);
        Assert.AreEqual(plain.temperature + 10f, styled.temperature, 1e-3f);
        Assert.AreEqual(0f, styled.bloomIntensity, 1e-4f);

        var extreme = new CinematicLook.Style { warmth = 500f, saturation = -500f, contrast = 500f, exposure = 9f, bloom = 3f, vignette = 9f };
        var g = CinematicLook.For(-30f, WeatherState.Thunderstorm, 1f, 1f, true, extreme);
        Assert.LessOrEqual(g.temperature, 100f);
        Assert.GreaterOrEqual(g.saturation, -100f);
        Assert.LessOrEqual(g.contrast, 100f);
        Assert.LessOrEqual(g.exposure, 3f);
        Assert.LessOrEqual(g.vignette, .6f);
    }

    [Test]
    public void LdrTiersDoNotLeanOnExposure()
    {
        Assert.Less(Clear(60f, hdr: false).exposure, Clear(60f, hdr: true).exposure);
    }

    [Test]
    public void GradeLerpBlendsEveryField()
    {
        var a = Clear(60f);
        var b = Clear(-20f);
        var mid = CinematicLook.Grade.Lerp(a, b, .5f);
        Assert.AreEqual((a.temperature + b.temperature) * .5f, mid.temperature, 1e-3f);
        Assert.AreEqual((a.bloomIntensity + b.bloomIntensity) * .5f, mid.bloomIntensity, 1e-3f);
        Assert.AreEqual((a.vignette + b.vignette) * .5f, mid.vignette, 1e-3f);
        Assert.AreEqual(b.exposure, CinematicLook.Grade.Lerp(a, b, 2f).exposure, 1e-4f, "t is clamped");
    }
}
