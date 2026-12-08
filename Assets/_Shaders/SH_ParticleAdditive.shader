// HDRP unlit additive billboards for ParticleField.compute (bubbles / dust).
// Drawn with Graphics.RenderPrimitives: 6 vertices per particle, instance = particle.
// No lighting, no shadows, no depth write: the cheapest possible transparent path.
Shader "StageFlying/ParticleAdditive"
{
    Properties
    {
        [HDR] _Color ("Colour", Color) = (0.6, 0.85, 1.0, 1)
        _Intensity ("Intensity", Range(0, 8)) = 1
        [Enum(Bubble,0,Glint,1)] _Style ("Style", Float) = 0
        _Twinkle ("Twinkle", Range(0, 1)) = 0.5
        _SpeedStretch ("Stretch by speed", Range(0, 2)) = 0.3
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

            struct Particle
            {
                float3 position;
                float  life;
                float3 velocity;
                float  size;
                float  maxLife;
                float  seed;
                float2 pad;
            };
            StructuredBuffer<Particle> _Particles;

            float4 _Color;
            float _Intensity, _Style, _Twinkle, _SpeedStretch, _Presence;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float  alpha      : TEXCOORD1;
            };

            static const float2 kCorners[6] = { float2(-1,-1), float2(1,-1), float2(1,1), float2(-1,-1), float2(1,1), float2(-1,1) };

            Varyings vert(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
            {
                Particle p = _Particles[instanceID];
                float2 c = kCorners[vertexID % 6];

                float3 rws = GetCameraRelativePositionWS(p.position);
                float3 camRight = UNITY_MATRIX_V[0].xyz;
                float3 camUp = UNITY_MATRIX_V[1].xyz;

                // stretch along screen-projected velocity for a little motion blur
                float3 vel = p.velocity;
                float3 vScreen = camRight * dot(vel, camRight) + camUp * dot(vel, camUp);
                float vLen = length(vScreen);
                float3 axisY = vLen > 1e-3 ? vScreen / vLen : camUp;
                float3 axisX = normalize(cross(axisY, normalize(-rws)) + 1e-5);
                float stretch = 1.0 + vLen * _SpeedStretch;

                float age = p.maxLife - p.life;
                float fade = saturate(age / 0.4) * saturate(p.life / 0.6);
                float size = p.size * (0.6 + 0.4 * fade);

                rws += (axisX * c.x + axisY * c.y * stretch) * size;

                Varyings o;
                o.positionCS = TransformWorldToHClip(rws);
                o.uv = c;
                float tw = lerp(1.0, 0.5 + 0.5 * sin(_TimeParameters.x * (3.0 + p.seed * 9.0) + p.seed * 40.0), _Twinkle);
                o.alpha = fade * tw * StageHazeFade(p.position) * StageDepthGain(p.position) * _Presence;
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float r = length(i.uv);
                if (r > 1.0) discard;
                float a;
                if (_Style < 0.5)
                {
                    // bubble: bright rim + small highlight, see-through middle
                    float rim = smoothstep(0.65, 0.92, r) * smoothstep(1.0, 0.92, r);
                    float hl = smoothstep(0.28, 0.0, length(i.uv - float2(-0.35, 0.35)));
                    a = rim * 0.9 + hl * 0.8 + 0.06;
                }
                else
                {
                    // glint: soft core with a sharp centre
                    a = exp(-r * r * 6.0) + exp(-r * r * 40.0) * 1.5;
                }
                return float4(_Color.rgb * (a * i.alpha * _Intensity), 0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
