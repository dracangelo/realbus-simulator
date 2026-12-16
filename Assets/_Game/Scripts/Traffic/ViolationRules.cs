using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The rules behind every driving violation: what counts, how much it costs in
/// score, XP and driver reputation, and the geometry used to decide it. Pure and
/// static so each rule can be checked without a scene.
/// </summary>
public static class ViolationRules
{
    // ── Speeding ────────────────────────────────────────────────────────────
    /// <summary>Speedometer tolerance before speeding counts.</summary>
    public const float SpeedingGraceKmh = 3f;
    /// <summary>Seconds over the limit before it counts, so a moment's overshoot is not a fine.</summary>
    public const float SpeedingConfirmSeconds = 2f;
    /// <summary>Seconds back under the limit that end a speeding episode.</summary>
    public const float SpeedingEpisodeGapSeconds = 3f;

    public enum SpeedingBand { None, Minor, Serious, Dangerous }

    public static SpeedingBand BandFor(float marginKmh)
    {
        if (marginKmh <= SpeedingGraceKmh) return SpeedingBand.None;
        if (marginKmh < 10f) return SpeedingBand.Minor;
        if (marginKmh < 20f) return SpeedingBand.Serious;
        return SpeedingBand.Dangerous;
    }

    /// <summary>Penalty points for speeding by <paramref name="marginKmh"/>: grows with the margin, steeper past each band.</summary>
    public static float SpeedingPenalty(float marginKmh)
    {
        if (marginKmh <= SpeedingGraceKmh) return 0f;
        float over = marginKmh - SpeedingGraceKmh;
        float penalty = 2f + over * .45f;
        if (marginKmh >= 10f) penalty += 3f;
        if (marginKmh >= 20f) penalty += 6f;
        return Mathf.Min(penalty, 30f);
    }

    // ── Amber ───────────────────────────────────────────────────────────────
    /// <summary>
    /// An amber that came on this recently could not be stopped for, so crossing
    /// on it is not a violation: a driver needs a moment to see the change.
    /// </summary>
    public const float AmberReactionSeconds = .6f;

    public static bool IsAmberViolation(float amberSeconds) => amberSeconds >= AmberReactionSeconds;

    // ── Pedestrians ─────────────────────────────────────────────────────────
    /// <summary>A pedestrian on a crossing this close to the body is a conflict.</summary>
    public const float PedestrianCollisionThreshold = 1.2f;
    /// <summary>A bus standing still is not driving at anyone.</summary>
    public const float PedestrianConflictMinSpeedKmh = 2f;

    // ── Junctions ───────────────────────────────────────────────────────────
    public const float StationaryKmh = 1f;
    public const float JunctionBlockingSeconds = 3f;

    /// <summary>
    /// How close the body may come to a junction centre before it is inside the box:
    /// the junction's half-width less a margin, so a bus waiting at the stop line is
    /// clear and one whose nose is across the mouth of the junction is not.
    /// </summary>
    public static float JunctionCoreRadius(float widestHalfWidth) => Mathf.Max(1.5f, widestHalfWidth - 2.5f);

    // ── Route ───────────────────────────────────────────────────────────────
    public const float OffRouteMeters = 50f;
    public const float OffRouteSeconds = 10f;

    // ── Costs ───────────────────────────────────────────────────────────────
    /// <summary>Penalty points a violation of this type costs before scaling.</summary>
    public static float BasePenalty(TrafficViolationType type)
    {
        switch (type)
        {
            case TrafficViolationType.RedLight: return 25f;
            case TrafficViolationType.YellowLight: return 4f;
            case TrafficViolationType.IllegalTurn: return 10f;
            case TrafficViolationType.PedestrianConflict: return 15f;
            case TrafficViolationType.JunctionBlocking: return 8f;
            case TrafficViolationType.OffRouteDeviation: return 12f;
            default: return 2f;
        }
    }

    /// <summary>XP a violation takes off the mission award, from its penalty points.</summary>
    public const float XpPerPenaltyPoint = 4f;

    public static int XpCost(float penalty) => Mathf.RoundToInt(Mathf.Max(0f, penalty) * XpPerPenaltyPoint);

