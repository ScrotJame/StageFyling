// Asteroids for the space phase, in two layers, drawn with Graphics.RenderMeshInstanced on the
// StageWorld layer (one call per AsteroidMeshes variant, preallocated matrices, no per-frame GC):
//   Ground rocks (interactive): moon rocks scattered on the lunar ground behind the flight plane,
//     simulated on the CPU (lunar gravity, ground bounce + friction, rock-rock collisions, sleep).
//   Sky rocks (decorative): big asteroids far away high in the sky, slowly drifting and tumbling.
// Zero-g: Levitation L (0..1) = max(gesture, Levitation property), smoothed. To lift rocks off the
//   moon, both hands must be cupped (curl in cuppedCurl / "two_cupped") AND pulled upward
//   (requirePullUp: hand height rises by liftPullHeight with upward speed >= liftPullSpeed). Once
//   lifted, rocks stay floating while both hands remain cupped. When hands open, L falls and the
//   rocks come back down slowly in lunar gravity, bounce and settle.
// Hands (HandsState) are force fields: each hand drags nearby rocks along with its velocity; with
//   both hands cupped the rocks swirl around a shell between the hands, and pulling the hands apart
//   spreads them. The performer (PerformerState) pushes rocks out of the way.
// Boxes below are offsets from this transform's position (its rotation / scale are ignored).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace StageFlying.VFX
{
    [ExecuteAlways]
    public sealed class AsteroidField : MonoBehaviour
    {
        const int MaxGround = 600, MaxSky = 200;
        const float LiftThreshold = 0.15f;
        public const string DefaultMeshesFolder = "Assets/_VFX/Asteroids/Meshes";

        [SerializeField, Tooltip("HDRP/Lit with GPU instancing (M_Asteroid). Empty: a grey runtime HDRP/Lit material.")]
        Material material;
        [SerializeField, Tooltip("Asteroid mesh assets (SM_Asteroid_*). Empty: auto-loads from Assets/_VFX/Asteroids/Meshes in Editor, or falls back to procedural AsteroidMeshes.")]
        Mesh[] asteroidMeshes;
        [SerializeField, Tooltip("Normalise each mesh asset to ~1 m diameter so rock sizes match metres regardless of import scale.")]
        bool normalizeMeshSize = true;
        [SerializeField, Tooltip("Ground height. Empty: MoonTerrain.Instance, then y = 0.")]
        MoonTerrain terrain;
        [SerializeField, Tooltip("Cam_LED transform (optional): the sky rocks are spread around its view direction.")]
        Transform viewer;
        [SerializeField, Tooltip("Two-hand pose name from the tracker's gestures.yaml that makes the rocks float.")]
        string levitatePose = "two_cupped";

        [Header("Show")]
        [SerializeField, Range(0f, 1f), Tooltip("0 = hidden (no sim, no draw), 1 = full size. Driven by ShowSceneState.")]
        float presence = 1f;
        [SerializeField, Range(0f, 1f), Tooltip("Manual / live-control levitation, combined (max) with the gesture.")]
        float levitation;
        [SerializeField, Tooltip("Random seed for rock placement, sizes and shapes.")]
        int seed = 1234;

        [Header("Ground rocks (interactive)")]
        [SerializeField, Range(0, MaxGround)] int groundCount = 160;
        [SerializeField, Tooltip("Scatter area x half-width near (z min) and far (z max) edges, metres.")]
        Vector2 scatterHalfWidth = new Vector2(9f, 14f);
        [SerializeField, Tooltip("Scatter depth range (world z, behind the flight plane).")]
        Vector2 scatterDepth = new Vector2(1f, 28f);
        [SerializeField, Range(1f, 4f), Tooltip("Higher = more rocks near the stage (front of the scatter area).")]
        float frontDensity = 1.8f;
        [SerializeField, Tooltip("Rock diameter range, metres.")]
        Vector2 sizeRange = new Vector2(0.15f, 1.4f);
        [SerializeField, Range(1.2f, 4f), Tooltip("Power-law exponent of the size distribution (higher = fewer big rocks).")]
        float sizeExponent = 2.3f;
        [SerializeField, Range(0f, 0.6f), Tooltip("Fraction of the radius sunk into the ground when resting.")]
        float sink = 0.3f;

        [Header("Physics")]
        [SerializeField, Tooltip("Gravity at L = 0 (lunar 1.62 m/s^2).")]
        float gravity = 1.62f;
        [SerializeField, Tooltip("Linear drag (1/s) at L = 0 and in zero-g (L = 1).")]
        Vector2 drag = new Vector2(0.12f, 0.04f);
        [SerializeField, Range(0f, 1f)] float groundRestitution = 0.25f;
        [SerializeField, Tooltip("Ground friction (1/s) on horizontal speed and spin while in contact.")]
        float groundFriction = 2.5f;
        [SerializeField, Range(0f, 1f)] float rockRestitution = 0.45f;
        [SerializeField, Tooltip("Speed (m/s) and spin (rad/s) under which a resting rock goes to sleep.")]
        float sleepSpeed = 0.06f;

        [Header("Levitation (zero-g)")]
        [SerializeField, Tooltip("Use tracked hand curl (cuppedCurl) to detect cupped hands (recommended). Off: rely only on GestureBus pose.")]
        bool acceptCuppedHands = true;
        [SerializeField, Tooltip("Hand curl band counted as cupped (0 open .. 1 fist). Aligned with gestures.yaml cupped min.")]
        Vector2 cuppedCurl = new Vector2(0.24f, 0.95f);
        [SerializeField, Tooltip("Require pulling both cupped hands upward before rocks lift off (cupping alone will not lift them).")]
        bool requirePullUp = true;
        [SerializeField, Range(0.02f, 0.8f), Tooltip("Minimum upward rise of both cupped hands (normalised [-1,1] Y) needed to lift rocks.")]
        float liftPullHeight = 0.10f;
        [SerializeField, Tooltip("Minimum upward velocity of both cupped hands (normalised units/s) during the pull-up.")]
        float liftPullSpeed = 0.12f;
        [SerializeField, Tooltip("Seconds both hands must stay cupped before a pull-up triggers (filters brief tracking glitches).")]
        float cuppedHoldTime = 0.05f;
        [SerializeField, Tooltip("Seconds to tolerate brief tracking or curl dropouts before resetting pull-up / dropping floating rocks.")]
        float cuppedDropGrace = 0.35f;
        [SerializeField, Tooltip("Seconds for L to rise 0 -> 1 and to fall 1 -> 0.")]
        Vector2 levitationTime = new Vector2(0.6f, 1.2f);
        [SerializeField, Tooltip("Hover height band above the ground, metres.")]
        Vector2 hoverBand = new Vector2(1f, 6f);
        [SerializeField, Tooltip("Lift-off delay per metre from the hands / performer (ripple), seconds.")]
        float rippleDelay = 0.07f;
        [SerializeField, Tooltip("Upward kick at lift-off, m/s (scaled by the hover height).")]
        float liftSpeed = 1.8f;
        [SerializeField, Tooltip("Spring (1/s^2) and damping (1/s) holding a floating rock at its hover height.")]
        Vector2 hoverSpring = new Vector2(0.5f, 0.6f);
        [SerializeField, Tooltip("Max tumble speed at lift-off (rad/s, for a 0.3 m rock; big rocks spin slower).")]
        float tumbleSpeed = 1.6f;
        [SerializeField, Tooltip("Gentle random drift acceleration while floating, m/s^2.")]
        float driftAccel = 0.08f;

        [Header("Containment (rocks stay in view)")]
        [SerializeField] Vector3 boxCenter = new Vector3(0f, 4f, 14.5f);
        [SerializeField] Vector3 boxExtents = new Vector3(14.5f, 4.5f, 13.5f);
        [SerializeField, Tooltip("Push-back stiffness outside the box (1/s^2).")]
        float containStiffness = 3f;

        [Header("Hands")]
        [SerializeField, Tooltip("Where the tracker's normalised hand cube [-1,1]^3 maps (own mapping, behind the flight plane).")]
        Vector3 handBoxCenter = new Vector3(0f, 3.2f, 8f);
        [SerializeField] Vector3 handBoxExtents = new Vector3(10f, 3.2f, 6f);
        [SerializeField, Tooltip("Projector mode: hand force fields sit where Cam_LED (viewer) sees the hands, at the hand box depth, instead of the hand box mapping.")]
        bool useViewRayHands;
        public bool UseViewRayHands { get => useViewRayHands; set => useViewRayHands = value; }
        [SerializeField, Tooltip("Hand influence radius, metres.")]
        float handRadius = 2.8f;
        [SerializeField, Tooltip("How fast rocks take on the hand's velocity (1/s).")]
        float handDrag = 4f;
        [SerializeField, Range(0f, 1f), Tooltip("Strength of a flat open hand relative to a cupped one.")]
        float openHandStrength = 0.35f;
        [SerializeField, Range(0f, 1f), Tooltip("Hand strength on rocks while gravity is on (L = 0).")]
        float groundedHandStrength = 0.3f;
        [SerializeField, Tooltip("Both hands cupped: swirl speed (m/s) around the point between the hands.")]
        float swirlSpeed = 1.4f;
        [SerializeField, Tooltip("Both hands cupped: steering rate (1/s) towards the swirl.")]
        float swirlRate = 1.2f;
        [SerializeField, Tooltip("Both hands cupped: shell radius = this x half the hand distance (clamped 0.6..5 m).")]
        float shellScale = 1.2f;
        [SerializeField, Tooltip("Range beyond the shell where the swirl acts, metres.")]
        float swirlRange = 3f;
        [SerializeField, Tooltip("Outward push per m/s of hands moving apart.")]
        float spreadGain = 2.5f;

        [Header("Performer")]
        [SerializeField, Tooltip("Rocks closer than this (plus their radius) to PerformerState.Position are pushed away, metres.")]
        float performerRadius = 0.8f;
        [SerializeField, Tooltip("Push acceleration at contact, m/s^2.")]
        float performerPush = 15f;

        [Header("Sky rocks (decorative)")]
        [SerializeField, Range(0, MaxSky)] int skyCount = 40;
        [SerializeField, Tooltip("Distance from the backdrop centre (0,4,0), metres. Keep below ~41.")]
        Vector2 skyDistance = new Vector2(25f, 37f);
        [SerializeField, Tooltip("Elevation above the horizon seen from the backdrop centre, degrees.")]
        Vector2 skyElevation = new Vector2(8f, 38f);
        [SerializeField, Tooltip("Azimuth half-range around the view direction, degrees.")]
        float skyAzimuth = 65f;
        [SerializeField] Vector2 skySize = new Vector2(1.2f, 5f);
        [SerializeField, Tooltip("Slow drift sway (degrees) and tumble (rad/s).")]
        Vector2 skyDrift = new Vector2(6f, 0.15f);

        struct Rock
        {
            public Vector3 Pos, Vel, Spin;   // Spin: world axis * rad/s
            public Quaternion Rot;
            public float Size, Radius, InvMass, Hover, LiftAt, Still, Phase;
            public int Mesh;
            public bool Pending, Lifted, Asleep, Grounded;
        }

        struct SkyRock
        {
            public float Azimuth, Elevation, Distance, Size, Phase, Freq;
            public Vector3 Spin;
            public Quaternion Rot;
            public int Mesh;
        }

        struct HandField
        {
            public bool Active;
            public Vector3 Pos, Vel;
            public float Strength;
        }

        Rock[] _rocks = new Rock[MaxGround];
        SkyRock[] _sky = new SkyRock[MaxSky];
        int _nGround, _nSky;
        Matrix4x4[][] _matrices;
        int[] _batchCount;
        Mesh[] _meshes;
        float[] _meshNormScales;
        Mesh[] _lastAssignedMeshes;
        bool _lastNormalize;
        Material _runtimeMaterial;
        Material _boundMaterial;
        RenderParams _rp;
        bool _ready, _snapped;

        float _L, _prevL;
        bool _gesture;
        bool _pullArmed;
        float _cupMinY;
        float _cuppedTime;
        float _dropTimer;
        float _peakUpVelY;
        float _recentMinY;
        bool _hasRecentY;
        HandField _hand0, _hand1;
        bool _swirl;
        Vector3 _swirlCenter;
        float _shellRadius, _handDist, _sepRate;
        bool _hadBoth;
        Vector3 _lastOrigin;
        float _simTime;

        public float Presence { get => presence; set => presence = Mathf.Clamp01(value); }
        public float Levitation { get => levitation; set => levitation = Mathf.Clamp01(value); }
        /// <summary>The smoothed levitation actually applied (for HUDs).</summary>
        public float CurrentLevitation => _L;
        /// <summary>True while levitation is actively held (both hands cupped and pulled upward).</summary>
        public bool GestureActive => _gesture;
        /// <summary>True while both hands are cupped and waiting for an upward pull to lift rocks.</summary>
        public bool PullArmed => _pullArmed && !_gesture;

        void OnEnable()
        {
            RebuildMeshTable();
            if (!BindMaterial()) return;
            _ready = true;
            Reseed();
        }

        void OnDisable()
        {
            _ready = false;
            _boundMaterial = null;
            if (_runtimeMaterial)
            {
                if (Application.isPlaying) Destroy(_runtimeMaterial);
                else DestroyImmediate(_runtimeMaterial);
            }
            _runtimeMaterial = null;
        }

        bool BindMaterial()
        {
            Material mat = material;
            if (!mat)
            {
                if (!_runtimeMaterial)
                {
                    Shader sh = Shader.Find("HDRP/Lit");
                    if (!sh) { enabled = false; Debug.LogWarning("[StageFlying] AsteroidField: no material and HDRP/Lit not found", this); return false; }
                    _runtimeMaterial = new Material(sh) { name = "M_Asteroid_Runtime", hideFlags = HideFlags.DontSave };
                    _runtimeMaterial.SetColor("_BaseColor", new Color(0.42f, 0.41f, 0.40f, 1f));
                    _runtimeMaterial.SetFloat("_Smoothness", 0.12f);
                }
                mat = _runtimeMaterial;
            }
            if (!mat.enableInstancing) mat.enableInstancing = true;
            _boundMaterial = mat;
            _rp = new RenderParams(mat)
            {
                layer = DrawLayer(),
                shadowCastingMode = ShadowCastingMode.On,
                receiveShadows = true,
            };
            return true;
        }

        bool MeshesChanged()
        {
            if (_meshes == null || _meshes.Length == 0 || _matrices == null || _matrices.Length != _meshes.Length
                || _batchCount == null || _batchCount.Length != _meshes.Length
                || _meshNormScales == null || _meshNormScales.Length != _meshes.Length)
                return true;
            if (_lastNormalize != normalizeMeshSize) return true;
            int aLen = asteroidMeshes != null ? asteroidMeshes.Length : 0;
            int bLen = _lastAssignedMeshes != null ? _lastAssignedMeshes.Length : 0;
            if (aLen != bLen) return true;
            for (int i = 0; i < aLen; i++)
                if (asteroidMeshes[i] != _lastAssignedMeshes[i]) return true;
            return false;
        }

        bool RebuildMeshTable()
        {
            _lastNormalize = normalizeMeshSize;
            if (asteroidMeshes != null && asteroidMeshes.Length > 0)
            {
                _lastAssignedMeshes = new Mesh[asteroidMeshes.Length];
                System.Array.Copy(asteroidMeshes, _lastAssignedMeshes, asteroidMeshes.Length);
            }
            else _lastAssignedMeshes = null;

            var resolved = new List<Mesh>();
            if (asteroidMeshes != null)
            {
                for (int i = 0; i < asteroidMeshes.Length; i++)
                    if (asteroidMeshes[i]) resolved.Add(asteroidMeshes[i]);
            }
#if UNITY_EDITOR
            if (resolved.Count == 0)
                LoadEditorAsteroidMeshes(resolved);
#endif
            if (resolved.Count == 0)
            {
                for (int v = 0; v < AsteroidMeshes.VariantCount; v++)
                    resolved.Add(AsteroidMeshes.Get(v));
            }

            int count = resolved.Count;
            bool countChanged = _meshes == null || _meshes.Length != count;
            bool needAlloc = countChanged || _matrices == null || _matrices.Length != count
                || _batchCount == null || _batchCount.Length != count
                || _meshNormScales == null || _meshNormScales.Length != count;
            if (needAlloc)
            {
                _meshes = new Mesh[count];
                _meshNormScales = new float[count];
                _batchCount = new int[count];
                _matrices = new Matrix4x4[count][];
                for (int v = 0; v < count; v++)
                    _matrices[v] = new Matrix4x4[MaxGround + MaxSky];
            }
            for (int v = 0; v < count; v++)
            {
                if (_matrices[v] == null) _matrices[v] = new Matrix4x4[MaxGround + MaxSky];
                Mesh m = resolved[v];
                _meshes[v] = m;
                if (normalizeMeshSize && m)
                {
                    Vector3 ext = m.bounds.extents;
                    float maxExt = Mathf.Max(ext.x, Mathf.Max(ext.y, ext.z));
                    _meshNormScales[v] = maxExt > 1e-4f ? 0.5f / maxExt : 1f;
                }
                else
                {
                    _meshNormScales[v] = 1f;
                }
            }
            return countChanged;
        }

#if UNITY_EDITOR
        public static void LoadEditorAsteroidMeshes(List<Mesh> target)
        {
            target.Clear();
            if (!UnityEditor.AssetDatabase.IsValidFolder(DefaultMeshesFolder)) return;
            var pathSet = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (string filter in new[] { "t:Model", "t:Mesh" })
            {
                string[] guids = UnityEditor.AssetDatabase.FindAssets(filter, new[] { DefaultMeshesFolder });
                for (int i = 0; i < guids.Length; i++)
                    pathSet.Add(UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]));
            }
            var paths = new List<string>(pathSet);
            paths.Sort(System.StringComparer.Ordinal);
            for (int i = 0; i < paths.Count; i++)
            {
                Object[] all = UnityEditor.AssetDatabase.LoadAllAssetsAtPath(paths[i]);
                for (int j = 0; j < all.Length; j++)
                    if (all[j] is Mesh m && !target.Contains(m)) target.Add(m);
            }
        }

        [ContextMenu("Load asteroid mesh assets")]
        void ContextLoadAsteroidMeshes()
        {
            var list = new List<Mesh>();
            LoadEditorAsteroidMeshes(list);
            if (list.Count > 0)
            {
                asteroidMeshes = list.ToArray();
                UnityEditor.EditorUtility.SetDirty(this);
            }
        }
