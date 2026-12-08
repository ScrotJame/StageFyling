// GPU fish school: FishBoids.compute simulates, SH_FishVertexSwim draws all fish in a
// single instanced call (Graphics.RenderMeshPrimitives). Zero per-frame allocation.
// Hand gestures arrive by name (GestureBus); "Gesture bindings" picks which name does what:
// a FishBehaviour preset asset (Ring / Flow, see FishBehaviour.cs) or one of the built-in
// actions, which are presets made from the Gather / Orbit / Swim settings below.
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace StageFlying.VFX
{
    public sealed class FishBoids : MonoBehaviour
    {
        const int Threads = 256;

        /// <summary>Built-in behaviours (made from the Inspector settings below). Any action runs while a POSE is held,
        /// or for its duration after an EVENT.</summary>
        public enum FishAction { None, Gather, Orbit, Swim }

        [Serializable]
        public struct GestureBinding
        {
            [Tooltip("Pose or event name from the tracker's gestures.yaml (case does not matter).")]
            public string gesture;
            [Tooltip("Built-in behaviour, used when Behaviour is empty.")]
            public FishAction action;
            [Tooltip("Preset asset (Create > StageFlying > Fish Behaviour). When set it replaces Action.")]
            public FishBehaviour behaviour;
            public GestureBinding(string gesture, FishAction action) { this.gesture = gesture; this.action = action; behaviour = null; }
        }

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

        [Header("Gesture bindings (names from the tracker's gestures.yaml)")]
        [Tooltip("Name -> preset asset (Behaviour) or built-in Action. A pose runs it while held, an event for its duration. " +
                 "Several names may share a behaviour; the first matching row wins.")]
        [SerializeField] GestureBinding[] gestureBindings =
        {
            new GestureBinding("fist", FishAction.Gather),
            new GestureBinding("v", FishAction.Orbit),
            new GestureBinding("swipe2", FishAction.Swim),
        };

        [Header("Built-in Gather / Orbit (Ring presets)")]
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

        [Header("Built-in Swim (Flow preset along the event direction, e.g. a swipe)")]
        [Tooltip("Speed (m/s) the school swims at along the swipe direction.")]
        [SerializeField] float swimSpeed = 3.5f;
        [Tooltip("How hard fish steer to the swipe direction (1/s).")]
        [SerializeField] float swimWeight = 3f;
        [Tooltip("Seconds the school keeps swimming that way after a swipe, before going back to free boids.")]
        [SerializeField] float swimDuration = 4f;
        [Tooltip("Seconds to blend in (fast) a swipe; blending out takes twice as long.")]
        [SerializeField] float swimBlendTime = 0.25f;
        [Tooltip("Fish stop pushing on when this far (fraction of the box half-size) along the swipe, so the school " +
                 "arrives at the edge and mills there instead of piling against it.")]
        [SerializeField, Range(0.3f, 1f)] float swimEdge = 0.8f;

        [Header("Autonomous swimmer slipstream (no hand tracker needed)")]
        [SerializeField, Tooltip("Ignore hand-tracker poses and swipe events while the performer is swimming autonomously via MathFlightPilot.")]
        bool ignoreHandGesturesWhenAutonomous = true;
        [SerializeField, Tooltip("When no hand gesture pose is active, let fast swimming automatically guide the school along the swimmer's path.")]
        bool followSwimmerWhenNoGesture = true;
        [SerializeField, Tooltip("Minimum performer speed (m/s) before the school streams along with the swimmer.")]
        float swimFollowSpeedThreshold = 1.1f;

        [Header("Show")]
        [Tooltip("0 = hidden (not drawn), 1 = full size. Driven by ShowSceneState from the show Timeline; fish grow in / shrink out.")]
        [SerializeField, Range(0f, 1f)] float presence = 1f;

        GraphicsBuffer _a, _b;
        Mesh _mesh;
        MaterialPropertyBlock _mpb;
        int _kInit, _kSim, _allocated;
        readonly FishBehaviourMixer _mixer = new FishBehaviourMixer();
        FishBehaviour _builtinGather, _builtinOrbit, _builtinSwim, _builtinPlungeScatter, _builtinFollowSwim; // runtime presets mirroring the Inspector settings

        static readonly int IdFishIn = Shader.PropertyToID("_FishIn");
        static readonly int IdFishOut = Shader.PropertyToID("_FishOut");
        static readonly int IdFishBuffer = Shader.PropertyToID("_FishBuffer");
        static readonly int IdFishLength = Shader.PropertyToID("_FishLength");
        static readonly int IdPresence = Shader.PropertyToID("_Presence");

        public int Count { get => count; set => count = Mathf.Clamp(value, 64, 1024); }
        public float RepelRadius { get => repelRadius; set => repelRadius = Mathf.Max(0f, value); }
        public float Presence { get => presence; set => presence = Mathf.Clamp01(value); }
        public bool FollowSwimmerWhenNoGesture { get => followSwimmerWhenNoGesture; set => followSwimmerWhenNoGesture = value; }
        /// <summary>Blended behaviour amounts (0..1) and the flow direction (world), for HUDs.</summary>
        public float RingAmount => _mixer.RingAmount;
        public float FlowAmount => _mixer.FlowDir.w;
        public Vector3 FlowDirection => _mixer.FlowDir;

        void OnEnable()
        {
            if (!compute || !material) { enabled = false; Debug.LogWarning("[StageFlying] FishBoids missing compute/material", this); return; }
            _kInit = compute.FindKernel("Init");
            _kSim = compute.FindKernel("Simulate");
            _mesh = ProceduralMeshes.Fish(fishLength);
            _mpb = new MaterialPropertyBlock();
            CreateBuiltins();
            _mixer.Clear();
            GestureBus.EventRaised += OnGestureEvent;
            Allocate();
        }

        void OnDisable()
        {
            GestureBus.EventRaised -= OnGestureEvent;
            _mixer.Clear();
            _a?.Release(); _b?.Release();
            _a = _b = null;
            if (_mesh) Destroy(_mesh);
            DestroyBuiltins();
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
            // Blended behaviour presets (a running flow already fades the ring).
            compute.SetFloat("_RingAmount", _mixer.RingAmount);
            compute.SetVector("_Ring", _mixer.Ring);
            compute.SetVector("_RingParams", _mixer.RingParams);
            compute.SetVector("_FlowDir", _mixer.FlowDir);
            compute.SetVector("_FlowParams", _mixer.FlowParams);
            compute.SetVector("_FlowExtra", _mixer.FlowExtra);
        }

        /// <summary>Behaviour bound to a pose / event name (null when unbound or empty).</summary>
        public FishBehaviour BehaviourFor(string gesture)
        {
            if (string.IsNullOrEmpty(gesture) || gestureBindings == null) return null;
            foreach (var b in gestureBindings)
            {
                if (!GestureBus.Same(b.gesture, gesture)) continue;
                if (b.behaviour) return b.behaviour;
                switch (b.action)
                {
                    case FishAction.Gather: return _builtinGather;
                    case FishAction.Orbit: return _builtinOrbit;
                    case FishAction.Swim: return _builtinSwim;
                    default: return null;
                }
            }
            return null;
        }

        void OnGestureEvent(GestureEvent e)
        {
            if (ignoreHandGesturesWhenAutonomous && PerformerState.AutonomousSwim) return;
            _mixer.Trigger(BehaviourFor(e.Name), e.Direction);
        }

        /// <summary>Radial shockwave scatter triggered when the performer plunges into the ocean.</summary>
        public void TriggerPlungeShockwave(float intensity)
        {
            EnsureBuiltins();
            float k = Mathf.Clamp01(intensity);
            _builtinPlungeScatter.flowSpeed = Mathf.Lerp(4.2f, 8.8f, k);
            _builtinPlungeScatter.flowSteer = Mathf.Lerp(3.5f, 7f, k);
            _mixer.Trigger(_builtinPlungeScatter, Vector3.zero);
        }

        public void UpdateGesture(float dt)
        {
            EnsureBuiltins();
            SyncBuiltins();
            bool ignoreHands = ignoreHandGesturesWhenAutonomous && PerformerState.AutonomousSwim;
            var pose = (!ignoreHands && PerformerState.Valid) ? BehaviourFor(GestureBus.Pose) : null;
            if (!pose && followSwimmerWhenNoGesture && presence > 0.2f && PerformerState.Valid
                && (ignoreHands || string.IsNullOrEmpty(GestureBus.Pose)) && PerformerState.Speed >= swimFollowSpeedThreshold)
            {
                pose = _builtinFollowSwim;
            }
            _mixer.Update(pose, dt, transform, PerformerState.Velocity);
        }

        void EnsureBuiltins()
        {
            if (!_builtinGather) CreateBuiltins();
        }

        void CreateBuiltins()
        {
            _builtinGather = MakeBuiltin("Built-in Gather");
            _builtinOrbit = MakeBuiltin("Built-in Orbit");
            _builtinSwim = MakeBuiltin("Built-in Swim");
            _builtinPlungeScatter = MakeBuiltin("Built-in Plunge Scatter");
            _builtinFollowSwim = MakeBuiltin("Built-in Follow Swim");
            SyncBuiltins();
        }

        static FishBehaviour MakeBuiltin(string n)
        {
            var b = ScriptableObject.CreateInstance<FishBehaviour>();
            b.name = n;
            b.hideFlags = HideFlags.HideAndDontSave;
            return b;
        }

        static void SafeDestroy(UnityEngine.Object o)
        {
            if (!o) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }

        void DestroyBuiltins()
        {
            SafeDestroy(_builtinGather);
            SafeDestroy(_builtinOrbit);
            SafeDestroy(_builtinSwim);
            SafeDestroy(_builtinPlungeScatter);
            SafeDestroy(_builtinFollowSwim);
            _builtinGather = _builtinOrbit = _builtinSwim = _builtinPlungeScatter = _builtinFollowSwim = null;
        }

        /// <summary>Copies the Inspector settings into the built-in presets (live tuning).</summary>
        void SyncBuiltins()
        {
            if (!_builtinGather) return;
            SetRing(_builtinGather, gatherRadius, gatherThickness, gatherMillSpeed, 0f);
            SetRing(_builtinOrbit, orbitRadius, orbitThickness, orbitSpeed, 1f);
            var s = _builtinSwim;
            s.movement = FishBehaviour.Movement.Flow;
            s.flowDirection = FishBehaviour.FlowDirection.EventDirection;
            s.flowSpeed = swimSpeed;
            s.flowSteer = swimWeight;
            s.flowEdge = swimEdge;
            s.blendIn = Mathf.Max(swimBlendTime, 1e-3f);
            s.blendOut = 2f * s.blendIn;
            s.duration = swimDuration;

            var ps = _builtinPlungeScatter;
            ps.movement = FishBehaviour.Movement.Flow;
            ps.flowDirection = FishBehaviour.FlowDirection.AwayFromPerformer;
            ps.flowEdge = 0.95f;
            ps.blendIn = 0.06f;
            ps.blendOut = 0.75f;
            ps.duration = 1.15f;

            var fs = _builtinFollowSwim;
            fs.movement = FishBehaviour.Movement.Flow;
            fs.flowDirection = FishBehaviour.FlowDirection.PerformerVelocity;
            fs.flowSpeed = 3.2f;
            fs.flowSteer = 1.8f;
            fs.flowEdge = 0.88f;
            fs.blendIn = 0.45f;
            fs.blendOut = 0.9f;
            fs.duration = 4f;
        }

        void SetRing(FishBehaviour b, float radius, float thickness, float speed, float oneWay)
        {
            b.movement = FishBehaviour.Movement.Ring;
            b.ringRadius = radius;
            b.ringThickness = thickness;
            b.ringSpeed = speed;
            b.ringOneWay = oneWay;
            b.ringDepth = gestureDepth;
            b.ringDepthPull = gestureDepthPull;
            b.ringSteer = gestureWeight;
            b.ringMaxSpeed = gestureMaxSpeed;
            b.blendIn = b.blendOut = Mathf.Max(gestureBlendTime, 1e-3f);
            b.duration = swimDuration; // when bound to an event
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
