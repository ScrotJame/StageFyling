// GPU fish school: FishBoids.compute simulates, SH_FishVertexSwim draws all fish in a
// single instanced call (Graphics.RenderMeshPrimitives). Zero per-frame allocation.
using UnityEngine;
using UnityEngine.Rendering;

namespace StageFlying.VFX
{
    public sealed class FishBoids : MonoBehaviour
    {
        const int Threads = 256;

        [SerializeField] ComputeShader compute;
        [SerializeField] Material material;

        [Header("School")]
        [SerializeField, Range(64, 1024)] int count = 500;
        [SerializeField] float fishLength = 0.3f;
        [Tooltip("Swim volume, local to this transform. Kept behind the flight plane (z = 0) so the whole school is on the LED wall.")]
        [SerializeField] Vector3 boundsCenter = new Vector3(0f, 4f, 4.2f);
        [SerializeField] Vector3 boundsExtents = new Vector3(9f, 3.2f, 3.2f);

        [Header("Boids")]
        [SerializeField] float neighborRadius = 1.2f;
        [SerializeField] float separationRadius = 0.45f;
        [SerializeField] float separationWeight = 1.6f;
        [SerializeField] float alignmentWeight = 1.0f;
        [SerializeField] float cohesionWeight = 0.7f;
        [SerializeField] float boundsWeight = 1.0f;
        [SerializeField] float wanderWeight = 0.4f;
        [SerializeField] float minSpeed = 0.8f;
        [SerializeField] float maxSpeed = 2.2f;
        [SerializeField] float maxSteer = 4f;
        [SerializeField] float swimFrequency = 2.5f;

        [Header("Performer avoidance")]
        [Tooltip("Audience sweet spot (Cam_LED). Set: fish react to the performer's silhouette as seen from here. Empty: plain 3D distance.")]
        [SerializeField] Transform viewer;
        [Tooltip("Radius (m) at the performer's depth. The cleared core is about half of it (k^2 falloff); 2.2 m clears roughly a lying body.")]
        [SerializeField] float repelRadius = 2.2f;
        [SerializeField] float repelSpeedRadius = 0.6f;
        [SerializeField] float repelWeight = 7f;

        [Header("Hand gestures (/stage/performer/gesture)")]
        [Tooltip("Fist: ring radius (m) around the performer, measured at the performer's depth (scaled along the sight line).")]
        [SerializeField] float gatherRadius = 1.5f;
        [Tooltip("Fist: ring thickness as a fraction of the radius (+-).")]
        [SerializeField, Range(0f, 0.9f)] float gatherThickness = 0.5f;
        [Tooltip("Fist: fish mill along the ring (both ways) at this speed, m/s at the performer's depth.")]
        [SerializeField] float gatherMillSpeed = 0.7f;
        [Tooltip("V sign: orbit radius (m) at the performer's depth.")]
        [SerializeField] float orbitRadius = 1.9f;
        [SerializeField, Range(0f, 0.9f)] float orbitThickness = 0.25f;
        [Tooltip("V sign: speed along the orbit (m/s) at the orbit radius and the performer's depth.")]
        [SerializeField] float orbitSpeed = 3f;
        [Tooltip("How hard fish steer to their ring (1/s).")]
        [SerializeField] float gestureWeight = 3f;
        [Tooltip("Top speed (m/s) while a gesture runs, so the school keeps up with a moving performer.")]
        [SerializeField] float gestureMaxSpeed = 6f;
        [Tooltip("World z the school gathers at (behind the flight plane; nearer = bigger, less haze).")]
        [SerializeField] float gestureDepth = 2.6f;
        [SerializeField] float gestureDepthPull = 0.6f;
        [Tooltip("Seconds to blend in / out of a gesture.")]
        [SerializeField] float gestureBlendTime = 0.5f;

        [Header("Show")]
        [Tooltip("0 = hidden (not drawn), 1 = full size. Driven by ShowSceneState from the show Timeline; fish grow in / shrink out.")]
        [SerializeField, Range(0f, 1f)] float presence = 1f;

        GraphicsBuffer _a, _b;
        Mesh _mesh;
        MaterialPropertyBlock _mpb;
        int _kInit, _kSim, _allocated;
        float _gather, _orbit; // smoothed gesture blends 0..1

        static readonly int IdFishIn = Shader.PropertyToID("_FishIn");
        static readonly int IdFishOut = Shader.PropertyToID("_FishOut");
        static readonly int IdFishBuffer = Shader.PropertyToID("_FishBuffer");
        static readonly int IdFishLength = Shader.PropertyToID("_FishLength");
        static readonly int IdPresence = Shader.PropertyToID("_Presence");

        public int Count { get => count; set => count = Mathf.Clamp(value, 64, 1024); }
        public float RepelRadius { get => repelRadius; set => repelRadius = Mathf.Max(0f, value); }
        public float Presence { get => presence; set => presence = Mathf.Clamp01(value); }
        /// <summary>Smoothed gesture blends (0..1), for HUDs.</summary>
        public float GatherAmount => _gather;
        public float OrbitAmount => _orbit;

