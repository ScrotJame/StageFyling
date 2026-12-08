// Procedural lunar ground for the space phase (replaces "no ground" while oceanMix < ~0.5; the
// Seabed stays for the ocean). One analytic height function drives everything:
//   * the mesh (a ~82 m disc grid centred on this transform = the Stage root, floor y = 0),
//   * HeightAt / NormalAt (asteroids rest on / bounce off it; no mesh raycast, no allocation),
//   * a runtime albedo texture (darker crater bowls, bright fresh ejecta, dark "maria" patches),
//     applied as _BaseColorMap through a MaterialPropertyBlock so it always matches the shape.
// Shape: exactly flat inside flatRadius (the stage area), rolling regolith noise further out,
// many overlapping craters (bowl + raised rim), a few large hills towards the horizon (mostly
// upstage = +Z, where the LED camera looks) and an edge that falls away so the horizon reads
// crisply against the starfield. Keep it inside the backdrop sphere (radius 45 around (0,4,0)).
// The transform is treated as position-only (no rotation / scale).
// The material (M_MoonRegolith, HDRP/Lit) adds the fine grain through its tileable detail map.
// Presence (ShowSceneState) 0 = forceRenderingOff (not serialized: safe while previewing).
using UnityEngine;
using UnityEngine.Rendering;

