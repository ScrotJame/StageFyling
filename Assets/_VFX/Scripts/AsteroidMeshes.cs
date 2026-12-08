// Procedural asteroid / moon-rock meshes for AsteroidField (no imported art). Four variants,
// each a subdivided icosphere pushed out by multi-octave 3D value noise, dented by a few
// craters (bowl + raised rim) and squashed into a flat-ish lumpy shape. Deterministic (fixed
// seed per variant) and built once, then cached for the session. Meshes are about 1 m across
// (radius ~0.5), so an instance scale equals the rock's diameter in metres.
using System.Collections.Generic;
using UnityEngine;

namespace StageFlying.VFX
{
    public static class AsteroidMeshes
    {
        public const int VariantCount = 4;
        /// <summary>Icosphere subdivision level: 3 = 642 vertices / 1280 triangles per rock.</summary>
        const int Subdivisions = 3;

        static readonly Mesh[] Cache = new Mesh[VariantCount];

        /// <summary>Rock mesh variant (0..VariantCount-1, wrapped). Built on first use, then cached.</summary>
        public static Mesh Get(int variant)
        {
            variant = ((variant % VariantCount) + VariantCount) % VariantCount;
            Mesh m = Cache[variant];
            if (m) return m;                       // Unity null check: rebuilt if destroyed
            m = Build(variant);
            Cache[variant] = m;
            return m;
        }

        static Mesh Build(int variant)
        {
            uint seed = 0x9E3779B9u * (uint)(variant + 1) + 0x7F4A7C15u;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            Icosphere(Subdivisions, verts, tris);

            // per-variant shape: squash (flat-ish), noise character, crater count
            Vector3 squash = new Vector3(
                Range(ref seed, 0.85f, 1.15f),
                Range(ref seed, 0.55f, 0.8f),
                Range(ref seed, 0.75f, 1.05f));
            float noiseAmp = Range(ref seed, 0.16f, 0.26f);
            float noiseFreq = Range(ref seed, 1.3f, 2.0f);
            Vector3 noiseOffset = new Vector3(Range(ref seed, -50f, 50f), Range(ref seed, -50f, 50f), Range(ref seed, -50f, 50f));

            int craterCount = 3 + (int)(Next(ref seed) % 3u); // 3..5
            var craterDir = new Vector3[craterCount];
            var craterSize = new float[craterCount];   // angular radius (radians)
            var craterDepth = new float[craterCount];
            for (int c = 0; c < craterCount; c++)
            {
                craterDir[c] = RandomUnit(ref seed);
                craterSize[c] = Range(ref seed, 0.25f, 0.6f);
                craterDepth[c] = Range(ref seed, 0.05f, 0.12f);
            }

            float maxR = 0f;
            for (int i = 0; i < verts.Count; i++)
            {
                Vector3 d = verts[i]; // unit
                Vector3 p = d * noiseFreq + noiseOffset;
                float n = 0f, amp = 1f, freq = 1f, norm = 0f;
                for (int o = 0; o < 4; o++)
                {
                    n += (ValueNoise(p * freq, seed) * 2f - 1f) * amp;
                    norm += amp;
                    amp *= 0.5f;
                    freq *= 2.1f;
                }
                float r = 1f + noiseAmp * n / norm;

                for (int c = 0; c < craterCount; c++)
                {
                    float ang = Mathf.Acos(Mathf.Clamp(Vector3.Dot(d, craterDir[c]), -1f, 1f));
                    float t = ang / craterSize[c];
                    if (t < 1f) r -= craterDepth[c] * (1f - t * t);                 // bowl
                    else if (t < 1.45f)                                              // raised rim
                    {
                        float k = (t - 1f) / 0.45f;
                        r += craterDepth[c] * 0.35f * Mathf.Sin(k * Mathf.PI);
                    }
                }

                Vector3 v = Vector3.Scale(d * r, squash);
                verts[i] = v;
                maxR = Mathf.Max(maxR, v.magnitude);
            }

            // normalise to radius ~0.5 so instance scale = diameter
            float s = 0.5f / Mathf.Max(maxR, 1e-3f);
            for (int i = 0; i < verts.Count; i++) verts[i] *= s;

            // simple spherical UVs (the asteroid material does not rely on them)
            var uvs = new List<Vector2>(verts.Count);
            for (int i = 0; i < verts.Count; i++)
            {
                Vector3 d = verts[i].normalized;
                uvs.Add(new Vector2(Mathf.Atan2(d.x, d.z) / (2f * Mathf.PI) + 0.5f, d.y * 0.5f + 0.5f));
            }

            var mesh = new Mesh { name = "Asteroid_" + variant, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);
            return mesh;
        }

