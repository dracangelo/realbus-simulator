using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public class SoundLibraryTests
{
    static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

    [Test]
    public void EveryClipNameIsUnique()
    {
        Assert.AreEqual(SoundLibrary.All.Length, SoundLibrary.All.Distinct().Count());
        foreach (string far in SoundLibrary.ThunderFar)
            CollectionAssert.Contains(SoundLibrary.All, far);
    }

    [Test]
    public void LibraryMatchesWhatTheBuildScriptMakes()
    {
        string script = Path.Combine(ProjectRoot, "tools", "build_sounds.py");
        Assume.That(File.Exists(script), "tools/build_sounds.py is not in this checkout");
        var built = new HashSet<string>(Regex.Matches(File.ReadAllText(script), "save\\(\"([a-z0-9_]+)\"")
            .Cast<Match>().Select(m => m.Groups[1].Value));
        CollectionAssert.AreEquivalent(built, SoundLibrary.All);
    }

    [Test]
    public void EveryClipIsInResourcesAndLoads()
    {
        foreach (string name in SoundLibrary.All)
        {
            string path = "Assets/_Game/Resources/Sounds/" + name + ".ogg";
            Assert.IsTrue(File.Exists(Path.Combine(ProjectRoot, path)), path + " is missing");
            AudioClip clip = SoundLibrary.Get(name);
            Assert.IsNotNull(clip, name + " does not load from Resources");
            Assert.Greater(clip.length, 0.05f, name);
        }
    }

    [Test]
    public void MissingClipFallsBack()
    {
        AudioClip fallback = AudioClip.Create("fallback", 100, 1, 44100, false);
        try
        {
            Assert.IsNull(SoundLibrary.Get("no_such_sound"));
            Assert.AreSame(fallback, SoundLibrary.GetOr("no_such_sound", fallback));
            Assert.IsNull(SoundLibrary.Get(null));
        }
        finally { Object.DestroyImmediate(fallback); }
    }

    [Test]
    public void ShortClipsDecompressAndLongBedsStayCompressed()
    {
        var engine = (AudioImporter)AssetImporter.GetAtPath("Assets/_Game/Resources/Sounds/" + SoundLibrary.EngineLoad + ".ogg");
        var rain = (AudioImporter)AssetImporter.GetAtPath("Assets/_Game/Resources/Sounds/" + SoundLibrary.RainMedium + ".ogg");
        Assume.That(engine != null && rain != null, "sounds not imported");
        Assert.AreEqual(AudioClipLoadType.DecompressOnLoad, engine.defaultSampleSettings.loadType);
        Assert.AreEqual(AudioClipLoadType.CompressedInMemory, rain.defaultSampleSettings.loadType);
        Assert.AreEqual(AudioCompressionFormat.Vorbis, rain.defaultSampleSettings.compressionFormat);
    }

    [Test]
    public void EnginePitchFollowsRevsWithinLimits()
    {
        Assert.AreEqual(1f, SoundLibrary.EnginePitch(600f, SoundLibrary.EngineIdleRpm, 0.85f, 1.6f), 1e-5f);
        Assert.AreEqual(1.5f, SoundLibrary.EnginePitch(900f, SoundLibrary.EngineIdleRpm, 0.85f, 1.6f), 1e-5f);
        // A diesel idling at 400 rpm is held near the recording, not dropped to a growl.
        Assert.AreEqual(0.85f, SoundLibrary.EnginePitch(400f, SoundLibrary.EngineIdleRpm, 0.85f, 1.6f), 1e-5f);
        Assert.AreEqual(1.2f, SoundLibrary.EnginePitch(5000f, SoundLibrary.EngineLoadRpm, 0.5f, 1.2f), 1e-5f);
        Assert.AreEqual(1f, SoundLibrary.EnginePitch(1000f, 0f, 0.5f, 1.2f));
    }

    [Test]
    public void ClosestApproachOfAPassingVehicle()
    {
        // 40 m ahead in the next lane, closing at 20 m/s: alongside in 2 s, 3.5 m away.
        float t = SoundLibrary.TimeToClosest(new Vector3(3.5f, 0f, 40f), new Vector3(0f, 0f, -20f), out float miss);
        Assert.AreEqual(2f, t, 1e-4f);
        Assert.AreEqual(3.5f, miss, 1e-4f);

        // Already gone: moving away, so the time is negative and the miss is where it is now.
        t = SoundLibrary.TimeToClosest(new Vector3(0f, 0f, -10f), new Vector3(0f, 0f, -5f), out miss);
        Assert.Less(t, 0f);
        Assert.AreEqual(10f, miss, 1e-4f);

        // Height difference is ignored (a bridge, or the bus's tall body).
        SoundLibrary.TimeToClosest(new Vector3(0f, 6f, 20f), new Vector3(0f, 3f, -10f), out miss);
        Assert.AreEqual(0f, miss, 1e-4f);

        // Not moving relative to the bus: no approach.
        Assert.Less(SoundLibrary.TimeToClosest(new Vector3(5f, 0f, 5f), Vector3.zero, out _), 0f);
    }

    [Test]
    public void PassByPeakIsInsideTheClip()
    {
        AudioClip clip = SoundLibrary.Get(SoundLibrary.HeavyVehiclePass);
        Assume.That(clip != null, "pass-by clip not imported");
        Assert.Less(SoundLibrary.PassByPeakSeconds + 0.5f, clip.length);
        Assert.Greater(SoundLibrary.PassByPeakSeconds - 2.2f, 0f, "the latest start must still be inside the clip");
    }
}
