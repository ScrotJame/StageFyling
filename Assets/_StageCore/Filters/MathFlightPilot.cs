// Autonomous 3D mathematical flight and swim trajectory generator for PerformerMotion.
// Produces smooth, bounded normalised coordinates in [-1, 1]^3 (mapped by StageCoordinateMapper)
// with zero per-frame allocation, supporting both vertical high-speed ocean plunges and wide
// horizontal + vertical underwater swimming without needing a hand tracker.
using UnityEngine;

namespace StageFlying
{
    public sealed class MathFlightPilot : MonoBehaviour
    {
        public enum Pattern { DiveAndSwimCycle, UnderwaterSwimOnly }

        const float CycleDuration = 28f;
        const float SoarEnd = 7f;
        const float PlungeEnd = 8.3f;
        const float SwimEnd = 23.5f;
        const float PrePlungeDuration = 0.65f;
        const float PatternBlendDuration = 0.50f;

        [SerializeField] Pattern pattern = Pattern.DiveAndSwimCycle;
        [SerializeField, Range(0.25f, 2f), Tooltip("Playback speed multiplier for the mathematical trajectory.")]
        float speedScale = 1f;
        [SerializeField, Range(0.3f, 0.95f), Tooltip("Horizontal swim/flight half-amplitude in normalised X.")]
        float horizontalSpan = 0.84f;
        [SerializeField, Range(0.1f, 0.7f), Tooltip("Depth weave half-amplitude in normalised Z.")]
        float depthSpan = 0.40f;

        float _time;
        bool _prePlunge;
        float _prePlungeT;
        Vector3 _prePlungeStart;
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
                _prePlunge = false;
                if (_hasSample)
                {
                    _patternBlend = true;
                    _patternBlendT = 0f;
                    _patternBlendStart = _lastSample;
                }
            }
        }

        public float SpeedScale { get => speedScale; set => speedScale = Mathf.Clamp(value, 0.25f, 2f); }
        /// <summary>True while smoothly lifting up to the high-dive apex after TriggerPlungeNow().</summary>
        public bool IsPrePlungeLift => _prePlunge;
        /// <summary>Last sampled normalised position in [-1, 1]^3.</summary>
        public Vector3 LastNormalised => _lastSample;

        public void CyclePattern()
        {
            CurrentPattern = pattern == Pattern.DiveAndSwimCycle
                ? Pattern.UnderwaterSwimOnly
                : Pattern.DiveAndSwimCycle;
        }

        /// <summary>Smoothly arcs the performer up to the high-dive apex and executes a plunge on cue.</summary>
        public void TriggerPlungeNow(Vector3 currentNormalised)
        {
            pattern = Pattern.DiveAndSwimCycle;
            _patternBlend = false;
            _prePlunge = true;
            _prePlungeT = 0f;
            _prePlungeStart = ClampUnit(currentNormalised);
            _lastSample = _prePlungeStart;
            _hasSample = true;
        }

        /// <summary>Advances the trajectory by dt seconds and returns the normalised position in [-1, 1]^3.</summary>
        public Vector3 SampleNormalised(float dt)
        {
            float step = Mathf.Clamp(dt, 0f, 0.05f) * Mathf.Max(0.1f, speedScale);

            if (_prePlunge)
            {
                _prePlungeT += Mathf.Clamp(dt, 0f, 0.05f);
                float u = Mathf.Clamp01(_prePlungeT / PrePlungeDuration);
                float s = Quintic(u);
                Vector3 apex = EvaluateDiveCycle(SoarEnd);
                Vector3 p = Vector3.Lerp(_prePlungeStart, apex, s);
                // Slight outward arc during ascent so the climb reads smoothly in 3D.
                p.x = Mathf.Clamp(p.x + Mathf.Sin(u * Mathf.PI) * 0.12f, -1f, 1f);
                if (u >= 1f)
                {
                    _prePlunge = false;
                    _time = SoarEnd;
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

            Vector3 result = pattern == Pattern.UnderwaterSwimOnly
                ? EvaluateUnderwaterSwim(_time)
                : EvaluateDiveCycle(Mathf.Repeat(_time, CycleDuration));

            if (_patternBlend)
            {
                _patternBlendT += Mathf.Clamp(dt, 0f, 0.05f);
                float u = Mathf.Clamp01(_patternBlendT / PatternBlendDuration);
                result = Vector3.Lerp(_patternBlendStart, result, Quintic(u));
                if (u >= 1f) _patternBlend = false;
            }

            _lastSample = ClampUnit(result);
            return _lastSample;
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
