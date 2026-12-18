#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// Import rules for <c>Resources/RoadSurfaces</c> (built by
/// <c>tools/build_road_surface_textures.py</c> from the road packs).
///
/// The asphalt shader decodes normals as plain RGB, so normal maps import as
/// ordinary linear textures rather than Unity normal maps (whose DXT5nm swizzle
/// the shader does not undo). Albedo carries smoothness in alpha, so it is not
/// treated as transparency. Everything repeats: the shader tiles in road space.
/// </summary>
public class RoadSurfaceTextureImport : AssetPostprocessor
{
    const string Folder = "Assets/_Game/Resources/RoadSurfaces/";

    void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith(Folder)) return;
        var importer = (TextureImporter)assetImporter;
        bool normal = assetPath.EndsWith("_Normal.png");
        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = !normal;
        importer.alphaSource = normal ? TextureImporterAlphaSource.None : TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = false;
        importer.wrapMode = TextureWrapMode.Repeat;
        importer.mipmapEnabled = true;
        importer.anisoLevel = 8;
        importer.filterMode = FilterMode.Trilinear;
        // Native size (the generator writes each surface at its source resolution).
        importer.maxTextureSize = ImportedTextureResolution.MaxSize;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.crunchedCompression = false;
        importer.isReadable = false;
    }
}
#endif
