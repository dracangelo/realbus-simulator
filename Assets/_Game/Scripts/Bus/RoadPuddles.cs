using UnityEngine;

/// <summary>
/// Where the puddles are. The road shader (RealBus/Asphalt) draws standing water
/// from a puddle map (Resources/Rain/RoadPuddleMap, built from the asphalt
/// puddle decal by tools/build_rain_textures.py): 0 on high ground, rising to 1
/// in the middle of each puddle. A large wear octave scales it, so neighbouring
/// tiles of the map do not hold the same water. As standing water rises the
/// threshold drops and the puddles fill outward from their middles.
///
/// This samples the same textures with the same numbers, so a puddle the driver
/// can see is a puddle the tyre drives through: it holds deeper water,
/// aquaplanes sooner and drags at the wheel, tugging the bus toward the side
/// that hit it. Without the map both fall back to the wear octave alone.
///
/// Keep the constants and <see cref="PuddleMask"/> in step with the
/// "Standing water" block of RealBusAsphalt.shader.
/// </summary>
public static class RoadPuddles
{
    public const string MapResource = "Rain/RoadPuddleMap";
    /// <summary>World metres one repeat of the puddle map covers.</summary>
    public const float MapTileMetres = 12f;
    /// <summary>_WearTile every road material is given (UrbanMaterials, RoadSurfaceLibrary).</summary>
    public const float WearTileMetres = 38f;
    /// <summary>The large octave is the wear map at this fraction of its tile...</summary>
    public const float HollowScale = 0.37f;
    /// <summary>...shifted by this, so puddles do not sit on the wear patches.</summary>
    public const float HollowOffset = 0.31f;

    /// <summary>Deepest water in a full puddle in a downpour, in metres.</summary>
    public const float FullPuddleDepth = 0.03f;
    /// <summary>Film of water over the whole road in a downpour, in metres.</summary>
    public const float FilmDepth = 0.003f;

    // Shader globals: the map, and whether there is one (else the wear octave alone).
    public static readonly int MapId = Shader.PropertyToID("_RealBusPuddleMap");
    public static readonly int MapOnId = Shader.PropertyToID("_RealBusPuddleMapOn");

    static Texture2D map;
    static bool mapLoaded;

    /// <summary>The puddle map, or null when it is missing or not readable.</summary>
    public static Texture2D Map
    {
        get
        {
            // Load once in play; in the editor retry, since the map may import later.
            if (map == null && (!mapLoaded || !Application.isPlaying))
            {
                mapLoaded = true;
                map = Resources.Load<Texture2D>(MapResource);
                if (map != null && !map.isReadable)
                {
                    Debug.LogWarning("RoadPuddles: RoadPuddleMap is not readable; puddles fall back to the wear octave.");
                    map = null;
                }
            }
            return map;
        }
    }

    /// <summary>Hands the map to the road shader. Call once the road state is published.</summary>
    public static void PublishMap()
    {
        Texture2D texture = Map;
        Shader.SetGlobalFloat(MapOnId, texture != null ? 1f : 0f);
        if (texture != null) Shader.SetGlobalTexture(MapId, texture);
    }

    /// <summary>
    /// 0..1 how much of a puddle a point of road with this hollow value is under,
    /// for the road's standing water. Same curve as the shader.
    /// </summary>
    public static float PuddleMask(float hollow, float standingWater)
    {
        float water = Mathf.Clamp01(standingWater);
        if (water < 0.001f) return 0f;
        float threshold = Mathf.Lerp(1.05f, 0.55f, water);
        return SmoothStep(threshold, threshold + 0.06f, hollow);
    }

    /// <summary>Puddle-map coordinate at a world point.</summary>
    public static Vector2 MapUV(Vector3 worldPosition)
        => new Vector2(worldPosition.x / MapTileMetres + HollowOffset, worldPosition.z / MapTileMetres + HollowOffset);

    /// <summary>Large wear-octave coordinate at a world point.</summary>
    public static Vector2 HollowUV(Vector3 worldPosition)
    {
        float scale = 1f / (WearTileMetres * HollowScale);
        return new Vector2(worldPosition.x * scale + HollowOffset, worldPosition.z * scale + HollowOffset);
    }

    /// <summary>
    /// Hollow value from the two samples, as the shader combines them: the puddle
    /// map scaled up or down by the wear octave.
    /// </summary>
    public static float CombineHollow(float puddleMap, float wear) => puddleMap * Mathf.Lerp(0.8f, 1.15f, wear);

    /// <summary>The hollow value the road shader reads at a world point.</summary>
    public static float HollowAt(Vector3 worldPosition)
    {
        Texture2D wearMap = UrbanMaterials.AsphaltWearTexture;
        Vector2 hollowUV = HollowUV(worldPosition);
        float wear = wearMap != null && wearMap.isReadable ? wearMap.GetPixelBilinear(hollowUV.x, hollowUV.y).r : 0f;
        Texture2D puddles = Map;
        if (puddles == null) return wear;
        Vector2 uv = MapUV(worldPosition);
        return CombineHollow(puddles.GetPixelBilinear(uv.x, uv.y).r, wear);
    }

    /// <summary>Puddle cover at a world point for the road's standing water.</summary>
    public static float PuddleAt(Vector3 worldPosition, float standingWater)
        => standingWater < 0.001f ? 0f : PuddleMask(HollowAt(worldPosition), standingWater);

    /// <summary>
    /// Standing water under one tyre, for aquaplaning: the general film between
    /// the puddles, or the puddle itself, which is deep even in light rain.
    /// </summary>
    public static float WheelWater(float standingWater, float puddle)
    {
        float water = Mathf.Clamp01(standingWater);
        return Mathf.Max(water * 0.65f, Mathf.Clamp01(puddle) * Mathf.Lerp(0.55f, 1f, water));
    }

    /// <summary>Water depth under a tyre in metres.</summary>
    public static float DepthMetres(float standingWater, float puddle)
    {
        float water = Mathf.Clamp01(standingWater);
        return FilmDepth * water + FullPuddleDepth * Mathf.Clamp01(puddle) * Mathf.Lerp(0.4f, 1f, water);
    }

    /// <summary>
    /// Force of the water a tyre has to push aside, in newtons: the drag of the
    /// part of the tread under water, ½ ρ Cd A v², with the bow wave counted in
    /// the drag coefficient. A bus wheel hitting a full puddle at 50 km/h feels
    /// about a kilonewton, enough to pull the wheel in the driver's hands.
    /// </summary>
    public static float DragNewtons(float depthMetres, float speedMs, float tyreWidthMetres = 0.3f, float dragCoefficient = 1.6f)
    {
        float depth = Mathf.Max(0f, depthMetres);
        float area = Mathf.Max(0f, tyreWidthMetres) * depth;
        float force = 0.5f * 1000f * dragCoefficient * area * speedMs * speedMs;
        return Mathf.Min(force, 6000f);
    }

    static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }
}
