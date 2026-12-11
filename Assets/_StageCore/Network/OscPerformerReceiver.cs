// Receives the tracker OSC stream (see PythonTracker_CPU/stage_osc.py) with OscJack.
// The receiver owns its OscServer and disposes it in OnDisable. OscMaster.GetSharedServer() was
// used before, but OscJack never releases shared servers: after leaving Play Mode the Editor kept
// UDP 9000 bound until the next domain reload, so a Build started next could not receive anything.
// Callbacks run on OscJack's network thread: they only copy numbers into a locked
// struct; the main thread polls TryGetSample() each frame. Gestures arrive BY NAME
// (/stage/pose, /stage/event, names defined in the tracker's gestures.yaml); PerformerMotion
// forwards them to GestureBus. Only those two messages allocate (a string per packet: on
// change, once a second, or per event).
// Hands: /stage/hand/left and /stage/hand/right (i tracked, f x, f y, f z, f curl; position in
// the same normalised frame as /stage/performer/pos, curl 0 open .. 1 fist) go into a locked
// 2-element HandSample array without allocation; HandsMotion polls TryGetHand(). A hand whose
// last packet is older than HandTimeout counts as untracked.
// curl = -1 (CurlUnknown): the tracker cannot measure curl (projector body tracker); HandsMotion then reports CurlKnown = false.
using System.Diagnostics;
using OscJack;
using UnityEngine;

namespace StageFlying
{
    public struct PerformerSample
    {
        public Vector3 position;     // normalised [-1, 1]
        public Vector3 euler;        // pitch, yaw, roll (deg); valid when hasRotation. Body attitude,
                                     // Quaternion.Euler order: (0,0,0) = lying, head upstage; pitch -90 = upright
        public bool hasRotation;
        public double time;          // receive time, seconds (Stopwatch clock)
        public int sequence;
    }

    public struct HandSample
    {
        public bool tracked;         // tracker sees the hand (and the packet is fresh, see TryGetHand)
        public Vector3 position;     // normalised [-1, 1], same frame as PerformerSample.position
        public float curl;           // 0 = flat open hand .. 1 = tight fist; CurlUnknown (-1) = not measured
        public double time;          // receive time, seconds (Stopwatch clock)
        public int sequence;         // increments per packet of this hand (0 = none yet)
    }

    [DefaultExecutionOrder(-100)]
    public sealed class OscPerformerReceiver : MonoBehaviour
    {
        public const string AddrPos = "/stage/performer/pos";
        public const string AddrPose6D = "/stage/performer/pose6d";
        public const string AddrTracked = "/stage/performer/tracked";
        /// <summary>s name: held pose from gestures.yaml ("none" = no pose). Resent once per second.</summary>
        public const string AddrPose = "/stage/pose";
        /// <summary>s name, f dx, f dy, f dz: one-shot event, direction in the normalised stage frame (0 0 0 = none).</summary>
        public const string AddrEvent = "/stage/event";
        /// <summary>Legacy i mode (0 free, 1 gather, 2 orbit) = pose "open" / "fist" / "v". Ignored while /stage/pose arrives.</summary>
        public const string AddrGesture = "/stage/performer/gesture";
        /// <summary>Legacy f dx, f dy, f dz = event "swipe2". Ignored while /stage/pose arrives.</summary>
        public const string AddrSwipe = "/stage/performer/swipe";
        public const string AddrTimecode = "/show/timecode";
        /// <summary>i tracked, f x, f y, f z, f curl: the person's real left hand.</summary>
        public const string AddrHandLeft = "/stage/hand/left";
        /// <summary>i tracked, f x, f y, f z, f curl: the person's real right hand.</summary>
        public const string AddrHandRight = "/stage/hand/right";
        public const int HandLeft = 0, HandRight = 1;
        /// <summary>A hand whose last packet is older than this (s) counts as untracked.</summary>
        public const double HandTimeout = 0.5;
        /// <summary>Curl value meaning "not measured" (body tracker sends -1); kept as is, not clamped.</summary>
        public const float CurlUnknown = -1f;
        /// <summary>A pose older than this (s) counts as none (sender resends it once per second).</summary>
        public const double GestureTimeout = 2.5;
        static readonly string[] LegacyPoses = { "open", "fist", "v" };
        const string LegacySwipeEvent = "swipe2";
        const int EventQueueSize = 32;

