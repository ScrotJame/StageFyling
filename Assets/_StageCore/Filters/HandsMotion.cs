// Turns the tracker's two hand streams into clean hand poses (main thread), like PerformerMotion
// does for the body:
//   OscPerformerReceiver.TryGetHand -> One-Euro filter (normalised position + curl) -> velocity
//   -> short velocity extrapolation between samples -> StageCoordinateMapper.NormalisedToWorld
// Publishes HandsState (Left / Right / Valid) and the shader globals _HandLeft / _HandRight
// (xyz world metres, w curl 0 open .. 1 fist, w = -1 while the hand is untracked; a tracked hand
// whose curl the tracker cannot measure (curl = -1 on OSC, CurlKnown = false) gets w = 0).
// "Left" / "Right" are the person's real hands (the tracker corrects MediaPipe's mirrored
// handedness). When a hand is lost it keeps its last position and its velocity decays to zero;
// after a longer loss the filter restarts so a reappearing hand does not sweep across the stage.
// Filtering happens in the normalised frame, so a mapper change (stage size, axis flips) needs
// no retuning; world velocity is the normalised velocity pushed through the mapping.
using UnityEngine;

namespace StageFlying
{
    public struct HandInfo
    {
        public bool Tracked;               // live data for this hand
        public Vector3 Normalised;         // filtered, [-1,1] tracker frame (same as /stage/performer/pos)
        public Vector3 NormalisedVelocity; // per second, filtered
        public Vector3 Position;           // world metres via StageCoordinateMapper.NormalisedToWorld
        public Vector3 Velocity;           // world m/s
        public float Curl;                 // 0 open .. 1 fist, filtered
        public bool CurlKnown;             // false: the tracker sent curl = -1 (cannot measure it); Curl is then 0
        public double LastSeen;            // OscPerformerReceiver.Now of the last tracked sample
    }

    /// <summary>Read-only snapshot of both hands shared with VFX / show-control code (main thread).</summary>
    public static class HandsState
    {
        public static HandInfo Left, Right;
        public static bool Valid;               // a HandsMotion is running
        public static bool BothTracked => Left.Tracked && Right.Tracked;
        public static readonly int LeftId = Shader.PropertyToID("_HandLeft");   // xyz world, w curl (-1 = untracked)
        public static readonly int RightId = Shader.PropertyToID("_HandRight");

