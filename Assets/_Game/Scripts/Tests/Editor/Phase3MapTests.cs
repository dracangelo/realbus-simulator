using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using UnityEngine;

public class Phase3MapTests
{
    [Test]
    public void DirectedPathFollowsSnappedSegmentAndRejectsWrongWayReturn()
    {
        var go = new GameObject("Phase 3 converter");
        var origin = ScriptableObject.CreateInstance<MapOrigin>();
        try
        {
            origin.SetOrigin(1, 1);
            var converter = go.AddComponent<CoordinateConverter>();
            converter.mapOrigin = origin;
            var response = new OverpassResponse();
            var way = new OverpassResponse.Element { type = "way", id = 10 };
            way.tags["highway"] = "residential";
            way.tags["oneway"] = "yes";
            way.geometry.Add(new OverpassResponse.GeoPoint { lat = 1, lon = 1 });
            way.geometry.Add(new OverpassResponse.GeoPoint { lat = 1, lon = 1.001 });
            response.elements.Add(way);
            var graph = RoadGraph.BuildFromOverpassWays(response, converter);
            var route = new BusRouteParser.ParsedBusRoute();
            route.stops.Add(new BusStop { latitude = 1, longitude = 1.0002 });
            route.stops.Add(new BusStop { latitude = 1, longitude = 1.0008 });
            Assert.IsTrue(RoadRoutePathBuilder.TryBuild(route, graph, converter, 60f));
            Assert.IsTrue(route.isRoadPathValidated);
            Assert.That(route.lengthKm, Is.InRange(0.06f, 0.07f));
            var returns = BusRouteParser.GenerateReturnRoutes(new System.Collections.Generic.List<BusRouteParser.ParsedBusRoute> { route });
            Assert.IsFalse(RoadRoutePathBuilder.TryBuild(returns[0], graph, converter, 60f));
            Assert.IsFalse(returns[0].isRoadPathValidated);
        }
        finally { Object.DestroyImmediate(go); Object.DestroyImmediate(origin); }
    }

    [Test]
    public void TileCoverageWrapsAndClampsAtDatelineAndPoles()
    {
        foreach (var tile in SlippyTileCoverage.InRadius(85.05, 179.999, 10, 2000f))
        {
            Assert.That(tile.x, Is.InRange(0, 1023));
            Assert.That(tile.y, Is.InRange(0, 1023));
        }
        var coverage = SlippyTileCoverage.InRadius(0, 179.999, 16, 2000f);
        Assert.IsTrue(coverage.Exists(tile => tile.x == 0));
        Assert.IsTrue(coverage.Exists(tile => tile.x == 65535));
    }

    [Test]
    public void CoverageUsesLatitudeAndZoomNotLegacyTileSize()
    {
        var equator = CityPredownloader.GetTilesInRadius(0, 0, 16, 2000f, 200f);
        var legacy = CityPredownloader.GetTilesInRadius(0, 0, 16, 2000f, 999f);
        var north = CityPredownloader.GetTilesInRadius(60, 0, 16, 2000f, 200f);
        Assert.AreEqual(equator.Count, legacy.Count);
        Assert.Greater(north.Count, equator.Count);
        for (int i = 1; i < equator.Count; i++) Assert.LessOrEqual(equator[i - 1].dist, equator[i].dist);
    }

