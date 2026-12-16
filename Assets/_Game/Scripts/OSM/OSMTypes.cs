using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

[System.Serializable]
public class OSMNode
{
    public long id;
    public double lat;
    public double lon;
}

[System.Serializable]
public class OSMWay
{
    public long id;
    public List<long> nodeRefs = new List<long>();
    // Populated by OSMParser, not Unity's scene serializer.
    [System.NonSerialized] public Dictionary<string, string> tags = new Dictionary<string, string>();

    public bool IsRoad()
    {
        if (!tags.ContainsKey("highway"))
            return false;

        string highway = tags["highway"];
        return highway != "footway"
            && highway != "cycleway"
            && highway != "path"
            && highway != "steps"
            && highway != "pedestrian"
            && highway != "construction"
            && highway != "bridleway";
    }

    public string GetRoadType()
    {
        return tags != null && tags.TryGetValue("highway", out var type) ? type : "unknown";
    }

    public bool IsOneWay()
    {
        if (tags == null)
            return false;

        if (tags.TryGetValue("oneway", out var oneway))
        {
            oneway = oneway.Trim().ToLowerInvariant();
            return oneway == "yes" || oneway == "1" || oneway == "true" || oneway == "-1";
        }

        string highway = GetRoadType();
        return highway == "motorway" || highway == "motorway_link";
    }

    public int GetOneWayDirectionSign()
    {
        if (tags == null || !tags.TryGetValue("oneway", out var oneway))
            return IsOneWay() ? 1 : 0;

        oneway = oneway.Trim().ToLowerInvariant();
        if (oneway == "-1")
            return -1;
        if (oneway == "yes" || oneway == "1" || oneway == "true")
            return 1;
        return 0;
    }

    public int GetLaneCount()
    {
        if (tags != null)
        {
            if (tags.TryGetValue("lanes", out var lanesRaw) && int.TryParse(lanesRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int lanes))
                return Mathf.Clamp(lanes, 1, 8);

            int forward = 0;
            int backward = 0;
            bool hasForward = tags.TryGetValue("lanes:forward", out var fwdRaw) && int.TryParse(fwdRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out forward);
            bool hasBackward = tags.TryGetValue("lanes:backward", out var bwdRaw) && int.TryParse(bwdRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out backward);
            if (hasForward || hasBackward)
            {
                int total = Mathf.Max(0, forward) + Mathf.Max(0, backward);
                if (tags.TryGetValue("lanes:both_ways", out var bwRaw) && int.TryParse(bwRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bothWays))
                    total += Mathf.Max(0, bothWays);
                if (total > 0)
                    return Mathf.Clamp(total, 1, 8);
            }
        }

        string highway = GetRoadType();
        switch (highway)
        {
            case "motorway":
                return IsOneWay() ? 3 : 6;
            case "trunk":
                return IsOneWay() ? 2 : 4;
            case "primary":
                return IsOneWay() ? 2 : 4;
            case "secondary":
                return 2;
            case "service":
                return 1;
            default:
                return 2;
        }
    }

    public int GetForwardLaneCount()
    {
        if (tags != null && tags.TryGetValue("lanes:forward", out var fwdRaw) && int.TryParse(fwdRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fwd))
            return Mathf.Clamp(fwd, 1, 8);

        int total = GetLaneCount();
        if (IsOneWay()) return total;
        return Mathf.Max(1, total / 2);
    }

    public int GetBackwardLaneCount()
    {
        if (IsOneWay()) return 0;
        if (tags != null && tags.TryGetValue("lanes:backward", out var bwdRaw) && int.TryParse(bwdRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bwd))
            return Mathf.Clamp(bwd, 1, 8);

        int total = GetLaneCount();
        return Mathf.Max(1, total - GetForwardLaneCount());
    }

