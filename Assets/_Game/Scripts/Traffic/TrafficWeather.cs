using UnityEngine;

/// <summary>
/// How the city's drivers adjust to the road: slower, further back and braking
/// earlier on a wet road, much more so on snow and ice. Read from the road state
/// the player's bus is driving on (<see cref="RoadConditions.Current"/>), so the
/// traffic slows down as the road the player feels gets slippery, and speeds up
/// again only once it dries.
/// </summary>
public static class TrafficWeather
{
    /// <summary>Share of their usual speed drivers keep.</summary>
    public static float SpeedFactor(RoadConditions.RoadWeather road)
    {
        float f = 1f - 0.12f * Mathf.Clamp01(road.wetness) - 0.08f * Mathf.Clamp01(road.standingWater);
        f = Mathf.Min(f, Mathf.Lerp(1f, 0.7f, Mathf.Clamp01(road.snowCover)));
        f = Mathf.Min(f, Mathf.Lerp(1f, 0.55f, Mathf.Clamp01(road.ice)));
        return f;
    }

    /// <summary>
    /// Following gap relative to the dry one. Driving schools teach doubling the
    /// two-second gap in the wet; on snow and ice drivers hang back further still.
    /// </summary>
    public static float GapFactor(RoadConditions.RoadWeather road)
    {
        float g = 1f + 0.8f * Mathf.Clamp01(road.wetness);
        return Mathf.Max(g, 1f + 1.5f * Mathf.Clamp01(Mathf.Max(road.snowCover, road.ice)));
    }

    /// <summary>Braking a driver plans on, relative to the dry road: they start braking sooner.</summary>
    public static float BrakeFactor(RoadConditions.RoadWeather road)
    {
        float b = Mathf.Lerp(1f, 0.75f, Mathf.Clamp01(road.wetness));
        b = Mathf.Min(b, Mathf.Lerp(1f, 0.5f, Mathf.Clamp01(road.snowCover)));
        return Mathf.Min(b, Mathf.Lerp(1f, 0.35f, Mathf.Clamp01(road.ice)));
    }
}
