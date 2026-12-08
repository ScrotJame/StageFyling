// Builds N fake light shafts as ONE combined mesh (one draw call) and sways them slowly.
using System.Collections.Generic;
using UnityEngine;

namespace StageFlying.VFX
{
    [ExecuteAlways, RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class GodRayCones : MonoBehaviour
    {
        [SerializeField, Range(1, 16)] int shafts = 7;
        [SerializeField] Vector2 spread = new Vector2(10f, 6f);   // XZ area the shafts start in
        [SerializeField] Vector2 length = new Vector2(7f, 11f);
        [SerializeField] Vector2 topRadius = new Vector2(0.15f, 0.4f);
        [SerializeField] Vector2 bottomRadius = new Vector2(0.8f, 1.8f);
        [SerializeField] Vector3 lean = new Vector3(18f, 0f, 8f);  // matches key light direction
        [SerializeField] int seed = 12345;
        [SerializeField] float swayDegrees = 2.5f;
        [SerializeField] float swaySpeed = 0.15f;

        Mesh _mesh;
        Quaternion _baseRotation;
        int _builtHash;

        void OnEnable()
        {
            _baseRotation = transform.localRotation;
            Build();
        }

        void OnDisable()
        {
            if (_mesh) { if (Application.isPlaying) Destroy(_mesh); else DestroyImmediate(_mesh); }
        }

        void OnValidate() => _builtHash = 0;

        int Hash() => shafts ^ seed * 31 ^ spread.GetHashCode() ^ length.GetHashCode() ^ topRadius.GetHashCode() ^ bottomRadius.GetHashCode() ^ lean.GetHashCode();

        void Build()
        {
            var rng = new System.Random(seed);
            float R(Vector2 r) => Mathf.Lerp(r.x, r.y, (float)rng.NextDouble());
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            for (int i = 0; i < shafts; i++)
            {
                var pos = new Vector3(((float)rng.NextDouble() - 0.5f) * spread.x, 0f, ((float)rng.NextDouble() - 0.5f) * spread.y);
                var rot = Quaternion.Euler(lean.x + R(new Vector2(-4f, 4f)), R(new Vector2(-10f, 10f)), lean.z + R(new Vector2(-4f, 4f)));
                ProceduralMeshes.AppendCone(v, n, uv, t, Matrix4x4.TRS(pos, rot, Vector3.one), R(topRadius), R(bottomRadius), R(length), 14);
            }
            if (!_mesh) _mesh = new Mesh { name = "GodRayCones", hideFlags = HideFlags.DontSave };
            _mesh.Clear();
            _mesh.SetVertices(v); _mesh.SetNormals(n); _mesh.SetUVs(0, uv); _mesh.SetTriangles(t, 0);
            _mesh.RecalculateBounds();
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            _builtHash = Hash();
        }

        void Update()
        {
            if (_builtHash != Hash() || !_mesh) Build();
            if (!Application.isPlaying) return;
            float s = Time.time * swaySpeed;
            transform.localRotation = _baseRotation * Quaternion.Euler(Mathf.Sin(s) * swayDegrees, 0f, Mathf.Sin(s * 0.7f + 1f) * swayDegrees);
        }
    }
}
