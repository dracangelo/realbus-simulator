using UnityEngine;

/// <summary>
/// Rain and thunder, synthesised: the project ships no audio files.
///
/// <see cref="ProceduralAudio"/> builds its loops from a few dozen snapped
/// sinusoids, which suits an engine but turns rain into a chorus of whistles.
/// Rain and thunder are true noise here: filtered random streams, made to loop
/// by cross-fading the tail of the buffer into its head.
///
///  • Rain: a hiss band (water hitting everything at once) plus individual drop
///    ticks on near surfaces, more and louder ticks the heavier it rains.
///  • Thunder: a crack for a close strike, then rumble: brown noise shaped by a
///    few rolling peaks (the sound arriving from different parts of a kilometres-
///    long channel) and a long tail. Distance takes the high end away first, so
///    a far storm is a low grumble and a near one tears.
///
/// Deterministic per seed, so the tests can check the buffers.
/// </summary>
public static class WeatherAudio
{
    public const int SampleRate = ProceduralAudio.SampleRate;

    /// <summary>A looping rain bed, 0 drizzle .. 1 downpour.</summary>
    public static float[] RainLoop(float seconds, float heaviness, int seed)
    {
        heaviness = Mathf.Clamp01(heaviness);
        int length = Mathf.Max(SampleRate / 4, Mathf.RoundToInt(seconds * SampleRate));
        int fade = Mathf.Min(length / 4, SampleRate / 2);
        float[] raw = new float[length + fade];
        uint state = Seed(seed);

        // Hiss: white noise, high-passed so it is not a roar, low-passed lower for
        // light rain (soft patter) than for a downpour (bright wash).
        float hp = OnePole(Mathf.Lerp(500f, 300f, heaviness));
        float lp = OnePole(Mathf.Lerp(3200f, 7000f, heaviness));
        float hpState = 0f, lpState = 0f, previous = 0f;
        float tickRate = Mathf.Lerp(18f, 90f, heaviness) / SampleRate;   // drops per sample
        float tick = 0f, tickDecay = 0f;
        for (int i = 0; i < raw.Length; i++)
        {
            float white = Next(ref state) * 2f - 1f;
            lpState += lp * (white - lpState);
            float high = lpState - previous + hpState * (1f - hp);
            previous = lpState;
            hpState = high;
            float hiss = high * Mathf.Lerp(0.45f, 0.8f, heaviness);

            // A drop landing near: a short bright click.
            if (Next(ref state) < tickRate)
            {
                tick = (Next(ref state) * 0.7f + 0.3f) * Mathf.Lerp(0.9f, 0.6f, heaviness);
                tickDecay = Mathf.Exp(-1f / (SampleRate * Mathf.Lerp(0.004f, 0.012f, Next(ref state))));
            }
            float click = tick * (Next(ref state) * 2f - 1f);
            tick *= tickDecay;

            raw[i] = hiss + click;
        }

        float[] data = LoopCrossfade(raw, length, fade);
        Normalize(data, Mathf.Lerp(0.5f, 0.75f, heaviness));
        return data;
    }

