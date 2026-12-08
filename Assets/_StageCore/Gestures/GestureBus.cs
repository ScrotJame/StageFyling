// Hand gestures by NAME, shared with every effect (main thread). The tracker defines the
// names in its gestures.yaml (poses: "fist", "v", "two_together", "open", ...; events:
// "swipe2", ...); PerformerMotion forwards them here from OscPerformerReceiver. Effects pick
// the names they react to in the Inspector (FishBoids "Gesture bindings", GestureTrigger),
// so a new gesture needs no code: define it in gestures.yaml, type its name in Unity.
using System;
using UnityEngine;

namespace StageFlying
{
    /// <summary>One-shot gesture event (e.g. a swipe). Direction is world space, unit, or zero when the event has none.</summary>
    public readonly struct GestureEvent
    {
        public readonly string Name;
        public readonly Vector3 Direction;
        public readonly double Time; // OscPerformerReceiver.Now when raised

        public GestureEvent(string name, Vector3 direction, double time)
        {
            Name = name;
            Direction = direction;
            Time = time;
        }

        public bool HasDirection => Direction.sqrMagnitude > 0.5f;
    }

    public static class GestureBus
    {
        /// <summary>Current held pose, "" = none (no hand, no tracker, or no pose recognised).</summary>
        public static string Pose { get; private set; } = "";
        /// <summary>OscPerformerReceiver.Now when the current pose started.</summary>
        public static double PoseSince { get; private set; }
        /// <summary>Last event raised (Name null before the first one) and how many so far.</summary>
        public static GestureEvent LastEvent { get; private set; }
        public static int EventCount { get; private set; }

        /// <summary>(previous pose, new pose); "" = none.</summary>
        public static event Action<string, string> PoseChanged;
        public static event Action<GestureEvent> EventRaised;

        /// <summary>Gesture names compare case-insensitively.</summary>
        public static bool Same(string a, string b) =>
            string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);

        public static bool IsPose(string name) => !string.IsNullOrEmpty(name) && Same(Pose, name);

        public static void SetPose(string pose)
        {
            pose ??= "";
            if (Same(pose, Pose)) return;
            string old = Pose;
            Pose = pose;
            PoseSince = OscPerformerReceiver.Now;
            Invoke(PoseChanged, old, pose);
        }

        public static void Raise(GestureEvent e)
        {
            if (string.IsNullOrEmpty(e.Name)) return;
            LastEvent = e;
            EventCount++;
            if (EventRaised == null) return;
            foreach (Action<GestureEvent> h in EventRaised.GetInvocationList())
            {
                try { h(e); }
                catch (Exception ex) { Debug.LogException(ex); } // one broken listener must not stop the others
            }
        }

        static void Invoke(Action<string, string> a, string x, string y)
        {
            if (a == null) return;
            foreach (Action<string, string> h in a.GetInvocationList())
            {
                try { h(x, y); }
                catch (Exception ex) { Debug.LogException(ex); }
            }
        }

        // Statics survive Play Mode when domain reload is disabled: start clean every time.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Pose = "";
            PoseSince = 0;
            LastEvent = default;
            EventCount = 0;
            PoseChanged = null;
            EventRaised = null;
        }
    }
}