    [Test]
    public void OverpassBboxUsesInvariantDecimalsAndStopsUseUnion()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.AreEqual("-1.2000000,36.1000000,-1.1000000,36.2000000", OverpassQueryBuilder.FormatBbox(-1.2, 36.1, -1.1, 36.2));
            Assert.That(OverpassQueryBuilder.BusStopsQuery(-1.2, 36.1, -1.1, 36.2), Does.Contain("(node[highway=bus_stop]"));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Test]
    public void ResolveJoinsAllRelationWaysAndPreservesStopNames()
    {
        const string json = "{\"elements\":[" +
            "{\"type\":\"node\",\"id\":1,\"lat\":1,\"lon\":1,\"tags\":{\"name\":\"First\"}}," +
            "{\"type\":\"node\",\"id\":2,\"lat\":1,\"lon\":1.001}," +
            "{\"type\":\"node\",\"id\":3,\"lat\":1,\"lon\":1.002}," +
            "{\"type\":\"way\",\"id\":10,\"nodes\":[1,2]}," +
            "{\"type\":\"way\",\"id\":11,\"nodes\":[2,3]}," +
            "{\"type\":\"relation\",\"id\":20,\"tags\":{\"route\":\"bus\"},\"members\":[" +
            "{\"type\":\"node\",\"ref\":1,\"role\":\"stop\"}," +
            "{\"type\":\"way\",\"ref\":10,\"role\":\"\"}," +
            "{\"type\":\"way\",\"ref\":11,\"role\":\"\"}]}]}";
        var response = OverpassResponse.Deserialize(json);
        response.Resolve();
        var routes = BusRouteParser.ParseRoutes(response);
        Assert.AreEqual(1, routes.Count);
        Assert.AreEqual(3, routes[0].geometry.Count);
        Assert.AreEqual("First", routes[0].stops[0].stopName);
    }

    [Test]
    public void ReturnRouteDoesNotMutateOutboundStopHeadings()
    {
        var route = new BusRouteParser.ParsedBusRoute();
        route.stops.Add(new BusStop { latitude = 1, longitude = 1, headingDegrees = 90 });
        route.stops.Add(new BusStop { latitude = 1, longitude = 1.001, headingDegrees = 90 });
        route.geometry.Add((1, 1)); route.geometry.Add((1, 1.001));
        var reversed = BusRouteParser.GenerateReturnRoutes(new System.Collections.Generic.List<BusRouteParser.ParsedBusRoute> { route });
        Assert.AreEqual(90f, route.stops[0].headingDegrees);
        Assert.AreNotSame(route.stops[0], reversed[0].stops[1]);
    }

    [Test]
    public void ReverseOneWayAllowsOnlyReverseTravelAndCanBeSnapped()
    {
        var response = OverpassResponse.Deserialize("{\"elements\":[{\"type\":\"way\",\"id\":1,\"tags\":{\"highway\":\"residential\",\"oneway\":\"-1\"},\"geometry\":[{\"lat\":0,\"lon\":0},{\"lat\":0,\"lon\":0.001}]}]}");
        var graph = RoadGraph.BuildFromOverpassWays(response, null);
        Assert.AreEqual(0, graph.FindPathAStar(0, 1).Count);
        Assert.AreEqual(2, graph.FindPathAStar(1, 0).Count);
        Assert.IsTrue(graph.TryProjectToNearestSegment(new Vector3(50f, 0f, 2f), out var point, out _, out _, out float distance));
        Assert.AreEqual(0f, point.z, 0.001f);
        Assert.AreEqual(2f, distance, 0.001f);
    }

    // ── Route corridor planning (3.7A) ─────────────────────────────────

    static RoadGraph TwoWayStreet() => RoadGraph.BuildFromOverpassWays(OverpassResponse.Deserialize(
        "{\"elements\":[{\"type\":\"way\",\"id\":1,\"tags\":{\"highway\":\"residential\"},\"geometry\":[{\"lat\":0,\"lon\":0},{\"lat\":0,\"lon\":0.001}]}]}"), null);

    [Test]
    public void StopSideOfTheRoadGivesItsDirectionOfTravel()
    {
        Assert.AreEqual(1, RouteCorridorPlanner.InferDirection(new Vector3(0f, 0f, 5f), Vector3.right, drivesOnLeft: true));
        Assert.AreEqual(-1, RouteCorridorPlanner.InferDirection(new Vector3(0f, 0f, 5f), Vector3.right, drivesOnLeft: false));
        Assert.AreEqual(0, RouteCorridorPlanner.InferDirection(new Vector3(0f, 0f, 1f), Vector3.right, drivesOnLeft: true),
            "a stop on the centreline does not reveal a side");

        var graph = TwoWayStreet();
        Assert.IsTrue(RouteCorridorPlanner.TrySnap(graph, new Vector3(20f, 0f, 5f), 60f, true, out var north));
        Assert.Greater(RouteCorridorPlanner.TravelDirection(graph, north).x, 0.9f,
            "north kerb of an east-west street is eastbound under left-hand traffic");
        Assert.IsTrue(RouteCorridorPlanner.TrySnap(graph, new Vector3(20f, 0f, -5f), 60f, true, out var south));
        Assert.Less(RouteCorridorPlanner.TravelDirection(graph, south).x, -0.9f);
        Assert.IsTrue(RouteCorridorPlanner.TrySnap(graph, new Vector3(20f, 0f, 5f), 60f, null, out var open));
        Assert.AreEqual(0, open.direction);
        Assert.IsFalse(RouteCorridorPlanner.TrySnap(graph, new Vector3(20f, 0f, 80f), 60f, true, out _));
    }

    [Test]
    public void DirectedStopsRouteForwardAndTheWrongOrderMustTurnAround()
    {
        var graph = TwoWayStreet();
        RouteCorridorPlanner.TrySnap(graph, new Vector3(20f, 0f, 5f), 60f, true, out var east1);
        RouteCorridorPlanner.TrySnap(graph, new Vector3(90f, 0f, 5f), 60f, true, out var east2);
        Assert.IsTrue(RouteCorridorPlanner.TryBuildPath(graph, new[] { east1, east2 }, out var outbound));
        Assert.AreEqual(0, outbound.uTurns);
        Assert.AreEqual(70f, outbound.lengthMeters, 1f);

        Assert.IsTrue(RouteCorridorPlanner.TryBuildPath(graph, new[] { east2, east1 }, out var wrongWay));
        Assert.GreaterOrEqual(wrongWay.uTurns, 1, "eastbound stops visited westward need a turn-around");

        RouteCorridorPlanner.TrySnap(graph, new Vector3(90f, 0f, -5f), 60f, true, out var west1);
        RouteCorridorPlanner.TrySnap(graph, new Vector3(20f, 0f, -5f), 60f, true, out var west2);
        Assert.IsTrue(RouteCorridorPlanner.TryBuildPath(graph, new[] { west1, west2 }, out var back));
        Assert.AreEqual(0, back.uTurns, "the return trip uses the westbound stops");
    }

    [Test]
    public void CorridorsAreDeduplicatedOrderedAlongTheRoadAndChunked()
    {
        var points = new List<Vector3>
        {
            new Vector3(300f, 0f, 0f), new Vector3(0f, 0f, 0f), new Vector3(100f, 0f, 3f),
            new Vector3(200f, 0f, -3f), new Vector3(110f, 0f, 0f)
        };
        var travel = new List<Vector3> { Vector3.right, Vector3.right, Vector3.right, Vector3.right, Vector3.zero };
        var members = new List<int> { 0, 1, 2, 3, 4 };
        Assert.Greater(Mathf.Abs(RouteCorridorPlanner.PrincipalAxis(points, members).x), 0.99f);

        var unique = RouteCorridorPlanner.Deduplicate(points, travel, members, 25f);
        Assert.AreEqual(4, unique.Count, "the undirected stop 10 m from a directed one is the same stop");
        Assert.IsFalse(unique.Contains(4));

        var order = RouteCorridorPlanner.OrderCorridor(points, travel, unique, Vector3.right);
        for (int i = 1; i < order.Count; i++)
            Assert.Greater(points[order[i]].x, points[order[i - 1]].x);

        var along = new List<int>();
        var against = new List<int>();
        RouteCorridorPlanner.SplitByTravelDirection(new List<Vector3> { Vector3.right, Vector3.left, Vector3.zero },
            new List<int> { 0, 1, 2 }, Vector3.right, along, against);
        CollectionAssert.AreEquivalent(new[] { 0, 2 }, along);
        CollectionAssert.AreEquivalent(new[] { 1, 2 }, against);

        var chunks = RouteCorridorPlanner.ChunkCorridor(new List<int>(System.Linq.Enumerable.Range(0, 41)), 40);
        Assert.AreEqual(2, chunks.Count);
        Assert.AreEqual(21, chunks[0].Count);
        Assert.AreEqual(20, chunks[1].Count);
    }

    [Test]
    public void DifficultyFollowsRoadsStopsAndHills()
    {
        Assert.AreEqual(2, RouteCorridorPlanner.ClassifyDifficulty(20f, 10, 0.8f, 0f), "highway");
        Assert.AreEqual(4, RouteCorridorPlanner.ClassifyDifficulty(6f, 25, 0f, 0f), "urban dense");
        Assert.AreEqual(3, RouteCorridorPlanner.ClassifyDifficulty(10f, 15, 0.2f, 0f), "suburban");
        Assert.AreEqual(4, RouteCorridorPlanner.ClassifyDifficulty(10f, 15, 0.2f, 0.7f), "hills add one");
        Assert.AreEqual(5, RouteCorridorPlanner.ClassifyDifficulty(6f, 25, 0f, 0.9f));
        Assert.AreEqual(2, RouteCorridorPlanner.ClassifyDifficulty(20f, 10, -1f, 0f), "unknown roads fall back to stop spacing");
        Assert.AreEqual(1, RouteCorridorPlanner.CountReversals(new[] { Vector3.zero, new Vector3(10f, 0f, 0f), Vector3.zero }));
    }

    [Test]
    public void StreamingSpinnerWaitsBeforeShowingAndHiding()
    {
        Assert.IsFalse(TileStreamingIndicator.NextVisible(false, 0.3f, 0f, 0.4f, 0.3f));
        Assert.IsTrue(TileStreamingIndicator.NextVisible(false, 0.4f, 0f, 0.4f, 0.3f));
        Assert.IsTrue(TileStreamingIndicator.NextVisible(true, 0f, 0.2f, 0.4f, 0.3f));
        Assert.IsFalse(TileStreamingIndicator.NextVisible(true, 0f, 0.3f, 0.4f, 0.3f));
        Assert.IsTrue(TileStreamingIndicator.IsStreaming(1, 0));
        Assert.IsFalse(TileStreamingIndicator.IsStreaming(0, 0));
    }

    [Test]
    public void RouteDestinationPrefersExplicitNameThenLastStop()
    {
        var route = ScriptableObject.CreateInstance<BusRoute>();
        try
        {
            route.busStops = new[] { new BusStop { stopName = "CBD" }, new BusStop { stopName = "Kikuyu" } };
            route.destinationName = "";
            Assert.AreEqual("Kikuyu", route.Destination);
            route.destinationName = " Westlands ";
            Assert.AreEqual("Westlands", route.Destination);
        }
        finally { Object.DestroyImmediate(route); }
    }
}
