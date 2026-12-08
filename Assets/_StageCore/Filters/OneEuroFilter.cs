// One-Euro filter (Casiez, Roussel & Vogel, CHI 2012) for float, Vector3 and Quaternion.
// Low cutoff when the signal is still (kills jitter), cutoff rises with speed (kills lag).
// All types are structs/plain classes with no per-sample allocation.
using System;
using UnityEngine;

namespace StageFlying
{
    [Serializable]
    public struct OneEuroParams
    {
        [Tooltip("Cutoff (Hz) when still. Lower = less jitter, more lag at rest.")]
        public float minCutoff;
        [Tooltip("Speed coefficient. Higher = less lag on fast moves.")]
        public float beta;
        [Tooltip("Cutoff (Hz) for the derivative estimate.")]
        public float derivativeCutoff;

        public static OneEuroParams Default => new OneEuroParams { minCutoff = 1.0f, beta = 0.6f, derivativeCutoff = 1.0f };

        public static float Alpha(float cutoff, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * Mathf.Max(cutoff, 1e-4f));
            return 1f / (1f + tau / Mathf.Max(dt, 1e-5f));
        }
    }

    public sealed class OneEuroFilterFloat
    {
        bool _init;
        float _x, _dx;

        public float Value => _x;
        public float Derivative => _dx;

        public void Reset() => _init = false;

        public float Filter(float x, float dt, in OneEuroParams p)
        {
            if (!_init) { _init = true; _x = x; _dx = 0f; return x; }
            float rawDx = (x - _x) / Mathf.Max(dt, 1e-5f);
            _dx = Mathf.Lerp(_dx, rawDx, OneEuroParams.Alpha(p.derivativeCutoff, dt));
            float cutoff = p.minCutoff + p.beta * Mathf.Abs(_dx);
            _x = Mathf.Lerp(_x, x, OneEuroParams.Alpha(cutoff, dt));
            return _x;
        }
    }

    /// <summary>Vector version: the cutoff follows the speed magnitude so all axes stay in phase.</summary>
    public sealed class OneEuroFilterVector3
    {
        /// <summary>Cutoff (Hz) of the light low-pass applied to the output velocity.</summary>
        public float velocityCutoff = 5f;

        bool _init;
        Vector3 _x, _dx, _velocity;

        public Vector3 Value => _x;
        /// <summary>Internal 1€ derivative ((raw - filtered)/dt): drives the adaptive cutoff only.
        /// It includes the filter's lag, so it overestimates speed - use Velocity instead.</summary>
        public Vector3 Derivative => _dx;
        /// <summary>Velocity (units/s) of the filtered signal: (pos - prevPos)/dt, lightly smoothed.</summary>
        public Vector3 Velocity => _velocity;
        public bool Initialized => _init;

        public void Reset() => _init = false;

        public Vector3 Filter(Vector3 x, float dt, in OneEuroParams p)
        {
            if (!_init) { _init = true; _x = x; _dx = Vector3.zero; _velocity = Vector3.zero; return x; }
            dt = Mathf.Max(dt, 1e-5f);
            Vector3 rawDx = (x - _x) / dt;
            _dx = Vector3.Lerp(_dx, rawDx, OneEuroParams.Alpha(p.derivativeCutoff, dt));
            float cutoff = p.minCutoff + p.beta * _dx.magnitude;
            Vector3 prev = _x;
            _x = Vector3.Lerp(_x, x, OneEuroParams.Alpha(cutoff, dt));
            _velocity = Vector3.Lerp(_velocity, (_x - prev) / dt, OneEuroParams.Alpha(velocityCutoff, dt));
            return _x;
        }
    }

    /// <summary>Quaternion version: derivative = angular speed (deg/s), smoothing by slerp.</summary>
    public sealed class OneEuroFilterQuaternion
    {
        bool _init;
        Quaternion _x;
        float _angularSpeed;

        public Quaternion Value => _x;
        public float AngularSpeed => _angularSpeed;

        public void Reset() => _init = false;

        public Quaternion Filter(Quaternion q, float dt, in OneEuroParams p)
        {
            if (!_init) { _init = true; _x = q; _angularSpeed = 0f; return q; }
            if (Quaternion.Dot(_x, q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w); // same hemisphere
            float rawSpeed = Quaternion.Angle(_x, q) / Mathf.Max(dt, 1e-5f);
            _angularSpeed = Mathf.Lerp(_angularSpeed, rawSpeed, OneEuroParams.Alpha(p.derivativeCutoff, dt));
            // beta is tuned for metres/s; angles are in deg/s, so scale it down
            float cutoff = p.minCutoff + p.beta * _angularSpeed * Mathf.Deg2Rad;
            _x = Quaternion.Slerp(_x, q, OneEuroParams.Alpha(cutoff, dt));
            return _x;
        }
    }
}
