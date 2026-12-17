using UnityEngine;

/// <summary>
/// The doors and the kneeling suspension. Door service itself belongs to the
/// passenger system (who is in the doorway, locking, stop rules); this is the
/// switch the driver operates and the state every control surface reads.
/// </summary>
public class DoorSystem : MonoBehaviour
{
    /// <summary>The bus kneels only when nearly stopped.</summary>
    public const float KneelMaxSpeedKmh = 3f;
    /// <summary>It rises on its own once the bus moves off.</summary>
    public const float KneelAutoRaiseKmh = 8f;

    BusController bus;

    BusController Bus => bus != null ? bus : bus = GetComponent<BusController>();
    public bool IsOpen => PassengerManager.Instance != null && PassengerManager.Instance.doorsOpen;
    public bool IsLocking => PassengerManager.Instance != null && PassengerManager.Instance.DoorLockPending;
    public bool Kneeling => Bus != null && Bus.kneelingSuspensionActive;

    /// <summary>Opens or closes the doors, through the passenger system's own rules.</summary>
    public bool Toggle()
    {
        var passengers = PassengerManager.Instance;
        if (passengers == null) return false;
        bool before = passengers.doorsOpen || passengers.DoorLockPending;
        passengers.RequestDoors();
        return before != (passengers.doorsOpen || passengers.DoorLockPending);
    }

    /// <summary>Whether the kneel can be lowered at this speed (raising is always allowed).</summary>
    public static bool CanKneel(bool currentlyKneeling, float speedKmh) => currentlyKneeling || speedKmh < KneelMaxSpeedKmh;

    public bool ToggleKneel()
    {
        if (Bus == null || !CanKneel(Bus.kneelingSuspensionActive, Mathf.Abs(Bus.currentSpeedKmh))) return false;
        Bus.RequestKneelingSuspension(!Bus.kneelingSuspensionActive);
        BusControls.For(Bus).PlayCabin(ControlSounds.KneelHiss, 0.55f);
        return true;
    }

    void Update()
    {
        // A bus does not drive about knelt: it lifts itself once under way.
        if (Bus != null && Bus.kneelingSuspensionActive && Mathf.Abs(Bus.currentSpeedKmh) > KneelAutoRaiseKmh)
            Bus.RequestKneelingSuspension(false);
    }
}
