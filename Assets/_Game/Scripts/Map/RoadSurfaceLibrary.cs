using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The photographed road surfaces from the road packs, one shared material per
/// look, chosen per OSM way.
///
/// A city reads as a real place when its roads are not all the same: a trunk
/// road is resurfaced and dark, a busy secondary street is patched where the
/// utilities dug it up, a residential street is old and faded, a service lane is
/// cracked, and an unpaved road is murram. The textures are line-free bands cut
/// from the packs (tools/build_road_surface_textures.py) because the game
/// paints its own markings per lane.
///
/// Every material uses the RealBus/Asphalt shader in road space, so wetness,
/// puddles, snow and ice (shader globals) reach every look at once.
/// </summary>
public static class RoadSurfaceLibrary
{
    public enum Look { Fresh, Worn, Old, Cracked, Concrete, Dirt }

    public const string ResourceFolder = "RoadSurfaces/";

    struct LookSpec
    {
        public string texture;
        public float along, across, smoothness, normalStrength, wear;
        public Color tint;
        public bool wheelPaths;
    }

    // Tile sizes are the photographed areas in metres: the 1K strips show a
    // ~14 m long piece of a ~7 m road, the 3K city street ~18 m of ~8 m.
    static LookSpec Spec(Look look)
    {
        switch (look)
        {
            case Look.Fresh: return new LookSpec { texture = "Asphalt_Fresh", along = 14f, across = 3.2f, smoothness = .3f, normalStrength = .9f, wear = .18f, tint = new Color(1.02f, 1.02f, 1.03f), wheelPaths = true };
            case Look.Worn: return new LookSpec { texture = "Asphalt_Worn", along = 18f, across = 4f, smoothness = .26f, normalStrength = 1f, wear = .3f, tint = new Color(1.08f, 1.08f, 1.08f), wheelPaths = true };
            case Look.Old: return new LookSpec { texture = "Asphalt_Old", along = 14f, across = 3.1f, smoothness = .22f, normalStrength = 1.1f, wear = .35f, tint = new Color(1.05f, 1.04f, 1.03f), wheelPaths = true };
            case Look.Cracked: return new LookSpec { texture = "Asphalt_Cracked", along = 14f, across = 3.3f, smoothness = .2f, normalStrength = 1.2f, wear = .4f, tint = new Color(.98f, .97f, .96f), wheelPaths = true };
            case Look.Concrete: return new LookSpec { texture = "Concrete", along = 4f, across = 4f, smoothness = .24f, normalStrength = .8f, wear = .25f, tint = new Color(.82f, .82f, .8f), wheelPaths = true };
            default: return new LookSpec { texture = "Dirt", along = 3.5f, across = 3.5f, smoothness = .12f, normalStrength = 1.3f, wear = .2f, tint = Color.white, wheelPaths = false };
        }
    }

    static readonly Dictionary<Look, Material> materials = new Dictionary<Look, Material>();
    static readonly HashSet<Look> missing = new HashSet<Look>();

