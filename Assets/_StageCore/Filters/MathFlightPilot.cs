// Autonomous 3D mathematical flight and swim trajectory generator for PerformerMotion.
// Produces smooth, bounded normalised coordinates in [-1, 1]^3 (mapped by StageCoordinateMapper)
// with zero per-frame allocation, supporting both vertical high-speed ocean plunges and wide
// horizontal + vertical underwater swimming without needing a hand tracker.
using UnityEngine;

namespace StageFlying
{
    public sealed class MathFlightPilot : MonoBehaviour
    {
        public enum Pattern { DiveAndSwimCycle, UnderwaterSwimOnly, SpaceFlightOnly }

        enum TransitionKind { None, PlungeLift, PlungeDrop, AscentToSpace }

        const float CycleDuration = 28f;
        const float SoarEnd = 7f;
        const float PlungeEnd = 8.3f;
        const float SwimEnd = 23.5f;
        const float PrePlungeDuration = 0.60f;
        const float PlungeDropDuration = 1.25f;
        const float AscentDuration = 1.15f;
        const float PatternBlendDuration = 0.50f;

        [SerializeField] Pattern pattern = Pattern.SpaceFlightOnly;
        [SerializeField, Range(0.25f, 2f), Tooltip("Playback speed multiplier for the mathematical trajectory.")]
        float speedScale = 1f;
        [SerializeField, Range(0.3f, 0.95f), Tooltip("Horizontal swim/flight half-amplitude in normalised X.")]
        float horizontalSpan = 0.84f;
        [SerializeField, Range(0.1f, 0.7f), Tooltip("Depth weave half-amplitude in normalised Z.")]
        float depthSpan = 0.40f;

        float _time;
        TransitionKind _transition;
        float _transitionT;
        Vector3 _transitionStart;
        bool _patternBlend;
        float _patternBlendT;
        Vector3 _patternBlendStart;
        Vector3 _lastSample;
        bool _hasSample;

        public Pattern CurrentPattern
        {
            get => pattern;
            set
            {
                if (pattern == value) return;
                pattern = value;
                _transition = TransitionKind.None;
                if (_hasSample)
                {
                    _patternBlend = true;
                    _patternBlendT = 0f;
                    _patternBlendStart = _lastSample;
                }
            }
        }

        public float SpeedScale { get => speedScale; set => speedScale = Mathf.Clamp(value, 0.25f, 2f); }
        /// <summary>True while smoothly lifting up to the high-dive apex before plunging.</summary>
        public bool IsPrePlungeLift => _transition == TransitionKind.PlungeLift;
        /// <summary>True while actively plunging head-first from apex into the sea.</summary>
        public bool IsPlunging => _transition == TransitionKind.PlungeDrop;
        /// <summary>True while surging upward out of the sea back to Space/Moon.</summary>
        public bool IsAscendingToSpace => _transition == TransitionKind.AscentToSpace;
        /// <summary>Last sampled normalised position in [-1, 1]^3.</summary>
        public Vector3 LastNormalised => _lastSample;

        public void CyclePattern()
        {
            CurrentPattern = (Pattern)(((int)pattern + 1) % 3);
        }

        /// <summary>Smoothly arcs the performer up to the high-dive apex, plunges head-first into the Ocean, then swims freely underwater.</summary>
        public void TriggerPlungeToOcean(Vector3 currentNormalised)
        {
            _patternBlend = false;
            _transition = TransitionKind.PlungeLift;
            _transitionT = 0f;
            _transitionStart = ClampUnit(currentNormalised);
            _lastSample = _transitionStart;
            _hasSample = true;
        }

        /// <summary>Alias kept for direct plunge cueing: arcs up to apex, plunges into the Ocean, then stays swimming underwater.</summary>
        public void TriggerPlungeNow(Vector3 currentNormalised) => TriggerPlungeToOcean(currentNormalised);

        /// <summary>Surges upward out of the Ocean back to Space/Moon and stays soaring in Space.</summary>
        public void TriggerAscentToSpace(Vector3 currentNormalised)
        {
            _patternBlend = false;
            _transition = TransitionKind.AscentToSpace;
            _transitionT = 0f;
            _transitionStart = ClampUnit(currentNormalised);
            _lastSample = _transitionStart;
            _hasSample = true;
        }

