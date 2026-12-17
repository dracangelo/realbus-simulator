#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

/// <summary>
/// Creates Resources/CinematicLook.asset, the tuning for
/// <see cref="CinematicPostProcessing"/>, and points it at the post-processing
/// package's shaders. Because the asset sits in Resources, those shaders go into
/// every build with it. The asset is made automatically when it is missing; the
/// menu item repairs it, keeping any tuning already done.
/// </summary>
[InitializeOnLoad]
public static class CinematicLookBuilder
{
    public const string AssetPath = "Assets/_Game/Resources/CinematicLook.asset";
    const string ResourcesPath = "Packages/com.unity.postprocessing/PostProcessing/PostProcessResources.asset";

    static CinematicLookBuilder()
    {
        EditorApplication.delayCall += () =>
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode) return;
            var existing = AssetDatabase.LoadAssetAtPath<CinematicLookSettings>(AssetPath);
            if (existing == null || existing.resources == null) Build();
        };
    }

    [MenuItem("Tools/RealBus/Setup/Build Cinematic Look")]
    public static void Build()
    {
        var resources = AssetDatabase.LoadAssetAtPath<PostProcessResources>(ResourcesPath);
        if (resources == null)
            throw new System.InvalidOperationException(
                $"Post-processing resources not found at {ResourcesPath}. Is com.unity.postprocessing installed?");

        var settings = AssetDatabase.LoadAssetAtPath<CinematicLookSettings>(AssetPath);
        if (settings == null)
        {
            settings = ScriptableObject.CreateInstance<CinematicLookSettings>();
            settings.resources = resources;
            AssetDatabase.CreateAsset(settings, AssetPath);
            Debug.Log($"[CinematicLook] Created {AssetPath}");
        }
        else if (settings.resources != resources)
        {
            settings.resources = resources;
            EditorUtility.SetDirty(settings);
            Debug.Log($"[CinematicLook] Repointed {AssetPath} at the post-processing resources");
        }
        AssetDatabase.SaveAssets();
    }
}
#endif
