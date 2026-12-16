using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

public class MirrorAndViolationTests
{
    // ── Mirrors: tiers and budget ───────────────────────────────────────────

    [TestCase(0, 0)]
    [TestCase(1, 256)]
    [TestCase(2, 512)]
    [TestCase(3, 512)]
    [TestCase(5, 512)]
    public void MirrorResolution_FollowsTheQualityTier(int quality, int expected)
    {
        Assert.That(MirrorPolicy.ResolutionFor(quality), Is.EqualTo(expected));
        Assert.That(MirrorPolicy.MirrorsEnabled(quality), Is.EqualTo(expected > 0), "the lowest tier has no live mirrors");
    }

    [Test]
    public void MirrorTexture_KeepsTheGlassProportions()
    {
        Assert.That(MirrorPolicy.TextureSize(512, new Vector2(.28f, .42f)), Is.EqualTo(new Vector2Int(341, 512)));
        Assert.That(MirrorPolicy.TextureSize(512, new Vector2(.34f, .1f)), Is.EqualTo(new Vector2Int(512, 151)));
        Assert.That(MirrorPolicy.TextureSize(256, new Vector2(.2f, .2f)), Is.EqualTo(new Vector2Int(256, 256)));
        Assert.That(MirrorPolicy.TextureSize(0, new Vector2(.2f, .2f)), Is.EqualTo(Vector2Int.zero));
    }

    [Test]
    public void Mirror_RendersAtMostOncePerFrameAndOnlyWhenSeen()
    {
        var door = MirrorPolicy.Kind.LeftDoor;
        Assert.That(MirrorPolicy.ShouldRender(door, true, 3f, 60f, false), Is.True);
        Assert.That(MirrorPolicy.ShouldRender(door, true, 3f, 60f, true), Is.False, "one render per mirror per frame");
        Assert.That(MirrorPolicy.ShouldRender(door, false, 3f, 60f, false), Is.False, "glass off screen costs nothing");
        Assert.That(MirrorPolicy.ShouldRender(door, true, 80f, 0f, false), Is.False, "a distant mirror is a few pixels");
        Assert.That(MirrorPolicy.ShouldRender(MirrorPolicy.Kind.NearsideBlindSpot, true, 3f, 10f, false), Is.True);
        Assert.That(MirrorPolicy.ShouldRender(MirrorPolicy.Kind.NearsideBlindSpot, true, 3f, 50f, false), Is.False,
            "the kerb mirror is for manoeuvring speed");
    }

    // ── Mirrors: layout ─────────────────────────────────────────────────────

    static readonly Bounds Body = new Bounds(new Vector3(0f, 1.6f, 0f), new Vector3(2.5f, 3.2f, 12f));
    const float Front = 6f;
    static readonly Vector3 Eye = new Vector3(.55f, 1.9f, 4.6f);

    static MirrorPolicy.Plan Find(List<MirrorPolicy.Plan> plans, MirrorPolicy.Kind kind)
    {
        foreach (var plan in plans) if (plan.kind == kind) return plan;
        Assert.Fail($"no {kind} mirror");
        return default;
    }

    [Test]
    public void Layout_HasDoorInteriorAndNearsideMirrors()
    {
        var plans = MirrorPolicy.PlanLayout(Body, Front, Eye, true, true);
        Assert.That(plans.Count, Is.EqualTo(4));
        var left = Find(plans, MirrorPolicy.Kind.LeftDoor);
        var right = Find(plans, MirrorPolicy.Kind.RightDoor);
        var interior = Find(plans, MirrorPolicy.Kind.Interior);
        var kerb = Find(plans, MirrorPolicy.Kind.NearsideBlindSpot);

        Assert.That(left.centre.x, Is.LessThan(Body.min.x), "door mirrors hang outside the body");
        Assert.That(right.centre.x, Is.GreaterThan(Body.max.x));
        Assert.That(left.centre.z, Is.GreaterThan(Front), "on arms ahead of the windscreen");
        Assert.That(Mathf.Abs(interior.centre.x), Is.LessThan(Body.extents.x), "the interior mirror is inside the cab");
        Assert.That(interior.centre.z, Is.LessThan(Front));
        Assert.That(interior.centre.y, Is.LessThan(Body.max.y));
        Assert.That(kerb.centre.x, Is.LessThan(0f), "under left-hand traffic the kerb and the doors are on the left");
        Assert.That(kerb.centre.y, Is.LessThan(left.centre.y));
        Assert.That(kerb.view.y, Is.LessThan(-.5f), "the kerb mirror looks down");

        Assert.That(MirrorPolicy.PlanLayout(Body, Front, Eye, true, false).Count, Is.EqualTo(3), "the kerb mirror is optional");
        Assert.That(Find(MirrorPolicy.PlanLayout(Body, Front, Eye, false, true), MirrorPolicy.Kind.NearsideBlindSpot).centre.x,
            Is.GreaterThan(0f), "right-hand traffic puts it on the right");
    }

