using NUnit.Framework;
using UnityEngine;

public class StreetscapeTests
{
    // ── Verge cross-section ─────────────────────────────────────────────────

    [Test]
    public void Verges_WidenWithTheRoad()
    {
        Assert.That(StreetscapePolicy.VergeFor("primary"), Is.GreaterThanOrEqualTo(StreetscapePolicy.VergeFor("secondary")));
        Assert.That(StreetscapePolicy.VergeFor("secondary"), Is.GreaterThanOrEqualTo(StreetscapePolicy.VergeFor("tertiary")));
        Assert.That(StreetscapePolicy.VergeFor("tertiary"), Is.GreaterThan(StreetscapePolicy.VergeFor("residential")));
        Assert.That(StreetscapePolicy.VergeFor("residential"), Is.GreaterThan(StreetscapePolicy.VergeFor("living_street")));
    }

    [TestCase("primary")]
    [TestCase("secondary")]
    [TestCase("tertiary")]
    public void Arterials_HaveRoomForAStreetTreeInFrontOfTheBuildings(string road)
    {
        Assert.That(StreetscapePolicy.VergeFitsStreetTree(StreetscapePolicy.VergeFor(road)), Is.True);
    }

    [Test]
    public void SideStreets_HaveRoomForAParkedCarAndAFootwayBehindIt()
    {
        float verge = StreetscapePolicy.VergeFor("residential");
        float carBack = StreetscapePolicy.ParkingOffset + .95f;
        float footway = StreetscapePolicy.OuterFootwayOffset(verge);
        Assert.That(footway, Is.GreaterThan(carBack + .3f), "walkers pass behind a parked car, not through it");
        Assert.That(verge, Is.GreaterThan(footway + .3f), "the footway is in front of the wall");
        Assert.That(StreetscapePolicy.ParkingOffset - .95f, Is.GreaterThan(0f), "a parked car never hangs over a running lane");
    }

    [Test]
    public void InnerFootway_IsClearOfEveryKerbProp()
    {
        float walkerEdge = StreetscapePolicy.InnerFootwayOffset + .2f + .32f;
        // The smallest kerb prop the planting places: a 0.4 m radius at the canopy line.
        LiveCityStreamer.KerbPlacement(LiveCityCatalog.Kind.Plant, .4f, out float plantOffset, out _);
        Assert.That(plantOffset - .4f, Is.GreaterThanOrEqualTo(walkerEdge));
        LiveCityStreamer.KerbPlacement(LiveCityCatalog.Kind.Tree, 2.5f, out float treeOffset, out _);
        Assert.That(treeOffset - StreetscapePolicy.TreeTrunkWalkRadius, Is.GreaterThan(walkerEdge), "walkers pass in front of the trunks");
    }

    [Test]
    public void StreetTree_StandsOnTheTrunkLineWithItsCanopyOverTheFootway()
    {
        LiveCityStreamer.KerbPlacement(LiveCityCatalog.Kind.Tree, 2.8f, out float offset, out float wall);
        Assert.That(offset, Is.EqualTo(StreetscapePolicy.StreetTreeTrunkOffset));
        Assert.That(wall, Is.LessThanOrEqualTo(StreetscapePolicy.TreeTrunkClearance), "only the trunk keeps clear of the wall");
        Assert.That(offset + wall, Is.LessThanOrEqualTo(StreetscapePolicy.VergeFor("tertiary")),
            "a tree fits in front of a tertiary street's buildings");

        LiveCityStreamer.KerbPlacement(LiveCityCatalog.Kind.Bench, .5f, out float benchOffset, out float benchWall);
        Assert.That(benchOffset, Is.EqualTo(2.3f).Within(1e-4f), "other props keep their old kerb line");
        Assert.That(benchWall, Is.EqualTo(.5f));
        Assert.That(LiveCityStreamer.WalkRadiusFor(LiveCityCatalog.Kind.Tree, 3f), Is.EqualTo(StreetscapePolicy.TreeTrunkWalkRadius));
        Assert.That(LiveCityStreamer.WalkRadiusFor(LiveCityCatalog.Kind.Rock, 1f), Is.EqualTo(1f));
    }

    [Test]
    public void InfillVerge_IsNeverNarrowerThanTheOldKerbGap()
    {
        var fill = new GameObject("VergeTest").AddComponent<ProceduralBuildingFill>();
        try
        {
            foreach (var road in new[] { "primary", "secondary", "tertiary", "residential", "unclassified", "living_street" })
                Assert.That(StreetscapePolicy.VergeFor(road), Is.GreaterThanOrEqualTo(fill.kerbGap), road);
            Assert.That(fill.maxBuildings, Is.GreaterThanOrEqualTo(4000), "denser city");
            Assert.That(fill.loadRadius, Is.GreaterThanOrEqualTo(600f));
        }
        finally { Object.DestroyImmediate(fill.gameObject); }
    }