        /// <summary>Advances the trajectory by dt seconds and returns the normalised position in [-1, 1]^3.</summary>
        public Vector3 SampleNormalised(float dt)
        {
            float rawDt = Mathf.Clamp(dt, 0f, 0.05f);
            float step = rawDt * Mathf.Max(0.1f, speedScale);

            if (_transition == TransitionKind.PlungeLift)
            {
                _transitionT += rawDt;
                float u = Mathf.Clamp01(_transitionT / PrePlungeDuration);
                float s = Quintic(u);
                Vector3 apex = new Vector3(-0.18f, 0.88f, 0f);
                Vector3 p = Vector3.Lerp(_transitionStart, apex, s);
                p.x = Mathf.Clamp(p.x + Mathf.Sin(u * Mathf.PI) * 0.12f, -1f, 1f);
                if (u >= 1f)
                {
                    _transition = TransitionKind.PlungeDrop;
                    _transitionT = 0f;
                }
                _lastSample = ClampUnit(p);
                _hasSample = true;
                return _lastSample;
            }

            if (_transition == TransitionKind.PlungeDrop)
            {
                _transitionT += rawDt;
                float u = Mathf.Clamp01(_transitionT / PlungeDropDuration);
                float s = Quintic(u);
                float x = Mathf.Lerp(-0.18f, 0.14f, s) + 0.10f * Mathf.Sin(u * Mathf.PI);
                float y = Mathf.Lerp(0.88f, -0.78f, s);
                float z = 0.18f * Mathf.Sin(u * Mathf.PI);
                Vector3 p = ClampUnit(new Vector3(x, y, z));
                if (u >= 1f)
                {
                    _transition = TransitionKind.None;
                    pattern = Pattern.UnderwaterSwimOnly;
                    _patternBlend = true;
                    _patternBlendT = 0f;
                    _patternBlendStart = p;
                }
                _lastSample = p;
                _hasSample = true;
                return _lastSample;
            }

            if (_transition == TransitionKind.AscentToSpace)
            {
                _transitionT += rawDt;
                float u = Mathf.Clamp01(_transitionT / AscentDuration);
                float s = Quintic(u);
                Vector3 spaceTarget = new Vector3(0f, 0.44f, 0f);
                Vector3 p = Vector3.Lerp(_transitionStart, spaceTarget, s);
                p.x = Mathf.Clamp(p.x + Mathf.Sin(u * Mathf.PI) * 0.18f, -1f, 1f);
                p.y = Mathf.Clamp(p.y + Mathf.Sin(u * Mathf.PI) * 0.14f, -1f, 1f);
                if (u >= 1f)
                {
                    _transition = TransitionKind.None;
                    pattern = Pattern.SpaceFlightOnly;
                    _patternBlend = true;
                    _patternBlendT = 0f;
                    _patternBlendStart = ClampUnit(p);
                }
                _lastSample = ClampUnit(p);
                _hasSample = true;
                return _lastSample;
            }

            if (!_hasSample)
            {
                _time = 0f;
                _hasSample = true;
            }
            else
            {
                _time += step;
            }

            Vector3 result;
            switch (pattern)
            {
                case Pattern.UnderwaterSwimOnly:
                    result = EvaluateUnderwaterSwim(_time);
                    break;
                case Pattern.SpaceFlightOnly:
                    result = EvaluateSpaceFlight(_time);
                    break;
                default:
                    result = EvaluateDiveCycle(Mathf.Repeat(_time, CycleDuration));
                    break;
            }

            if (_patternBlend)
            {
                _patternBlendT += rawDt;
                float u = Mathf.Clamp01(_patternBlendT / PatternBlendDuration);
                result = Vector3.Lerp(_patternBlendStart, result, Quintic(u));
                if (u >= 1f) _patternBlend = false;
            }

            _lastSample = ClampUnit(result);
            return _lastSample;
        }

        Vector3 EvaluateSpaceFlight(float t)
        {
            // Graceful aerial flight above the lunar surface without crossing into the sea.
            float x = horizontalSpan * 0.80f * Mathf.Sin(t * 0.45f);
            float y = 0.42f + 0.20f * Mathf.Sin(t * 0.72f + 0.3f);
            float z = depthSpan * 0.75f * Mathf.Sin(t * 0.90f);
            return new Vector3(x, Mathf.Clamp(y, 0.18f, 0.72f), z);
        }

