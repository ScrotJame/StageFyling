// Fake volumetric light shafts: additive cone meshes with a Fresnel edge fade,
// top/bottom fade and slow shimmer. Costs one transparent draw per shaft instead of
// a volumetric fog pass. Mesh UV: x = around the cone (0..1), y = 0 top .. 1 bottom.
Shader "StageFlying/FakeGodRays"
{
    Properties
    {
        [HDR] _Color ("Colour", Color) = (0.55, 0.85, 1.0, 1)
        _Intensity ("Intensity", Range(0, 4)) = 0.35
        _FresnelPower ("Edge softness", Range(0.5, 8)) = 2.5
        _TopFade ("Top fade", Range(0.001, 1)) = 0.15
        _BottomFade ("Bottom fade", Range(0.001, 1)) = 0.6
        _ShimmerSpeed ("Shimmer speed", Range(0, 4)) = 0.6
        _ShimmerBands ("Shimmer bands", Range(1, 40)) = 9
        [HideInInspector] _Presence ("Presence (show Timeline)", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma only_renderers d3d11 vulkan metal

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            #include "StageCommon.hlsl"

            float4 _Color;
            float _Intensity, _FresnelPower, _TopFade, _BottomFade, _ShimmerSpeed, _ShimmerBands, _Presence;

            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionRWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionRWS = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(o.positionRWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 viewDir = normalize(-i.positionRWS); // camera-relative: camera at origin
                float facing = abs(dot(normalize(i.normalWS), viewDir));
                float edge = pow(facing, _FresnelPower);
                float len = smoothstep(0.0, _TopFade, i.uv.y) * (1.0 - smoothstep(1.0 - _BottomFade, 1.0, i.uv.y));
                float t = _TimeParameters.x * _ShimmerSpeed;
                float shimmer = 0.55 + 0.25 * sin(i.uv.x * 6.2831853 * _ShimmerBands + t * 2.0)
                                     + 0.20 * sin(i.uv.x * 6.2831853 * (_ShimmerBands * 0.37) - t * 1.3 + i.uv.y * 3.0);
                float3 absWS = GetAbsolutePositionWS(i.positionRWS);
                float a = edge * len * shimmer * _Intensity * StageHazeFade(absWS) * _Presence * _StageLook.x;
                return float4(_Color.rgb * a, 0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
