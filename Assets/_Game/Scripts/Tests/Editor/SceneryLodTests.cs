using NUnit.Framework;
using UnityEngine;

public class SceneryLodTests
{
    [Test]
    public void TinyStreetPropsLeaveTheDrawPassBeforeVegetation()
    {
        Assert.That(SceneryLodPolicy.PropRenderDistance(LiveCityCatalog.Kind.Bench),
            Is.EqualTo(SceneryLodPolicy.TinyPropRenderDistance));
        Assert.That(SceneryLodPolicy.PropRenderDistance(LiveCityCatalog.Kind.Billboard),
            Is.EqualTo(SceneryLodPolicy.TinyPropRenderDistance));
        Assert.That(SceneryLodPolicy.PropRenderDistance(LiveCityCatalog.Kind.Rock),
            Is.EqualTo(SceneryLodPolicy.TinyPropRenderDistance));
        Assert.That(SceneryLodPolicy.PropRenderDistance(LiveCityCatalog.Kind.Tree),
            Is.EqualTo(SceneryLodPolicy.VegetationRenderDistance));
        Assert.That(SceneryLodPolicy.PropRenderDistance(LiveCityCatalog.Kind.Pedestrian),
            Is.EqualTo(SceneryLodPolicy.PedestrianRenderDistance));
        Assert.That(SceneryLodPolicy.TinyPropRenderDistance, Is.LessThan(SceneryLodPolicy.VegetationRenderDistance),
            "a bench must not be drawn as far as a tree");
    }

    [Test]
    public void FarClipIsClampedIntoTheStreamedEnvelope()
    {
        Assert.That(SceneryLodPolicy.ClampFarClip(4000f), Is.EqualTo(SceneryLodPolicy.MaxFarClip));
        Assert.That(SceneryLodPolicy.ClampFarClip(0f), Is.EqualTo(SceneryLodPolicy.GameplayFarClip));
        Assert.That(SceneryLodPolicy.ClampFarClip(800f), Is.EqualTo(800f));
        Assert.That(SceneryLodPolicy.MaxFarClip, Is.EqualTo(SceneryLodPolicy.GameplayFarClip),
            "the clamp ceiling is the gameplay far plane, so no scene can widen it past the streamed city");
        Assert.That(SceneryLodPolicy.GameplayFarClip, Is.EqualTo(1000f),
            "clear haze is opaque by 950 m; a wider plane only draws the empty ring beyond it");
    }

    [Test]
    public void OnlyDetailedMeshesGetAThreeLevelGroup()
    {
        Assert.That(SceneryLodPolicy.NeedsLod(SceneryLodPolicy.BuildingLodTriangleThreshold - 1,
            SceneryLodPolicy.BuildingLodTriangleThreshold), Is.False);
        Assert.That(SceneryLodPolicy.NeedsLod(SceneryLodPolicy.BuildingLodTriangleThreshold,
            SceneryLodPolicy.BuildingLodTriangleThreshold), Is.True);
        Assert.That(SceneryLodPolicy.PropLodTriangleThreshold, Is.GreaterThan(0));
    }

