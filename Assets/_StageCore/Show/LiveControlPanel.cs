// Live Show Control panel (Phase 4). uGUI Canvas in Screen Space - Overlay: drawn on the operator
// display only, never into RT_LED / Spout. Built in code at startup (no prefab to keep in sync with
// StageFlyingSetup). F2 shows / hides it.
//   Look   : water hue, light intensity, ocean volume weight, exposure (EV100)
//   VFX    : camouflage dust density, fish count, repulsion radius
//   Filter : One-Euro min cutoff + beta (performer position)
//   Views  : Front Row / Side Wing / Balcony (Virtual LED Stage)
//   Show   : play/pause, restart, clock source, Art-Net on/off + status line
// Slider callbacks write straight into the components. Per frame: nothing but the F2 key check;
// the status line is rebuilt at 4 Hz (a small string allocation - UI only, not the tracking path).
// Test hook: -sfUiSweep on the command line moves every slider in turn (+-25 % of its range
// around its start value)
// and switches the audience view every 12 s (demo recording). -sfNoPanel starts hidden.
// (frame-time check of "dragging sliders does not stutter" in the build).
using System;
using StageFlying.Cameras;
using StageFlying.VFX;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace StageFlying.Show
{
    public sealed class LiveControlPanel : MonoBehaviour
    {
        [SerializeField] ShowSceneState scene;
        [SerializeField] StageEnvironment environment;
        [SerializeField] FishBoids fish;
        [SerializeField] ParticleField camouflageDust;
        [SerializeField] PerformerMotion performer;
        [SerializeField] AudienceViewSwitcher views;
        [SerializeField] ShowTimecodeSync show;
        [SerializeField] ArtNetUplight artNet;
        [SerializeField] OceanPlungeController plunge;
        [SerializeField] MathFlightPilot flightPilot;
        [SerializeField] bool visibleOnStart = true;
        [SerializeField] Key toggleKey = Key.F2;
        [SerializeField] Key plungeKey = Key.P;
        [SerializeField] float width = 360f;

        static readonly Color PanelColor = new Color(0.05f, 0.07f, 0.09f, 0.86f);
        static readonly Color Accent = new Color(0.25f, 0.75f, 0.95f);
        static readonly Color TextColor = new Color(0.88f, 0.92f, 0.95f);
        static readonly Color ButtonColor = new Color(0.16f, 0.2f, 0.24f);

        Canvas _canvas;
        RectTransform _content;
        Text _status, _playLabel, _clockLabel, _artNetLabel, _modeLabel, _pathLabel, _envSwitchLabel;
        Image[] _viewImages;
        float _statusTimer;
        readonly System.Collections.Generic.List<Slider> _sliders = new System.Collections.Generic.List<Slider>();
        bool _sweep;
        float _sweepTime;
        int _fpsFrames;
        float _fpsTimer, _fps;

        public bool Visible => _canvas && _canvas.enabled;
        float[] _sweepStart;
        public int SliderCount => _sliders.Count;
        public Slider GetSlider(int i) => _sliders[i];

        void Start()
        {
            _sweep = Array.IndexOf(Environment.GetCommandLineArgs(), "-sfUiSweep") >= 0;
            Build();
            _canvas.enabled = (visibleOnStart && !StageArgs.Has("-sfNoPanel")) || _sweep; // -sfNoPanel: start hidden (F2 shows it)
        }

        ShowTimecodeSync.ClockSource _shownSource = (ShowTimecodeSync.ClockSource)(-1);
        bool _shownArtNet = true;
        int _shownPackets;
        int _shownPlungeMode = -1;
        int _shownPathMode = -1;
        int _shownEnvTarget = -1;

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb[toggleKey].wasPressedThisFrame) _canvas.enabled = !_canvas.enabled;
            if (kb != null && plungeKey != Key.None && kb[plungeKey].wasPressedThisFrame) ToggleEnvironmentWithAction();

            _fpsFrames++;
            _fpsTimer += Time.unscaledDeltaTime;
            if (_fpsTimer >= 0.5f) { _fps = _fpsFrames / _fpsTimer; _fpsFrames = 0; _fpsTimer = 0f; }

            if (_sweep) Sweep();
            if (!_canvas.enabled) return;
            _statusTimer -= Time.unscaledDeltaTime;
            if (_statusTimer <= 0f) { _statusTimer = 0.25f; RefreshStatus(); }
        }

        void Sweep()
        {
            // 4 s per slider: one sine period of +-25 % of its range around the value it had at
            // start, so every slider really moves (stutter test) but the look stays close to the
            // tuned show (demo video); each slider ends back on its start value.
            int n = _sliders.Count;
            if (n == 0) return;
            if (_sweepStart == null)
            {
                _sweepStart = new float[n];
                for (int k = 0; k < n; k++) _sweepStart[k] = _sliders[k].value;
            }
            _sweepTime += Time.unscaledDeltaTime;
            int i = (int)(_sweepTime / 4f) % n;
            float ph = (_sweepTime % 4f) / 4f;
            var s = _sliders[i];
            s.value = Mathf.Clamp(_sweepStart[i] + Mathf.Sin(ph * 2f * Mathf.PI) * 0.25f * (s.maxValue - s.minValue),
                                  s.minValue, s.maxValue);
            int prev = (i + n - 1) % n;
            if (_sliders[prev].value != _sweepStart[prev]) _sliders[prev].value = _sweepStart[prev];
            // The demo recording also walks through the audience views (12 s each).
            if (views)
            {
                int v = (int)(_sweepTime / 12f) % 3;
                if (v != views.Current) { views.SetView(v); RefreshStatus(); }
            }
        }

        void RefreshStatus()
        {
            if (show)
            {
                double t = show.ShowTime;
                string src = show.Source == ShowTimecodeSync.ClockSource.Auto ? (show.Locked ? "OSC TC (auto)" : "internal (auto)")
                           : show.Source == ShowTimecodeSync.ClockSource.Internal ? "internal" : (show.Locked ? "OSC TC" : "OSC TC - no signal");
                _status.text = string.Format("{0:00}:{1:00.0}  {2}{3}\nClock: {4}\nDrift {5:+0;-0} ms  (avg {6:0.0}, max {7:0})  seeks {8}\n{9:0} fps  |  performer: {10}",
                    (int)(t / 60), t % 60, ShowTimecodeSync.SectionName(t), show.Paused ? "  [PAUSED]" : "",
                    src, show.Locked ? show.DriftMs : 0f, show.DriftAbsAvgMs, show.DriftAbsMaxMs, show.Seeks,
                    _fps, PerformerState.Tracked ? (string.IsNullOrEmpty(GestureBus.Pose) ? "tracked" : "tracked, pose " + GestureBus.Pose) : "no tracker (holding)");
                _playLabel.text = show.Paused ? "Play" : "Pause";
                if (show.Source != _shownSource) { _shownSource = show.Source; _clockLabel.text = "Clock: " + show.Source; }
            }
            // Only re-format when the value changed (the status line above is the one string
            // allocated per refresh: ~0.5 KB at 4 Hz while the panel is visible, none when hidden).
            if (artNet && (artNet.Sending != _shownArtNet || (artNet.Sending && artNet.PacketsSent - _shownPackets >= 30)))
            {
                _shownArtNet = artNet.Sending;
                _shownPackets = artNet.PacketsSent;
                _artNetLabel.text = artNet.Sending ? $"Art-Net ON ({artNet.PacketsSent})" : "Art-Net OFF";
            }
            if (views && _viewImages != null)
                for (int i = 0; i < _viewImages.Length; i++) _viewImages[i].color = i == views.Current ? Accent * 0.8f : ButtonColor;
            if (plunge && _modeLabel)
            {
                int m = plunge.InteractiveMode ? 1 : 0;
                if (m != _shownPlungeMode)
                {
                    _shownPlungeMode = m;
                    _modeLabel.text = plunge.InteractiveMode ? "Mode: Free Plunge" : "Mode: Timeline 60s";
                }
            }
            if (plunge && _envSwitchLabel)
            {
                int target = plunge.InOcean ? 1 : 0;
                if (target != _shownEnvTarget)
                {
                    _shownEnvTarget = target;
                    _envSwitchLabel.text = target == 0 ? "Jump -> Ocean [P]" : "Rise -> Moon [P]";
                }
            }
            if (flightPilot && performer && _pathLabel)
            {
                int pm = CurrentPathMode();
                if (pm != _shownPathMode)
                {
                    _shownPathMode = pm;
                    _pathLabel.text = pm == 0 ? "Math: Free" : pm == 1 ? "Auto Cycle" : "Tracker";
                }
            }
        }

        int CurrentPathMode()
        {
            if (performer && performer.Source == PerformerMotion.FlightSource.TrackerOnly) return 2;
            if (flightPilot && flightPilot.CurrentPattern == MathFlightPilot.Pattern.DiveAndSwimCycle) return 1;
            return 0;
        }

        void CyclePathMode()
        {
            if (!performer || !flightPilot) return;
            int next = (CurrentPathMode() + 1) % 3;
            if (next == 0)
            {
                performer.Source = PerformerMotion.FlightSource.MathPilot;
                if (plunge) plunge.AutoSwitchByAltitude = false;
                flightPilot.CurrentPattern = plunge && plunge.InOcean
                    ? MathFlightPilot.Pattern.UnderwaterSwimOnly
                    : MathFlightPilot.Pattern.SpaceFlightOnly;
            }
            else if (next == 1)
            {
                performer.Source = PerformerMotion.FlightSource.MathPilot;
                if (plunge) plunge.AutoSwitchByAltitude = true;
                flightPilot.CurrentPattern = MathFlightPilot.Pattern.DiveAndSwimCycle;
            }
            else
            {
                performer.Source = PerformerMotion.FlightSource.TrackerOnly;
                if (plunge) plunge.AutoSwitchByAltitude = false;
            }
            RefreshStatus();
        }

        public void ToggleEnvironmentWithAction()
        {
            if (performer) performer.Source = PerformerMotion.FlightSource.MathPilot;
            if (plunge) plunge.ToggleEnvironmentWithAction();
            else if (flightPilot) flightPilot.TriggerPlungeToOcean(flightPilot.LastNormalised);
            RefreshStatus();
        }

        public void TriggerInstantPlunge()
        {
            if (performer) performer.Source = PerformerMotion.FlightSource.MathPilot;
            if (plunge) plunge.RequestPlungeToOcean();
            else if (flightPilot) flightPilot.TriggerPlungeToOcean(flightPilot.LastNormalised);
            RefreshStatus();
        }

        // ------------------------------------------------------------------ build
        void Build()
        {
            if (!FindFirstObjectByType<EventSystem>())
            {
                var es = new GameObject("EventSystem", typeof(EventSystem));
                var module = es.AddComponent<InputSystemUIInputModule>();
                module.AssignDefaultActions();
            }

            var cgo = new GameObject("LiveControlCanvas", typeof(RectTransform));
            cgo.transform.SetParent(transform, false);
            _canvas = cgo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 100;
            var scaler = cgo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            cgo.AddComponent<GraphicRaycaster>();

            // right edge, below the F3 RT_LED thumbnail
            var panel = NewRect("Panel", cgo.transform);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(1f, 1f);
            panel.anchoredPosition = new Vector2(-12f, -200f);
            panel.sizeDelta = new Vector2(width, 0f);
            panel.gameObject.AddComponent<Image>().color = PanelColor;
            var vl = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            vl.padding = new RectOffset(12, 12, 10, 12);
            vl.spacing = 4f;
            vl.childControlWidth = vl.childControlHeight = true;
            vl.childForceExpandWidth = true;
            vl.childForceExpandHeight = false;
            panel.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _content = panel;

            Label("LIVE CONTROL  (F2)", 17, FontStyle.Bold, 22f);
            _status = Label("", 13, FontStyle.Normal, 70f);

            if (show)
            {
                var row = Row();
                _playLabel = Button(row, "Pause", () => show.TogglePause()).GetComponentInChildren<Text>();
                Button(row, "Restart", () => show.Restart());
                _clockLabel = Button(row, "Clock", () => show.CycleSource()).GetComponentInChildren<Text>();
            }
            if (plunge || flightPilot)
            {
                Section("Environment & free flight");
                if (plunge || flightPilot)
                {
                    var envRow = Row();
                    _envSwitchLabel = Button(envRow, "Jump -> Ocean [P]", ToggleEnvironmentWithAction).GetComponentInChildren<Text>();
                }
                var row = Row();
                if (plunge)
                    _modeLabel = Button(row, "Mode: Free Plunge", () => { plunge.InteractiveMode = !plunge.InteractiveMode; RefreshStatus(); }).GetComponentInChildren<Text>();
                if (flightPilot && performer)
                    _pathLabel = Button(row, "Math: Free", CyclePathMode).GetComponentInChildren<Text>();
            }

            Section("Look");
            if (environment)
            {
                Slider("Water hue (deg)", -180f, 180f, environment.WaterHue, false, "0", v => environment.WaterHue = v);
                Slider("Light intensity", 0f, 2f, environment.LightIntensity, false, "0.00", v => environment.LightIntensity = v);
            }
            if (scene)
            {
                Slider("Ocean volume weight", 0f, 1f, scene.OceanVolumeWeight, false, "0.00", v => scene.OceanVolumeWeight = v);
                Slider("Exposure EV100 (sky, seabed)", 7f, 11f, scene.ExposureEV100, false, "0.0", v => scene.ExposureEV100 = v);
            }

            Section("VFX");
            if (camouflageDust)
                Slider("Camouflage density (motes)", 256f, camouflageDust.Capacity > 0 ? camouflageDust.Capacity : 8192f, camouflageDust.Count, true, "0", v => camouflageDust.Count = (int)v);
            if (fish)
            {
                Slider("Fish count", 64f, 1024f, fish.Count, true, "0", v => fish.Count = (int)v);
                Slider("Repulsion radius (m)", 0.5f, 4f, fish.RepelRadius, false, "0.0", v => fish.RepelRadius = v);
            }

            Section("Tracking filter (One-Euro)");
            if (performer)
            {
                Slider("Min cutoff (Hz)", 0.05f, 5f, performer.PositionMinCutoff, false, "0.00", v => performer.PositionMinCutoff = v);
                Slider("Beta", 0f, 2f, performer.PositionBeta, false, "0.00", v => performer.PositionBeta = v);
            }

            if (views)
            {
                Section("Audience view (pre-vis)");
                var row = Row();
                _viewImages = new Image[3];
                string[] names = { "Front Row", "Side Wing", "Balcony" };
                for (int i = 0; i < 3; i++)
                {
                    int k = i;
                    _viewImages[i] = Button(row, names[i], () => { views.SetView(k); RefreshStatus(); }).GetComponent<Image>();
                }
            }

            if (artNet)
            {
                Section("DMX");
                var row = Row();
                _artNetLabel = Button(row, "Art-Net OFF", () => { artNet.Sending = !artNet.Sending; RefreshStatus(); }).GetComponentInChildren<Text>();
            }
            RefreshStatus();
        }

        static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        Text Label(string s, int size, FontStyle style, float height, Transform parent = null)
        {
            var go = DefaultControls.CreateText(default);
            go.transform.SetParent(parent ? parent : _content, false);
            var t = go.GetComponent<Text>();
            t.text = s;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = TextColor;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            go.AddComponent<LayoutElement>().preferredHeight = height;
            return t;
        }

        void Section(string s)
        {
            var t = Label(s.ToUpperInvariant(), 12, FontStyle.Bold, 22f);
            t.color = Accent;
            t.alignment = TextAnchor.LowerLeft;
        }

        RectTransform Row()
        {
            var r = NewRect("Row", _content);
            var h = r.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 6f;
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = true;
            r.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f;
            return r;
        }

        GameObject Button(Transform parent, string label, Action onClick)
        {
            var go = DefaultControls.CreateButton(default);
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = ButtonColor;
            var t = go.GetComponentInChildren<Text>();
            t.text = label;
            t.fontSize = 13;
            t.color = TextColor;
            go.GetComponent<Button>().onClick.AddListener(() => onClick());
            var le = go.AddComponent<LayoutElement>();
            le.flexibleWidth = 1f;
            le.preferredHeight = 28f;
            return go;
        }

        void Slider(string label, float min, float max, float value, bool whole, string fmt, Action<float> set)
        {
            var lbl = Label("", 13, FontStyle.Normal, 18f);
            var go = DefaultControls.CreateSlider(default);
            go.transform.SetParent(_content, false);
            go.AddComponent<LayoutElement>().preferredHeight = 18f;
            var bg = go.transform.Find("Background").GetComponent<Image>();
            bg.color = ButtonColor;
            go.transform.Find("Fill Area/Fill").GetComponent<Image>().color = Accent;
            go.transform.Find("Handle Slide Area/Handle").GetComponent<Image>().color = TextColor;
            var s = go.GetComponent<Slider>();
            s.minValue = min;
            s.maxValue = max;
            s.wholeNumbers = whole;
            s.SetValueWithoutNotify(Mathf.Clamp(value, min, max));
            lbl.text = label + ":  " + s.value.ToString(fmt);
            s.onValueChanged.AddListener(v => { set(v); lbl.text = label + ":  " + v.ToString(fmt); });
            _sliders.Add(s);
        }
    }
}
