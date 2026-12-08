// Opt-in latency probe (Phase 5):  StageFlying.exe -sfLatencyProbe
// After Cam_LED has rendered, three 64x64 patches are copied into the bottom-left corner of
// RT_LED, so they travel the real output path (RT_LED -> KlakSpout -> receiver):
//   patch 0 (x   0..63)  white when the newest RAW OSC sample has x > 0 (receiver, unfiltered)
//   patch 1 (x  64..127) white when the FILTERED performer (PerformerState) is right of centre
//   patch 2 (x 128..191) toggles every rendered frame (frame delivery check)
// PythonTracker_CPU/latency_probe.py steps the OSC x between -0.6 and +0.6 and times, through a
// Spout receiver, how long each patch takes to flip: OSC -> Unity -> render -> Spout latency
// (patch 0) and the same plus the One-Euro filter response (patch 1).
// Never enable for a show: the patches are visible on the LED wall.
using UnityEngine;
using UnityEngine.Rendering;

namespace StageFlying.Diagnostics
{
    public sealed class LatencyProbe : MonoBehaviour
    {
        const int Patch = 64;

        Camera _led;
        OscPerformerReceiver _rx;
        Texture2D _white, _black;
        bool _raw, _filtered, _toggle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (!StageArgs.Has("-sfLatencyProbe")) return;
            var go = new GameObject("_LatencyProbe");
            DontDestroyOnLoad(go);
            go.AddComponent<LatencyProbe>();
        }

        void Start()
        {
            foreach (var c in FindObjectsByType<Camera>(FindObjectsSortMode.None))
                if (c.name == "Cam_LED") _led = c;
            _rx = FindFirstObjectByType<OscPerformerReceiver>();
            _white = MakeTexture(Color.white);
            _black = MakeTexture(Color.black);
            RenderPipelineManager.endContextRendering += OnEndContext;
            Debug.Log($"[StageFlying] LatencyProbe on (Cam_LED={(_led ? _led.targetTexture.name : "missing")})");
        }

        void OnDestroy()
        {
            RenderPipelineManager.endContextRendering -= OnEndContext;
            Destroy(_white);
            Destroy(_black);
        }

        static Texture2D MakeTexture(Color c)
        {
            // Linear RGBA32 = R8G8B8A8_UNorm, the same format as RT_LED (CopyTexture needs a match).
            var t = new Texture2D(Patch, Patch, TextureFormat.RGBA32, false, true);
            var px = new Color32[Patch * Patch];
            Color32 c32 = c;
            for (int i = 0; i < px.Length; i++) px[i] = c32;
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        void LateUpdate()
        {
            // Sample the state the frame is rendered with (PerformerMotion ran in Update).
            if (_rx && _rx.TryGetSample(int.MinValue, out var s)) _raw = s.position.x > 0f;
            _filtered = PerformerState.Position.x > 0f;
            _toggle = !_toggle;
        }

        void OnEndContext(ScriptableRenderContext ctx, System.Collections.Generic.List<Camera> cams)
        {
            if (!_led || !cams.Contains(_led)) return;
            var rt = _led.targetTexture;
            if (!rt) return;
            var cmd = CommandBufferPool.Get("LatencyProbe");
            cmd.CopyTexture(_raw ? _white : _black, 0, 0, 0, 0, Patch, Patch, rt, 0, 0, 0, 0);
            cmd.CopyTexture(_filtered ? _white : _black, 0, 0, 0, 0, Patch, Patch, rt, 0, 0, Patch, 0);
            cmd.CopyTexture(_toggle ? _white : _black, 0, 0, 0, 0, Patch, Patch, rt, 0, 0, 2 * Patch, 0);
            ctx.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
            ctx.Submit();
        }
    }
}
