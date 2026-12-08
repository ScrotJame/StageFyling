// Wire any effect to a hand gesture in the Inspector, without code: type the gesture name
// (from the tracker's gestures.yaml) and drag targets into the events below.
//   Pose (held, e.g. "fist"): On Pose Start / On Pose End, plus On Weight 0..1 (smoothed,
//   every frame while it changes) for fading a light, a material or a VFX float.
//   Event (one-shot, e.g. "swipe2"): On Event, plus On Event Direction (world, unit; zero
//   when the event has none).
// Several names: one GestureTrigger per name (or comma-separate them: "fist, rock").
using System;
using UnityEngine;
using UnityEngine.Events;

namespace StageFlying
{
    public sealed class GestureTrigger : MonoBehaviour
    {
        [Serializable] public sealed class FloatEvent : UnityEvent<float> { }
        [Serializable] public sealed class VectorEvent : UnityEvent<Vector3> { }

        [Tooltip("Pose or event name(s) from gestures.yaml, comma-separated. Case does not matter.")]
        [SerializeField] string gesture = "fist";

        [Header("Pose (held)")]
        [SerializeField] UnityEvent onPoseStart = new UnityEvent();
        [SerializeField] UnityEvent onPoseEnd = new UnityEvent();
        [Tooltip("Seconds for On Weight to go 0 -> 1 when the pose starts (and back when it ends).")]
        [SerializeField] float blendTime = 0.3f;
        [SerializeField] FloatEvent onWeight = new FloatEvent();

        [Header("Event (one-shot)")]
        [SerializeField] UnityEvent onEvent = new UnityEvent();
        [SerializeField] VectorEvent onEventDirection = new VectorEvent();

        [Tooltip("Log every trigger to the Console (handy while wiring).")]
        [SerializeField] bool log;

        string[] _names = Array.Empty<string>();
        string _parsedFrom;
        bool _active;
        float _weight;

        /// <summary>True while one of the poses is held; Weight is its smoothed 0..1 blend.</summary>
        public bool Active => _active;
        public float Weight => _weight;
        public string Gesture { get => gesture; set { gesture = value; Parse(); } }

        void OnEnable()
        {
            Parse();
            GestureBus.PoseChanged += OnPoseChanged;
            GestureBus.EventRaised += OnEventRaised;
            if (Matches(GestureBus.Pose)) SetActive(true); // the pose was already held
        }

        void OnDisable()
        {
            GestureBus.PoseChanged -= OnPoseChanged;
            GestureBus.EventRaised -= OnEventRaised;
            if (_active) SetActive(false);
            if (_weight > 0f) { _weight = 0f; onWeight.Invoke(0f); }
        }

        void OnValidate() => Parse();

        void Update()
        {
            float target = _active ? 1f : 0f;
            if (Mathf.Approximately(_weight, target)) return;
            _weight = Mathf.MoveTowards(_weight, target, Time.deltaTime / Mathf.Max(blendTime, 1e-3f));
            onWeight.Invoke(_weight);
        }

        void Parse()
        {
            if (_parsedFrom == gesture) return;
            _parsedFrom = gesture;
            _names = string.IsNullOrWhiteSpace(gesture)
                ? Array.Empty<string>()
                : gesture.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < _names.Length; i++) _names[i] = _names[i].Trim();
        }

        bool Matches(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var n in _names)
                if (GestureBus.Same(n, name)) return true;
            return false;
        }

        void OnPoseChanged(string oldPose, string newPose)
        {
            bool now = Matches(newPose);
            if (now == _active)
            {
                // switched between two of our names: count it as a new start
                if (now && !GestureBus.Same(oldPose, newPose)) { SetActive(false); SetActive(true); }
                return;
            }
            SetActive(now);
        }

        void SetActive(bool on)
        {
            _active = on;
            if (log) Debug.Log($"[GestureTrigger] {name}: pose {(on ? "start" : "end")} ({gesture})", this);
            if (on) onPoseStart.Invoke(); else onPoseEnd.Invoke();
        }

        void OnEventRaised(GestureEvent e)
        {
            if (!Matches(e.Name)) return;
            if (log) Debug.Log($"[GestureTrigger] {name}: event {e.Name} dir {e.Direction}", this);
            onEvent.Invoke();
            onEventDirection.Invoke(e.Direction);
        }
    }
}