    [Test]
    public void AttachOnlyCullsTheRealRenderers_NeverABox()
    {
        GameObject root = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            Object.DestroyImmediate(root.GetComponent<Collider>());
            var bounds = new Bounds(Vector3.zero, Vector3.one * 4f);

            Assert.That(SceneryLodBuilder.Attach(root, bounds,
                SceneryLodPolicy.BuildingLod1ScreenHeight,
                SceneryLodPolicy.BuildingLod2ScreenHeight, Color.grey), Is.True);

            var group = root.GetComponent<LODGroup>();
            Assert.That(group, Is.Not.Null);
            LOD[] lods = group.GetLODs();
            Assert.That(lods.Length, Is.EqualTo(1), "one level: the real model, culled when it is a speck");
            Assert.That(lods[0].renderers, Is.EquivalentTo(new Renderer[] { root.GetComponent<Renderer>() }));
            Assert.That(root.transform.childCount, Is.EqualTo(0), "no proxy objects are added");
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    static Mesh DetailedSphere(out Material material, out GameObject source)
    {
        // A sphere subdivided well past the simplifier's minimum, with UVs and two submeshes.
        source = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Mesh baseMesh = source.GetComponent<MeshFilter>().sharedMesh;
        var combine = new CombineInstance[16];
        for (int i = 0; i < combine.Length; i++)
            combine[i] = new CombineInstance { mesh = baseMesh, transform = Matrix4x4.Translate(new Vector3(i % 4 * 1.2f, i / 4 * 1.2f, 0f)) };
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.CombineMeshes(combine, true, true);
        int[] all = mesh.triangles;
        int half = all.Length / 6 * 3;
        mesh.subMeshCount = 2;
        var first = new int[half];
        var second = new int[all.Length - half];
        System.Array.Copy(all, 0, first, 0, half);
        System.Array.Copy(all, half, second, 0, second.Length);
        mesh.SetTriangles(first, 0);
        mesh.SetTriangles(second, 1);
        material = new Material(BuiltInShaders.Lit);
        return mesh;
    }

    [Test]
    public void SimplifierKeepsTheShapeSubmeshesAndUvsWithFewerTriangles()
    {
        Mesh mesh = DetailedSphere(out Material material, out GameObject source);
        try
        {
            int before = MeshSimplifier.TriangleCount(mesh);
            Mesh lod = MeshSimplifier.Simplify(mesh, .3f);
            Assert.That(lod, Is.Not.Null);
            int after = MeshSimplifier.TriangleCount(lod);
            Assert.That(after, Is.LessThan(before * .45f), "about a third of the triangles");
            Assert.That(after, Is.GreaterThan(before * .1f), "not collapsed to nothing");
            Assert.That(lod.subMeshCount, Is.EqualTo(2), "each material keeps its own submesh");
            Assert.That(lod.uv.Length, Is.EqualTo(lod.vertexCount), "texture coordinates survive");
            Assert.That(Vector3.Distance(lod.bounds.size, mesh.bounds.size), Is.LessThan(mesh.bounds.size.magnitude * .08f),
                "the silhouette stays the same size");
            Object.DestroyImmediate(lod);
        }
        finally
        {
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(material);
            Object.DestroyImmediate(source);
        }
    }

    [Test]
    public void BakedLevelsAreTheRealModelSimplified_WithItsOwnMaterials()
    {
        Mesh mesh = DetailedSphere(out Material material, out GameObject source);
        var root = new GameObject("Prop");
        try
        {
            var part = new GameObject("Body");
            part.transform.SetParent(root.transform, false);
            part.transform.localPosition = new Vector3(0f, 1f, 0f);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            part.AddComponent<MeshRenderer>().sharedMaterials = new[] { material, material };

            // What the importers' baker does: simplify the model's own meshes, then build the group.
            var levels = new[] { new[] { MeshSimplifier.Simplify(mesh, .35f) }, new[] { MeshSimplifier.Simplify(mesh, .1f) } };
            LODGroup group = SceneryLodBuilder.BuildLevels(root, new[] { part.GetComponent<MeshRenderer>() }, levels,
                new[] { .1f, .03f }, .006f);
            Assert.That(group, Is.Not.Null);
            LOD[] lods = group.GetLODs();
            Assert.That(lods.Length, Is.EqualTo(3));
            int previous = int.MaxValue;
            for (int i = 0; i < lods.Length; i++)
            {
                Assert.That(lods[i].renderers.Length, Is.EqualTo(1));
                var renderer = (MeshRenderer)lods[i].renderers[0];
                int triangles = MeshSimplifier.TriangleCount(renderer.GetComponent<MeshFilter>().sharedMesh);
                Assert.That(triangles, Is.LessThan(previous), $"LOD{i} has fewer triangles than the level before");
                previous = triangles;
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { material, material }), "the model's own materials at every level");
                Assert.That(renderer.transform.localPosition, Is.EqualTo(part.transform.localPosition), "levels line up with the model");
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh.name, Does.Not.Contain("Cube"));
            }
            Assert.That(lods[2].screenRelativeTransitionHeight, Is.EqualTo(.006f).Within(1e-5f), "culled as a speck");
        }
        finally
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(material);
            Object.DestroyImmediate(source);
        }
    }

    [Test]
    public void AttachLeavesAnArtistLodGroupAlone()
    {
        GameObject root = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            Object.DestroyImmediate(root.GetComponent<Collider>());
            var artist = root.AddComponent<LODGroup>();
            artist.SetLODs(new[] { new LOD(.5f, root.GetComponentsInChildren<Renderer>()) });

            Assert.That(SceneryLodBuilder.Attach(root, new Bounds(Vector3.zero, Vector3.one),
                SceneryLodPolicy.PropLod1ScreenHeight,
                SceneryLodPolicy.PropLod2ScreenHeight, Color.white), Is.False);
            Assert.That(root.GetComponentsInChildren<LODGroup>(true).Length, Is.EqualTo(1));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }
}
