// Cam_Audience presets for the Virtual LED Stage pre-vis: Front Row (= sweet spot, the LED image
// lines up perfectly with the 3D world), Side Wing and Balcony (show the parallax between performer and LED wall).
// Keys 1 / 2 / 3 in Play Mode; SetView(int) is the hook for the Phase 4 Live Control UI.
// F4 turns the pre-vis camera off to save GPU (the Spout layers keep rendering).
using UnityEngine;
using UnityEngine.InputSystem;

namespace StageFlying.Cameras
{
    [ExecuteAlways]
    public sealed class AudienceViewSwitcher : MonoBehaviour
    {
        [System.Serializable]
        public struct View
        {
            public string name;
            public Vector3 position;
            public Vector3 lookAt;
            [Range(10f, 90f)] public float fieldOfView;
        }

        [SerializeField] Camera audienceCamera;
        [SerializeField] View[] views =
        {
            new View { name = "Front Row", position = new Vector3(0f, 3.6f, -13f), lookAt = new Vector3(0f, 3.8f, 0f), fieldOfView = 50f },
            new View { name = "Side Wing", position = new Vector3(-13f, 3.2f, -7f), lookAt = new Vector3(0f, 3.6f, 0.5f), fieldOfView = 55f },
            new View { name = "Balcony",   position = new Vector3(0f, 10.5f, -24f), lookAt = new Vector3(0f, 3.4f, 0f), fieldOfView = 40f },
        };
        [SerializeField] int current;
        [SerializeField, Tooltip("Seconds to glide between views (0 = cut).")] float transitionTime = 0.6f;

        Vector3 _fromPos, _fromLook, _curLook;
        float _fromFov, _t = 1f;

        public int Current => current;
        public int Count => views.Length;
        public string CurrentName => views.Length > 0 ? views[current].name : "";

        public void SetView(int index)
        {
            if (views.Length == 0) return;
            index = Mathf.Clamp(index, 0, views.Length - 1);
            if (!audienceCamera || index == current && _t >= 1f) { current = index; return; }
            _fromPos = audienceCamera.transform.position;
            _fromLook = _curLook;
            _fromFov = audienceCamera.fieldOfView;
            current = index;
            _t = Application.isPlaying && transitionTime > 0f ? 0f : 1f;
        }

        void OnEnable()
        {
            if (views.Length == 0) return;
            current = Mathf.Clamp(current, 0, views.Length - 1);
            _curLook = views[current].lookAt;
            _t = 1f;
            Apply(views[current].position, views[current].lookAt, views[current].fieldOfView);
        }

        void Update()
        {
            if (!audienceCamera || views.Length == 0) return;
            var kb = Application.isPlaying ? Keyboard.current : null;
            if (kb != null)
            {
                if (kb.digit1Key.wasPressedThisFrame) SetView(0);
                if (kb.digit2Key.wasPressedThisFrame) SetView(1);
                if (kb.digit3Key.wasPressedThisFrame) SetView(2);
                if (kb.f4Key.wasPressedThisFrame) audienceCamera.enabled = !audienceCamera.enabled;
            }

            View v = views[current];
            if (_t < 1f)
            {
                _t = Mathf.Min(1f, _t + Time.deltaTime / transitionTime);
                float s = _t * _t * (3f - 2f * _t);
                Apply(Vector3.Lerp(_fromPos, v.position, s), Vector3.Lerp(_fromLook, v.lookAt, s), Mathf.Lerp(_fromFov, v.fieldOfView, s));
            }
            else Apply(v.position, v.lookAt, v.fieldOfView);
        }

        void Apply(Vector3 pos, Vector3 look, float fov)
        {
            if (!audienceCamera) return;
            _curLook = look;
            audienceCamera.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
            audienceCamera.fieldOfView = fov;
        }
    }
}
