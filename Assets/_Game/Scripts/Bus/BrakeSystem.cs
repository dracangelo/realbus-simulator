using UnityEngine;

/// <summary>
/// Parking brake and retarder controls. The braking physics live in
/// <see cref="BusController"/>; this is the driver's side of them.
/// </summary>
public class BrakeSystem : MonoBehaviour
{
    BusController bus;
    BusController Bus => bus != null ? bus : bus = GetComponent<BusController>();

    public bool ParkingBrakeOn => Bus != null && Bus.ParkingBrakeActive;
    public int RetarderLevel => Bus != null ? Bus.RetarderLevel : 0;

    public bool ToggleParkingBrake()
    {
        if (Bus == null) return false;
        Bus.SetParkingBrake(!Bus.ParkingBrakeActive);
        // Spring brakes: air out when applied, air in when released.
        BusControls.For(Bus).PlayCabin(ControlSounds.AirHiss, Bus.ParkingBrakeActive ? 0.7f : 0.4f);
        return true;
    }

    /// <summary>On at the stalk's stage, or off: the quick HUD and keyboard action.</summary>
    public bool ToggleRetarder()
    {
        if (Bus == null) return false;
        Bus.ToggleRetarder();
        return true;
    }

    /// <summary>The dashboard stalk: off, 1, 2, 3, off.</summary>
    public bool StepRetarder()
    {
        if (Bus == null) return false;
        Bus.SetRetarderLevel(NextRetarderLevel(Bus.RetarderLevel));
        return true;
    }

    public static int NextRetarderLevel(int level) => (Mathf.Clamp(level, 0, 3) + 1) % 4;
}
