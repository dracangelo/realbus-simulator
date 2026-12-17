using UnityEngine;

/// <summary>
/// The electronic ticket machine on the dash. Its key prints a waybill: tickets
/// issued, fares taken, who is on board and where the bus is going next.
/// </summary>
public class TicketMachine : MonoBehaviour
{
    public const float PrintSeconds = 1.2f;
    float printingUntil;
    BusController bus;

    public bool Printing => Time.time < printingUntil;

    public bool PrintWaybill()
    {
        if (Printing) return false;
        printingUntil = Time.time + PrintSeconds;
        if (bus == null) bus = GetComponent<BusController>();
        BusControls.For(bus)?.PlayCabin(ControlSounds.Printer, 0.6f);

        var passengers = PassengerManager.Instance;
        var shift = DriverShiftSystem.Instance;
        var mission = MissionManager.Instance;
        string nextStop = mission != null && mission.routeActive && mission.currentRoute != null && mission.currentRoute.stops != null &&
                          mission.currentStopIndex >= 0 && mission.currentStopIndex < mission.currentRoute.stops.Length
            ? mission.currentRoute.stops[mission.currentStopIndex].stopName
            : null;
        string text = WaybillText(
            shift != null && shift.shiftActive ? shift.dutyNumber : 0,
            shift != null && shift.shiftActive ? shift.CurrentTripNumber : 0,
            shift != null ? shift.plannedRouteCount : 0,
            passengers != null ? passengers.totalPassengersServed + passengers.currentPassengers : 0,
            passengers != null ? passengers.totalFaresCollected : 0f,
            passengers != null ? passengers.currentPassengers : 0,
            nextStop,
            TimeOfDaySystem.Instance != null ? TimeOfDaySystem.Instance.currentTimeMinutes : -1f);
        WaybillSlip.Show(text);
        return true;
    }

    /// <summary>The printed slip, one fact per line.</summary>
    public static string WaybillText(int duty, int trip, int plannedTrips, int ticketsIssued, float faresKES,
        int onBoard, string nextStop, float clockMinutes)
    {
        var lines = new System.Text.StringBuilder();
        lines.Append("ETM WAYBILL");
        if (clockMinutes >= 0f) lines.Append("   ").Append(DriverShiftSystem.ClockLabel(clockMinutes));
        lines.Append('\n');
        if (duty > 0) lines.Append($"DUTY {duty}   TRIP {trip}/{plannedTrips}\n");
        lines.Append($"TICKETS     {ticketsIssued}\n");
        lines.Append($"FARES       {Money.Format(faresKES)}\n");
        lines.Append($"ON BOARD    {onBoard}\n");
        lines.Append(string.IsNullOrWhiteSpace(nextStop) ? "NEXT        -" : $"NEXT        {nextStop.ToUpperInvariant()}");
        return lines.ToString();
    }
}
