// Start-up settings for the Standalone build (Phase 5) plus the command-line helpers the
// diagnostics use. Nothing here runs per frame.
//
//   -sfFps N        frame cap. Default 60 (vSync off, Application.targetFrameRate = 60): the
//                   operator monitor on this laptop runs at 144 Hz, so vSync alone would render
//                   144 fps and waste GPU time the LED output does not need.
//                   0 = uncapped, -1 = follow vSync (old behaviour).
//   -sfStress       every VFX system at its maximum count (fish 1024, particle fields at capacity).
//   -sfHud          show the IMGUI tracking HUD at start (hidden by default in the build: it allocates).
// Editor Play Mode keeps the Editor's own settings (no frame cap) unless the flags are set in
// StageArgs.EditorOverride for a test.
using System;
using System.Globalization;
using StageFlying.VFX;
using UnityEngine;

namespace StageFlying
{
    public static class StageArgs
    {
        static string[] _args;

        /// <summary>Extra flags for Editor tests (the Editor command line is not the game's).</summary>
        public static string[] EditorOverride = Array.Empty<string>();

        static string[] Args
        {
            get
            {
                if (_args == null) _args = Environment.GetCommandLineArgs();
                return Application.isEditor ? EditorOverride : _args;
            }
        }

        public static bool Has(string flag) => Array.IndexOf(Args, flag) >= 0;

        public static bool TryFloat(string flag, out float value)
        {
            var a = Args;
            int i = Array.IndexOf(a, flag);
            value = 0f;
            return i >= 0 && i + 1 < a.Length &&
                   float.TryParse(a[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }

    public static class StageRuntime
    {
        public static int FrameCap { get; private set; } = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void ApplyFrameCap()
        {
            if (Application.isEditor && !StageArgs.Has("-sfFps")) return;
            int fps = 60;
            if (StageArgs.TryFloat("-sfFps", out float v)) fps = Mathf.RoundToInt(v);
            if (fps > 0)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = fps;
            }
            else if (fps == 0)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
            }
            else
            {
                QualitySettings.vSyncCount = 1;
                Application.targetFrameRate = -1;
            }
            FrameCap = fps;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void ApplyStress()
        {
            if (!StageArgs.Has("-sfStress")) return;
            foreach (var f in UnityEngine.Object.FindObjectsByType<FishBoids>(FindObjectsSortMode.None))
                f.Count = 1024;
            foreach (var p in UnityEngine.Object.FindObjectsByType<ParticleField>(FindObjectsSortMode.None))
                p.Count = p.Capacity > 0 ? p.Capacity : 16384;
            Debug.Log("[StageFlying] -sfStress: all VFX at maximum count");
        }
    }
}