        Vector3 EvaluateUnderwaterSwim(float t)
        {
            // Wide horizontal figure-eight sweeps combined with vertical diving & climbing waves.
            float x = horizontalSpan * Mathf.Sin(t * 0.58f);
            float y = -0.46f - 0.34f * Mathf.Sin(t * 0.92f + 0.4f) * (0.75f + 0.25f * Mathf.Cos(t * 0.31f));
            float z = depthSpan * Mathf.Sin(t * 1.16f + 0.6f);
            return new Vector3(x, Mathf.Clamp(y, -0.84f, -0.08f), z);
        }

        Vector3 EvaluateDiveCycle(float t)
        {
            // Phase 1: Aerial soar above water surface + climb to high-dive apex at t = SoarEnd (7 s).
            if (t < SoarEnd)
            {
                float u = t / SoarEnd;
                float climb = Quintic(u);
                float x = (horizontalSpan * 0.78f) * Mathf.Sin(u * Mathf.PI * 2f) * (1f - 0.65f * climb)
                          - 0.18f * climb;
                float y = Mathf.Lerp(0.32f, 0.88f, climb) + 0.06f * Mathf.Sin(u * Mathf.PI * 3f) * (1f - climb);
                float z = depthSpan * 0.75f * Mathf.Sin(u * Mathf.PI * 4f) * (1f - 0.7f * climb);
                return new Vector3(x, y, z);
            }

            // Phase 2: High-speed plunge from apex (y = +0.88) through sea surface down to deep water (y = -0.78).
            if (t < PlungeEnd)
            {
                float u = (t - SoarEnd) / (PlungeEnd - SoarEnd);
                float s = Quintic(u);
                float x = Mathf.Lerp(-0.18f, 0.14f, s) + 0.10f * Mathf.Sin(u * Mathf.PI);
                float y = Mathf.Lerp(0.88f, -0.78f, s);
                float z = 0.18f * Mathf.Sin(u * Mathf.PI);
                return new Vector3(x, y, z);
            }

            // Phase 3: Underwater free horizontal & vertical swimming (t = 8.3 .. 23.5 s).
            if (t < SwimEnd)
            {
                float st = t - PlungeEnd;
                float dur = SwimEnd - PlungeEnd;
                // Blend smoothly out of the plunge bottom (0.14, -0.78, 0) into wide horizontal/vertical swimming.
                float blendIn = Quintic(Mathf.Clamp01(st / 1.4f));
                float blendOut = Quintic(Mathf.Clamp01((dur - st) / 1.4f));
                float env = blendIn * blendOut;

                float swimX = horizontalSpan * Mathf.Sin(st * 0.72f + 0.25f);
                float swimY = -0.44f + 0.34f * Mathf.Sin(st * 1.08f - 1.2f);
                float swimZ = depthSpan * Mathf.Sin(st * 1.44f);

                Vector3 entry = new Vector3(0.14f, -0.78f, 0f);
                Vector3 exit = new Vector3(-0.08f, -0.52f, 0f);
                Vector3 anchor = Vector3.Lerp(entry, exit, st / dur);

                Vector3 swim = new Vector3(swimX, Mathf.Clamp(swimY, -0.82f, -0.08f), swimZ);
                return Vector3.Lerp(anchor, swim, env);
            }

            // Phase 4: Upward breach ascent back into Space (t = 23.5 .. 28 s).
            {
                float u = (t - SwimEnd) / (CycleDuration - SwimEnd);
                float s = Quintic(u);
                float x = Mathf.Lerp(-0.08f, 0f, s) + 0.22f * Mathf.Sin(u * Mathf.PI);
                float y = Mathf.Lerp(-0.52f, 0.32f, s) + 0.18f * Mathf.Sin(u * Mathf.PI);
                float z = -0.15f * Mathf.Sin(u * Mathf.PI);
                return new Vector3(x, y, z);
            }
        }

        static float Quintic(float u) => u * u * u * (u * (u * 6f - 15f) + 10f);

        static Vector3 ClampUnit(Vector3 v) => new Vector3(
            Mathf.Clamp(v.x, -1f, 1f),
            Mathf.Clamp(v.y, -1f, 1f),
            Mathf.Clamp(v.z, -1f, 1f));
    }
}
