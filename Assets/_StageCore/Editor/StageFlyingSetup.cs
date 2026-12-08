// One-click, repeatable setup for the Desk PoC (Phase 1 - 3):
//   StageFlying > Setup > 1. HDRP asset   - StageHDRP_Performant.asset (checklist 2.3-B) + Quality / Player wiring
//   StageFlying > Setup > 2. Volume profiles - VP_Ocean (Gradient Sky) / VP_Space (HDRI Sky) / VP_Previs, Exposure Fixed
//   StageFlying > Setup > 3. Build main scene - Main_StageFlying_PoC_HDRP.unity
//        (Phase 3: layers, RT_LED, Cam_LED rig + Spout sender, Virtual LED Stage + Cam_Audience)
//        (Phase 4: Volume_Space + Volume_Ocean, star dust, _Show = Timeline TL_Show_60s +
//         timecode sync + Live Control panel + Art-Net sample)
//   StageFlying > Setup > Run all
using System.IO;
using Klak.Spout;
using StageFlying.Cameras;
using StageFlying.Show;
using StageFlying.VFX;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace StageFlying.EditorTools
{
    public static class StageFlyingSetup
    {
        const string SettingsDir = "Assets/Settings";
        const string SourceAsset = SettingsDir + "/HDRP Performant.asset";
        const string StageAsset = SettingsDir + "/StageHDRP_Performant.asset";
        const string OceanProfile = SettingsDir + "/VP_Ocean.asset";
        const string SpaceProfile = SettingsDir + "/VP_Space.asset";
        const string MaterialsDir = "Assets/_Shaders/Materials";
        const string PrevisProfile = SettingsDir + "/VP_Previs.asset";
        const string ScenePath = "Assets/_Scenes/Main_StageFlying_PoC_HDRP.unity";
        const string RenderTexturesDir = "Assets/_RenderTextures";
        const string ShowDir = "Assets/_Show";
        const string TimelinePath = ShowDir + "/TL_Show_60s.playable";
        const string MusicPath = ShowDir + "/Audio/ShowMusic_60s.wav"; // tools/make_show_music.py
        public const float ShowLength = 60f;
        const string SpoutResourcesGuid = "f449ebbe2051c2e4d993eaa773a410de"; // KlakSpout Editor/SpoutResources.asset
        public const float FixedEV100 = 9f;

        // Layer layout (indices are fixed so scene / culling masks stay stable).
        // Live circus = one output (LED wall behind the performer), no foreground layer.
        public const string LayerWorld = "StageWorld";    // everything Cam_LED renders: VFX + environment
        public const string LayerPrevis = "StagePrevis";  // Virtual LED Stage, proxy, cable: Cam_Audience only
        public const string LayerPrevisVolume = "Previs_Volume";
        static readonly (int index, string name)[] Layers = { (8, LayerWorld), (9, LayerPrevis), (10, LayerPrevisVolume) };
        // Names used by the earlier two-layer (FG/BG) setup; cleared when found.
        static readonly string[] ObsoleteLayers = { "StageVFX", "StageBG", "FG_Volume" };

        public const int LedWidth = 1920, LedHeight = 1080; // Spout output resolution (KH: 1080p, 8-bit)

        [MenuItem("StageFlying/Setup/Run all", priority = 0)]
        public static void RunAll()
        {
            CreateHdrpAsset();
            CreateVolumeProfiles();
            BuildScene();
        }

        // ------------------------------------------------------------------ HDRP asset
        [MenuItem("StageFlying/Setup/1. HDRP asset (StageHDRP_Performant)", priority = 11)]
        public static void CreateHdrpAsset()
        {
            if (!File.Exists(StageAsset) && !AssetDatabase.CopyAsset(SourceAsset, StageAsset))
            {
                Debug.LogError($"[StageFlying] Could not copy {SourceAsset}");
                return;
            }
            var asset = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(StageAsset);
            var so = new SerializedObject(asset);
            const string r = "m_RenderPipelineSettings.";
            void B(string p, bool v) { var sp = so.FindProperty(r + p); if (sp != null) sp.boolValue = v; else Debug.LogWarning("[StageFlying] missing " + p); }
            void I(string p, int v) { var sp = so.FindProperty(r + p); if (sp == null) { Debug.LogWarning("[StageFlying] missing " + p); return; } if (sp.propertyType == SerializedPropertyType.Enum) sp.enumValueIndex = v; else sp.intValue = v; }

            I("colorBufferFormat", 1);           // R11G11B10
            I("msaaSampleCount", 0);             // MSAA off
            I("supportedLitShaderMode", 0);      // Forward only: no GBuffer per camera (VRAM)
            B("supportRayTracing", false);
            B("supportVFXRayTracing", false);
            B("supportSSR", false);
            B("supportSSRTransparent", false);
            B("supportSSAO", false);
            B("supportSSGI", false);
            B("supportSubsurfaceScattering", false);
            B("supportVolumetrics", false);      // enable later only for Local Volumetric Fog (Low)
            B("supportVolumetricClouds", false);
            B("supportWater", false);
            B("supportDecals", false);
            B("supportDistortion", false);
            B("supportTransparentBackface", false);
            B("supportTransparentDepthPrepass", false);
            B("supportTransparentDepthPostpass", false);
            B("supportMotionVectors", false);    // no TAA / motion blur
            B("supportLightLayers", false);
            B("supportVariableRateShading", false);
            B("supportScreenSpaceLensFlare", false);
            B("supportDataDrivenLensFlare", false);
            B("lowresTransparentSettings.enabled", false);
            B("hdShadowInitParams.supportScreenSpaceShadows", false);
            I("hdShadowInitParams.maxShadowRequests", 8);
            I("hdShadowInitParams.punctualLightShadowAtlas.shadowAtlasResolution", 1024);
            I("hdShadowInitParams.areaLightShadowAtlas.shadowAtlasResolution", 512);
            I("hdShadowInitParams.cachedPunctualLightShadowAtlas", 512);
            I("hdShadowInitParams.cachedAreaLightShadowAtlas", 512);
            I("hdShadowInitParams.maxDirectionalShadowMapResolution", 1024);
            I("lightLoopSettings.maxPunctualLightsOnScreen", 64);
            I("lightLoopSettings.maxAreaLightsOnScreen", 8);
            I("lightLoopSettings.maxDecalsOnScreen", 16);
            I("lightLoopSettings.reflectionProbeCacheSize", 8);
            I("lightLoopSettings.maxEnvLightsOnScreen", 8);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);

            // Quality: point the Performant level at the stage asset, keep it the default everywhere.
            var qs = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0];
            var qso = new SerializedObject(qs);
            var levels = qso.FindProperty("m_QualitySettings");
            int performant = -1;
            for (int i = 0; i < levels.arraySize; i++)
            {
                var lvl = levels.GetArrayElementAtIndex(i);
                var excluded = lvl.FindPropertyRelative("excludedTargetPlatforms");
                if (lvl.FindPropertyRelative("name").stringValue == "Performant")
                {
                    performant = i;
                    lvl.FindPropertyRelative("customRenderPipeline").objectReferenceValue = asset;
                    excluded.ClearArray();
                }
                else if (excluded != null)
                {
                    // Only Performant ships in the Standalone build: fewer HDRP assets -> fewer shader variants.
                    bool has = false;
                    for (int k = 0; k < excluded.arraySize; k++) has |= excluded.GetArrayElementAtIndex(k).stringValue == "Standalone";
                    if (!has) { excluded.InsertArrayElementAtIndex(excluded.arraySize); excluded.GetArrayElementAtIndex(excluded.arraySize - 1).stringValue = "Standalone"; }
                }
            }
            if (performant >= 0)
            {
                var perPlatform = qso.FindProperty("m_PerPlatformDefaultQuality");
                for (int i = 0; perPlatform != null && i < perPlatform.arraySize; i++)
                    perPlatform.GetArrayElementAtIndex(i).FindPropertyRelative("second").intValue = performant;
            }
            qso.ApplyModifiedPropertiesWithoutUndo();
            if (performant >= 0) QualitySettings.SetQualityLevel(performant, true);
            GraphicsSettings.defaultRenderPipeline = asset;
            // Spout / OBS: Unity must keep rendering at full rate when OBS has focus.
            PlayerSettings.runInBackground = true;
            PlayerSettings.visibleInBackground = true;
            AssetDatabase.SaveAssets();
            Debug.Log($"[StageFlying] {StageAsset} configured and assigned to Quality '{(performant >= 0 ? QualitySettings.names[performant] : "?")}' + Graphics default.");
        }

        // ------------------------------------------------------------------ Volume profiles
        [MenuItem("StageFlying/Setup/2. Volume profiles (VP_Ocean, VP_Space)", priority = 12)]
        public static void CreateVolumeProfiles()
        {
            var ocean = LoadOrCreate<VolumeProfile>(OceanProfile);
            ClearProfile(ocean);
            var ve = ocean.Add<VisualEnvironment>(true);
#pragma warning disable CS0618
            ve.skyType.value = (int)SkyType.Gradient;
#pragma warning restore CS0618
            ve.skyType.overrideState = true;
            var grad = ocean.Add<GradientSky>(true);
            grad.top.value = new Color(0.10f, 0.42f, 0.55f);
            grad.middle.value = new Color(0.02f, 0.16f, 0.28f);
            grad.bottom.value = new Color(0.00f, 0.03f, 0.07f);
            grad.gradientDiffusion.value = 1.2f;
            grad.exposure.value = FixedEV100; // sky colours display as authored under the fixed exposure
            AddCommon(ocean, bloomIntensity: 0.12f);
            var fog = ocean.Add<Fog>(true);
            fog.enabled.value = true;
            fog.meanFreePath.value = 28f;
            fog.maximumHeight.value = 60f;
            fog.enableVolumetricFog.value = false;

            var space = LoadOrCreate<VolumeProfile>(SpaceProfile);
            ClearProfile(space);
            var ve2 = space.Add<VisualEnvironment>(true);
#pragma warning disable CS0618
            ve2.skyType.value = (int)SkyType.HDRI;
#pragma warning restore CS0618
            ve2.skyType.overrideState = true;
            var hdri = space.Add<HDRISky>(true);
            var cube = AssetDatabase.LoadAssetAtPath<Cubemap>("Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipelineResources/Texture/DefaultHDRISky.exr");
            if (cube) hdri.hdriSky.value = cube; // placeholder until a starfield HDRI is imported
            hdri.exposure.value = FixedEV100 - 4f;
            AddCommon(space, bloomIntensity: 0.25f);
            var fog2 = space.Add<Fog>(true);
            fog2.enabled.value = false;

            // Pre-vis (Cam_Audience only): dark arena, no fog, no tonemapping - the LED wall
            // already shows the tonemapped RT_LED image and must not be tonemapped twice.
            var previs = LoadOrCreate<VolumeProfile>(PrevisProfile);
            ClearProfile(previs);
            var ve3 = previs.Add<VisualEnvironment>(true);
#pragma warning disable CS0618
            ve3.skyType.value = (int)SkyType.Gradient;
#pragma warning restore CS0618
            ve3.skyType.overrideState = true;
            var grad3 = previs.Add<GradientSky>(true);
            grad3.top.value = new Color(0.05f, 0.05f, 0.06f);
            grad3.middle.value = new Color(0.03f, 0.03f, 0.035f);
            grad3.bottom.value = new Color(0.01f, 0.01f, 0.01f);
            grad3.exposure.value = FixedEV100;
            var exp3 = previs.Add<Exposure>(true);
            exp3.mode.value = ExposureMode.Fixed;
            exp3.fixedExposure.value = FixedEV100;
            var tm3 = previs.Add<Tonemapping>(true);
            tm3.mode.value = TonemappingMode.None;
            var fog3 = previs.Add<Fog>(true);
            fog3.enabled.value = false;
            var bloom3 = previs.Add<Bloom>(true);
            bloom3.intensity.value = 0f;

            Persist(ocean);
            Persist(space);
            Persist(previs);
            AssetDatabase.SaveAssets();
            Debug.Log("[StageFlying] VP_Ocean (Gradient Sky), VP_Space (HDRI Sky), VP_Previs written, Exposure Fixed EV100=" + FixedEV100);
        }

        static void AddCommon(VolumeProfile p, float bloomIntensity)
        {
            var exp = p.Add<Exposure>(true);
            exp.mode.value = ExposureMode.Fixed;
            exp.fixedExposure.value = FixedEV100;
            var tm = p.Add<Tonemapping>(true);
            tm.mode.value = TonemappingMode.ACES;
            var bloom = p.Add<Bloom>(true);
            bloom.intensity.value = bloomIntensity;
            bloom.quality.value = (int)ScalableSettingLevelParameter.Level.Low;
            var ao = p.Add<ScreenSpaceAmbientOcclusion>(true);
            ao.intensity.value = 0f;
            var cs = p.Add<ContactShadows>(true);
            cs.enable.value = false;
            var sss = p.Add<ScreenSpaceReflection>(true);
            sss.enabled.value = false;
        }

        /// <summary>
        /// VolumeProfile.Add() only creates the components in memory: they must be stored as
        /// sub-assets or the profile is empty after the next domain reload / Editor restart.
        /// </summary>
        static void Persist(VolumeProfile p)
        {
            foreach (var c in p.components)
            {
                if (!c || AssetDatabase.IsSubAsset(c)) continue;
                c.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                AssetDatabase.AddObjectToAsset(c, p);
            }
            EditorUtility.SetDirty(p);
        }

        static void ClearProfile(VolumeProfile p)
        {
            foreach (var c in p.components.ToArray()) { p.Remove(c.GetType()); Object.DestroyImmediate(c, true); }
            foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(p)))
                if (sub is VolumeComponent) Object.DestroyImmediate(sub, true);
        }

        static T LoadOrCreate<T>(string path) where T : ScriptableObject
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a) return a;
            a = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(a, path);
            return a;
        }

        // ------------------------------------------------------------------ Materials
        static Material Mat(string name, string shaderName, System.Action<Material> setup = null)
        {
            Directory.CreateDirectory(MaterialsDir);
            string path = $"{MaterialsDir}/{name}.mat";
            var shader = Shader.Find(shaderName);
            if (!shader) { Debug.LogError("[StageFlying] shader not found: " + shaderName); return null; }
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
            m.shader = shader;
            setup?.Invoke(m);
            if (shaderName.StartsWith("HDRP/")) HDMaterial.ValidateMaterial(m);
            EditorUtility.SetDirty(m);
            return m;
        }

        // ------------------------------------------------------------------ Phase 3 helpers
        static void EnsureLayers()
        {
            var tm = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tm.FindProperty("layers");
            for (int i = 8; i < layers.arraySize; i++)
            {
                var sp = layers.GetArrayElementAtIndex(i);
                bool ours = System.Array.IndexOf(ObsoleteLayers, sp.stringValue) >= 0;
                foreach (var (index, name) in Layers) ours |= name == sp.stringValue && index != i; // one of ours, wrong slot
                if (ours) sp.stringValue = "";
            }
            foreach (var (index, name) in Layers)
            {
                var sp = layers.GetArrayElementAtIndex(index);
                if (sp.stringValue == name) continue;
                if (!string.IsNullOrEmpty(sp.stringValue))
                    Debug.LogWarning($"[StageFlying] layer {index} '{sp.stringValue}' renamed to '{name}'");
                sp.stringValue = name;
            }
            tm.ApplyModifiedPropertiesWithoutUndo();
        }

        static int L(string name) => LayerMask.NameToLayer(name);
        static int Mask(params string[] names) => LayerMask.GetMask(names);

        static void SetLayer(GameObject go, string layer)
        {
            int l = L(layer);
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = l;
        }

        /// <summary>RT_LED: 1920x1080, R8G8B8A8_UNorm, no mips, no depth (HDRP keeps its own).</summary>
        static RenderTexture OutputRT(string name)
        {
            Directory.CreateDirectory(RenderTexturesDir);
            string path = $"{RenderTexturesDir}/{name}.renderTexture";
            var rt = AssetDatabase.LoadAssetAtPath<RenderTexture>(path);
            var desc = new RenderTextureDescriptor(LedWidth, LedHeight, GraphicsFormat.R8G8B8A8_UNorm, 0)
            { useMipMap = false, autoGenerateMips = false, msaaSamples = 1, sRGB = false };
            if (!rt)
            {
                rt = new RenderTexture(desc) { name = name };
                AssetDatabase.CreateAsset(rt, path);
            }
            else
            {
                rt.Release();
                rt.descriptor = desc;
            }
            rt.filterMode = FilterMode.Bilinear;
            rt.wrapMode = TextureWrapMode.Clamp;
            EditorUtility.SetDirty(rt);
            return rt;
        }

        static SpoutSender AddSpoutSender(Transform parent, string objectName, string spoutName, RenderTexture source)
        {
            var go = new GameObject(objectName);
            go.transform.SetParent(parent, false);
            var s = go.AddComponent<SpoutSender>();
            s.SetResources(AssetDatabase.LoadAssetAtPath<SpoutResources>(AssetDatabase.GUIDToAssetPath(SpoutResourcesGuid)));
            var so = new SerializedObject(s);
            so.FindProperty("_spoutName").stringValue = spoutName;
            so.FindProperty("_keepAlpha").boolValue = false;
            so.FindProperty("_captureMethod").enumValueIndex = (int)CaptureMethod.Texture;
            so.FindProperty("_sourceTexture").objectReferenceValue = source;
            so.ApplyModifiedPropertiesWithoutUndo();
            return s;
        }

        static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = m;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        // ------------------------------------------------------------------ Phase 4 Timeline
        /// <summary>
        /// TL_Show_60s: one Animation track driving ShowSceneState + the music.
        ///   00:00-00:20 space (star dust)            00:20-00:25 water portal (space -> ocean blend)
        ///   00:25-01:00 ocean: bubbles 24-26 s, fish 25-29 s, god rays 25-28 s
        /// Rebuilt from scratch every run (edit the curves here, not in the Timeline window).
        /// </summary>
        static (TimelineAsset, AnimationTrack, AudioTrack) BuildTimeline()
        {
            Directory.CreateDirectory(ShowDir);
            if (File.Exists(TimelinePath)) AssetDatabase.DeleteAsset(TimelinePath);
            var tl = ScriptableObject.CreateInstance<TimelineAsset>();
            tl.name = "TL_Show_60s";
            AssetDatabase.CreateAsset(tl, TimelinePath);
            tl.editorSettings.frameRate = 30.0;
            tl.durationMode = TimelineAsset.DurationMode.FixedLength;
            tl.fixedDuration = ShowLength;

            float s0 = ShowTimecodeSync.SpaceEnd, s1 = ShowTimecodeSync.PortalEnd, L = ShowLength;
            var clip = new AnimationClip { name = "ShowSceneState_60s" };
            void Curve(string field, bool linear, params float[] tv)
            {
                var c = new AnimationCurve();
                for (int i = 0; i < tv.Length; i += 2) c.AddKey(new Keyframe(tv[i], tv[i + 1]));
                var mode = linear ? AnimationUtility.TangentMode.Linear : AnimationUtility.TangentMode.ClampedAuto;
                for (int i = 0; i < c.length; i++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(c, i, mode);
                    AnimationUtility.SetKeyRightTangentMode(c, i, mode);
                }
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(ShowSceneState), field), c);
            }
            Curve("oceanMix", false, 0f, 0f, s0, 0f, s1, 1f, L, 1f);
            Curve("portal", true, 0f, 0f, s0, 0f, s1, 1f, s1 + 1f / 30f, 0f, L, 0f);
            Curve("starPresence", false, 0f, 0f, 2f, 1f, s0 + 2f, 1f, s1, 0f, L, 0f);
            Curve("bubblePresence", false, 0f, 0f, s1 - 1f, 0f, s1 + 1f, 1f, L, 1f);
            Curve("fishPresence", false, 0f, 0f, s1, 0f, s1 + 4f, 1f, L, 1f);
            Curve("rayPresence", false, 0f, 0f, s1, 0f, s1 + 3f, 1f, L, 1f);
            AssetDatabase.AddObjectToAsset(clip, tl);

            var anim = tl.CreateTrack<AnimationTrack>(null, "Scene state");
            var tc = anim.CreateClip(clip);
            tc.start = 0;
            tc.duration = L;
            tc.displayName = "Space | Portal | Ocean";

            AudioTrack music = null;
            var audioClip = AssetDatabase.LoadAssetAtPath<AudioClip>(MusicPath);
            if (audioClip)
            {
                music = tl.CreateTrack<AudioTrack>(null, "Music");
                var mc = music.CreateClip(audioClip);
                mc.start = 0;
                mc.duration = Mathf.Min(L, audioClip.length);
            }
            else Debug.LogWarning("[StageFlying] " + MusicPath + " missing: run python tools/make_show_music.py");

            EditorUtility.SetDirty(tl);
            AssetDatabase.SaveAssets();
            return (tl, anim, music);
        }

        // ------------------------------------------------------------------ Scene
        [MenuItem("StageFlying/Setup/3. Build main scene", priority = 13)]
        public static void BuildScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EnsureLayers();
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var mFish = Mat("M_FishSchool", "StageFlying/FishVertexSwim");
            var mBubbles = Mat("M_Bubbles", "StageFlying/ParticleAdditive", m =>
            { m.SetColor("_Color", new Color(0.55f, 0.85f, 1f)); m.SetFloat("_Style", 0); m.SetFloat("_Intensity", 1.1f); m.SetFloat("_Twinkle", 0.15f); });
            var mDust = Mat("M_CableDust", "StageFlying/ParticleAdditive", m =>
            { m.SetColor("_Color", new Color(0.8f, 0.95f, 1f)); m.SetFloat("_Style", 1); m.SetFloat("_Intensity", 1.6f); m.SetFloat("_Twinkle", 0.8f); m.SetFloat("_SpeedStretch", 0.8f); });
            var mStars = Mat("M_StarDust", "StageFlying/ParticleAdditive", m =>
            { m.SetColor("_Color", new Color(0.85f, 0.9f, 1f)); m.SetFloat("_Style", 1); m.SetFloat("_Intensity", 1.4f); m.SetFloat("_Twinkle", 0.9f); m.SetFloat("_SpeedStretch", 0.5f); });
            var mRays = Mat("M_GodRays", "StageFlying/FakeGodRays");
            var mBackdrop = Mat("M_OceanBackdrop", "StageFlying/OceanBackdropFlow");
            var mSeabed = Mat("M_Seabed", "HDRP/Lit", m => { m.SetColor("_BaseColor", new Color(0.55f, 0.52f, 0.42f)); m.SetFloat("_Smoothness", 0.15f); });
            var mProxy = Mat("M_PerformerProxy", "HDRP/Lit", m => { m.SetColor("_BaseColor", new Color(0.95f, 0.55f, 0.35f)); m.SetFloat("_Smoothness", 0.4f); });
            var mCable = Mat("M_Cable", "HDRP/Lit", m => { m.SetColor("_BaseColor", new Color(0.6f, 0.6f, 0.62f)); m.SetFloat("_Metallic", 1f); m.SetFloat("_Smoothness", 0.7f); });
            var mLedWall = Mat("M_LedWall", "StageFlying/ProjectedScreen", m =>
            {
                m.SetFloat("_SrcBlend", (float)BlendMode.One); m.SetFloat("_DstBlend", (float)BlendMode.Zero);
                m.SetFloat("_ZWrite", 1f); m.SetFloat("_Cull", (float)CullMode.Back);
                m.SetFloat("_BlackLevel", 0.004f); m.renderQueue = (int)RenderQueue.Geometry;
            });
            var mArena = Mat("M_ArenaFloor", "HDRP/Lit", m => { m.SetColor("_BaseColor", new Color(0.07f, 0.07f, 0.08f)); m.SetFloat("_Smoothness", 0.35f); });

            // --- systems
            var systems = new GameObject("_Systems");
            var receiver = systems.AddComponent<OscPerformerReceiver>();
            var hud = systems.AddComponent<TrackingDebugHud>();

            // --- scene volumes: space is the base layer, ocean blends on top (ShowSceneState drives the weight)
            var spaceVolGo = new GameObject("Volume_Space");
            var spaceVol = spaceVolGo.AddComponent<Volume>();
            spaceVol.isGlobal = true;
            spaceVol.priority = 0f;
            spaceVol.sharedProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(SpaceProfile);
            var volGo = new GameObject("Volume_Ocean");
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 1f;
            vol.sharedProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(OceanProfile);

            // --- key light with the animated caustics cookie
            var lightGo = new GameObject("Key_Caustics");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            if (!lightGo.TryGetComponent<HDAdditionalLightData>(out _)) lightGo.AddComponent<HDAdditionalLightData>();
            light.intensity = 3000f; // lux, balanced for Fixed EV100 = 9
            light.color = new Color(0.8f, 0.93f, 1f);
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(72f, -20f, 0f);

            // --- stage + performer
            var stage = new GameObject("Stage");
            var mapper = stage.AddComponent<StageCoordinateMapper>();

            var seabed = GameObject.CreatePrimitive(PrimitiveType.Plane);
            seabed.name = "Seabed";
            seabed.transform.SetParent(stage.transform, false);
            seabed.transform.localScale = new Vector3(4f, 1f, 4f);
            seabed.GetComponent<Renderer>().sharedMaterial = mSeabed;
            Object.DestroyImmediate(seabed.GetComponent<Collider>());

            var performer = new GameObject("Performer");
            performer.transform.SetParent(stage.transform, false);
            var motion = performer.AddComponent<PerformerMotion>();
            var so = new SerializedObject(motion);
            so.FindProperty("receiver").objectReferenceValue = receiver;
            so.FindProperty("mapper").objectReferenceValue = mapper;
            so.ApplyModifiedPropertiesWithoutUndo();

            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "ProxyBody";
            body.transform.SetParent(performer.transform, false);
            body.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // lying along +Z = flight direction
            body.transform.localScale = new Vector3(0.45f, 0.9f, 0.3f);
            body.GetComponent<Renderer>().sharedMaterial = mProxy;
            Object.DestroyImmediate(body.GetComponent<Collider>());
            var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.name = "ProxyHead";
            head.transform.SetParent(performer.transform, false);
            head.transform.localPosition = new Vector3(0f, 0.05f, 1.0f);
            head.transform.localScale = Vector3.one * 0.26f;
            head.GetComponent<Renderer>().sharedMaterial = mProxy;
            Object.DestroyImmediate(head.GetComponent<Collider>());

            var cableGo = new GameObject("CableRig");
            cableGo.transform.SetParent(stage.transform, false);
            var cable = cableGo.AddComponent<CableRig>();
            var cableMesh = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cableMesh.name = "Cable_0.8mm";
            cableMesh.transform.SetParent(cableGo.transform, false);
            cableMesh.GetComponent<Renderer>().sharedMaterial = mCable;
            cableMesh.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            Object.DestroyImmediate(cableMesh.GetComponent<Collider>());
            var cso = new SerializedObject(cable);
            cso.FindProperty("performer").objectReferenceValue = performer.transform;
            cso.FindProperty("cableMesh").objectReferenceValue = cableMesh.transform;
            cso.ApplyModifiedPropertiesWithoutUndo();

            // --- VFX
            var vfxRoot = new GameObject("VFX");
            var env = vfxRoot.AddComponent<StageEnvironment>();
            var eso = new SerializedObject(env);
            eso.FindProperty("keyLight").objectReferenceValue = light;
            eso.FindProperty("causticsShader").objectReferenceValue = Shader.Find("Hidden/StageFlying/UnderwaterCausticsFlow");
            eso.ApplyModifiedPropertiesWithoutUndo();

            var fishCs = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/_VFX/FishBoids.compute");
            var particleCs = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/_VFX/ParticleField.compute");

            var fishGo = new GameObject("VFX_FishBoids_1K");
            fishGo.transform.SetParent(vfxRoot.transform, false);
            var fish = fishGo.AddComponent<FishBoids>();
            var fso = new SerializedObject(fish);
            fso.FindProperty("compute").objectReferenceValue = fishCs;
            fso.FindProperty("material").objectReferenceValue = mFish;
            fso.ApplyModifiedPropertiesWithoutUndo();

            var bubblesGo = new GameObject("VFX_InteractiveBubbles_8K");
            bubblesGo.transform.SetParent(vfxRoot.transform, false);
            var bubbles = bubblesGo.AddComponent<ParticleField>();
            var bso = new SerializedObject(bubbles);
            bso.FindProperty("compute").objectReferenceValue = particleCs;
            bso.FindProperty("material").objectReferenceValue = mBubbles;
            bso.FindProperty("mode").enumValueIndex = 0;
            bso.FindProperty("count").intValue = 6000;
            bso.ApplyModifiedPropertiesWithoutUndo();

            var dustGo = new GameObject("VFX_CableCamouflageDust");
            dustGo.transform.SetParent(vfxRoot.transform, false);
            var dust = dustGo.AddComponent<ParticleField>();
            var dso = new SerializedObject(dust);
            dso.FindProperty("compute").objectReferenceValue = particleCs;
            dso.FindProperty("material").objectReferenceValue = mDust;
            dso.FindProperty("mode").enumValueIndex = 1;
            dso.FindProperty("count").intValue = 1500;
            dso.FindProperty("cable").objectReferenceValue = cable;
            dso.FindProperty("rise").floatValue = 0.05f;
            dso.FindProperty("turbulence").floatValue = 0.25f;
            dso.FindProperty("drag").floatValue = 1.5f;
            dso.FindProperty("life").vector2Value = new Vector2(1.5f, 3.5f);
            dso.FindProperty("size").vector2Value = new Vector2(0.01f, 0.035f);
            dso.FindProperty("wakeStrength").floatValue = 0.5f;
            dso.ApplyModifiedPropertiesWithoutUndo();

            // space scene: slow zero-g star dust (same particle system, glint style); the performer
            // still leaves a trail / wake in it
            var starsGo = new GameObject("VFX_StarDust");
            starsGo.transform.SetParent(vfxRoot.transform, false);
            var stars = starsGo.AddComponent<ParticleField>();
            var sso = new SerializedObject(stars);
            sso.FindProperty("compute").objectReferenceValue = particleCs;
            sso.FindProperty("material").objectReferenceValue = mStars;
            sso.FindProperty("mode").enumValueIndex = 0;
            sso.FindProperty("count").intValue = 3000;
            sso.FindProperty("rise").floatValue = 0.03f;
            sso.FindProperty("turbulence").floatValue = 0.12f;
            sso.FindProperty("drag").floatValue = 0.6f;
            sso.FindProperty("life").vector2Value = new Vector2(6f, 12f);
            sso.FindProperty("size").vector2Value = new Vector2(0.012f, 0.035f);
            sso.FindProperty("trailFraction").floatValue = 0.25f;
            sso.FindProperty("wakeStrength").floatValue = 2f;
            sso.FindProperty("presence").floatValue = 0f;
            sso.ApplyModifiedPropertiesWithoutUndo();

            var raysGo = new GameObject("GodRays");
            raysGo.transform.SetParent(vfxRoot.transform, false);
            raysGo.transform.localPosition = new Vector3(0f, 10f, 1f);
            raysGo.AddComponent<MeshFilter>();
            var raysR = raysGo.AddComponent<MeshRenderer>();
            raysR.sharedMaterial = mRays;
            raysR.shadowCastingMode = ShadowCastingMode.Off;
            raysR.receiveShadows = false;
            raysGo.AddComponent<GodRayCones>();

            var backdrop = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            backdrop.name = "OceanBackdrop";
            backdrop.transform.SetParent(vfxRoot.transform, false);
            backdrop.transform.localPosition = new Vector3(0f, 4f, 0f);
            backdrop.transform.localScale = Vector3.one * 90f;
            var bdR = backdrop.GetComponent<Renderer>();
            bdR.sharedMaterial = mBackdrop;
            bdR.shadowCastingMode = ShadowCastingMode.Off;
            bdR.receiveShadows = false;
            Object.DestroyImmediate(backdrop.GetComponent<Collider>());

            // --- layers: one output (LED wall), pre-vis only for Cam_Audience
            foreach (var go in new[] { seabed, backdrop, fishGo, bubblesGo, dustGo, starsGo, raysGo }) SetLayer(go, LayerWorld);
            SetLayer(body, LayerPrevis);   // the real performer replaces the proxy on stage
            SetLayer(head, LayerPrevis);
            SetLayer(cableMesh, LayerPrevis);

            // --- LED wall camera at the audience sweet spot -> RT_LED -> Spout
            var rtLED = OutputRT("RT_LED");
            var rigGo = new GameObject("StageCameraRig");
            var camGo = new GameObject("Cam_LED");
            camGo.transform.SetParent(rigGo.transform, false);
            camGo.transform.position = new Vector3(0f, 3.6f, -13f);
            camGo.transform.LookAt(new Vector3(0f, 3.8f, 0f));
            var camLED = camGo.AddComponent<Camera>();
            var hdLED = camGo.AddComponent<HDAdditionalCameraData>();
            camLED.fieldOfView = 50f;
            camLED.nearClipPlane = 13.3f;              // set every frame by StageCameraRig
            camLED.farClipPlane = 200f;
            camLED.cullingMask = Mask(LayerWorld);
            camLED.targetTexture = rtLED;
            camLED.depth = -1;
            hdLED.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            hdLED.dithering = true;                    // 8-bit output: hide banding in the dark gradients
            hdLED.volumeLayerMask = Mask("Default");   // Global Volume (VP_Ocean): sky, fog, bloom, ACES, Exposure Fixed
            hdLED.clearColorMode = HDAdditionalCameraData.ClearColorMode.Sky;

            var rig = rigGo.AddComponent<StageCameraRig>();
            var rso = new SerializedObject(rig);
            rso.FindProperty("ledCamera").objectReferenceValue = camLED;
            rso.FindProperty("stage").objectReferenceValue = stage.transform;
            rso.ApplyModifiedPropertiesWithoutUndo();

            AddSpoutSender(rigGo.transform, "Spout_LED", "StageFlying_LED", rtLED);

            // VFX react to the performer's silhouette as seen from the sweet spot (the content
            // lives behind the flight plane, on the LED wall).
            foreach (var c in new Component[] { fish, bubbles, dust, stars })
            {
                var viewerSo = new SerializedObject(c);
                viewerSo.FindProperty("viewer").objectReferenceValue = camGo.transform;
                viewerSo.ApplyModifiedPropertiesWithoutUndo();
            }
            var envSo = new SerializedObject(env);
            envSo.FindProperty("cameraRig").objectReferenceValue = rig; // haze starts at the flight plane
            envSo.ApplyModifiedPropertiesWithoutUndo();

            // --- Virtual LED Stage pre-vis (layer StagePrevis, seen only by Cam_Audience)
            var vs = new GameObject("VirtualStage");
            var ledGo = new GameObject("LED_Wall_Curved");
            ledGo.transform.SetParent(vs.transform, false);
            ledGo.transform.localPosition = new Vector3(0f, 0f, 3.6f);
            ledGo.AddComponent<MeshFilter>();
            var ledR = ledGo.AddComponent<MeshRenderer>();
            ledR.sharedMaterial = mLedWall;
            ledR.shadowCastingMode = ShadowCastingMode.Off;
            ledR.receiveShadows = false;
            var led = ledGo.AddComponent<ProjectedScreen>();
            var lso = new SerializedObject(led);
            lso.FindProperty("sourceCamera").objectReferenceValue = camLED;
            lso.FindProperty("width").floatValue = 22f;
            lso.FindProperty("height").floatValue = 12.375f;   // 16:9
            lso.FindProperty("curveDepth").floatValue = 2f;
            lso.ApplyModifiedPropertiesWithoutUndo();

            Box("Stage_Floor", vs.transform, new Vector3(0f, -0.05f, 0f), new Vector3(16f, 0.1f, 8f), mArena);
            Box("Truss_Front", vs.transform, new Vector3(0f, 8.6f, -3.5f), new Vector3(15f, 0.3f, 0.3f), mCable);
            Box("Truss_Back", vs.transform, new Vector3(0f, 8.6f, 3.0f), new Vector3(15f, 0.3f, 0.3f), mCable);
            Box("Truss_Left", vs.transform, new Vector3(-7.35f, 8.6f, -0.25f), new Vector3(0.3f, 0.3f, 6.8f), mCable);
            Box("Truss_Right", vs.transform, new Vector3(7.35f, 8.6f, -0.25f), new Vector3(0.3f, 0.3f, 6.8f), mCable);
            Box("Audience_Riser", vs.transform, new Vector3(0f, 1.0f, -16f), new Vector3(18f, 2f, 5f), mArena);
            SetLayer(vs, LayerPrevis);

            var previsVolGo = new GameObject("Previs Volume");
            previsVolGo.transform.SetParent(vs.transform, false);
            previsVolGo.layer = L(LayerPrevisVolume);
            var pvol = previsVolGo.AddComponent<Volume>();
            pvol.isGlobal = true;
            pvol.sharedProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(PrevisProfile);

            // --- Cam_Audience: renders to the Game View / display (pre-vis + operator monitor)
            var camAudGo = new GameObject("Cam_Audience");
            camAudGo.tag = "MainCamera";
            var camAud = camAudGo.AddComponent<Camera>();
            var hdAud = camAudGo.AddComponent<HDAdditionalCameraData>();
            camAud.nearClipPlane = 0.1f;
            camAud.farClipPlane = 120f;
            camAud.cullingMask = Mask(LayerPrevis);
            camAud.depth = 0;
            hdAud.antialiasing = HDAdditionalCameraData.AntialiasingMode.FastApproximateAntialiasing;
            hdAud.volumeLayerMask = Mask(LayerPrevisVolume);
            hdAud.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
            hdAud.backgroundColorHDR = new Color(0.01f, 0.01f, 0.012f);
            var views = camAudGo.AddComponent<AudienceViewSwitcher>();
            var vso = new SerializedObject(views);
            vso.FindProperty("audienceCamera").objectReferenceValue = camAud;
            vso.ApplyModifiedPropertiesWithoutUndo();
            camAudGo.AddComponent<AudioListener>(); // show music

            // --- Phase 4 show control: Timeline + timecode chase + Live Control + Art-Net sample
            var showGo = new GameObject("_Show");
            var state = showGo.AddComponent<ShowSceneState>();
            var stso = new SerializedObject(state);
            stso.FindProperty("oceanVolume").objectReferenceValue = vol;
            stso.FindProperty("spaceVolume").objectReferenceValue = spaceVol;
            stso.FindProperty("environment").objectReferenceValue = env;
            stso.FindProperty("fish").objectReferenceValue = fish;
            stso.FindProperty("bubbles").objectReferenceValue = bubbles;
            stso.FindProperty("starDust").objectReferenceValue = stars;
            stso.FindProperty("godRays").objectReferenceValue = raysR;
            stso.FindProperty("seabed").objectReferenceValue = seabed.GetComponent<Renderer>();
            stso.ApplyModifiedPropertiesWithoutUndo();
            var animator = showGo.AddComponent<Animator>();
            var audio = showGo.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 0f;
            var director = showGo.AddComponent<PlayableDirector>();
            var (timeline, animTrack, musicTrack) = BuildTimeline();
            director.playableAsset = timeline;
            director.playOnAwake = true;
            director.extrapolationMode = DirectorWrapMode.Loop;
            director.timeUpdateMode = DirectorUpdateMode.GameTime;
            director.SetGenericBinding(animTrack, animator);
            if (musicTrack) director.SetGenericBinding(musicTrack, audio);

            var sync = showGo.AddComponent<ShowTimecodeSync>();
            var syso = new SerializedObject(sync);
            syso.FindProperty("director").objectReferenceValue = director;
            syso.FindProperty("receiver").objectReferenceValue = receiver;
            syso.ApplyModifiedPropertiesWithoutUndo();
            var artNet = showGo.AddComponent<ArtNetUplight>();

            var panel = showGo.AddComponent<LiveControlPanel>();
            var pso = new SerializedObject(panel);
            pso.FindProperty("scene").objectReferenceValue = state;
            pso.FindProperty("environment").objectReferenceValue = env;
            pso.FindProperty("fish").objectReferenceValue = fish;
            pso.FindProperty("camouflageDust").objectReferenceValue = dust;
            pso.FindProperty("performer").objectReferenceValue = motion;
            pso.FindProperty("views").objectReferenceValue = views;
            pso.FindProperty("show").objectReferenceValue = sync;
            pso.FindProperty("artNet").objectReferenceValue = artNet;
            pso.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, ScenePath);
            var list = new System.Collections.Generic.List<EditorBuildSettingsScene> { new EditorBuildSettingsScene(ScenePath, true) };
            foreach (var s in EditorBuildSettings.scenes) if (s.path != ScenePath) list.Add(new EditorBuildSettingsScene(s.path, false));
            EditorBuildSettings.scenes = list.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("[StageFlying] Scene built: " + ScenePath);
        }
    }
}
