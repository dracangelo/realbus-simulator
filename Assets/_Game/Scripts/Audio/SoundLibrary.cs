using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The recorded sounds in Resources/Sounds, built from the downloads in
/// "Assets/unity models/sounds" by tools/build_sounds.py. Every caller asks for
/// a clip by name and falls back to its synthesised sound when the clip is not
/// there, so a project without the recordings still has audio.
/// </summary>
public static class SoundLibrary
{
    public const string Folder = "Sounds/";

    public const string EngineIdle = "engine_idle";
    public const string EngineLoad = "engine_load";
    public const string EngineStart = "engine_start";
    public const string EngineStop = "engine_stop";
    public const string AirBrake = "air_brake";
    public const string DoorOpen = "door_open";
    public const string DoorClose = "door_close";
    public const string DoorHydraulic = "door_hydraulic";
    public const string IndicatorTick = "indicator_tick";
    public const string IndicatorTock = "indicator_tock";
    public const string ReverseBeeper = "reverse_beeper";
    public const string HornBus = "horn_bus";
    public const string HornCarTap = "horn_car_tap";
    public const string HornCarBlast = "horn_car_blast";
    public const string CabinPassengers = "cabin_passengers";
    public const string StationAmbience = "station_ambience";
    public const string HeavyVehiclePass = "heavy_vehicle_pass";
    public const string CityTraffic = "city_traffic";
    public const string StreetPeople = "street_people";
    public const string NightInsects = "night_insects";
    public const string DogBark = "dog_bark";
    public const string PassengerSneeze = "passenger_sneeze";
    public const string RainLight = "rain_light";
    public const string RainMedium = "rain_medium";
    public const string RainHeavy = "rain_heavy";
    public const string ThunderNear = "thunder_near";
    public static readonly string[] ThunderFar = { "thunder_far_1", "thunder_far_2", "thunder_far_3" };

    /// <summary>Every clip the game loads. Kept in step with tools/build_sounds.py by a test.</summary>
    public static readonly string[] All =
    {
        EngineIdle, EngineLoad, EngineStart, EngineStop, AirBrake, DoorOpen, DoorClose, DoorHydraulic,
        IndicatorTick, IndicatorTock, ReverseBeeper, HornBus, HornCarTap, HornCarBlast, CabinPassengers,
        StationAmbience, HeavyVehiclePass, CityTraffic, StreetPeople, NightInsects, DogBark, PassengerSneeze,
        RainLight, RainMedium, RainHeavy, ThunderNear, "thunder_far_1", "thunder_far_2", "thunder_far_3"
    };

    /// <summary>Engine speed the idle loop was recorded at: a steady 30 Hz firing, 600 rpm.</summary>
    public const float EngineIdleRpm = 600f;
    /// <summary>Engine speed the load loop is held at by the build script (110 Hz firing).</summary>
    public const float EngineLoadRpm = 2200f;
    /// <summary>Seconds into the pass-by clip at which the vehicle is alongside.</summary>
    public const float PassByPeakSeconds = 4.2f;

    static readonly Dictionary<string, AudioClip> cache = new Dictionary<string, AudioClip>();

    /// <summary>The recorded clip, or null when it is not in the build.</summary>
    public static AudioClip Get(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (cache.TryGetValue(name, out AudioClip clip)) return clip;
        clip = Resources.Load<AudioClip>(Folder + name);
        cache[name] = clip;
        return clip;
    }

    /// <summary>The recorded clip, or <paramref name="fallback"/> when it is missing.</summary>
    public static AudioClip GetOr(string name, AudioClip fallback)
    {
        AudioClip clip = Get(name);
        return clip != null ? clip : fallback;
    }

    /// <summary>
    /// Playback pitch for an engine loop recorded at <paramref name="clipRpm"/>.
    /// Engine sound scales with speed as a whole, so the pitch is the ratio of the
    /// two, kept inside what resampling still sounds like an engine.
    /// </summary>
    public static float EnginePitch(float rpm, float clipRpm, float min, float max)
    {
        if (clipRpm <= 0f) return 1f;
        return Mathf.Clamp(Mathf.Max(0f, rpm) / clipRpm, min, max);
    }

    /// <summary>
    /// Seconds until another vehicle is closest to the bus, from its position and
    /// velocity relative to the bus, with the distance it will pass at. Negative
    /// when it is already moving away.
    /// </summary>
    public static float TimeToClosest(Vector3 relativePosition, Vector3 relativeVelocity, out float missDistance)
    {
        relativePosition.y = 0f;
        relativeVelocity.y = 0f;
        float speedSq = relativeVelocity.sqrMagnitude;
        if (speedSq < 0.01f)
        {
            missDistance = relativePosition.magnitude;
            return -1f;
        }
        float t = -Vector3.Dot(relativePosition, relativeVelocity) / speedSq;
        missDistance = (relativePosition + relativeVelocity * Mathf.Max(0f, t)).magnitude;
        return t;
    }
}
