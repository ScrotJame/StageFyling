// Per-frame environment driver:
//  * animated caustics: a small RenderTexture regenerated each frame, used as the key
//    light's HDRP Light Cookie (native, nearly free) and as _StageCausticsTex for the
//    hand-written fish shader;
//  * stage lighting / haze globals for StageCommon.hlsl;
//  * Optical Flow: integrates performer pitch + vertical velocity into _StageFlow,
//    which scrolls the ocean backdrop (SH_OceanBackdropFlow);
//  * Phase 4 show look: OceanMix (0 = space, 1 = ocean, set by ShowSceneState from the
//    Timeline), the water-portal phase, and the Live Control knobs (light intensity, water hue).
//    Pushed as _StageLook; key light, caustics, haze and ambient blend to the space palette
//    (lunar surface: strong low white sun with hard crater shadows, the key light swings from
//    the steep ocean angle to a raking one, near-black ambient with a faint blue earthshine;
//    the caustics cookie is flat white, i.e. no caustics, at OceanMix = 0).
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace StageFlying.VFX
{
    [ExecuteAlways, DefaultExecutionOrder(-10)]
    public sealed class StageEnvironment : MonoBehaviour
    {
        public static float CurrentOceanMix { get; private set; } = 1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => CurrentOceanMix = 1f;

        public float DeepGain { get => deepGain; set => deepGain = Mathf.Max(0f, value); }
        public float ShallowGain { get => shallowGain; set => shallowGain = Mathf.Max(0f, value); }
        public float ViewerFill { get => viewerFill; set => viewerFill = Mathf.Max(0f, value); }
        /// <summary>0 = space, 1 = ocean (driven by ShowSceneState / the show Timeline).</summary>
        public float OceanMix { get => oceanMix; set => oceanMix = Mathf.Clamp01(value); }
        /// <summary>Water-portal phase 0..1 (0 = off).</summary>
        public float Portal { get => portal; set => portal = Mathf.Clamp01(value); }
        /// <summary>Live Control: key light + god-ray multiplier.</summary>
        public float LightIntensity { get => lightIntensity; set => lightIntensity = Mathf.Max(0f, value); }
        /// <summary>Live Control: water hue shift in degrees (-180..180).</summary>
        public float WaterHue { get => waterHue; set => waterHue = Mathf.Clamp(value, -180f, 180f); }
        /// <summary>Decaying high-speed plunge optical-flow envelope (0..1).</summary>
        public float PlungeEnvelope { get => _plungeEnvelope; set => _plungeEnvelope = Mathf.Clamp01(value); }
        /// <summary>Plunge splash/streak intensity (0..1, pushed as _StagePlunge.w).</summary>
        public float PlungeIntensity { get => _plungeIntensity; set => _plungeIntensity = Mathf.Clamp01(value); }
        /// <summary>Unit object-space direction on OceanBackdrop where the performer pierces the sea.</summary>
        public Vector3 PlungeDirection { get => _plungeDirection; set => _plungeDirection = value; }

        public void ClearPlunge()
        {
            _plungeEnvelope = 0f;
            _plungeIntensity = 0f;
            _plungeDirection = Vector3.forward;
            portal = 0f;
            PushPlungeGlobals();
        }

        public void PushPlungeGlobals()
        {
            Vector3 pd = _plungeDirection.sqrMagnitude > 1e-4f ? _plungeDirection.normalized : Vector3.forward;
            Shader.SetGlobalVector(IdPlunge, new Vector4(pd.x, pd.y, pd.z, _plungeIntensity));
        }

        [Header("Key light + caustics cookie")]
        [SerializeField] Light keyLight;
        [SerializeField] Shader causticsShader;
        [SerializeField, Range(64, 512)] int causticsResolution = 256;
        [SerializeField] float cookieSize = 6f;             // metres covered by one cookie tile
        [SerializeField] float causticsSpeed = 0.6f;
        [SerializeField, Range(0f, 1f)] float causticsBase = 0.3f;
        [SerializeField, Range(0f, 4f)] float causticsGain = 1.4f;

        [Header("Custom shader lighting (StageCommon.hlsl)")]
        [SerializeField] Color lightColor = new Color(0.75f, 0.9f, 1f);
        [SerializeField] Color ambientTop = new Color(0.10f, 0.28f, 0.38f);
        [SerializeField] Color ambientBottom = new Color(0.02f, 0.06f, 0.10f);
        [SerializeField] Color hazeColor = new Color(0.02f, 0.13f, 0.22f);
        [SerializeField] float hazeDensity = 0.045f;
        [SerializeField, Range(0f, 3f)] float causticsOnFish = 1f;

        [Header("Water window + depth brightness (fish, bubbles, dust, god-rays)")]
        [Tooltip("Haze starts at the flight plane: the audience-to-stage stretch is real air. Taken from this rig each frame when set.")]
        [SerializeField] StageFlying.Cameras.StageCameraRig cameraRig;
        [Tooltip("Haze start distance (m) when no rig is set.")]
        [SerializeField] float hazeStartDistance = 13f;
        [Tooltip("World Y of the deep (seabed) and shallow (surface) reference levels.")]
        [SerializeField] float deepY = 0f;
        [SerializeField] float shallowY = 8f;
        [Tooltip("Brightness multiplier at deepY / shallowY (linear in between).")]
        [SerializeField, Range(0f, 4f)] float deepGain = 1.3f;
        [SerializeField, Range(0f, 4f)] float shallowGain = 1.9f;
        [Tooltip("Fill light from the viewer on fish (the audience sits low and sees the unlit bellies).")]
        [SerializeField, Range(0f, 2f)] float viewerFill = 0.7f;

        [Header("Show look (Phase 4)")]
        [SerializeField, Range(0f, 1f)] float oceanMix = 1f;
        [SerializeField, Range(0f, 1f)] float portal = 0f;
        [Tooltip("Key light illuminance (lux) in the ocean scene at LightIntensity = 1.")]
        [SerializeField] float keyLightLux = 3000f;
        [SerializeField] Color keyLightColor = new Color(0.8f, 0.93f, 1f);
        [SerializeField, Range(0f, 3f)] float lightIntensity = 1f;
        [SerializeField, Range(-180f, 180f)] float waterHue = 0f;
        [Tooltip("Space scene palette (lunar surface): harsh white low sun, no haze, no caustics.")]
        [SerializeField] Color spaceLightColor = new Color(1f, 0.98f, 0.95f);
        [Tooltip("Custom-shader light (fish, particles) in space, relative to the ocean.")]
        [SerializeField, Range(0f, 1f)] float spaceLightFactor = 0.35f;
        [Tooltip("Key light illuminance (lux) in space at LightIntensity = 1: a strong, low sun so the moon ground gets hard crater shadows.")]
        [SerializeField] float spaceKeyLightLux = 12000f;
        [Tooltip("Custom-shader ambient in space: near black with a faint blue earthshine.")]
        [SerializeField] Color spaceAmbientTop = new Color(0.02f, 0.03f, 0.06f);
        [SerializeField] Color spaceAmbientBottom = new Color(0.004f, 0.004f, 0.006f);
        [Tooltip("Rotate the key light with OceanMix (low raking sun in space, steep in the ocean). Off = the light's own rotation is left alone.")]
        [SerializeField] bool driveKeyLightAngle = true;
        [SerializeField] Vector3 oceanLightEuler = new Vector3(72f, -20f, 0f);
        [Tooltip("Low sun from stage right, ~18 deg above the horizon: long crater shadows.")]
        [SerializeField] Vector3 spaceLightEuler = new Vector3(18f, -65f, 0f);
        [Tooltip("Extra optical-flow speed at the peak of the water portal (the dive through the surface).")]
        [SerializeField] float portalFlowBoost = 6f;
        [Tooltip("Peak extra optical-flow surge during a high-speed performer ocean plunge.")]
        [SerializeField] float plungeFlowBoost = 15f;

        [Header("Optical flow")]
        [SerializeField] float velocityGain = 1.0f;      // flow per m/s of vertical speed
        [SerializeField] float pitchGain = 2.5f;         // flow at 90 deg pitch
        [SerializeField] float lateralGain = 0.6f;
        [SerializeField] float depthGain = 0.02f;        // how fast diving darkens the backdrop
        [SerializeField] float flowSmoothing = 4f;

        RenderTexture _rt;
        Material _mat;
        Vector2 _flow;
        float _flowSpeed, _depth;
        float _plungeEnvelope, _plungeIntensity;
        Vector3 _plungeDirection = Vector3.forward;

        static readonly int IdLightDir = Shader.PropertyToID("_StageLightDir");
        static readonly int IdLightColor = Shader.PropertyToID("_StageLightColor");
        static readonly int IdAmbTop = Shader.PropertyToID("_StageAmbientTop");
        static readonly int IdAmbBottom = Shader.PropertyToID("_StageAmbientBottom");
        static readonly int IdFog = Shader.PropertyToID("_StageFogColor");
        static readonly int IdCausticsTex = Shader.PropertyToID("_StageCausticsTex");
        static readonly int IdCausticsParams = Shader.PropertyToID("_StageCausticsParams");
        static readonly int IdFlow = Shader.PropertyToID("_StageFlow");
        static readonly int IdWater = Shader.PropertyToID("_StageWaterParams");
        static readonly int IdDepthGain = Shader.PropertyToID("_StageDepthGain");
        static readonly int IdLook = Shader.PropertyToID("_StageLook");
        static readonly int IdPlunge = Shader.PropertyToID("_StagePlunge");
        static readonly int IdCTime = Shader.PropertyToID("_CausticsTime");
        static readonly int IdBase = Shader.PropertyToID("_Base");
        static readonly int IdGain = Shader.PropertyToID("_Gain");

        public RenderTexture CausticsTexture => _rt;

        void OnEnable()
        {
            if (!causticsShader) causticsShader = Shader.Find("Hidden/StageFlying/UnderwaterCausticsFlow");
            if (causticsShader) _mat = new Material(causticsShader) { hideFlags = HideFlags.HideAndDontSave };
            _rt = new RenderTexture(causticsResolution, causticsResolution, 0, RenderTextureFormat.ARGB32)
            {
                name = "RT_CausticsCookie",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                useMipMap = false,
                hideFlags = HideFlags.HideAndDontSave,
            };
            _rt.Create();
            RenderCaustics(0f);
            AssignCookie();
        }

        void OnDisable()
        {
            // Plain Light.cookie: HDAdditionalLightData.SetCookie(null) throws during domain reload.
            if (keyLight && keyLight.cookie == _rt) keyLight.cookie = null;
            if (_rt) { _rt.Release(); DestroyImmediate(_rt); }
            if (_mat) DestroyImmediate(_mat);
        }

        void AssignCookie()
        {
            if (!keyLight || !_rt) return;
            if (keyLight.TryGetComponent(out HDAdditionalLightData hd))
                hd.SetCookie(_rt, new Vector2(cookieSize, cookieSize));
            else
                keyLight.cookie = _rt;
        }

        void RenderCaustics(float t)
        {
            if (!_mat || !_rt) return;
            _mat.SetFloat(IdCTime, t);
            // space: flat cookie (no caustics); ocean: animated caustics
            _mat.SetFloat(IdBase, Mathf.Lerp(1f, causticsBase, oceanMix));
            _mat.SetFloat(IdGain, causticsGain * oceanMix);
            var prev = RenderTexture.active;
            Graphics.SetRenderTarget(_rt);
            _mat.SetPass(0);
            Graphics.DrawProceduralNow(MeshTopology.Triangles, 3);
            RenderTexture.active = prev;
            _rt.IncrementUpdateCount(); // tells the HDRP cookie atlas to re-copy it
        }

        void Update()
        {
            CurrentOceanMix = oceanMix;
            float t = (Application.isPlaying ? Time.time : (float)(System.DateTime.Now.TimeOfDay.TotalSeconds % 1000.0)) * causticsSpeed;
            RenderCaustics(t);
            if (keyLight && keyLight.cookie != _rt) AssignCookie();

            float m = oceanMix;
            Color lightCol = Color.Lerp(spaceLightColor, lightColor, m);
            if (keyLight)
            {
                keyLight.intensity = lightIntensity * Mathf.Lerp(spaceKeyLightLux, keyLightLux, m);
                keyLight.color = Color.Lerp(spaceLightColor, keyLightColor, m);
                if (driveKeyLightAngle)
                {
                    var rot = Quaternion.Slerp(Quaternion.Euler(spaceLightEuler), Quaternion.Euler(oceanLightEuler), m);
                    var lt = keyLight.transform;
                    if (Quaternion.Angle(lt.rotation, rot) > 0.01f) lt.rotation = rot; // don't dirty the scene every frame
                }
            }
            Vector3 toLight = keyLight ? -keyLight.transform.forward : Vector3.up;
            Shader.SetGlobalVector(IdLightDir, toLight);
            Shader.SetGlobalColor(IdLightColor, lightCol * Mathf.Lerp(spaceLightFactor, 1f, m) * lightIntensity);
            Shader.SetGlobalColor(IdAmbTop, Color.Lerp(spaceAmbientTop, ambientTop, m));
            Shader.SetGlobalColor(IdAmbBottom, Color.Lerp(spaceAmbientBottom, ambientBottom, m));
            Color haze = HueShift(hazeColor, waterHue);
            Shader.SetGlobalVector(IdFog, new Vector4(haze.r, haze.g, haze.b, hazeDensity * m));
            Shader.SetGlobalTexture(IdCausticsTex, _rt);
            Shader.SetGlobalVector(IdCausticsParams, new Vector4(1f / Mathf.Max(0.1f, cookieSize), causticsOnFish * m, 0f, 0f));
            Shader.SetGlobalVector(IdLook, new Vector4(lightIntensity, waterHue * Mathf.Deg2Rad, m, portal));
            PushPlungeGlobals();
            float hazeStart = cameraRig && cameraRig.LedCamera ? Mathf.Max(0f, cameraRig.FlightPlaneDistance) : hazeStartDistance;
            Shader.SetGlobalVector(IdWater, new Vector4(hazeStart, deepY, shallowY, 0f));
            Shader.SetGlobalVector(IdDepthGain, new Vector4(deepGain, shallowGain, viewerFill, 0f));

            UpdateOpticalFlow(Application.isPlaying ? Time.deltaTime : 0f);
        }

        void UpdateOpticalFlow(float dt)
        {
            float diveRate = 0f, lateral = 0f;
            if (PerformerState.Valid)
            {
                Vector3 v = PerformerState.Velocity;
                // + = sinking deeper: moving down and/or nose-down attitude. Nose-up counts as
                // climbing only while still flying: it fades out towards upright (pitch -90),
                // which is standing in the air, not climbing (vertical speed covers rising).
                float pr = Mathf.Clamp(PerformerState.Pitch, -90f, 90f) * Mathf.Deg2Rad;
                float pitch01 = pr >= 0f ? Mathf.Sin(pr) : 0.5f * Mathf.Sin(2f * pr);
                diveRate = -v.y * velocityGain + pitch01 * pitchGain * (0.4f + PerformerState.Speed * 0.3f);
                lateral = v.x * lateralGain;
            }
            // the dive through the water portal / high-speed ocean plunge: the world streams past fast
            diveRate += portalFlowBoost * Mathf.Sin(portal * Mathf.PI);
            diveRate += plungeFlowBoost * _plungeIntensity * _plungeEnvelope;
            float k = 1f - Mathf.Exp(-flowSmoothing * dt);
            _flowSpeed = Mathf.Lerp(_flowSpeed, diveRate, k);
            // world streams UP past a diving performer -> decrease the V offset
            _flow.y -= _flowSpeed * dt;
            _flow.x -= lateral * dt;
            _depth = Mathf.Clamp01(_depth + _flowSpeed * depthGain * dt);
            Shader.SetGlobalVector(IdFlow, new Vector4(_flow.x, _flow.y, _flowSpeed, _depth));
        }

        static Color HueShift(Color c, float degrees)
        {
            if (Mathf.Abs(degrees) < 0.01f) return c;
            Color.RGBToHSV(c, out float h, out float s, out float v);
            return Color.HSVToRGB(Mathf.Repeat(h + degrees / 360f, 1f), s, v);
        }

        /// <summary>Reset the accumulated dive depth (e.g. at a scene change on the Timeline).</summary>
        public void ResetDepth() { _depth = 0f; _flow = Vector2.zero; }
    }
}
