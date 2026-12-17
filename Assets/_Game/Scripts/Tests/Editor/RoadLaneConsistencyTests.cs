using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// The traffic graph's lanes must lie on the asphalt the road mesh draws. When they
/// did not, the asphalt rail pulled every car in an outer lane back each frame and
/// traffic visibly slid sideways.
/// </summary>
public class RoadLaneConsistencyTests
{
    static Dictionary<string, string> Tags(params string[] pairs)
    {
        var tags = new Dictionary<string, string>();
        for (int i = 0; i + 1 < pairs.Length; i += 2) tags[pairs[i]] = pairs[i + 1];
        return tags;
    }

    static readonly Dictionary<string, string>[] Ways =
    {
        Tags("highway", "residential"),
        Tags("highway", "tertiary"),
        Tags("highway", "secondary"),
        Tags("highway", "primary"),
        Tags("highway", "trunk"),
        Tags("highway", "motorway"),
        Tags("highway", "motorway_link"),
        Tags("highway", "service"),
        Tags("highway", "residential", "oneway", "yes"),
        Tags("highway", "primary", "oneway", "yes"),
        Tags("highway", "primary", "lanes", "6"),
        Tags("highway", "secondary", "lanes", "3"),
        Tags("highway", "primary", "lanes:forward", "2", "lanes:backward", "1"),
        Tags("highway", "secondary", "lanes:forward", "1", "lanes:backward", "1", "lanes:both_ways", "1"),
        Tags("highway", "residential", "lanes", "1"),
        Tags("highway", "tertiary", "junction", "roundabout"),
        Tags("highway", "residential", "width", "9"),
    };

    static string Describe(Dictionary<string, string> tags)
    {
        var parts = new List<string>();
        foreach (var pair in tags) parts.Add(pair.Key + "=" + pair.Value);
        return string.Join(";", parts);
    }

    [Test]
    public void EveryGraphLaneLiesOnTheDrawnRoad()
    {
        foreach (var tags in Ways)
        {
            var way = new OSMWay { tags = tags };
            RoadGraph.WayLanes lanes = RoadGraph.LanesOf(tags);
            float drawnHalf = way.GetRoadWidth() * .5f;
            // The outer edge of the outermost lane, as AIRoadGraph.GetRoadHalfWidth spaces it.
            float graphHalf = lanes.sharedLane ? lanes.laneWidth * .5f
                : lanes.oneWay ? lanes.total * lanes.laneWidth * .5f
                : Mathf.Max(lanes.forward, lanes.backward) * lanes.laneWidth;
            Assert.LessOrEqual(graphHalf, drawnHalf + 1e-3f, Describe(tags) + ": a graph lane is off the drawn asphalt");
            // Shoulders, a median and the 4 m minimum ribbon add drawn width with no
            // lane; anything more is a drawn lane the graph never uses.
            Assert.GreaterOrEqual(graphHalf, drawnHalf - 1.2f, Describe(tags) + ": the graph leaves a drawn lane empty");
        }
    }

    [Test]
    public void GraphLaneWidthIsTheDrawnLaneWidth()
    {
        foreach (var tags in Ways)
            Assert.AreEqual(new OSMWay { tags = tags }.GetLaneWidthMeters(), RoadGraph.LanesOf(tags).laneWidth, 1e-4f, Describe(tags));
    }

    [Test]
    public void AnUntaggedStreetHasOneLaneEachWay()
    {
        var lanes = RoadGraph.LanesOf(Tags("highway", "residential"));
        Assert.IsFalse(lanes.oneWay);
        Assert.IsFalse(lanes.sharedLane);
        Assert.AreEqual(1, lanes.forward);
        Assert.AreEqual(1, lanes.backward);
    }

    [Test]
    public void AnUntaggedPrimaryRoadHasTwoLanesEachWayAsDrawn()
    {
        var lanes = RoadGraph.LanesOf(Tags("highway", "primary"));
        Assert.AreEqual(2, lanes.forward);
        Assert.AreEqual(2, lanes.backward);
    }

    [Test]
    public void RoundaboutsAndMotorwayLinksAreOneWay()
    {
        Assert.IsTrue(RoadGraph.LanesOf(Tags("highway", "tertiary", "junction", "roundabout")).oneWay);
        Assert.IsTrue(RoadGraph.LanesOf(Tags("highway", "motorway_link")).oneWay);
        Assert.IsFalse(RoadGraph.LanesOf(Tags("highway", "tertiary", "junction", "roundabout", "oneway", "no")).oneWay,
            "an explicit oneway tag wins");
    }

    [Test]
    public void ABuiltGraphGivesAnUntaggedStreetOneLanePerDirection()
    {
        const string json = "{\"elements\":[{\"type\":\"way\",\"id\":7,\"tags\":{\"highway\":\"residential\"},\"geometry\":[{\"lat\":-1,\"lon\":36},{\"lat\":-1,\"lon\":36.001}]}]}";
        var graph = RoadGraph.BuildFromOverpassWays(OverpassResponse.Deserialize(json), null);
        Assert.That(graph.nodes[0].edges[0].laneCount, Is.EqualTo(1));
        Assert.That(graph.nodes[1].edges[0].laneCount, Is.EqualTo(1));
    }

    [Test]
    public void AGraphBakedWithoutPerLinkLanesIsOutdated()
    {
        var outdated = new[]
        {
            new AIRoadGraph.RoadNode { laneCount = 2, nextNodeIndices = new[] { 1 } },
            new AIRoadGraph.RoadNode { laneCount = 2, nextNodeIndices = new[] { 0 } },
        };
        Assert.IsFalse(AIRoadGraph.LinkLaneDataComplete(outdated));

        var current = new[]
        {
            new AIRoadGraph.RoadNode { nextNodeIndices = new[] { 1 }, outgoingLaneCounts = new[] { 1 } },
            new AIRoadGraph.RoadNode { nextNodeIndices = new[] { 0 }, outgoingLaneCounts = new[] { 1 } },
            new AIRoadGraph.RoadNode { nextNodeIndices = new int[0] },
        };
        Assert.IsTrue(AIRoadGraph.LinkLaneDataComplete(current));
        Assert.IsFalse(AIRoadGraph.LinkLaneDataComplete(null));
        Assert.IsFalse(AIRoadGraph.LinkLaneDataComplete(new AIRoadGraph.RoadNode[0]));
    }
}