    public float GetLaneWidthMeters()
    {
        float laneWidth;
        if (tags != null && tags.TryGetValue("width", out var widthRaw) &&
            float.TryParse(widthRaw.ToLowerInvariant().Replace("m", "").Trim(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out float width))
        {
            laneWidth = Mathf.Clamp(width / Mathf.Max(1, GetLaneCount()), 2.6f, 4.2f);
        }
        else
        {
            string highway = GetRoadType();
            switch (highway)
            {
                case "motorway":
                case "trunk":
                    laneWidth = 3.6f;
                    break;
                case "primary":
                case "secondary":
                    laneWidth = 3.3f;
                    break;
                case "service":
                    laneWidth = 2.8f;
                    break;
                default:
                    laneWidth = 3.1f;
                    break;
            }
        }

        // The road ribbon and the traffic graph share this floor. Without it the
        // graph could space a wide imported bus into a lane whose asphalt still
        // ends under the model's wheels.
        return RoadWidthPolicy.Fit(laneWidth);
    }

    public bool IsJunction()
    {
        return tags != null && tags.TryGetValue("junction", out var junction) && !string.IsNullOrWhiteSpace(junction);
    }

    public bool TryGetSpeedLimitKmh(out float speedLimitKmh)
    {
        speedLimitKmh = 0f;
        if (tags == null || !tags.TryGetValue("maxspeed", out var maxSpeedRaw) || string.IsNullOrWhiteSpace(maxSpeedRaw))
            return false;

        string cleaned = maxSpeedRaw.Trim().ToLowerInvariant();
        bool isMph = cleaned.Contains("mph");
        cleaned = cleaned.Replace("km/h", "").Replace("kph", "").Replace("mph", "").Trim();
        if (!float.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
            return false;

        speedLimitKmh = isMph ? parsed * 1.60934f : parsed;
        return speedLimitKmh > 0f;
    }

    public string GetDisplayName()
    {
        if (tags != null && tags.TryGetValue("name", out var name) && !string.IsNullOrWhiteSpace(name))
            return name.Trim();

        return $"{GetRoadType()} #{id}";
    }

    public bool ShouldDrawCenterLine()
    {
        if (IsOneWay())
            return false;

        string highway = GetRoadType();
        return highway != "service" && highway != "track";
    }

    public bool ShouldGenerateMedianBarrier()
    {
        if (!IsRoad())
            return false;

        string highway = GetRoadType();
        bool arterial =
            highway == "motorway" ||
            highway == "motorway_link" ||
            highway == "trunk" ||
            highway == "primary";
        if (!arterial)
            return false;

        int lanes = GetLaneCount();
        if (IsOneWay())
            return lanes >= 2;

        // A two-way way is one ribbon carrying both flows, so a central barrier
        // can only stand where both directions still have room beside it. Two
        // lanes per direction is the narrowest divided street that reads right;
        // a two-lane street would have the block on the centre line with traffic
        // pressed against it on both sides.
        return lanes >= 4;
    }

    public float GetRoadWidth()
    {
        if (!IsRoad())
            return 6f;

        float laneWidth = GetLaneWidthMeters();
        int totalLanes = GetLaneCount();
        bool oneWay = IsOneWay();
        float width;

        if (!oneWay && totalLanes <= 1)
        {
            // A two-way way tagged with one shared lane has one ribbon, not two
            // carriageways. Both directions use its centre.
            width = laneWidth;
        }
        else if (oneWay)
        {
            width = totalLanes * laneWidth;
        }
        else
        {
            // OSM allows asymmetric lanes:forward/lanes:backward. Rendering the
            // total lane count symmetrically would leave the wider direction with
            // less than half the ribbon. Give both sides the wider direction's
            // envelope so a 2+1 street cannot put its two-lane flow on the kerb.
            int sideLanes = Mathf.Max(1, Mathf.Max(GetForwardLaneCount(), GetBackwardLaneCount()));
            width = sideLanes * 2f * laneWidth;
        }

        if (tags != null && tags.TryGetValue("shoulder", out var shoulder) && (shoulder == "yes" || shoulder == "both"))
            width += 1.5f;
        if (ShouldGenerateMedianBarrier())
            width += 0.75f;

        return Mathf.Clamp(width, 4.0f, 48f);
    }

    public bool IsBuilding()
    {
        return tags.ContainsKey("building");
    }
}

[System.Serializable]
public class OSMData
{
    public List<OSMNode> nodes = new List<OSMNode>();
    public List<OSMWay> ways = new List<OSMWay>();
    /// <summary>Turn restriction relations downloaded with the roads; empty for an older download.</summary>
    public List<OSMTurnRestriction> restrictions = new List<OSMTurnRestriction>();
    [System.NonSerialized] public Dictionary<long, OSMNode> nodeMap = new Dictionary<long, OSMNode>();
    [System.NonSerialized] public Dictionary<long, int> roadNodeUseCounts = new Dictionary<long, int>();
    [System.NonSerialized] public HashSet<long> intersectionNodeIds = new HashSet<long>();

    public void BuildNodeMap()
    {
        nodeMap.Clear();
        foreach (var node in nodes)
            nodeMap[node.id] = node;

        BuildRoadTopology();
    }

    public bool IsIntersectionNode(long nodeId)
    {
        return intersectionNodeIds.Contains(nodeId);
    }

    public int GetConnectedRoadCount(long nodeId)
    {
        return roadNodeUseCounts.TryGetValue(nodeId, out int count) ? count : 0;
    }

    void BuildRoadTopology()
    {
        roadNodeUseCounts.Clear();
        intersectionNodeIds.Clear();

        foreach (var way in ways)
        {
            if (way == null || !way.IsRoad() || way.nodeRefs == null)
                continue;

            for (int i = 0; i < way.nodeRefs.Count; i++)
            {
                long nodeId = way.nodeRefs[i];
                if (roadNodeUseCounts.TryGetValue(nodeId, out int count))
                    roadNodeUseCounts[nodeId] = count + 1;
                else
                    roadNodeUseCounts[nodeId] = 1;
            }
        }

        foreach (var kvp in roadNodeUseCounts)
        {
            if (kvp.Value > 1)
                intersectionNodeIds.Add(kvp.Key);
        }
    }
}
