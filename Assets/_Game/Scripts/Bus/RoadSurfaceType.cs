using UnityEngine;

/// <summary>OSM surface metadata, independent of project-specific tags and layers.</summary>
public class RoadSurfaceType : MonoBehaviour
{
    public RoadSurfaceDetector.RoadType roadType;
    [Tooltip("Roughness 0..1 from OSM smoothness. Negative: use the surface's own roughness.")]
    public float roughnessOverride = -1f;

    public static RoadSurfaceDetector.RoadType FromOsm(string surface)
    {
        switch (surface)
        {
            case "cobblestone": case "sett": case "unhewn_cobblestone": case "paving_stones": case "bricks":
                return RoadSurfaceDetector.RoadType.Cobblestone;
            case "dirt": case "earth": case "ground": case "gravel": case "unpaved": case "sand":
            case "compacted": case "fine_gravel": case "pebblestone": case "mud": case "grass": case "rock":
                return RoadSurfaceDetector.RoadType.Dirt;
            default: return RoadSurfaceDetector.RoadType.Asphalt;
        }
    }

    /// <summary>
    /// Roughness for an OSM <c>smoothness</c> value, or -1 when the tag is absent
    /// or unknown. A potholed tarmac road ("bad") rides far worse than its surface
    /// type alone suggests.
    /// </summary>
    public static float RoughnessFromOsmSmoothness(string smoothness)
    {
        switch (smoothness)
        {
            case "excellent": return 0.02f;
            case "good": return 0.06f;
            case "intermediate": return 0.3f;
            case "bad": return 0.6f;
            case "very_bad": return 0.8f;
            case "horrible": case "very_horrible": case "impassable": return 1f;
            default: return -1f;
        }
    }

    public void ApplyOsmTags(System.Collections.Generic.IDictionary<string, string> tags)
    {
        string surface = null, smoothness = null;
        if (tags != null)
        {
            tags.TryGetValue("surface", out surface);
            tags.TryGetValue("smoothness", out smoothness);
        }
        roadType = FromOsm(surface);
        roughnessOverride = RoughnessFromOsmSmoothness(smoothness);
    }
}
