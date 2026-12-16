using UnityEngine;

public enum WiperMode { Auto, Off, Intermittent, Low, High }

/// <summary>
/// The wiper switch. Auto follows the rain sensor (the rain controller); the
/// manual settings hold a speed whatever the weather. <see cref="BusWipers"/>
/// moves the arms from this.
/// </summary>
public class WiperSystem : MonoBehaviour
{
    public WiperMode Mode { get; private set; } = WiperMode.Auto;

    public bool Requested => Mode == WiperMode.Auto ? RainController.WipersRequested : Mode != WiperMode.Off;
    public float Intensity => IntensityFor(Mode, RainController.WiperIntensity);

    /// <summary>Arm speed for a mode: intermittent sits below the pause threshold.</summary>
    public static float IntensityFor(WiperMode mode, float rainSensor) => mode switch
    {
        WiperMode.Auto => rainSensor,
        WiperMode.Intermittent => 0.2f,
        WiperMode.Low => 0.55f,
        WiperMode.High => 1f,
        _ => 0f,
    };

    public static string Label(WiperMode mode) => mode switch
    {
        WiperMode.Auto => "AUTO",
        WiperMode.Intermittent => "INT",
        WiperMode.Low => "LOW",
        WiperMode.High => "HIGH",
        _ => "OFF",
    };

    /// <summary>Auto, intermittent, low, high, off, and round again.</summary>
    public bool CycleMode()
    {
        Mode = Mode == WiperMode.Auto ? WiperMode.Intermittent
            : Mode == WiperMode.Intermittent ? WiperMode.Low
            : Mode == WiperMode.Low ? WiperMode.High
            : Mode == WiperMode.High ? WiperMode.Off
            : WiperMode.Auto;
        return true;
    }
}
