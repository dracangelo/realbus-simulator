// Ground fog and lamp light in the fog, as one full-screen pass after the
// opaque scene (AtmosphericFog.cs). World positions come from the depth texture
// and a ray through each corner of the screen.
//
// Ground fog: density d(y) = d0 · exp(-(y - ground) / H). Along a ray from the
// eye the optical depth has a closed form (AtmosphericFog.LayerOpticalDepth),
// so no marching is needed for it.
//
// Beams: up to four spot lights. A short march along the ray adds the light each
// step of fog scatters toward the eye, dimmed by the fog in between.
Shader "Hidden/RealBus/AtmosphericFog"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
    }
    SubShader
    {
        ZTest Always Cull Off ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            float4x4 _FrustumRays;   // rows: bottom left, bottom right, top left, top right (world, to the far plane)
            float4 _Ground;          // x ground height, y layer height, z density at the ground
            float4 _FogColour;
            float4 _Beam;            // x steps, y range, z distance-fog extinction, w strength
            int _LightCount;
            float4 _LightPos[4];     // xyz position, w range
            float4 _LightDir[4];     // xyz forward, w cos(outer half angle)
            float4 _LightColour[4];  // rgb colour × intensity, w cos(inner half angle)

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 uvDepth : TEXCOORD1;
                float3 ray : TEXCOORD2;
            };

            v2f vert (appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                o.uvDepth = v.texcoord.xy;
                #if UNITY_UV_STARTS_AT_TOP
                if (_MainTex_TexelSize.y < 0) o.uvDepth.y = 1.0 - o.uvDepth.y;
                #endif
                int index = (int)(o.uvDepth.x + 0.5) + 2 * (int)(o.uvDepth.y + 0.5);
                o.ray = _FrustumRays[index].xyz;
                return o;
            }

            float Hash (float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
            }

            float3 LampLight (float3 p)
            {
                float3 light = 0;
                [unroll]
                for (int j = 0; j < 4; j++)
                {
                    if (j < _LightCount)
                    {
                        float3 v = p - _LightPos[j].xyz;
                        float d = length(v);
                        float cosAngle = dot(v / max(d, 1e-3), _LightDir[j].xyz);
                        float cone = smoothstep(_LightDir[j].w, _LightColour[j].w, cosAngle);
                        float reach = saturate(1.0 - d * d / (_LightPos[j].w * _LightPos[j].w));
                        light += _LightColour[j].rgb * cone * reach * reach / (1.0 + d * d * 0.03);
                    }
                }
                return light;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 source = tex2D(_MainTex, i.uv);
                float depth = Linear01Depth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.uvDepth));
                float3 offset = i.ray * depth;
                float len = length(offset);
                float3 dir = offset / max(len, 1e-4);
                float3 eye = _WorldSpaceCameraPos;

                // Ground fog.
                float h = _Ground.y;
                float atEye = _Ground.z * exp(-max(0.0, eye.y - _Ground.x) / h);
                float k = dir.y / h;
                float optical = abs(k) > 1e-4 ? atEye * (1.0 - exp(-k * len)) / k : atEye * len;
                float transmit = exp(-max(0.0, optical));
                float3 colour = lerp(_FogColour.rgb, source.rgb, transmit);

                // Lamp light scattered by the fog.
                int steps = (int)_Beam.x;
                if (steps > 0 && _LightCount > 0)
                {
                    float reach = min(len, _Beam.y);
                    float stepLength = reach / steps;
                    float t = Hash(i.uv * _ScreenParams.xy) * stepLength;
                    float3 scatter = 0;
                    for (int s = 0; s < 48; s++)
                    {
                        if (s >= steps) break;
                        float3 p = eye + dir * t;
                        float density = _Beam.z + _Ground.z * exp(-max(0.0, p.y - _Ground.x) / h);
                        scatter += LampLight(p) * density * exp(-_Beam.z * t) * stepLength;
                        t += stepLength;
                    }
                    colour += scatter * _Beam.w * 0.25;
                }
                return fixed4(colour, source.a);
            }
            ENDCG
        }
    }
    FallBack Off
}
