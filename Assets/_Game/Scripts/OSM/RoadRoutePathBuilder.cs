using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Routes a parsed route's stops along directed road-graph edges and writes the
/// result back onto the route. Rejects disconnected legs rather than drawing a
/// straight line. The routing itself is <see cref="RouteCorridorPlanner"/>, which
/// the editor route generator uses too.
/// </summary>
public static class RoadRoutePathBuilder
{
    /// <param name="drivesOnLeft">
    /// Driving side, to read each stop's direction from the side of the road it is
    /// mapped on. Leave null for OSM relations, whose stop order already fixes the
    /// direction of travel.
    /// </param>
    public static bool TryBuild(BusRouteParser.ParsedBusRoute route, RoadGraph graph,
        CoordinateConverter converter, float maxSnapDistance, bool? drivesOnLeft = null)
    {
        if (route == null || graph == null || converter == null || route.stops.Count < 2) return false;

        var snaps = new List<RouteCorridorPlanner.StopSnap>(route.stops.Count);
        foreach (var stop in route.stops)
        {
            Vector3 position = converter.GeoToWorldPosition(stop.latitude, stop.longitude);
            if (!RouteCorridorPlanner.TrySnap(graph, position, maxSnapDistance, drivesOnLeft, out var snap)) return false;
            snaps.Add(snap);
        }
        if (!RouteCorridorPlanner.TryBuildPath(graph, snaps, out var path)) return false;

        route.geometry.Clear();
        foreach (var point in path.points) route.geometry.Add(converter.WorldToGeoPosition(point));
        for (int i = 0; i < snaps.Count; i++)
        {
            var gps = converter.WorldToGeoPosition(snaps[i].point);
            route.stops[i].latitude = gps.lat;
            route.stops[i].longitude = gps.lon;
        }
        route.isRoadPathValidated = true;
        BusRouteParser.RefreshMetrics(route);
        // Now that the roads are known, classify on them rather than stop spacing alone.
        route.difficulty = RouteCorridorPlanner.ClassifyDifficulty(route.lengthKm, route.stops.Count,
            RouteCorridorPlanner.HighSpeedFraction(graph, path.nodes), 0f);
        return true;
    }
}
