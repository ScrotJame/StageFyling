// Small procedural meshes so the PoC has no dependency on imported art.
using System.Collections.Generic;
using UnityEngine;

namespace StageFlying.VFX
{
    public static class ProceduralMeshes
    {
        /// <summary>Low-poly fish along +Z (nose at +length/2). ~70 triangles.
        /// UV.x = around the body, UV.y = 0 belly .. 1 back (used for the side stripe).</summary>
        public static Mesh Fish(float length = 0.3f)
        {
            const int sides = 6;
            // body profile: (z along length 0..1 from nose, half width, half height)
            var profile = new[]
            {
                new Vector3(0.00f, 0.000f, 0.000f),
                new Vector3(0.10f, 0.045f, 0.070f),
                new Vector3(0.30f, 0.070f, 0.110f),
                new Vector3(0.55f, 0.060f, 0.095f),
                new Vector3(0.78f, 0.030f, 0.050f),
                new Vector3(0.88f, 0.012f, 0.020f),
            };
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            float halfL = length * 0.5f;

            for (int r = 0; r < profile.Length; r++)
            {
                for (int s = 0; s <= sides; s++)
                {
                    float a = s / (float)sides * Mathf.PI * 2f;
                    float x = Mathf.Sin(a) * profile[r].y * length;
                    float y = Mathf.Cos(a) * profile[r].z * length;
                    float z = halfL - profile[r].x * length;
                    verts.Add(new Vector3(x, y, z));
                    uvs.Add(new Vector2(s / (float)sides, Mathf.Cos(a) * 0.5f + 0.5f));
                }
            }
            int ring = sides + 1;
            for (int r = 0; r < profile.Length - 1; r++)
                for (int s = 0; s < sides; s++)
                {
                    int a = r * ring + s, b = a + 1, c = a + ring, d = c + 1;
                    tris.AddRange(new[] { a, c, b, b, c, d });
                }
            // close the tail end of the body
            int tailCenter = verts.Count;
            verts.Add(new Vector3(0f, 0f, halfL - 0.9f * length));
            uvs.Add(new Vector2(0.5f, 0.5f));
            int lastRing = (profile.Length - 1) * ring;
            for (int s = 0; s < sides; s++) tris.AddRange(new[] { lastRing + s, tailCenter, lastRing + s + 1 });

            // vertical tail fin (double sided via Cull Off)
            float zBase = halfL - 0.86f * length, zTip = halfL - 1.18f * length;
            int f0 = verts.Count;
            verts.Add(new Vector3(0f, 0f, zBase));
            verts.Add(new Vector3(0f, 0.13f * length, zTip));
            verts.Add(new Vector3(0f, 0f, zTip + 0.06f * length));
            verts.Add(new Vector3(0f, -0.11f * length, zTip));
            uvs.Add(new Vector2(0.5f, 0.5f)); uvs.Add(new Vector2(0.5f, 1f)); uvs.Add(new Vector2(0.5f, 0.5f)); uvs.Add(new Vector2(0.5f, 0f));
            tris.AddRange(new[] { f0, f0 + 1, f0 + 2, f0, f0 + 2, f0 + 3 });

            // small dorsal fin
            int d0 = verts.Count;
            verts.Add(new Vector3(0f, 0.10f * length, halfL - 0.25f * length));
            verts.Add(new Vector3(0f, 0.19f * length, halfL - 0.45f * length));
            verts.Add(new Vector3(0f, 0.08f * length, halfL - 0.55f * length));
            uvs.Add(new Vector2(0.5f, 1f)); uvs.Add(new Vector2(0.5f, 1f)); uvs.Add(new Vector2(0.5f, 1f));
            tris.AddRange(new[] { d0, d0 + 1, d0 + 2 });

            var mesh = new Mesh { name = "FishLowPoly" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Open cone frustum, apex up. UV.x around, UV.y 0 at top .. 1 at bottom.</summary>
        public static void AppendCone(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t,
                                      Matrix4x4 m, float topRadius, float bottomRadius, float length, int sides)
        {
            int start = v.Count;
            for (int s = 0; s <= sides; s++)
            {
                float a = s / (float)sides * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                var top = dir * topRadius;
                var bottom = dir * bottomRadius + Vector3.down * length;
                var slope = new Vector3(0f, (bottomRadius - topRadius) / length, 0f);
                var normal = (dir + slope).normalized;
                v.Add(m.MultiplyPoint3x4(top)); n.Add(m.MultiplyVector(normal).normalized); uv.Add(new Vector2(s / (float)sides, 0f));
                v.Add(m.MultiplyPoint3x4(bottom)); n.Add(m.MultiplyVector(normal).normalized); uv.Add(new Vector2(s / (float)sides, 1f));
            }
            for (int s = 0; s < sides; s++)
            {
                int a = start + s * 2;
                t.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
            }
        }
    }
}
