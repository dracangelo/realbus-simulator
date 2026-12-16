using UnityEngine;

/// <summary>
/// How a matatu differs from the rest of traffic: an impatient driver, stops at
/// the kerb wherever there is a fare, a habit of pulling in at the stop the
/// player's bus is heading for, and paint you can see from the end of the street.
/// Pure, so the behaviour is testable without a scene.
/// </summary>
public static class MatatuRules
{
    /// <summary>Share of the pool's minibuses that run as matatus.</summary>
    public const float ShareOfMinibuses = 0.75f;
    /// <summary>Chance a matatu ahead of the bus pulls in at the bus's next stop.</summary>
    public const float TakesPlayerStopChance = 0.45f;
    public const float PlayerStopLookMinMeters = 20f;
    public const float PlayerStopLookMaxMeters = 80f;

    static readonly Color[] Paints =
    {
        new Color(0.45f, 0.85f, 0.10f), // lime
        new Color(0.80f, 0.10f, 0.55f), // magenta
        new Color(0.10f, 0.35f, 0.90f), // electric blue
        new Color(0.40f, 0.12f, 0.62f), // purple
        new Color(0.95f, 0.45f, 0.05f), // orange
        new Color(0.06f, 0.06f, 0.07f), // gloss black
        new Color(0.95f, 0.80f, 0.05f), // yellow
        new Color(0.85f, 0.08f, 0.08f), // red
    };

    /// <summary>Whether the minibus in this pool slot runs as a matatu. Stable per slot.</summary>
    public static bool IsMatatu(int poolSlot)
    {
        unchecked
        {
            uint h = (uint)(poolSlot * 2654435761u);
            return (h >> 8) % 1000u < (uint)(ShareOfMinibuses * 1000f);
        }
    }

    /// <summary>A matatu driver: assertive at best, often aggressive, quick on the horn and off the line.</summary>
    public static DriverProfile Driver(float roll01, int seed)
    {
        var temperament = roll01 < 0.6f ? DriverTemperament.Aggressive : DriverTemperament.Assertive;
        var driver = DriverBehaviour.Create(temperament, seed);
        driver.yieldsToBus = false;
        driver.hornPatienceSeconds = Mathf.Min(driver.hornPatienceSeconds, 2.5f);
        driver.launchReactionSeconds = Mathf.Min(driver.launchReactionSeconds, 0.35f);
        return driver;
    }

    /// <summary>Distance driven before the next roadside pick-up.</summary>
    public static float NextStopAfterMeters(float roll01) => Mathf.Lerp(180f, 450f, Mathf.Clamp01(roll01));

    /// <summary>How long a stop lasts: longer at a real bus stop, where there are more fares.</summary>
    public static float HoldSeconds(float roll01, bool atBusStop)
        => atBusStop ? Mathf.Lerp(8f, 14f, Mathf.Clamp01(roll01)) : Mathf.Lerp(4f, 9f, Mathf.Clamp01(roll01));

    public static bool TakesPlayerStop(float roll01) => roll01 < TakesPlayerStopChance;

    /// <summary>Whether a stop ahead is one this matatu can reach and pull in at.</summary>
    public static bool StopInReach(float metersAhead, float lateralMeters)
        => metersAhead >= PlayerStopLookMinMeters && metersAhead <= PlayerStopLookMaxMeters && Mathf.Abs(lateralMeters) <= 9f;

    public static Color PaintFor(int slot) => Paints[Mathf.Abs(slot * 7 + 3) % Paints.Length];
}
