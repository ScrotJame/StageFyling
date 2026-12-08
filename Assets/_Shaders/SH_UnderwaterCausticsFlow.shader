// Two passes used by StageEnvironment.cs:
//  Pass 0 "CausticsGen": procedural, tileable water caustics drawn as a full-screen
//          triangle into a small RenderTexture each frame. That texture is the animated
//          Light Cookie of the key light AND the _StageCausticsTex global for custom shaders.
//  (The backdrop that scrolls with the performer is SH_OceanBackdropFlow.shader.)
Shader "Hidden/StageFlying/UnderwaterCausticsFlow"
{
    Properties
    {
        _CausticsTime ("Time", Float) = 0
        _Base ("Base light", Range(0, 1)) = 0.3
        _Gain ("Caustics gain", Range(0, 4)) = 1.4
    }

    SubShader
    {
        Pass
        {
            Name "CausticsGen"
            ZTest Always ZWrite Off Cull Off Blend Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"

            float _CausticsTime, _Base, _Gain;

            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(uint vertexID : SV_VertexID)
            {
                Varyings o;
                o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                o.uv = GetFullScreenTriangleTexCoord(vertexID);
                return o;
            }

            // Tileable caustic iteration (after joltz0r / Dave Hoskins, public domain-style shadertoy idiom)
            float Caustic(float2 uv, float time)
            {
                const float TAU = 6.28318530718;
                float2 p = fmod(uv * TAU, TAU) - 250.0;
                float2 i = p;
                float c = 1.0;
                const float inten = 0.005;
                [unroll]
                for (int n = 0; n < 5; n++)
                {
                    float t = time * (1.0 - (3.5 / float(n + 1)));
                    i = p + float2(cos(t - i.x) + sin(t + i.y), sin(t - i.y) + cos(t + i.x));
                    c += 1.0 / length(float2(p.x / (sin(i.x + t) / inten), p.y / (cos(i.y + t) / inten)));
                }
                c /= 5.0;
                c = 1.17 - pow(c, 1.4);
                return pow(abs(c), 8.0);
            }

            float4 frag(Varyings i) : SV_Target
            {
                float t = _CausticsTime * 0.5 + 23.0;
                float c = Caustic(i.uv, t);
                // second, slower and offset layer softens the pattern
                c = c * 0.7 + Caustic(frac(i.uv + 0.37), t * 0.71 + 11.0) * 0.45;
                float v = saturate(_Base + c * _Gain);
                return float4(v, v, v, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
