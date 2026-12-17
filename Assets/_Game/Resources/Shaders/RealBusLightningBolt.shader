// A lightning channel: a ribbon turned to face the camera (LightningSystem.cs
// builds it per strike), white-hot in the middle with a soft blue glow around
// it. Additive and outside the distance fog, which would otherwise hide a bolt a
// few hundred metres off in the very weather that makes them; LightningSystem
// dims it for the rain instead. Buildings in front still hide it (depth test).
Shader "RealBus/LightningBolt"
{
    Properties
    {
        _Color ("Glow colour", Color) = (0.62, 0.72, 1, 1)
        _Intensity ("Intensity", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent-10" "RenderType"="Transparent" "IgnoreProjector"="True" "ForceNoShadowCasting"="True" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color;
            float _Intensity;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;     // a: strength of this part of the channel
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float across = i.uv.x * 2.0 - 1.0;
                float core = exp(-across * across * 90.0);
                float glow = exp(-across * across * 5.0) * 0.3;
                float strength = i.color.a * _Intensity;
                float3 colour = (core * float3(1.0, 1.0, 1.0) + glow * _Color.rgb) * strength;
                return fixed4(colour, 1.0);
            }
            ENDCG
        }
    }
    FallBack Off
}
