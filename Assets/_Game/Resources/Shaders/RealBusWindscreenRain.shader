// Rain on the bus windscreen, for the Built-in Render Pipeline.
//
// Drawn on a flat sheet just outside the glass (WindscreenRain.cs builds it in
// the bus's local space, so object space here is bus-local metres). Each drop is
// a small lens: it bends the view behind it (a grab of the frame), darkens at its
// rim and catches the light at its top.
//
// The drops are photographed: _DropTex (large drops) and _MistTex (the fine
// ones between), built by tools/build_rain_textures.py. RG = drop normal,
// B = cover, A = a random number per drop.
//
// Clearing by the wipers: the script keeps an exposure clock that counts the
// rain, and for each of 64 angle bins of the blades' arc the clock reading when
// a blade last crossed it. A drop with less rain since its last wipe than its
// own random number stays away, so drops build up one by one and disappear
// under each pass. The clock reading of the last pass also reshuffles the
// numbers, so each wipe brings back a different set of drops. Keep Wiped in
// step with WindscreenRain.RainSinceWiped.
//
// Left unwiped in heavy rain the glass runs with a wavy sheet of water.
Shader "RealBus/WindscreenRain"
{
    Properties
    {
        _Refraction ("Drop lens strength", Range(0, 0.1)) = 0.035
        _DropTex ("Large drops (RG normal, B cover, A number)", 2D) = "black" {}
        _MistTex ("Fine drops (RG normal, B cover, A number)", 2D) = "black" {}
        _DropTile ("Large drop tile (m)", Float) = 0.7
        _MistTile ("Fine drop tile (m)", Float) = 0.25
        _DropCatch ("Large drop catch rate", Float) = 0.15
        _MistCatch ("Fine drop catch rate", Float) = 0.5
    }

    SubShader
    {
        Tags { "Queue" = "Transparent+20" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        // One shared grab per frame for anything that uses this name.
        GrabPass { "_RealBusWindscreenGrab" }

        Pass
        {
            ZWrite Off
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _RealBusWindscreenGrab;
            float _Refraction;
            sampler2D _DropTex;
            sampler2D _MistTex;
            float _DropTile;
            float _MistTile;
            float _DropCatch;
            float _MistCatch;

            float4 _Pivot0;      // xy: pivot of the first arm
            float4 _Pivot1;      // xy: pivot of the second arm
            float4 _Wipe;        // x parked angle, y sweep, z blade inner radius, w blade outer radius
            float4 _Rect;        // glass extents: min x, min y, max x, max y
            float _Exposure;     // rain collected so far
            float _GlassWet;     // 0..1 fade
            float _Streak;       // 0..1 drops stretched by the airflow at speed
            float _WipeExposure[64];

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 grab : TEXCOORD0;
                float2 local : TEXCOORD1;
            };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.grab = ComputeGrabScreenPos(o.pos);
                o.local = v.vertex.xy;
                return o;
            }

            // x: rain since a blade last crossed the spot, y: the clock when it did.
            float2 WipedBy (float2 spot, float2 pivot)
            {
                float2 d = spot - pivot;
                float r = length(d);
                // An arm at angle a about Z points along (-sin a, cos a).
                float t = (degrees(atan2(-d.x, d.y)) - _Wipe.x) / _Wipe.y;
                if (r < _Wipe.z || r > _Wipe.w || t < 0.0 || t > 1.0) return float2(_Exposure, 0.0);
                int bin = (int)min(63.0, floor(t * 64.0));
                float stamp = _WipeExposure[bin];
                return float2(_Exposure - stamp, stamp);
            }

            float2 Wiped (float2 spot)
            {
                float2 a = WipedBy(spot, _Pivot0.xy);
                float2 b = WipedBy(spot, _Pivot1.xy);
                return a.x <= b.x ? a : b;
            }

            // One layer of drops. xy: lens normal, z: cover, w: rim.
            float4 DropLayer (sampler2D layer, float2 p, float tile, float catchRate, float2 wiped)
            {
                float2 uv = p / tile;
                uv.y /= 1.0 + _Streak * 0.8;   // the airflow stretches drops at speed
                float4 t = tex2D(layer, uv);
                float number = frac(t.a + wiped.y * 0.618034);
                float coverage = 1.0 - exp(-max(0.0, wiped.x) * catchRate);
                float present = saturate((coverage - number) * 40.0);
                float2 n = (t.rg * 2.0 - 1.0) * present;
                float cover = t.b * present;
                float rim = saturate(length(n) * 1.6) * cover;
                return float4(n, cover, rim);
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float2 p = i.local;
                float2 wiped = Wiped(p);

                float4 mist = DropLayer(_MistTex, p, _MistTile, _MistCatch, wiped);
                float4 large = DropLayer(_DropTex, p + 0.37, _DropTile, _DropCatch, wiped);
                float4 drop = large.z > mist.z ? large : mist;

                // A glass nobody has wiped for a while in heavy rain runs with water.
                float sheet = saturate((wiped.x - 8.0) / 14.0);
                float2 wobble = float2(
                    sin(p.y * 31.0 + _Time.y * 3.1 + sin(p.x * 17.0)),
                    sin(p.x * 23.0 - _Time.y * 2.3 + p.y * 11.0)) * 0.006 * sheet;

                // Soft edge so the water does not end on a hard line.
                float edge = saturate(min(min(p.x - _Rect.x, _Rect.z - p.x), min(p.y - _Rect.y, _Rect.w - p.y)) / 0.04);

                float4 uv = i.grab;
                uv.xy += (-drop.xy * _Refraction + wobble) * uv.w;
                fixed3 colour = tex2Dproj(_RealBusWindscreenGrab, UNITY_PROJ_COORD(uv)).rgb;

                colour *= lerp(1.0, 0.62, drop.w);
                colour += smoothstep(0.25, 0.75, drop.y) * 0.1 * drop.z;
                colour = lerp(colour, colour * 0.85 + 0.03, sheet * 0.5);

                float alpha = saturate(drop.z + sheet * 0.85) * edge * _GlassWet;
                return fixed4(colour, alpha);
            }
            ENDCG
        }
    }

    FallBack Off
}
