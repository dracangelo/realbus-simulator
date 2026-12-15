// The warm pool of light a street lamp throws on the road, drawn as an additive
// ground quad. Only a handful of lamps near the camera carry a realtime light;
// every other lamp is lit by this, which is what makes a street read as lit at
// night instead of as a row of dark poles with glowing tips.
Shader "RealBus/LightPool"
{
    Properties
    {
        _MainTex ("Falloff (alpha)", 2D) = "white" {}
        _Color ("Colour", Color) = (1, 0.82, 0.58, 1)
        _Intensity ("Intensity", Range(0, 4)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent-50" "RenderType"="Transparent" "IgnoreProjector"="True" "ForceNoShadowCasting"="True" }
        Blend One One
        ZWrite Off
        Cull Off
        Offset -1, -1

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            half _Intensity;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_FOG_COORDS(1)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // Analytic falloff when no texture is bound, so the pool still works
                // on a fresh clone before the importer has generated its map.
                float2 d = i.uv * 2.0 - 1.0;
                half analytic = saturate(1.0 - dot(d, d));
                analytic *= analytic;
                half mask = tex2D(_MainTex, i.uv).a * analytic;
                fixed4 col = fixed4(_Color.rgb * mask * _Intensity, 0);
                // Additive: fog fades the pool toward black, not toward the fog colour.
                UNITY_APPLY_FOG_COLOR(i.fogCoord, col, fixed4(0, 0, 0, 0));
                return col;
            }
            ENDCG
        }
    }
    Fallback Off
}
