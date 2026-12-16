using System;
using UnityEngine;

/// <summary>Every control a driver can operate, from the HUD, the dashboard or the keyboard.</summary>
public enum BusControl
{
    Horn,
    IndicatorLeft,
    IndicatorRight,
    Hazard,
    Doors,
    InteriorLights,
    Kneel,
    ParkingBrake,
    Retarder,
    Wipers,
    AirCon,
    TicketMachine,
}

/// <summary>Which input layer operated a control.</summary>
public enum ControlSource { Hud, Dashboard, Keyboard }

/// <summary>
/// The one place bus controls are operated. HUD buttons, dashboard switches and
/// keys all call <see cref="Activate"/>, which runs the owning system
/// (<see cref="DoorSystem"/>, <see cref="LightSystem"/>, <see cref="WiperSystem"/>,
/// <see cref="BrakeSystem"/>, <see cref="ClimateSystem"/>, <see cref="TicketMachine"/>)
/// and plays the switch sound. Every surface then reads the same state back
/// through <see cref="IsLit"/> and <see cref="StateLabel"/>, so a lamp on the HUD
/// and a lamp on the dashboard can never disagree.
/// </summary>
[DisallowMultipleComponent]
public class BusControls : MonoBehaviour
{
    public BusController bus;
    public DoorSystem Doors { get; private set; }
    public LightSystem Lights { get; private set; }
    public WiperSystem Wipers { get; private set; }
    public BrakeSystem Brakes { get; private set; }
    public ClimateSystem Climate { get; private set; }
    public TicketMachine Tickets { get; private set; }

    /// <summary>Raised after every operation: the control, who operated it, and whether anything changed.</summary>
    public event Action<BusControl, ControlSource, bool> Used;

    AudioSource cabinAudio;
    static AudioClip clickClip, refusedClip;

    public static BusControls For(BusController bus)
    {
        if (bus == null) return null;
        var controls = bus.GetComponent<BusControls>();
        if (controls == null) controls = bus.gameObject.AddComponent<BusControls>();
        controls.EnsureSystems();
        return controls;
    }

    /// <summary>The player's bus controls, when there is a bus.</summary>
    public static BusControls Player
    {
        get
        {
            var bus = MissionManager.Instance != null && MissionManager.Instance.busController != null
                ? MissionManager.Instance.busController
                : FindAnyObjectByType<BusController>();
            return For(bus);
        }
    }

    void Awake() => EnsureSystems();

    void EnsureSystems()
    {
        if (bus == null) bus = GetComponent<BusController>();
        if (Doors != null) return;
        Doors = GetOrAdd<DoorSystem>();
        Lights = GetOrAdd<LightSystem>();
        Wipers = GetOrAdd<WiperSystem>();
        Brakes = GetOrAdd<BrakeSystem>();
        Climate = GetOrAdd<ClimateSystem>();
        Tickets = GetOrAdd<TicketMachine>();
    }

    T GetOrAdd<T>() where T : Component
    {
        var component = GetComponent<T>();
        return component != null ? component : gameObject.AddComponent<T>();
    }

    /// <summary>Operates a control. Returns whether its state changed (a refused request returns false).</summary>
    public bool Activate(BusControl control, ControlSource source)
    {
        EnsureSystems();
        bool changed = control switch
        {
            BusControl.Horn => Sound(),
            BusControl.IndicatorLeft => Lights.ToggleIndicator(-1),
            BusControl.IndicatorRight => Lights.ToggleIndicator(1),
            BusControl.Hazard => Lights.ToggleHazard(),
            BusControl.Doors => Doors.Toggle(),
            BusControl.InteriorLights => Lights.CycleInterior(),
            BusControl.Kneel => Doors.ToggleKneel(),
            BusControl.ParkingBrake => Brakes.ToggleParkingBrake(),
            BusControl.Retarder => source == ControlSource.Dashboard ? Brakes.StepRetarder() : Brakes.ToggleRetarder(),
            BusControl.Wipers => Wipers.CycleMode(),
            BusControl.AirCon => Climate.Toggle(),
            BusControl.TicketMachine => Tickets.PrintWaybill(),
            _ => false,
        };
        PlayClick(changed);
        Used?.Invoke(control, source, changed);
        return changed;
    }

