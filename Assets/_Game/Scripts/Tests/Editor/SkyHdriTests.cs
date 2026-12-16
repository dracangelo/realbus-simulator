using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Covers the photographed sky: which panorama each weather and hour calls for,
/// how strongly it is drawn, that the dome shows it unmirrored with its sun turned
/// onto the game's sun, that its own ground is faded out, and that the panoramas
/// the catalog lists are actually installed.
/// </summary>
public class SkyHdriTests
{
    const float Noon = 60f;
    const float Dusk = 4f;

    [Test]
    public void SkyHdri_WeatherAndHourPickTheRightKindOfSky()
    {
        float CoverageOf(WeatherState s) => SkyEnvironmentController.CloudCoverageFor(s, 1f);
        float DarknessOf(WeatherState s) => SkyEnvironmentController.CloudDarknessFor(s, 1f);
        SkyHdriLibrary.Kind KindOf(WeatherState s, float sun) => SkyHdriLibrary.KindFor(CoverageOf(s), DarknessOf(s), sun);

        Assert.That(KindOf(WeatherState.PartlyCloudy, Noon), Is.EqualTo(SkyHdriLibrary.Kind.Clouds));
        Assert.That(KindOf(WeatherState.Windy, Noon), Is.EqualTo(SkyHdriLibrary.Kind.Clouds));
        Assert.That(KindOf(WeatherState.PartlyCloudy, Dusk), Is.EqualTo(SkyHdriLibrary.Kind.Twilight),
            "broken cloud with a low sun is a dawn or dusk sky");
        Assert.That(KindOf(WeatherState.Overcast, Noon), Is.EqualTo(SkyHdriLibrary.Kind.Overcast));
        Assert.That(KindOf(WeatherState.Overcast, Dusk), Is.EqualTo(SkyHdriLibrary.Kind.Overcast),
            "an overcast evening is still overcast: the low sun is behind the cloud");
        Assert.That(KindOf(WeatherState.Fog, Noon), Is.EqualTo(SkyHdriLibrary.Kind.Overcast),
            "fog must not show a sunny sky above it");
        Assert.That(KindOf(WeatherState.Drizzle, Noon), Is.EqualTo(SkyHdriLibrary.Kind.Overcast));
        Assert.That(KindOf(WeatherState.Snow, Noon), Is.EqualTo(SkyHdriLibrary.Kind.Overcast));
        Assert.That(KindOf(WeatherState.LightRain, Noon), Is.EqualTo(SkyHdriLibrary.Kind.Storm));
        Assert.That(KindOf(WeatherState.HeavyRain, Noon), Is.EqualTo(SkyHdriLibrary.Kind.Storm));
        Assert.That(KindOf(WeatherState.Thunderstorm, Noon), Is.EqualTo(SkyHdriLibrary.Kind.Storm));
        Assert.That(KindOf(WeatherState.Blizzard, Noon), Is.EqualTo(SkyHdriLibrary.Kind.Storm));
    }

    [Test]
    public void SkyHdri_IsHiddenInClearWeatherAndAtNightAndStrongestUnderFullCloud()
    {
        float clear = SkyHdriLibrary.WeightFor(SkyEnvironmentController.CloudCoverageFor(WeatherState.Clear, 1f), Noon, 0.9f);
        float partly = SkyHdriLibrary.WeightFor(SkyEnvironmentController.CloudCoverageFor(WeatherState.PartlyCloudy, 1f), Noon, 0.9f);
        float overcast = SkyHdriLibrary.WeightFor(SkyEnvironmentController.CloudCoverageFor(WeatherState.Overcast, 1f), Noon, 0.9f);
        float night = SkyHdriLibrary.WeightFor(1f, -20f, 0.9f);

        Assert.That(clear, Is.EqualTo(0f), "a clear sky is the procedural sky's job");
        Assert.That(night, Is.EqualTo(0f), "every panorama is a daylight photograph");
        Assert.That(partly, Is.InRange(0.2f, 0.8f), "broken cloud shows the panorama partly");
        Assert.That(overcast, Is.EqualTo(0.9f).Within(0.02f), "full cloud shows it up to the cap");
        Assert.That(SkyHdriLibrary.WeightFor(1f, Noon, 2f), Is.LessThanOrEqualTo(1f));
    }

