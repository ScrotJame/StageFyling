// Clock-independent Space <-> Ocean & high-speed water-plunge driver for live interactive demos.
// Runs right before ShowSceneState (order 50 vs 60): when InteractiveMode is enabled, pauses the
// 60s PlayableDirector so the performer's physical altitude & downward velocity across waterSurfaceY
// control Space -> Ocean entry, sight-line aligned water breach rings, GPU bubble cavitation bursts,
// optical-flow plunge streaks, and radial fish shockwave scattering.
using StageFlying.VFX;
using UnityEngine;
using UnityEngine.Playables;

namespace StageFlying.Show
{
    [DefaultExecutionOrder(50)]
    public sealed class OceanPlungeController : MonoBehaviour
    {
        [Header("Mode")]
        [SerializeField, Tooltip("On: interactive environment mode (pauses Timeline 60s). Off: Timeline 60s drives the show.")]
        bool interactiveMode = true;
        [SerializeField, Tooltip("Off (default): stay in Moon/Space or Ocean until the dedicated switch button/key is pressed (which triggers the plunge/ascent action). On: automatically switch whenever crossing waterSurfaceY.")]
        bool autoSwitchByAltitude = false;

        [Header("Surface & Plunge Thresholds")]
        [SerializeField, Tooltip("Virtual sea surface height in stage world metres (stage spans 0..8 m).")]
        float waterSurfaceY = 3.8f;
        [SerializeField, Tooltip("Hysteresis band (m) preventing flicker while swimming horizontally near the surface.")]
        float hysteresis = 0.35f;
        [SerializeField, Tooltip("Minimum downward speed (m/s) crossing waterSurfaceY to trigger a high-speed plunge burst.")]
        float minPlungeSpeed = 2.2f;
        [SerializeField, Tooltip("Seconds to blend Space -> Ocean on entry.")]
        float oceanEnterTime = 0.40f;
        [SerializeField, Tooltip("Seconds to blend Ocean -> Space on breach exit.")]
        float oceanExitTime = 0.65f;
        [SerializeField, Tooltip("Duration (s) of the expanding surface-breach splash ring.")]
        float splashRingDuration = 1.15f;
        [SerializeField, Tooltip("Exponential water-drag decay rate (1/s) of the high-speed plunge bubble & flow surge.")]
        float plungeDecayRate = 1.35f;

        [Header("Targets")]
        [SerializeField] ShowSceneState sceneState;
        [SerializeField] PlayableDirector director;
        [SerializeField] ShowTimecodeSync timecodeSync;
        [SerializeField] StageEnvironment environment;
        [SerializeField] ParticleField bubbles;
        [SerializeField] FishBoids fish;
        [SerializeField, Tooltip("Audience sweet spot camera (Cam_LED) for sight-line impact projection.")]
        Transform viewer;
        [SerializeField, Tooltip("OceanBackdrop sphere transform (fallback center (0,4,0), radius 45 m).")]
        Transform backdrop;
        [SerializeField] MathFlightPilot pilot;

        bool _inOcean;
        bool _hasPrevY;
        float _prevY;
        float _oceanMix;
        float _plungeEnvelope;
        float _impactIntensity;
        float _ringTime;
        bool _ringActive;
        Vector3 _impactDir = Vector3.forward;
        bool _wasInteractive;
        bool _pausedDirectorByUs;
        bool _pendingToOcean;
        bool _pendingToSpace;

        public bool InteractiveMode
        {
            get => interactiveMode;
            set => interactiveMode = value;
        }

        public bool AutoSwitchByAltitude
        {
            get => autoSwitchByAltitude;
            set => autoSwitchByAltitude = value;
        }

        public bool InOcean => _inOcean;
        public bool IsTransitionPending => _pendingToOcean || _pendingToSpace;
        public float WaterSurfaceY { get => waterSurfaceY; set => waterSurfaceY = value; }
        public float PlungeEnvelope => _plungeEnvelope;
        public Vector3 LastImpactDirection => _impactDir;

