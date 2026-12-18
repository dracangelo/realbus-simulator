using NUnit.Framework;
using UnityEngine;

public class LiveCityTests
{
    [Test]
    public void RoadQueries_DeduplicateLongSegments()
    {
        var index = new RoadSurfaceIndex();
        index.Add(Vector3.zero, Vector3.forward * 400, 8, 1);
        int count = 0;
        foreach (var segment in index.Around(Vector3.forward * 200, 180)) count++;
        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void FootprintClearance_RejectsInsideAndEdgeButAllowsSidewalk()
    {
        var polygon = new[] { new Vector3(0, 0, 0), new Vector3(10, 0, 0), new Vector3(10, 0, 10), new Vector3(0, 0, 10) };
        Assert.That(LiveCityStreamer.OverlapsPolygon(new Vector3(5, 0, 5), 1, polygon), Is.True);
        Assert.That(LiveCityStreamer.OverlapsPolygon(new Vector3(10.5f, 0, 5), 1, polygon), Is.True);
        Assert.That(LiveCityStreamer.OverlapsPolygon(new Vector3(12, 0, 5), 1, polygon), Is.False);
    }

    [Test]
    public void Placement_DeterministicAndDoesNotConsumeGameplayRandom()
    {
        var before = Random.state;
        uint first = LiveCityStreamer.PlacementSeed(42, new Vector3(25, 0, 12), -1);
        Assert.That(LiveCityStreamer.PlacementSeed(42, new Vector3(25, 0, 12), -1), Is.EqualTo(first));
        Assert.That(LiveCityStreamer.PlacementSeed(42, new Vector3(25, 0, 12), 1), Is.Not.EqualTo(first));
        Assert.That(Random.state, Is.EqualTo(before));
    }

    [Test]
    public void MappedFootprintFrame_UsesLongestEdgeAndMeasuresLot()
    {
        Vector3 center = new Vector3(5f, .2f, 7f);
        Vector3 along = new Vector3(.866f, 0f, .5f);
        Vector3 across = new Vector3(-.5f, 0f, .866f);
        var footprint = new System.Collections.Generic.List<Vector3>
        {
            center - along * 10f - across * 5f,
            center + along * 10f - across * 5f,
            center + along * 10f + across * 5f,
            center - along * 10f + across * 5f
        };

        Assert.That(OSMBuildingMeshBuilder.TryFootprintFrame(footprint, out var frameCenter, out _, out _, out float width, out float depth), Is.True);
        Assert.That(width, Is.EqualTo(20f).Within(.05f));
        Assert.That(depth, Is.EqualTo(10f).Within(.05f));
        Assert.That(frameCenter.x, Is.EqualTo(center.x).Within(.05f));
        Assert.That(frameCenter.z, Is.EqualTo(center.z).Within(.05f));
        Assert.That(frameCenter.y, Is.EqualTo(center.y).Within(.01f));
    }

    static BuildingCatalog.Entry Model(string name, Vector3 size) => new BuildingCatalog.Entry
    {
        prefab = new GameObject(name), sourceName = name, bounds = new Bounds(new Vector3(0f, size.y * .5f, 0f), size),
    };

    [Test]
    public void EveryFootprintGetsTheClosestFittingModel()
    {
        var house = Model("house", new Vector3(10f, 8f, 9f));
        var shop = Model("shop", new Vector3(16f, 12f, 14f));
        var tower = Model("tower", new Vector3(22f, 70f, 22f));
        var entries = new[] { house, shop, tower };
        try
        {
            // A two-storey lot gets the house, a tall mapped building the tower.
            var fits = ImportedBuildingFit.Rank(entries, 11f, 10f, 8f, 0u);
            Assert.That(fits[0].index, Is.EqualTo(0), "the house fits a house-sized lot best");
            fits = ImportedBuildingFit.Rank(entries, 24f, 22f, 65f, 1u);
            Assert.That(fits[0].index, Is.EqualTo(2), "the tower fits a tall mapped building best");

            // Proportions stay believable: uniform scale within 0.6-1.6, stretch at most 20%.
            ImportedBuildingFit.Cost(house.bounds, 40f, 40f, 8f, out Vector3 big);
            Assert.That(big.y, Is.LessThanOrEqualTo(house.bounds.size.y * ImportedBuildingFit.MaxScale * ImportedBuildingFit.MaxHeightStretch + .001f));
            Assert.That(big.x / big.y, Is.LessThanOrEqualTo(ImportedBuildingFit.MaxStretch * ImportedBuildingFit.MaxHeightStretch + .001f),
                "an oversized lot does not turn a house into a warehouse");

            // Even an awkward footprint gets a model; only a garden-shed footprint is left empty.
            Assert.That(ImportedBuildingFit.Rank(entries, 6f, 4f, 30f, 9u).Count, Is.EqualTo(3));
            Assert.That(ImportedBuildingFit.Rank(entries, 3f, 3f, 3f, 9u), Is.Empty);
        }
        finally
        {
            foreach (var entry in entries) Object.DestroyImmediate(entry.prefab);
        }
    }

    [Test]
    public void GeneratedBuildingCatalog_ContainsTexturedNormalizedPrefabs()
    {
        var catalog = Resources.Load<BuildingCatalog>("BuildingCatalog");
        Assert.That(catalog, Is.Not.Null, "Run Tools > RealBus > Setup > Build Building Models before these integration tests.");
        Assert.That(catalog.entries.Length, Is.GreaterThanOrEqualTo(8));
        foreach (var entry in catalog.entries)
        {
            Assert.That(entry.prefab, Is.Not.Null);
            Assert.That(entry.triangles, Is.InRange(300, 500000));
            Assert.That(entry.bounds.min.y, Is.EqualTo(0).Within(.02f));
            Assert.That(entry.bounds.center.x, Is.EqualTo(0).Within(.05f));
            Assert.That(entry.bounds.center.z, Is.EqualTo(0).Within(.05f));
            Assert.That(entry.prefab.GetComponentsInChildren<Camera>(true), Is.Empty);
            Assert.That(entry.prefab.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            Assert.That(entry.prefab.GetComponent<BoxCollider>(), Is.Not.Null, entry.sourceName);
            bool textured = false;
            foreach (var renderer in entry.prefab.GetComponentsInChildren<Renderer>(true))
                foreach (var material in renderer.sharedMaterials)
                {
                    Assert.That(material, Is.Not.Null, entry.sourceName);
                    if (material.mainTexture != null) textured = true;
                }
            Assert.That(textured, Is.True, entry.sourceName);
        }
    }

    [Test]
    public void GeneratedCatalog_ContainsRealNormalizedBuildSafeModels()
    {
        var catalog = Resources.Load<LiveCityCatalog>("LiveCityCatalog");
        Assert.That(catalog, Is.Not.Null, "Run Build Live City Models before these integration tests.");
        Assert.That(catalog.entries.Length, Is.GreaterThan(3));
        bool trees = false, signs = false, benches = false;
        foreach (var entry in catalog.entries)
        {
            Assert.That(entry.prefab, Is.Not.Null);
            Assert.That(entry.triangles, Is.InRange(1, entry.kind == LiveCityCatalog.Kind.Pedestrian ? 100000 : 65000));
            Assert.That(entry.bounds.min.y, Is.EqualTo(0).Within(.01));
            Assert.That(entry.prefab.GetComponentsInChildren<Camera>(true), Is.Empty);
            Assert.That(entry.prefab.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(entry.prefab.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            foreach (var renderer in entry.prefab.GetComponentsInChildren<Renderer>(true))
                foreach (var material in renderer.sharedMaterials) Assert.That(material, Is.Not.Null);
            trees |= entry.kind == LiveCityCatalog.Kind.Tree;
            signs |= entry.kind == LiveCityCatalog.Kind.Billboard;
            benches |= entry.kind == LiveCityCatalog.Kind.Bench;
        }
        Assert.That(trees && signs && benches, Is.True);
    }
}