    [Test]
    public void Glass_ReflectsTheDriversLineOfSightIntoTheMirrorsView()
    {
        foreach (var plan in MirrorPolicy.PlanLayout(Body, Front, Eye, true, true))
        {
            Vector3 sight = (plan.centre - Eye).normalized;
            Vector3 reflected = Vector3.Reflect(sight, plan.normal);
            Assert.That(Vector3.Distance(reflected, plan.view.normalized), Is.LessThan(1e-3f), plan.kind.ToString());
            Assert.That(Vector3.Dot(plan.normal, Eye - plan.centre), Is.GreaterThan(0f), "the glass faces the driver");
        }
        var door = MirrorPolicy.PlanLayout(Body, Front, Eye, true, false)[0];
        Assert.That(door.view.z, Is.LessThan(-.9f), "door mirrors look back along the bus");
    }

    // ── Violations: speeding ────────────────────────────────────────────────

    [Test]
    public void Speeding_PenaltyScalesWithTheMargin()
    {
        Assert.That(ViolationRules.SpeedingPenalty(2f), Is.Zero, "speedometer tolerance");
        Assert.That(ViolationRules.BandFor(2f), Is.EqualTo(ViolationRules.SpeedingBand.None));
        Assert.That(ViolationRules.BandFor(6f), Is.EqualTo(ViolationRules.SpeedingBand.Minor));
        Assert.That(ViolationRules.BandFor(14f), Is.EqualTo(ViolationRules.SpeedingBand.Serious));
        Assert.That(ViolationRules.BandFor(25f), Is.EqualTo(ViolationRules.SpeedingBand.Dangerous));
        float previous = 0f;
        for (float margin = 4f; margin <= 40f; margin += 2f)
        {
            float penalty = ViolationRules.SpeedingPenalty(margin);
            Assert.That(penalty, Is.GreaterThan(previous), $"{margin} km/h over");
            previous = penalty;
        }
        Assert.That(ViolationRules.SpeedingPenalty(20f) - ViolationRules.SpeedingPenalty(19f), Is.GreaterThan(5f),
            "crossing into dangerous speeding is a step, not a nudge");
    }

    [Test]
    public void SpeedLimit_ComesFromTheWayAsTheRoadGraphStoresIt()
    {
        var tagged = new OSMWay(); tagged.tags["highway"] = "residential"; tagged.tags["maxspeed"] = "30";
        Assert.That(RoadGraph.SpeedLimitKmh(tagged), Is.EqualTo(30f));
        var untagged = new OSMWay(); untagged.tags["highway"] = "primary";
        Assert.That(RoadGraph.SpeedLimitKmh(untagged), Is.GreaterThan(RoadGraph.SpeedLimitKmh(tagged)));
    }

    // ── Violations: signals, pedestrians, junctions ─────────────────────────

    [Test]
    public void Amber_GivesTheDriverAMomentToReact()
    {
        Assert.That(ViolationRules.IsAmberViolation(.2f), Is.False);
        Assert.That(ViolationRules.IsAmberViolation(1.5f), Is.True);
    }

    [Test]
    public void DistanceToBody_MeasuresFromTheWholeBusNotItsCentre()
    {
        Vector3 centre = Vector3.zero, forward = Vector3.forward;
        Assert.That(ViolationRules.DistanceToBody(new Vector3(0f, 0f, 5.5f), centre, forward, 1.25f, 6f), Is.Zero, "under the front of a 12 m bus");
        Assert.That(ViolationRules.DistanceToBody(new Vector3(0f, 0f, 7f), centre, forward, 1.25f, 6f), Is.EqualTo(1f).Within(1e-4f));
        Assert.That(ViolationRules.DistanceToBody(new Vector3(2.25f, 0f, 0f), centre, forward, 1.25f, 6f), Is.EqualTo(1f).Within(1e-4f));
        Assert.That(ViolationRules.DistanceToBody(new Vector3(7f, 0f, 0f), centre, Vector3.right, 1.25f, 6f), Is.EqualTo(1f).Within(1e-4f),
            "the body turns with the bus");
    }

    [Test]
    public void JunctionBox_ClearsABusAtTheStopLineButNotOneAcrossTheMouth()
    {
        float core = ViolationRules.JunctionCoreRadius(7f);
        Vector3 junction = Vector3.zero;
        // A 12 m bus heading +Z, its front 6 m short of the junction centre: waiting at the line.
        Vector3 waiting = new Vector3(0f, 0f, -12f);
        Assert.That(ViolationRules.DistanceToBody(junction, waiting, Vector3.forward, 1.25f, 6f), Is.GreaterThan(core));
        // Its nose 3 m further on, across the mouth of the junction.
        Vector3 blocking = new Vector3(0f, 0f, -9f);
        Assert.That(ViolationRules.DistanceToBody(junction, blocking, Vector3.forward, 1.25f, 6f), Is.LessThanOrEqualTo(core));
        Assert.That(ViolationRules.JunctionCoreRadius(2f), Is.GreaterThanOrEqualTo(1.5f), "a lane junction still has a box");
    }

