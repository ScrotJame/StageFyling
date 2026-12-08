// Locks the show PlayableDirector (TL_Show_60s) to the stage clock (Phase 4).
//   Auto (default): chase /show/timecode while it arrives, free-run when it stops.
//   Internal:       free-run, the director plays and loops on its own.
//   OscTimecode:    chase OSC only; the show holds when the clock stops.
// Chase target = last timecode + time since it arrived (packets ~30 Hz, frames 60-144 Hz).
// Error |director - target| (wrap-aware, the show loops):
//   <= deadband  : nothing
//   <= hardSeek  : nudge the playback speed (max +-maxSpeedNudge, no audible jump)
//   >  hardSeek  : seek
// Runs in LateUpdate, after the director has evaluated this frame; the target is taken at the
// frame's start time, which is the time the director just evaluated. Zero per-frame allocation.
// -sfShowLog: writes show_sync.csv (persistentDataPath) every 2 s, for the build drift test.
using UnityEngine;
using UnityEngine.Playables;

namespace StageFlying.Show
{
    [DefaultExecutionOrder(40)]
    public sealed class ShowTimecodeSync : MonoBehaviour
    {
        public enum ClockSource { Auto, Internal, OscTimecode }

        public const float SpaceEnd = 20f;   // 00:00-00:20 space
        public const float PortalEnd = 25f;  // 00:20-00:25 water portal, 00:25-01:00 ocean

        [SerializeField] PlayableDirector director;
        [SerializeField] OscPerformerReceiver receiver;
        [SerializeField] ClockSource source = ClockSource.Auto;
        [Tooltip("Timecode older than this (s) counts as stopped.")]
        [SerializeField] float staleAfter = 0.5f;
        [Tooltip("Max extrapolation past the last packet (s).")]
        [SerializeField] float maxExtrapolation = 0.2f;
        [Tooltip("Errors below this (s) are left alone. 8 ms = a quarter of a 30 fps frame; the speed nudge it triggers (<1 %) is inaudible.")]
        [SerializeField] float deadband = 0.008f;
        [SerializeField] float hardSeek = 0.25f;
        [Tooltip("Speed change per second of error.")]
        [SerializeField] float correctionGain = 1f;
        [SerializeField, Range(0f, 0.1f)] float maxSpeedNudge = 0.05f;

        const int Window = 600; // ~5-10 s of frames for the drift stats
        readonly float[] _absErr = new float[Window];
        int _errCount, _errIndex;
        bool _userPaused, _wasLocked;

        public ClockSource Source { get => source; set => source = value; }
        /// <summary>When true (e.g. interactive OceanPlungeController active), pauses sync without forcing director.Play().</summary>
        public bool ExternalHold { get; set; }
        /// <summary>True while the director follows the OSC clock this frame.</summary>
        public bool Locked { get; private set; }
        public bool Paused => _userPaused;
        public double ShowTime => director ? director.time : 0.0;
        public double Duration => director ? director.duration : 0.0;
        /// <summary>Last measured director - timecode (ms), while locked.</summary>
        public float DriftMs { get; private set; }
        public float DriftAbsAvgMs { get; private set; }
        public float DriftAbsMaxMs { get; private set; }
        public int Seeks { get; private set; }
        public float Speed { get; private set; } = 1f;
        public PlayableDirector Director => director;

        System.Text.StringBuilder _log;
        float _logTimer;
        string _logPath;

        void Awake()
        {
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-sfShowLog") < 0) return;
            _log = new System.Text.StringBuilder("real_s,show_s,locked,drift_ms,abs_avg_ms,abs_max_ms,seeks,speed" + "\n");
            _logPath = System.IO.Path.Combine(Application.persistentDataPath, "show_sync.csv");
        }