        /// <summary>Switches from Moon/Space into Ocean by launching the performer into a high-speed plunge.</summary>
        public void RequestPlungeToOcean()
        {
            interactiveMode = true;
            _pendingToOcean = true;
            _pendingToSpace = false;
            if (pilot) pilot.TriggerPlungeToOcean(pilot.LastNormalised);
        }

        /// <summary>Switches from Ocean back to Moon/Space by surging the performer upward out of the water.</summary>
        public void RequestReturnToSpace()
        {
            interactiveMode = true;
            _pendingToSpace = true;
            _pendingToOcean = false;
            if (pilot) pilot.TriggerAscentToSpace(pilot.LastNormalised);
        }

        /// <summary>Dedicated environment toggle: Space -> Ocean with plunge, or Ocean -> Space with upward ascent.</summary>
        public void ToggleEnvironmentWithAction()
        {
            if (_inOcean || _pendingToOcean) RequestReturnToSpace();
            else RequestPlungeToOcean();
        }

        public void ConfigureForRuntime(
            ShowSceneState state, PlayableDirector playableDirector, StageEnvironment env,
            ParticleField bubbleField, FishBoids fishSchool, Transform viewerTransform,
            Transform backdropTransform, MathFlightPilot flightPilot, ShowTimecodeSync sync = null)
        {
            sceneState = state;
            director = playableDirector;
            timecodeSync = sync;
            environment = env;
            bubbles = bubbleField;
            fish = fishSchool;
            viewer = viewerTransform;
            backdrop = backdropTransform;
            pilot = flightPilot;
        }

        void OnEnable()
        {
            _hasPrevY = false;
            _wasInteractive = false;
            _pausedDirectorByUs = false;
            _plungeEnvelope = 0f;
            _impactIntensity = 0f;
            _ringActive = false;
            _ringTime = 0f;
            _impactDir = Vector3.forward;
            _pendingToOcean = false;
            _pendingToSpace = false;
        }

        void OnDisable()
        {
            if (timecodeSync) timecodeSync.ExternalHold = false;
            ResetOverrides();
        }

        void Update()
        {
            if (!Application.isPlaying) return;
            StepSimulation(Mathf.Min(Time.deltaTime, 1f / 20f));
        }

        void ResetOverrides()
        {
            _plungeEnvelope = 0f;
            _impactIntensity = 0f;
            _ringActive = false;
            _ringTime = 0f;
            if (environment) environment.ClearPlunge();
            if (bubbles) bubbles.PlungeBurst = 0f;
            if (sceneState) sceneState.portal = 0f;
        }

