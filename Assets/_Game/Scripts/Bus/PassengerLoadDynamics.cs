using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Section 2.6: passenger load moves the bus's mass and centre of mass.
///
/// When the PassengerManager tracks individual riders, their own positions in
/// the bus are used, so the centre of mass shifts sideways and up/down as
/// people board through the door, take seats, stand in the aisle and walk out.
/// A rider still on the platform does not load the bus; their weight comes on
/// as they step aboard. Riders the manager counts but does not track (simple
/// simulation, or <see cref="testPassengerCount"/>) sit at <see cref="passengerCenter"/>.
/// </summary>
[RequireComponent(typeof(Rigidbody), typeof(BusController))]
public class PassengerLoadDynamics : MonoBehaviour
{
    public PassengerManager passengerManager;
    public float passengerMassKg = 75f;
    [Tooltip("Bus-local centre of mass for riders without a tracked position.")]
    public Vector3 passengerCenter = new Vector3(0f, 2f, 0f);
    [Tooltip("Added to a tracked rider's bus-local position to reach their body's centre of mass.")]
    public float trackedPassengerHeightOffset = 0.1f;
    [Tooltip("Centre-of-mass moves smaller than this (m) are not re-applied, so walking riders do not reset wheel loads every step.")]
    public float centerUpdateThreshold = 0.01f;
    public int testPassengerCount;
    public float emptyMassKg = 12000f;
    Rigidbody body;
    BusController bus;
    float previousTotal;

    void Start()
    {
        body = GetComponent<Rigidbody>();
        bus = GetComponent<BusController>();
        if (passengerManager == null)
            passengerManager = PassengerManager.Instance != null
                ? PassengerManager.Instance
                : FindAnyObjectByType<PassengerManager>();
        emptyMassKg = body.mass;
        previousTotal = body.mass;
    }

    public static Vector3 CombinedCenter(float emptyMass, Vector3 emptyCenter, float loadMass, Vector3 loadCenter)
    {
        return (emptyMass * emptyCenter + loadMass * loadCenter) / Mathf.Max(1f, emptyMass + loadMass);
    }

    /// <summary>
    /// How much of one rider's weight is on the bus: none on the platform, all of it
    /// once they are through the door.
    /// </summary>
    public static float AboardWeight(PassengerAgent passenger)
    {
        if (passenger == null) return 0f;
        return passenger.isBoarding ? Mathf.Clamp01(passenger.boardingLerp) : 1f;
    }

    /// <summary>
    /// Adds tracked riders to a running mass-weighted sum. Returns the number of
    /// rider-equivalents added (boarding riders count partially).
    /// </summary>
    public static float AccumulateTracked(IReadOnlyList<PassengerAgent> passengers, float heightOffset,
        ref Vector3 weightedPositionSum)
    {
        if (passengers == null) return 0f;
        float riders = 0f;
        for (int i = 0; i < passengers.Count; i++)
        {
            PassengerAgent passenger = passengers[i];
            float weight = AboardWeight(passenger);
            if (weight <= 0f) continue;
            weightedPositionSum += weight * (passenger.busLocalPosition + Vector3.up * heightOffset);
            riders += weight;
        }
        return riders;
    }

    void FixedUpdate()
    {
        // A fleet change can replace the base mass during play.
        if (!Mathf.Approximately(body.mass, previousTotal)) emptyMassKg = body.mass;

        float massPerRider = Mathf.Max(0f, passengerMassKg);
        float riders;
        Vector3 loadCenter;
        if (passengerManager != null)
        {
            Vector3 sum = Vector3.zero;
            float tracked = AccumulateTracked(passengerManager.OnboardPassengers, trackedPassengerHeightOffset, ref sum)
                + AccumulateTracked(passengerManager.AlightingPassengers, trackedPassengerHeightOffset, ref sum);
            int onboardTracked = passengerManager.OnboardPassengers != null ? passengerManager.OnboardPassengers.Count : 0;
            float untracked = Mathf.Max(0, passengerManager.currentPassengers - onboardTracked);
            sum += untracked * passengerCenter;
            riders = tracked + untracked;
            loadCenter = riders > 0f ? sum / riders : passengerCenter;
        }
        else
        {
            riders = Mathf.Max(0, testPassengerCount);
            loadCenter = passengerCenter;
        }

        float load = riders * massPerRider;
        float total = Mathf.Max(1f, emptyMassKg) + load;
        Vector3 center = CombinedCenter(emptyMassKg, new Vector3(0f, bus.centerOfMassY, 0f), load, loadCenter);
        float threshold = Mathf.Max(0.0001f, centerUpdateThreshold);
        // Mass changes in whole-rider steps of ~75 kg, so any change is re-applied.
        if (Mathf.Abs(body.mass - total) < 1f && (body.centerOfMass - center).sqrMagnitude < threshold * threshold)
            return;
        previousTotal = total;
        body.mass = total;
        body.centerOfMass = center;
        bus.ConfigureSuspensionForVehicleMass();
    }
}