        // ---------------------------------------------------------------- icosphere

        static void Icosphere(int subdivisions, List<Vector3> verts, List<int> tris)
        {
            float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            Vector3[] baseV =
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            foreach (var v in baseV) verts.Add(v.normalized);
            int[] baseT =
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11,
                1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9,
                4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
            };
            tris.AddRange(baseT);

            var midCache = new Dictionary<long, int>();
            for (int s = 0; s < subdivisions; s++)
            {
                var next = new List<int>(tris.Count * 4);
                midCache.Clear();
                for (int i = 0; i < tris.Count; i += 3)
                {
                    int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                    int ab = Midpoint(a, b, verts, midCache);
                    int bc = Midpoint(b, c, verts, midCache);
                    int ca = Midpoint(c, a, verts, midCache);
                    next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                tris.Clear();
                tris.AddRange(next);
            }
        }

        static int Midpoint(int a, int b, List<Vector3> verts, Dictionary<long, int> cache)
        {
            long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            if (cache.TryGetValue(key, out int idx)) return idx;
            idx = verts.Count;
            verts.Add(((verts[a] + verts[b]) * 0.5f).normalized);
            cache.Add(key, idx);
            return idx;
        }

        // ---------------------------------------------------------------- noise / random

        static float ValueNoise(Vector3 p, uint seed)
        {
            int x0 = Mathf.FloorToInt(p.x), y0 = Mathf.FloorToInt(p.y), z0 = Mathf.FloorToInt(p.z);
            float fx = p.x - x0, fy = p.y - y0, fz = p.z - z0;
            float ux = fx * fx * (3f - 2f * fx), uy = fy * fy * (3f - 2f * fy), uz = fz * fz * (3f - 2f * fz);
            float c000 = Hash01(x0, y0, z0, seed), c100 = Hash01(x0 + 1, y0, z0, seed);
            float c010 = Hash01(x0, y0 + 1, z0, seed), c110 = Hash01(x0 + 1, y0 + 1, z0, seed);
            float c001 = Hash01(x0, y0, z0 + 1, seed), c101 = Hash01(x0 + 1, y0, z0 + 1, seed);
            float c011 = Hash01(x0, y0 + 1, z0 + 1, seed), c111 = Hash01(x0 + 1, y0 + 1, z0 + 1, seed);
            float x00 = Mathf.Lerp(c000, c100, ux), x10 = Mathf.Lerp(c010, c110, ux);
            float x01 = Mathf.Lerp(c001, c101, ux), x11 = Mathf.Lerp(c011, c111, ux);
            return Mathf.Lerp(Mathf.Lerp(x00, x10, uy), Mathf.Lerp(x01, x11, uy), uz);
        }

        static float Hash01(int x, int y, int z, uint seed)
        {
            uint h = seed ^ ((uint)x * 0x8DA6B343u) ^ ((uint)y * 0xD8163841u) ^ ((uint)z * 0xCB1AB31Fu);
            h ^= h >> 16; h *= 0x7FEB352Du; h ^= h >> 15; h *= 0x846CA68Bu; h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f;
        }

        static uint Next(ref uint s)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            return s;
        }

        static float Range(ref uint s, float a, float b) => a + (b - a) * ((Next(ref s) & 0xFFFFFF) / 16777216f);

        static Vector3 RandomUnit(ref uint s)
        {
            float z = Range(ref s, -1f, 1f);
            float a = Range(ref s, 0f, Mathf.PI * 2f);
            float r = Mathf.Sqrt(1f - z * z);
            return new Vector3(r * Mathf.Cos(a), r * Mathf.Sin(a), z);
        }
    }
}
