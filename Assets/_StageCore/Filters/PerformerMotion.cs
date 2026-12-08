// Turns raw tracker samples into a clean performer pose:
//   OscPerformerReceiver -> StageCoordinateMapper -> One-Euro filter -> velocity
//   -> short velocity extrapolation between samples (30-60 Hz input, 60-144 Hz render)
// Drives this transform (the proxy avatar) and publishes PerformerState + shader globals
// that every VFX system reads. Tracker only: there is no keyboard / manual driving. Before
// the first sample the performer rests upright at the rest position facing the audience;
// when the tracker is lost it holds the last filtered pose until data comes back.
//
// Body attitude (see stage_osc.py): identity = lying horizontal, head (+Z) upstage, back (+Y)
// up; pitch -90 = upright. pose6d trackers (ArUco, mock) send the attitude, used as is.
// Position-only trackers (MediaPipe) derive it from the filtered
// velocity (VelocityFacing): upright while hovering or moving mostly vertically, horizontal
// (head first, pitched along the path) when flying across, blended in between. Everything
// is built and filtered as quaternions, so the upright pose (Euler gimbal lock) is safe.
using UnityEngine;
using UnityEngine.InputSystem;

namespace StageFlying
{
    /// <summary>Read-only snapshot shared with VFX / show-control code (main thread).</summary>
    public static class PerformerState
    {
        public static Vector3 Position;      // world, metres
        public static Vector3 Velocity;      // world, m/s (smoothed)
        public static Quaternion Rotation = Quaternion.identity;
        public static float Pitch;           // degrees, + = diving, -90 = upright (from the body axis)
        public static float Uprightness;     // 0 = body axis horizontal or head down, 1 = upright
        public static float Speed;           // |Velocity|
        public static bool Tracked;          // live tracker data (false = holding / waiting)
        public static bool AutonomousSwim;   // true while MathFlightPilot drives autonomous flight/swimming
        public static bool Valid;            // a PerformerMotion is running
        // Hand gestures (pose / events by name): see GestureBus.

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Position = Velocity = Vector3.zero;
            Rotation = Quaternion.identity;
            Pitch = Uprightness = Speed = 0f;
            Tracked = AutonomousSwim = Valid = false;
        }

