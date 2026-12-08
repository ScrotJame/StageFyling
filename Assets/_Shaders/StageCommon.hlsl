// Shared globals + helpers for StageFlying hand-written HDRP shaders.
// Globals are pushed once per frame by StageEnvironment.cs (no per-material setup).
#ifndef STAGEFLYING_COMMON_INCLUDED
#define STAGEFLYING_COMMON_INCLUDED

float4 _StageLightDir;       // xyz: direction TOWARD the key light (normalised)
float4 _StageLightColor;     // rgb
float4 _StageAmbientTop;     // rgb
float4 _StageAmbientBottom;  // rgb
float4 _StageFogColor;       // rgb, a = density (1/m)
float4 _StageCausticsParams; // x = tiling (1/m), y = global strength, z = depth falloff start (m), w = falloff length (m)
float4 _StageWaterParams;    // x = haze start distance (m: the water begins at the flight plane, the audience side is air),
                             // y = deep world Y, z = shallow world Y, w = unused
float4 _StageDepthGain;      // x = brightness gain at deep Y, y = gain at shallow Y, z = viewer fill-light strength
float4 _StageLook;           // Phase 4 show / Live Control: x = light gain, y = water hue shift (rad),
                             // z = scene mix (0 = space, 1 = ocean), w = water-portal phase (0..1, 0 = off)
TEXTURE2D(_StageCausticsTex);
SAMPLER(sampler_StageCausticsTex);

float StageCaustics(float3 positionWS)
{
    float2 uv = positionWS.xz * _StageCausticsParams.x;
    float c = SAMPLE_TEXTURE2D_LOD(_StageCausticsTex, sampler_StageCausticsTex, uv, 0).r;
    return c * _StageCausticsParams.y;
}

float3 StageLighting(float3 albedo, float3 n, float3 positionWS, float causticsStrength)
{
    float ndl = dot(n, _StageLightDir.xyz);
    float wrap = saturate((ndl + 0.35) / 1.35);
    float3 ambient = lerp(_StageAmbientBottom.rgb, _StageAmbientTop.rgb, saturate(n.y * 0.5 + 0.5));
    float caustic = StageCaustics(positionWS) * causticsStrength * saturate(ndl + 0.2);
    // Fill light from the viewer: the audience sits low and mostly sees the fishes' shaded
    // bellies, which the overhead key light never reaches.
    float3 toView = normalize(-GetCameraRelativePositionWS(positionWS));
    float fillTerm = saturate(dot(n, toView) * 0.5 + 0.5);
    float fill = fillTerm * fillTerm * _StageDepthGain.z;
    return albedo * (ambient + _StageLightColor.rgb * (wrap + caustic + fill));
}

// Water distance between the lens and positionWS: the stretch from the audience seat to the
// flight plane is air (the real auditorium), so haze only accumulates past _StageWaterParams.x.
float StageWaterDistance(float3 positionWS)
{
    return max(length(GetCameraRelativePositionWS(positionWS)) - _StageWaterParams.x, 0.0);
}

// Brightness by water depth: shallow (near the surface, high Y) brighter, deep (near the seabed) dimmer.
float StageDepthGain(float3 positionWS)
{
    float t = saturate((positionWS.y - _StageWaterParams.y) / max(_StageWaterParams.z - _StageWaterParams.y, 1e-3));
    return lerp(_StageDepthGain.x, _StageDepthGain.y, t);
}

float3 StageHaze(float3 col, float3 positionWS)
{
    float k = 1.0 - exp(-StageWaterDistance(positionWS) * _StageFogColor.a);
    return lerp(col, _StageFogColor.rgb, k);
}

// Fade factor for additive effects: same haze curve, but fades to black instead of fog colour.
float StageHazeFade(float3 positionWS)
{
    return exp(-StageWaterDistance(positionWS) * _StageFogColor.a);
}

// Rotate a colour's hue around the grey axis by a radians (Live Control water tint).
float3 StageHueShift(float3 c, float a)
{
    const float3 k = float3(0.57735, 0.57735, 0.57735);
    float ca = cos(a);
    return c * ca + cross(k, c) * sin(a) + k * dot(k, c) * (1.0 - ca);
}

float StageHash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

#endif