    [Test]
    public void SkyHdri_MissingKindsFallBackToTheNearestInstalledSky()
    {
        var installed = new List<SkyHdriLibrary.Kind> { SkyHdriLibrary.Kind.Clouds, SkyHdriLibrary.Kind.Overcast };
        Assert.That(SkyHdriLibrary.Pick(installed, SkyHdriLibrary.Kind.Overcast), Is.EqualTo(1));
        Assert.That(SkyHdriLibrary.Pick(installed, SkyHdriLibrary.Kind.Storm), Is.EqualTo(1),
            "rain without a storm sky uses the overcast one, not sunny cumulus");
        Assert.That(SkyHdriLibrary.Pick(installed, SkyHdriLibrary.Kind.Twilight), Is.EqualTo(0));
        Assert.That(SkyHdriLibrary.Pick(new List<SkyHdriLibrary.Kind>(), SkyHdriLibrary.Kind.Clouds), Is.EqualTo(-1));
    }

    [TestCase(0.881f, 135f, 40f)]
    [TestCase(0.25f, 270f, 10f)]
    [TestCase(0f, 0f, 60f)]
    public void SkyHdri_YawTurnsThePanoramaSunOntoTheGameSun(float sunU, float sunBearing, float sunElevation)
    {
        Vector3 toSun = DirectionOf(sunBearing, sunElevation);
        float yaw = SkyHdriLibrary.YawToSun(sunU, toSun);
        float shownAt = Mathf.Repeat(SkyHdriLibrary.BearingOfU(sunU) + yaw, 360f);
        Assert.That(Mathf.DeltaAngle(shownAt, sunBearing), Is.EqualTo(0f).Within(0.01f));
    }

    [Test]
    public void SkyHdri_ParsesTheCatalogFormatAndRejectsJunk()
    {
        var entries = SkyHdriLibrary.Parse("{\"entries\":[{\"texture\":\"a\",\"kind\":\"Storm\",\"exposure\":0.3,\"sunU\":0.5},{\"texture\":\"\"}]}");
        Assert.That(entries.Count, Is.EqualTo(1), "an entry without a texture is dropped");
        Assert.That(entries[0].exposure, Is.EqualTo(0.3f).Within(1e-5f));
        Assert.IsTrue(SkyHdriLibrary.TryParseKind(entries[0].kind, out var kind));
        Assert.That(kind, Is.EqualTo(SkyHdriLibrary.Kind.Storm));
        Assert.IsTrue(SkyHdriLibrary.TryParseKind("overcast", out _), "kind is not case sensitive");
        Assert.IsFalse(SkyHdriLibrary.TryParseKind("Sunny", out _));
        Assert.That(SkyHdriLibrary.Parse("not json"), Is.Empty);
        Assert.That(SkyHdriLibrary.Parse(null), Is.Empty);
    }

    [Test]
    public void SkyHdri_TintDimsWithTheSunAndTheWeather()
    {
        Color noon = SkyHdriLibrary.TintFor(1f, 1f, 0f, 0.55f, Color.white);
        Color dusk = SkyHdriLibrary.TintFor(1f, 0.2f, 0f, 0.55f, Color.white);
        Color storm = SkyHdriLibrary.TintFor(1f, 1f, 0.85f, 0.55f, Color.white);
        Assert.That(noon.r, Is.EqualTo(1f).Within(1e-4f), "exposure is the whole multiplier at noon in calm weather");
        Assert.That(dusk.r, Is.LessThan(noon.r));
        Assert.That(storm.r, Is.LessThan(noon.r));
        Assert.That(SkyHdriLibrary.TintFor(2f, 1f, 0f, 0.55f, Color.white).r, Is.EqualTo(2f).Within(1e-4f),
            "exposure above one brightens a dark panorama");
    }