        void Update()
        {
            if (_log == null) return;
            _logTimer += Time.unscaledDeltaTime;
            if (_logTimer < 2f) return;
            _logTimer = 0f;
            _log.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0},{1:0.000},{2},{3:0.0},{4:0.0},{5:0.0},{6},{7:0.000}" + "\n",
                Time.realtimeSinceStartup, ShowTime, Locked ? 1 : 0, Locked ? DriftMs : 0f, DriftAbsAvgMs, DriftAbsMaxMs, Seeks, Speed);
            System.IO.File.WriteAllText(_logPath, _log.ToString());
        }

        public static string SectionName(double t) => t < SpaceEnd ? "Space" : t < PortalEnd ? "Portal" : "Ocean";

        void Start()
        {
            if (!director) return;
            director.extrapolationMode = DirectorWrapMode.Loop;
            director.timeUpdateMode = DirectorUpdateMode.GameTime;
            if (!ExternalHold && director.state != PlayState.Playing) director.Play();
        }

        public void TogglePause()
        {
            _userPaused = !_userPaused;
            if (!director) return;
            if (_userPaused) director.Pause(); else director.Play();
        }

        public void Restart()
        {
            if (!director) return;
            director.time = 0.0;
            director.Evaluate();
            if (!_userPaused) director.Play();
            ResetStats();
        }

        public void CycleSource() => source = (ClockSource)(((int)source + 1) % 3);

        public void ResetStats()
        {
            _errCount = _errIndex = 0;
            DriftAbsAvgMs = DriftAbsMaxMs = 0f;
            Seeks = 0;
        }

        void LateUpdate() => StepSync();

        public void StepSync()
        {
            Locked = false;
            if (!director || !director.playableAsset) return;
            if (ExternalHold) { SetSpeed(1f); _wasLocked = false; return; }
            if (_userPaused) { SetSpeed(1f); return; }

            bool fresh = false;
            float tc = 0f;
            double at = 0.0;
            if (source != ClockSource.Internal && receiver && receiver.isActiveAndEnabled)
                fresh = receiver.TryGetTimecode(out tc, out at, out _) && OscPerformerReceiver.Now - at < staleAfter;

            if (source == ClockSource.OscTimecode && !fresh)
            {
                if (director.state == PlayState.Playing) director.Pause(); // stage clock stopped: hold
                SetSpeed(1f);
                _wasLocked = false;
                return;
            }
            if (director.state != PlayState.Playing) director.Play();
            if (!fresh) { SetSpeed(1f); _wasLocked = false; return; }

            double dur = director.duration;
            if (dur <= 0.0) return;
            // director.time follows the frame start; "now" is later by the work done this frame so far
            double frameStart = OscPerformerReceiver.Now - (Time.realtimeSinceStartupAsDouble - Time.unscaledTimeAsDouble);
            double age = System.Math.Min(System.Math.Max(frameStart - at, 0.0), maxExtrapolation);
            double target = Repeat(tc + age, dur);
            double err = Repeat(director.time - target + dur * 0.5, dur) - dur * 0.5; // (-dur/2, dur/2]
            Locked = true;

            if (!_wasLocked || System.Math.Abs(err) > hardSeek)
            {
                director.time = target;
                if (_wasLocked) Seeks++;
                SetSpeed(1f);
                _wasLocked = true;
                return; // the first lock is a seek by design; it is not counted as drift
            }

            float e = (float)err;
            DriftMs = e * 1000f;
            _absErr[_errIndex] = Mathf.Abs(DriftMs);
            _errIndex = (_errIndex + 1) % Window;
            if (_errCount < Window) _errCount++;
            float sum = 0f, max = 0f;
            for (int i = 0; i < _errCount; i++) { sum += _absErr[i]; if (_absErr[i] > max) max = _absErr[i]; }
            DriftAbsAvgMs = sum / _errCount;
            DriftAbsMaxMs = max;

            SetSpeed(Mathf.Abs(e) <= deadband ? 1f : 1f - Mathf.Clamp(e * correctionGain, -maxSpeedNudge, maxSpeedNudge));
        }

        void SetSpeed(float s)
        {
            Speed = s;
            var g = director.playableGraph;
            if (g.IsValid() && g.GetRootPlayableCount() > 0) g.GetRootPlayable(0).SetSpeed(s);
        }

        static double Repeat(double t, double len) => t - System.Math.Floor(t / len) * len;
    }
}
