using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Covers driving in the rain: the greasy first rain, puddles that sit where the
/// road shader draws them and drag at the tyre, the road lamp, how traffic and
/// spray respond to a wet road, and the water on the windscreen that the wipers
/// clear.
/// </summary>
public class WetRoadTests
{
    const RoadSurfaceDetector.RoadType Asphalt = RoadSurfaceDetector.RoadType.Asphalt;

    // ── First rain ───────────────────────────────────────────────────────

    [Test]
    public void FirstRainAfterADrySpellIsGreasierThanASteadyRain()
    {
        var clean = new RoadConditions.RoadWeather { wetness = 1f, residue = 0f };
        var greasy = new RoadConditions.RoadWeather { wetness = 1f, residue = 1f };
        float cleanGrip = RoadConditions.Evaluate(Asphalt, clean, 40f).grip;
        float greasyGrip = RoadConditions.Evaluate(Asphalt, greasy, 40f).grip;
        Assert.Less(greasyGrip, cleanGrip * 0.8f, "oil film lifted by the first rain");

        var dryButDirty = new RoadConditions.RoadWeather { residue = 1f };
        Assert.AreEqual(1f, RoadConditions.Evaluate(Asphalt, dryButDirty, 40f).grip, 1e-4f, "the film only matters once wet");

        var mud = RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Dirt, greasy, 40f).grip;
        var cleanMud = RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Dirt, clean, 40f).grip;
        Assert.AreEqual(cleanMud, mud, 1e-4f, "earth roads hold no oil film");
    }

    [Test]
    public void DryWeatherCoatsTheRoadAndRainRinsesIt()
    {
        Assert.AreEqual(1f, RoadConditions.TargetFor(WeatherState.Clear, 0f, 20f).residue);
        Assert.AreEqual(0f, RoadConditions.TargetFor(WeatherState.HeavyRain, 1f, 20f).residue);
        Assert.AreEqual(0f, RoadConditions.TargetFor(WeatherState.Snow, 1f, -2f).residue);
    }

    [Test]
    public void ADownpourWashesTheRoadInMinutesButDrizzleLeavesItGreasy()
    {
        var dry = new RoadConditions.RoadWeather { residue = 1f };
        var storm = RoadConditions.TargetFor(WeatherState.HeavyRain, 1f, 20f);
        var drizzle = RoadConditions.TargetFor(WeatherState.Drizzle, 0.5f, 20f);

        RoadConditions.RoadWeather underStorm = dry, underDrizzle = dry;
        float worstStormGrip = 1f;
        for (int step = 0; step < 50 * 240; step++)
        {
            underStorm = RoadConditions.Step(underStorm, storm, 0.02f, 20f);
            underDrizzle = RoadConditions.Step(underDrizzle, drizzle, 0.02f, 20f);
            worstStormGrip = Mathf.Min(worstStormGrip, RoadConditions.Evaluate(Asphalt, underStorm, 40f).grip);
        }
        Assert.Less(underStorm.residue, 0.05f, "four minutes of heavy rain rinse the road");
        Assert.Greater(underDrizzle.residue, 0.8f, "drizzle barely cleans it");
        float washedGrip = RoadConditions.Evaluate(Asphalt, underStorm, 40f).grip;
        Assert.Less(worstStormGrip, washedGrip - 0.05f, "the road is slipperiest early in the rain");
    }

    [Test]
    public void TheFilmBuildsOnlyOnADryRoad()
    {
        var clear = RoadConditions.TargetFor(WeatherState.Clear, 0f, 20f);
        var stillWet = new RoadConditions.RoadWeather { wetness = 1f, residue = 0f };
        var dry = new RoadConditions.RoadWeather { residue = 0f };
        for (int step = 0; step < 50 * 30; step++)
        {
            stillWet = RoadConditions.Step(stillWet, clear, 0.02f, 20f);
            dry = RoadConditions.Step(dry, clear, 0.02f, 20f);
        }
        Assert.AreEqual(0f, stillWet.residue, 1e-4f, "half a minute after rain the road is still wet");
        Assert.Greater(dry.residue, 0f);
    }

    // ── Puddles ──────────────────────────────────────────────────────────

    [Test]
    public void PuddlesFillTheHollowsAsWaterRises()
    {
        Assert.AreEqual(0f, RoadPuddles.PuddleMask(1f, 0f), "no standing water, no puddles");
        Assert.AreEqual(1f, RoadPuddles.PuddleMask(0.9f, 1f), 1e-4f, "a deep hollow in a downpour");
        Assert.AreEqual(0f, RoadPuddles.PuddleMask(0.3f, 1f), "high ground stays clear");
        float last = 0f;
        for (float water = 0.1f; water <= 1f; water += 0.1f)
        {
            float mask = RoadPuddles.PuddleMask(0.75f, water);
            Assert.GreaterOrEqual(mask, last);
            last = mask;
        }
    }

    [Test]
    public void PuddlesAreSampledFromTheSameMapTheRoadDraws()
    {
        Texture2D wear = UrbanMaterials.AsphaltWearTexture;
        Assert.IsTrue(wear.isReadable, "the generated wear map must stay readable for the tyre model");
        Texture2D map = RoadPuddles.Map;
        Assert.IsNotNull(map, "Resources/Rain/RoadPuddleMap must import readable (SkyHdriTextureImport)");

        int wet = 0, dry = 0, lightRainWet = 0;
        for (int x = 0; x < 40; x++)
        for (int z = 0; z < 40; z++)
        {
            var point = new Vector3(x * 1.7f, 0f, z * 1.7f);
            Vector2 uv = RoadPuddles.MapUV(point), hollowUV = RoadPuddles.HollowUV(point);
            float expected = RoadPuddles.CombineHollow(map.GetPixelBilinear(uv.x, uv.y).r,
                                                        wear.GetPixelBilinear(hollowUV.x, hollowUV.y).r);
            Assert.AreEqual(expected, RoadPuddles.HollowAt(point), 1e-5f);
            if (RoadPuddles.PuddleAt(point, 0.8f) > 0.5f) wet++; else dry++;
            if (RoadPuddles.PuddleAt(point, 0.15f) > 0.5f) lightRainWet++;
        }
        Assert.Greater(wet, 0, "a soaked road has puddles somewhere");
        Assert.Greater(dry, wet, "most of the road is between the puddles");
        Assert.Less(lightRainWet, wet / 3, "light rain fills only the middles of the deepest puddles");
    }

    [Test]
    public void APuddleHoldsDeepWaterEvenInLightRain()
    {
        float film = RoadPuddles.WheelWater(0.15f, 0f);
        float inPuddle = RoadPuddles.WheelWater(0.15f, 1f);
        Assert.Greater(inPuddle, film * 3f);

        var between = new RoadConditions.RoadWeather { wetness = 0.75f, standingWater = film };
        var through = new RoadConditions.RoadWeather { wetness = 0.75f, standingWater = inPuddle };
        Assert.Less(RoadConditions.Evaluate(Asphalt, through, 85f).grip,
                    RoadConditions.Evaluate(Asphalt, between, 85f).grip * 0.85f,
                    "hitting a puddle fast lifts the tyre");
    }

    [Test]
    public void PuddleDragPullsAtTheWheelAndGrowsWithSpeed()
    {
        float depth = RoadPuddles.DepthMetres(1f, 1f);
        Assert.AreEqual(RoadPuddles.FilmDepth + RoadPuddles.FullPuddleDepth, depth, 1e-5f);
        float at50 = RoadPuddles.DragNewtons(depth, 50f / 3.6f);
        Assert.That(at50, Is.InRange(600f, 3000f), "about a kilonewton through a full puddle at 50 km/h");
        float at40 = RoadPuddles.DragNewtons(depth, 40f / 3.6f);
        Assert.AreEqual(at40 * 4f, RoadPuddles.DragNewtons(depth, 80f / 3.6f), at40 * 0.01f, "drag goes with speed squared");
        Assert.AreEqual(0f, RoadPuddles.DragNewtons(0f, 20f));
        Assert.LessOrEqual(RoadPuddles.DragNewtons(1f, 60f), 6000f, "capped");
    }

    // ── Slip and the road lamp ───────────────────────────────────────────

    [Test]
    public void SlipRatioPassesOneWhenATyreLetsGo()
    {
        Assert.AreEqual(0.5f, RoadSurfaceFrictionController.SlipRatio(0.2f, 0f, 0.4f, 0.25f), 1e-4f);
        Assert.AreEqual(1.2f, RoadSurfaceFrictionController.SlipRatio(0.1f, -0.3f, 0.4f, 0.25f), 1e-4f, "sideways slide counts either way");
    }

    [Test]
    public void RoadLampWarnsOfWetIceAndSkids()
    {
        var dry = new RoadConditions.RoadWeather();
        var wet = new RoadConditions.RoadWeather { wetness = 0.8f };
        var icy = new RoadConditions.RoadWeather { wetness = 0.8f, ice = 0.6f };
        Assert.AreEqual(HUDManager.RoadLamp.Off, HUDManager.RoadLampFor(dry, 0.2f, 40f));
        Assert.AreEqual(HUDManager.RoadLamp.Wet, HUDManager.RoadLampFor(wet, 0.2f, 40f));
        Assert.AreEqual(HUDManager.RoadLamp.Ice, HUDManager.RoadLampFor(icy, 0.2f, 40f));
        Assert.AreEqual(HUDManager.RoadLamp.Skid, HUDManager.RoadLampFor(wet, 1.4f, 40f));
        Assert.AreEqual(HUDManager.RoadLamp.Wet, HUDManager.RoadLampFor(wet, 1.4f, 1f), "wheelspin pulling away is not a skid");
    }

    // ── Traffic and spray ────────────────────────────────────────────────

    [Test]
    public void TrafficSlowsAndHangsBackOnSlipperyRoads()
    {
        var dry = new RoadConditions.RoadWeather();
        var wet = new RoadConditions.RoadWeather { wetness = 1f, standingWater = 0.7f };
        var icy = new RoadConditions.RoadWeather { ice = 1f };
        Assert.AreEqual(1f, TrafficWeather.SpeedFactor(dry));
        Assert.AreEqual(1f, TrafficWeather.GapFactor(dry));
        Assert.AreEqual(1f, TrafficWeather.BrakeFactor(dry));

        Assert.Less(TrafficWeather.SpeedFactor(wet), 0.9f);
        Assert.AreEqual(1.8f, TrafficWeather.GapFactor(wet), 1e-4f, "nearly double the gap in the wet");
        Assert.Less(TrafficWeather.BrakeFactor(wet), 1f);

        Assert.Less(TrafficWeather.SpeedFactor(icy), TrafficWeather.SpeedFactor(wet));
        Assert.Greater(TrafficWeather.GapFactor(icy), TrafficWeather.GapFactor(wet));
        Assert.Less(TrafficWeather.BrakeFactor(icy), TrafficWeather.BrakeFactor(wet));
    }

    [Test]
    public void SprayComesOffTheRoadNotTheSky()
    {
        Assert.AreEqual(0f, VehiclePolishEffects.SprayAmount(0f, 0f, 0f));
        Assert.Greater(VehiclePolishEffects.SprayAmount(1f, 0f, 0f), 0f, "a soaked road sprays after the rain stops");
        Assert.Greater(VehiclePolishEffects.SprayAmount(1f, 0.2f, 1f), VehiclePolishEffects.SprayAmount(1f, 0.2f, 0f), "a puddle throws up more");
        Assert.LessOrEqual(VehiclePolishEffects.SprayAmount(1f, 1f, 1f), 1f);
    }

    [Test]
    public void RainfallRateRanksTheWeather()
    {
        Assert.AreEqual(0f, RoadConditions.RainfallRate(WeatherState.Clear, 1f));
        Assert.AreEqual(0f, RoadConditions.RainfallRate(WeatherState.Snow, 1f), "snow does not ripple puddles");
        Assert.AreEqual(0f, RoadConditions.RainfallRate(WeatherState.Fog, 1f));
        float drizzle = RoadConditions.RainfallRate(WeatherState.Drizzle, 1f);
        float light = RoadConditions.RainfallRate(WeatherState.LightRain, 1f);
        float heavy = RoadConditions.RainfallRate(WeatherState.HeavyRain, 1f);
        float storm = RoadConditions.RainfallRate(WeatherState.Thunderstorm, 1f);
        Assert.Greater(drizzle, 0f);
        Assert.Greater(light, drizzle);
        Assert.Greater(heavy, light);
        Assert.GreaterOrEqual(storm, heavy);
        Assert.LessOrEqual(storm, 1f);
    }

    // ── Windscreen ───────────────────────────────────────────────────────

    const float Parked = -86f, Sweep = 98f, Inner = 0.13f, Outer = 1f;

    [Test]
    public void TheGlassCollectsMoreRainAtSpeed()
    {
        Assert.AreEqual(0f, WindscreenRain.ExposureRate(0f, 80f));
        Assert.AreEqual(0.5f, WindscreenRain.ExposureRate(0.5f, 0f), 1e-5f);
        Assert.AreEqual(1f, WindscreenRain.ExposureRate(0.5f, 60f, 60f), 1e-5f, "twice the rain at the doubling speed");
        Assert.AreEqual(0.5f, WindscreenRain.ExposureRate(0.5f, -20f), 1e-5f, "reversing does not catch more");
    }

    [Test]
    public void BladeAnglesMapToBinsAcrossTheArc()
    {
        Assert.AreEqual(0, WindscreenRain.BinFor(Parked, Parked, Sweep));
        Assert.AreEqual(WindscreenRain.Bins - 1, WindscreenRain.BinFor(Parked + Sweep, Parked, Sweep));
        Assert.AreEqual(WindscreenRain.Bins / 2, WindscreenRain.BinFor(Parked + Sweep * 0.5f + 0.01f, Parked, Sweep));
        Assert.AreEqual(-1, WindscreenRain.BinFor(Parked - 5f, Parked, Sweep));
        Assert.AreEqual(-1, WindscreenRain.BinFor(Parked + Sweep + 5f, Parked, Sweep));
    }

    [Test]
    public void ABladePassClearsWhatItCrossesAndNothingElse()
    {
        var bins = new float[WindscreenRain.Bins];
        WindscreenRain.MarkSwept(bins, Parked, Parked + Sweep * 0.5f, Parked, Sweep, 10f);
        for (int i = 0; i < bins.Length; i++)
        {
            if (i <= bins.Length / 2) Assert.AreEqual(10f, bins[i], $"bin {i} was swept");
            else Assert.AreEqual(0f, bins[i], $"bin {i} was not reached");
        }
        // Moving back the other way marks the same bins.
        WindscreenRain.MarkSwept(bins, Parked + Sweep * 0.5f, Parked, Parked, Sweep, 12f);
        Assert.AreEqual(12f, bins[0]);
        Assert.AreEqual(12f, bins[bins.Length / 2]);
        Assert.AreEqual(0f, bins[bins.Length - 1]);
    }

    [Test]
    public void WaterOnTheGlassFollowsTheBladeGeometry()
    {
        var pivots = new[] { Vector2.zero };
        var bins = new float[WindscreenRain.Bins];
        // The blade just swept to 20° past rest with the clock at 5; it is now 7.
        float bladeAngle = Parked + 20f;
        WindscreenRain.MarkSwept(bins, Parked, bladeAngle, Parked, Sweep, 5f);
        float exposure = 7f;

        // A spot along the arm as BusWipers points it: (−sin a, cos a).
        Vector2 Along(float angle, float r) => new Vector2(-Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * r;
        float wiped = WindscreenRain.RainSinceWiped(Along(Parked + 10f, 0.6f), pivots, Parked, Sweep, Inner, Outer, bins, exposure);
        Assert.AreEqual(2f, wiped, 1e-4f, "rain since the blade passed");

        float beyondReach = WindscreenRain.RainSinceWiped(Along(Parked + 10f, 1.3f), pivots, Parked, Sweep, Inner, Outer, bins, exposure);
        Assert.AreEqual(exposure, beyondReach, "past the blade tip nothing is wiped");
        float underHub = WindscreenRain.RainSinceWiped(Along(Parked + 10f, 0.05f), pivots, Parked, Sweep, Inner, Outer, bins, exposure);
        Assert.AreEqual(exposure, underHub, "the arm near the pivot has no rubber");
        float notYetReached = WindscreenRain.RainSinceWiped(Along(Parked + 60f, 0.6f), pivots, Parked, Sweep, Inner, Outer, bins, exposure);
        Assert.AreEqual(exposure, notYetReached);

        // A second arm reaching the same spot more recently wins.
        var twoArms = new[] { Vector2.zero, new Vector2(0.2f, 0f) };
        Assert.LessOrEqual(WindscreenRain.RainSinceWiped(Along(Parked + 10f, 0.6f), twoArms, Parked, Sweep, Inner, Outer, bins, exposure), wiped);
    }

    [Test]
    public void DropsBuildUpWithRainSinceTheLastWipe()
    {
        const float mist = WindscreenRain.MistCatchRate, drops = WindscreenRain.DropCatchRate;
        Assert.AreEqual(0f, WindscreenRain.Coverage(0f, mist));
        Assert.AreEqual(0f, WindscreenRain.Coverage(-1f, mist));
        Assert.Less(WindscreenRain.Coverage(1f, mist), WindscreenRain.Coverage(3f, mist));
        Assert.Less(WindscreenRain.Coverage(3f, drops), WindscreenRain.Coverage(3f, mist), "big drops gather more slowly");
        Assert.Greater(WindscreenRain.Coverage(40f, drops), 0.99f, "unwiped glass fills up");

        // Wipers on fast in a storm keep the glass mostly clear; a drizzle between
        // intermittent wipes leaves a light scatter.
        float stormRate = WindscreenRain.ExposureRate(RoadConditions.RainfallRate(WeatherState.Thunderstorm, 1f), 50f);
        float halfWipeSeconds = 0.5f / BusWipers.CyclesPerSecond(1f, 0.7f, 1.15f);
        Assert.Less(WindscreenRain.Coverage(stormRate * halfWipeSeconds, mist), 0.4f);
    }

    [Test]
    public void WindscreenShaderShipsInResources()
    {
        Shader shader = Resources.Load<Shader>(WindscreenRain.ShaderResource);
        Assert.IsNotNull(shader, "Resources/Shaders/RealBusWindscreenRain.shader");
        Assert.AreEqual(WindscreenRain.ShaderName, shader.name);
    }

    [TestCase(WindscreenRain.ShaderName)]
    [TestCase(WetReflections.ShaderName)]
    [TestCase("RealBus/Asphalt")]
    public void RainShadersCompile(string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        Assert.IsNotNull(shader, shaderName);
        // Compile now rather than on first draw, and list any errors.
        UnityEditor.ShaderUtil.CompilePass(new Material(shader), 0, true);
        var messages = UnityEditor.ShaderUtil.GetShaderMessages(shader);
        foreach (var message in messages)
            Assert.AreNotEqual(UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error, message.severity,
                $"{shaderName}: {message.message} (line {message.line})");
        Assert.IsFalse(UnityEditor.ShaderUtil.ShaderHasError(shader), shaderName);
    }

    [Test]
    public void RainTexturesShipAsDataNotColour()
    {
        foreach (string resource in new[] { RoadPuddles.MapResource, WindscreenRain.DropsResource, WindscreenRain.MistResource })
        {
            Texture2D texture = Resources.Load<Texture2D>(resource);
            Assert.IsNotNull(texture, resource + " (run tools/build_rain_textures.py)");
            string path = UnityEditor.AssetDatabase.GetAssetPath(texture);
            var importer = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(path);
            Assert.IsFalse(importer.sRGBTexture, resource + " holds normals and numbers, read linear");
            Assert.AreEqual(UnityEditor.TextureImporterCompression.Uncompressed, importer.textureCompression,
                resource + ": compression would smear one drop's number into the next");
            Assert.AreEqual(TextureWrapMode.Repeat, texture.wrapMode, resource + " tiles");
        }
        Assert.IsTrue(RoadPuddles.Map.isReadable, "the tyres read the puddle map");
    }

    // ── Splashes, spray and reflections ──────────────────────────────────

    [Test]
    public void SplashesFollowTheRainAndSprayFollowsTheRoad()
    {
        Assert.AreEqual(0f, RainSurfaceEffects.SplashesPerSecond(0f, 1400f));
        Assert.AreEqual(700f, RainSurfaceEffects.SplashesPerSecond(0.5f, 1400f), 1e-3f);

        Assert.AreEqual(0f, RainSurfaceEffects.SprayPerSecond(10f, 1f, 60f), "a crawling car throws no spray");
        Assert.AreEqual(0f, RainSurfaceEffects.SprayPerSecond(70f, 0f, 60f), "nor does a car on a dry road");
        Assert.Less(RainSurfaceEffects.SprayPerSecond(40f, 0.5f, 60f), RainSurfaceEffects.SprayPerSecond(80f, 0.5f, 60f));
        Assert.AreEqual(60f, RainSurfaceEffects.SprayPerSecond(-90f, 1f, 60f), 1e-3f, "reversing fast sprays too");

        Assert.AreEqual(0f, RainSurfaceEffects.PuddleDropletsPerSecond(50f, 0.1f, 220f), "the edge of a puddle throws nothing");
        Assert.AreEqual(0f, RainSurfaceEffects.PuddleDropletsPerSecond(5f, 1f, 220f), "walking pace through a puddle");
        Assert.AreEqual(220f, RainSurfaceEffects.PuddleDropletsPerSecond(60f, 1f, 220f), 1e-3f);
    }

    [Test]
    public void FractionalParticleCountsAverageOut()
    {
        Assert.AreEqual(0, RainSurfaceEffects.StochasticRound(0f, 0f));
        Assert.AreEqual(2, RainSurfaceEffects.StochasticRound(2.3f, 0.5f));
        Assert.AreEqual(3, RainSurfaceEffects.StochasticRound(2.3f, 0.1f));
        int total = 0;
        for (int i = 0; i < 1000; i++) total += RainSurfaceEffects.StochasticRound(0.25f, (i + 0.5f) / 1000f);
        Assert.AreEqual(250, total);
    }

    [Test]
    public void ALampReflectsWhereTheMirrorPutsIt()
    {
        // A 9 m street lamp seen from a 2.5 m cab 40 m away reflects about 31 m out from its foot.
        Assert.AreEqual(40f * 9f / 11.5f, WetReflections.MirrorDistance(9f, 2.5f, 40f), 1e-3f);
        // A tail lamp is low, so its streak lies close behind the car.
        Assert.Less(WetReflections.MirrorDistance(0.8f, 2.5f, 20f), 20f * 0.3f);
        Assert.Greater(WetReflections.MirrorDistance(9f, 1.2f, 20f), WetReflections.MirrorDistance(9f, 2.5f, 20f),
            "seen from lower down, the reflection lies further from the lamp, nearer the eye");

        Assert.IsFalse(WetReflections.RoadShowsReflections(new RoadConditions.RoadWeather()));
        Assert.IsTrue(WetReflections.RoadShowsReflections(new RoadConditions.RoadWeather { wetness = 0.5f }));
        Assert.IsFalse(WetReflections.RoadShowsReflections(new RoadConditions.RoadWeather { wetness = 0.5f, snowCover = 0.8f }),
            "snow hides the mirror");
    }

    [Test]
    public void BrakeLampsReflectBrighterThanTailLamps()
    {
        Assert.AreEqual(0f, TrafficVehicleLamps.ReflectionIntensity(0f, false), "no tail-lamp streak by day");
        Assert.Greater(TrafficVehicleLamps.ReflectionIntensity(1f, false), 0f);
        Assert.Greater(TrafficVehicleLamps.ReflectionIntensity(0f, true), TrafficVehicleLamps.ReflectionIntensity(1f, false),
            "braking lights the road even in daylight");
    }
}