    // ── Violations: turns ───────────────────────────────────────────────────

    static readonly List<OSMTurnRestriction> Restrictions = new List<OSMTurnRestriction>
    {
        new OSMTurnRestriction { fromWay = 1, viaNode = 10, toWay = 2, kind = "no_left_turn" },
        new OSMTurnRestriction { fromWay = 5, viaNode = 20, toWay = 6, kind = "only_straight_on" },
    };

    [Test]
    public void Restriction_NoTurnBansThatMoveOnly()
    {
        Assert.That(ViolationRules.BrokenRestriction(Restrictions, 1, 10, 2), Is.Not.Null);
        Assert.That(ViolationRules.BrokenRestriction(Restrictions, 1, 10, 3), Is.Null);
        Assert.That(ViolationRules.BrokenRestriction(Restrictions, 4, 10, 2), Is.Null, "another approach is not restricted");
        Assert.That(ViolationRules.BrokenRestriction(Restrictions, 1, 11, 2), Is.Null, "another junction is not restricted");
    }

    [Test]
    public void Restriction_OnlyTurnBansEveryOtherMove()
    {
        Assert.That(ViolationRules.BrokenRestriction(Restrictions, 5, 20, 6), Is.Null);
        Assert.That(ViolationRules.BrokenRestriction(Restrictions, 5, 20, 7), Is.Not.Null);
        Assert.That(ViolationRules.BrokenRestriction(Restrictions, 5, 20, 5), Is.Null, "staying on the same way is not a turn");
    }

    [Test]
    public void WrongWay_IsEnteringAOneWayStreetAgainstItsFlow()
    {
        Vector3 segment = Vector3.forward;
        Assert.That(ViolationRules.IsWrongWay(Vector3.back, segment, 1), Is.True);
        Assert.That(ViolationRules.IsWrongWay(Vector3.forward, segment, 1), Is.False);
        Assert.That(ViolationRules.IsWrongWay(Vector3.forward, segment, -1), Is.True, "oneway=-1 flows from the last node");
        Assert.That(ViolationRules.IsWrongWay(Vector3.back, segment, 0), Is.False, "two-way street");
        Assert.That(ViolationRules.IsWrongWay(Vector3.right, segment, 1), Is.False, "crossing it is not driving down it");
    }

    [Test]
    public void TurnName_ReadsLeftAndRight()
    {
        Assert.That(ViolationRules.TurnName(Vector3.forward, Vector3.right), Is.EqualTo("right"));
        Assert.That(ViolationRules.TurnName(Vector3.forward, Vector3.left), Is.EqualTo("left"));
        Assert.That(ViolationRules.TurnName(Vector3.forward, new Vector3(.1f, 0f, 1f)), Is.EqualTo("straight on"));
        Assert.That(ViolationRules.TurnName(Vector3.forward, Vector3.back), Is.EqualTo("U-turn"));
    }

    [Test]
    public void RestrictionRelation_IsReadFromItsTagsAndMembers()
    {
        var tags = new Dictionary<string, string> { { "type", "restriction" }, { "restriction", "no_right_turn" } };
        var members = new List<(string, long, string)> { ("way", 1, "from"), ("node", 10, "via"), ("way", 2, "to") };
        var restriction = OSMTurnRestriction.FromRelation(99, tags, members);
        Assert.That(restriction, Is.Not.Null);
        Assert.That(restriction.fromWay, Is.EqualTo(1));
        Assert.That(restriction.viaNode, Is.EqualTo(10));
        Assert.That(restriction.toWay, Is.EqualTo(2));
        Assert.That(restriction.IsMandatory, Is.False);

        var viaWay = new List<(string, long, string)> { ("way", 1, "from"), ("way", 3, "via"), ("way", 2, "to") };
        Assert.That(OSMTurnRestriction.FromRelation(99, tags, viaWay), Is.Null, "way-via restrictions are not modelled");
        var exempt = new Dictionary<string, string>(tags) { { "except", "psv;bicycle" } };
        Assert.That(OSMTurnRestriction.FromRelation(99, exempt, members), Is.Null, "buses are exempt");
        var busOnly = new Dictionary<string, string> { { "type", "restriction" }, { "restriction:bus", "only_left_turn" } };
        Assert.That(OSMTurnRestriction.FromRelation(99, busOnly, members).IsMandatory, Is.True);
        var route = new Dictionary<string, string> { { "type", "route" } };
        Assert.That(OSMTurnRestriction.FromRelation(99, route, members), Is.Null);
    }

