#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// Import rules for the sky panoramas in <c>Resources/SkyHdri</c>.
///
/// A panorama is stretched around the whole sky, so the default 2048 cap would
/// leave a 4K sky at a quarter of its pixels. It wraps around the horizon but not
/// over the poles, so U repeats and V clamps; a repeating V would bleed the nadir
/// into the zenith.
/// </summary>
public class SkyHdriTextureImport : AssetPostprocessor
{
    const string Folder = "Assets/_Game/Resources/SkyHdri/";

    void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith(Folder)) return;
        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Default;
        importer.textureShape = TextureImporterShape.Texture2D;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.wrapModeU = TextureWrapMode.Repeat;
        importer.wrapModeV = TextureWrapMode.Clamp;
        importer.mipmapEnabled = true;
        importer.filterMode = FilterMode.Trilinear;
        importer.anisoLevel = 2;
        importer.maxTextureSize = 4096;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.isReadable = false;
    }
}
#endif
