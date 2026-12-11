// LED wall camera rig (live circus: one output layer, no foreground scrim).
//
//   Cam_LED : renders the virtual world from the audience sweet spot -> RT_LED -> Spout "StageFlying_LED"
//
// The real performer flies in front of the LED wall. Content that is virtually *in front of*
// the performer would still be drawn on the wall behind them and be hidden by their body,
// which breaks the depth illusion. So by default the near plane sits just behind the
// performer's flight plane (stage-local z = planeZ, + backGap). Turn clipAtFlightPlane off
// to put the whole volume on the wall.
// Clip distances are measured along the camera forward axis, as Unity clip planes are.
using UnityEngine;
using UnityEngine.InputSystem;

namespace StageFlying.Cameras
{
    [ExecuteAlways, DefaultExecutionOrder(100)]
    public sealed class StageCameraRig : MonoBehaviour
    {
        [SerializeField] Camera ledCamera;

        [Header("Near plane at the performer's flight plane")]
        [SerializeField] bool clipAtFlightPlane = true;
        [Tooltip("Stage root; the flight plane is stage-local z = planeZ.")]
        [SerializeField] Transform stage;
        [SerializeField] float planeZ = 0f;
        [Tooltip("Move the plane with the tracked performer depth instead of keeping it at planeZ.")]
        [SerializeField] bool followPerformerDepth = false;
        [SerializeField] float followSmoothing = 6f;
        [Tooltip("Near plane = flight plane + backGap (m).")]
        [SerializeField, Range(0f, 2f)] float backGap = 0.3f;
        [SerializeField] float near = 0.1f;
        [SerializeField] float far = 200f;

        [Header("Rehearsal overlay")]
        [SerializeField] bool showThumbnail = false;
        [SerializeField] Key toggleThumbnailKey = Key.F3;

        float _planeDepth = float.NaN;
        ImGuiDrawer _thumbDrawer;

        public Camera LedCamera => ledCamera;
        /// <summary>Distance (m) from the lens to the flight plane along the camera forward axis.</summary>
        public float FlightPlaneDistance { get; private set; }
        public bool ClipAtFlightPlane { get => clipAtFlightPlane; set => clipAtFlightPlane = value; }
        public float BackGap { get => backGap; set => backGap = Mathf.Max(0f, value); }
        public bool FollowPerformerDepth { get => followPerformerDepth; set => followPerformerDepth = value; }

        void LateUpdate()
        {
            if (!ledCamera) return;

            if (Application.isPlaying && Keyboard.current != null && Keyboard.current[toggleThumbnailKey].wasPressedThisFrame)
                showThumbnail = !showThumbnail;
            if (Application.isPlaying)
            {
                if (!_thumbDrawer) _thumbDrawer = ImGuiDrawer.Attach(gameObject, DrawThumbnail);
                if (_thumbDrawer.enabled != showThumbnail) _thumbDrawer.enabled = showThumbnail;
            }

            float targetZ = planeZ;
            if (followPerformerDepth && PerformerState.Valid)
                targetZ = stage ? stage.InverseTransformPoint(PerformerState.Position).z : PerformerState.Position.z;
            if (float.IsNaN(_planeDepth) || !Application.isPlaying) _planeDepth = targetZ;
            else _planeDepth = Mathf.Lerp(_planeDepth, targetZ, 1f - Mathf.Exp(-followSmoothing * Time.deltaTime));

            float d = DistanceToPlane(_planeDepth);
            FlightPlaneDistance = d;

            ledCamera.nearClipPlane = clipAtFlightPlane ? Mathf.Max(near, d + backGap) : near;
            ledCamera.farClipPlane = Mathf.Max(ledCamera.nearClipPlane + 1f, far);
        }

        /// <summary>Distance (m) along Cam_LED's forward axis to the flight plane at its resting depth (planeZ), ignoring followPerformerDepth.</summary>
        public float RestingFlightPlaneDistance() => ledCamera ? DistanceToPlane(planeZ) : 0f;

        float DistanceToPlane(float planeDepth)
        {
            Vector3 planePoint = stage ? stage.TransformPoint(new Vector3(0f, 0f, planeDepth)) : new Vector3(0f, 0f, planeDepth);
            Vector3 planeNormal = stage ? stage.forward : Vector3.forward;
            Transform t = ledCamera.transform;
            float denom = Vector3.Dot(t.forward, planeNormal);
            return Mathf.Abs(denom) > 1e-3f
                ? Vector3.Dot(planePoint - t.position, planeNormal) / denom
                : Vector3.Dot(planePoint - t.position, t.forward);
        }

        void OnDestroy() { if (_thumbDrawer) Destroy(_thumbDrawer); }

        void DrawThumbnail()
        {
            if (!showThumbnail || !ledCamera || !ledCamera.targetTexture) return;
            const float w = 320f, h = 180f, pad = 8f;
            float x = Screen.width - w - pad;
            GUI.Box(new Rect(x - 2, pad - 2, w + 4, h + 4), GUIContent.none);
            GUI.DrawTexture(new Rect(x, pad, w, h), ledCamera.targetTexture, ScaleMode.ScaleToFit, false);
            GUI.Label(new Rect(x + 4, pad + 2, w, 20), "RT_LED");
        }
    }
}
