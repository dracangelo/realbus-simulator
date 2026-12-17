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
///
/// Also the rain textures in <c>Resources/Rain</c> (built by
/// tools/build_rain_textures.py). They carry data, not colour: normals, drop
/// cover and per-drop numbers are read linear and uncompressed, since block
/// compression would smear one drop's number into the next. The puddle map is
/// read on the CPU by the tyre model too, so it stays readable. (One
/// postprocessor for both: adding a new postprocessor type makes Unity reimport
/// every texture in the project.)
/// </summary>
public class SkyHdriTextureImport : AssetPostprocessor
{
    const string Folder = "Assets/_Game/Resources/SkyHdri/";
    const string RainFolder = "Assets/_Game/Resources/Rain/";

    void OnPreprocessTexture()
    {
        if (assetPath.StartsWith(RainFolder))
        {
            PreprocessRain((TextureImporter)assetImporter, System.IO.Path.GetFileNameWithoutExtension(assetPath));
            return;
        }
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

    static void PreprocessRain(TextureImporter importer, string name)
    {
        bool puddles = name == "RoadPuddleMap";
        importer.textureType = puddles ? TextureImporterType.SingleChannel : TextureImporterType.Default;
        if (puddles)
        {
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.singleChannelComponent = TextureImporterSingleChannelComponent.Red;
            importer.SetTextureSettings(settings);
        }
        importer.textureShape = TextureImporterShape.Texture2D;
        importer.sRGBTexture = false;
        importer.alphaSource = puddles ? TextureImporterAlphaSource.None : TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = false;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.wrapMode = TextureWrapMode.Repeat;
        importer.mipmapEnabled = true;
        importer.filterMode = FilterMode.Bilinear;
        importer.anisoLevel = puddles ? 4 : 1;
        importer.maxTextureSize = 1024;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.isReadable = puddles;
    }
}
#endif
