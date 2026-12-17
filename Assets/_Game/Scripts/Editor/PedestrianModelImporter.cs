#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

/// <summary>
/// Turns the downloads in <c>Assets/unity models/pedestrians</c> into what the
/// streets use: standing people for the bus stops, and the cobblestone paving
/// for the footways.
///
/// A person is only taken when it can stand at a stop as it is: upright (a T-pose
/// is as wide as it is tall), a believable adult or child height, and within a
/// triangle budget a phone can draw a handful of. Scans arrive with their texture
/// sets beside them but unbound, so the diffuse and normal maps are found by name
/// and bound to a Built-in material. Every model that is left out is listed with
/// the reason in the report, so a better download can replace it.
///
/// It owns <c>Assets/_Game/Resources/PedestriansGenerated</c> only; the sources
/// are never modified.
/// </summary>
public static class PedestrianModelImporter
{
    const string SourceRoot = "Assets/unity models/pedestrians";
    public const string Output = "Assets/_Game/Resources/PedestriansGenerated";
    const string MaterialFolder = Output + "/Materials";
    const string ReportPath = Output + "/PEDESTRIANS.md";
    /// <summary>Resources path of the footway paving material.</summary>
    public const string FootwayMaterialResource = "PedestriansGenerated/FootwayCobble";