        void OnEnable()
        {
            if (!compute || !material) { enabled = false; Debug.LogWarning("[StageFlying] FishBoids missing compute/material", this); return; }
            _kInit = compute.FindKernel("Init");
            _kSim = compute.FindKernel("Simulate");
            _mesh = ProceduralMeshes.Fish(fishLength);
            _mpb = new MaterialPropertyBlock();
            Allocate();
        }

        void OnDisable()
        {
            _a?.Release(); _b?.Release();
            _a = _b = null;
            if (_mesh) Destroy(_mesh);
        }

        void Allocate()
        {
            _a?.Release(); _b?.Release();
            _a = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1024, 32);
            _b = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1024, 32);
            _allocated = count;
            SetParams(0f);
            compute.SetInt("_Count", 1024); // init every slot so raising Count later is seamless
            compute.SetBuffer(_kInit, IdFishOut, _a);
            compute.Dispatch(_kInit, 1024 / Threads, 1, 1);
            compute.SetBuffer(_kInit, IdFishOut, _b);
            compute.Dispatch(_kInit, 1024 / Threads, 1, 1);
        }

        void SetParams(float dt)
        {
            Vector3 c = transform.TransformPoint(boundsCenter);
            compute.SetInt("_Count", count);
            compute.SetFloat("_DeltaTime", dt);
            compute.SetFloat("_Time", Time.time);
            compute.SetVector("_BoundsCenter", c);
            compute.SetVector("_BoundsExtents", boundsExtents);
            compute.SetFloat("_NeighborRadius", neighborRadius);
            compute.SetFloat("_SeparationRadius", separationRadius);
            compute.SetFloat("_SeparationWeight", separationWeight);
            compute.SetFloat("_AlignmentWeight", alignmentWeight);
            compute.SetFloat("_CohesionWeight", cohesionWeight);
            compute.SetFloat("_BoundsWeight", boundsWeight);
            compute.SetFloat("_WanderWeight", wanderWeight);
            compute.SetFloat("_MinSpeed", minSpeed);
            compute.SetFloat("_MaxSpeed", maxSpeed);
            compute.SetFloat("_MaxSteer", maxSteer);
            compute.SetFloat("_SwimFrequency", swimFrequency);
            Vector3 p = PerformerState.Position, v = PerformerState.Velocity;
            compute.SetVector("_PerformerPos", new Vector4(p.x, p.y, p.z, PerformerState.Valid ? 1f : 0f));
            compute.SetVector("_PerformerVel", new Vector4(v.x, v.y, v.z, PerformerState.Speed));
            Vector3 eye = viewer ? viewer.position : Vector3.zero;
            compute.SetVector("_ViewerPos", new Vector4(eye.x, eye.y, eye.z, viewer ? 1f : 0f));
            compute.SetFloat("_RepelRadius", repelRadius);
            compute.SetFloat("_RepelSpeedRadius", repelSpeedRadius);
            compute.SetFloat("_RepelWeight", repelWeight);
            compute.SetFloat("_GatherAmount", _gather);
            compute.SetFloat("_OrbitAmount", _orbit);
            compute.SetVector("_GatherRing", new Vector4(gatherRadius, gatherThickness, gatherMillSpeed, 0f));
            compute.SetVector("_OrbitRing", new Vector4(orbitRadius, orbitThickness, orbitSpeed, 0f));
            compute.SetVector("_GestureParams", new Vector4(gestureWeight, gestureMaxSpeed, gestureDepth, gestureDepthPull));
        }

        void UpdateGesture(float dt)
        {
            var g = PerformerState.Valid ? PerformerState.Gesture : PerformerGesture.Free;
            float step = dt / Mathf.Max(gestureBlendTime, 1e-3f);
            _gather = Mathf.MoveTowards(_gather, g == PerformerGesture.Gather ? 1f : 0f, step);
            _orbit = Mathf.MoveTowards(_orbit, g == PerformerGesture.Orbit ? 1f : 0f, step);
        }

        void Update()
        {
            count = Mathf.Clamp(count, 64, 1024);
            float dt = Mathf.Min(Time.deltaTime, 1f / 20f); // avoid explosions after a hitch
            UpdateGesture(Time.deltaTime);
            SetParams(dt);
            compute.SetBuffer(_kSim, IdFishIn, _a);
            compute.SetBuffer(_kSim, IdFishOut, _b);
            compute.Dispatch(_kSim, Mathf.CeilToInt(count / (float)Threads), 1, 1);
            (_a, _b) = (_b, _a);

            if (presence <= 0.001f) return; // keep simulating (the school is ready when it reappears), skip the draw
            _mpb.SetBuffer(IdFishBuffer, _a);
            _mpb.SetFloat(IdFishLength, fishLength);
            _mpb.SetFloat(IdPresence, presence);
            var rp = new RenderParams(material)
            {
                worldBounds = new Bounds(transform.TransformPoint(boundsCenter), boundsExtents * 2f + Vector3.one * 4f),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                matProps = _mpb,
                layer = gameObject.layer,
            };
            Graphics.RenderMeshPrimitives(rp, _mesh, 0, count);
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.3f, 1f, 0.6f, 0.5f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(boundsCenter, boundsExtents * 2f);
        }
    }
}
