#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Import rules for the recorded sounds in <c>Resources/Sounds</c>, built by
/// tools/build_sounds.py. They are Vorbis on every platform. Short clips (engine
/// loops, doors, horns, relay clicks) are decompressed when loaded, because they
/// play often and the engine loops are re-pitched every frame. The long beds
/// (rain, street, passengers, thunder) stay compressed in memory, which keeps a
/// minute of rain at about a megabyte instead of ten.
/// </summary>
public class SoundImportSettings : AssetPostprocessor
{
    const string Folder = "Assets/_Game/Resources/Sounds/";

    /// <summary>Clips larger than this on disk (about ten seconds of Vorbis) stay compressed in memory.</summary>
    public const long DecompressBelowBytes = 200 * 1024;

    void OnPreprocessAudio()
    {
        if (!assetPath.StartsWith(Folder)) return;
        var importer = (AudioImporter)assetImporter;
        long bytes = File.Exists(assetPath) ? new FileInfo(assetPath).Length : 0;
        importer.loadInBackground = false;
        importer.defaultSampleSettings = Settings(bytes);
    }

    public static AudioImporterSampleSettings Settings(long bytesOnDisk)
    {
        return new AudioImporterSampleSettings
        {
            loadType = bytesOnDisk < DecompressBelowBytes
                ? AudioClipLoadType.DecompressOnLoad
                : AudioClipLoadType.CompressedInMemory,
            compressionFormat = AudioCompressionFormat.Vorbis,
            quality = 0.6f,
            sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate,
            preloadAudioData = true,
        };
    }
}
#endif