    [MenuItem("Tools/RealBus/Setup/Build Pedestrians and Footway Paving")]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder(SourceRoot))
        {
            Debug.LogWarning($"[Pedestrians] No '{SourceRoot}' folder; nothing to build.");
            return;
        }
        EnsureFolder(Output);
        if (AssetDatabase.IsValidFolder(MaterialFolder)) AssetDatabase.DeleteAsset(MaterialFolder);
        AssetDatabase.CreateFolder(Output, "Materials");
        foreach (string old in AssetDatabase.FindAssets("t:Prefab", new[] { Output }))
            AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(old));

        var report = new StringBuilder("# Pedestrians and footway paving\n\n");
        report.AppendLine($"Built from `{SourceRoot}` by `Tools > RealBus > Setup > Build Pedestrians and Footway Paving` (also part of Build Everything).\n");
        report.AppendLine("## People\n");
        int built = 0;
        foreach (string path in Directory.GetFiles(SourceRoot, "*", SearchOption.AllDirectories)
                     .Where(p => p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                     .Select(p => p.Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal))
        {
            if (IsPaving(path)) continue;
            string result = BuildPerson(path, out bool ok);
            report.AppendLine($"- `{path}` — {result}");
            if (ok) built++;
        }

        report.AppendLine("\n## Footway paving\n");
        report.AppendLine("- " + BuildFootwayMaterial());
        File.WriteAllText(ReportPath, report.ToString());
        AssetDatabase.ImportAsset(ReportPath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Pedestrians] Built {built} standing people. See {ReportPath}.");
    }

    static bool IsPaving(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return name.Contains("cobble") || name.Contains("paving") || name.Contains("path") || name.Contains("tile");
    }

    static string BuildPerson(string path, out bool ok)
    {
        ok = false;
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (source == null) return "skipped: Unity could not load it.";

        var root = new GameObject(Path.GetFileNameWithoutExtension(path));
        try
        {
            GameObject visual = Object.Instantiate(source, root.transform);
            foreach (var c in visual.GetComponentsInChildren<Component>(true))
                if (c is Camera || c is Light || c is AudioSource || c is Collider || c is Rigidbody) Object.DestroyImmediate(c);
            foreach (var animator in visual.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(animator);

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return "skipped: no meshes.";
            Bounds bounds = BoundsOf(renderers);
            int triangles = CountTriangles(root);
            int skinned = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length;

            string reason = PedestrianModelRules.Rejection(bounds.size, triangles);
            if (reason != null) return $"left out: {reason} ({triangles:N0} triangles, {bounds.size.y:F2} m tall, {Mathf.Max(bounds.size.x, bounds.size.z):F2} m across{(skinned > 0 ? ", rigged" : "")}).";

            // Feet on the ground at the pivot, facing +Z as authored.
            visual.transform.position -= new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            BindMaterials(renderers, path);
            foreach (var renderer in renderers)
            {
                // Too small for a shadow worth its draw call; the shelter shades them.
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }

            string stem = Sanitise(root.name);
            PrefabUtility.SaveAsPrefabAsset(root, $"{Output}/{stem}.prefab");
            ok = true;
            return $"standing person `{stem}`, {triangles:N0} triangles, {bounds.size.y:F2} m tall.";
        }
        finally { Object.DestroyImmediate(root); }
    }

    /// <summary>Binds each slot to the download's own diffuse and normal maps, found by name beside the model.</summary>
    static void BindMaterials(Renderer[] renderers, string modelPath)
    {
        string folder = Path.GetDirectoryName(modelPath).Replace('\\', '/');
        string[] textures = AssetDatabase.FindAssets("t:Texture2D", new[] { folder })
            .Select(AssetDatabase.GUIDToAssetPath).ToArray();
        string diffuse = Pick(textures, "_diff", "diffuse", "albedo", "basecolor", "_col");
        string normal = Pick(textures, "_norm", "normal", "_nrm");
        if (normal != null) MarkNormalMap(normal);

        var made = new Dictionary<Material, Material>();
        int index = 0;
        string stem = Sanitise(Path.GetFileNameWithoutExtension(modelPath));
        foreach (var renderer in renderers)
        {
            Material[] slots = renderer.sharedMaterials;
            for (int i = 0; i < slots.Length; i++)
            {
                Material original = slots[i];
                if (original != null && made.TryGetValue(original, out Material cached)) { slots[i] = cached; continue; }
                var material = new Material(BuiltInShaders.Lit) { name = $"{stem}_{index++}", enableInstancing = true };
                Texture own = original != null && original.HasProperty("_MainTex") ? original.GetTexture("_MainTex") : null;
                Texture albedo = own != null ? own : diffuse != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(diffuse) : null;
                if (albedo != null) material.SetTexture("_MainTex", albedo);
                material.color = albedo != null ? Color.white : (original != null ? original.color : new Color(.6f, .6f, .62f));
                if (normal != null && material.HasProperty("_BumpMap"))
                {
                    material.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normal));
                    material.EnableKeyword("_NORMALMAP");
                }
                if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .18f);
                AssetDatabase.CreateAsset(material, AssetDatabase.GenerateUniqueAssetPath($"{MaterialFolder}/{material.name}.mat"));
                slots[i] = material;
                if (original != null) made[original] = material;
            }
            renderer.sharedMaterials = slots;
        }
    }

    static string BuildFootwayMaterial()
    {
        string diffuse = null, normal = null;
        foreach (string folder in AssetDatabase.GetSubFolders(SourceRoot).Prepend(SourceRoot))
        {
            string[] textures = AssetDatabase.FindAssets("t:Texture2D", new[] { folder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => IsPaving(p) || Path.GetFileName(Path.GetDirectoryName(p)).ToLowerInvariant().Contains("path"))
                .ToArray();
            diffuse = diffuse ?? Pick(textures, "diffuse", "albedo", "basecolor", "_diff");
            normal = normal ?? Pick(textures, "normal", "_norm", "_nrm");
        }
        if (diffuse == null) return "no cobblestone texture found; footways keep their current finish.";
        if (normal != null) MarkNormalMap(normal);

        var material = new Material(BuiltInShaders.Lit) { name = "FootwayCobble", enableInstancing = true };
        material.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(diffuse));
        // The footway mesh repeats its UVs every ~0.6 m of paving; this keeps a setts
        // stone about a hand wide, as on a real cobbled pavement.
        material.mainTextureScale = new Vector2(.5f, .5f);
        if (normal != null)
        {
            material.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normal));
            material.SetTextureScale("_BumpMap", material.mainTextureScale);
            material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_NORMALMAP");
        }
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .12f);
        string path = Output + "/FootwayCobble.mat";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(material, path);
        return $"`{path}` from `{diffuse}`{(normal != null ? $" with `{normal}`" : "")}.";
    }

    static string Pick(IEnumerable<string> paths, params string[] keys)
    {
        foreach (string key in keys)
            foreach (string path in paths)
                if (Path.GetFileNameWithoutExtension(path).ToLowerInvariant().Contains(key)) return path;
        return null;
    }

    static void MarkNormalMap(string path)
    {
        if (!(AssetImporter.GetAtPath(path) is TextureImporter importer) || importer.textureType == TextureImporterType.NormalMap) return;
        importer.textureType = TextureImporterType.NormalMap;
        importer.SaveAndReimport();
    }

    static Bounds BoundsOf(Renderer[] renderers)
    {
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }

    static int CountTriangles(GameObject root)
    {
        long total = 0;
        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
            if (filter.sharedMesh != null) for (int i = 0; i < filter.sharedMesh.subMeshCount; i++) total += filter.sharedMesh.GetIndexCount(i) / 3;
        foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (skin.sharedMesh != null) for (int i = 0; i < skin.sharedMesh.subMeshCount; i++) total += skin.sharedMesh.GetIndexCount(i) / 3;
        return (int)Mathf.Min(int.MaxValue, total);
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    static string Sanitise(string value)
    {
        var builder = new StringBuilder();
        foreach (char c in value) builder.Append(char.IsLetterOrDigit(c) ? c : '_');
        string result = builder.ToString().Trim('_');
        return string.IsNullOrEmpty(result) ? "Person" : result;
    }
}
#endif