    [Test]
    public void SkyHdri_EveryCatalogedPanoramaIsInstalledAndEveryKindIsCovered()
    {
        var catalog = Resources.Load<TextAsset>(SkyHdriLibrary.CatalogResource);
        Assert.IsNotNull(catalog, $"Resources/{SkyHdriLibrary.CatalogResource}.json must exist");
        var entries = SkyHdriLibrary.Parse(catalog.text);
        Assert.That(entries, Is.Not.Empty);

        var kinds = new HashSet<SkyHdriLibrary.Kind>();
        foreach (var entry in entries)
        {
            Assert.IsTrue(SkyHdriLibrary.TryParseKind(entry.kind, out var kind), $"'{entry.texture}' has an unknown kind '{entry.kind}'");
            kinds.Add(kind);
            Assert.IsNotNull(Resources.Load<Texture2D>($"{SkyHdriLibrary.ResourceFolder}/{entry.texture}"),
                $"'{entry.texture}' is listed but not installed in Resources/{SkyHdriLibrary.ResourceFolder}");
            Assert.That(entry.exposure, Is.InRange(0.05f, 8f), $"'{entry.texture}' exposure");
            Assert.That(entry.sunU, Is.InRange(0f, 1f), $"'{entry.texture}' sun column");
        }
        foreach (SkyHdriLibrary.Kind kind in System.Enum.GetValues(typeof(SkyHdriLibrary.Kind)))
            Assert.That(kinds, Does.Contain(kind), $"no panorama for {kind} weather");

        Assert.That(SkyHdriLibrary.Load().Count, Is.EqualTo(entries.Count), "every listed panorama loads");
    }

    [Test]
    public void SkyHdri_DomeShowsThePanoramaUnmirroredBetweenStarsAndClouds()
    {
        var go = new GameObject("SkyHdriTest");
        var controller = go.AddComponent<SkyEnvironmentController>();
        var previousSkybox = RenderSettings.skybox;
        try
        {
            InvokePrivate(controller, "Build");
            Transform domes = go.transform.Find("SkyEnvironment_Domes");
            Transform hdri = domes.Find("SkyEnvironment_Hdri");
            Assert.IsNotNull(hdri, "installed panoramas get a dome");

            int Queue(string name) => domes.Find(name).GetComponent<Renderer>().sharedMaterial.renderQueue;
            Assert.That(Queue("SkyEnvironment_Stars"), Is.LessThan(Queue("SkyEnvironment_Hdri")), "stars are behind the panorama");
            Assert.That(Queue("SkyEnvironment_Hdri"), Is.LessThan(Queue("SkyEnvironment_Clouds")), "drifting clouds pass in front of it");
            Assert.That(Queue("SkyEnvironment_Clouds"), Is.LessThan((int)UnityEngine.Rendering.RenderQueue.Transparent),
                "the sky draws before glass and rain");
            Assert.That(Queue("SkyEnvironment_Stars"), Is.GreaterThan((int)UnityEngine.Rendering.RenderQueue.GeometryLast),
                "the sky draws over the skybox");

            Mesh mesh = hdri.GetComponent<MeshFilter>().sharedMesh;
            var vertices = mesh.vertices;
            var uvs = mesh.uv;
            var colors = mesh.colors;
            Assert.That(colors.Length, Is.EqualTo(vertices.Length), "horizon fade is carried in vertex alpha");

            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 v = vertices[i].normalized;
                float elevation = Mathf.Asin(Mathf.Clamp(v.y, -1f, 1f)) * Mathf.Rad2Deg;
                Assert.That(uvs[i].y, Is.EqualTo(SkyHdriLibrary.EquirectV(elevation)).Within(1e-3f), "rows follow elevation");
                if (elevation < SkyHdriLibrary.HorizonFadeStartDegrees)
                    Assert.That(colors[i].a, Is.EqualTo(0f), "the panorama's own ground is never drawn");
                if (elevation > 80f) Assert.That(colors[i].a, Is.EqualTo(1f));
                if (Mathf.Abs(elevation) > 80f) continue;
                float bearing = Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(bearing, SkyHdriLibrary.BearingOfU(uvs[i].x))), Is.LessThan(0.01f),
                    $"vertex {i}: column {uvs[i].x:F3} must sit at the bearing the sun alignment assumes");
            }

            // Columns must increase clockwise seen from inside, or the photo is mirrored.
            Assert.That(Mathf.DeltaAngle(SkyHdriLibrary.BearingOfU(0.25f), SkyHdriLibrary.BearingOfU(0.26f)), Is.GreaterThan(0f));
        }
        finally
        {
            RenderSettings.skybox = previousSkybox;
            Object.DestroyImmediate(go);
        }
    }

    static Vector3 DirectionOf(float bearingDegrees, float elevationDegrees)
    {
        float b = bearingDegrees * Mathf.Deg2Rad, e = elevationDegrees * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(e) * Mathf.Sin(b), Mathf.Sin(e), Mathf.Cos(e) * Mathf.Cos(b));
    }

    static void InvokePrivate(object target, string method)
    {
        var info = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(info, $"{target.GetType().Name}.{method} must exist");
        info.Invoke(target, null);
    }
}
