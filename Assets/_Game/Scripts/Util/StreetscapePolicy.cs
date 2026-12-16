using UnityEngine;

/// <summary>
/// How a street is laid out between the kerb and the building line, and how much
/// life stands on it: verge widths, the planting, pavement crowd and kerbside
/// parking budgets, and when people are out. Pure and static so the infill, the
/// planting, the crowd and the parked cars agree on one cross-section and the
/// numbers can be checked without a scene.
///
/// Cross-section of a verge, measured outward from the edge of the asphalt:
/// <code>
///   0.0 - 0.4   kerb
///   0.4 - 1.5   inner footway (walkers)     | parked cars 0.35 - 2.25 on side streets
///   ~2.8        street-tree trunks          |
///   verge-0.7   outer footway (walkers)
///   verge       front wall of the first infill row
/// </code>
/// </summary>
public static class StreetscapePolicy
{
    // ── Verge ───────────────────────────────────────────────────────────────
    /// <summary>
    /// Distance from the asphalt edge to the first row of infill for a road type.
    /// The infill used to start 1.2 m from every kerb, which left no room for a
    /// tree, a parked car or a footway, so all of them were rejected against the
    /// building and the streets read as bare corridors of walls.
    /// </summary>
    public static float VergeFor(string roadType)
    {
        switch (roadType)
        {
            case "trunk":
            case "primary": return 5.5f;
            case "secondary": return 5f;
            case "tertiary": return 4.5f;
            case "residential":
            case "unclassified": return 3.4f;
            case "living_street": return 2.6f;
            default: return 2.4f;
        }
    }

    /// <summary>A street tree stands this far behind the asphalt edge, its canopy shading the footway.</summary>
    public const float StreetTreeTrunkOffset = 2.8f;
    /// <summary>Clearance a tree trunk keeps from a wall. The canopy may overhang the footway and a facade.</summary>
    public const float TreeTrunkClearance = 1.2f;
    /// <summary>Radius a tree occupies at walking height.</summary>
    public const float TreeTrunkWalkRadius = 0.45f;

    /// <summary>True when a verge is wide enough for a street tree in front of the first row.</summary>
    public static bool VergeFitsStreetTree(float verge)
        => verge >= StreetTreeTrunkOffset + TreeTrunkClearance + 0.3f;

    // ── Footways ────────────────────────────────────────────────────────────
    public const float InnerFootwayOffset = 1.0f;
    /// <summary>Distance from the asphalt edge to the outer footway, or a negative value when the verge has none.</summary>
    public static float OuterFootwayOffset(float verge)
        => verge >= 3f ? verge - 0.7f : -1f;

    // ── Kerbside parking ────────────────────────────────────────────────────
    /// <summary>Centre of a parked car behind the asphalt edge: on the verge, never in a running lane.</summary>
    public const float ParkingOffset = 1.3f;
    /// <summary>Kerb length one parked car takes, bumper to bumper with a little slack.</summary>
    public const float ParkingSlotLength = 6.2f;
    /// <summary>Stretch of kerb that is either a parking stretch or not, so cars cluster as they do on a real street.</summary>
    public const float ParkingStretchLength = 37.2f;
    /// <summary>Parked cars keep this far from a junction, a crossing road or the end of a segment.</summary>
    public const float ParkingJunctionClearance = 9f;
    /// <summary>No car parks this close to a bus stop: the bus and the queue need the kerb.</summary>
    public const float ParkingStopClearance = 24f;

    /// <summary>
    /// Share of the kerb on a road type that is a parking stretch. Side streets are
    /// lined with cars; arterials keep their kerbs clear for buses and matatus.
    /// </summary>
    public static float ParkingStretchChance(string roadType)
    {
        switch (roadType)
        {
            case "residential":
            case "living_street": return 0.7f;
            case "unclassified": return 0.6f;
            case "tertiary": return 0.5f;
            case "secondary": return 0.3f;
            default: return 0f;
        }
    }

    /// <summary>Chance a slot inside a parking stretch actually holds a car.</summary>
    public const float ParkingSlotOccupancy = 0.72f;