    // ── Parking ─────────────────────────────────────────────────────────────

    [Test]
    public void ParkedCars_FaceTheFlowOnTheirOwnSide()
    {
        Vector3 along = Vector3.forward;
        Assert.That(StreetscapePolicy.ParkedFacing(along, -1, true, 0), Is.EqualTo(along), "left kerb under left-hand traffic");
        Assert.That(StreetscapePolicy.ParkedFacing(along, 1, true, 0), Is.EqualTo(-along));
        Assert.That(StreetscapePolicy.ParkedFacing(along, 1, false, 0), Is.EqualTo(along), "right kerb under right-hand traffic");
        Assert.That(StreetscapePolicy.ParkedFacing(along, 1, true, -1), Is.EqualTo(-along), "a one-way street parks with the flow on both kerbs");
        Assert.That(StreetscapePolicy.ParkedFacing(along, -1, true, -1), Is.EqualTo(-along));
    }

    [Test]
    public void Parking_LinesSideStreetsAndKeepsArterialsClear()
    {
        Assert.That(StreetscapePolicy.ParkingStretchChance("primary"), Is.Zero);
        Assert.That(StreetscapePolicy.ParkingStretchChance("trunk"), Is.Zero);
        Assert.That(StreetscapePolicy.ParkingStretchChance("residential"), Is.GreaterThan(StreetscapePolicy.ParkingStretchChance("secondary")));

        int stretches = 0, occupied = 0;
        const int samples = 4000;
        for (uint seed = 1; seed <= samples; seed++)
        {
            if (StreetscapePolicy.IsParkingStretch(seed, "residential")) stretches++;
            if (StreetscapePolicy.SlotOccupied(seed)) occupied++;
            Assert.That(StreetscapePolicy.IsParkingStretch(seed, "residential"), Is.EqualTo(StreetscapePolicy.IsParkingStretch(seed, "residential")));
        }
        Assert.That(stretches / (float)samples, Is.EqualTo(.7f).Within(.05f));
        Assert.That(occupied / (float)samples, Is.EqualTo(StreetscapePolicy.ParkingSlotOccupancy).Within(.05f));
    }

    [Test]
    public void ParkingStretch_HoldsWholeCars()
    {
        float ratio = StreetscapePolicy.ParkingStretchLength / StreetscapePolicy.ParkingSlotLength;
        Assert.That(ratio, Is.EqualTo(Mathf.Round(ratio)).Within(1e-3f));
        Assert.That(StreetscapePolicy.ParkingSlotLength, Is.GreaterThan(4.6f), "a slot is longer than the longest parked car");
    }

    // ── Crowd ───────────────────────────────────────────────────────────────

    [Test]
    public void Crowd_IsBusiestAtRushHourAndNeverEmpty()
    {
        float night = StreetscapePolicy.CrowdActivity(180f, WeatherState.Clear);
        float midday = StreetscapePolicy.CrowdActivity(780f, WeatherState.Clear);
        float rush = StreetscapePolicy.CrowdActivity(1050f, WeatherState.Clear);
        Assert.That(night, Is.GreaterThanOrEqualTo(.15f), "a Nairobi street is never empty");
        Assert.That(midday, Is.GreaterThan(night));
        Assert.That(rush, Is.GreaterThan(midday));
        Assert.That(rush, Is.LessThanOrEqualTo(1f));
    }

    [Test]
    public void Rain_SendsPeopleIndoorsAndHurriesTheRest()
    {
        float dry = StreetscapePolicy.CrowdActivity(780f, WeatherState.Clear);
        Assert.That(StreetscapePolicy.CrowdActivity(780f, WeatherState.LightRain), Is.LessThan(dry));
        Assert.That(StreetscapePolicy.CrowdActivity(780f, WeatherState.Thunderstorm),
            Is.LessThan(StreetscapePolicy.CrowdActivity(780f, WeatherState.LightRain)));
        Assert.That(StreetscapePolicy.CrowdActivity(780f, WeatherState.Overcast), Is.EqualTo(dry));
        Assert.That(StreetscapePolicy.WalkSpeedFactor(WeatherState.HeavyRain), Is.GreaterThan(1f));
        Assert.That(StreetscapePolicy.WalkSpeedFactor(WeatherState.Clear), Is.EqualTo(1f));
    }

    [TestCase(420f, true)]
    [TestCase(990f, true)]
    [TestCase(720f, false)]
    [TestCase(1380f, false)]
    public void SchoolRun_IsMorningAndAfternoon(float minutes, bool expected)
    {
        Assert.That(StreetscapePolicy.IsSchoolRun(minutes), Is.EqualTo(expected));
    }

