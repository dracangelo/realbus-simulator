using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Level-of-detail for streamed buildings and street props.
///
/// The far levels are the real model with fewer triangles, baked by the importers
/// from the model itself (<c>ImportedLodBaker</c>, using <see cref="MeshSimplifier"/>),
/// so a building keeps its own shape, materials and textures to the horizon. A
/// model that arrives with a LODGroup (baked, or the artist's own) is left alone.
///
/// Anything else only gets distance culling here: the real renderers stay as they
/// are and are dropped once the object is too small on screen to matter. Nothing
/// is ever replaced by a box.
/// </summary>
public static class SceneryLodBuilder
{
    /// <summary>
    /// Adds distance culling to <paramref name="root"/> when it has no LODGroup yet:
    /// one level holding its real renderers, culled below
    /// <paramref name="lod2ScreenHeight"/>. Returns true when a group was added.
    /// <paramref name="lod1ScreenHeight"/>, <paramref name="tint"/> and
    /// <paramref name="castShadows"/> are kept for callers written for the old box
    /// proxies and no longer change anything.
    /// </summary>
    public static bool Attach(GameObject root, Bounds localBounds, float lod1ScreenHeight,
        float lod2ScreenHeight, Color tint, bool castShadows = true)
    {
        if (root == null)
            return false;
        if (root.GetComponentInChildren<LODGroup>(true) != null)
            return false;
        if (localBounds.size.sqrMagnitude <= .0001f)
            return false;

        Renderer[] detail = root.GetComponentsInChildren<Renderer>(true);
        if (detail.Length == 0)
            return false;

        var group = root.AddComponent<LODGroup>();
        group.SetLODs(new[] { new LOD(Mathf.Clamp(lod2ScreenHeight, .002f, .49f), detail) });
        group.RecalculateBounds();
        group.fadeMode = LODFadeMode.None;
        return true;
    }

    /// <summary>
    /// Builds a LODGroup from already simplified copies of the model:
    /// <paramref name="levels"/>[n] holds, for each real renderer, the mesh to draw at
    /// level n+1 (null keeps the real mesh at that level). Copies are siblings of the
    /// renderer they stand for, so their transforms match exactly, and they share its
    /// materials. The last level is culled below <paramref name="cullScreenHeight"/>.
    /// </summary>
    public static LODGroup BuildLevels(GameObject root, MeshRenderer[] detail, Mesh[][] levels,
        float[] screenHeights, float cullScreenHeight, Renderer[] alwaysDrawn = null)
    {
        if (root == null || detail == null || levels == null || screenHeights == null) return null;
        var lods = new LOD[levels.Length + 1];
        var level0 = new System.Collections.Generic.List<Renderer>(detail);
        if (alwaysDrawn != null) level0.AddRange(alwaysDrawn);
        lods[0] = new LOD(screenHeights[0], level0.ToArray());

        for (int level = 0; level < levels.Length; level++)
        {
            var renderers = new System.Collections.Generic.List<Renderer>();
            if (alwaysDrawn != null) renderers.AddRange(alwaysDrawn);
            for (int i = 0; i < detail.Length; i++)
            {
                MeshRenderer source = detail[i];
                Mesh mesh = levels[level][i];
                if (mesh == null) { renderers.Add(source); continue; }
                var copy = new GameObject($"{source.gameObject.name}_LOD{level + 1}");
                copy.layer = source.gameObject.layer;
                copy.transform.SetParent(source.transform.parent, false);
                copy.transform.localPosition = source.transform.localPosition;
                copy.transform.localRotation = source.transform.localRotation;
                copy.transform.localScale = source.transform.localScale;
                copy.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = copy.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = source.sharedMaterials;
                // The far levels are small on screen: no shadow pass, no probes.
                renderer.shadowCastingMode = level == 0 ? source.shadowCastingMode : ShadowCastingMode.Off;
                renderer.receiveShadows = source.receiveShadows;
                renderer.lightProbeUsage = level == 0 ? source.lightProbeUsage : LightProbeUsage.Off;
                renderer.reflectionProbeUsage = level == 0 ? source.reflectionProbeUsage : ReflectionProbeUsage.Off;
                renderers.Add(renderer);
            }
            float height = level + 1 < screenHeights.Length ? screenHeights[level + 1] : cullScreenHeight;
            lods[level + 1] = new LOD(height, renderers.ToArray());
        }
        // LODGroup needs strictly falling heights, ending at the cull height.
        lods[lods.Length - 1].screenRelativeTransitionHeight = Mathf.Min(lods[lods.Length - 1].screenRelativeTransitionHeight, cullScreenHeight);
        for (int i = lods.Length - 2; i >= 0; i--)
            lods[i].screenRelativeTransitionHeight = Mathf.Max(lods[i].screenRelativeTransitionHeight, lods[i + 1].screenRelativeTransitionHeight + .001f);

        var group = root.GetComponent<LODGroup>();
        if (group == null) group = root.AddComponent<LODGroup>();
        group.SetLODs(lods);
        group.RecalculateBounds();
        group.fadeMode = LODFadeMode.None;
        return group;
    }

    /// <summary>Triangle count of a generated mesh, without allocating an index array.</summary>
    public static int TriangleCount(Mesh mesh)
    {
        if (mesh == null)
            return 0;
        int total = 0;
        for (int i = 0; i < mesh.subMeshCount; i++)
            total += (int)mesh.GetIndexCount(i) / 3;
        return total;
    }

}