    bool Sound()
    {
        if (bus == null) return false;
        bus.HonkHorn();
        return true;
    }

    /// <summary>The control's lamp: steady on, or flashing in step with the indicators.</summary>
    public bool IsLit(BusControl control)
    {
        EnsureSystems();
        return control switch
        {
            BusControl.Horn => bus != null && bus.HornSounding,
            BusControl.IndicatorLeft => Lights.LeftLampOn,
            BusControl.IndicatorRight => Lights.RightLampOn,
            BusControl.Hazard => Lights.Hazard && Lights.BlinkPhaseOn,
            BusControl.Doors => Doors.IsOpen || Doors.IsLocking,
            BusControl.InteriorLights => Lights.InteriorOn,
            BusControl.Kneel => Doors.Kneeling,
            BusControl.ParkingBrake => Brakes.ParkingBrakeOn,
            BusControl.Retarder => Brakes.RetarderLevel > 0,
            BusControl.Wipers => Wipers.Mode != WiperMode.Off,
            BusControl.AirCon => Climate.On,
            BusControl.TicketMachine => Tickets.Printing,
            _ => false,
        };
    }

    /// <summary>Short state text for a label: "AUTO", "R2", "OPEN"...</summary>
    public string StateLabel(BusControl control)
    {
        EnsureSystems();
        return control switch
        {
            BusControl.Horn => bus != null && bus.HornSounding ? "ON" : "",
            BusControl.IndicatorLeft => Lights.Indicator < 0 ? "ON" : "",
            BusControl.IndicatorRight => Lights.Indicator > 0 ? "ON" : "",
            BusControl.Hazard => Lights.Hazard ? "ON" : "OFF",
            BusControl.Doors => Doors.IsLocking ? "LOCKING" : Doors.IsOpen ? "OPEN" : "SHUT",
            BusControl.InteriorLights => Lights.Interior.ToString().ToUpperInvariant(),
            BusControl.Kneel => Doors.Kneeling ? "DOWN" : "UP",
            BusControl.ParkingBrake => Brakes.ParkingBrakeOn ? "ON" : "OFF",
            BusControl.Retarder => Brakes.RetarderLevel > 0 ? $"R{Brakes.RetarderLevel}" : "OFF",
            BusControl.Wipers => WiperSystem.Label(Wipers.Mode),
            BusControl.AirCon => Climate.On ? "ON" : "OFF",
            BusControl.TicketMachine => Tickets.Printing ? "PRINT" : "READY",
            _ => "",
        };
    }

    /// <summary>Switch sound: a firm click when it took, a dull one when it was refused.</summary>
    void PlayClick(bool accepted)
    {
        if (clickClip == null)
        {
            clickClip = ProceduralAudio.ToClip("SwitchClick", ProceduralAudio.Thump(0.06f, 1900f, 0.55f, 11), false);
            refusedClip = ProceduralAudio.ToClip("SwitchRefused", ProceduralAudio.Thump(0.12f, 240f, 0.5f, 12), false);
        }
        PlayCabin(accepted ? clickClip : refusedClip, 0.8f);
    }

    /// <summary>A one-shot in the cab, heard the same whatever the camera.</summary>
    public void PlayCabin(AudioClip clip, float volume)
    {
        if (clip == null) return;
        if (cabinAudio == null)
        {
            cabinAudio = gameObject.AddComponent<AudioSource>();
            cabinAudio.playOnAwake = false;
            cabinAudio.spatialBlend = 0f;
        }
        cabinAudio.PlayOneShot(clip, volume);
    }
}
