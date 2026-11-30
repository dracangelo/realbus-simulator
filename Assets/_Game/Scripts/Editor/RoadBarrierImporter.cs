#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Builds the runtime concrete material for the imported median barrier.
///
/// <c>Resources/BussimAssets/road_fbarrier1.fbx</c> is a bare copy of the pack's
/// FBX: its material is Autodesk Interactive and its embedded texture paths are
/// absolute Windows paths, so Unity resolves no albedo and the barrier renders as
/// flat grey. The pack's concrete maps live beside the original FBX, outside the
/// Resources tree, so they cannot be loaded at runtime by name. This bakes one
/// Standard material from those maps into Resources for the road builder.
/// </summary>
public static class RoadBarrierImporter
{
    const string SourceFolder = "Assets/unity models/road-barrier";
    const string BaseColorPath = SourceFolder + "/concrete barrier_barrier_BaseColor.png";
    const string NormalPath = SourceFolder + "/concrete barrier_barrier_Normal.png";
    const string OutputFolder = "Assets/_Game/Resources/BarriersGenerated";
    const string MaterialPath = OutputFolder + "/ConcreteBarrier.mat";

    [InitializeOnLoadMethod]
    static void QueueMaterialBuild()
    {
        EditorApplication.delayCall += () =>
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                EnsureMaterial();
        };
    }

    [MenuItem("Tools/RealBus/Setup/Build Road Barrier Material")]
    public static void EnsureMaterial()
    {
        if (!File.Exists(BaseColorPath))
        {
            Debug.LogWarning($"[RoadBarrier] Missing concrete base-colour map at {BaseColorPath}.");
            return;
        }

        EnsureFolder(OutputFolder);
        EnsureNormalMap(NormalPath);

        var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(BaseColorPath);
        var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath);

        var existing = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        bool needsBuild = existing == null || existing.shader == null ||
                          existing.shader.name != "Standard" || existing.mainTexture == null;
        if (!needsBuild)
        {
            // A replaced pack texture must reach the material without a manual rebuild.
            if (existing.GetTexture("_MainTex") != albedo || existing.GetTexture("_BumpMap") != normal)
            {
                needsBuild = true;
            }
        }
        if (!needsBuild) return;

        Material material = existing != null ? existing : new Material(BuiltInShaders.Lit);
        material.name = "ConcreteBarrier";
        material.shader = BuiltInShaders.Lit;
        material.mainTexture = albedo;
        if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .18f);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
        if (normal != null)
        {
            material.SetTexture("_BumpMap", normal);
            material.EnableKeyword("_NORMALMAP");
        }
        material.enableInstancing = true;

        if (existing == null)
            AssetDatabase.CreateAsset(material, MaterialPath);
        else
        {
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
        }
        Debug.Log($"[RoadBarrier] Concrete material ready at {MaterialPath}.");
    }

    static void EnsureNormalMap(string path)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null || importer.textureType == TextureImporterType.NormalMap) return;
        importer.textureType = TextureImporterType.NormalMap;
        importer.SaveAndReimport();
    }

    static void EnsureFolder(string folder)
    {
        folder = folder.Replace('\\', '/');
        if (AssetDatabase.IsValidFolder(folder)) return;
        string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
        if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }
}
#endif
