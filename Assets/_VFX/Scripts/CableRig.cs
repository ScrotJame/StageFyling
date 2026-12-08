// Virtual flying cable: a 0.8 mm steel line from the grid trolley straight down to the
// performer's harness. Used to judge how well the CableDust particles hide a real cable.
using UnityEngine;

namespace StageFlying.VFX
{
    [ExecuteAlways]
    public sealed class CableRig : MonoBehaviour
    {
        [SerializeField] Transform performer;
        [SerializeField] Transform cableMesh;            // unit cylinder (height 2, radius 0.5)
        [SerializeField] float gridHeight = 8f;          // trolley height above the stage floor (world Y of stage + this)
        [SerializeField] float harnessOffset = 0.25f;    // attach point on the performer's back, from the pivot
        [SerializeField] float diameter = 0.0008f;       // 0.8 mm

        public Vector3 Top { get; private set; }
        public Vector3 Bottom { get; private set; }

        void LateUpdate()
        {
            if (!performer) return;
            // Harness on the back (body +Y): above the pivot when lying, behind the back when
            // upright. Never below the pivot (belly up): the line would cross the body.
            Vector3 back = performer.up;
            back.y = Mathf.Max(back.y, 0f);
            Bottom = performer.position + back * harnessOffset;
            float floorY = transform.parent ? transform.parent.position.y : 0f;
            Top = new Vector3(Bottom.x, floorY + gridHeight, Bottom.z);
            if (!cableMesh) return;
            float len = Mathf.Max(0.01f, Top.y - Bottom.y);
            cableMesh.SetPositionAndRotation((Top + Bottom) * 0.5f, Quaternion.identity);
            cableMesh.localScale = new Vector3(diameter, len * 0.5f, diameter);
        }
    }
}
