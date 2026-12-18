#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Bakes real levels of detail into a generated prefab before it is saved: the
/// model's own meshes simplified with <see cref="MeshSimplifier"/> (about a third
/// of the triangles at LOD1, a tenth at LOD2), drawn with the model's own
/// materials, then culled once the object is a speck. The simplified meshes are
/// saved as assets beside the prefab's other generated meshes so the prefab can
/// reference them.
///
/// This is what lets every junction carry the real traffic light and every
/// footprint carry a real building without the frame cost of full detail at range,
/// and without the grey boxes that used to stand in for distant models.
/// </summary>
public static class ImportedLodBaker
{
    public const float Lod1Quality = .35f;
    public const float Lod2Quality = .1f;
    /// <summary>A mesh this small is drawn as it is at every level.</summary>
    public const int MinTrianglesToSimplify = 300;

    /// <summary>
    /// Adds a three-level LODGroup to <paramref name="root"/> (a scene object about to
    /// be saved as a prefab). Returns the LODGroup, or null when the root already has
    /// one or nothing to draw. Pass a null <paramref name="meshFolder"/> to keep the
    /// simplified meshes in memory (tests).
    /// </summary>
    public static LODGroup Bake(GameObject root, string meshFolder, string stem,
        float lod1ScreenHeight, float lod2ScreenHeight, float cullScreenHeight)
    {
        if (root == null || root.GetComponentInChildren<LODGroup>(true) != null) return null;

        var detail = new List<MeshRenderer>();
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null) detail.Add(renderer);
        }
        // Skinned people and other non-mesh renderers are drawn at every level.
        var always = new List<Renderer>();
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            if (!(renderer is MeshRenderer)) always.Add(renderer);
        if (detail.Count == 0 && always.Count == 0) return null;

        if (meshFolder != null) EnsureFolder(meshFolder);
        var cache = new Dictionary<(Mesh, float), Mesh>();
        float[] qualities = { Lod1Quality, Lod2Quality };
        var levels = new Mesh[qualities.Length][];
        for (int level = 0; level < qualities.Length; level++)
        {
            levels[level] = new Mesh[detail.Count];
            for (int i = 0; i < detail.Count; i++)
            {
                Mesh source = detail[i].GetComponent<MeshFilter>().sharedMesh;
                if (MeshSimplifier.TriangleCount(source) < MinTrianglesToSimplify) continue;
                if (!cache.TryGetValue((source, qualities[level]), out Mesh simplified))
                {
                    simplified = MeshSimplifier.Simplify(source, qualities[level]);
                    if (simplified != null && meshFolder != null)
                        simplified = Save(simplified, meshFolder, $"{stem}_{Sanitise(source.name)}_{i}_LOD{level + 1}");
                    cache[(source, qualities[level])] = simplified;
                }
                levels[level][i] = simplified;
            }
        }

        return SceneryLodBuilder.BuildLevels(root, detail.ToArray(), levels,
            new[] { lod1ScreenHeight, lod2ScreenHeight }, cullScreenHeight, always.ToArray());
    }

    public enum Kind { Building, Prop, Vehicle }

    /// <summary>
    /// Bakes levels for a model about to be saved at <paramref name="prefabPath"/>; the
    /// simplified meshes go in a LodMeshes folder beside it.
    /// </summary>
    public static LODGroup BakeForPrefab(GameObject root, string prefabPath, Kind kind)
    {
        string folder = Path.GetDirectoryName(prefabPath).Replace('\\', '/') + "/LodMeshes";
        string stem = Path.GetFileNameWithoutExtension(prefabPath);
        switch (kind)
        {
            case Kind.Building:
                return Bake(root, folder, stem, SceneryLodPolicy.BakedBuildingLod1ScreenHeight,
                    SceneryLodPolicy.BakedBuildingLod2ScreenHeight, SceneryLodPolicy.BakedBuildingCullScreenHeight);
            case Kind.Vehicle:
                return Bake(root, folder, stem, SceneryLodPolicy.BakedVehicleLod1ScreenHeight,
                    SceneryLodPolicy.BakedVehicleLod2ScreenHeight, SceneryLodPolicy.BakedVehicleCullScreenHeight);
            default:
                return Bake(root, folder, stem, SceneryLodPolicy.BakedPropLod1ScreenHeight,
                    SceneryLodPolicy.BakedPropLod2ScreenHeight, SceneryLodPolicy.BakedPropCullScreenHeight);
        }
    }

    static Mesh Save(Mesh mesh, string folder, string name)
    {
        string path = $"{folder}/{name}.asset";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null)
        {
            // Overwrite in place so prefabs already pointing at the asset keep their reference.
            EditorUtility.CopySerialized(mesh, existing);
            Object.DestroyImmediate(mesh);
            EditorUtility.SetDirty(existing);
            return existing;
        }
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    static string Sanitise(string value)
    {
        var chars = (value ?? "mesh").ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (!char.IsLetterOrDigit(chars[i])) chars[i] = '_';
        string clean = new string(chars);
        return clean.Length > 40 ? clean.Substring(0, 40) : clean;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
#endif