#endif

        /// <summary>This GameObject's layer (setup puts it on StageWorld, the only layer Cam_LED
        /// renders); if it was left on Default, fall back to StageWorld by name.</summary>
        int DrawLayer()
        {
            if (gameObject.layer != 0) return gameObject.layer;
            int l = LayerMask.NameToLayer("StageWorld");
            return l >= 0 ? l : 0;
        }

        /// <summary>Re-scatter every rock on the ground (asleep) and rebuild the sky layer.</summary>
        [ContextMenu("Reset rocks to ground")]
        public void Reseed()
        {
            uint s = (uint)seed * 2654435761u + 0x51ED27u;
            if (s == 0) s = 1;
            _nGround = Mathf.Clamp(groundCount, 0, MaxGround);
            _nSky = Mathf.Clamp(skyCount, 0, MaxSky);
            Vector3 o = transform.position;
            float smin = Mathf.Max(0.02f, sizeRange.x), smax = Mathf.Max(smin, sizeRange.y);
            float a1 = 1f - sizeExponent;
            float pMin = Mathf.Pow(smin, a1), pMax = Mathf.Pow(smax, a1);

            for (int i = 0; i < _nGround; i++)
            {
                ref Rock r = ref _rocks[i];
                // power-law size: inverse CDF of p(s) ~ s^-exponent
                r.Size = Mathf.Pow(Mathf.Lerp(pMin, pMax, Rand(ref s)), 1f / a1);
                r.Radius = r.Size * 0.5f * 0.85f;
                r.InvMass = 1f / Mathf.Max(1e-3f, r.Size * r.Size * r.Size);
                Vector3 p = Vector3.zero;
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    float tz = Mathf.Pow(Rand(ref s), frontDensity);
                    float z = Mathf.Lerp(scatterDepth.x, scatterDepth.y, tz);
                    float hw = Mathf.Lerp(scatterHalfWidth.x, scatterHalfWidth.y, tz);
                    p = new Vector3(o.x + (Rand(ref s) * 2f - 1f) * hw, 0f, o.z + z);
                    bool clear = true;
                    for (int j = 0; j < i && clear; j++)
                    {
                        float dx = _rocks[j].Pos.x - p.x, dz = _rocks[j].Pos.z - p.z, rr = _rocks[j].Radius + r.Radius;
                        if (dx * dx + dz * dz < rr * rr) clear = false;
                    }
                    if (clear) break;
                }
                p.y = GroundY(p) + r.Radius * (1f - sink);
                r.Pos = p;
                r.Vel = Vector3.zero;
                r.Spin = Vector3.zero;
                r.Rot = Quaternion.Euler(Rand(ref s) * 360f, Rand(ref s) * 360f, Rand(ref s) * 360f);
                int variantCount = _meshes != null && _meshes.Length > 0 ? _meshes.Length : AsteroidMeshes.VariantCount;
                r.Mesh = (int)(Next(ref s) % (uint)variantCount);
                r.Hover = Mathf.Lerp(hoverBand.x, hoverBand.y, Rand(ref s));
                r.Phase = Rand(ref s) * 100f;
                r.Pending = r.Lifted = false;
                r.Asleep = r.Grounded = true;
                r.Still = 0f;
                r.LiftAt = 0f;
            }

            for (int i = 0; i < _nSky; i++)
            {
                ref SkyRock k = ref _sky[i];
                k.Azimuth = (Rand(ref s) * 2f - 1f) * skyAzimuth;
                k.Elevation = Mathf.Lerp(skyElevation.x, skyElevation.y, Rand(ref s));
                k.Size = Mathf.Lerp(skySize.x, skySize.y, Rand(ref s) * Rand(ref s)); // more small ones
                k.Distance = Mathf.Min(Mathf.Lerp(skyDistance.x, skyDistance.y, Rand(ref s)), 42.5f - k.Size * 0.6f);
                k.Phase = Rand(ref s) * 6.2831853f;
                k.Freq = Mathf.Lerp(0.015f, 0.05f, Rand(ref s));
                k.Spin = RandomUnit(ref s) * (skyDrift.y * Mathf.Lerp(0.4f, 1.2f, Rand(ref s)));
                k.Rot = Quaternion.Euler(Rand(ref s) * 360f, Rand(ref s) * 360f, Rand(ref s) * 360f);
                int variantCount = _meshes != null && _meshes.Length > 0 ? _meshes.Length : AsteroidMeshes.VariantCount;
                k.Mesh = (int)(Next(ref s) % (uint)variantCount);
            }
            _L = _prevL = 0f;
            _gesture = false;
            _pullArmed = false;
            _cuppedTime = 0f;
            _dropTimer = 0f;
            _peakUpVelY = 0f;
            _hasRecentY = false;
            _snapped = false;
        }

        /// <summary>The terrain may enable after us: put resting rocks on it once it exists.</summary>
        void SnapToTerrain()
        {
            if (!(terrain ? terrain : MoonTerrain.Instance)) return;
            for (int i = 0; i < _nGround; i++)
            {
                ref Rock r = ref _rocks[i];
                if (r.Asleep) r.Pos.y = GroundY(r.Pos) + r.Radius * (1f - sink);
            }
            _snapped = true;
        }

        void Update()
        {
            if (!_ready) return;
            if (MeshesChanged() && RebuildMeshTable())
                Reseed();
            Material expectedMat = material ? material : _runtimeMaterial;
            if (expectedMat != _boundMaterial && !BindMaterial()) return;

            if (presence <= 0.001f) return; // no sim, no draw
            if (groundCount != _nGround || skyCount != _nSky) Reseed();
            if (!_snapped) SnapToTerrain();

            if (!Application.isPlaying)
            {
                Draw(0f);
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 1f / 20f);
            UpdateLevitation(dt);
            UpdateHands(dt);

            int steps = Mathf.Clamp(Mathf.CeilToInt(dt * 90f), 1, 3);
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                _simTime += h;
                Step(h);
            }
            Draw(dt);
        }

        // ---------------------------------------------------------------- levitation

        public void UpdateLevitation(float dt)
        {
            bool poseCupped = GestureBus.IsPose(levitatePose);
            bool handsTracked = HandsState.Valid && HandsState.BothTracked;
            // Curl-based cupping only when the tracker measures curl (the projector body tracker sends -1).
            bool curlKnown = HandsState.Left.CurlKnown && HandsState.Right.CurlKnown;
            bool handsCupped = handsTracked && curlKnown && IsCupped(HandsState.Left.Curl) && IsCupped(HandsState.Right.Curl);
            bool cuppedNow = poseCupped || (acceptCuppedHands && handsCupped);

            // Track a short rolling low-water mark of hand Y even before cupping completes, so
            // raising both hands first and finishing the cup mid-lift still counts as a pull-up.
            if (handsTracked)
            {
                float curAvgY = 0.5f * (HandsState.Left.Normalised.y + HandsState.Right.Normalised.y);
                if (!_hasRecentY || curAvgY < _recentMinY)
                {
                    _recentMinY = curAvgY;
                    _hasRecentY = true;
                }
                else
                {
                    _recentMinY = Mathf.Lerp(_recentMinY, curAvgY, 1f - Mathf.Exp(-dt / 0.6f));
                }
            }
            else if (!_pullArmed && !_gesture)
            {
                _hasRecentY = false;
            }

            if (!cuppedNow)
            {
                _dropTimer += dt;
                if (_dropTimer >= cuppedDropGrace)
                {
                    _gesture = false;
                    _pullArmed = false;
                    _cuppedTime = 0f;
                    _peakUpVelY = 0f;
                }
            }
            else
            {
                _dropTimer = 0f;
                if (!requirePullUp || !handsTracked)
                {
                    _cuppedTime += dt;
                    if (_cuppedTime >= cuppedHoldTime) _gesture = true;
                }
                else
                {
                    _cuppedTime += dt;
                    float avgY = 0.5f * (HandsState.Left.Normalised.y + HandsState.Right.Normalised.y);
                    float avgVelY = 0.5f * (HandsState.Left.NormalisedVelocity.y + HandsState.Right.NormalisedVelocity.y);

                    if (!_gesture)
                    {
                        if (!_pullArmed)
                        {
                            _pullArmed = true;
                            _cupMinY = _hasRecentY ? Mathf.Min(avgY, _recentMinY) : avgY;
                            _peakUpVelY = Mathf.Max(0f, avgVelY);
                        }
                        else
                        {
                            if (avgY < _cupMinY)
                            {
                                // Track the lowest starting point while cupped so lowering then pulling up works cleanly.
                                _cupMinY = avgY;
                                _peakUpVelY = 0f;
                            }
                            if (avgVelY > _peakUpVelY) _peakUpVelY = avgVelY;
                        }

                        float rise = avgY - _cupMinY;
                        bool crispPull = rise >= liftPullHeight && Mathf.Max(avgVelY, _peakUpVelY) >= liftPullSpeed;
                        bool fullLift = rise >= liftPullHeight * 1.4f;
                        if (_cuppedTime >= cuppedHoldTime && (crispPull || fullLift))
                            _gesture = true;
                    }
                }
            }

            float target = Mathf.Max(_gesture ? 1f : 0f, levitation);
            float rate = target > _L ? 1f / Mathf.Max(0.01f, levitationTime.x) : 1f / Mathf.Max(0.01f, levitationTime.y);
            _prevL = _L;
            _L = Mathf.MoveTowards(_L, target, rate * dt);

            if (_prevL < LiftThreshold && _L >= LiftThreshold) BeginLift();
            else if (_prevL >= LiftThreshold && _L < LiftThreshold)
            {
                for (int i = 0; i < _nGround; i++)
                {
                    ref Rock r = ref _rocks[i];
                    r.Pending = r.Lifted = false;
                    r.Asleep = false; // fall back down
                }
            }
        }

        bool IsCupped(float curl) => curl >= cuppedCurl.x && curl <= cuppedCurl.y;

        /// <summary>The point on the ray eye -> point whose distance along forward is depth (point itself if behind the eye).</summary>
        public static Vector3 ProjectAlongView(Vector3 eye, Vector3 forward, Vector3 point, float depth)
        {
            Vector3 dir = point - eye;
            float along = Vector3.Dot(dir, forward);
            return along > 1e-3f ? eye + dir * (depth / along) : point;
        }

        void BeginLift()
        {
            Vector3 origin = LiftOrigin();
            _lastOrigin = origin;
            uint s = (uint)(Time.frameCount * 747796405) ^ (uint)seed;
            if (s == 0) s = 1;
            for (int i = 0; i < _nGround; i++)
            {
                ref Rock r = ref _rocks[i];
                float dx = r.Pos.x - origin.x, dz = r.Pos.z - origin.z;
                float dist = Mathf.Sqrt(dx * dx + dz * dz);
                r.LiftAt = _simTime + dist * rippleDelay + Rand(ref s) * 0.15f;
                r.Hover = Mathf.Lerp(hoverBand.x, hoverBand.y, Rand(ref s));
                r.Pending = true;
                r.Lifted = false;
            }
        }

        Vector3 LiftOrigin()
        {
            if (_hand0.Active && _hand1.Active) return (_hand0.Pos + _hand1.Pos) * 0.5f;
            if (_hand0.Active) return _hand0.Pos;
            if (_hand1.Active) return _hand1.Pos;
            Vector3 c = transform.position + boxCenter;
            if (PerformerState.Valid)
            {
                Vector3 p = PerformerState.Position;
                return new Vector3(p.x, c.y, Mathf.Max(p.z, c.z - boxExtents.z));
            }
            return new Vector3(c.x, c.y, c.z - boxExtents.z);
        }

        // ---------------------------------------------------------------- hands

        void UpdateHands(float dt)
        {
            bool valid = HandsState.Valid;
            float groundScale = Mathf.Lerp(groundedHandStrength, 1f, _L);
            _hand0 = MapHand(valid ? HandsState.Left : default, groundScale);
            _hand1 = MapHand(valid ? HandsState.Right : default, groundScale);

            bool both = _hand0.Active && _hand1.Active;
            _swirl = both && _gesture;
            if (both)
            {
                float d = Vector3.Distance(_hand0.Pos, _hand1.Pos);
                float rate = _hadBoth && dt > 0f ? (d - _handDist) / dt : 0f;
                _sepRate = Mathf.Lerp(_sepRate, rate, 1f - Mathf.Exp(-dt * 8f));
                _handDist = d;
                _swirlCenter = (_hand0.Pos + _hand1.Pos) * 0.5f;
                _shellRadius = Mathf.Clamp(d * 0.5f * shellScale, 0.6f, 5f);
            }
            else _sepRate = 0f;
            _hadBoth = both;

            if (!_hand0.Active && !_hand1.Active) return;
            // wake rocks the hands can reach
            float reach = Mathf.Max(handRadius, _shellRadius + swirlRange);
            float reach2 = reach * reach;
            for (int i = 0; i < _nGround; i++)
            {
                ref Rock r = ref _rocks[i];
                if (!r.Asleep) continue;
                if ((_hand0.Active && _hand0.Vel.sqrMagnitude > 0.04f && (r.Pos - _hand0.Pos).sqrMagnitude < reach2) ||
                    (_hand1.Active && _hand1.Vel.sqrMagnitude > 0.04f && (r.Pos - _hand1.Pos).sqrMagnitude < reach2) ||
                    (_swirl && (r.Pos - _swirlCenter).sqrMagnitude < reach2))
                    r.Asleep = false;
            }
        }

        HandField MapHand(in HandInfo info, float groundScale)
        {
            HandField f = default;
            if (!info.Tracked) return f;
            f.Active = true;
            if (useViewRayHands && viewer)
            {
                // Projector mode: the rocks must react where the audience sees the hand on the wall,
                // i.e. along Cam_LED's line of sight, at the depth the rocks live at (the hand box).
                Vector3 eye = viewer.position, fwd = viewer.forward;
                float depth = Vector3.Dot(transform.position + handBoxCenter - eye, fwd);
                f.Pos = ProjectAlongView(eye, fwd, info.Position, depth);
                f.Vel = info.Velocity * (depth / Mathf.Max(1e-3f, Vector3.Dot(info.Position - eye, fwd)));
            }
            else
            {
                f.Pos = transform.position + handBoxCenter + Vector3.Scale(info.Normalised, handBoxExtents);
                f.Vel = Vector3.Scale(info.NormalisedVelocity, handBoxExtents);
            }
            // Unknown curl (body tracker): treat the hands as cupped while the levitate pose is held.
            float c = info.CurlKnown ? info.Curl : (GestureBus.IsPose(levitatePose) ? 0.5f : 0f);
            float curl = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.55f, c));
            f.Strength = Mathf.Lerp(openHandStrength, 1f, curl) * groundScale;
            return f;
        }

        // ---------------------------------------------------------------- physics

        void Step(float dt)
        {
            float L = _L;
            float g = gravity * (1f - L);
            float linDrag = Mathf.Lerp(drag.x, drag.y, L);
            float dragFactor = 1f / (1f + linDrag * dt);
            Vector3 bc = transform.position + boxCenter;
            Vector3 bmin = bc - boxExtents, bmax = bc + boxExtents;
            bool performer = PerformerState.Valid;
            Vector3 pp = PerformerState.Position;
            float handR2 = handRadius * handRadius;
            float swirlOuter = _shellRadius + swirlRange;
            float sleep2 = sleepSpeed * sleepSpeed;
            uint s = (uint)(Time.frameCount * 2891336453u) ^ 0xA5A5A5u;
            if (s == 0) s = 1;

            for (int i = 0; i < _nGround; i++)
            {
                ref Rock r = ref _rocks[i];

                // lift-off (ripple): kick up + tumble
                if (r.Pending && _simTime >= r.LiftAt)
                {
                    r.Pending = false;
                    r.Lifted = true;
                    r.Asleep = false;
                    float k = Mathf.Lerp(0.6f, 1f, Mathf.InverseLerp(hoverBand.x, hoverBand.y, r.Hover));
                    r.Vel.y = Mathf.Max(r.Vel.y, liftSpeed * k * Mathf.Lerp(0.85f, 1.15f, Rand(ref s)));
                    r.Vel.x += (Rand(ref s) * 2f - 1f) * 0.25f;
                    r.Vel.z += (Rand(ref s) * 2f - 1f) * 0.25f;
                    float spin = tumbleSpeed * Mathf.Lerp(0.3f, 1f, Rand(ref s)) * Mathf.Sqrt(0.3f / Mathf.Max(0.1f, r.Size));
                    r.Spin = RandomUnit(ref s) * spin;
                }
                if (r.Asleep)
                {
                    if (!performer) continue;
                    float wr = performerRadius + r.Radius;
                    if ((r.Pos - pp).sqrMagnitude >= wr * wr) continue;
                    r.Asleep = false;
                }

                Vector3 a = new Vector3(0f, -g, 0f);
                float groundY = GroundY(r.Pos);

                if (r.Lifted && L > 0f)
                {
                    float targetY = groundY + r.Hover;
                    a.y += L * (hoverSpring.x * (targetY - r.Pos.y) - hoverSpring.y * r.Vel.y);
                    float t = _simTime * 0.35f + r.Phase;
                    a.x += driftAccel * L * Mathf.Sin(t * 1.3f);
                    a.y += driftAccel * L * 0.5f * Mathf.Sin(t * 0.9f + 1.7f);
                    a.z += driftAccel * L * Mathf.Cos(t * 1.1f + 0.4f);
                }

                // containment
                Vector3 pos = r.Pos;
                if (pos.x < bmin.x) a.x += (bmin.x - pos.x) * containStiffness; else if (pos.x > bmax.x) a.x += (bmax.x - pos.x) * containStiffness;
                if (pos.y > bmax.y) a.y += (bmax.y - pos.y) * containStiffness;
                if (pos.z < bmin.z) a.z += (bmin.z - pos.z) * containStiffness; else if (pos.z > bmax.z) a.z += (bmax.z - pos.z) * containStiffness;

                // hands: drag rocks along with the hand velocity
                if (_hand0.Active) HandForce(in _hand0, ref r, ref a, handR2);
                if (_hand1.Active) HandForce(in _hand1, ref r, ref a, handR2);

                // both hands cupped: swirl on a shell between the hands, spread when they move apart
                if (_swirl)
                {
                    Vector3 to = pos - _swirlCenter;
                    float d = to.magnitude;
                    if (d < swirlOuter && d > 1e-3f)
                    {
                        Vector3 radial = to / d;
                        Vector3 tangent = Vector3.Cross(Vector3.up, radial);
                        float tl = tangent.magnitude;
                        tangent = tl > 1e-3f ? tangent / tl : Vector3.right;
                        float w = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(_shellRadius, swirlOuter, d));
                        float str = 0.5f * (_hand0.Strength + _hand1.Strength);
                        Vector3 desired = tangent * swirlSpeed + radial * ((_shellRadius - d) * 0.8f);
                        a += (desired - r.Vel) * (swirlRate * w * str);
                        if (_sepRate > 0f) a += radial * (_sepRate * spreadGain * w);
                    }
                }

                // performer pushes rocks away
                if (performer)
                {
                    Vector3 to = pos - pp;
                    float rr = performerRadius + r.Radius;
                    float d2 = to.sqrMagnitude;
                    if (d2 < rr * rr)
                    {
                        float d = Mathf.Sqrt(d2);
                        Vector3 n = d > 1e-4f ? to / d : Vector3.up;
                        a += n * (performerPush * (1f - d / rr));
                    }
                }

                r.Vel += a * dt;
                r.Vel *= dragFactor;
                r.Pos += r.Vel * dt;

                // ground contact (rock rests partially sunk)
                float contactY = groundY + r.Radius * (1f - sink);
                r.Grounded = false;
                if (r.Pos.y <= contactY)
                {
                    r.Pos.y = contactY;
                    r.Grounded = true;
                    if (r.Vel.y < 0f)
                    {
                        float vy = -r.Vel.y;
                        r.Vel.y = vy > 0.12f ? vy * groundRestitution : 0f;
                        if (vy > 0.3f)
                        {
                            // impact: lose some horizontal speed, scramble the spin a little
                            r.Vel.x *= 0.8f; r.Vel.z *= 0.8f;
                            r.Spin = r.Spin * 0.6f + new Vector3(r.Vel.z, 0f, -r.Vel.x) / Mathf.Max(0.05f, r.Radius) * 0.3f;
                        }
                    }
                    float f = Mathf.Exp(-groundFriction * dt * (1f - L * 0.8f));
                    r.Vel.x *= f; r.Vel.z *= f;
                    r.Spin *= f;
                }

                // tumble
                float w2 = r.Spin.sqrMagnitude;
                if (w2 > 1e-8f)
                {
                    float wl = Mathf.Sqrt(w2);
                    r.Rot = SafeNormalize(Quaternion.AngleAxis(wl * dt * Mathf.Rad2Deg, r.Spin / wl) * r.Rot);
                }

                // sleep when resting
                if (r.Grounded && !r.Lifted && !r.Pending && r.Vel.sqrMagnitude < sleep2 && w2 < 0.01f)
                {
                    r.Still += dt;
                    if (r.Still > 0.5f)
                    {
                        r.Asleep = true;
                        r.Vel = Vector3.zero;
                        r.Spin = Vector3.zero;
                        r.Rot = Quaternion.Normalize(r.Rot);
                        r.Still = 0f;
                    }
                }
                else r.Still = 0f;
            }

            Collide();
        }

        void HandForce(in HandField hf, ref Rock r, ref Vector3 a, float handR2)
        {
            Vector3 to = r.Pos - hf.Pos;
            float d2 = to.sqrMagnitude;
            if (d2 >= handR2) return;
            float k = 1f - Mathf.Sqrt(d2) / handRadius;
            float w = k * k * hf.Strength;
            Vector3 delta = (hf.Vel - r.Vel) * (handDrag * w);
            // While gravity is on (not levitating), hands should not pull grounded rocks up into the air.
            if (_L < LiftThreshold && r.Grounded && delta.y > 0f) delta.y = 0f;
            a += delta;
        }

        void Collide()
        {
            for (int i = 0; i < _nGround; i++)
            {
                ref Rock a = ref _rocks[i];
                for (int j = i + 1; j < _nGround; j++)
                {
                    ref Rock b = ref _rocks[j];
                    if (a.Asleep && b.Asleep) continue;
                    Vector3 d = b.Pos - a.Pos;
                    float rr = a.Radius + b.Radius;
                    float d2 = d.sqrMagnitude;
                    if (d2 >= rr * rr || d2 < 1e-10f) continue;

                    float dist = Mathf.Sqrt(d2);
                    Vector3 n = d / dist;
                    float wsum = a.InvMass + b.InvMass;
                    float pen = rr - dist;
                    // positional separation (by inverse mass), horizontal only for two resting rocks
                    Vector3 corr = n * (pen / wsum);
                    if (a.Grounded && b.Grounded) corr.y = 0f;
                    a.Pos -= corr * a.InvMass;
                    b.Pos += corr * b.InvMass;

                    float vn = Vector3.Dot(b.Vel - a.Vel, n);
                    if (vn < 0f)
                    {
                        float jImp = -(1f + rockRestitution) * vn / wsum;
                        a.Vel -= n * (jImp * a.InvMass);
                        b.Vel += n * (jImp * b.InvMass);
                        if (-vn > 0.15f) { a.Asleep = false; b.Asleep = false; a.Still = b.Still = 0f; }
                    }
                }
            }
        }

        float GroundY(Vector3 worldPos)
        {
            MoonTerrain t = terrain ? terrain : MoonTerrain.Instance;
            return t ? t.HeightAt(worldPos) : 0f;
        }

        // ---------------------------------------------------------------- rendering

        void Draw(float dt)
        {
            if (_meshes == null || _meshes.Length == 0) return;
            int variantCount = _meshes.Length;
            float ps = Mathf.SmoothStep(0f, 1f, presence);
            for (int v = 0; v < variantCount; v++) _batchCount[v] = 0;

            for (int i = 0; i < _nGround; i++)
            {
                ref Rock r = ref _rocks[i];
                Vector3 p = r.Pos;
                p.y -= r.Radius * (1f - ps); // shrink into the ground
                int v = r.Mesh % variantCount;
                _matrices[v][_batchCount[v]++] = Matrix4x4.TRS(p, SafeNormalize(r.Rot), Vector3.one * (r.Size * ps * _meshNormScales[v]));
            }

            Vector3 centre = new Vector3(0f, 4f, 0f);
            float baseAz = 0f;
            if (viewer)
            {
                Vector3 f = viewer.forward;
                if (f.x * f.x + f.z * f.z > 1e-4f) baseAz = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            }
            float t = Application.isPlaying ? Time.time : 0f;
            for (int i = 0; i < _nSky; i++)
            {
                ref SkyRock k = ref _sky[i];
                float az = (baseAz + k.Azimuth + skyDrift.x * Mathf.Sin(t * k.Freq + k.Phase)) * Mathf.Deg2Rad;
                float el = (k.Elevation + skyDrift.x * 0.3f * Mathf.Sin(t * k.Freq * 0.7f + k.Phase * 1.9f)) * Mathf.Deg2Rad;
                float ce = Mathf.Cos(el);
                Vector3 p = centre + new Vector3(Mathf.Sin(az) * ce, Mathf.Sin(el), Mathf.Cos(az) * ce) * k.Distance;
                if (dt > 0f)
                {
                    float w = k.Spin.magnitude;
                    if (w > 1e-6f) k.Rot = SafeNormalize(Quaternion.AngleAxis(w * dt * Mathf.Rad2Deg, k.Spin / w) * k.Rot);
                }
                int v = k.Mesh % variantCount;
                _matrices[v][_batchCount[v]++] = Matrix4x4.TRS(p, SafeNormalize(k.Rot), Vector3.one * (k.Size * ps * _meshNormScales[v]));
            }

            _rp.layer = DrawLayer();
            var bounds = new Bounds(centre, new Vector3(90f, 90f, 90f));
            bounds.Encapsulate(new Bounds(transform.position + boxCenter, boxExtents * 2f + Vector3.one * 8f));
            _rp.worldBounds = bounds;
            for (int v = 0; v < variantCount; v++)
                if (_batchCount[v] > 0 && _meshes[v])
                    Graphics.RenderMeshInstanced(in _rp, _meshes[v], 0, _matrices[v], _batchCount[v]);
        }

        static Quaternion SafeNormalize(Quaternion q)
        {
            float mag2 = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (mag2 < 1e-8f) return Quaternion.identity;
            float inv = 1f / Mathf.Sqrt(mag2);
            return new Quaternion(q.x * inv, q.y * inv, q.z * inv, q.w * inv);
        }

        // ---------------------------------------------------------------- random

        static uint Next(ref uint s)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            return s;
        }

        static float Rand(ref uint s) => (Next(ref s) & 0xFFFFFF) / 16777216f;

        static Vector3 RandomUnit(ref uint s)
        {
            float z = Rand(ref s) * 2f - 1f;
            float a = Rand(ref s) * 6.2831853f;
            float r = Mathf.Sqrt(1f - z * z);
            return new Vector3(r * Mathf.Cos(a), r * Mathf.Sin(a), z);
        }

        void OnValidate()
        {
            presence = Mathf.Clamp01(presence);
            levitation = Mathf.Clamp01(levitation);
            handRadius = Mathf.Max(0.1f, handRadius);
            liftPullHeight = Mathf.Clamp(liftPullHeight, 0.02f, 0.8f);
            liftPullSpeed = Mathf.Max(0f, liftPullSpeed);
            cuppedHoldTime = Mathf.Max(0f, cuppedHoldTime);
            cuppedDropGrace = Mathf.Max(0f, cuppedDropGrace);
        }

        void OnDrawGizmosSelected()
        {
            Vector3 o = transform.position;
            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.8f);
            Gizmos.DrawWireCube(o + boxCenter, boxExtents * 2f);
            Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.8f);
            Gizmos.DrawWireCube(o + handBoxCenter, handBoxExtents * 2f);
            if (Application.isPlaying)
            {
                Gizmos.color = Color.magenta;
                if (_hand0.Active) Gizmos.DrawWireSphere(_hand0.Pos, handRadius);
                if (_hand1.Active) Gizmos.DrawWireSphere(_hand1.Pos, handRadius);
                if (_swirl) Gizmos.DrawWireSphere(_swirlCenter, _shellRadius);
                Gizmos.color = Color.white;
                Gizmos.DrawSphere(_lastOrigin, 0.2f);
            }
            Gizmos.color = new Color(0.6f, 0.6f, 1f, 0.3f);
            Gizmos.DrawWireSphere(new Vector3(0f, 4f, 0f), skyDistance.y);
        }
    }
}