namespace StageFlying.VFX
{
    [ExecuteAlways, RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class MoonTerrain : MonoBehaviour
    {
        /// <summary>The enabled terrain (set in OnEnable, cleared in OnDisable).</summary>
        public static MoonTerrain Instance { get; private set; }

        [Header("Disc")]
        [Tooltip("Ground radius (m). Stays inside the backdrop sphere (radius 45 around (0,4,0)).")]
        [SerializeField, Range(10f, 42f)] float radius = 41f;
        [Tooltip("Grid cells across the disc diameter.")]
        [SerializeField, Range(32, 400)] int resolution = 256;
        [Tooltip("Exactly flat (y = 0) inside this radius: the stage floor.")]
        [SerializeField] float flatRadius = 7f;
        [Tooltip("Blend distance from flat to full relief.")]
        [SerializeField] float flatBlend = 5f;
        [SerializeField] int seed = 1969;

        [Header("Regolith relief")]
        [SerializeField] float noiseAmplitude = 0.45f;
        [Tooltip("Base frequency of the rolling noise (1/m).")]
        [SerializeField] float noiseScale = 0.06f;

        [Header("Craters")]
        [SerializeField, Range(0, 200)] int craterCount = 90;
        [Tooltip("Crater radius range (m); small ones are far more common.")]
        [SerializeField] Vector2 craterRadius = new Vector2(0.8f, 7f);
        [Tooltip("Bowl depth as a fraction of the radius.")]
        [SerializeField] Vector2 craterDepth = new Vector2(0.15f, 0.3f);
        [Tooltip("Rim height as a fraction of the radius.")]
        [SerializeField] float rimHeight = 0.07f;
        [Tooltip("Share of craters placed upstage (+Z, visible to the LED camera).")]
        [SerializeField, Range(0f, 1f)] float upstageBias = 0.75f;

        [Header("Horizon")]
        [SerializeField, Range(0, 12)] int hillCount = 6;
        [SerializeField] Vector2 hillHeight = new Vector2(2f, 5.5f);
        [SerializeField] Vector2 hillWidth = new Vector2(5f, 10f);
        [Tooltip("Distance of the hill centres from the stage (m).")]
        [SerializeField] Vector2 hillDistance = new Vector2(26f, 34f);
        [Tooltip("The ground falls away by this much (m) between edgeStart and the rim of the disc.")]
        [SerializeField] float edgeDrop = 4f;
        [SerializeField] float edgeStart = 34f;

        [Header("Albedo (runtime texture, _BaseColorMap)")]
        [SerializeField] bool generateAlbedo = true;
        [SerializeField, Range(128, 2048)] int albedoResolution = 512;
        [Tooltip("Large dark mare patches (0 = none).")]
        [SerializeField, Range(0f, 1f)] float mariaStrength = 0.35f;

        [Header("Show")]
        [SerializeField, Range(0f, 1f)] float presence = 1f;

        /// <summary>0..1, 0 = not drawn (driven by ShowSceneState).</summary>
        public float Presence
        {
            get => presence;
            set { presence = Mathf.Clamp01(value); ApplyPresence(); }
        }

        // feature tables, rebuilt only when parameters change (never in queries)
        float[] _cx, _cz, _cr, _cDepth, _cRim, _cFresh;
        float[] _hx, _hz, _hh, _hInvW2;
        Vector2 _noiseOffset, _mariaOffset;
        Mesh _mesh;
        Texture2D _albedo;
        MeshRenderer _renderer;
        MaterialPropertyBlock _mpb;
        bool _dirty = true;

        static readonly int IdBaseColorMap = Shader.PropertyToID("_BaseColorMap");

        void OnEnable()
        {
            Instance = this;
            _renderer = GetComponent<MeshRenderer>();
            Build();
            ApplyPresence();
        }

        void OnDisable()
        {
            if (Instance == this) Instance = null;
            if (_renderer) _renderer.SetPropertyBlock(null);
            Release(_mesh); _mesh = null;
            Release(_albedo); _albedo = null;
        }

        void OnValidate()
        {
            radius = Mathf.Clamp(radius, 10f, 42f);
            flatRadius = Mathf.Clamp(flatRadius, 0f, radius - 1f);
            flatBlend = Mathf.Max(0.1f, flatBlend);
            edgeStart = Mathf.Clamp(edgeStart, flatRadius + flatBlend, radius - 0.5f);
            craterRadius.x = Mathf.Max(0.2f, craterRadius.x);
            craterRadius.y = Mathf.Max(craterRadius.x, craterRadius.y);
            _dirty = true;
            _cx = null;
        }

        void Update()
        {
            if (_dirty || !_mesh) Build();
            if (_renderer && _renderer.forceRenderingOff != presence <= 0.001f) ApplyPresence();
        }

        static void Release(Object o)
        {
            if (!o) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }

        void ApplyPresence()
        {
            if (!_renderer) _renderer = GetComponent<MeshRenderer>();
            if (_renderer) _renderer.forceRenderingOff = presence <= 0.001f;
        }

        // ------------------------------------------------------------------ queries

        /// <summary>World Y of the ground surface under worldPos (analytic; same function as the mesh).</summary>
        public float HeightAt(Vector3 worldPos)
        {
            Vector3 o = transform.position;
            return o.y + LocalHeight(worldPos.x - o.x, worldPos.z - o.z);
        }

        /// <summary>World-space surface normal under worldPos.</summary>
        public Vector3 NormalAt(Vector3 worldPos)
        {
            Vector3 o = transform.position;
            float x = worldPos.x - o.x, z = worldPos.z - o.z;
            const float e = 0.1f;
            float dx = LocalHeight(x - e, z) - LocalHeight(x + e, z);
            float dz = LocalHeight(x, z - e) - LocalHeight(x, z + e);
            return new Vector3(dx, 2f * e, dz).normalized;
        }

        /// <summary>Ground radius (m) around the transform.</summary>
        public float Radius => radius;

        static float Smooth01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        float Noise(float x, float z)
        {
            float s = noiseScale, a = 1f, sum = 0f;
            for (int o = 0; o < 3; o++)
            {
                sum += (Mathf.PerlinNoise(x * s + _noiseOffset.x, z * s + _noiseOffset.y) - 0.5f) * 2f * a;
                s *= 2.1f; a *= 0.42f;
            }
            return sum * noiseAmplitude;
        }

        /// <summary>Crater bowl + rim profile at t = distance / radius (0..2), in units of radius.</summary>
        static float CraterProfile(float t, float depth, float rim)
        {
            if (t < 1f) return -depth * (1f - t * t) + rim * t * t * t;
            float s = 1f - (t - 1f);           // 1 at the crest .. 0 at t = 2
            return rim * s * s;
        }

        float LocalHeight(float x, float z)
        {
            if (_cx == null) BuildFeatures();
            float r = Mathf.Sqrt(x * x + z * z);
            float mask = Smooth01((r - flatRadius) / flatBlend);
            if (mask <= 0f) return 0f;

            float h = Noise(x, z);
            for (int i = 0; i < _cx.Length; i++)
            {
                float R2 = _cr[i] * 2f;
                float dx = x - _cx[i];
                if (dx > R2 || dx < -R2) continue;
                float dz = z - _cz[i];
                if (dz > R2 || dz < -R2) continue;
                float d2 = dx * dx + dz * dz;
                if (d2 >= R2 * R2) continue;
                h += CraterProfile(Mathf.Sqrt(d2) / _cr[i], _cDepth[i], _cRim[i]);
            }
            for (int i = 0; i < _hx.Length; i++)
            {
                float dx = x - _hx[i], dz = z - _hz[i];
                h += _hh[i] * Mathf.Exp(-(dx * dx + dz * dz) * _hInvW2[i]);
            }
            h -= edgeDrop * Smooth01((r - edgeStart) / Mathf.Max(0.5f, radius - edgeStart));
            return h * mask;
        }

        /// <summary>0 outside craters, up to 1 at the bottom of a bowl; negative = bright fresh ejecta.</summary>
        float CraterShade(float x, float z)
        {
            float shade = 0f;
            for (int i = 0; i < _cx.Length; i++)
            {
                float R = _cr[i], ext = R * 2.5f;
                float dx = x - _cx[i];
                if (dx > ext || dx < -ext) continue;
                float dz = z - _cz[i];
                if (dz > ext || dz < -ext) continue;
                float d2 = dx * dx + dz * dz;
                if (d2 >= ext * ext) continue;
                float t = Mathf.Sqrt(d2) / R;
                if (t < 1f) shade += (1f - t * t) * (1f - 0.6f * _cFresh[i]);
                else
                {
                    // young craters: bright streaky ejecta blanket around the rim
                    float ang = Mathf.Atan2(dz, dx);
                    float rays = 0.5f + 0.5f * Mathf.Sin(ang * (7f + i % 5) + i);
                    shade -= _cFresh[i] * (1f - (t - 1f) / 1.5f) * (0.35f + 0.65f * rays * rays);
                }
            }
            return shade;
        }

        // ------------------------------------------------------------------ build

        void BuildFeatures()
        {
            var rng = new System.Random(seed);
            float Rnd() => (float)rng.NextDouble();
            _noiseOffset = new Vector2(Rnd() * 150f, Rnd() * 150f);
            _mariaOffset = new Vector2(Rnd() * 150f, Rnd() * 150f);

            int n = Mathf.Max(0, craterCount);
            _cx = new float[n]; _cz = new float[n]; _cr = new float[n];
            _cDepth = new float[n]; _cRim = new float[n]; _cFresh = new float[n];
            for (int i = 0; i < n; i++)
            {
                float u = Rnd();
                float R = Mathf.Lerp(craterRadius.x, craterRadius.y, u * u * u); // power law: few big ones
                float ang = Rnd() < upstageBias
                    ? Mathf.PI * 0.5f + (Rnd() - 0.5f) * Mathf.PI * 1.1f       // around +Z
                    : Rnd() * Mathf.PI * 2f;
                float minD = flatRadius + R * 0.3f, maxD = Mathf.Max(minD + 0.5f, radius - R * 0.5f);
                float d = Mathf.Lerp(minD, maxD, Mathf.Sqrt(Rnd()));
                _cx[i] = Mathf.Cos(ang) * d;
                _cz[i] = Mathf.Sin(ang) * d;
                _cr[i] = R;
                _cDepth[i] = R * Mathf.Lerp(craterDepth.x, craterDepth.y, Rnd());
                _cRim[i] = R * rimHeight * Mathf.Lerp(0.6f, 1.3f, Rnd());
                _cFresh[i] = Rnd() < 0.15f ? Mathf.Lerp(0.5f, 1f, Rnd()) : 0f;
            }

            int m = Mathf.Max(0, hillCount);
            _hx = new float[m]; _hz = new float[m]; _hh = new float[m]; _hInvW2 = new float[m];
            for (int i = 0; i < m; i++)
            {
                // spread along the upstage horizon (+Z +/- 80 deg), jittered
                float k = m > 1 ? i / (float)(m - 1) : 0.5f;
                float ang = Mathf.PI * 0.5f + (k - 0.5f) * Mathf.Deg2Rad * 160f + (Rnd() - 0.5f) * 0.3f;
                float d = Mathf.Min(Mathf.Lerp(hillDistance.x, hillDistance.y, Rnd()), radius - 2f);
                _hx[i] = Mathf.Cos(ang) * d;
                _hz[i] = Mathf.Sin(ang) * d;
                _hh[i] = Mathf.Lerp(hillHeight.x, hillHeight.y, Rnd());
                float w = Mathf.Lerp(hillWidth.x, hillWidth.y, Rnd());
                _hInvW2[i] = 1f / (w * w);
            }
        }

        void Build()
        {
            _dirty = false;
            BuildFeatures();
            BuildMesh();
            if (generateAlbedo) BuildAlbedo();
            else { Release(_albedo); _albedo = null; }
            ApplyTexture();
        }

        void BuildMesh()
        {
            int n = Mathf.Clamp(resolution, 8, 400);
            int vn = n + 1;
            float size = radius * 2f, step = size / n;
            var verts = new Vector3[vn * vn];
            var uvs = new Vector2[vn * vn];
            for (int j = 0; j < vn; j++)
                for (int i = 0; i < vn; i++)
                {
                    float x = -radius + i * step, z = -radius + j * step;
                    int k = j * vn + i;
                    verts[k] = new Vector3(x, LocalHeight(x, z), z);
                    uvs[k] = new Vector2(i / (float)n, j / (float)n);
                }

            // keep only the cells inside the disc
            var tris = new System.Collections.Generic.List<int>(n * n * 6);
            float limit = radius + step * 0.5f;
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float cx = -radius + (i + 0.5f) * step, cz = -radius + (j + 0.5f) * step;
                    if (cx * cx + cz * cz > limit * limit) continue;
                    int a = j * vn + i, b = a + 1, c = a + vn, d = c + 1;
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(b); tris.Add(c); tris.Add(d);
                }

            if (!_mesh) _mesh = new Mesh { name = "MoonTerrain", hideFlags = HideFlags.DontSave };
            _mesh.Clear();
            _mesh.indexFormat = verts.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            _mesh.vertices = verts;
            _mesh.uv = uvs;
            _mesh.SetTriangles(tris, 0);
            _mesh.RecalculateNormals();
            _mesh.RecalculateTangents(); // the material's detail normal map needs tangents
            _mesh.RecalculateBounds();
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }

        void BuildAlbedo()
        {
            int res = Mathf.Clamp(albedoResolution, 64, 2048);
            if (!_albedo || _albedo.width != res)
            {
                Release(_albedo);
                _albedo = new Texture2D(res, res, TextureFormat.RGBA32, true, false)
                {
                    name = "T_MoonAlbedo_Runtime",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = 4,
                    hideFlags = HideFlags.HideAndDontSave,
                };
            }
            var px = new Color32[res * res];
            float size = radius * 2f;
            for (int j = 0; j < res; j++)
                for (int i = 0; i < res; i++)
                {
                    float x = -radius + (i + 0.5f) / res * size, z = -radius + (j + 0.5f) / res * size;
                    // fine mottling + large dark maria
                    float v = 0.86f + 0.14f * (Mathf.PerlinNoise(x * 0.45f + _noiseOffset.y, z * 0.45f + _noiseOffset.x) - 0.5f) * 2f;
                    float maria = Smooth01((Mathf.PerlinNoise(x * 0.035f + _mariaOffset.x, z * 0.035f + _mariaOffset.y) - 0.45f) * 4f);
                    v *= 1f - mariaStrength * 0.45f * maria;
                    float r = Mathf.Sqrt(x * x + z * z);
                    float relief = Smooth01((r - flatRadius) / flatBlend);
                    float shade = CraterShade(x, z) * relief;
                    v *= shade >= 0f ? Mathf.Lerp(1f, 0.6f, Mathf.Clamp01(shade)) : 1f + Mathf.Clamp01(-shade) * 0.35f;
                    v = Mathf.Clamp01(v);
                    // neutral grey, a hint warm
                    px[j * res + i] = new Color32((byte)(v * 255f), (byte)(v * 248f), (byte)(v * 240f), 255);
                }
            _albedo.SetPixels32(px);
            _albedo.Apply(true, false);
        }

        void ApplyTexture()
        {
            if (!_renderer) _renderer = GetComponent<MeshRenderer>();
            if (!_renderer) return;
            if (!_albedo) { _renderer.SetPropertyBlock(null); return; }
            _mpb ??= new MaterialPropertyBlock();
            _renderer.GetPropertyBlock(_mpb);
            _mpb.SetTexture(IdBaseColorMap, _albedo);
            _renderer.SetPropertyBlock(_mpb);
        }
    }
}
