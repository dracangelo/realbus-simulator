using UnityEngine;

/// <summary>
/// Cab sounds for the controls: the indicator relay, air, the ticket printer and
/// the A/C fan. The recorded relay clicks and air releases are used when they are
/// in the build (see <see cref="SoundLibrary"/>); otherwise they are synthesised,
/// once, on first use.
/// </summary>
public static class ControlSounds
{
    static AudioClip relayTick, relayTock, airHiss, kneelHiss, printer, fanLoop;

    public static AudioClip RelayTick => relayTick != null ? relayTick
        : relayTick = SoundLibrary.GetOr(SoundLibrary.IndicatorTick,
            ProceduralAudio.ToClip("RelayTick", ProceduralAudio.Thump(0.035f, 2600f, 0.45f, 21), false));
    public static AudioClip RelayTock => relayTock != null ? relayTock
        : relayTock = SoundLibrary.GetOr(SoundLibrary.IndicatorTock,
            ProceduralAudio.ToClip("RelayTock", ProceduralAudio.Thump(0.035f, 1700f, 0.4f, 22), false));
    /// <summary>Air out of the brake system: parking brake applied or released.</summary>
    public static AudioClip AirHiss => airHiss != null ? airHiss
        : airHiss = SoundLibrary.GetOr(SoundLibrary.AirBrake,
            ProceduralAudio.ToClip("ControlAirHiss", ProceduralAudio.Hiss(0.55f, 1800f, 7000f, 0.5f, 23), false));
    /// <summary>The air suspension letting the bus down to the kerb, or lifting it.</summary>
    public static AudioClip KneelHiss => kneelHiss != null ? kneelHiss
        : kneelHiss = SoundLibrary.GetOr(SoundLibrary.DoorHydraulic, AirHiss);
    public static AudioClip Printer => printer != null ? printer
        : printer = ProceduralAudio.ToClip("TicketPrinter", ProceduralAudio.BandNoise(0.9f, 900f, 2600f, 0.35f, 24), false);
    public static AudioClip FanLoop => fanLoop != null ? fanLoop
        : fanLoop = ProceduralAudio.ToClip("AirConFan", ProceduralAudio.BandNoise(2f, 120f, 900f, 0.3f, 25), true);
}
