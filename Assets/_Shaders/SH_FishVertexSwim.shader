// HDRP forward-only shader for the GPU fish school.
// Reads per-instance position/velocity/phase from _FishBuffer (FishBoids.compute),
// orients each fish along its velocity and bends the body with a travelling sine wave
// in the vertex stage (no skinning, no bones). Cheap stylised lighting: wrap-lambert
// from the stage key light + countershading + projected caustics + depth haze.
// Never casts shadows (rendered with ShadowCastingMode.Off).
Shader "StageFlying/FishVertexSwim"
{
    Properties
    {
        _BackColor ("Back colour", Color) = (0.10, 0.32, 0.45, 1)
        _BellyColor ("Belly colour", Color) = (0.75, 0.90, 0.95, 1)
        _StripeColor ("Stripe colour", Color) = (1.0, 0.65, 0.25, 1)
        _Brightness ("Brightness", Range(0, 4)) = 1.2
        _SwimAmplitude ("Swim amplitude (m)", Range(0, 0.1)) = 0.03
        _SwimWaveLength ("Body wave length (m)", Range(0.05, 1)) = 0.28
        _CausticsStrength ("Caustics strength", Range(0, 3)) = 0.8
        [HideInInspector] _Presence ("Presence (show Timeline)", Range(0, 1)) = 1
    }

    SubShader
    {
        // Solid (Blend One Zero, ZWrite On) but queued as transparent, just before the bubbles:
        // HDRP's opaque atmospheric-scattering pass would otherwise fog the fish from the lens
        // (Cam_LED sits ~13 m away in the audience), darkening them toward the environment colour,
        // most of all near the seabed where the height fog is densest. StageHaze() below does the
        // water haze instead, starting at the flight plane.
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Opaque" "Queue" = "Transparent-10" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma only_renderers d3d11 vulkan metal

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            #include "StageCommon.hlsl"

            struct Fish
            {
                float3 position;
                float  phase;
                float3 velocity;
                float  scale;
            };
            StructuredBuffer<Fish> _FishBuffer;

            float4 _BackColor, _BellyColor, _StripeColor;
            float _Brightness, _SwimAmplitude, _SwimWaveLength, _CausticsStrength;
            float _FishLength; // set from C#: mesh length along +Z (m)
            float _Presence;   // set from C# (show Timeline): 0 = hidden, 1 = full size

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                uint   instanceID : SV_InstanceID;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0; // absolute world
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                float  variation  : TEXCOORD3;
            };

            Varyings vert(Attributes v)
            {
                Fish f = _FishBuffer[v.instanceID];
                float3 fwd = normalize(f.velocity + float3(0, 0, 1e-5));
                float3 right = normalize(cross(float3(0, 1, 0), fwd) + float3(1e-5, 0, 0));
                float3 up = cross(fwd, right);

                // body wave: amplitude grows toward the tail (z < 0), travels nose -> tail
                float3 p = v.positionOS;
                float tail = saturate(0.5 - p.z / max(_FishLength, 1e-3)); // 0 at nose .. 1 at tail
                float wave = sin(f.phase - p.z / _SwimWaveLength * 6.2831853);
                float bend = wave * _SwimAmplitude * (0.15 + tail * tail * 1.6);
                p.x += bend;
                // rotate the normal by the local slope of the wave
                float slope = cos(f.phase - p.z / _SwimWaveLength * 6.2831853) * _SwimAmplitude * (0.15 + tail * tail * 1.6) * 6.2831853 / _SwimWaveLength;
                float3 n = normalize(float3(v.normalOS.x + v.normalOS.z * slope, v.normalOS.y, v.normalOS.z - v.normalOS.x * slope));

                p *= f.scale * _Presence;
                float3 posWS = f.position + right * p.x + up * p.y + fwd * p.z;

                Varyings o;
                o.positionWS = posWS;
                o.positionCS = TransformWorldToHClip(GetCameraRelativePositionWS(posWS));
                o.normalWS = normalize(right * n.x + up * n.y + fwd * n.z);
                o.uv = v.uv;
                o.variation = frac(f.scale * 7.31 + v.instanceID * 0.618);
                return o;
            }

            float4 frag(Varyings i, bool frontFace : SV_IsFrontFace) : SV_Target
            {
                float3 n = normalize(frontFace ? i.normalWS : -i.normalWS);
                // countershading: dark back, light belly
                float topness = saturate(n.y * 0.5 + 0.5);
                float3 albedo = lerp(_BellyColor.rgb, _BackColor.rgb, smoothstep(0.35, 0.75, topness));
                // a lateral stripe on some of the fish for variety
                float stripe = smoothstep(0.06, 0.02, abs(i.uv.y - 0.55)) * step(0.55, i.variation);
                albedo = lerp(albedo, _StripeColor.rgb, stripe * 0.8);

                float3 col = StageLighting(albedo, n, i.positionWS, _CausticsStrength) * (_Brightness * StageDepthGain(i.positionWS));
                col = StageHaze(col, i.positionWS);
                return float4(col, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
