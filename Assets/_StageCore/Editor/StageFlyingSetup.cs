// One-click, repeatable setup for the Desk PoC (Phase 1 - 3):
//   StageFlying > Setup > 1. HDRP asset   - StageHDRP_Performant.asset (checklist 2.3-B) + Quality / Player wiring
//   StageFlying > Setup > 2. Volume profiles - VP_Ocean (Gradient Sky) / VP_Space (HDRI Sky) / VP_Previs, Exposure Fixed
//   StageFlying > Setup > 3. Build main scene - Main_StageFlying_PoC_HDRP.unity
//        (Phase 3: layers, RT_LED, Cam_LED rig + Spout sender, Virtual LED Stage + Cam_Audience)
//        (Phase 4: Volume_Space + Volume_Ocean, star dust, _Show = Timeline TL_Show_60s +
//         timecode sync + Live Control panel + Art-Net sample)
//        (space phase: MoonGround lunar terrain, VFX_Asteroids, Hands = two-hand tracking)
//   StageFlying > Setup > 4. Add Moon + Asteroids + Hands to open scene - adds / updates only those
//        objects (+ materials, lunar palette, VP_* overrides) in the open scene, keeping manual
//        tweaks; optionally rebuilds TL_Show_60s and re-binds it
//   StageFlying > Setup > Run all (1 -> 2 -> 3; 3 already contains everything 4 adds)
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
            fog2.enabled.value = false; // crisp lunar horizon against the starfield
            ApplyLunarVolumeOverrides(space, ocean);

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

        static T GetOrAdd<T>(VolumeProfile p) where T : VolumeComponent
            => p.TryGet(out T c) ? c : p.Add<T>(false);

        /// <summary>
        /// Lunar look of the space phase, non-destructive (also used by menu 4 on existing profiles):
        /// no fog (crisp horizon), shadow distance that covers the whole moon ground, near-black
        /// indirect light (the HDRI sky ambient would grey out the crater shadows). The ocean
        /// overrides the indirect multiplier back to 1, so the blend follows oceanMix.
        /// </summary>
        static void ApplyLunarVolumeOverrides(VolumeProfile space, VolumeProfile ocean)
        {
            if (space)
            {
                GetOrAdd<Fog>(space).enabled.Override(false);
                GetOrAdd<HDShadowSettings>(space).maxShadowDistance.Override(90f);
                GetOrAdd<IndirectLightingController>(space).indirectDiffuseLightingMultiplier.Override(0.12f);
            }
            if (ocean)
                GetOrAdd<IndirectLightingController>(ocean).indirectDiffuseLightingMultiplier.Override(1f);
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

        // ------------------------------------------------------------------ Moon / asteroid materials
        const string RegolithDetailPath = MaterialsDir + "/T_MoonRegolith_Detail.png";
        const string AsteroidsDir = "Assets/_VFX/Asteroids";
        const string AsteroidTexturesDir = AsteroidsDir + "/Textures";
        const string AsteroidPrefabsDir = AsteroidsDir + "/Prefabs";

        /// <summary>
        /// M_MoonRegolith: HDRP/Lit, grey, smoothness 0.05. The large-scale albedo (dark crater bowls,
        /// bright ejecta, maria) comes from MoonTerrain at runtime (_BaseColorMap via property block);
        /// the fine grain is a tileable HDRP detail map (R albedo, G/A normal, B smoothness) ~2 m per tile.
        /// M_Asteroid: HDRP/Lit textured rock with normal + mask map, GPU instancing on (Graphics.RenderMeshInstanced).
        /// </summary>
        static (Material moon, Material asteroid) MoonMaterials()
        {
            var detail = RegolithDetailTexture();
            var moon = Mat("M_MoonRegolith", "HDRP/Lit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.50f, 0.49f, 0.48f));
                m.SetFloat("_Smoothness", 0.05f);
                m.SetFloat("_Metallic", 0f);
                if (detail)
                {
                    m.SetTexture("_DetailMap", detail);
                    m.SetTextureScale("_DetailMap", new Vector2(40f, 40f)); // the mesh UV spans the ~82 m disc
                    m.SetFloat("_DetailAlbedoScale", 1.2f);
                    m.SetFloat("_DetailNormalScale", 1.0f);
                    m.SetFloat("_DetailSmoothnessScale", 0f);
                }
            });
            var astBase = AssetDatabase.LoadAssetAtPath<Texture2D>(AsteroidTexturesDir + "/T_Asteroid_BaseColor.png");
            var astNorm = AssetDatabase.LoadAssetAtPath<Texture2D>(AsteroidTexturesDir + "/T_Asteroid_Normal.png");
            var astMask = AssetDatabase.LoadAssetAtPath<Texture2D>(AsteroidTexturesDir + "/T_Asteroid_MaskMap.png");
            var asteroid = Mat("M_Asteroid", "HDRP/Lit", m =>
            {
                m.SetColor("_BaseColor", astBase ? new Color(0.72f, 0.68f, 0.64f) : new Color(0.34f, 0.30f, 0.26f));
                m.SetFloat("_Smoothness", 0.1f);
                m.SetFloat("_Metallic", 0f);
                if (astBase) m.SetTexture("_BaseColorMap", astBase);
                if (astNorm) { m.SetTexture("_NormalMap", astNorm); m.SetFloat("_NormalScale", 1.15f); }
                if (astMask)
                {
                    m.SetTexture("_MaskMap", astMask);
                    m.SetFloat("_MetallicRemapMin", 0f);
                    m.SetFloat("_MetallicRemapMax", 0.5f);
                    m.SetFloat("_SmoothnessRemapMin", 0f);
                    m.SetFloat("_SmoothnessRemapMax", 0.35f);
                    m.SetFloat("_AORemapMin", 0.25f);
                    m.SetFloat("_AORemapMax", 1f);
                }
                m.enableInstancing = true;
            });
            return (moon, asteroid);
        }

        /// <summary>Tileable 512^2 regolith grain (generated once, then kept: delete the PNG to regenerate).</summary>
        static Texture2D RegolithDetailTexture()
        {
            if (!File.Exists(RegolithDetailPath))
            {
                Directory.CreateDirectory(MaterialsDir);
                const int N = 512;
                var h = new float[N * N];
                var rng = new System.Random(4711);
                // periodic value-noise fBm
                int[] periods = { 8, 16, 32, 64, 128 };
                float[] amps = { 1f, 0.55f, 0.35f, 0.22f, 0.14f };
                for (int o = 0; o < periods.Length; o++)
                {
                    int P = periods[o];
                    var lat = new float[P * P];
                    for (int i = 0; i < lat.Length; i++) lat[i] = (float)rng.NextDouble();
                    for (int y = 0; y < N; y++)
                        for (int x = 0; x < N; x++)
                        {
                            float fx = x * P / (float)N, fy = y * P / (float)N;
                            int x0 = (int)fx, y0 = (int)fy;
                            float tx = fx - x0, ty = fy - y0;
                            tx = tx * tx * (3f - 2f * tx); ty = ty * ty * (3f - 2f * ty);
                            int x1 = (x0 + 1) % P, y1 = (y0 + 1) % P;
                            float a = Mathf.Lerp(lat[y0 * P + x0], lat[y0 * P + x1], tx);
                            float b = Mathf.Lerp(lat[y1 * P + x0], lat[y1 * P + x1], tx);
                            h[y * N + x] += (Mathf.Lerp(a, b, ty) - 0.5f) * amps[o];
                        }
                }
                // small craterlets (wrapped, so the tile stays seamless)
                for (int c = 0; c < 70; c++)
                {
                    float cx = (float)rng.NextDouble() * N, cy = (float)rng.NextDouble() * N;
                    float r = Mathf.Lerp(3f, 22f, Mathf.Pow((float)rng.NextDouble(), 2.5f));
                    int ext = Mathf.CeilToInt(r * 2f);
                    for (int dy = -ext; dy <= ext; dy++)
                        for (int dx = -ext; dx <= ext; dx++)
                        {
                            float t = Mathf.Sqrt(dx * dx + dy * dy) / r;
                            if (t >= 2f) continue;
                            float v = t < 1f ? -0.6f * (1f - t * t) + 0.15f * t * t * t : 0.15f * (2f - t) * (2f - t);
                            int px = (((int)cx + dx) % N + N) % N, py = (((int)cy + dy) % N + N) % N;
                            h[py * N + px] += v;
                        }
                }
                var tex = new Texture2D(N, N, TextureFormat.RGBA32, false, true);
                var px32 = new Color32[N * N];
                const float normalStrength = 6f;
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        float hx = h[y * N + (x + 1) % N] - h[y * N + (x + N - 1) % N];
                        float hy = h[((y + 1) % N) * N + x] - h[((y + N - 1) % N) * N + x];
                        var n = new Vector3(-hx * normalStrength, -hy * normalStrength, 1f).normalized;
                        float alb = Mathf.Clamp01(0.5f + h[y * N + x] * 0.35f);
                        px32[y * N + x] = new Color32((byte)(alb * 255f), (byte)((n.y * 0.5f + 0.5f) * 255f), 128, (byte)((n.x * 0.5f + 0.5f) * 255f));
                    }
                tex.SetPixels32(px32);
                tex.Apply(false);
                File.WriteAllBytes(RegolithDetailPath, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(RegolithDetailPath);
                if (AssetImporter.GetAtPath(RegolithDetailPath) is TextureImporter ti)
                {
                    ti.textureType = TextureImporterType.Default;
                    ti.sRGBTexture = false;              // HDRP detail maps are linear data
                    ti.alphaSource = TextureImporterAlphaSource.FromInput;
                    ti.wrapMode = TextureWrapMode.Repeat;
                    ti.mipmapEnabled = true;
                    ti.anisoLevel = 4;
                    ti.textureCompression = TextureImporterCompression.CompressedHQ;
                    ti.SaveAndReimport();
                }
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(RegolithDetailPath);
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
        ///   moon ground: 1 from 0 s, cut to 0 in one frame at ~24.35 s (oceanMix ~0.95, the instant the
        ///                seabed pops in, under the portal flash which peaks at 24.75 s)
        ///   asteroids:   fade in 0-2 s, hold, fade out 19-21.5 s (gone early in the portal)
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
            // oceanMix is a smoothstep from s0 to s1: it reaches 0.95 at ~87 % (= seabed swap)
            float moonCut = s0 + 0.87f * (s1 - s0);
            Curve("moonPresence", true, 0f, 1f, moonCut, 1f, moonCut + 1f / 30f, 0f, L, 0f);
            Curve("asteroidPresence", false, 0f, 0f, 2f, 1f, s0 - 1f, 1f, s0 + 1.5f, 0f, L, 0f);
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

            // --- space phase: lunar ground, asteroid field, two-hand tracking
            var (moon, asteroids, _) = AddMoonAsteroidsHands(stage.transform, vfxRoot.transform, camGo.transform, receiver, mapper);
            ApplyLunarPalette(env);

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
            SetRef(state, "moon", moon);
            SetRef(state, "asteroids", asteroids);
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

            AddPlungeDemo(performer, motion, showGo, state, director, sync, env, bubbles, fish, camGo.transform, backdrop.transform, panel);

            AddProjectorMode(systems, mapper, rig, motion, new[] { body.GetComponent<Renderer>(), head.GetComponent<Renderer>() }, cableGo, asteroids);

            EditorSceneManager.SaveScene(scene, ScenePath);
            var list = new System.Collections.Generic.List<EditorBuildSettingsScene> { new EditorBuildSettingsScene(ScenePath, true) };
            foreach (var s in EditorBuildSettings.scenes) if (s.path != ScenePath) list.Add(new EditorBuildSettingsScene(s.path, false));
            EditorBuildSettings.scenes = list.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("[StageFlying] Scene built: " + ScenePath);
        }

        // ------------------------------------------------------------------ Moon + asteroids + hands
        /// <summary>Sets an object reference by field name; warns (instead of throwing) if the field is missing.</summary>
        static void SetRef(Object target, string field, Object value)
        {
            if (!target) return;
            var so = new SerializedObject(target);
            var p = so.FindProperty(field);
            if (p == null || p.propertyType != SerializedPropertyType.ObjectReference)
            {
                Debug.LogWarning($"[StageFlying] {target.GetType().Name}.{field} not found (renamed?): wire it by hand in the Inspector.");
                return;
            }
            p.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static GameObject ChildOf(Transform parent, string name)
        {
            var t = parent.Find(name);
            if (t) return t.gameObject;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        static T GetOrAddComponent<T>(GameObject go) where T : Component
            => go.TryGetComponent(out T c) ? c : go.AddComponent<T>();

        /// <summary>
        /// Creates or updates (idempotent: existing objects are reused, so transform / Inspector tweaks
        /// survive) MoonGround (Stage), VFX_Asteroids (VFX) and Hands (Stage), all on the LED camera layer.
        /// </summary>
        static (MoonTerrain, AsteroidField, HandsMotion) AddMoonAsteroidsHands(
            Transform stage, Transform vfx, Transform ledCamera, OscPerformerReceiver receiver, StageCoordinateMapper mapper)
        {
            var (mMoon, mAsteroid) = MoonMaterials();

            var moonGo = ChildOf(stage, "MoonGround");
            var moon = GetOrAddComponent<MoonTerrain>(moonGo); // adds MeshFilter + MeshRenderer
            var moonR = moonGo.GetComponent<MeshRenderer>();
            moonR.sharedMaterial = mMoon;
            moonR.shadowCastingMode = ShadowCastingMode.On;   // craters shadow themselves under the low sun
            moonR.receiveShadows = true;
            SetLayer(moonGo, LayerWorld);

            var astGo = ChildOf(vfx, "VFX_Asteroids");
            var asteroids = GetOrAddComponent<AsteroidField>(astGo);
            SetRef(asteroids, "material", mAsteroid);
            AssignAsteroidMeshes(asteroids);
            BuildAsteroidPrefabs(mAsteroid);
            SetRef(asteroids, "terrain", moon);
            SetRef(asteroids, "viewer", ledCamera);
            SetLayer(astGo, LayerWorld);

            var handsGo = ChildOf(stage, "Hands");
            var hands = GetOrAddComponent<HandsMotion>(handsGo);
            SetRef(hands, "receiver", receiver);
            SetRef(hands, "mapper", mapper);
            return (moon, asteroids, hands);
        }

        /// <summary>Space palette of StageEnvironment: harsh low white sun, near-black ambient + faint earthshine.</summary>
        static void ApplyLunarPalette(StageEnvironment env)
        {
            if (!env) return;
            var so = new SerializedObject(env);
            void C(string f, Color v) { var p = so.FindProperty(f); if (p != null) p.colorValue = v; else Debug.LogWarning("[StageFlying] StageEnvironment." + f + " missing"); }
            void F(string f, float v) { var p = so.FindProperty(f); if (p != null) p.floatValue = v; else Debug.LogWarning("[StageFlying] StageEnvironment." + f + " missing"); }
            void V(string f, Vector3 v) { var p = so.FindProperty(f); if (p != null) p.vector3Value = v; else Debug.LogWarning("[StageFlying] StageEnvironment." + f + " missing"); }
            void B(string f, bool v) { var p = so.FindProperty(f); if (p != null) p.boolValue = v; else Debug.LogWarning("[StageFlying] StageEnvironment." + f + " missing"); }
            C("spaceLightColor", new Color(1f, 0.98f, 0.95f));
            F("spaceKeyLightLux", 12000f);
            C("spaceAmbientTop", new Color(0.02f, 0.03f, 0.06f));
            C("spaceAmbientBottom", new Color(0.004f, 0.004f, 0.006f));
            B("driveKeyLightAngle", true);
            V("oceanLightEuler", new Vector3(72f, -20f, 0f));
            V("spaceLightEuler", new Vector3(18f, -65f, 0f));
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        [MenuItem("StageFlying/Setup/4. Add Moon + Asteroids + Hands to open scene", priority = 14)]
        public static void AddMoonAsteroidsHandsToOpenScene()
        {
            const FindObjectsInactive inc = FindObjectsInactive.Include;
            var mapper = Object.FindFirstObjectByType<StageCoordinateMapper>(inc);
            var env = Object.FindFirstObjectByType<StageEnvironment>(inc);
            var state = Object.FindFirstObjectByType<ShowSceneState>(inc);
            var receiver = Object.FindFirstObjectByType<OscPerformerReceiver>(inc);
            var rig = Object.FindFirstObjectByType<StageCameraRig>(inc);
            Transform cam = null;
            if (rig && rig.LedCamera) cam = rig.LedCamera.transform;
            else { var camGo = GameObject.Find("Cam_LED"); if (camGo) cam = camGo.transform; }
            if (!mapper || !env)
            {
                EditorUtility.DisplayDialog("StageFlying", "The open scene has no Stage (StageCoordinateMapper) or VFX (StageEnvironment) object.\nBuild the scene with 'StageFlying/Setup/3. Build main scene' first.", "OK");
                return;
            }
            if (!state) Debug.LogWarning("[StageFlying] no ShowSceneState in the scene: moon / asteroids are not driven by the Timeline.");
            if (!receiver) Debug.LogWarning("[StageFlying] no OscPerformerReceiver in the scene: Hands has no input.");
            if (!cam) Debug.LogWarning("[StageFlying] Cam_LED not found: AsteroidField.viewer left empty.");

            EnsureLayers();
            var (moon, asteroids, _) = AddMoonAsteroidsHands(mapper.transform, env.transform, cam, receiver, mapper);
            ApplyLunarPalette(env);

            var space = AssetDatabase.LoadAssetAtPath<VolumeProfile>(SpaceProfile);
            var ocean = AssetDatabase.LoadAssetAtPath<VolumeProfile>(OceanProfile);
            ApplyLunarVolumeOverrides(space, ocean);
            if (space) Persist(space);
            if (ocean) Persist(ocean);

            if (state)
            {
                SetRef(state, "moon", moon);
                SetRef(state, "asteroids", asteroids);

                if (!state.TryGetComponent(out PlayableDirector director))
                    director = Object.FindFirstObjectByType<PlayableDirector>(inc);
                bool rebuilt = false;
                if (director && EditorUtility.DisplayDialog("StageFlying",
                        "Rebuild the show Timeline (TL_Show_60s) with the moon / asteroid curves?\n\n" +
                        "Hand edits made to TL_Show_60s in the Timeline window are lost. 'Keep' leaves the Timeline as it is " +
                        "(the moon then shows during the whole space + portal phase, asteroids stay off until you key asteroidPresence).",
                        "Rebuild + re-bind", "Keep"))
                {
                    if (director.playableAsset)
                        foreach (var o in director.playableAsset.outputs)
                            if (o.sourceObject) director.ClearGenericBinding(o.sourceObject);
                    var (timeline, animTrack, musicTrack) = BuildTimeline();
                    director.playableAsset = timeline;
                    var animator = GetOrAddComponent<Animator>(state.gameObject);
                    director.SetGenericBinding(animTrack, animator);
                    if (musicTrack && state.TryGetComponent(out AudioSource audio)) director.SetGenericBinding(musicTrack, audio);
                    EditorUtility.SetDirty(director);
                    rebuilt = true;
                }
                if (!rebuilt)
                {
                    // no curves for the new fields: show moon + asteroids statically in space (ShowSceneState hides them in the ocean)
                    var so = new SerializedObject(state);
                    var mp = so.FindProperty("moonPresence");
                    if (mp != null) mp.floatValue = 1f;
                    var ap = so.FindProperty("asteroidPresence");
                    if (ap != null) ap.floatValue = 1f;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                EditorUtility.SetDirty(state);
            }

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(mapper.gameObject.scene);
            Debug.Log("[StageFlying] MoonGround, VFX_Asteroids and Hands added / updated in " + mapper.gameObject.scene.name + " (save the scene).");
        }

        static void AssignAsteroidMeshes(AsteroidField asteroids)
        {
            if (!asteroids) return;
            var meshes = new System.Collections.Generic.List<Mesh>();
            AsteroidField.LoadEditorAsteroidMeshes(meshes);
            if (meshes.Count == 0) return;
            var so = new SerializedObject(asteroids);
            var prop = so.FindProperty("asteroidMeshes");
            if (prop == null) return;
            prop.arraySize = meshes.Count;
            for (int i = 0; i < meshes.Count; i++)
                prop.GetArrayElementAtIndex(i).objectReferenceValue = meshes[i];
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asteroids);
        }

        static void BuildAsteroidPrefabs(Material asteroidMat)
        {
            var meshes = new System.Collections.Generic.List<Mesh>();
            AsteroidField.LoadEditorAsteroidMeshes(meshes);
            if (meshes.Count == 0) return;
            Directory.CreateDirectory(AsteroidPrefabsDir);
            int layer = L(LayerWorld);
            if (layer < 0) layer = 0;
            for (int i = 0; i < meshes.Count; i++)
            {
                var mesh = meshes[i];
                if (!mesh) continue;
                string prefabName = mesh.name.StartsWith("SM_") ? "PF_" + mesh.name.Substring(3) : "PF_" + mesh.name;
                string path = $"{AsteroidPrefabsDir}/{prefabName}.prefab";
                var go = new GameObject(prefabName) { layer = layer };
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = asteroidMat;
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
                PrefabUtility.SaveAsPrefabAsset(go, path);
                Object.DestroyImmediate(go);
            }
        }

        [MenuItem("StageFlying/Setup/5. Build Asteroid Prefabs & Assign Assets", priority = 15)]
        public static void BuildAsteroidAssetsAndAssign()
        {
            EnsureLayers();
            var (_, mAsteroid) = MoonMaterials();
            BuildAsteroidPrefabs(mAsteroid);
            var fields = Object.FindObjectsByType<AsteroidField>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var f in fields)
            {
                SetRef(f, "material", mAsteroid);
                AssignAsteroidMeshes(f);
                EditorSceneManager.MarkSceneDirty(f.gameObject.scene);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[StageFlying] Asteroid prefabs built in {AsteroidPrefabsDir} and assigned to {fields.Length} AsteroidField(s).");
        }

        static (MathFlightPilot, OceanPlungeController) AddPlungeDemo(
            GameObject performerGo, PerformerMotion motion, GameObject showGo, ShowSceneState state,
            PlayableDirector director, ShowTimecodeSync sync, StageEnvironment env, ParticleField bubbles,
            FishBoids fish, Transform camLed, Transform backdrop, LiveControlPanel panel)
        {
            var pilot = GetOrAddComponent<MathFlightPilot>(performerGo);
            var pilotSo = new SerializedObject(pilot);
            var pat = pilotSo.FindProperty("pattern");
            if (pat != null) pat.enumValueIndex = (int)MathFlightPilot.Pattern.SpaceFlightOnly;
            pilotSo.ApplyModifiedPropertiesWithoutUndo();

            SetRef(motion, "pilot", pilot);
            var mso = new SerializedObject(motion);
            var fs = mso.FindProperty("flightSource");
            if (fs != null) fs.enumValueIndex = (int)PerformerMotion.FlightSource.MathPilot;
            mso.ApplyModifiedPropertiesWithoutUndo();

            var plunge = GetOrAddComponent<OceanPlungeController>(showGo);
            SetRef(plunge, "sceneState", state);
            SetRef(plunge, "director", director);
            SetRef(plunge, "timecodeSync", sync);
            SetRef(plunge, "environment", env);
            SetRef(plunge, "bubbles", bubbles);
            SetRef(plunge, "fish", fish);
            SetRef(plunge, "viewer", camLed);
            SetRef(plunge, "backdrop", backdrop);
            SetRef(plunge, "pilot", pilot);
            var pso = new SerializedObject(plunge);
            var im = pso.FindProperty("interactiveMode");
            if (im != null) im.boolValue = true;
            var autoSw = pso.FindProperty("autoSwitchByAltitude");
            if (autoSw != null) autoSw.boolValue = false;
            pso.ApplyModifiedPropertiesWithoutUndo();

            if (state)
            {
                var stSo = new SerializedObject(state);
                void SetF(string f, float v) { var p = stSo.FindProperty(f); if (p != null) p.floatValue = v; }
                SetF("oceanMix", 0f);
                SetF("portal", 0f);
                SetF("starPresence", 1f);
                SetF("moonPresence", 1f);
                SetF("asteroidPresence", 1f);
                SetF("bubblePresence", 0f);
                SetF("fishPresence", 0f);
                SetF("rayPresence", 0f);
                stSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(state);
            }

            if (panel)
            {
                SetRef(panel, "plunge", plunge);
                SetRef(panel, "flightPilot", pilot);
                EditorUtility.SetDirty(panel);
            }
            EditorUtility.SetDirty(motion);
            EditorUtility.SetDirty(plunge);
            return (pilot, plunge);
        }

        [MenuItem("StageFlying/Setup/6. Add Ocean Plunge & Math Pilot to open scene", priority = 16)]
        public static void AddPlungeDemoToOpenScene()
        {
            const FindObjectsInactive inc = FindObjectsInactive.Include;
            var motion = Object.FindFirstObjectByType<PerformerMotion>(inc);
            var state = Object.FindFirstObjectByType<ShowSceneState>(inc);
            var env = Object.FindFirstObjectByType<StageEnvironment>(inc);
            var fish = Object.FindFirstObjectByType<FishBoids>(inc);
            var panel = Object.FindFirstObjectByType<LiveControlPanel>(inc);
            var rig = Object.FindFirstObjectByType<StageCameraRig>(inc);

            if (!motion || !state)
            {
                Debug.LogError("[StageFlying] Open scene is missing PerformerMotion or ShowSceneState.");
                return;
            }

            if (!state.TryGetComponent(out PlayableDirector director))
                director = Object.FindFirstObjectByType<PlayableDirector>(inc);
            if (!state.TryGetComponent(out ShowTimecodeSync sync))
                sync = Object.FindFirstObjectByType<ShowTimecodeSync>(inc);

            ParticleField bubbles = null;
            var bubblesGo = GameObject.Find("VFX_InteractiveBubbles_8K");
            if (bubblesGo) bubbles = bubblesGo.GetComponent<ParticleField>();

            Transform camLed = rig && rig.LedCamera ? rig.LedCamera.transform : GameObject.Find("Cam_LED")?.transform;
            Transform backdrop = GameObject.Find("OceanBackdrop")?.transform;

            AddPlungeDemo(motion.gameObject, motion, state.gameObject, state, director, sync, env, bubbles, fish, camLed, backdrop, panel);
            var scene = state.gameObject.scene;
            EditorSceneManager.MarkSceneDirty(scene);
            if (!string.IsNullOrEmpty(scene.path))
                EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[StageFlying] MathFlightPilot + OceanPlungeController wired and saved in " + scene.name);
        }
        // ------------------------------------------------------------------ Level 2 projector mode
        /// <summary>Level 2 projector mode: inactive unless StageFlying.exe -sfProjector (see ProjectorMode).</summary>
        static void AddProjectorMode(GameObject systems, StageCoordinateMapper mapper, StageCameraRig rig, PerformerMotion motion,
                                     Renderer[] proxy, GameObject cable, AsteroidField asteroids)
        {
            var pm = GetOrAddComponent<ProjectorMode>(systems);
            pm.Configure(mapper, rig, motion, proxy, cable ? new[] { cable } : new GameObject[0], asteroids);
            EditorUtility.SetDirty(pm);
        }

        [MenuItem("StageFlying/Setup/7. Add Projector Mode to open scene", priority = 17)]
        public static void AddProjectorModeToOpenScene()
        {
            const FindObjectsInactive inc = FindObjectsInactive.Include;
            var receiver = Object.FindFirstObjectByType<OscPerformerReceiver>(inc);
            var mapper = Object.FindFirstObjectByType<StageCoordinateMapper>(inc);
            var rig = Object.FindFirstObjectByType<StageCameraRig>(inc);
            var motion = Object.FindFirstObjectByType<PerformerMotion>(inc);
            var asteroids = Object.FindFirstObjectByType<AsteroidField>(inc);
            if (!receiver || !mapper || !rig || !motion)
            {
                Debug.LogError("[StageFlying] Open scene is missing OscPerformerReceiver, StageCoordinateMapper, StageCameraRig or PerformerMotion.");
                return;
            }
            var proxy = new System.Collections.Generic.List<Renderer>();
            foreach (var n in new[] { "ProxyBody", "ProxyHead" })
            {
                var t = motion.transform.Find(n);
                if (t && t.TryGetComponent(out Renderer r)) proxy.Add(r);
            }
            var cable = Object.FindFirstObjectByType<CableRig>(inc);
            AddProjectorMode(receiver.gameObject, mapper, rig, motion, proxy.ToArray(), cable ? cable.gameObject : null, asteroids);
            var scene = mapper.gameObject.scene;
            EditorSceneManager.MarkSceneDirty(scene);
            if (!string.IsNullOrEmpty(scene.path)) EditorSceneManager.SaveScene(scene);
            Debug.Log($"[StageFlying] ProjectorMode wired ({proxy.Count} proxy renderers, cable={(cable ? "yes" : "no")}) and saved in {scene.name}");
        }
    }
}
