using UnityEngine;

/// <summary>
/// Horns for AI traffic. A handful of shared 3D sources are moved to whichever
/// car honks, so 120 pooled bodies do not each carry an AudioSource. A global
/// and a per-car cooldown keep the street believable rather than a wall of noise.
/// </summary>
public static class TrafficHorn
{
    const int SourceCount = 3;
    const float GlobalCooldownSeconds = 1.2f;
    public const float PerCarCooldownSeconds = 8f;

    static AudioSource[] sources;
    static AudioClip shortHorn, longHorn;
    static int next;
    static float lastHornAt = -999f;

    /// <summary>True if a horn could sound now (the global cooldown has passed).</summary>
    public static bool Ready => Time.time - lastHornAt >= GlobalCooldownSeconds;

    /// <summary>Plays a horn at <paramref name="position"/>. Long for an angry blast, short for a tap.</summary>
    public static bool TryHonk(Vector3 position, bool angry, int voiceSeed)
    {
        if (!Application.isPlaying || !Ready) return false;
        EnsureSources();
        var source = sources[next];
        next = (next + 1) % sources.Length;
        if (source == null) return false;

        source.transform.position = position;
        // Each car's horn is pitched slightly differently, like real cars.
        source.pitch = 0.88f + (Mathf.Abs(voiceSeed) % 97) / 97f * 0.26f;
        float volume = SettingsManager.EnsureExists().Current.effectsVolume;
        source.PlayOneShot(angry ? longHorn : shortHorn, 0.8f * volume);
        lastHornAt = Time.time;
        return true;
    }

    static void EnsureSources()
    {
        if (sources != null && sources[0] != null) return;
        if (shortHorn == null)
            shortHorn = SoundLibrary.GetOr(SoundLibrary.HornCarTap,
                ProceduralAudio.ToClip("Traffic horn (tap)", ProceduralAudio.CarHorn(0.22f, 415f, 523f, 0.9f), false));
        if (longHorn == null)
            longHorn = SoundLibrary.GetOr(SoundLibrary.HornCarBlast,
                ProceduralAudio.ToClip("Traffic horn (blast)", ProceduralAudio.CarHorn(0.9f, 415f, 523f, 0.9f), false));

        var root = new GameObject("TrafficHorns");
        Object.DontDestroyOnLoad(root);
        var profile = RealBusAudioManager.Instance != null ? RealBusAudioManager.Instance.productionProfile : null;
        sources = new AudioSource[SourceCount];
        for (int i = 0; i < SourceCount; i++)
        {
            var go = new GameObject("Horn " + i);
            go.transform.SetParent(root.transform, false);
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 6f;
            source.maxDistance = 140f;
            source.dopplerLevel = 0.3f;
            if (profile != null) source.outputAudioMixerGroup = profile.effectsGroup;
            sources[i] = source;
        }
    }
}
