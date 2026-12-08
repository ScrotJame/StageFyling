// Opt-in GPU / CPU frame-time logger for the Standalone build (Phase 3 build test, Phase 5 burn-in).
// Enabled only with the command-line flag:  StageFlying.exe -sfPerfLog [-sfPerfSeconds 60] [-sfPerfQuit]
// Every `windowSeconds` it writes one CSV row (median / p90 / max of the GPU and CPU frame times,
// FPS) to <persistentDataPath>/frame_timing.csv. Needs PlayerSettings.enableFrameTimingStats.
// Phase 5 adds memory columns for the zero-allocation check and the 30-minute burn-in:
//   gc_alloc_kb / alloc_frames : "GC Allocated In Frame" summed over the window and the number of
//                                frames that allocated (-1 when the counter is not available:
//                                release players only expose it in Development builds)
//   mono_heap_mb, gc_count     : managed heap in use and GC collections so far (release-safe:
//                                a flat heap and a constant count over 30 min = no per-frame garbage)
//   gfx_mb                     : Unity's own graphics-memory estimate (VRAM is logged outside,
//                                with nvidia-smi, see tools/burnin.py)
// The CSV row itself is formatted every windowSeconds (a few hundred bytes, logger-only).
// Allocates only at start-up and per window; the per-frame path copies a struct into an array.
using System.IO;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;

namespace StageFlying.Diagnostics
{
    public sealed class FrameTimingLogger : MonoBehaviour
    {
        [SerializeField] float windowSeconds = 2f;

        const int Capacity = 1024;
        readonly double[] _gpu = new double[Capacity];
        readonly double[] _cpu = new double[Capacity];
        readonly FrameTiming[] _one = new FrameTiming[1];
        int _n;
        float _windowStart, _runUntil = float.PositiveInfinity;
        bool _quitAtEnd;
        StreamWriter _writer;
        ProfilerRecorder _gcAlloc, _gfxMem;
        long _gcBytes;
        int _allocFrames;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (!StageArgs.Has("-sfPerfLog")) return;
            var go = new GameObject("_FrameTimingLogger");
            DontDestroyOnLoad(go);
            var logger = go.AddComponent<FrameTimingLogger>();
            if (StageArgs.TryFloat("-sfPerfSeconds", out float secs)) logger._runUntil = secs;
            logger._quitAtEnd = StageArgs.Has("-sfPerfQuit");
        }

        void Start()
        {
            string path = Path.Combine(Application.persistentDataPath, "frame_timing.csv");
            _writer = new StreamWriter(path, false) { AutoFlush = true };
            _gcAlloc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            _gfxMem = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Gfx Used Memory");
            _writer.WriteLine($"# {SystemInfo.graphicsDeviceName} | {Screen.width}x{Screen.height} | Quality={QualitySettings.names[QualitySettings.GetQualityLevel()]} | vSync={QualitySettings.vSyncCount} | targetFrameRate={Application.targetFrameRate} | api={SystemInfo.graphicsDeviceType} | gcCounter={_gcAlloc.Valid} | stress={StageArgs.Has("-sfStress")} | probe={StageArgs.Has("-sfLatencyProbe")}");
            _writer.WriteLine("t_s,frames,fps,gpu_med_ms,gpu_p90_ms,gpu_max_ms,cpu_med_ms,cpu_p90_ms,gc_alloc_kb,alloc_frames,mono_heap_mb,gc_count,gfx_mb");
            Debug.Log("[StageFlying] FrameTimingLogger -> " + path);
            _windowStart = Time.realtimeSinceStartup;
        }

        void Update()
        {
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, _one) > 0 && _n < Capacity)
            {
                _gpu[_n] = _one[0].gpuFrameTime;
                _cpu[_n] = _one[0].cpuFrameTime;
                _n++;
            }
            if (_gcAlloc.Valid)
            {
                long b = _gcAlloc.LastValue;
                _gcBytes += b;
                if (b > 0) _allocFrames++;
            }

            float now = Time.realtimeSinceStartup;
            if (now - _windowStart < windowSeconds) return;
            if (_n > 0)
            {
                float fps = _n / (now - _windowStart);
                System.Array.Sort(_gpu, 0, _n);
                System.Array.Sort(_cpu, 0, _n);
                int p90 = Mathf.Min(_n - 1, (int)(_n * 0.9f));
                _writer.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0:F1},{1},{2:F1},{3:F2},{4:F2},{5:F2},{6:F2},{7:F2},{8:F1},{9},{10:F2},{11},{12:F0}",
                    now, _n, fps, _gpu[_n / 2], _gpu[p90], _gpu[_n - 1], _cpu[_n / 2], _cpu[p90],
                    _gcAlloc.Valid ? _gcBytes / 1024.0 : -1.0, _gcAlloc.Valid ? _allocFrames : -1,
                    Profiler.GetMonoUsedSizeLong() / 1048576.0, System.GC.CollectionCount(0),
                    _gfxMem.Valid ? _gfxMem.LastValue / 1048576.0 : -1.0));
            }
            _n = 0;
            _gcBytes = 0;
            _allocFrames = 0;
            _windowStart = now;
            if (!_spoutReported && now > 6f) ReportSpout();
            if (now >= _runUntil && _quitAtEnd) Application.Quit();
        }

        bool _spoutReported;

        /// <summary>One-off: which Spout senders this process publishes (proves the Spout path in a build).</summary>
        void ReportSpout()
        {
            _spoutReported = true;
            var names = Klak.Spout.SpoutManager.GetSourceNames();
            var sb = new System.Text.StringBuilder("# spout sources: [");
            sb.Append(string.Join(", ", names)).Append("] senders:");
            foreach (var s in FindObjectsByType<Klak.Spout.SpoutSender>(FindObjectsSortMode.None))
                sb.Append($" {s.spoutName}(enabled={s.isActiveAndEnabled}, method={s.captureMethod}, tex={(s.sourceTexture ? s.sourceTexture.width + "x" + s.sourceTexture.height : "null")})");
            sb.Append($" | api={SystemInfo.graphicsDeviceType}");
            _writer.WriteLine(sb.ToString());
            Debug.Log("[StageFlying] " + sb);
        }

        void OnDestroy()
        {
            _writer?.Dispose();
            _gcAlloc.Dispose();
            _gfxMem.Dispose();
        }
    }
}
