// Maps normalised tracker space [-1, 1]^3 onto the virtual stage volume (default 12 x 8 x 6 m).
// Place it on the "Stage" root; the stage floor centre is the transform position.
// Projector mode (Level 2): see ProjectorMode; the same mapping feeds PerformerMotion and HandsMotion.
using UnityEngine;

namespace StageFlying
{
    [ExecuteAlways]
    public sealed class StageCoordinateMapper : MonoBehaviour
    {
        [Tooltip("Stage volume in metres: width (X), height (Y), depth (Z).")]
        public Vector3 stageSize = new Vector3(12f, 8f, 6f);

        [Tooltip("Keeps the performer this far (m) inside the stage walls, floor and grid.")]
        public float margin = 0.5f;

        [Tooltip("Per-axis sign/gain applied before mapping (use -1 to flip an axis).")]
        public Vector3 axisGain = Vector3.one;

        [Tooltip("Extra rotation applied to tracked orientation (sensor mounting offset), degrees.")]
        public Vector3 rotationOffset;

        [Header("Projector mode (Level 2, set by ProjectorMode at runtime)")]
        [Tooltip("Map normalised x, y onto projectorCamera's view (-1 / +1 = image edges) on a plane projectorDepth ahead; z is ignored.")]
        public bool projectorMode;
        public Camera projectorCamera;
        [Tooltip("Distance (m) along projectorCamera's forward axis of the plane the points are placed on.")]
        public float projectorDepth = 10f;

        /// <summary>Normalised x, y are clamped to +-this in projector mode (slightly past the image edge).</summary>
        public const float ProjectorLimit = 1.1f;

        bool Projecting => projectorMode && projectorCamera;

        public static StageCoordinateMapper Instance { get; private set; }

        void OnEnable() => Instance = this;
        void OnDisable() { if (Instance == this) Instance = null; }

        /// <summary>Stage-local position (m) for a normalised sample. Floor = y 0.</summary>
        public Vector3 NormalisedToLocal(Vector3 n)
        {
            if (Projecting) return transform.InverseTransformPoint(ProjectorWorld(n));
            n = Vector3.Scale(n, axisGain);
            n.x = Mathf.Clamp(n.x, -1f, 1f);
            n.y = Mathf.Clamp(n.y, -1f, 1f);
            n.z = Mathf.Clamp(n.z, -1f, 1f);
            Vector3 half = stageSize * 0.5f - Vector3.one * margin;
            return new Vector3(n.x * half.x, margin + (n.y * 0.5f + 0.5f) * (stageSize.y - 2f * margin), n.z * half.z);
        }

        public Vector3 NormalisedToWorld(Vector3 n) =>
            Projecting ? ProjectorWorld(n) : transform.TransformPoint(NormalisedToLocal(n));

        /// <summary>Projector mode: normalised (x, y) -> the world point seen at that spot of projectorCamera's image.</summary>
        Vector3 ProjectorWorld(Vector3 n)
        {
            float x = Mathf.Clamp(n.x * axisGain.x, -ProjectorLimit, ProjectorLimit);
            float y = Mathf.Clamp(n.y * axisGain.y, -ProjectorLimit, ProjectorLimit);
            return projectorCamera.ViewportToWorldPoint(new Vector3(x * 0.5f + 0.5f, y * 0.5f + 0.5f, projectorDepth));
        }

        public Quaternion EulerToWorld(float pitch, float yaw, float roll) =>
            transform.rotation * Quaternion.Euler(rotationOffset) * Quaternion.Euler(pitch, yaw, roll);

        public Vector3 WorldCenter => transform.TransformPoint(new Vector3(0f, stageSize.y * 0.5f, 0f));

        void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.6f);
            Gizmos.DrawWireCube(new Vector3(0f, stageSize.y * 0.5f, 0f), stageSize);
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.4f);
            Gizmos.DrawWireCube(new Vector3(0f, stageSize.y * 0.5f, 0f), stageSize - Vector3.one * (2f * margin));
        }
    }
}
