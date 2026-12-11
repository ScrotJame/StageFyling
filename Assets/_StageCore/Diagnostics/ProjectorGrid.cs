// Opt-in projector alignment grid (Level 2):  StageFlying.exe -sfProjector -sfProjectorGrid
// After Cam_LED has rendered, marks are copied into RT_LED so they travel the real output path
// (RT_LED -> Spout -> OBS -> projector):
//   white L-shaped marks in the four image corners (normalised (+-1, +-1)), a white cross at (0, 0)
//   a cyan square at the left hand, a magenta square at the right hand (through the same
//   StageCoordinateMapper projector mapping the VFX use)
// Use: 5-point touch test (hands on the tape corners -> squares inside the marks) and aiming the
// projector at the tape frame. Never enable for a show: the marks are on the wall.
// Same drawing technique as LatencyProbe (CopyTexture after the frame, no OnGUI, no per-frame allocation).
using System.Collections.Generic;
using StageFlying.Cameras;
using UnityEngine;
using UnityEngine.Rendering;

namespace StageFlying.Diagnostics
{
    public sealed class ProjectorGrid : MonoBehaviour
    {
        public const string Flag = "-sfProjectorGrid";
        const int Len = 48, Thick = 4, Dot = 20;

        Camera _led;
        Texture2D _white, _cyan, _magenta;
        Vector2Int _left, _right;
        bool _hasLeft, _hasRight;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (!StageArgs.Has(Flag)) return;
            if (!ProjectorMode.Active)
            {
                Debug.LogWarning("[StageFlying] -sfProjectorGrid needs -sfProjector: grid off");
                return;
            }
            var go = new GameObject("_ProjectorGrid");
            DontDestroyOnLoad(go);
            go.AddComponent<ProjectorGrid>();
        }

        void Start()
        {
            foreach (var c in FindObjectsByType<Camera>(FindObjectsSortMode.None))
                if (c.name == "Cam_LED") _led = c;
            _white = MakeTexture(Color.white, Len);
            _cyan = MakeTexture(Color.cyan, Dot);
            _magenta = MakeTexture(Color.magenta, Dot);
            RenderPipelineManager.endContextRendering += OnEndContext;
            Debug.Log($"[StageFlying] ProjectorGrid on (Cam_LED={(_led && _led.targetTexture ? _led.targetTexture.name : "missing")})");
        }

        void OnDestroy()
        {
            RenderPipelineManager.endContextRendering -= OnEndContext;
            Destroy(_white);
            Destroy(_cyan);
            Destroy(_magenta);
        }

        static Texture2D MakeTexture(Color c, int size)
        {
            // Linear RGBA32 = R8G8B8A8_UNorm, the same format as RT_LED (CopyTexture needs a match).
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            var px = new Color32[size * size];
            Color32 c32 = c;
            for (int i = 0; i < px.Length; i++) px[i] = c32;
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        void LateUpdate()
        {
            var rt = _led ? _led.targetTexture : null;
            if (!rt) return;
            _hasLeft = HandPixel(HandsState.Left, rt, out _left);
            _hasRight = HandPixel(HandsState.Right, rt, out _right);
        }

        bool HandPixel(in HandInfo h, RenderTexture rt, out Vector2Int px)
        {
            px = default;
            if (!HandsState.Valid || !h.Tracked) return false;
            Vector3 v = _led.WorldToViewportPoint(h.Position);
            if (v.z <= 0f) return false;
            px = new Vector2Int(Mathf.RoundToInt(v.x * rt.width) - Dot / 2, Mathf.RoundToInt(v.y * rt.height) - Dot / 2);
            return true;
        }

        void OnEndContext(ScriptableRenderContext ctx, List<Camera> cams)
        {
            if (!_led || !cams.Contains(_led)) return;
            var rt = _led.targetTexture;
            if (!rt) return;
            int w = rt.width, h = rt.height;
            var cmd = CommandBufferPool.Get("ProjectorGrid");
            // Corners: one horizontal and one vertical bar each, pointing inwards (y = 0 is the bottom row, as in LatencyProbe).
            Bar(cmd, rt, 0, 0, Len, Thick);              Bar(cmd, rt, 0, 0, Thick, Len);
            Bar(cmd, rt, w - Len, 0, Len, Thick);        Bar(cmd, rt, w - Thick, 0, Thick, Len);
            Bar(cmd, rt, 0, h - Thick, Len, Thick);      Bar(cmd, rt, 0, h - Len, Thick, Len);
            Bar(cmd, rt, w - Len, h - Thick, Len, Thick); Bar(cmd, rt, w - Thick, h - Len, Thick, Len);
            // Centre cross.
            Bar(cmd, rt, w / 2 - Len / 2, h / 2 - Thick / 2, Len, Thick);
            Bar(cmd, rt, w / 2 - Thick / 2, h / 2 - Len / 2, Thick, Len);
            if (_hasLeft) Square(cmd, rt, _cyan, _left);
            if (_hasRight) Square(cmd, rt, _magenta, _right);
            ctx.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
            ctx.Submit();
        }

        void Bar(CommandBuffer cmd, RenderTexture rt, int x, int y, int bw, int bh) =>
            cmd.CopyTexture(_white, 0, 0, 0, 0, bw, bh, rt, 0, 0, x, y);

        static void Square(CommandBuffer cmd, RenderTexture rt, Texture2D tex, Vector2Int p)
        {
            int x = Mathf.Clamp(p.x, 0, rt.width - Dot), y = Mathf.Clamp(p.y, 0, rt.height - Dot);
            cmd.CopyTexture(tex, 0, 0, 0, 0, Dot, Dot, rt, 0, 0, x, y);
        }
    }
}
