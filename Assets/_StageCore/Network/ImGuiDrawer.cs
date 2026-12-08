// IMGUI allocates every frame (GUIUtility.BeginGUI, ~0.7 KB) as soon as ANY enabled component
// has an OnGUI method, even one that returns immediately (found by the Phase 5 profiler audit).
// Debug overlays therefore draw through this helper, which is enabled only while visible.
using System;
using UnityEngine;

namespace StageFlying
{
    public sealed class ImGuiDrawer : MonoBehaviour
    {
        Action _draw;

        /// <summary>Adds a disabled drawer to go (Play Mode only). Toggle it with .enabled.</summary>
        public static ImGuiDrawer Attach(GameObject go, Action draw)
        {
            var d = go.AddComponent<ImGuiDrawer>();
            d.hideFlags = HideFlags.HideAndDontSave;
            d._draw = draw;
            d.enabled = false;
            return d;
        }

        void OnGUI() => _draw?.Invoke();
    }
}
