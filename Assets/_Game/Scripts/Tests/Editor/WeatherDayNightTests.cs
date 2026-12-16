using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

public class WeatherDayNightTests
{
    readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
        created.Clear();
    }

    // ── 5.3 transitions ──────────────────────────────────────────────────

    [Test]
    public void TransitionsTakeThreeToFiveMinutes()
    {
        var go = new GameObject("Weather");
        created.Add(go);
        var weather = go.AddComponent<WeatherSystem>();
        Assert.AreEqual(180f, weather.transitionMinSeconds);
        Assert.AreEqual(300f, weather.transitionMaxSeconds);
    }

    [Test]
    public void RainGettingHeavierNeverStopsHalfWay()
    {
        float previous = -1f;
        for (int i = 0; i <= 100; i++)
        {
            float t = i / 100f;
            WeatherState current = t < 0.5f ? WeatherState.LightRain : WeatherState.HeavyRain;
            float intensity = WeatherSystem.BlendedIntensity(WeatherState.LightRain, 0.5f, WeatherState.HeavyRain, 0.85f, t);
            float shown = Shown(current, intensity);
            Assert.Greater(shown, 0.25f, $"rain dried up at t={t}");
            if (previous >= 0f) Assert.GreaterOrEqual(shown, previous - 0.02f, $"rain eased off at t={t} while getting heavier");
            previous = shown;
        }
        Assert.AreEqual(0.85f, WeatherSystem.BlendedIntensity(WeatherState.LightRain, 0.5f, WeatherState.HeavyRain, 0.85f, 1f), 1e-4f);
    }

    [Test]
    public void ChangingKindOfWeatherStillFadesThroughNothing()
    {
        // Rain to fog is two different things: the rain stops before the fog thickens.
        Assert.AreEqual(0f, WeatherSystem.BlendedIntensity(WeatherState.LightRain, 0.5f, WeatherState.Fog, 0.7f, 0.5f), 1e-4f);
        Assert.AreEqual(0.25f, WeatherSystem.BlendedIntensity(WeatherState.LightRain, 0.5f, WeatherState.Fog, 0.7f, 0.25f), 1e-4f);
        Assert.AreEqual(0.7f, WeatherSystem.BlendedIntensity(WeatherState.LightRain, 0.5f, WeatherState.Fog, 0.7f, 1f), 1e-4f);
    }

    static float Shown(WeatherState state, float intensity)
    {
        switch (state)
        {
            case WeatherState.LightRain: return intensity * 0.6f; // RainController.SetRain
            case WeatherState.HeavyRain: return intensity;
            default: return intensity;
        }
    }

    // ── Wipers ───────────────────────────────────────────────────────────

    [Test]
    public void WiperArmRestsSweepsAndReturns()
    {
        const float parked = -86f, sweep = 98f;
        Assert.AreEqual(parked, BusWipers.ArmAngle(0f, parked, sweep), 1e-3f);
        Assert.AreEqual(parked + sweep, BusWipers.ArmAngle(0.5f, parked, sweep), 1e-3f);
        Assert.AreEqual(parked, BusWipers.ArmAngle(1f, parked, sweep), 1e-3f);
        for (int i = 0; i <= 20; i++)
            Assert.That(BusWipers.ArmAngle(i / 20f, parked, sweep), Is.InRange(parked - 1e-3f, parked + sweep + 1e-3f));
    }

    [Test]
    public void WipersRunFasterInHeavierRain()
    {
        Assert.Less(BusWipers.CyclesPerSecond(0.2f, 0.7f, 1.15f), BusWipers.CyclesPerSecond(0.9f, 0.7f, 1.15f));
        Assert.AreEqual(1.15f, BusWipers.CyclesPerSecond(3f, 0.7f, 1.15f), 1e-4f);
    }

    [Test]
    public void RainAsksForWipersAndClearWeatherParksThem()
    {
        var go = new GameObject("Rain");
        created.Add(go);
        var rain = go.AddComponent<RainController>();
        rain.buildEffectsWhenMissing = false;

        rain.SetRain(WeatherState.HeavyRain, 0.85f);
        Assert.IsTrue(RainController.WipersRequested);
        Assert.AreEqual(0.85f, RainController.WiperIntensity, 1e-4f);

        rain.SetRain(WeatherState.Clear, 0f);
        Assert.IsFalse(RainController.WipersRequested);
        Assert.AreEqual(0f, RainController.WiperIntensity);
    }

    // ── Headlamps ────────────────────────────────────────────────────────

    [Test]
    public void HeadlampsAreOnAtNightAndInPoorVisibility()
    {
        Assert.AreEqual(0f, VehiclePolishEffects.HeadlampLevel(0f, WeatherState.Clear));
        Assert.AreEqual(0f, VehiclePolishEffects.HeadlampLevel(0f, WeatherState.LightRain));
        Assert.AreEqual(1f, VehiclePolishEffects.HeadlampLevel(1f, WeatherState.Clear));
        Assert.AreEqual(0.5f, VehiclePolishEffects.HeadlampLevel(0.5f, WeatherState.Overcast), 1e-4f, "dusk brings them up gradually");
        foreach (var poor in new[] { WeatherState.Fog, WeatherState.HeavyRain, WeatherState.Thunderstorm, WeatherState.Snow, WeatherState.Blizzard })
        {
            Assert.AreEqual(1f, VehiclePolishEffects.HeadlampLevel(0f, poor), $"{poor} by day");
            Assert.Less(VehiclePolishEffects.HeadlampBeamLevel(0f, poor), 0.5f, $"{poor} by day only needs a weak beam");
        }
        Assert.AreEqual(1f, VehiclePolishEffects.HeadlampBeamLevel(1f, WeatherState.Fog));
    }

    [Test]
    public void FrontFaceIgnoresNarrowPartsAheadOfTheBody()
    {
        var root = new GameObject("Bus");
        created.Add(root);
        var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        body.transform.SetParent(root.transform, false);
        body.transform.localScale = new Vector3(2.5f, 3f, 12f); // front face at z = 6
        var mirror = GameObject.CreatePrimitive(PrimitiveType.Cube);
        mirror.transform.SetParent(root.transform, false);
        mirror.transform.localPosition = new Vector3(1.3f, 2.2f, 6.4f);
        mirror.transform.localScale = new Vector3(0.2f, 0.4f, 0.2f); // tip at z = 6.5

        Bounds bounds = VehicleBodyFrame.LocalVisualBounds(root.transform);
        Assert.AreEqual(6.5f, bounds.max.z, 1e-3f);
        Assert.AreEqual(6f, VehicleBodyFrame.FrontFaceZ(root.transform, bounds), 1e-3f);
    }

    [Test]
    public void ModelHeadlampsAreFoundByNameAndPlace()
    {
        Assert.IsTrue(VehicleBodyFrame.IsHeadlampName("lampu depan", "", false));
        Assert.IsTrue(VehicleBodyFrame.IsHeadlampName("Body", "HeadLight_Glass", false));
        Assert.IsTrue(VehicleBodyFrame.IsHeadlampName("lampu", "", true), "a lamp low in the front is a headlamp");
        Assert.IsFalse(VehicleBodyFrame.IsHeadlampName("lampu", "", false), "a lamp anywhere else is not");
        Assert.IsFalse(VehicleBodyFrame.IsHeadlampName("lampu_belakang", "", true));
        Assert.IsFalse(VehicleBodyFrame.IsHeadlampName("lampu sein", "", true));
        Assert.IsFalse(VehicleBodyFrame.IsHeadlampName("lampu ac (Interior)", "", true));
        Assert.IsFalse(VehicleBodyFrame.IsHeadlampName("TailLight", "", true));
        Assert.IsFalse(VehicleBodyFrame.IsHeadlampName("bodi", "BIS_TUA_1", true));
        Assert.IsTrue(VehicleBodyFrame.IsHeadlampName("Backlight frame", "headlamp", true), "'ac' only counts as a whole word");
    }

    [Test]
    public void ModelWipersAreFoundWhateverTheSpelling()
    {
        var root = new GameObject("Bus");
        created.Add(root);
        foreach (string name in new[] { "wipper", "WIPER", "wiper kanan.001", "2.wipper", "bodi" })
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            part.transform.SetParent(root.transform, false);
        }
        var found = VehicleBodyFrame.FindNamedParts(root.transform, BusWipers.ModelWiperNames);
        Assert.AreEqual(4, found.Count);
        Assert.IsFalse(found.Exists(r => r.name == "bodi"));
    }

    // ── HUD icon ─────────────────────────────────────────────────────────

    [Test]
    public void WeatherIconSwapsSunForMoonAtNight()
    {
        Assert.AreEqual(WeatherIconGraphic.Glyph.Sun, WeatherIconGraphic.GlyphFor(WeatherState.Clear, false));
        Assert.AreEqual(WeatherIconGraphic.Glyph.Moon, WeatherIconGraphic.GlyphFor(WeatherState.Clear, true));
        Assert.AreEqual(WeatherIconGraphic.Glyph.MoonCloud, WeatherIconGraphic.GlyphFor(WeatherState.PartlyCloudy, true));
        Assert.AreEqual(WeatherIconGraphic.Glyph.Storm, WeatherIconGraphic.GlyphFor(WeatherState.Thunderstorm, true));
        Assert.AreEqual(WeatherIconGraphic.Glyph.HeavyRain, WeatherIconGraphic.GlyphFor(WeatherState.HeavyRain, false));
    }

    [Test]
    public void EveryWeatherIconDrawsInsideItsBox([Values] WeatherIconGraphic.Glyph glyph)
    {
        var rect = new Rect(-18f, -18f, 36f, 36f);
        var vh = new VertexHelper();
        WeatherIconGraphic.Build(vh, glyph, rect, null);
        Assert.Greater(vh.currentVertCount, 10, $"{glyph} drew nothing");
        var vertex = new UIVertex();
        for (int i = 0; i < vh.currentVertCount; i++)
        {
            vh.PopulateUIVertex(ref vertex, i);
            Assert.That(vertex.position.x, Is.InRange(rect.xMin - 0.01f, rect.xMax + 0.01f), $"{glyph} spills sideways");
            Assert.That(vertex.position.y, Is.InRange(rect.yMin - 0.01f, rect.yMax + 0.01f), $"{glyph} spills vertically");
        }
        vh.Dispose();
    }

    // ── 5.4 passenger density by time of day ─────────────────────────────

    [Test]
    public void StopsAreQuietInTheSmallHoursAndBusiestAtRushHour()
    {
        float night = RealismRules.FootfallDensity(3f * 60f);
        float midday = RealismRules.FootfallDensity(13f * 60f);
        float rush = RealismRules.FootfallDensity(7.5f * 60f);
        Assert.AreEqual(0.2f, night, 0.01f);
        Assert.AreEqual(1f, midday, 0.05f);
        Assert.AreEqual(5f, rush, 0.01f);
        Assert.Less(night, midday);
        Assert.Less(midday, rush);
    }

    [Test]
    public void PassengerDensityFollowsTheClockThePlayerSees()
    {
        var scheduleGo = new GameObject("Schedule");
        var clockGo = new GameObject("Clock");
        var spawnerGo = new GameObject("Spawner");
        created.Add(scheduleGo); created.Add(clockGo); created.Add(spawnerGo);

        var schedule = scheduleGo.AddComponent<ScheduleManager>();
        SetInstance(typeof(ScheduleManager), schedule);
        schedule.currentTimeMinutes = 7.5f * 60f;            // timetable says rush hour
        var clock = clockGo.AddComponent<TimeOfDaySystem>();
        SetInstance(typeof(TimeOfDaySystem), clock);
        clock.currentTimeMinutes = 2f * 60f;                  // the sky says 02:00
        var spawner = spawnerGo.AddComponent<PassengerSpawner>();

        try
        {
            Assert.AreEqual(2f * 60f, TimeOfDaySystem.WorldMinutes(), 1e-3f);
            Assert.Less(spawner.GetDensityMultiplierForCurrentTime(), 0.5f, "a dark street must not get a rush-hour crowd");
        }
        finally
        {
            SetInstance(typeof(TimeOfDaySystem), null);
            SetInstance(typeof(ScheduleManager), null);
        }
    }

    static void SetInstance(System.Type type, object value)
    {
        var property = type.GetProperty("Instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        var setter = property?.GetSetMethod(true);
        if (setter != null) { setter.Invoke(null, new[] { value }); return; }
        var field = type.GetField("Instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                    ?? type.GetField("<Instance>k__BackingField", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.IsNotNull(field, $"no Instance on {type.Name}");
        field.SetValue(null, value);
    }
}