        public void StepSimulation(float dt)
        {
            dt = Mathf.Clamp(dt, 0f, 0.05f);

            if (!interactiveMode)
            {
                if (_wasInteractive || _plungeEnvelope > 0f || _ringActive)
                {
                    if (timecodeSync) timecodeSync.ExternalHold = false;
                    ResetOverrides();
                    bool allowResume = !timecodeSync || (!timecodeSync.Paused && timecodeSync.Source != ShowTimecodeSync.ClockSource.OscTimecode);
                    if (_pausedDirectorByUs && allowResume && director)
                        director.Play();
                    _pausedDirectorByUs = false;
                    _wasInteractive = false;
                }
                return;
            }

            if (!_wasInteractive)
            {
                _wasInteractive = true;
                _hasPrevY = false;
            }

            if (timecodeSync) timecodeSync.ExternalHold = true;
            if (director && director.state == PlayState.Playing)
            {
                director.Pause();
                _pausedDirectorByUs = true;
            }

            if (PerformerState.Valid)
            {
                Vector3 pos = PerformerState.Position;
                Vector3 vel = PerformerState.Velocity;

                if (!_hasPrevY)
                {
                    _inOcean = autoSwitchByAltitude
                        ? pos.y < waterSurfaceY
                        : (pilot && pilot.CurrentPattern == MathFlightPilot.Pattern.UnderwaterSwimOnly);
                    _oceanMix = _inOcean ? 1f : 0f;
                    _prevY = pos.y;
                    _hasPrevY = true;
                }

                // When RequestPlungeToOcean lifts the performer up from deep water, clear back to Space on ascent.
                if (pilot && pilot.IsPrePlungeLift && pos.y > waterSurfaceY)
                    _inOcean = false;

                if (autoSwitchByAltitude)
                {
                    if (!_inOcean)
                    {
                        bool crossedDown = _prevY >= waterSurfaceY && pos.y < waterSurfaceY;
                        if (crossedDown && vel.y <= -minPlungeSpeed)
                        {
                            float intensity = Mathf.Clamp(Mathf.InverseLerp(1.5f, 7.0f, -vel.y), 0.35f, 1f);
                            EnterOceanWithImpact(pos, intensity, triggerFishShockwave: true);
                        }
                        else if (pos.y < waterSurfaceY - hysteresis)
                        {
                            _inOcean = true;
                            if (vel.y < -0.8f)
                            {
                                float mild = Mathf.Clamp(Mathf.InverseLerp(0.5f, 4.5f, -vel.y), 0.2f, 0.5f);
                                TriggerSurfaceRing(pos, mild, envelopeBoost: mild * 0.6f);
                            }
                        }
                    }
                    else
                    {
                        float exitY = waterSurfaceY + hysteresis + 0.10f;
                        if (pos.y > exitY)
                        {
                            _inOcean = false;
                            if (vel.y >= 1.8f)
                                TriggerSurfaceRing(pos, 0.45f, envelopeBoost: 0.35f);
                        }
                    }
                }
                else
                {
                    // Manual / button-driven environment switching: stay in Space or Ocean until triggered.
                    if (_pendingToOcean)
                    {
                        bool plungingDown = (pilot == null || !pilot.IsPrePlungeLift) && vel.y < -0.5f;
                        bool crossedDown = _prevY >= waterSurfaceY && pos.y < waterSurfaceY;
                        if (plungingDown && (crossedDown || pos.y < waterSurfaceY - hysteresis))
                        {
                            float intensity = Mathf.Clamp(Mathf.InverseLerp(1.5f, 7.0f, -vel.y), 0.45f, 1f);
                            EnterOceanWithImpact(pos, intensity, triggerFishShockwave: true);
                            _pendingToOcean = false;
                        }
                    }
                    else if (_pendingToSpace)
                    {
                        if (pos.y >= waterSurfaceY + 0.15f)
                        {
                            _inOcean = false;
                            _pendingToSpace = false;
                            TriggerSurfaceRing(pos, 0.45f, envelopeBoost: 0.30f);
                        }
                    }
                }

                _prevY = pos.y;
            }

            float targetMix = _inOcean ? 1f : 0f;
            float blendDur = _inOcean ? oceanEnterTime : oceanExitTime;
            _oceanMix = Mathf.MoveTowards(_oceanMix, targetMix, dt / Mathf.Max(0.05f, blendDur));

            if (_plungeEnvelope > 1e-3f)
            {
                _plungeEnvelope *= Mathf.Exp(-plungeDecayRate * dt);
                if (_plungeEnvelope < 1e-3f) _plungeEnvelope = 0f;
            }
            else
            {
                _plungeEnvelope = 0f;
            }

            float ringPhase = 0f;
            if (_ringActive)
            {
                _ringTime += dt;
                if (_ringTime >= splashRingDuration)
                {
                    _ringActive = false;
                    _ringTime = 0f;
                }
                else
                {
                    ringPhase = Mathf.Clamp01(_ringTime / Mathf.Max(0.05f, splashRingDuration));
                }
            }

            float activeIntensity = _impactIntensity * _plungeEnvelope;

            if (sceneState)
            {
                sceneState.oceanMix = _oceanMix;
                sceneState.portal = _ringActive ? ringPhase : 0f;
                sceneState.starPresence = 1f - _oceanMix;
                sceneState.moonPresence = _oceanMix < 0.95f ? 1f : 0f;
                sceneState.asteroidPresence = Mathf.Clamp01(1f - _oceanMix * 1.4f);
                sceneState.bubblePresence = (_inOcean && _plungeEnvelope > 0.05f)
                    ? 1f
                    : SmoothRange(0.15f, 0.75f, _oceanMix);
                sceneState.fishPresence = SmoothRange(0.35f, 0.95f, _oceanMix);
                sceneState.rayPresence = SmoothRange(0.45f, 1f, _oceanMix);
            }

            if (environment)
            {
                environment.PlungeDirection = _impactDir;
                environment.PlungeIntensity = activeIntensity;
                environment.PlungeEnvelope = _plungeEnvelope;
            }

            if (bubbles)
                bubbles.PlungeBurst = _plungeEnvelope * _impactIntensity;
        }