    /// <summary>
    /// One thunderclap heard from <paramref name="distanceKm"/>. A strike within
    /// about a kilometre opens with a crack; further away it is rumble only and
    /// darker.
    /// </summary>
    public static float[] Thunder(float distanceKm, int seed, float seconds = 0f)
    {
        float km = Mathf.Clamp(distanceKm, 0.1f, 15f);
        if (seconds <= 0f) seconds = Mathf.Lerp(3.5f, 8f, Mathf.InverseLerp(0.3f, 8f, km));
        int length = Mathf.RoundToInt(seconds * SampleRate);
        float[] data = new float[length];
        uint state = Seed(seed);

        // Rumble: brown noise (integrated white), darker with distance.
        float lp = OnePole(Mathf.Lerp(900f, 140f, Mathf.InverseLerp(0.3f, 8f, km)));
        float brown = 0f, rumble = 0f;
        // Rolling peaks: sound from nearer and further parts of the channel.
        int peaks = 3 + (int)(Next(ref state) * 4f);
        var peakTime = new float[peaks];
        var peakSize = new float[peaks];
        var peakWidth = new float[peaks];
        for (int p = 0; p < peaks; p++)
        {
            peakTime[p] = Mathf.Lerp(0.05f, seconds * 0.55f, Next(ref state)) * (p == 0 ? 0.2f : 1f);
            peakSize[p] = p == 0 ? 1f : Mathf.Lerp(0.35f, 0.9f, Next(ref state));
            peakWidth[p] = Mathf.Lerp(0.25f, 0.8f, Next(ref state));
        }

        float crackLevel = Mathf.Clamp01(1.2f - km);   // only close strikes crack
        float crackHp = OnePole(1800f), crackState = 0f, crackPrev = 0f;
        for (int i = 0; i < length; i++)
        {
            float t = i / (float)SampleRate;
            float white = Next(ref state) * 2f - 1f;
            brown = brown * 0.995f + white * 0.08f;
            rumble += lp * (brown - rumble);

            float envelope = 0f;
            for (int p = 0; p < peaks; p++)
            {
                float d = (t - peakTime[p]) / peakWidth[p];
                envelope += peakSize[p] * (d < 0f ? Mathf.Exp(-d * d * 8f) : Mathf.Exp(-d * 1.6f));
            }
            envelope *= Mathf.Clamp01((seconds - t) / 0.6f);   // fade the tail to silence
            float sample = rumble * envelope;

            if (crackLevel > 0f && t < 0.35f)
            {
                float high = white - crackPrev + crackState * (1f - crackHp);
                crackPrev = white;
                crackState = high;
                sample += high * crackLevel * Mathf.Exp(-t * 14f) * (1f - Mathf.Exp(-t * 400f)) * 0.9f;
            }
            data[i] = sample;
        }

        Normalize(data, Mathf.Lerp(0.95f, 0.6f, Mathf.InverseLerp(0.3f, 8f, km)));
        return data;
    }

    /// <summary>
    /// Seconds before the thunder of a strike <paramref name="distanceKm"/> away
    /// arrives: sound covers a kilometre in about three seconds.
    /// </summary>
    public static float ThunderDelaySeconds(float distanceKm) => Mathf.Max(0f, distanceKm) * 1000f / 343f;

    // ── Helpers ──────────────────────────────────────────────────────────

    /// <summary>
    /// Folds <paramref name="fade"/> samples past the loop's end back over its start,
    /// so the end runs into the beginning without a click.
    /// </summary>
    static float[] LoopCrossfade(float[] raw, int length, int fade)
    {
        var data = new float[length];
        System.Array.Copy(raw, data, length);
        for (int i = 0; i < fade; i++)
        {
            float w = (i + 0.5f) / fade;   // 0 → tail, 1 → head
            float tail = raw[length + i];
            // Equal-power, as the two noise streams are unrelated.
            data[i] = data[i] * Mathf.Sin(w * Mathf.PI * 0.5f) + tail * Mathf.Cos(w * Mathf.PI * 0.5f);
        }
        return data;
    }

    static float OnePole(float cutoffHz) => 1f - Mathf.Exp(-2f * Mathf.PI * cutoffHz / SampleRate);

    static void Normalize(float[] data, float peak)
    {
        float max = 0f;
        for (int i = 0; i < data.Length; i++) max = Mathf.Max(max, Mathf.Abs(data[i]));
        if (max < 1e-6f) return;
        float scale = peak / max;
        for (int i = 0; i < data.Length; i++) data[i] *= scale;
    }

    static uint Seed(int seed) => (uint)(seed * 747796405 + 2891336453u) | 1u;

    /// <summary>xorshift32, 0..1.</summary>
    static float Next(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0xFFFFFF) / 16777216f;
    }
}