    /// <summary>
    /// Reputation points a violation costs. A near miss with a pedestrian or a red
    /// light is what a passenger tells their friends about; a minute's speeding is not.
    /// </summary>
    public static float ReputationCost(TrafficViolationType type, float penalty)
    {
        switch (type)
        {
            case TrafficViolationType.PedestrianConflict: return 5f;
            case TrafficViolationType.RedLight: return 4f;
            case TrafficViolationType.IllegalTurn: return 2f;
            case TrafficViolationType.OffRouteDeviation: return 2f;
            case TrafficViolationType.JunctionBlocking: return 1.5f;
            case TrafficViolationType.YellowLight: return 1f;
            case TrafficViolationType.Speeding: return Mathf.Clamp(penalty * .15f, .5f, 4f);
            default: return 1f;
        }
    }

    public static string Label(TrafficViolationType type)
    {
        switch (type)
        {
            case TrafficViolationType.Speeding: return "Speeding";
            case TrafficViolationType.IllegalTurn: return "Illegal turn";
            case TrafficViolationType.RedLight: return "Red light";
            case TrafficViolationType.YellowLight: return "Amber light";
            case TrafficViolationType.PedestrianConflict: return "Pedestrian conflict";
            case TrafficViolationType.JunctionBlocking: return "Junction blocking";
            case TrafficViolationType.OffRouteDeviation: return "Off route";
            default: return type.ToString();
        }
    }

    // ── Body geometry ───────────────────────────────────────────────────────

    /// <summary>
    /// Flat distance from <paramref name="point"/> to a bus body: a rectangle of
    /// <paramref name="halfWidth"/> by <paramref name="halfLength"/> centred on
    /// <paramref name="centre"/>, its length along <paramref name="forward"/>.
    /// Zero when the point is under the body.
    /// </summary>
    public static float DistanceToBody(Vector3 point, Vector3 centre, Vector3 forward, float halfWidth, float halfLength)
    {
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
        forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Vector3 delta = point - centre; delta.y = 0f;
        float along = Mathf.Max(0f, Mathf.Abs(Vector3.Dot(delta, forward)) - halfLength);
        float across = Mathf.Max(0f, Mathf.Abs(Vector3.Dot(delta, right)) - halfWidth);
        return Mathf.Sqrt(along * along + across * across);
    }

    // ── Turns ───────────────────────────────────────────────────────────────

    /// <summary>"left", "right", "straight on" or "U-turn" for a change of heading.</summary>
    public static string TurnName(Vector3 fromHeading, Vector3 toHeading)
    {
        fromHeading.y = toHeading.y = 0f;
        float angle = Vector3.SignedAngle(fromHeading, toHeading, Vector3.up);
        if (Mathf.Abs(angle) < 30f) return "straight on";
        if (Mathf.Abs(angle) > 150f) return "U-turn";
        return angle > 0f ? "right" : "left";
    }

    /// <summary>
    /// The OSM restriction broken by moving from <paramref name="fromWay"/> through
    /// <paramref name="viaNode"/> onto <paramref name="toWay"/>, or null. A "no_*"
    /// restriction bans that exact move; an "only_*" restriction bans every other one.
    /// </summary>
    public static OSMTurnRestriction BrokenRestriction(IList<OSMTurnRestriction> restrictions, long fromWay, long viaNode, long toWay)
    {
        if (restrictions == null || fromWay == toWay) return null;
        for (int i = 0; i < restrictions.Count; i++)
        {
            var r = restrictions[i];
            if (r == null || r.fromWay != fromWay || r.viaNode != viaNode) continue;
            if (r.IsMandatory ? r.toWay != toWay : r.toWay == toWay) return r;
        }
        return null;
    }

    /// <summary>
    /// True when a bus heading along <paramref name="heading"/> has entered a one-way
    /// street against its flow. <paramref name="segmentDirection"/> runs from the
    /// segment's first node to its second; <paramref name="oneWay"/> is +1 when traffic
    /// flows that way, -1 when it flows back, 0 for a two-way street.
    /// </summary>
    public static bool IsWrongWay(Vector3 heading, Vector3 segmentDirection, int oneWay)
    {
        if (oneWay == 0) return false;
        heading.y = segmentDirection.y = 0f;
        if (heading.sqrMagnitude < 1e-6f || segmentDirection.sqrMagnitude < 1e-6f) return false;
        return Vector3.Dot(heading.normalized, segmentDirection.normalized * Mathf.Sign(oneWay)) < -.5f;
    }

    /// <summary>Plain wording of an OSM restriction for the debrief.</summary>
    public static string Describe(OSMTurnRestriction restriction)
    {
        if (restriction == null || string.IsNullOrEmpty(restriction.kind)) return "Turn against a restriction";
        string words = restriction.kind.Replace('_', ' ');
        return restriction.IsMandatory ? $"Ignored \"{words}\"" : $"Broke \"{words}\"";
    }
}