        // Statics survive Play Mode when domain reload is disabled: start clean every time.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Left = default;
            Right = default;
            Valid = false;
        }
    }

    [DefaultExecutionOrder(-45)]
    public sealed class HandsMotion : MonoBehaviour
    {
        [SerializeField] OscPerformerReceiver receiver;
        [SerializeField] StageCoordinateMapper mapper;

        [Header("One-Euro filter (normalised units: the stage spans 2)")]
        [SerializeField] OneEuroParams positionFilter = new OneEuroParams { minCutoff = 1.2f, beta = 2.0f, derivativeCutoff = 1.0f };
        [SerializeField] OneEuroParams curlFilter = new OneEuroParams { minCutoff = 1.5f, beta = 1.0f, derivativeCutoff = 1.0f };

        [Header("Latency compensation")]
        [Tooltip("Extrapolate along the filtered velocity between samples, capped at this many seconds.")]
        [SerializeField, Range(0f, 0.1f)] float maxExtrapolation = 0.035f;

        [Header("Hand lost")]
        [Tooltip("Rate (1/s) at which the velocity of a lost hand decays to zero (its position is held).")]
        [SerializeField] float lostVelocityDecay = 8f;
        [Tooltip("A hand lost longer than this (s) restarts its filter when it comes back (no sweep from the old spot).")]
        [SerializeField] float restartAfterLoss = 0.4f;

        [Header("Debug")]
        [Tooltip("Scene view: spheres at the hand world positions, green = open .. red = fist, grey wire = untracked.")]
        [SerializeField] bool showGizmos = true;
        [SerializeField] float gizmoRadius = 0.15f;

        sealed class Hand
        {
            public readonly OneEuroFilterVector3 Pos = new OneEuroFilterVector3();
            public readonly OneEuroFilterFloat Curl = new OneEuroFilterFloat();
            public int LastSequence;
            public double LastSampleTime;   // receive time of the last tracked sample
            public bool HasSample;          // the filters hold a value
            public bool CurlKnown;          // the last tracked sample carried a measured curl
            public HandInfo Info;

            public void Reset()
            {
                Pos.Reset();
                Curl.Reset();
                LastSequence = 0;
                LastSampleTime = 0;
                HasSample = false;
                CurlKnown = false;
                Info = default;
            }
        }

        readonly Hand[] _hands = { new Hand(), new Hand() };

        public OscPerformerReceiver Receiver => receiver;
        /// <summary>Live Control: position One-Euro min cutoff (Hz) and beta (normalised units).</summary>
        public float PositionMinCutoff { get => positionFilter.minCutoff; set => positionFilter.minCutoff = Mathf.Max(0.01f, value); }
        public float PositionBeta { get => positionFilter.beta; set => positionFilter.beta = Mathf.Max(0f, value); }

        void Reset()
        {
            receiver = FindFirstObjectByType<OscPerformerReceiver>();
            mapper = FindFirstObjectByType<StageCoordinateMapper>();
        }

        void OnEnable()
        {
            if (!receiver) receiver = FindFirstObjectByType<OscPerformerReceiver>();
            _hands[0].Reset();
            _hands[1].Reset();
        }

        void OnDisable()
        {
            HandsState.Valid = false;
            HandsState.Left.Tracked = false;
            HandsState.Right.Tracked = false;
            HandsState.Left.Velocity = HandsState.Right.Velocity = Vector3.zero;
            HandsState.Left.NormalisedVelocity = HandsState.Right.NormalisedVelocity = Vector3.zero;
            Vector3 l = HandsState.Left.Position, r = HandsState.Right.Position;
            Shader.SetGlobalVector(HandsState.LeftId, new Vector4(l.x, l.y, l.z, -1f));
            Shader.SetGlobalVector(HandsState.RightId, new Vector4(r.x, r.y, r.z, -1f));
        }

        StageCoordinateMapper Mapper => mapper ? mapper : StageCoordinateMapper.Instance;

        void Update()
        {
            var map = Mapper;
            if (!map) return;
            float dtFrame = Mathf.Max(Time.deltaTime, 1e-4f);
            bool rx = receiver && receiver.isActiveAndEnabled;

            for (int i = 0; i < 2; i++)
                Step(_hands[i], i, rx, map, dtFrame);

            HandsState.Left = _hands[OscPerformerReceiver.HandLeft].Info;
            HandsState.Right = _hands[OscPerformerReceiver.HandRight].Info;
            HandsState.Valid = true;
            SetGlobal(HandsState.LeftId, HandsState.Left);
            SetGlobal(HandsState.RightId, HandsState.Right);
        }

        static void SetGlobal(int id, in HandInfo h)
        {
            Vector3 p = h.Position;
            Shader.SetGlobalVector(id, new Vector4(p.x, p.y, p.z, h.Tracked ? h.Curl : -1f));
        }

        void Step(Hand h, int index, bool rx, StageCoordinateMapper map, float dtFrame)
        {
            double now = OscPerformerReceiver.Now;

            // Filter once per *new* tracked sample, with the real time between samples.
            if (rx && receiver.TryGetHand(index, h.LastSequence, out var s))
            {
                h.LastSequence = s.sequence;
                if (s.tracked)
                {
                    bool restart = !h.HasSample || s.time - h.LastSampleTime > restartAfterLoss;
                    if (restart) { h.Pos.Reset(); h.Curl.Reset(); }
                    float dt = restart ? 1f / 60f : Mathf.Clamp((float)(s.time - h.LastSampleTime), 1e-3f, 0.25f);
                    h.Pos.Filter(s.position, dt, positionFilter);
                    h.CurlKnown = s.curl >= 0f;
                    if (h.CurlKnown) h.Curl.Filter(s.curl, dt, curlFilter);
                    else h.Curl.Reset(); // a later measured curl starts fresh instead of blending from -1
                    h.LastSampleTime = s.time;
                    h.HasSample = true;
                }
            }

            bool tracked = rx && h.HasSample && receiver.IsHandTracking(index)
                           && now - h.LastSampleTime < OscPerformerReceiver.HandTimeout;
            ref HandInfo info = ref h.Info;

            if (tracked)
            {
                // Dead-reckon forward from the last filtered sample to "now".
                float ahead = Mathf.Min((float)(now - h.LastSampleTime), maxExtrapolation);
                Vector3 nv = h.Pos.Velocity;
                info.Normalised = h.Pos.Value + nv * ahead;
                info.NormalisedVelocity = nv;
                info.CurlKnown = h.CurlKnown;
                info.Curl = h.CurlKnown ? Mathf.Clamp01(h.Curl.Value) : 0f;
                info.LastSeen = h.LastSampleTime;
                info.Position = map.NormalisedToWorld(info.Normalised);
                info.Velocity = WorldVelocity(map, info.Normalised, info.Position, nv);
            }
            else
            {
                // Lost (or never seen): hold the last position and curl, let the velocity die out.
                if (!h.HasSample) info.Position = map.NormalisedToWorld(info.Normalised);
                float k = Mathf.Exp(-dtFrame * Mathf.Max(lostVelocityDecay, 0f));
                info.NormalisedVelocity *= k;
                info.Velocity *= k;
            }
            info.Tracked = tracked;
        }

        /// <summary>
        /// Normalised velocity -> world m/s through the mapper (finite difference, so axis gains,
        /// stage size and rotation are honoured; it reads zero along an axis clamped at the stage edge).
        /// </summary>
        static Vector3 WorldVelocity(StageCoordinateMapper map, Vector3 n, Vector3 world, Vector3 nv)
        {
            const float h = 0.02f;
            if (nv.sqrMagnitude < 1e-12f) return Vector3.zero;
            Vector3 a = map.NormalisedToWorld(n + nv * h) - world;
            Vector3 b = world - map.NormalisedToWorld(n - nv * h);
            // One-sided at a clamped edge: take the side that still moves.
            return (a.sqrMagnitude >= b.sqrMagnitude ? a : b) / h;
        }

        void OnDrawGizmos()
        {
            if (!showGizmos || !Application.isPlaying || !isActiveAndEnabled) return;
            DrawHand(_hands[OscPerformerReceiver.HandLeft]);
            DrawHand(_hands[OscPerformerReceiver.HandRight]);
        }

        void DrawHand(Hand h)
        {
            if (!h.HasSample) return;
            ref HandInfo info = ref h.Info;
            if (info.Tracked)
            {
                Gizmos.color = Color.Lerp(new Color(0.3f, 1f, 0.4f, 0.9f), new Color(1f, 0.25f, 0.2f, 0.9f), info.Curl);
                Gizmos.DrawSphere(info.Position, gizmoRadius);
                Gizmos.DrawLine(info.Position, info.Position + info.Velocity * 0.1f);
            }
            else
            {
                Gizmos.color = new Color(0.6f, 0.6f, 0.6f, 0.6f);
                Gizmos.DrawWireSphere(info.Position, gizmoRadius);
            }
        }
    }
}
