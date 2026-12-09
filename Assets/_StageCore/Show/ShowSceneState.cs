// Scene state of the show (Phase 4). The public fields are animated by the show Timeline
// (TL_Show_60s: an Animation track bound to this GameObject's Animator) and applied every frame:
//   oceanMix        -> Volume_Ocean weight (Volume_Space is the base layer), StageEnvironment.OceanMix
//                      (key light, caustics, haze, backdrop: starfield <-> ocean), seabed on/off
//                      (the seabed pops in at oceanMix 0.95, under the portal flash)
//   portal          -> water-portal phase (backdrop ring + flash, optical-flow burst)
//   *Presence       -> star dust, bubbles, fish school, god rays fade in / out (0 = not drawn)
//   moonPresence    -> MoonTerrain.Presence: lunar ground of the space phase (cut under the portal
//                      flash; never drawn together with the seabed)
//   asteroidPresence-> AsteroidField.Presence (zero-g asteroids, levitated by the two-cupped-hands pose)
// Runs in edit mode too so scrubbing the Timeline window previews the look.
// Live Control knobs that must not be animated (volume weight, exposure) live here as properties.
using StageFlying.VFX;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace StageFlying.Show
{
    [ExecuteAlways, DefaultExecutionOrder(60)]
    public sealed class ShowSceneState : MonoBehaviour
    {
        [Header("Animated by the show Timeline")]
        [Tooltip("0 = space, 1 = ocean.")]
        [Range(0f, 1f)] public float oceanMix = 1f;
        [Tooltip("Water-portal phase 0..1 (0 = off).")]
        [Range(0f, 1f)] public float portal;
        [Range(0f, 1f)] public float starPresence;
        [Range(0f, 1f)] public float bubblePresence = 1f;
        [Range(0f, 1f)] public float fishPresence = 1f;
        [Range(0f, 1f)] public float rayPresence = 1f;
        [Tooltip("Lunar ground of the space phase (MoonTerrain).")]
        [Range(0f, 1f)] public float moonPresence;
        [Tooltip("Asteroid field of the space phase (AsteroidField).")]
        [Range(0f, 1f)] public float asteroidPresence;

        [Header("Targets")]
        [Tooltip("VP_Ocean, higher priority than the space volume; its weight follows oceanMix.")]
        [SerializeField] Volume oceanVolume;
        [Tooltip("VP_Space, the base layer (weight 1).")]
        [SerializeField] Volume spaceVolume;
        [SerializeField] StageEnvironment environment;
        [SerializeField] FishBoids fish;
        [SerializeField] ParticleField bubbles;
        [SerializeField] ParticleField starDust;
        [SerializeField] Renderer godRays;
        [SerializeField] Renderer seabed;
        [SerializeField] MoonTerrain moon;
        [SerializeField] AsteroidField asteroids;

        [Header("Live Control (not animated)")]
        [SerializeField, Range(0f, 1f)] float oceanVolumeWeight = 1f;

        MaterialPropertyBlock _mpb;
        float _lastMix = -1f;

        static readonly int IdPresence = Shader.PropertyToID("_Presence");

        /// <summary>Multiplier on the ocean volume weight (fog, bloom, sky of VP_Ocean).</summary>
        public float OceanVolumeWeight { get => oceanVolumeWeight; set => oceanVolumeWeight = Mathf.Clamp01(value); }

        /// <summary>Fixed exposure (EV100) of both scene volumes. Play Mode only: writes to the
        /// volumes' runtime profile copies, never to the VP_* assets.</summary>
        public float ExposureEV100
        {
            get => TryGetExposure(oceanVolume, false, out var e) ? e.fixedExposure.value : 9f;
            set
            {
                if (!Application.isPlaying) return;
                if (TryGetExposure(oceanVolume, true, out var a)) a.fixedExposure.value = value;
                if (TryGetExposure(spaceVolume, true, out var b)) b.fixedExposure.value = value;
            }
        }

        static bool TryGetExposure(Volume v, bool runtimeCopy, out Exposure e)
        {
            e = null;
            if (!v) return false;
            var p = runtimeCopy ? v.profile : (v.HasInstantiatedProfile() ? v.profile : v.sharedProfile);
            return p && p.TryGet(out e);
        }

        void LateUpdate() => Apply();

        void Apply()
        {
            float m = Mathf.Clamp01(oceanMix);
            if (spaceVolume) { spaceVolume.priority = 0f; spaceVolume.weight = 1f; }
            if (oceanVolume) { oceanVolume.priority = 1f; oceanVolume.weight = m * oceanVolumeWeight; }

            if (environment)
            {
                // entering the water: start the dive shallow again
                if (Application.isPlaying && _lastMix >= 0f && _lastMix < 0.5f && m >= 0.5f) environment.ResetDepth();
                environment.OceanMix = m;
                environment.Portal = portal;
            }
            _lastMix = m;

            if (fish) fish.Presence = m > 0.05f ? fishPresence : 0f;
            if (bubbles) bubbles.Presence = bubblePresence;
            if (starDust) starDust.Presence = starPresence;

            if (godRays)
            {
                _mpb ??= new MaterialPropertyBlock();
                godRays.GetPropertyBlock(_mpb);
                _mpb.SetFloat(IdPresence, rayPresence);
                godRays.SetPropertyBlock(_mpb);
                godRays.forceRenderingOff = rayPresence <= 0.001f; // not serialized: safe while previewing
            }
            // The seabed belongs to the ocean; it pops in under the portal flash at the very end of
            // the blend (earlier, its HDRP-fogged far edge cuts a dark band across the portal ring).
            if (seabed) seabed.forceRenderingOff = m < 0.95f;
            // the moon is its mirror image: gone at the same instant the seabed appears
            if (moon) moon.Presence = m < 0.95f ? moonPresence : 0f;
            if (asteroids) asteroids.Presence = m < 0.95f ? asteroidPresence : 0f;
        }
    }
}