        void EnterOceanWithImpact(Vector3 performerPos, float intensity, bool triggerFishShockwave)
        {
            _inOcean = true;
            TriggerSurfaceRing(performerPos, intensity, envelopeBoost: 1f);
            if (triggerFishShockwave && fish)
                fish.TriggerPlungeShockwave(intensity);
        }

        void TriggerSurfaceRing(Vector3 performerPos, float intensity, float envelopeBoost)
        {
            Vector3 center = backdrop ? backdrop.position : new Vector3(0f, 4f, 0f);
            float radius = backdrop ? backdrop.lossyScale.x * 0.5f : 45f;
            if (radius < 5f) radius = 45f;
            _impactDir = ComputeBackdropImpactDirection(
                viewer ? viewer.position : Vector3.zero, viewer != null,
                performerPos, center, radius);
            _impactIntensity = Mathf.Clamp01(intensity);
            _plungeEnvelope = Mathf.Max(_plungeEnvelope, Mathf.Clamp01(envelopeBoost));
            _ringTime = 0f;
            _ringActive = true;
        }

        static float SmoothRange(float edge0, float edge1, float x)
            => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(edge0, edge1, x));

        /// <summary>
        /// Projects the sight-line ray from viewer through performerPos onto the forward exit of the
        /// OceanBackdrop sphere, returning the unit object-space direction on the sphere.
        /// </summary>
        public static Vector3 ComputeBackdropImpactDirection(
            Vector3 viewerPos, bool hasViewer, Vector3 performerPos,
            Vector3 backdropCenter, float backdropRadius)
        {
            float r = Mathf.Max(backdropRadius, 1f);
            Vector3 origin;
            Vector3 rayDir;

            if (hasViewer)
            {
                origin = viewerPos;
                Vector3 toPerf = performerPos - viewerPos;
                if (toPerf.sqrMagnitude < 1e-6f) return Vector3.forward;
                rayDir = toPerf.normalized;
            }
            else
            {
                origin = performerPos;
                Vector3 approx = new Vector3(performerPos.x - backdropCenter.x, performerPos.y - backdropCenter.y, Mathf.Max(8f, performerPos.z + 15f));
                if (approx.sqrMagnitude < 1e-6f) return Vector3.forward;
                rayDir = approx.normalized;
            }

            // Solve |origin + t * rayDir - backdropCenter|^2 = r^2 for the forward exit root (t > 0).
            Vector3 oc = origin - backdropCenter;
            float b = Vector3.Dot(oc, rayDir);
            float c = Vector3.Dot(oc, oc) - r * r;
            float disc = b * b - c;
            if (disc < 0f)
                return rayDir.z >= 0f ? rayDir : Vector3.forward;

            float sqrtD = Mathf.Sqrt(disc);
            float t = -b + sqrtD;
            if (t <= 0f) t = -b - sqrtD;
            if (t <= 0f) return Vector3.forward;

            Vector3 hit = origin + rayDir * t - backdropCenter;
            return hit.sqrMagnitude > 1e-6f ? hit.normalized : Vector3.forward;
        }
    }
}