        public static readonly int PosId = Shader.PropertyToID("_PerformerPos");
        public static readonly int VelId = Shader.PropertyToID("_PerformerVel");
        public static readonly int FwdId = Shader.PropertyToID("_PerformerFwd");
    }

    [DefaultExecutionOrder(-50)]
    public sealed class PerformerMotion : MonoBehaviour
    {
        public enum Attitude { Auto, Flying, Upright }
        public enum FlightSource { Auto, TrackerOnly, MathPilot }

        [SerializeField] OscPerformerReceiver receiver;
        [SerializeField] StageCoordinateMapper mapper;
        [SerializeField] FlightSource flightSource = FlightSource.MathPilot;
        [SerializeField, Tooltip("Even in Auto mode, ignore OSC tracker while swimming underwater so swimming stays completely autonomous.")]
        bool freeSwimIgnoresOsc = true;
        [SerializeField] MathFlightPilot pilot;
        [Tooltip("Normalised [-1, 1] position shown before the tracker sends its first sample (upright, facing the audience).")]
        [SerializeField] Vector3 restPosition = new Vector3(0f, -0.2f, 0f);

        [Header("One-Euro filter")]
        [SerializeField] OneEuroParams positionFilter = new OneEuroParams { minCutoff = 0.6f, beta = 0.35f, derivativeCutoff = 1.0f };
        [SerializeField] OneEuroParams rotationFilter = new OneEuroParams { minCutoff = 1.0f, beta = 0.5f, derivativeCutoff = 1.0f };

        [Header("Latency compensation")]
        [Tooltip("Extrapolate along the filtered velocity between samples, capped at this many seconds.")]
        [SerializeField, Range(0f, 0.1f)] float maxExtrapolation = 0.035f;

        [Header("Attitude for position-only tracker (pose6d angles are used as sent)")]
        [Tooltip("Auto: upright when hovering or moving mostly vertically, horizontal when flying across. Key T cycles it.")]
        [SerializeField] Attitude attitude = Attitude.Auto;
        [SerializeField] Key attitudeKey = Key.T;
        [Tooltip("Auto: stand upright when (nearly) still. Off: keep the last attitude while still.")]
        [SerializeField] bool uprightWhenHovering = true;
        [Tooltip("Below this speed (m/s) the performer counts as hovering.")]
        [SerializeField] float hoverSpeed = 0.25f;
        [Tooltip("Above this speed (m/s) hovering no longer makes the body upright.")]
        [SerializeField] float flySpeed = 0.9f;
        [Tooltip("|vertical speed| / speed where uprighting starts and is complete (0.65 .. 0.9 = about 40 .. 64 deg off horizontal).")]
        [SerializeField] Vector2 verticalRange = new Vector2(0.65f, 0.9f);
        [Tooltip("Max nose up / down (deg) when flying horizontally along a climbing or sinking path.")]
        [SerializeField, Range(0f, 90f)] float maxFlightPitch = 45f;
        [Tooltip("Max pitch (deg) during a steep head-first plunge or underwater dive.")]
        [SerializeField, Range(45f, 89f)] float maxDivePitch = 82f;
        [Tooltip("Downward speed (m/s) past which the flyer pitches head-first instead of standing upright.")]
        [SerializeField] float diveSpeedThreshold = 1.8f;
        [Tooltip("Subtle body bank/roll (deg) while carving horizontal turns underwater or in flight.")]
        [SerializeField, Range(0f, 45f)] float swimBankAngle = 22f;
        [Tooltip("Time constant (s) of the horizontal <-> upright blend.")]
        [SerializeField] float uprightSmoothing = 0.35f;
        [Tooltip("While upright, turn (deg/s) to face the audience (-Z). 0 = keep the flight heading.")]
        [SerializeField] float faceAudienceSpeed = 60f;

        readonly OneEuroFilterVector3 _posFilter = new OneEuroFilterVector3();
        readonly OneEuroFilterQuaternion _rotFilter = new OneEuroFilterQuaternion();
        int _lastSequence;
        double _lastSampleTime;
        float _headingYaw = 180f; // stage-local flight heading, degrees (0 = upstage, 180 = audience)
        float _upright = 1f;    // 0 = horizontal, 1 = upright (smoothed)
        float _bankRoll;
        Vector3 _prevPublished;
        Vector3 _prevMathWorldPos;
        Vector3 _mathWorldVel;
        bool _hasPrev, _hasMathPrev;

        public bool UsingTracker { get; private set; }
        public bool UsingMathPilot { get; private set; }
        public FlightSource Source { get => flightSource; set => flightSource = value; }
        public MathFlightPilot Pilot => pilot;
        public void CycleSource() => flightSource = (FlightSource)(((int)flightSource + 1) % 3);
        /// <summary>Live Control: position One-Euro min cutoff (Hz) and beta.</summary>
        public float PositionMinCutoff { get => positionFilter.minCutoff; set => positionFilter.minCutoff = Mathf.Max(0.01f, value); }
        public float PositionBeta { get => positionFilter.beta; set => positionFilter.beta = Mathf.Max(0f, value); }
        public OscPerformerReceiver Receiver => receiver;
        /// <summary>True once the tracker has sent a sample (false = still at the rest pose).</summary>
        public bool HasTrackerPose => _posFilter.Initialized;
        /// <summary>Attitude rule for position-only trackers.</summary>
        public Attitude AttitudeMode { get => attitude; set => attitude = value; }

        void Reset()
        {
            receiver = FindFirstObjectByType<OscPerformerReceiver>();
            mapper = FindFirstObjectByType<StageCoordinateMapper>();
            pilot = GetComponent<MathFlightPilot>();
        }

        void OnEnable()
        {
            if (!mapper) mapper = FindFirstObjectByType<StageCoordinateMapper>();
            if (!receiver) receiver = FindFirstObjectByType<OscPerformerReceiver>();
            if (!pilot) pilot = GetComponent<MathFlightPilot>();
            _posFilter.Reset();
            _rotFilter.Reset();
            _hasPrev = false;
            _hasMathPrev = false;
            _bankRoll = 0f;
            _mathWorldVel = Vector3.zero;
            _upright = attitude == Attitude.Flying ? 0f : 1f;
            _headingYaw = 180f;
            _lastSequence = 0;
        }

        void OnDisable() { PerformerState.Valid = false; PerformerState.AutonomousSwim = false; GestureBus.SetPose(""); }

        public static bool ShouldUseMathPilot(FlightSource source, bool trackerLive, bool hasPilot, bool inOcean, bool freeSwimIgnoresOsc)
        {
            if (!hasPilot || source == FlightSource.TrackerOnly) return false;
            if (source == FlightSource.MathPilot) return true;
            return !trackerLive || (freeSwimIgnoresOsc && inOcean);
        }

        void Update()
        {
            if (!mapper) return;
            float dtFrame = Mathf.Max(Time.deltaTime, 1e-4f);
            bool trackerLive = receiver && receiver.isActiveAndEnabled && receiver.IsTracking;
            bool inOcean = StageFlying.VFX.StageEnvironment.CurrentOceanMix > 0.5f;
            bool hasPilot = pilot && pilot.isActiveAndEnabled;
            bool useMath = ShouldUseMathPilot(flightSource, trackerLive, hasPilot, inOcean, freeSwimIgnoresOsc);
            bool useTracker = !useMath && trackerLive;
            UsingTracker = useTracker;
            UsingMathPilot = useMath;
            var kb = Keyboard.current;
            if (kb != null && attitudeKey != Key.None && kb[attitudeKey].wasPressedThisFrame)
                attitude = (Attitude)(((int)attitude + 1) % 3);

            Vector3 renderPos;
            Quaternion renderRot;

            if (useTracker)
            {
                _hasMathPrev = false;
                // Filter once per *new* sample, with the real time between samples.
                if (receiver.TryGetSample(_lastSequence, out var s))
                {
                    float dt = _lastSequence == 0 || !_posFilter.Initialized
                        ? 1f / 60f
                        : Mathf.Clamp((float)(s.time - _lastSampleTime), 1e-3f, 0.25f);
                    _lastSequence = s.sequence;
                    _lastSampleTime = s.time;

                    _posFilter.Filter(mapper.NormalisedToWorld(s.position), dt, positionFilter);
                    if (s.hasRotation)
                        _rotFilter.Filter(mapper.EulerToWorld(s.euler.x, s.euler.y, s.euler.z), dt, rotationFilter);
                    else
                        _rotFilter.Filter(VelocityFacing(_posFilter.Velocity, dt), dt, rotationFilter);
                }
                // Dead-reckon forward from the last filtered sample to "now".
                float ahead = Mathf.Min((float)(OscPerformerReceiver.Now - _lastSampleTime), maxExtrapolation);
                renderPos = _posFilter.Value + _posFilter.Velocity * ahead;
                renderRot = _rotFilter.Value;
            }
            else if (useMath)
            {
                Vector3 norm = pilot.SampleNormalised(dtFrame);
                renderPos = mapper.NormalisedToWorld(norm);
                Vector3 instVel = _hasMathPrev ? (renderPos - _prevMathWorldPos) / dtFrame : Vector3.zero;
                _prevMathWorldPos = renderPos;
                _hasMathPrev = true;
                _mathWorldVel = Vector3.Lerp(_mathWorldVel, instVel, 1f - Mathf.Exp(-dtFrame * 14f));
                Quaternion targetRot = VelocityFacing(_mathWorldVel, dtFrame);
                _rotFilter.Filter(targetRot, dtFrame, rotationFilter);
                renderRot = _rotFilter.Value;
                _lastSequence = 0;
            }
            else
            {
                _hasMathPrev = false;
                if (_posFilter.Initialized)
                {
                    renderPos = _posFilter.Value; // tracker lost: hold the last pose
                    renderRot = _rotFilter.Value;
                }
                else
                {
                    // No sample yet: rest upright at the rest position, chest to the audience (-Z).
                    renderPos = mapper.NormalisedToWorld(restPosition);
                    renderRot = mapper.transform.rotation * Quaternion.Euler(-90f, 180f, 0f);
                }
                _lastSequence = 0; // re-sync dt when the tracker comes back
            }

            transform.SetPositionAndRotation(renderPos, renderRot);
            Publish(renderPos, renderRot, dtFrame, useTracker || useMath, useMath);
            PublishGestures(trackerLive);
        }

        /// <summary>Tracker pose / events (by name) -> GestureBus, event directions converted to world.</summary>
        void PublishGestures(bool trackerLive)
        {
            bool rx = receiver && receiver.isActiveAndEnabled;
            GestureBus.SetPose(trackerLive && rx ? receiver.Pose : "");
            if (!rx) return;
            while (receiver.TryDequeueEvent(out string name, out Vector3 d))
            {
                // Same axis flips (axisGain sign) and stage rotation as positions, but no per-axis scale,
                // so a diagonal swipe stays diagonal.
                Vector3 w = Vector3.zero;
                if (d.sqrMagnitude > 1e-8f)
                {
                    Vector3 g = mapper.axisGain;
                    var flip = new Vector3(g.x < 0f ? -1f : 1f, g.y < 0f ? -1f : 1f, g.z < 0f ? -1f : 1f);
                    w = mapper.transform.TransformDirection(Vector3.Scale(d, flip));
                    w = w.sqrMagnitude > 1e-8f ? w.normalized : Vector3.zero;
                }
                GestureBus.Raise(new GestureEvent(name, w, OscPerformerReceiver.Now));
            }
        }

        /// <summary>
        /// Body attitude from the velocity (world, m/s) for trackers without orientation.
        /// Mirrored by AutoAttitude in mock_performer_sender.py: keep the two in step.
        /// </summary>
        Quaternion VelocityFacing(Vector3 worldVel, float dt)
        {
            Quaternion stageRot = mapper.transform.rotation;
            Vector3 vLocal = Quaternion.Inverse(stageRot) * worldVel;
            bool streamlined = StageFlying.VFX.StageEnvironment.CurrentOceanMix > 0.5f || vLocal.y < -diveSpeedThreshold;
            return ComputeVelocityAttitude(
                stageRot, worldVel, dt, attitude, uprightWhenHovering, hoverSpeed, flySpeed,
                verticalRange, maxFlightPitch, maxDivePitch, uprightSmoothing, faceAudienceSpeed,
                streamlined, swimBankAngle, ref _upright, ref _headingYaw, ref _bankRoll);
        }

        /// <summary>
        /// Pure attitude solver from world velocity. When streamlined (diving head-first or swimming
        /// underwater), aligns the body axis along the 3D velocity vector (up to maxDivePitch) with
        /// gentle roll banking into horizontal turns; otherwise retains upright aerial hover/climb.
        /// </summary>
        public static Quaternion ComputeVelocityAttitude(
            Quaternion stageRot, Vector3 worldVel, float dt, Attitude mode, bool uprightWhenHovering,
            float hoverSpeed, float flySpeed, Vector2 verticalRange, float maxFlightPitch, float maxDivePitch,
            float uprightSmoothing, float faceAudienceSpeed, bool streamlined, float swimBankAngle,
            ref float upright, ref float headingYaw, ref float bankRoll)
        {
            dt = Mathf.Max(dt, 1e-4f);
            Vector3 v = Quaternion.Inverse(stageRot) * worldVel;
            float h = new Vector2(v.x, v.z).magnitude;
            float speed = v.magnitude;

            float target;
            switch (mode)
            {
                case Attitude.Flying: target = 0f; break;
                case Attitude.Upright: target = 1f; break;
                default:
                    if (streamlined && speed > 0.05f)
                    {
                        target = 0f;
                    }
                    else
                    {
                        float vertical = speed > 1e-3f ? SmoothStep(verticalRange.x, verticalRange.y, Mathf.Abs(v.y) / speed) : 0f;
                        float slow = 1f - SmoothStep(hoverSpeed, flySpeed, speed);
                        target = uprightWhenHovering ? Mathf.Max(vertical, slow)
                            : speed < hoverSpeed ? upright : vertical;
                    }
                    break;
            }
            float smoothT = streamlined ? Mathf.Min(uprightSmoothing, 0.16f) : uprightSmoothing;
            upright = Mathf.Lerp(upright, target, 1f - Mathf.Exp(-dt / Mathf.Max(smoothT, 1e-3f)));

            float prevYaw = headingYaw;
            float minH = streamlined ? 0.05f : 0.2f;
            if (h > minH)
            {
                float k = (1f - upright) * (1f - Mathf.Exp(-dt * 8f));
                headingYaw = Mathf.LerpAngle(headingYaw, Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg, k);
            }
            if (upright > 0.5f && faceAudienceSpeed > 0f)
                headingYaw = Mathf.MoveTowardsAngle(headingYaw, 180f, faceAudienceSpeed * upright * dt);
            headingYaw = Mathf.Repeat(headingYaw + 180f, 360f) - 180f;

            float yawRate = Mathf.DeltaAngle(prevYaw, headingYaw) / dt;
            float targetBank = streamlined && swimBankAngle > 0f
                ? Mathf.Clamp(-yawRate * 0.22f, -swimBankAngle, swimBankAngle) * (1f - upright)
                : 0f;
            bankRoll = Mathf.Lerp(bankRoll, targetBank, 1f - Mathf.Exp(-dt * 6f));

            float pitchLimit = streamlined ? maxDivePitch : maxFlightPitch;
            float flight = Mathf.Clamp(-Mathf.Atan2(v.y, Mathf.Max(h, 1e-3f)) * Mathf.Rad2Deg, -pitchLimit, pitchLimit);
            flight *= SmoothStep(0.05f, hoverSpeed, speed);
            float pitch = Mathf.Lerp(flight, -90f, upright);
            return stageRot * Quaternion.Euler(pitch, headingYaw, bankRoll);
        }

        static float SmoothStep(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));

        void Publish(Vector3 pos, Quaternion rot, float dt, bool tracked, bool useMath)
        {
            Vector3 vel = useMath ? _mathWorldVel
                : (tracked && !useMath) || !_hasPrev ? _posFilter.Velocity
                : (pos - _prevPublished) / dt;
            if (!tracked && _hasPrev) vel = Vector3.Lerp(PerformerState.Velocity, vel, 1f - Mathf.Exp(-dt * 12f));
            _prevPublished = pos;
            _hasPrev = true;

            PerformerState.Position = pos;
            PerformerState.Velocity = vel;
            PerformerState.Speed = vel.magnitude;
            PerformerState.Rotation = rot;
            Vector3 fwd = rot * Vector3.forward; // body axis (head)
            // From the body axis, not eulerAngles: well defined at the upright gimbal pose.
            PerformerState.Pitch = -Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;
            PerformerState.Uprightness = Mathf.Clamp01(fwd.y);
            PerformerState.Tracked = tracked;
            PerformerState.AutonomousSwim = useMath;
            PerformerState.Valid = true;

            Shader.SetGlobalVector(PerformerState.PosId, new Vector4(pos.x, pos.y, pos.z, 1f));
            Shader.SetGlobalVector(PerformerState.VelId, new Vector4(vel.x, vel.y, vel.z, vel.magnitude));
            Shader.SetGlobalVector(PerformerState.FwdId, new Vector4(fwd.x, fwd.y, fwd.z, PerformerState.Pitch));
        }
    }
}