    /// <summary>
    /// The look for one way. Pure: tags and id in, look out. Surface tags win
    /// (an unpaved road is dirt whatever its class); then smoothness; then the
    /// road class, with a stable per-way share of older surfaces so a long
    /// network does not read as a single pour of asphalt.
    /// </summary>
    public static Look LookFor(string highway, IDictionary<string, string> tags, long wayId)
    {
        string surface = null, smoothness = null;
        if (tags != null)
        {
            tags.TryGetValue("surface", out surface);
            tags.TryGetValue("smoothness", out smoothness);
        }

        switch (surface)
        {
            case "concrete": case "concrete:plates": case "concrete:lanes":
            case "paving_stones": case "sett": case "cobblestone": case "unhewn_cobblestone": case "bricks":
                return Look.Concrete;
        }
        if (RoadSurfaceType.FromOsm(surface) == RoadSurfaceDetector.RoadType.Dirt) return Look.Dirt;

        float roughness = RoadSurfaceType.RoughnessFromOsmSmoothness(smoothness);
        if (roughness >= .55f) return Look.Cracked;

        uint roll = Hash(wayId) % 100u;
        switch (highway)
        {
            case "motorway": case "motorway_link": case "trunk": case "trunk_link":
                return roll < 85 ? Look.Fresh : Look.Worn;
            case "primary": case "primary_link":
                return roll < 55 ? Look.Fresh : Look.Worn;
            case "secondary": case "secondary_link": case "tertiary": case "tertiary_link":
                return roll < 65 ? Look.Worn : roll < 90 ? Look.Old : Look.Fresh;
            case "residential": case "living_street": case "unclassified": case "road":
                return roll < 60 ? Look.Old : roll < 85 ? Look.Cracked : Look.Worn;
            case "service": case "track": case "busway":
                return roll < 55 ? Look.Cracked : Look.Old;
            default:
                return Look.Old;
        }
    }

    public static Look LookFor(OSMWay way)
        => way == null ? Look.Old : LookFor(way.GetRoadType(), way.tags, way.id);

    /// <summary>
    /// Shared material for a look, or null when its textures are not in the
    /// build (the caller then keeps the procedural asphalt).
    /// </summary>
    public static Material MaterialFor(Look look)
    {
        if (materials.TryGetValue(look, out var cached) && cached != null) return cached;
        if (missing.Contains(look)) return null;

        LookSpec spec = Spec(look);
        var albedo = Resources.Load<Texture2D>(ResourceFolder + spec.texture + "_Albedo");
        var normal = Resources.Load<Texture2D>(ResourceFolder + spec.texture + "_Normal");
        Shader shader = UrbanMaterials.AsphaltShader;
        if (albedo == null || shader == null || shader.name != "RealBus/Asphalt")
        {
            missing.Add(look);
            return null;
        }

        var material = new Material(shader)
        {
            name = "Road " + look,
            renderQueue = 2100,
            hideFlags = HideFlags.DontSave,
            enableInstancing = true
        };
        material.SetColor("_Color", spec.tint);
        material.SetTexture("_MainTex", albedo);
        material.SetTexture("_NormalMap", normal != null ? normal : UrbanMaterials.AsphaltNormalTexture);
        material.SetTexture("_WearMap", UrbanMaterials.AsphaltWearTexture);
        material.SetFloat("_RoadSpace", 1f);
        material.SetFloat("_AlongTile", spec.along);
        material.SetFloat("_AcrossTile", spec.across);
        material.SetFloat("_AlphaSmoothness", 1f);
        material.SetFloat("_Smoothness", spec.smoothness);
        material.SetFloat("_NormalStrength", spec.normalStrength);
        material.SetFloat("_WearStrength", spec.wear);
        material.SetFloat("_WearTile", 38f);
        material.SetFloat("_WorldTile", spec.along);
        material.SetFloat("_WheelPaths", spec.wheelPaths ? 1f : 0f);
        material.SetFloat("_EdgeGrit", look == Look.Dirt ? 0f : 1f);
        materials[look] = material;
        return material;
    }

    /// <summary>Material for a way: its look, or the shared procedural asphalt.</summary>
    public static Material MaterialFor(OSMWay way)
    {
        Material material = MaterialFor(LookFor(way));
        return material != null ? material : UrbanMaterials.Road;
    }

    /// <summary>Loads every look under the loading card so the first street does not hitch.</summary>
    public static void Prewarm()
    {
        foreach (Look look in System.Enum.GetValues(typeof(Look))) MaterialFor(look);
    }

    static uint Hash(long id)
    {
        unchecked
        {
            uint h = (uint)id ^ (uint)(id >> 32);
            h ^= h >> 16; h *= 0x7feb352du;
            h ^= h >> 15; h *= 0x846ca68bu;
            h ^= h >> 16;
            return h;
        }
    }
}