    [Test]
    public void RoadDownload_CarriesTurnRestrictions()
    {
        string query = OverpassQueryBuilder.RoadsQuery(-1, 36, -0.9, 36.1);
        Assert.That(query, Does.Contain("relation[type=restriction]"));
        Assert.That(query, Does.Contain("way[highway"));

        const string json = "{\"elements\":[" +
            "{\"type\":\"way\",\"id\":1,\"nodes\":[10,11],\"tags\":{\"highway\":\"residential\"},\"geometry\":[{\"lat\":-1.0,\"lon\":36.0},{\"lat\":-1.001,\"lon\":36.0}]}," +
            "{\"type\":\"way\",\"id\":2,\"nodes\":[10,12],\"tags\":{\"highway\":\"residential\"},\"geometry\":[{\"lat\":-1.0,\"lon\":36.0},{\"lat\":-1.0,\"lon\":36.001}]}," +
            "{\"type\":\"relation\",\"id\":99,\"tags\":{\"type\":\"restriction\",\"restriction\":\"no_left_turn\"},\"members\":[" +
            "{\"type\":\"way\",\"ref\":1,\"role\":\"from\"},{\"type\":\"node\",\"ref\":10,\"role\":\"via\"},{\"type\":\"way\",\"ref\":2,\"role\":\"to\"}]}]}";
        var data = OSMParser.ParseOverpassJson(json);
        Assert.That(data.ways.Count, Is.EqualTo(2));
        Assert.That(data.restrictions.Count, Is.EqualTo(1));
        Assert.That(data.restrictions[0].kind, Is.EqualTo("no_left_turn"));
    }

    // ── Violations: costs and debrief ───────────────────────────────────────

    [Test]
    public void Costs_WeighTheSeriousOnesHeavier()
    {
        Assert.That(ViolationRules.XpCost(10f), Is.EqualTo(40));
        Assert.That(ViolationRules.XpCost(-3f), Is.Zero);
        Assert.That(ViolationRules.ReputationCost(TrafficViolationType.PedestrianConflict, 15f),
            Is.GreaterThan(ViolationRules.ReputationCost(TrafficViolationType.YellowLight, 4f)));
        Assert.That(ViolationRules.ReputationCost(TrafficViolationType.Speeding, 30f),
            Is.GreaterThan(ViolationRules.ReputationCost(TrafficViolationType.Speeding, 3f)));
        Assert.That(ViolationRules.BasePenalty(TrafficViolationType.PedestrianConflict),
            Is.GreaterThan(ViolationRules.BasePenalty(TrafficViolationType.YellowLight)));
    }

    [Test]
    public void Debrief_ListsViolationsByKindWorstFirst()
    {
        var clean = new MissionResult();
        Assert.That(MissionResultUI.ViolationLog(clean, 3), Does.StartWith("Clean drive"));

        var result = new MissionResult();
        result.violationLog.Add(new ViolationLogEntry { label = "Amber light", description = "Crossed on amber", penalty = 4f });
        result.violationLog.Add(new ViolationLogEntry { label = "Speeding", description = "58 km/h in a 50 zone, over by 8", penalty = 6f });
        result.violationLog.Add(new ViolationLogEntry { label = "Speeding", description = "74 km/h in a 50 zone, dangerously over by 24", penalty = 21f });
        result.totalViolations = 3;

        string log = MissionResultUI.ViolationLog(result, 3);
        string[] lines = log.Split('\n');
        Assert.That(lines.Length, Is.EqualTo(2));
        Assert.That(lines[0], Does.StartWith("Speeding ×2"));
        Assert.That(lines[0], Does.Contain("dangerously"), "the worst of the kind is shown");
        Assert.That(lines[0], Does.Contain("−27 pts"));
        Assert.That(lines[1], Does.StartWith("Amber light ×1"));

        string folded = MissionResultUI.ViolationLog(result, 1);
        Assert.That(folded, Does.StartWith("+3 more"));
    }

    [Test]
    public void ViolationSystem_RecordsAmberOnceAndKeepsTheLog()
    {
        var go = new GameObject("ViolationLogTest");
        try
        {
            var system = go.AddComponent<ExtendedTrafficViolationSystem>();
            system.RecordSignalViolation(false);
            system.RecordSignalViolation(false);
            Assert.That(system.GetViolationCount(TrafficViolationType.YellowLight), Is.EqualTo(1), "one incident, one record");
            Assert.That(system.TotalPenalty, Is.EqualTo(ViolationRules.BasePenalty(TrafficViolationType.YellowLight)));
            system.ResetViolationLog();
            Assert.That(system.TotalViolationCount, Is.Zero);
        }
        finally { Object.DestroyImmediate(go); }
    }
}