    [Test]
    public void PavementCrowd_IsLargerThanTheImportedWalkerCrowdOnAPhone()
    {
        int phone = CrowdPerformancePolicy.BudgetForQuality(2, true, CrowdPerformancePolicy.MaxPavementPeople);
        int oldPhone = CrowdPerformancePolicy.BudgetForQuality(2, true, CrowdPerformancePolicy.MaxAmbientWalkers);
        Assert.That(phone, Is.GreaterThanOrEqualTo(80));
        Assert.That(phone, Is.GreaterThan(oldPhone * 3));
    }

    [Test]
    public void DeviceBudget_KeepsMostOfTheStreetOnAPhone()
    {
        Assert.That(StreetscapePolicy.ForDevice(1000, false), Is.EqualTo(1000));
        Assert.That(StreetscapePolicy.ForDevice(1000, true), Is.EqualTo(800));
        Assert.That(StreetscapePolicy.ForDevice(0, true), Is.EqualTo(1));
        Assert.That(StreetscapePolicy.ForDevice(StreetscapePolicy.PlantingBudget, true), Is.GreaterThanOrEqualTo(4000),
            "a phone gets at least the planting it had before");
    }

    // ── Figures ─────────────────────────────────────────────────────────────

    [Test]
    public void Walk_CyclesLeftPassingRightPassing()
    {
        Assert.That(PavementFigureMeshes.PoseForSteps(0f), Is.EqualTo(PavementFigureMeshes.Pose.StrideLeft));
        Assert.That(PavementFigureMeshes.PoseForSteps(.5f), Is.EqualTo(PavementFigureMeshes.Pose.Passing));
        Assert.That(PavementFigureMeshes.PoseForSteps(1f), Is.EqualTo(PavementFigureMeshes.Pose.StrideRight));
        Assert.That(PavementFigureMeshes.PoseForSteps(1.5f), Is.EqualTo(PavementFigureMeshes.Pose.Passing));
        Assert.That(PavementFigureMeshes.PoseForSteps(2f), Is.EqualTo(PavementFigureMeshes.Pose.StrideLeft));
        Assert.That(PavementFigureMeshes.PoseForSteps(7.2f), Is.EqualTo(PavementFigureMeshes.PoseForSteps(1.2f)));
    }

    [Test]
    public void Outfits_AreDeterministicAndVaried()
    {
        var tops = new System.Collections.Generic.HashSet<int>();
        int skirts = 0;
        for (uint seed = 0; seed < 60; seed++)
        {
            var outfit = PavementFigureMeshes.OutfitFor(seed, false);
            Assert.That(PavementFigureMeshes.OutfitFor(seed, false).top, Is.EqualTo(outfit.top));
            Assert.That(outfit.uniform, Is.False);
            tops.Add(outfit.top);
            if (outfit.skirt) skirts++;
        }
        Assert.That(tops.Count, Is.GreaterThanOrEqualTo(8));
        Assert.That(skirts, Is.InRange(8, 35));

        var pupil = PavementFigureMeshes.OutfitFor(5, true);
        Assert.That(pupil.uniform, Is.True);
        Assert.That(pupil.backpack, Is.True);
    }

    [Test]
    public void Figure_IsAPersonSizedLowPolyMesh()
    {
        foreach (PavementFigureMeshes.Pose pose in System.Enum.GetValues(typeof(PavementFigureMeshes.Pose)))
        {
            var mesh = PavementFigureMeshes.Build(PavementFigureMeshes.OutfitFor(3, false), pose);
            try
            {
                Assert.That(mesh.bounds.max.y, Is.InRange(1.65f, 1.8f), "about 1.70 m tall");
                Assert.That(mesh.bounds.min.y, Is.InRange(-.05f, .02f), "feet on the ground");
                Assert.That(mesh.GetIndexCount(0) / 3, Is.LessThanOrEqualTo(200), "low-poly");
                Assert.That(mesh.bounds.size.x, Is.LessThan(.8f));
            }
            finally { Object.DestroyImmediate(mesh); }
        }
    }

    [Test]
    public void Palette_SwatchesSitInsideTheTexture()
    {
        var texture = PavementFigureMeshes.BuildPaletteTexture();
        try
        {
            for (int i = 0; i < PavementFigureMeshes.PaletteSize; i++)
            {
                Vector2 uv = PavementFigureMeshes.SwatchUv(i);
                Assert.That(uv.x, Is.InRange(0f, 1f));
                Assert.That(uv.y, Is.InRange(0f, 1f));
            }
            Assert.That(texture.filterMode, Is.EqualTo(FilterMode.Point), "no bleeding between swatches");
        }
        finally { Object.DestroyImmediate(texture); }
    }
}
