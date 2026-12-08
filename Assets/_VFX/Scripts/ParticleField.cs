// GPU particle field (ParticleField.compute + SH_ParticleAdditive).
//   Bubbles mode: ambient rising bubbles + trail/wake that follows performer speed.
//   CableDust mode: shimmering motes in a thin column along the CableRig.
using UnityEngine;
using UnityEngine.Rendering;

namespace StageFlying.VFX
{
    public sealed class ParticleField : MonoBehaviour
    {
        public enum Mode { Bubbles = 0, CableDust = 1 }
        const int Threads = 256;

        [SerializeField] ComputeShader compute;
        [SerializeField] Material material;
        [SerializeField] Mode mode = Mode.Bubbles;
        [SerializeField, Range(256, 16384)] int count = 6000;

        [Header("Volume (local)")]
        [Tooltip("Kept behind the flight plane (z = 0) so every bubble is on the LED wall.")]
        [SerializeField] Vector3 boundsCenter = new Vector3(0f, 4f, 4.5f);
        [SerializeField] Vector3 boundsExtents = new Vector3(11f, 4.5f, 3.8f);

        [Header("Motion")]
        [SerializeField] float rise = 0.35f;
        [SerializeField] float turbulence = 0.6f;
        [SerializeField] float drag = 0.8f;
        [SerializeField] Vector2 life = new Vector2(4f, 9f);
        [SerializeField] Vector2 size = new Vector2(0.012f, 0.05f);

        [Header("Performer interaction")]
        [Tooltip("Audience sweet spot (Cam_LED). Set: trail / wake follow the performer's silhouette as seen from here. Empty: plain 3D distance.")]
        [SerializeField] Transform viewer;
        [Tooltip("Trail bubbles spawn on the sight line between these depths, measured from the front of the volume (m).")]
        [SerializeField] Vector2 trailDepth = new Vector2(0.4f, 2.5f);
        [SerializeField, Range(0f, 1f)] float trailFraction = 0.35f;
        [SerializeField] float trailSpeedRef = 3f;
        [SerializeField] float trailRadius = 0.35f;
        [SerializeField] float wakeRadius = 1.4f;
        [SerializeField] float wakeStrength = 3f;

        [Header("Cable dust")]
        [SerializeField] CableRig cable;
        [SerializeField] float cableRadius = 0.18f;
        [Tooltip("World z of the plane the real cable is projected onto (from the viewer), so the motes sit right behind it on the LED wall.")]
        [SerializeField] float cableDustDepth = 1.0f;

        [Header("Show")]
        [Tooltip("Alpha multiplier; 0 = not drawn. Driven by ShowSceneState from the show Timeline.")]
        [SerializeField, Range(0f, 1f)] float presence = 1f;

        GraphicsBuffer _buffer;
        MaterialPropertyBlock _mpb;
        int _kInit, _kSim, _capacity;
        uint _frame;
        float _plungeBurst;

        static readonly int IdParticles = Shader.PropertyToID("_Particles");
        static readonly int IdPresence = Shader.PropertyToID("_Presence");

        public int Count { get => count; set => count = Mathf.Clamp(value, 256, _capacity > 0 ? _capacity : 16384); }
        /// <summary>Particles allocated in OnEnable; Count can go up to this without a reallocation.</summary>
        public int Capacity => _capacity;
        public float Presence { get => presence; set => presence = Mathf.Clamp01(value); }
        /// <summary>High-speed ocean plunge cavitation burst (0..1), driven by OceanPlungeController.</summary>
        public float PlungeBurst { get => _plungeBurst; set => _plungeBurst = Mathf.Clamp01(value); }

        void OnEnable()
        {
            if (!compute || !material) { enabled = false; Debug.LogWarning("[StageFlying] ParticleField missing compute/material", this); return; }
            _kInit = compute.FindKernel("Init");
            _kSim = compute.FindKernel("Simulate");
            _mpb = new MaterialPropertyBlock();
            _capacity = Mathf.CeilToInt(Mathf.Max(count, 8192) / (float)Threads) * Threads;
            _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _capacity, 48);
            SetParams(0f);
            compute.SetInt("_Count", _capacity);
            compute.SetBuffer(_kInit, IdParticles, _buffer);
            compute.Dispatch(_kInit, _capacity / Threads, 1, 1);
        }

