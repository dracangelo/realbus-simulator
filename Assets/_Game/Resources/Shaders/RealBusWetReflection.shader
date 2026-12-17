// The streak a light leaves on a wet road: street lamps, and the tail and brake
// lamps of the traffic ahead.
//
// A wet road is a rough mirror. The reflection of a lamp at height H, seen from
// an eye at height Hc and a horizontal distance D, lies on the ground on the
// line from the lamp's foot to the eye, D·H/(H+Hc) out from the foot; the
// roughness smears it into a long streak along that line. Each lamp carries one
// quad (WetReflections.cs). Its object origin is the lamp's foot on the road,
// its Y scale is the lamp height, and this vertex shader lays it along the line
// to the camera each frame, so it needs no script per frame.
//
// Strength follows the road state the tyres feel (_RealBusRoadWetness, and the
// puddle map, where the water is a true mirror) and goes under snow.
Shader "RealBus/WetReflection"
{
    Properties
    {
        _Color ("Lamp colour", Color) = (1, 0.82, 0.58, 1)
        _Intensity ("Intensity", Range(0, 4)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent-49" "RenderType"="Transparent" "IgnoreProjector"="True" "ForceNoShadowCasting"="True" }
        Blend One One
        ZWrite Off
        Cull Off
        Offset -2, -2

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma target 3.0
            #include "UnityCG.cginc"

            float _RealBusRoadWetness;
            float _RealBusRoadWater;
            float _RealBusRoadSnow;
            float _RealBusRainRate;
            sampler2D _RealBusPuddleMap;
            float _RealBusPuddleMapOn;

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Color)
                UNITY_DEFINE_INSTANCED_PROP(float, _Intensity)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                // x: metres from the lamp's foot, y: across -1..1, z: mirror point, w: distance to the eye
                float4 streak : TEXCOORD0;
                float2 worldXZ : TEXCOORD1;
                UNITY_FOG_COORDS(2)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);

                float3 foot = float3(unity_ObjectToWorld._m03, unity_ObjectToWorld._m13, unity_ObjectToWorld._m23);
                float lampHeight = max(0.2, length(float3(unity_ObjectToWorld._m01, unity_ObjectToWorld._m11, unity_ObjectToWorld._m21)));
                float2 toEye = _WorldSpaceCameraPos.xz - foot.xz;
                float distance = max(length(toEye), 0.5);
                float2 dir = toEye / distance;
                float eyeHeight = max(0.3, _WorldSpaceCameraPos.y - foot.y);

                float mirror = distance * lampHeight / (lampHeight + eyeHeight);
                float start = mirror * 0.4;
                float end = min(distance - 0.3, mirror * 1.9 + 1.0);
                float along = lerp(start, end, v.vertex.y + 0.5);
                float across = v.vertex.x * 2.0;
                float width = 0.3 + lampHeight * 0.05 + distance * 0.004;

                float3 world = foot + float3(dir.x, 0, dir.y) * along + float3(-dir.y, 0, dir.x) * across * width;
                o.pos = mul(UNITY_MATRIX_VP, float4(world, 1.0));
                o.streak = float4(along, across, mirror, distance);
                o.worldXZ = world.xz;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float4 colour = UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
                float intensity = UNITY_ACCESS_INSTANCED_PROP(Props, _Intensity);

                float wet = saturate(_RealBusRoadWetness);
                float water = saturate(_RealBusRoadWater);
                float s = (i.streak.x - i.streak.z) / (i.streak.z * 0.55 + 0.8);
                float alongProfile = exp(-s * s * 1.6);
                float acrossProfile = exp(-i.streak.y * i.streak.y * 4.0);

                // Puddles are true mirrors: brighter there. Same threshold as the road.
                float map = tex2D(_RealBusPuddleMap, i.worldXZ / 12.0 + 0.31).r;
                float threshold = lerp(1.05, 0.55, water);
                float puddle = _RealBusPuddleMapOn * step(0.001, water) * smoothstep(threshold - 0.15, threshold + 0.06, map);

                // Rain on the surface breaks the streak up.
                float shimmer = 1.0 - 0.25 * saturate(_RealBusRainRate) * (0.5 + 0.5 * sin(i.streak.x * 7.0 - _Time.y * 5.0));
                float fade = saturate(1.0 - (i.streak.w - 110.0) / 60.0) * saturate(i.streak.w - 1.0);

                float strength = intensity * pow(wet, 1.3) * (0.55 + 0.9 * puddle) * (1.0 - saturate(_RealBusRoadSnow * 1.5))
                               * alongProfile * acrossProfile * shimmer * fade;
                fixed4 result = fixed4(colour.rgb * strength, 1.0);
                UNITY_APPLY_FOG_COLOR(i.fogCoord, result, fixed4(0, 0, 0, 0));
                return result;
            }
            ENDCG
        }
    }
    FallBack Off
}
