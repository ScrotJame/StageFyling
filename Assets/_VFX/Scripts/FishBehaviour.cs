// A fish-school behaviour preset (Create > StageFlying > Fish Behaviour), bound to a gesture
// name in FishBoids "Gesture bindings". Every behaviour is one of two building blocks that
// FishBoids.compute knows:
//   Ring: fish take a ring around the performer's silhouette and move with the performer
//         (gather = thick ring, milling both ways; orbit = thin ring, all one way, fast).
//   Flow: the whole school swims one way (a swipe direction, a fixed direction, the
//         performer's travel direction) or radially (scatter away from / rush to the performer).
// New looks are new assets with other numbers; only a new building block needs shader code.
// Bound to a POSE it runs while the pose is held; bound to an EVENT it runs for Duration.
using UnityEngine;

namespace StageFlying.VFX
{
    [CreateAssetMenu(menuName = "StageFlying/Fish Behaviour", fileName = "FishBehaviour")]
    public sealed class FishBehaviour : ScriptableObject
    {
        public enum Movement { Ring, Flow }

        public enum FlowDirection
        {
            /// <summary>The event's direction (e.g. the swipe). A pose has none: the school keeps its last flow direction.</summary>
            EventDirection,
            /// <summary>Fixed Direction below, in the FishBoids object's local space.</summary>
            Fixed,
            /// <summary>Where the performer is flying (the last direction is kept while the performer hovers).</summary>
            PerformerVelocity,
            /// <summary>Every fish away from the performer's silhouette (scatter).</summary>
            AwayFromPerformer,
            /// <summary>Every fish toward the performer's silhouette (stops about Arrive Radius from it).</summary>
            TowardPerformer,
        }

        public Movement movement = Movement.Ring;

        [Header("Ring (around the performer)")]
        [Tooltip("Ring radius (m) at the performer's depth (scaled along the sight line, so it rings the silhouette on the wall).")]
        public float ringRadius = 1.5f;
        [Tooltip("Ring thickness as a fraction of the radius (+-).")]
        [Range(0f, 0.9f)] public float ringThickness = 0.5f;
        [Tooltip("Speed along the ring (m/s at the radius and the performer's depth).")]
        public float ringSpeed = 0.7f;
        [Tooltip("0 = fish mill both ways, 1 = everybody turns the same way, -1 = the same way, reversed.")]
        [Range(-1f, 1f)] public float ringOneWay;
        [Tooltip("World z the school gathers at (behind the flight plane; nearer = bigger, less haze).")]
        public float ringDepth = 2.6f;
        [Tooltip("How fast fish move to Ring Depth (1/s).")]
        public float ringDepthPull = 0.6f;
        [Tooltip("How hard fish steer to their ring (1/s).")]
        public float ringSteer = 3f;
        [Tooltip("Top speed (m/s), so the school keeps up with a moving performer.")]
        public float ringMaxSpeed = 6f;

        [Header("Flow (the school swims one way)")]
        public FlowDirection flowDirection = FlowDirection.EventDirection;
        [Tooltip("Used by Fixed: direction in the FishBoids object's local space.")]
        public Vector3 fixedDirection = Vector3.right;
        [Tooltip("Swim speed (m/s).")]
        public float flowSpeed = 3.5f;
        [Tooltip("How hard fish steer to the flow (1/s).")]
        public float flowSteer = 3f;
        [Tooltip("Fish stop pushing on when this far (fraction of the box half-size) along the flow, so the school " +
                 "arrives at that side and mills there instead of piling on the wall.")]
        [Range(0.3f, 1f)] public float flowEdge = 0.8f;
        [Tooltip("TowardPerformer: fish stop pushing this close (m at the performer's depth).")]
        public float arriveRadius = 1.2f;

        [Header("Timing")]
        [Tooltip("Seconds to blend in.")]
        public float blendIn = 0.5f;
        [Tooltip("Seconds to blend out.")]
        public float blendOut = 0.5f;
        [Tooltip("Bound to an EVENT: seconds it runs (then blends out). Bound to a pose: runs while the pose is held.")]
        public float duration = 4f;

        void OnValidate()
        {
            ringRadius = Mathf.Max(0.05f, ringRadius);
            ringSteer = Mathf.Max(0f, ringSteer);
            ringMaxSpeed = Mathf.Max(0.1f, ringMaxSpeed);
            flowSpeed = Mathf.Max(0f, flowSpeed);
            flowSteer = Mathf.Max(0f, flowSteer);
            arriveRadius = Mathf.Max(0f, arriveRadius);
            blendIn = Mathf.Max(0.01f, blendIn);
            blendOut = Mathf.Max(0.01f, blendOut);
            duration = Mathf.Max(0f, duration);
        }
    }
}
