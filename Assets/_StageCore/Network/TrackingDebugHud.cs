// Small IMGUI overlay for desk testing: tracker state, packet rate, frame time.
// Toggle with F1 (hidden at start in the build unless -sfHud). Only drawn on the main Game view (never into Spout render textures).
using UnityEngine;
using UnityEngine.InputSystem;

namespace StageFlying
{
    public sealed class TrackingDebugHud : MonoBehaviour
    {
        [SerializeField] PerformerMotion motion;
        [SerializeField] bool visible = true;

        float _smoothedDt = 1f / 60f;
        GUIStyle _style;
        ImGuiDrawer _drawer;

        void Awake()
        {
            // The HUD allocates (IMGUI): hidden by default in the build, -sfHud shows it.
            if (!Application.isEditor) visible = StageArgs.Has("-sfHud");
            _drawer = ImGuiDrawer.Attach(gameObject, Draw);
        }

        void OnDisable() { if (_drawer) _drawer.enabled = false; }
        void OnDestroy() { if (_drawer) Destroy(_drawer); }

        void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame) visible = !visible;
            _smoothedDt = Mathf.Lerp(_smoothedDt, Time.unscaledDeltaTime, 0.05f);
            if (_drawer && _drawer.enabled != visible) _drawer.enabled = visible;
        }

        void Draw()
        {
            if (!visible) return;
            if (!motion) motion = FindFirstObjectByType<PerformerMotion>();
            _style ??= new GUIStyle(GUI.skin.label) { fontSize = 14, richText = true };

            var rx = motion ? motion.Receiver : null;
            string src = motion == null ? "no PerformerMotion"
                : motion.UsingTracker ? "<color=#5f5>OSC tracker</color>"
                : motion.HasTrackerPose ? "<color=#f85>tracker lost (holding pose)</color>"
                : "<color=#fc5>waiting for tracker (rest pose)</color>";
            string osc = rx ? $"udp:{rx.Port}  {rx.PacketRate:0} msg/s" : "no receiver";
            Vector3 p = PerformerState.Position, v = PerformerState.Velocity;
            string att = motion ? motion.AttitudeMode.ToString() : "-";

            GUI.Box(new Rect(8, 8, 330, 150), GUIContent.none);
            GUI.Label(new Rect(16, 12, 320, 148),
                $"<b>StageFlying PoC</b>   {1f / _smoothedDt:0} fps ({_smoothedDt * 1000f:0.0} ms)\n" +
                $"source: {src}\nOSC: {osc}\n" +
                $"pos  {p.x,6:0.00} {p.y,6:0.00} {p.z,6:0.00} m\n" +
                $"vel  {v.magnitude,5:0.00} m/s   pitch {PerformerState.Pitch,5:0}°   [F1]\n" +
                $"upright {PerformerState.Uprightness,4:0.00}   attitude {att} [T]\n" +
                $"fish gesture: {PerformerState.Gesture}", _style);
        }
    }
}
