using UnityEngine;

/// <summary>
/// What the peak hours do to the street, beyond putting more cars on it (the
/// pool's daily curve already does that): traffic crawls, queues are slow to
/// get moving, and traffic police take over the busiest signals with long
/// phases. Everything reads the same clock volume, so the jam builds and eases
/// with the morning and evening peaks rather than switching on.
/// </summary>
public static class RushHour
{
    /// <summary>Volume above which the street is congested (midday sits at about 0.58).</summary>
    public const float CongestedFromVolume = 0.62f;
    /// <summary>Volume above which traffic police come out to the busiest junctions.</summary>
    public const float PoliceFromVolume = 0.8f;
    /// <summary>Cruise at the height of the peak, as a fraction of a driver's free-flow speed.</summary>
    public const float PeakSpeedFactor = 0.62f;
    /// <summary>How much longer a queue takes to move off at the peak.</summary>
    public const float PeakLaunchScale = 1.6f;
    /// <summary>Green phases a traffic officer holds, as a multiple of the signal's own.</summary>
    public const float PoliceGreenScale = 2.5f;

    static float cachedVolume = -1f;
    static int cachedFrame = -1;

    /// <summary>Traffic volume for the current world clock, 0 (dead of night) to 1 (peak). Cached per frame.</summary>
    public static float Volume
    {
        get
        {
            if (cachedFrame == Time.frameCount && cachedVolume >= 0f) return cachedVolume;
            cachedFrame = Time.frameCount;
            cachedVolume = RealismRules.DailyTrafficVolume(TimeOfDaySystem.WorldMinutes());
            return cachedVolume;
        }
    }

    /// <summary>0 off-peak, rising to 1 at the height of the peak.</summary>
    public static float Congestion(float volume)
        => Mathf.Clamp01((volume - CongestedFromVolume) / (1f - CongestedFromVolume));

    /// <summary>Free-flow speed scale: 1 off-peak, down to <see cref="PeakSpeedFactor"/> in the worst of it.</summary>
    public static float SpeedFactor(float volume)
        => Mathf.Lerp(1f, PeakSpeedFactor, Congestion(volume));

    /// <summary>Scale on a driver's reaction when the car ahead moves off.</summary>
    public static float LaunchReactionScale(float volume)
        => Mathf.Lerp(1f, PeakLaunchScale, Congestion(volume));

    public static bool PoliceOnDuty(float volume) => volume >= PoliceFromVolume;

    /// <summary>
    /// Whether a junction is one the police man at the peak. Not every signal gets
    /// an officer: about one in three, chosen by position so the same junctions are
    /// manned every day and the player learns which ones they are.
    /// </summary>
    public static bool IsPoliceJunction(Vector3 junctionCentre, int signalCount)
    {
        if (signalCount < 3) return false;
        int x = Mathf.RoundToInt(junctionCentre.x / 7f), z = Mathf.RoundToInt(junctionCentre.z / 7f);
        unchecked
        {
            int hash = x * 73856093 ^ z * 19349663;
            return Mathf.Abs(hash % 3) == 0;
        }
    }
}
