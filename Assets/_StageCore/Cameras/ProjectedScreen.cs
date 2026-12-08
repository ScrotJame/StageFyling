// Virtual LED Stage pre-vis: a screen surface (curved or flat LED wall) that shows a
// layer render texture projected from that layer's camera (the audience sweet spot).
// Each fragment looks up the texel the source camera saw through it, so any screen shape
// (curved, tilted) lines up exactly with the 3D world when viewed from the sweet spot, and
// shows the real parallax error when viewed from elsewhere (side wing, balcony).
// Optionally builds a curved / flat panel mesh. Zero-alloc per frame (MaterialPropertyBlock).
using UnityEngine;

namespace StageFlying.Cameras
{
    [ExecuteAlways, RequireComponent(typeof(MeshFilter), typeof(MeshRenderer)), DefaultExecutionOrder(110)]
    public sealed class ProjectedScreen : MonoBehaviour
    {
        [SerializeField] Camera sourceCamera;
        [Tooltip("Defaults to the source camera's target texture.")]
        [SerializeField] Texture sourceTexture;

        [Header("Panel mesh (local space, panel faces -Z toward the audience)")]
        [SerializeField] bool buildMesh = true;
        [SerializeField] float width = 20f;
        [SerializeField] float height = 11.25f;
        [Tooltip("How far the panel edges bend toward the audience (m); 0 = flat.")]
        [SerializeField] float curveDepth = 0f;
        [SerializeField, Range(1, 128)] int segments = 48;

        static readonly int IdTex = Shader.PropertyToID("_MainTex");
        static readonly int IdVP = Shader.PropertyToID("_SourceVP");
        static readonly int IdCamPos = Shader.PropertyToID("_SourceCamPos");

        MaterialPropertyBlock _mpb;
        MeshRenderer _renderer;
        Mesh _mesh;
        int _builtHash;

        public Camera SourceCamera { get => sourceCamera; set => sourceCamera = value; }

        void OnEnable()
        {
            _renderer = GetComponent<MeshRenderer>();
            _mpb ??= new MaterialPropertyBlock();
            _builtHash = 0;
        }

        void OnDisable()
        {
            if (_mesh) { if (Application.isPlaying) Destroy(_mesh); else DestroyImmediate(_mesh); }
            _mesh = null;
        }

        void OnValidate() => _builtHash = 0;

        int Hash() => (buildMesh ? 1 : 0) ^ width.GetHashCode() * 17 ^ height.GetHashCode() * 31 ^ curveDepth.GetHashCode() * 7 ^ segments * 131;

        void BuildMesh()
        {
            _builtHash = Hash();
            if (!buildMesh) return;
            int cols = curveDepth == 0f ? 1 : segments;
            var v = new Vector3[(cols + 1) * 2];
            var n = new Vector3[v.Length];
            var uv = new Vector2[v.Length];
            var tri = new int[cols * 6];

            // Circular arc through the panel centre (z = 0) and the two edges (z = -curveDepth).
            float half = width * 0.5f;
            float r = curveDepth != 0f ? (half * half + curveDepth * curveDepth) / (2f * Mathf.Abs(curveDepth)) : 0f;
            float arc = curveDepth != 0f ? Mathf.Asin(Mathf.Clamp(half / r, -1f, 1f)) : 0f;
            for (int i = 0; i <= cols; i++)
            {
                float s = (float)i / cols;
                Vector3 p, normal;
                if (curveDepth == 0f) { p = new Vector3(Mathf.Lerp(-half, half, s), 0f, 0f); normal = Vector3.back; }
                else
                {
                    float a = Mathf.Lerp(-arc, arc, s);
                    float sign = Mathf.Sign(curveDepth);
                    p = new Vector3(Mathf.Sin(a) * r, 0f, sign * (r * Mathf.Cos(a) - r));
                    normal = new Vector3(-Mathf.Sin(a) * sign, 0f, -Mathf.Cos(a));
                }
                v[i * 2] = p; v[i * 2 + 1] = p + Vector3.up * height;
                n[i * 2] = n[i * 2 + 1] = normal;
                uv[i * 2] = new Vector2(s, 0f); uv[i * 2 + 1] = new Vector2(s, 1f);
            }
            for (int i = 0; i < cols; i++)
            {
                int b = i * 2, k = i * 6;
                tri[k] = b; tri[k + 1] = b + 1; tri[k + 2] = b + 3;
                tri[k + 3] = b; tri[k + 4] = b + 3; tri[k + 5] = b + 2;
            }
            if (!_mesh) _mesh = new Mesh { name = name + "_Panel", hideFlags = HideFlags.DontSave };
            _mesh.Clear();
            _mesh.vertices = v; _mesh.normals = n; _mesh.uv = uv; _mesh.triangles = tri;
            _mesh.RecalculateBounds();
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }

        void LateUpdate()
        {
            if (_builtHash != Hash() || (buildMesh && !_mesh)) BuildMesh();
            if (!sourceCamera || !_renderer) return;
            Texture tex = sourceTexture ? sourceTexture : sourceCamera.targetTexture;
            if (!tex) return;

            // Plain (non-GPU) VP: NDC y up, z in [-1, 1]; the shader only uses x/y/w.
            Matrix4x4 vp = sourceCamera.projectionMatrix * sourceCamera.worldToCameraMatrix;
            _renderer.GetPropertyBlock(_mpb);
            _mpb.SetTexture(IdTex, tex);
            _mpb.SetMatrix(IdVP, vp);
            _mpb.SetVector(IdCamPos, sourceCamera.transform.position);
            _renderer.SetPropertyBlock(_mpb);
        }
    }
}
