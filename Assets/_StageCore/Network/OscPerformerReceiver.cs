// Receives the tracker OSC stream (see PythonTracker_CPU/stage_osc.py) with OscJack.
// The receiver owns its OscServer and disposes it in OnDisable. OscMaster.GetSharedServer() was
// used before, but OscJack never releases shared servers: after leaving Play Mode the Editor kept
// UDP 9000 bound until the next domain reload, so a Build started next could not receive anything.
// Callbacks run on OscJack's network thread: they only copy numbers into a locked
// struct (no allocation); the main thread polls TryGetSample() each frame.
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

    /// <summary>/stage/performer/gesture values (stage_osc.GESTURE_*): what the fish school does around the performer.</summary>
    public enum PerformerGesture { Free = 0, Gather = 1, Orbit = 2 }

    [DefaultExecutionOrder(-100)]
    public sealed class OscPerformerReceiver : MonoBehaviour
    {
        public const string AddrPos = "/stage/performer/pos";
        public const string AddrPose6D = "/stage/performer/pose6d";
        public const string AddrTracked = "/stage/performer/tracked";
        public const string AddrGesture = "/stage/performer/gesture";
        public const string AddrTimecode = "/show/timecode";
        /// <summary>A gesture older than this (s) counts as Free (sender resends it once per second).</summary>
        public const double GestureTimeout = 2.5;

        [SerializeField] int port = 9000;

        readonly object _lock = new object();
        PerformerSample _sample;
        bool _trackedFlag;
        double _lastPacketTime = double.NegativeInfinity;
        float _timecode;
        double _timecodeTime = double.NegativeInfinity;
        int _timecodeCount;
        int _packetCount;
        int _gesture;
        double _gestureTime = double.NegativeInfinity;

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

        /// <summary>Newest gesture; Free when none arrived within GestureTimeout.</summary>
        public PerformerGesture Gesture
        {
            get
            {
                lock (_lock)
                    return Now - _gestureTime < GestureTimeout && _gesture >= 0 && _gesture <= 2
                        ? (PerformerGesture)_gesture : PerformerGesture.Free;
            }
        }

        /// <summary>True while packets arrive and the tracker reports the target as visible.</summary>
        public bool IsTracking
        {
            get { lock (_lock) return _trackedFlag && Now - _lastPacketTime < 0.5; }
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
            d.AddCallback(AddrGesture, OnGesture);
        }

        void OnDisable()
        {
            if (_server == null) return;
            var d = _server.MessageDispatcher;
            d.RemoveCallback(AddrPos, OnPos);
            d.RemoveCallback(AddrPose6D, OnPose6D);
            d.RemoveCallback(AddrTracked, OnTracked);
            d.RemoveCallback(AddrTimecode, OnTimecode);
            d.RemoveCallback(AddrGesture, OnGesture);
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

        void OnGesture(string address, OscDataHandle data)
        {
            if (data.GetElementCount() < 1) return;
            int g = data.GetElementAsInt(0);
            double t = Now;
            lock (_lock) { _gesture = g; _gestureTime = t; _packetCount++; }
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
