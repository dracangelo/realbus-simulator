using UnityEngine;

/// <summary>
/// The saloon air conditioning. On a hot day a full bus gets stuffy: without the
/// A/C, passengers' mood sinks; with it, it recovers. Running it costs fuel.
/// </summary>
public class ClimateSystem : MonoBehaviour
{
    public const float HotFromC = 26f;
    public const float SwelteringC = 34f;
    /// <summary>Extra fuel while the compressor runs.</summary>
    public const float FuelLoadFactor = 1.06f;
    const float HintCooldownSeconds = 120f;

    public bool On { get; private set; }

    BusController bus;
    FuelSystem fuel;
    AudioSource fan;
    float nextHintAt;

    BusController Bus => bus != null ? bus : bus = GetComponent<BusController>();

    public bool Toggle()
    {
        On = !On;
        if (fuel == null) fuel = GetComponent<FuelSystem>();
        if (fuel != null) fuel.auxiliaryLoadFactor = On ? FuelLoadFactor : 1f;
        if (!On) nextHintAt = Time.time + HintCooldownSeconds;
        return true;
    }

    /// <summary>
    /// Change in each passenger's satisfaction per second: nothing below 26 °C,
    /// then a slide that grows to 34 °C without the A/C, or a recovery with it.
    /// </summary>
    public static float ComfortDriftPerSecond(float temperatureC, bool airConOn)
    {
        float heat = Mathf.InverseLerp(HotFromC, SwelteringC, temperatureC);
        if (heat <= 0f) return 0f;
        return airConOn ? 0.0015f * heat : -0.003f * heat;
    }

    void Update()
    {
        var weather = WeatherSystem.Instance;
        var passengers = PassengerManager.Instance;
        if (weather == null || passengers == null || Bus == null) { UpdateFan(); return; }

        float drift = ComfortDriftPerSecond(weather.temperature, On);
        if (drift != 0f && passengers.currentPassengers > 0)
            passengers.ApplyCabinComfort(drift * Time.deltaTime);

        if (!On && drift < 0f && passengers.currentPassengers >= 6 && Time.time >= nextHintAt)
        {
            nextHintAt = Time.time + HintCooldownSeconds;
            SubtitleManager.EnsureExists().Show("Passenger", $"It's {weather.temperature:0}° and roasting back here. Can we have the A/C?", 4f);
        }
        UpdateFan();
    }

    void UpdateFan()
    {
        bool cab = MobileCameraController.Instance != null &&
                   (MobileCameraController.Instance.CurrentPreset == BusCameraPreset.Cockpit || MobileCameraController.Instance.CurrentPreset == BusCameraPreset.DoorView);
        float target = On ? (cab ? 0.18f : 0.05f) : 0f;
        if (fan == null)
        {
            if (target <= 0f) return;
            fan = gameObject.AddComponent<AudioSource>();
            fan.clip = ControlSounds.FanLoop;
            fan.loop = true;
            fan.spatialBlend = 0f;
            fan.volume = 0f;
            fan.Play();
        }
        fan.volume = Mathf.MoveTowards(fan.volume, target, Time.deltaTime * 0.3f);
    }
}
