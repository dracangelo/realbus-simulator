// Road surface for every generated street ribbon.
//
// Texturing: a photographed surface (Resources/RoadSurfaces, cut from the road
// packs by tools/build_road_surface_textures.py) sampled in ROAD space - along
// and across the ribbon - so repair patches, cracks and seams run with the road
// instead of lying at a fixed world angle. Meshes without the road frame (depot
// aprons, kerb planes) fall back to world-space tiling. The albedo's alpha is
// smoothness. _Color tints the texture; the old generated grain is still
// supported (tone in _Color, neutral texture, _AlphaSmoothness 0).
//
// Weather: four globals published by RoadSurfaceFrictionController from the
// same road state that sets tyre grip (RoadConditions), so what the road looks
// like is what it drives like:
//   _RealBusRoadWetness  0..1  darker, glossier asphalt
//   _RealBusRoadWater    0..1  puddles in low spots and the wheel ruts
// The puddles come from _RealBusPuddleMap (Resources/Rain/RoadPuddleMap, set by
// RoadPuddles), which the tyre model samples too, so the puddles you see are
// the ones the wheels hit.
//   _RealBusRoadSnow     0..1  snow cover, worn away in the wheel tracks
//   _RealBusRoadIce      0..1  glassy black ice
// and one from the weather:
//   _RealBusRainRate     0..1  rain falling now: rings spreading in the puddles
Shader "RealBus/Asphalt"
{
    Properties
    {
        _Color ("Tint", Color) = (0.34, 0.345, 0.35, 1)
        _MainTex ("Surface (RGB albedo, A smoothness)", 2D) = "white" {}
        _NormalMap ("Surface normal (plain RGB)", 2D) = "bump" {}
        _WearMap ("Wear / Patch Mask", 2D) = "gray" {}
        _WorldTile ("World Tile Size (metres)", Float) = 7
        [Toggle] _RoadSpace ("Sample in road space", Float) = 0
        _AlongTile ("Road-space tile along (metres)", Float) = 14
        _AcrossTile ("Road-space tile across (metres)", Float) = 3.3
        _AlphaSmoothness ("Smoothness from albedo alpha", Range(0, 1)) = 0
        _NormalStrength ("Normal Strength", Range(0, 2)) = 1
        _Smoothness ("Smoothness", Range(0, 1)) = 0.2
        _WearStrength ("Wear Strength", Range(0, 1)) = 0.45
        _WearTile ("Wear Tile Size (metres)", Float) = 38
        _WheelPaths ("Wheel path polish", Range(0, 1)) = 1
        _EdgeGrit ("Kerb grit", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry+100" }
        LOD 250
        // OSM way winding is not reliable enough to assume every ribbon faces up.
        Cull Off
        // Keep the road in front of the map tile even where the depth buffer is
        // too coarse to resolve the vertical separation.
        Offset -1, -1

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert
        #pragma target 3.0

        sampler2D _MainTex;
        sampler2D _NormalMap;
        sampler2D _WearMap;
        float4 _Color;
        float _WorldTile;
        float _RoadSpace;
        float _AlongTile;
        float _AcrossTile;
        float _AlphaSmoothness;
        float _NormalStrength;
        float _Smoothness;
        float _WearStrength;
        float _WearTile;
        float _WheelPaths;
        float _EdgeGrit;

        // Published once per physics step for the whole city.
        float _RealBusRoadWetness;
        float _RealBusRoadWater;
        float _RealBusRoadSnow;
        float _RealBusRoadIce;
        float _RealBusRainRate;
        sampler2D _RealBusPuddleMap;
        float _RealBusPuddleMapOn;

        float RippleHash(float2 p)
        {
            return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
        }

        // Rings spreading from raindrops on standing water. Each cell of about
        // 40 cm drops a ring at its own moment; only a share of the cells is
        // active, set by how hard it is raining. Returns a tangent-space slope.
        float2 RainRipples(float2 worldXZ, float rate)
        {
            float2 slope = 0;
            [unroll]
            for (int layer = 0; layer < 2; layer++)
            {
                float2 p = worldXZ * 2.4 + layer * float2(0.37, 0.71);
                float2 id = floor(p);
                float h = RippleHash(id + layer * 13.0);
                float active = step(h, rate);
                float2 centre = (float2(RippleHash(id + 3.1), RippleHash(id + 7.7)) - 0.5) * 0.5;
                float t = frac(_Time.y * (1.0 + 0.4 * layer) + h * 7.0);
                float2 d = frac(p) - 0.5 - centre;
                float r = length(d);
                float ring = r - t * 0.48;
                float wave = sin(ring * 46.0) * (1.0 - smoothstep(0.0, 0.06, abs(ring))) * (1.0 - t);
                slope += d / max(r, 1e-3) * wave * active;
            }
            return slope;
        }

        struct Input
        {
            float3 worldPos;
            // uv2: x = lane coordinate (0..laneCount), y = metres along the ribbon
            // uv3: x = lane count, y = road width in metres
            float2 roadUV;
            float2 roadMeta;
        };

        void vert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.roadUV = v.texcoord1.xy;
            o.roadMeta = v.texcoord2.xy;
        }

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float laneCount = max(1.0, IN.roadMeta.x);
            float width = IN.roadMeta.y;
            float across = saturate(IN.roadUV.x / laneCount);
            float lane = frac(IN.roadUV.x);

            // Road space where the mesh carries the road frame, world space elsewhere.
            float roadSpace = step(0.5, _RoadSpace) * step(0.01, width);
            float2 worldUV = IN.worldPos.xz / max(1.0, _WorldTile);
            float2 roadUV = float2(IN.roadUV.y / max(0.5, _AlongTile), across * width / max(0.5, _AcrossTile));
            float2 uv = lerp(worldUV, roadUV, roadSpace);

            float4 surface = tex2D(_MainTex, uv);

            // Patchy wear: old repairs and repeated wheel paths read darker and
            // less glossy than fresh asphalt.
            float wear = tex2D(_WearMap, IN.worldPos.xz / max(1.0, _WearTile)).r;
            float wearAmount = saturate((wear - 0.42) * 2.2) * _WearStrength;
            float3 albedo = lerp(surface.rgb, surface.rgb * 0.74, wearAmount) * _Color.rgb;

            // Wheel paths follow the lane coordinate, so they bend with the road.
            float leftWheel = 1.0 - smoothstep(0.0, 0.085, abs(lane - 0.27));
            float rightWheel = 1.0 - smoothstep(0.0, 0.085, abs(lane - 0.73));
            float wheel = saturate(leftWheel + rightWheel) * _WheelPaths;
            albedo *= lerp(1.0, 0.82, wheel * 0.45);

            // Grit, dust and spilled loads collect at the kerb.
            float edge = (1.0 - smoothstep(0.015, 0.10, min(across, 1.0 - across))) * _EdgeGrit;
            albedo = lerp(albedo, albedo * float3(0.78, 0.72, 0.62), edge * 0.55);

            // Normals are stored as plain RGB (not Unity's DXT5nm), so decode directly.
            float3 normalSample = tex2D(_NormalMap, uv).rgb * 2.0 - 1.0;
            normalSample.xy *= _NormalStrength * lerp(1.0, 0.45, wheel * 0.5);

            float smoothness = _Smoothness * lerp(1.0, 0.35 + 1.3 * surface.a, _AlphaSmoothness);
            smoothness *= lerp(1.0, 0.55, wearAmount) * lerp(1.0, 1.25, wheel * 0.35);

            // ── Weather ──────────────────────────────────────────────────────
            float wet = saturate(_RealBusRoadWetness);
            float water = saturate(_RealBusRoadWater);
            float snow = saturate(_RealBusRoadSnow);
            float ice = saturate(_RealBusRoadIce);

            // Wet asphalt darkens (water fills the pores) and turns glossy.
            albedo *= lerp(1.0, 0.58, wet);
            smoothness = lerp(smoothness, 0.8, wet);
            normalSample.xy *= lerp(1.0, 0.6, wet);

            // Standing water: puddles fill from the middle of each hollow of the
            // puddle map outward, more in some places than others as a larger
            // wear octave scales it, and the polished wheel ruts fill first.
            // Same numbers as RoadPuddles.cs.
            float wearOctave = tex2D(_WearMap, IN.worldPos.xz / max(1.0, _WearTile * 0.37) + 0.31).r;
            float puddleMap = tex2D(_RealBusPuddleMap, IN.worldPos.xz / 12.0 + 0.31).r;
            float hollow = _RealBusPuddleMapOn > 0.5 ? puddleMap * lerp(0.8, 1.15, wearOctave) : wearOctave;
            float threshold = lerp(1.05, 0.55, water);
            float puddle = smoothstep(threshold, threshold + 0.06, hollow);
            puddle = max(puddle, wheel * smoothstep(0.35, 0.95, water) * 0.7) * step(0.001, water);
            albedo = lerp(albedo, albedo * 0.38, puddle);
            smoothness = lerp(smoothness, 0.97, puddle);
            normalSample.xy *= 1.0 - puddle * 0.95;
            // Rain landing on the puddles and the filled ruts.
            float rain = saturate(_RealBusRainRate);
            normalSample.xy += RainRipples(IN.worldPos.xz, rain) * puddle * rain * 0.9 * (1.0 - snow);

            // Black ice: a clear glaze, slightly cold, close to mirror smooth.
            albedo = lerp(albedo, albedo * float3(0.86, 0.9, 0.98), ice * 0.5);
            smoothness = lerp(smoothness, 0.92, ice);

            // Snow settles everywhere but the wheel tracks, where traffic packs it
            // down to grey slush and the dark road shows through.
            float tracks = saturate(wheel / max(0.001, _WheelPaths)) * 0.85;
            float cover = snow * (1.0 - tracks * saturate(snow * 1.4));
            float3 snowColour = lerp(float3(0.82, 0.84, 0.87), float3(0.55, 0.56, 0.58), tracks);
            albedo = lerp(albedo, snowColour, saturate(cover * 1.1));
            smoothness = lerp(smoothness, 0.32, cover);
            normalSample.xy *= 1.0 - cover * 0.8;

            o.Albedo = albedo;
            o.Normal = normalize(normalSample);
            o.Smoothness = saturate(smoothness);
            o.Metallic = 0;
            o.Occlusion = 1.0;
        }
        ENDCG
    }

    FallBack "Standard"
}
