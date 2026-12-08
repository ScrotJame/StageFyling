// Phase 5 zero-allocation audit. In Play Mode (mock sender running):
//   StageFlyingProfiling.Begin();   ... let it run a few hundred frames ...
//   StageFlyingProfiling.Report();  -> which PlayerLoop samples allocate, bytes per frame
// Uses the Editor profiler's hierarchy data (GC Alloc column), restricted to the PlayerLoop
// subtree of the main thread, so Editor-only allocations (inspector, MCP bridge) are excluded.
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine.Profiling;

namespace StageFlying.EditorTools
{
    public static class StageFlyingProfiling
    {

        public static string Begin()
        {
            ProfilerDriver.ClearAllFrames();
            ProfilerDriver.profileEditor = false;
            ProfilerDriver.enabled = true;
            Profiler.enabled = true;
            return "profiling (playing=" + EditorApplication.isPlaying + ")";
        }

        public static string Stop()
        {
            ProfilerDriver.enabled = false;
            return "stopped";
        }

        /// <summary>Self GC bytes per sample path inside PlayerLoop, over the recorded frames.</summary>
        public static string Report(int maxRows = 25, bool stop = true)
        {
            int first = ProfilerDriver.firstFrameIndex, last = ProfilerDriver.lastFrameIndex;
            if (first < 0 || last < first) return "no frames recorded";
            first = System.Math.Max(first, last - 1999); // the profiler keeps up to 2000 frames
            var bytes = new Dictionary<string, long>();
            var hits = new Dictionary<string, int>();
            int frames = 0, allocFrames = 0;
            long total = 0;
            var children = new List<int>();
            for (int f = first + 2; f <= last; f++) // skip the first frames (profiler start-up)
            {
                using (var v = ProfilerDriver.GetHierarchyFrameDataView(f, 0,
                           HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName,
                           HierarchyFrameDataView.columnGcMemory, false))
                {
                    if (v == null || !v.valid) continue;
                    frames++;
                    long frameBytes = 0;
                    int root = v.GetRootItemID();
                    v.GetItemChildren(root, children);
                    foreach (int top in children.ToArray())
                    {
                        if (v.GetItemName(top) != "PlayerLoop") continue;
                        Walk(v, top, "PlayerLoop", bytes, hits, ref frameBytes);
                    }
                    total += frameBytes;
                    if (frameBytes > 0) allocFrames++;
                }
            }
            if (stop) ProfilerDriver.enabled = false;
            var sb = new StringBuilder();
            sb.AppendFormat("frames {0} ({1}..{2}), frames with PlayerLoop GC alloc: {3}, total {4} B, avg {5:0.0} B/frame\n",
                frames, first + 2, last, allocFrames, total, frames > 0 ? total / (double)frames : 0);
            foreach (var kv in bytes.OrderByDescending(k => k.Value).Take(maxRows))
                sb.AppendFormat("{0,10} B  in {1,4} frames  {2}\n", kv.Value, hits[kv.Key], kv.Key);
            return sb.ToString();
        }

        static void Walk(HierarchyFrameDataView v, int id, string path,
                         Dictionary<string, long> bytes, Dictionary<string, int> hits, ref long frameBytes)
        {
            long inclusive = (long)v.GetItemColumnDataAsFloat(id, HierarchyFrameDataView.columnGcMemory);
            if (inclusive <= 0) return;
            var kids = new List<int>();
            v.GetItemChildren(id, kids);
            long childSum = 0;
            foreach (int k in kids)
            {
                long c = (long)v.GetItemColumnDataAsFloat(k, HierarchyFrameDataView.columnGcMemory);
                if (c <= 0) continue;
                childSum += c;
                Walk(v, k, path + "/" + v.GetItemName(k), bytes, hits, ref frameBytes);
            }
            long self = inclusive - childSum;
            if (self <= 0) return;
            frameBytes += self;
            bytes.TryGetValue(path, out long b);
            bytes[path] = b + self;
            hits.TryGetValue(path, out int h);
            hits[path] = h + 1;
        }
    }
}
