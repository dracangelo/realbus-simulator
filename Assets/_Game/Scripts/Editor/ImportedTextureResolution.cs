#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// Keeps every texture from the imported model packs at the resolution its author
/// shipped. Unity imports a texture with a 2048 Max Size unless told otherwise, so
/// a 4K facade, bus livery or car paint scan was silently halved, and some packs
/// carry Android overrides that halve it again on the phone.
///
/// Max Size only ever shrinks a texture, so setting it to 4096 keeps each map at
/// its native size, and only maps larger than 4096 (which phones cannot sample) are
/// reduced. Compression is the high-quality variant (BC7 on PC, ASTC on Android)
/// and never crunched, so detail is not traded for download size. The same applies
/// on every platform: any smaller per-platform override is replaced.
///
/// The pass also turns on mipmaps for ordinary textures and gives them anisotropic,
/// trilinear filtering so walls and roads seen at a grazing angle stay sharp.
/// </summary>
public class ImportedTextureResolution : AssetPostprocessor
{
    public const int MaxSize = 4096;

    static readonly string[] Roots =
    {
        "Assets/unity models/",
        "Assets/_Game/Resources/BussimAssets/",
    };

    static readonly string[] Platforms = { "Standalone", "Android" };

    public override uint GetVersion() => 1;

    public static bool Covers(string path)
    {
        foreach (string root in Roots)
            if (path.StartsWith(root)) return true;
        return false;
    }

    void OnPreprocessTexture()
    {
        if (!Covers(assetPath)) return;
        Apply((TextureImporter)assetImporter);
    }

    /// <summary>Native-resolution settings, for importers that configure a texture themselves.</summary>
    public static void Apply(TextureImporter importer)
    {
        importer.maxTextureSize = MaxSize;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.crunchedCompression = false;
        // Sprites and UI images are drawn 1:1; mipmaps would only soften them.
        if (importer.textureType == TextureImporterType.Default || importer.textureType == TextureImporterType.NormalMap)
        {
            importer.mipmapEnabled = true;
            if (importer.anisoLevel < 4) importer.anisoLevel = 4;
            if (importer.filterMode == FilterMode.Point) importer.filterMode = FilterMode.Trilinear;
        }

        foreach (string platform in Platforms)
        {
            var settings = importer.GetPlatformTextureSettings(platform);
            settings.overridden = true;
            settings.maxTextureSize = MaxSize;
            settings.format = TextureImporterFormat.Automatic;
            settings.textureCompression = TextureImporterCompression.CompressedHQ;
            settings.crunchedCompression = false;
            importer.SetPlatformTextureSettings(settings);
        }
    }
}
#endif
