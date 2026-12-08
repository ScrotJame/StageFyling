// Blends the FishBehaviour presets that are running (one per held pose, one per recent event)
// into the few numbers FishBoids.compute reads: one Ring and one Flow, each with an amount.
// Several layers of the same kind are weight-averaged, so switching fist -> V morphs one ring
// into the other. A running Flow takes over from the Ring (ring amount x (1 - flow amount)).
// Layers are pooled: no allocation once the pool has warmed up.
using System.Collections.Generic;
using UnityEngine;

namespace StageFlying.VFX
{
    public sealed class FishBehaviourMixer
    {
        sealed class Layer
        {
            public FishBehaviour behaviour;
            public bool fromPose;     // runs while its pose is held; else runs for behaviour.duration
            public float weight;      // 0..1, smoothed
            public float timer;       // event layers: seconds left
            public Vector3 direction; // flow: world, unit (zero for radial flows)
        }

        readonly List<Layer> _layers = new List<Layer>(8);
        readonly Stack<Layer> _pool = new Stack<Layer>(8);
        Vector3 _lastFlowDir = Vector3.right;

        /// <summary>Ring: amount (already reduced by a running flow), (radius, thickness, speed, one-way), (steer, max speed, depth, depth pull).</summary>
        public float RingAmount { get; private set; }
        public Vector4 Ring { get; private set; } = new Vector4(1.5f, 0.5f, 0.7f, 0f);
        public Vector4 RingParams { get; private set; } = new Vector4(3f, 6f, 2.6f, 0.6f);
        /// <summary>Flow: (world direction or zero, amount), (speed, steer, edge, radial -1 toward .. +1 away), (arrive radius, 0, 0, 0).</summary>
        public Vector4 FlowDir { get; private set; }
        public Vector4 FlowParams { get; private set; } = new Vector4(3.5f, 3f, 0.8f, 0f);
        public Vector4 FlowExtra { get; private set; } = new Vector4(1.2f, 0f, 0f, 0f);
        public int LayerCount => _layers.Count;

        public void Clear()
        {
            foreach (var l in _layers) Release(l);
            _layers.Clear();
            RingAmount = 0f;
            FlowDir = Vector4.zero;
        }

        /// <summary>An event fired: run b for its duration. The same behaviour again restarts it (new direction).</summary>
        public void Trigger(FishBehaviour b, Vector3 eventDirection)
        {
            if (!b) return;
            Layer layer = null;
            foreach (var l in _layers)
                if (!l.fromPose && l.behaviour == b) { layer = l; break; }
            if (layer == null)
            {
                layer = Get(b, false);
                _layers.Add(layer);
            }
            layer.timer = Mathf.Max(b.duration, 0.01f);
            if (eventDirection.sqrMagnitude > 0.5f) layer.direction = eventDirection.normalized;
        }

        /// <param name="poseBehaviour">Behaviour bound to the pose held now (null = none).</param>
        /// <param name="space">FishBoids transform (Fixed directions are local to it).</param>
        public void Update(FishBehaviour poseBehaviour, float dt, Transform space, Vector3 performerVelocity)
        {
            bool havePoseLayer = false;
            for (int i = _layers.Count - 1; i >= 0; i--)
            {
                var l = _layers[i];
                if (!l.behaviour) { Release(l); _layers.RemoveAt(i); continue; } // asset deleted
                float target;
                if (l.fromPose)
                {
                    bool held = l.behaviour == poseBehaviour;
                    havePoseLayer |= held;
                    target = held ? 1f : 0f;
                }
                else
                {
                    l.timer -= dt;
                    target = l.timer > 0f ? 1f : 0f;
                }
                float time = target > l.weight ? l.behaviour.blendIn : l.behaviour.blendOut;
                l.weight = Mathf.MoveTowards(l.weight, target, dt / Mathf.Max(time, 1e-3f));
                if (l.weight <= 0f && target <= 0f) { Release(l); _layers.RemoveAt(i); continue; }
                ResolveDirection(l, space, performerVelocity);
            }
            if (!havePoseLayer && poseBehaviour)
            {
                var l = Get(poseBehaviour, true);
                l.weight = Mathf.Min(1f, dt / Mathf.Max(poseBehaviour.blendIn, 1e-3f));
                ResolveDirection(l, space, performerVelocity);
                _layers.Add(l);
            }
            Accumulate();
        }

        void ResolveDirection(Layer l, Transform space, Vector3 performerVelocity)
        {
            var b = l.behaviour;
            if (b.movement != FishBehaviour.Movement.Flow) return;
            switch (b.flowDirection)
            {
                case FishBehaviour.FlowDirection.EventDirection:
                    break; // set by Trigger (a pose keeps the direction it started with)
                case FishBehaviour.FlowDirection.Fixed:
                    Vector3 d = space ? space.TransformDirection(b.fixedDirection) : b.fixedDirection;
                    if (d.sqrMagnitude > 1e-6f) l.direction = d.normalized;
                    break;
                case FishBehaviour.FlowDirection.PerformerVelocity:
                    if (performerVelocity.sqrMagnitude > 0.3f * 0.3f) l.direction = performerVelocity.normalized;
                    break;
                default:
                    l.direction = Vector3.zero; // radial: per fish in the shader
                    break;
            }
        }

        static float Radial(FishBehaviour b) =>
            b.flowDirection == FishBehaviour.FlowDirection.AwayFromPerformer ? 1f
            : b.flowDirection == FishBehaviour.FlowDirection.TowardPerformer ? -1f : 0f;

        void Accumulate()
        {
            float rw = 0f, fw = 0f;
            Vector4 ring = Vector4.zero, ringP = Vector4.zero, flowP = Vector4.zero;
            Vector3 flowDir = Vector3.zero;
            float arrive = 0f;
            foreach (var l in _layers)
            {
                var b = l.behaviour;
                float w = l.weight;
                if (b.movement == FishBehaviour.Movement.Ring)
                {
                    rw += w;
                    ring += w * new Vector4(b.ringRadius, b.ringThickness, b.ringSpeed, b.ringOneWay);
                    ringP += w * new Vector4(b.ringSteer, b.ringMaxSpeed, b.ringDepth, b.ringDepthPull);
                }
                else
                {
                    fw += w;
                    flowDir += w * l.direction;
                    flowP += w * new Vector4(b.flowSpeed, b.flowSteer, b.flowEdge, Radial(b));
                    arrive += w * b.arriveRadius;
                }
            }
            float flowAmount = Mathf.Clamp01(fw);
            if (rw > 1e-5f) { Ring = ring / rw; RingParams = ringP / rw; }
            RingAmount = Mathf.Clamp01(rw) * (1f - flowAmount);
            Vector3 dir = Vector3.zero;
            if (fw > 1e-5f)
            {
                FlowParams = flowP / fw;
                FlowExtra = new Vector4(arrive / fw, 0f, 0f, 0f);
                if (flowDir.sqrMagnitude > 1e-6f) dir = flowDir.normalized;
            }
            if (dir != Vector3.zero) _lastFlowDir = dir;
            FlowDir = new Vector4(dir.x, dir.y, dir.z, flowAmount);
        }

        Layer Get(FishBehaviour b, bool fromPose)
        {
            var l = _pool.Count > 0 ? _pool.Pop() : new Layer();
            l.behaviour = b;
            l.fromPose = fromPose;
            l.weight = 0f;
            l.timer = 0f;
            l.direction = _lastFlowDir; // EventDirection without an event direction keeps the last flow direction
            return l;
        }

        void Release(Layer l)
        {
            l.behaviour = null;
            _pool.Push(l);
        }
    }
}