    /// <summary>Scrambles a placement seed so consecutive slots do not share their low bits.</summary>
    public static uint Mix(uint value)
    {
        value ^= value >> 16; value *= 0x7feb352du;
        value ^= value >> 15; value *= 0x846ca68bu;
        value ^= value >> 16;
        return value;
    }

    /// <summary>Deterministic roll in [0, 1) for a seed.</summary>
    public static float Roll(uint seed) => Mix(seed) % 10000u / 10000f;

    /// <summary>True when the stretch of kerb is a parking stretch on this road type. Pure.</summary>
    public static bool IsParkingStretch(uint stretchSeed, string roadType)
        => Roll(stretchSeed) < ParkingStretchChance(roadType);

    /// <summary>True when a slot in a parking stretch holds a car. Pure.</summary>
    public static bool SlotOccupied(uint slotSeed)
        => Roll(slotSeed * 7u + 3u) < ParkingSlotOccupancy;

    /// <summary>
    /// The way a car parked on one side of a road faces. Cars park with the flow on
    /// their own side: under left-hand traffic the kerb on the left of the segment
    /// direction (side -1) faces along it. A one-way street parks every car with the
    /// flow on both kerbs.
    /// </summary>
    public static Vector3 ParkedFacing(Vector3 segmentDirection, int side, bool drivesOnLeft, int oneWay)
    {
        if (oneWay != 0) return segmentDirection * Mathf.Sign(oneWay);
        bool withSegment = drivesOnLeft ? side < 0 : side > 0;
        return withSegment ? segmentDirection : -segmentDirection;
    }

    // ── Budgets ─────────────────────────────────────────────────────────────
    /// <summary>Parked cars standing at once. They are static shells with one box collider each.</summary>
    public const int MaxParkedCars = 90;
    /// <summary>Infill buildings around the bus.</summary>
    public const int InfillBuildingBudget = 4200;
    public const float InfillLoadRadius = 640f;
    public const float InfillUnloadRadius = 820f;
    /// <summary>Street planting, kerb rows and open ground together.</summary>
    public const int PlantingBudget = 5600;
    public const int OpenGroundPlantingBudget = 2400;

    /// <summary>
    /// A budget for the device. A phone gets most of the desktop street rather
    /// than half of it: the city is what the player looks at, and these are cheap
    /// static meshes drawn only near the bus.
    /// </summary>
    public static int ForDevice(int desktopBudget, bool mobile)
        => Mathf.Max(1, mobile ? Mathf.RoundToInt(desktopBudget * 0.8f) : desktopBudget);

    // ── When people are out ─────────────────────────────────────────────────
    /// <summary>
    /// Share of the pavement crowd that is out at this time and in this weather.
    /// Follows the road-traffic day - quiet small hours, a busy day, crowded rush
    /// hours - but never empties the street, and rain sends people indoors.
    /// </summary>
    public static float CrowdActivity(float minutes, WeatherState weather)
    {
        float day = Mathf.Clamp01(0.15f + 0.85f * RealismRules.DailyTrafficVolume(minutes));
        return Mathf.Clamp01(day * RainFactor(weather));
    }

    public static float RainFactor(WeatherState weather)
    {
        switch (weather)
        {
            case WeatherState.Drizzle: return 0.8f;
            case WeatherState.LightRain: return 0.55f;
            case WeatherState.HeavyRain: return 0.3f;
            case WeatherState.Thunderstorm: return 0.2f;
            case WeatherState.Snow:
            case WeatherState.Blizzard: return 0.35f;
            default: return 1f;
        }
    }

    /// <summary>People hurry in the rain.</summary>
    public static float WalkSpeedFactor(WeatherState weather) => RainFactor(weather) < 0.9f ? 1.25f : 1f;

    /// <summary>True during the school runs, when pupils in uniform join the pavement.</summary>
    public static bool IsSchoolRun(float minutes)
    {
        minutes = (minutes % 1440f + 1440f) % 1440f;
        return (minutes >= 390f && minutes <= 495f) || (minutes >= 930f && minutes <= 1050f);
    }
}
