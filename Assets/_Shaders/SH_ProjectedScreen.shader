// Virtual LED Stage pre-vis screen (Phase 3). Unlit, emissive, HDRP ForwardOnly.
// Samples the output render texture (RT_LED on the LED wall) by projecting each fragment's
// absolute world position through the source camera's view-projection matrix
// (_SourceVP, set per renderer by ProjectedScreen.cs).
//   Opaque emitter : Blend One Zero, ZWrite On (default)
//   Additive       : Blend One One,  ZWrite Off (e.g. a transparent gauze, if ever needed)
// Output is the texel as-is (already tonemapped by the source camera); the pre-vis volume
// therefore uses Tonemapping = None.
Shader "StageFlying/ProjectedScreen"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("Layer texture (set by script)", 2D) = "black" {}
        _Intensity ("Intensity", Range(0, 4)) = 1
        _BlackLevel ("Panel black level", Range(0, 0.1)) = 0
        _Tint ("Panel tint (outside the projected image)", Color) = (0, 0, 0, 1)
        [Toggle] _FlipY ("Flip Y", Float) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 0
        [Enum(Off,0,On,1)] _ZWrite ("ZWrite", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Opaque" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            ZTest LEqual
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma only_renderers d3d11 vulkan metal

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4x4 _SourceVP;
            float _Intensity, _BlackLevel, _FlipY;
            float4 _Tint;

            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionAWS : TEXCOORD0; // absolute world position
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 posRWS = TransformObjectToWorld(v.positionOS);  // camera-relative in HDRP
                o.positionCS = TransformWorldToHClip(posRWS);
                o.positionAWS = GetAbsolutePositionWS(posRWS);
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                // Per-pixel projection keeps the lookup perspective-correct on large panels.
                float4 clip = mul(_SourceVP, float4(i.positionAWS, 1.0));
                float2 uv = clip.xy / max(clip.w, 1e-5) * 0.5 + 0.5;
                if (_FlipY > 0.5) uv.y = 1.0 - uv.y;
                bool inside = clip.w > 0.0 && all(uv >= 0.0) && all(uv <= 1.0);
                float3 col = inside ? SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0).rgb : _Tint.rgb;
                col = col * _Intensity + _BlackLevel;
                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