        [SerializeField] int port = 9000;

        readonly object _lock = new object();
        PerformerSample _sample;
        bool _trackedFlag;
        double _lastPacketTime = double.NegativeInfinity;
        float _timecode;
        double _timecodeTime = double.NegativeInfinity;
        int _timecodeCount;
        int _packetCount;
        string _pose = "";
        double _poseTime = double.NegativeInfinity;
        double _namedTime = double.NegativeInfinity; // last /stage/pose or /stage/event (legacy is ignored after it)
        readonly string[] _evName = new string[EventQueueSize];
        readonly Vector3[] _evDir = new Vector3[EventQueueSize];
        int _evHead, _evCount;
        readonly HandSample[] _hands = new HandSample[2];

        OscServer _server;

        public int Port => port;
        public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        /// <summary>Packets per second over the last second (main-thread stat).</summary>
        public float PacketRate { get; private set; }
        public float Timecode { get { lock (_lock) return _timecode; } }

        /// <summary>
        /// Newest /show/timecode value and its receive time (Stopwatch clock, see Now).
        /// Returns false if no timecode has arrived yet. count increments per packet.
        /// </summary>
        public bool TryGetTimecode(out float seconds, out double receivedAt, out int count)
        {
            lock (_lock) { seconds = _timecode; receivedAt = _timecodeTime; count = _timecodeCount; }
            return count > 0;
        }

        /// <summary>Current pose name from the tracker, "" when none or none arrived within GestureTimeout.</summary>
        public string Pose
        {
            get { lock (_lock) return Now - _poseTime < GestureTimeout ? _pose : ""; }
        }

        /// <summary>
        /// Oldest queued event (name, direction in the normalised stage frame, zero = no direction).
        /// Call until it returns false. Events beyond the queue size (32) drop the oldest.
        /// </summary>
        public bool TryDequeueEvent(out string name, out Vector3 direction)
        {
            lock (_lock)
            {
                if (_evCount == 0) { name = null; direction = default; return false; }
                name = _evName[_evHead];
                direction = _evDir[_evHead];
                _evName[_evHead] = null;
                _evHead = (_evHead + 1) % EventQueueSize;
                _evCount--;
                return true;
            }
        }

        /// <summary>True while packets arrive and the tracker reports the target as visible.</summary>
        public bool IsTracking
        {
            get { lock (_lock) return _trackedFlag && Now - _lastPacketTime < 0.5; }
        }

        /// <summary>
        /// Copies the newest sample of hand index (0 left, 1 right) if its sequence differs from
        /// lastSequence. sample.tracked is false when the tracker reports the hand lost or its last
        /// packet is older than HandTimeout. Returns false when nothing new arrived (or nothing yet).
        /// </summary>
        public bool TryGetHand(int index, int lastSequence, out HandSample sample)
        {
            if ((uint)index > 1u) { sample = default; return false; }
            lock (_lock) sample = _hands[index];
            if (sample.tracked && Now - sample.time >= HandTimeout) sample.tracked = false;
            return sample.sequence != lastSequence && sample.sequence != 0;
        }

        /// <summary>True while hand index (0 left, 1 right) is reported visible and its packets are fresh.</summary>
        public bool IsHandTracking(int index)
        {
            if ((uint)index > 1u) return false;
            lock (_lock) return _hands[index].tracked && Now - _hands[index].time < HandTimeout;
        }

        float _rateTimer;
        int _rateLastCount;

