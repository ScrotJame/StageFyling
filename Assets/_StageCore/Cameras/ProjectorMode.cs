// Projector demo mode (Level 2):  StageFlying.exe -sfProjector
// The real performer stands in front of the projection wall, tracked by
// PythonTracker_CPU/tracker_stage_projector.py, whose normalised [-1, 1] coordinates are the
// edges of the projected image. When the flag is set this component, once at start:
//   - switches StageCoordinateMapper to the screen mapping (x, y -> Cam_LED viewport, on a plane
//     just behind the flight plane / near clip), so PerformerMotion and HandsMotion line up 1:1
//   - keeps Cam_LED's clip plane fixed (followPerformerDepth off: the mapping depends on it)
//   - hides the virtual flyer (proxy renderers) and the cable rig; the invisible performer
//     position still drives the VFX
//   - makes PerformerMotion follow the tracker only (no MathFlightPilot), upright
//   - makes the asteroid hand fields follow Cam_LED's line of sight
// Without the flag nothing changes (Level 1 behaviour). Editor: tick forceInEditor or put the
// flag in StageArgs.EditorOverride.
using StageFlying.VFX;
using UnityEngine;

namespace StageFlying.Cameras
{
    [DefaultExecutionOrder(-120)] // before OscPerformerReceiver (-100), HandsMotion (-45), PerformerMotion
    public sealed class ProjectorMode : MonoBehaviour
    {
        public const string Flag = "-sfProjector";

        [SerializeField] bool forceInEditor;
        [SerializeField] StageCoordinateMapper mapper;
        [SerializeField] StageCameraRig rig;
        [SerializeField] PerformerMotion performer;
        [SerializeField, Tooltip("Renderers of the virtual flyer, hidden in projector mode.")]
        Renderer[] hideRenderers = new Renderer[0];
        [SerializeField, Tooltip("Objects deactivated in projector mode (CableRig).")]
        GameObject[] hideObjects = new GameObject[0];
        [SerializeField] AsteroidField asteroids;
        [SerializeField, Tooltip("Mapping plane distance behind the flight plane (m). Must exceed the rig's back gap (near plane).")]
        float depthBehindFlightPlane = 0.5f;

        /// <summary>True while projector mode is applied.</summary>
        public static bool Active { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active = false;

        public void Configure(StageCoordinateMapper mapper, StageCameraRig rig, PerformerMotion performer,
                              Renderer[] hideRenderers, GameObject[] hideObjects, AsteroidField asteroids)
        {
            this.mapper = mapper;
            this.rig = rig;
            this.performer = performer;
            this.hideRenderers = hideRenderers ?? new Renderer[0];
            this.hideObjects = hideObjects ?? new GameObject[0];
            this.asteroids = asteroids;
        }

        void Awake()
        {
            if (StageArgs.Has(Flag) || (Application.isEditor && forceInEditor)) Apply();
        }

        void OnDestroy()
        {
            if (Active) Revert();
        }

        public void Apply()
        {
            if (!mapper || !rig || !rig.LedCamera)
            {
                Debug.LogError("[StageFlying] ProjectorMode: mapper / camera rig / Cam_LED missing, projector mode NOT applied");
                return;
            }
            rig.FollowPerformerDepth = false;
            mapper.projectorCamera = rig.LedCamera;
            mapper.projectorDepth = rig.RestingFlightPlaneDistance() + Mathf.Max(depthBehindFlightPlane, rig.BackGap + 0.05f);
            mapper.projectorMode = true;
            if (performer)
            {
                performer.Source = PerformerMotion.FlightSource.TrackerOnly;
                performer.AttitudeMode = PerformerMotion.Attitude.Upright;
            }
            foreach (var r in hideRenderers) if (r) r.enabled = false;
            foreach (var go in hideObjects) if (go) go.SetActive(false);
            if (asteroids) asteroids.UseViewRayHands = true;
            Active = true;
            Debug.Log($"[StageFlying] Projector mode on: mapping plane {mapper.projectorDepth:F2} m from Cam_LED");
        }

        /// <summary>Undo Apply (tests, or the component being destroyed).</summary>
        public void Revert()
        {
            if (mapper) mapper.projectorMode = false;
            foreach (var r in hideRenderers) if (r) r.enabled = true;
            foreach (var go in hideObjects) if (go) go.SetActive(true);
            if (asteroids) asteroids.UseViewRayHands = false;
            Active = false;
        }
    }
}
