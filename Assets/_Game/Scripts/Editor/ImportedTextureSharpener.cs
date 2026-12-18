#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Reimports every imported-model texture whose settings are not yet the native
/// resolution ones <see cref="ImportedTextureResolution"/> applies on import (4096
/// Max Size, high-quality compression on PC and Android, mipmaps, anisotropic
/// trilinear filtering). Textures imported before that postprocessor existed keep
/// their old settings until something reimports them; this does it in one pass.
/// </summary>
public static class ImportedTextureSharpener
{
    static readonly string[] Roots =
    {
        "Assets/unity models",
        "Assets/_Game/Resources/BussimAssets",
    };

    [MenuItem("Tools/RealBus/Setup/Import Model Textures At Native Resolution")]
    public static void Sharpen()
    {
        var paths = new List<string>();
        foreach (string root in Roots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (string path in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string extension = Path.GetExtension(path).ToLowerInvariant();
                if (extension == ".png" || extension == ".jpg" || extension == ".jpeg" ||
                    extension == ".tga" || extension == ".psd" || extension == ".bmp" ||
                    extension == ".tif" || extension == ".tiff")
                    paths.Add(path.Replace('\\', '/'));
            }
        }

        int changed = 0, scanned = 0;
        try
        {
            for (int i = 0; i < paths.Count; i++)
            {
                if (EditorUtility.DisplayCancelableProgressBar("RealBus", "Importing textures at native resolution", i / (float)paths.Count))
                    break;
                var importer = AssetImporter.GetAtPath(paths[i]) as TextureImporter;
                if (importer == null) continue;
                scanned++;

                if (IsNative(importer)) continue;

                ImportedTextureResolution.Apply(importer);
                importer.SaveAndReimport();
                changed++;
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        AssetDatabase.Refresh();
        Debug.Log($"[ImportedTextures] Scanned {scanned} imported textures; reimported {changed} at native resolution (up to {ImportedTextureResolution.MaxSize}).");
    }

    static bool IsNative(TextureImporter importer)
    {
        if (importer.maxTextureSize != ImportedTextureResolution.MaxSize ||
            importer.textureCompression != TextureImporterCompression.CompressedHQ ||
            importer.crunchedCompression)
            return false;
        foreach (string platform in new[] { "Standalone", "Android" })
        {
            var settings = importer.GetPlatformTextureSettings(platform);
            if (!settings.overridden || settings.maxTextureSize != ImportedTextureResolution.MaxSize ||
                settings.textureCompression != TextureImporterCompression.CompressedHQ)
                return false;
        }
        return true;
    }
}
#endif