        void OnEnable()
        {
            try
            {
                _server = new OscServer(port);
            }
            catch (System.Net.Sockets.SocketException e)
            {
                UnityEngine.Debug.LogError($"[StageFlying] OSC port {port} is busy: {e.Message}");
                enabled = false;
                return;
            }
            var d = _server.MessageDispatcher;
            d.AddCallback(AddrPos, OnPos);
            d.AddCallback(AddrPose6D, OnPose6D);
            d.AddCallback(AddrTracked, OnTracked);
            d.AddCallback(AddrTimecode, OnTimecode);
            d.AddCallback(AddrPose, OnPose);
            d.AddCallback(AddrEvent, OnEvent);
            d.AddCallback(AddrGesture, OnGesture);
            d.AddCallback(AddrSwipe, OnSwipe);
            d.AddCallback(AddrHandLeft, OnHandLeft);
            d.AddCallback(AddrHandRight, OnHandRight);
        }

        void OnDisable()
        {
            if (_server == null) return;
            var d = _server.MessageDispatcher;
            d.RemoveCallback(AddrPos, OnPos);
            d.RemoveCallback(AddrPose6D, OnPose6D);
            d.RemoveCallback(AddrTracked, OnTracked);
            d.RemoveCallback(AddrTimecode, OnTimecode);
            d.RemoveCallback(AddrPose, OnPose);
            d.RemoveCallback(AddrEvent, OnEvent);
            d.RemoveCallback(AddrGesture, OnGesture);
            d.RemoveCallback(AddrSwipe, OnSwipe);
            d.RemoveCallback(AddrHandLeft, OnHandLeft);
            d.RemoveCallback(AddrHandRight, OnHandRight);
            _server.Dispose(); // frees the UDP port (Play Mode exit, Build quit)
            _server = null;
        }

        void Update()
        {
            _rateTimer += Time.unscaledDeltaTime;
            if (_rateTimer >= 1f)
            {
                int c;
                lock (_lock) c = _packetCount;
                PacketRate = (c - _rateLastCount) / _rateTimer;
                _rateLastCount = c;
                _rateTimer = 0f;
            }
        }

        /// <summary>Copies the newest sample if its sequence differs from lastSequence.</summary>
        public bool TryGetSample(int lastSequence, out PerformerSample sample)
        {
            lock (_lock) sample = _sample;
            return sample.sequence != lastSequence && sample.sequence != 0;
        }

        // ---- network thread ----

        void OnPos(string address, OscDataHandle data)
        {
            if (data.GetElementCount() < 3) return;
            var p = new Vector3(data.GetElementAsFloat(0), data.GetElementAsFloat(1), data.GetElementAsFloat(2));
            double t = Now;
            lock (_lock)
            {
                _sample.position = p;
                _sample.hasRotation = false;
                _sample.time = t;
                _sample.sequence++;
                _lastPacketTime = t;
                _trackedFlag = true;
                _packetCount++;
            }
        }

        void OnPose6D(string address, OscDataHandle data)
        {
            if (data.GetElementCount() < 6) return;
            var p = new Vector3(data.GetElementAsFloat(0), data.GetElementAsFloat(1), data.GetElementAsFloat(2));
            var e = new Vector3(data.GetElementAsFloat(3), data.GetElementAsFloat(4), data.GetElementAsFloat(5));
            double t = Now;
            lock (_lock)
            {
                _sample.position = p;
                _sample.euler = e;
                _sample.hasRotation = true;
                _sample.time = t;
                _sample.sequence++;
                _lastPacketTime = t;
                _trackedFlag = true;
                _packetCount++;
            }
        }

        void OnTracked(string address, OscDataHandle data)
        {
            if (data.GetElementCount() < 1) return;
            bool v = data.GetElementAsInt(0) != 0;
            double t = Now;
            lock (_lock) { _trackedFlag = v; _lastPacketTime = t; _packetCount++; }
        }

        static string NormalisePose(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            name = name.Trim();
            return string.Equals(name, "none", System.StringComparison.OrdinalIgnoreCase) ? "" : name;
        }

