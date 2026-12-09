// Inside-out sphere around the stage: deep-ocean gradient + parallax layers of marine
// snow / particulate whose UVs scroll with _StageFlow (accumulated from the performer's
// pitch and vertical velocity by StageEnvironment.cs). Diving makes the world stream
// upward past the flyer = the "Optical Flow" illusion of sinking deeper.
// Phase 4: the same sphere is the space scene too. _StageLook.z blends ocean (1) and a
// procedural starfield + nebula (0); _StageLook.w is the water-portal phase (expanding
// ring of light + surface ripples during the space -> ocean dive); _StageLook.y tints the water.
Shader "StageFlying/OceanBackdropFlow"
{
    Properties
    {
        _SurfaceColor ("Surface colour", Color) = (0.10, 0.45, 0.60, 1)
        _MidColor ("Mid colour", Color) = (0.02, 0.16, 0.28, 1)
        _DeepColor ("Deep colour", Color) = (0.00, 0.02, 0.06, 1)
        _SnowColor ("Particulate colour", Color) = (0.55, 0.80, 0.90, 1)
        _SnowAmount ("Particulate amount", Range(0, 2)) = 0.6
        _StreakLength ("Streak length by speed", Range(0, 8)) = 3
        _SunGlow ("Surface glow", Range(0, 2)) = 0.6
        _Brightness ("Brightness", Range(0, 4)) = 1
        _StarColor ("Star colour", Color) = (0.85, 0.90, 1.0, 1)
        _NebulaA ("Nebula colour A", Color) = (0.20, 0.08, 0.35, 1)
        _NebulaB ("Nebula colour B", Color) = (0.05, 0.18, 0.40, 1)
        _StarAmount ("Star amount", Range(0, 4)) = 1.6
        _PortalColor ("Portal colour", Color) = (0.55, 0.90, 1.0, 1)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+400" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            Cull Front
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

            float4 _SurfaceColor, _MidColor, _DeepColor, _SnowColor;
            float _SnowAmount, _StreakLength, _SunGlow, _Brightness;
            float4 _StarColor, _NebulaA, _NebulaB, _PortalColor;
            float _StarAmount;
            float4 _StageFlow;   // x = horizontal offset, y = vertical offset, z = flow speed (for streaks), w = depth 0..1
            float4 _StagePlunge; // xyz = unit impact direction on backdrop sphere, w = plunge intensity 0..1

            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dirOS : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformWorldToHClip(TransformObjectToWorld(v.positionOS));
                o.dirOS = v.positionOS;
                return o;
            }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(StageHash(i), StageHash(i + float2(1, 0)), u.x),
                            lerp(StageHash(i + float2(0, 1)), StageHash(i + float2(1, 1)), u.x), u.y);
            }

            // sparse dots, elongated vertically by streak (motion blur when flow is fast)
            float Snow(float2 uv, float scale, float streak)
            {
                float2 p = uv * scale;
                p.y /= (1.0 + streak);
                float2 cell = floor(p);
                float2 f = frac(p) - 0.5;
                float h = StageHash(cell);
                float2 jitter = float2(StageHash(cell + 7.1), StageHash(cell + 3.3)) - 0.5;
                float2 d = f - jitter * 0.6;
                d.y *= (1.0 + streak) * 0.6 + 0.4;
                float dotv = smoothstep(0.08, 0.0, length(d));
                return dotv * step(0.72, h);
            }

            // pinpoint stars: one candidate per cell, brightness and twinkle from the cell hash
            float Stars(float2 uv, float scale, float density, float streak)
            {
                float2 p = uv * scale;
                p.y /= (1.0 + streak);
                float2 cell = floor(p);
                float h = StageHash(cell);
                float2 jitter = float2(StageHash(cell + 1.7), StageHash(cell + 9.2)) - 0.5;
                float2 d = frac(p) - 0.5 - jitter * 0.7;
                d.y *= (1.0 + streak) * 0.6 + 0.4;
                float r = length(d);
                float tw = 0.65 + 0.35 * sin(_TimeParameters.x * (1.0 + h * 3.0) + h * 40.0);
                return smoothstep(0.06, 0.0, r) * step(1.0 - density, h) * (0.4 + 0.6 * frac(h * 13.7)) * tw;
            }

            float3 OceanColor(float3 dir, float2 uv, float streak)
            {
                float depth = _StageFlow.w; // 0 shallow .. 1 deep, darkens everything when diving
                float h = dir.y;
                float3 col = h > 0 ? lerp(_MidColor.rgb, _SurfaceColor.rgb, pow(saturate(h), 0.8))
                                   : lerp(_MidColor.rgb, _DeepColor.rgb, pow(saturate(-h), 0.6));
                // diffuse glow from the surface above
                col += _SurfaceColor.rgb * _SunGlow * pow(saturate(h), 6.0);
                col *= lerp(1.0, 0.35, depth);

                float snow = 0;
                snow += Snow(uv + float2(_StageFlow.x * 0.010, _StageFlow.y * 0.020), 90.0, streak) * 0.5;
                snow += Snow(uv + float2(_StageFlow.x * 0.020, _StageFlow.y * 0.045) + 0.31, 55.0, streak) * 0.8;
                snow += Snow(uv + float2(_StageFlow.x * 0.035, _StageFlow.y * 0.080) + 0.71, 32.0, streak) * 1.0;
                // soft drifting murk
                float murk = Noise(uv * float2(12, 6) + float2(_TimeParameters.x * 0.01, _StageFlow.y * 0.03));
                col += _MidColor.rgb * (murk - 0.5) * 0.25;
                col += _SnowColor.rgb * snow * _SnowAmount * saturate(1.0 - abs(h) * 0.8);
                return StageHueShift(max(col, 0), _StageLook.y);
            }

            float3 SpaceColor(float3 dir, float2 uv, float streak)
            {
                // slow zero-g drift plus the performer-driven optical flow (weaker than in water)
                float2 drift = float2(_TimeParameters.x * 0.002 + _StageFlow.x * 0.006, _StageFlow.y * 0.012);
                float n1 = Noise(uv * float2(7, 4) + drift * 2.0);
                float n2 = Noise(uv * float2(17, 9) - drift * 3.0 + 4.2);
                float neb = saturate(n1 * 0.7 + n2 * 0.5 - 0.45);
                float3 col = float3(0.004, 0.005, 0.012) + lerp(_NebulaA.rgb, _NebulaB.rgb, n2) * neb * 0.6;
                float stars = 0;
                stars += Stars(uv + drift * 0.5, 160.0, 0.22, streak * 0.5) * 0.6;
                stars += Stars(uv + drift * 1.0 + 0.37, 90.0, 0.18, streak) * 0.9;
                stars += Stars(uv + drift * 2.0 + 0.71, 45.0, 0.10, streak * 1.5) * 1.4;
                col += _StarColor.rgb * stars * _StarAmount;
                return col;
            }

            // expanding ring of light (the water surface rushing past) + caustic ripples + sight-line plunge splash rays
            float3 PortalGlow(float3 dir, float2 uv, float phase)
            {
                float env = sin(phase * 3.14159265);
                float plungeAmt = saturate(_StagePlunge.w);
                float3 axis = plungeAmt > 0.001 ? normalize(_StagePlunge.xyz) : float3(0, 0, 1);
                float ang = acos(clamp(dot(dir, axis), -1.0, 1.0));
                float radius = lerp(0.05, 1.9, phase * phase);
                float ringWidth = lerp(0.16, 0.22, plungeAmt);
                float ring = exp(-pow((ang - radius) / ringWidth, 2.0));
                float ripple = Noise(uv * float2(40, 20) + float2(0, phase * 6.0));
                float inner = saturate(1.0 - ang / max(radius, 1e-3)) * 0.35;
                float flash = smoothstep(0.75, 0.95, phase) * (1.0 - smoothstep(0.95, 1.0, phase));

                // radial foam/spray streaks around the performer's actual water entry point (NaN-safe & seamless)
                float spray = 0.0;
                if (plungeAmt > 0.001)
                {
                    float3 refUp = abs(axis.y) < 0.95 ? float3(0, 1, 0) : float3(1, 0, 0);
                    float3 tU = normalize(cross(refUp, axis));
                    float3 tV = cross(axis, tU);
                    float pu = dot(dir, tU);
                    float pv = dot(dir, tV);
                    float rad2 = pu * pu + pv * pv;
                    float2 radialUnit = rad2 > 1e-8 ? float2(pu, pv) * rsqrt(rad2) : float2(1, 0);
                    float rays = Noise(radialUnit * 3.0 + float2(0, ang * 7.0 - phase * 11.0));
                    float secondRing = exp(-pow((ang - radius * 0.62) / 0.11, 2.0));
                    spray = (pow(saturate(rays), 2.0) * (ring * 1.4 + secondRing * 0.9 + inner * 0.6)) * plungeAmt * env;
                }

                float3 splashCol = lerp(_PortalColor.rgb, float3(0.85, 0.97, 1.0), plungeAmt * 0.55);
                return splashCol * (env * (ring * (0.8 + 0.6 * ripple) + inner * ripple) + flash * 0.9 + spray * 1.35);
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 dir = normalize(i.dirOS);
                // equirect-ish UV; flow scrolls V (vertical streaming) and U (lateral)
                float2 uv = float2(atan2(dir.x, dir.z) / 6.2831853, dir.y * 0.5);
                float streak = (saturate(abs(_StageFlow.z) * 0.25) + saturate(_StagePlunge.w) * 1.35) * _StreakLength;
                float mixOcean = saturate(_StageLook.z);

                float3 col = 0;
                UNITY_BRANCH if (mixOcean > 0.001) col += OceanColor(dir, uv, streak) * mixOcean;
                UNITY_BRANCH if (mixOcean < 0.999) col += SpaceColor(dir, uv, streak) * (1.0 - mixOcean);
                UNITY_BRANCH if (_StageLook.w > 0.001) col += PortalGlow(dir, uv, saturate(_StageLook.w));

                return float4(max(col, 0) * _Brightness, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