        void OnDisable()
        {
            _buffer?.Release();
            _buffer = null;
        }

        void SetParams(float dt)
        {
            compute.SetInt("_Count", count);
            compute.SetInt("_Mode", (int)mode);
            compute.SetInt("_Frame", (int)_frame);
            compute.SetFloat("_DeltaTime", dt);
            compute.SetFloat("_Time", Time.time);
            compute.SetVector("_BoundsCenter", transform.TransformPoint(boundsCenter));
            compute.SetVector("_BoundsExtents", boundsExtents);
            compute.SetFloat("_Rise", rise);
            compute.SetFloat("_Turbulence", turbulence);
            compute.SetFloat("_Drag", drag);
            compute.SetVector("_Life", life);
            compute.SetVector("_Size", size);
            compute.SetFloat("_TrailFraction", trailFraction);
            compute.SetFloat("_TrailSpeedRef", trailSpeedRef);
            compute.SetFloat("_TrailRadius", trailRadius);
            compute.SetFloat("_WakeRadius", wakeRadius);
            compute.SetFloat("_WakeStrength", wakeStrength);
            compute.SetFloat("_PlungeBurst", _plungeBurst);
            Vector3 center = transform.TransformPoint(boundsCenter);
            float front = center.z - boundsExtents.z;
            compute.SetVector("_TrailDepth", new Vector2(front + trailDepth.x, front + trailDepth.y));

            Vector3 a = cable ? cable.Top : transform.position + Vector3.up * 8f;
            Vector3 b = cable ? cable.Bottom : transform.position;
            float radius = cableRadius;
            if (viewer)
            {
                // The real cable hangs at the performer's depth; put its dust on the sight line
                // behind it so the motes overlap the cable from the sweet spot.
                Vector3 eye = viewer.position;
                a = ProjectToDepth(eye, a, cableDustDepth, out float sa);
                b = ProjectToDepth(eye, b, cableDustDepth, out float sb);
                radius *= 0.5f * (sa + sb);
            }
            compute.SetVector("_CableA", a);
            compute.SetVector("_CableB", b);
            compute.SetFloat("_CableRadius", radius);
            Vector3 p = PerformerState.Position, v = PerformerState.Velocity;
            compute.SetVector("_PerformerPos", new Vector4(p.x, p.y, p.z, PerformerState.Valid ? 1f : 0f));
            compute.SetVector("_PerformerVel", new Vector4(v.x, v.y, v.z, PerformerState.Speed));
            Vector3 e = viewer ? viewer.position : Vector3.zero;
            compute.SetVector("_ViewerPos", new Vector4(e.x, e.y, e.z, viewer ? 1f : 0f));
        }

        /// <summary>Point where the line eye -> p crosses world z = depth (p itself if it is already behind or the line is flat).</summary>
        static Vector3 ProjectToDepth(Vector3 eye, Vector3 p, float depth, out float scale)
        {
            scale = 1f;
            float dz = p.z - eye.z;
            if (dz < 1e-2f || p.z >= depth) return p;
            scale = (depth - eye.z) / dz;
            return eye + (p - eye) * scale;
        }

        void Update()
        {
            count = Mathf.Clamp(count, 256, _capacity);
            _frame++;
            SetParams(Mathf.Min(Time.deltaTime, 1f / 20f));
            compute.SetBuffer(_kSim, IdParticles, _buffer);
            compute.Dispatch(_kSim, Mathf.CeilToInt(count / (float)Threads), 1, 1);

            if (presence <= 0.001f) return; // keep simulating, skip the draw
            _mpb.SetBuffer(IdParticles, _buffer);
            _mpb.SetFloat(IdPresence, presence);
            var rp = new RenderParams(material)
            {
                worldBounds = new Bounds(transform.TransformPoint(boundsCenter), boundsExtents * 2f + Vector3.one * 6f),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                matProps = _mpb,
                layer = gameObject.layer,
            };
            Graphics.RenderPrimitives(rp, MeshTopology.Triangles, 6, count);
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.4f, 0.8f, 1f, 0.4f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(boundsCenter, boundsExtents * 2f);
        }
    }
}