        static Vector3 ReadDirection(OscDataHandle data, int first)
        {
            int n = data.GetElementCount();
            var v = new Vector3(n > first ? data.GetElementAsFloat(first) : 0f,
                                n > first + 1 ? data.GetElementAsFloat(first + 1) : 0f,
                                n > first + 2 ? data.GetElementAsFloat(first + 2) : 0f);
            float m = v.magnitude;
            return m > 1e-4f ? v / m : Vector3.zero; // also turns NaN into "no direction"
        }

        // caller holds _lock
        void Enqueue(string name, Vector3 dir)
        {
            if (_evCount == EventQueueSize) { _evHead = (_evHead + 1) % EventQueueSize; _evCount--; }
            int i = (_evHead + _evCount) % EventQueueSize;
            _evName[i] = name;
            _evDir[i] = dir;
            _evCount++;
        }

        void OnPose(string address, OscDataHandle data)
        {
            if (data.GetElementCount() < 1) return;
            string p = NormalisePose(data.GetElementAsString(0));
            double t = Now;
            lock (_lock) { _pose = p; _poseTime = t; _namedTime = t; _packetCount++; }
        }

        void OnEvent(string address, OscDataHandle data)
        {
            if (data.GetElementCount() < 1) return;
            string name = data.GetElementAsString(0);
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            Vector3 dir = ReadDirection(data, 1);
            double t = Now;
            lock (_lock) { Enqueue(name, dir); _namedTime = t; _packetCount++; }
        }

        void OnGesture(string address, OscDataHandle data)
        {
            if (data.GetElementCount() < 1) return;
            int g = data.GetElementAsInt(0);
            double t = Now;
            lock (_lock)
            {
                _packetCount++;
                if (t - _namedTime < GestureTimeout) return; // a named-gesture tracker is talking
                _pose = g >= 0 && g < LegacyPoses.Length ? LegacyPoses[g] : "";
                _poseTime = t;
            }
        }

        void OnSwipe(string address, OscDataHandle data)
        {
            if (data.GetElementCount() < 2) return;
            Vector3 dir = ReadDirection(data, 0);
            if (dir == Vector3.zero) return;
            double t = Now;
            lock (_lock)
            {
                _packetCount++;
                if (t - _namedTime < GestureTimeout) return;
                Enqueue(LegacySwipeEvent, dir);
            }
        }

        // Bound once (method group -> delegate) in OnEnable: no allocation per packet.
        void OnHandLeft(string address, OscDataHandle data) => OnHand(HandLeft, data);
        void OnHandRight(string address, OscDataHandle data) => OnHand(HandRight, data);

        void OnHand(int index, OscDataHandle data)
        {
            int n = data.GetElementCount();
            if (n < 1) return;
            bool tracked = data.GetElementAsInt(0) != 0;
            bool hasPos = n >= 4;
            var p = hasPos ? new Vector3(data.GetElementAsFloat(1), data.GetElementAsFloat(2), data.GetElementAsFloat(3)) : default;
            if (hasPos && (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z))) { hasPos = false; tracked = false; }
            bool hasCurl = n >= 5;
            float curl = hasCurl ? data.GetElementAsFloat(4) : 0f;
            if (float.IsNaN(curl)) hasCurl = false;
            double t = Now;
            lock (_lock)
            {
                ref HandSample h = ref _hands[index];
                h.tracked = tracked;
                if (hasPos) h.position = p;          // a "lost" packet without data keeps the last values
                if (hasCurl) h.curl = curl < 0f ? CurlUnknown : Mathf.Clamp01(curl);
                h.time = t;
                h.sequence++;
                _packetCount++;
            }
        }

        void OnTimecode(string address, OscDataHandle data)
        {
            if (data.GetElementCount() < 1) return;
            float s = data.GetElementAsFloat(0);
            double t = Now;
            lock (_lock) { _timecode = s; _timecodeTime = t; _timecodeCount++; _packetCount++; }
        }
    }
}
