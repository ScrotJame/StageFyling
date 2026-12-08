// Performer interaction "as seen from the audience".
//
// Live show: the real performer flies in front of the LED wall, and every virtual element
// sits *behind* the flight plane so it ends up on the wall. A plain 3D distance test against
// the performer would never fire (nothing virtual is near z = 0). Instead each element tests
// against the performer's sight-line shadow: the line from the audience sweet spot
// (_ViewerPos, = Cam_LED) through the performer. Radii and velocities are scaled by the
// element's distance along that line, so what parts around the flyer on the wall matches
// the flyer's silhouette and motion from the sweet spot.
//
// _ViewerPos.w < 0.5 falls back to plain 3D distance around the performer.
#ifndef STAGE_PROJECTION_INCLUDED
#define STAGE_PROJECTION_INCLUDED

float4 _ViewerPos;     // xyz world, w = 1 -> projected interaction
float4 _PerformerPos;  // xyz world, w = 1 when valid
float4 _PerformerVel;  // xyz m/s, w = speed

struct PerformerShadow
{
    float3 center;   // closest point on the sight line (or the performer itself in 3D mode)
    float  scale;    // distance along the line / viewer-performer distance (1 in 3D mode)
    float3 axis;     // unit sight-line direction (0 in 3D mode)
    float3 velocity; // performer velocity as it appears at this depth (perpendicular to the line, scaled)
};

PerformerShadow GetPerformerShadow(float3 p)
{
    // 3D fallback values first (single exit keeps FXC happy about initialisation).
    PerformerShadow s;
    s.center = _PerformerPos.xyz;
    s.scale = 1.0;
    s.axis = float3(0, 0, 0);
    s.velocity = _PerformerVel.xyz;
    if (_ViewerPos.w > 0.5)
    {
        float3 toPerf = _PerformerPos.xyz - _ViewerPos.xyz;
        float L = max(length(toPerf), 1e-3);
        float3 a = toPerf / L;
        float along = max(dot(p - _ViewerPos.xyz, a), 0.1 * L);
        s.center = _ViewerPos.xyz + a * along;
        s.scale = along / L;
        s.axis = a;
        s.velocity = (_PerformerVel.xyz - a * dot(_PerformerVel.xyz, a)) * s.scale;
    }
    return s;
}

// Point on the sight line where it crosses the world plane z = zPlane (projected mode),
// or the performer position (3D mode / line nearly parallel to the plane).
float3 PerformerShadowAtDepth(float zPlane, out float scale)
{
    scale = 1.0;
    if (_ViewerPos.w < 0.5) return _PerformerPos.xyz;
    float3 toPerf = _PerformerPos.xyz - _ViewerPos.xyz;
    if (toPerf.z < 1e-2) return _PerformerPos.xyz;
    scale = max((zPlane - _ViewerPos.z) / toPerf.z, 0.1);
    return _ViewerPos.xyz + toPerf * scale;
}

#endif
