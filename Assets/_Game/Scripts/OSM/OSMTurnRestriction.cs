using System.Collections.Generic;

/// <summary>
/// One OSM turn restriction relation (type=restriction): moving from one way,
/// through a node, onto another. "no_left_turn", "no_u_turn" and the like ban
/// that move; "only_straight_on" and the like ban every other move from the
/// same approach.
/// </summary>
[System.Serializable]
public class OSMTurnRestriction
{
    public long id;
    public long fromWay;
    public long viaNode;
    public long toWay;
    /// <summary>The restriction tag, e.g. "no_right_turn" or "only_left_turn".</summary>
    public string kind;

    public bool IsMandatory => kind != null && kind.StartsWith("only_", System.StringComparison.Ordinal);

    /// <summary>
    /// Reads a restriction from a relation's tags and members, or null when the
    /// relation is not a usable node-via restriction. A way-via restriction or one
    /// limited to other vehicles (restriction:hgv and the like) is left out.
    /// </summary>
    public static OSMTurnRestriction FromRelation(long id, IDictionary<string, string> tags, IList<(string type, long id, string role)> members)
    {
        if (tags == null || members == null) return null;
        if (!tags.TryGetValue("type", out var type) || type != "restriction") return null;
        if (!tags.TryGetValue("restriction", out var kind) && !tags.TryGetValue("restriction:bus", out kind)) return null;
        if (string.IsNullOrEmpty(kind) || (!kind.StartsWith("no_") && !kind.StartsWith("only_"))) return null;
        if (tags.TryGetValue("except", out var except) && except != null && except.Contains("psv")) return null;

        long from = 0, via = 0, to = 0;
        foreach (var member in members)
        {
            if (member.role == "from" && member.type == "way") from = member.id;
            else if (member.role == "to" && member.type == "way") to = member.id;
            else if (member.role == "via")
            {
                if (member.type != "node") return null;
                via = member.id;
            }
        }
        if (from == 0 || via == 0 || to == 0) return null;
        return new OSMTurnRestriction { id = id, fromWay = from, viaNode = via, toWay = to, kind = kind };
    }
}
