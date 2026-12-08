using NUnit.Framework;
using StageFlying;
using StageFlying.VFX;
using UnityEngine;

namespace StageFlying.EditorTools.Tests
{
    public sealed class OceanPlungeTests
    {
        [Test]
        public void MathPilot_DiveCycle_VisitsHighApexPlungesFastAndSwimsWide()
        {
            var go = new GameObject("TestPilot");
            try
            {
                var pilot = go.AddComponent<MathFlightPilot>();
                pilot.CurrentPattern = MathFlightPilot.Pattern.DiveAndSwimCycle;

                const float dt = 1f / 60f;
                float maxY = float.NegativeInfinity;
                float minDownwardNormSpeed = 0f;
                float minSwimX = float.PositiveInfinity;
                float maxSwimX = float.NegativeInfinity;

                Vector3 prev = pilot.SampleNormalised(0f);
                for (int i = 0; i < 60 * 30; i++)
                {
                    Vector3 p = pilot.SampleNormalised(dt);
                    Assert.GreaterOrEqual(p.x, -1.001f);
                    Assert.LessOrEqual(p.x, 1.001f);
                    Assert.GreaterOrEqual(p.y, -1.001f);
                    Assert.LessOrEqual(p.y, 1.001f);
                    Assert.GreaterOrEqual(p.z, -1.001f);
                    Assert.LessOrEqual(p.z, 1.001f);

                    if (p.y > maxY) maxY = p.y;
                    float vy = (p.y - prev.y) / dt;
                    if (prev.y >= 0f && p.y <= 0.15f && vy < minDownwardNormSpeed)
                        minDownwardNormSpeed = vy;

                    if (p.y < -0.05f)
                    {
                        if (p.x < minSwimX) minSwimX = p.x;
                        if (p.x > maxSwimX) maxSwimX = p.x;
                    }
                    prev = p;
                }

                Assert.Greater(maxY, 0.75f, "Expected aerial apex above y = 0.75");
                Assert.Less(minDownwardNormSpeed, -1.1f, "Expected fast downward plunge crossing surface");
                Assert.Less(minSwimX, -0.65f, "Expected wide horizontal swim to left");
                Assert.Greater(maxSwimX, 0.65f, "Expected wide horizontal swim to right");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void MathPilot_TriggerPlungeNow_FromDeepWater_IsContinuousWithoutTeleport()
        {
            var go = new GameObject("TestPilotPlunge");
            try
            {
                var pilot = go.AddComponent<MathFlightPilot>();
                pilot.CurrentPattern = MathFlightPilot.Pattern.UnderwaterSwimOnly;

                const float dt = 1f / 60f;
                Vector3 pos = Vector3.zero;
                for (int i = 0; i < 120; i++)
                {
                    pos = pilot.SampleNormalised(dt);
                    if (pos.y < -0.4f) break;
                }
                Assert.Less(pos.y, -0.35f, "Precondition: start deep underwater");

                pilot.TriggerPlungeNow(pos);
                Assert.IsTrue(pilot.IsPrePlungeLift, "Expected pre-plunge lift flag while rising to apex");

                float maxStep = 0f;
                float peakY = pos.y;
                float minYAfterPeak = float.PositiveInfinity;
                bool passedPeak = false;
                Vector3 prev = pos;

                for (int i = 0; i < 60 * 3; i++)
                {
                    Vector3 cur = pilot.SampleNormalised(dt);
                    float step = Vector3.Distance(cur, prev);
                    if (step > maxStep) maxStep = step;
                    if (cur.y > peakY) peakY = cur.y;
                    if (peakY > 0.75f && cur.y < peakY - 0.1f) passedPeak = true;
                    if (passedPeak && cur.y < minYAfterPeak) minYAfterPeak = cur.y;
                    prev = cur;
                }

                Assert.LessOrEqual(maxStep, 0.12f, "Expected continuous lift/plunge without single-frame teleport spike");
                Assert.Greater(peakY, 0.75f, "Expected climb to high-dive apex");
                Assert.Less(minYAfterPeak, -0.3f, "Expected plunge deep below surface after apex");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void VelocityAttitude_SteepPlungePitchesHeadFirst_WhileSpaceHoverStaysUpright()
        {
            float upright = 1f, yaw = 180f, bank = 0f;
            Quaternion diveRot = Quaternion.identity;
            for (int i = 0; i < 50; i++)
            {
                diveRot = PerformerMotion.ComputeVelocityAttitude(
                    Quaternion.identity, new Vector3(0.4f, -6.5f, 0.2f), 1f / 60f,
                    PerformerMotion.Attitude.Auto, true, 0.25f, 0.9f, new Vector2(0.65f, 0.9f),
                    45f, 82f, 0.25f, 60f, true, 22f,
                    ref upright, ref yaw, ref bank);
            }
            Vector3 diveFwd = diveRot * Vector3.forward;
            Assert.Less(diveFwd.y, -0.85f, "Expected head-first downward pitch (>58 deg) during steep plunge");

            upright = 0f; yaw = 0f; bank = 0f;
            Quaternion hoverRot = Quaternion.identity;
            for (int i = 0; i < 120; i++)
            {
                hoverRot = PerformerMotion.ComputeVelocityAttitude(
                    Quaternion.identity, Vector3.zero, 1f / 60f,
                    PerformerMotion.Attitude.Auto, true, 0.25f, 0.9f, new Vector2(0.65f, 0.9f),
                    45f, 82f, 0.25f, 60f, false, 22f,
                    ref upright, ref yaw, ref bank);
            }
            Vector3 hoverFwd = hoverRot * Vector3.forward;
            Assert.Greater(hoverFwd.y, 0.92f, "Expected upright posture when hovering gently in Space");
        }

        [Test]
        public void StageEnvironment_PlungeGlobals_SetAndClearCleanly()
        {
            var go = new GameObject("TestEnv");
            try
            {
                var env = go.AddComponent<StageEnvironment>();
                env.PlungeDirection = new Vector3(0.5f, 0.1f, 0.8f);
                env.PlungeIntensity = 0.85f;
                env.PlungeEnvelope = 0.9f;
                env.PushPlungeGlobals();

                Vector4 g = Shader.GetGlobalVector("_StagePlunge");
                Assert.AreEqual(0.85f, g.w, 1e-3f, "Expected _StagePlunge.w to carry PlungeIntensity");
                Assert.AreEqual(1f, new Vector3(g.x, g.y, g.z).magnitude, 1e-3f, "Expected normalized direction");

                env.ClearPlunge();
                env.PushPlungeGlobals();
                Vector4 cleared = Shader.GetGlobalVector("_StagePlunge");
                Assert.AreEqual(0f, cleared.w, 1e-4f, "Expected ClearPlunge to zero _StagePlunge.w");
                Assert.AreEqual(0f, env.PlungeEnvelope, 1e-4f);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ParticleField_PlungeBurst_ClampsToUnitRange()
        {
            var go = new GameObject("TestParticles");
            try
            {
                var pf = go.AddComponent<ParticleField>();
                pf.PlungeBurst = 2.5f;
                Assert.AreEqual(1f, pf.PlungeBurst, 1e-4f);
                pf.PlungeBurst = -0.5f;
                Assert.AreEqual(0f, pf.PlungeBurst, 1e-4f);
                pf.PlungeBurst = 0.65f;
                Assert.AreEqual(0.65f, pf.PlungeBurst, 1e-4f);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void FishBoids_PlungeShockwaveAndSlipstream_WorkWithoutHandGesture()
        {
            var go = new GameObject("TestFish");
            try
            {
                var fish = go.AddComponent<FishBoids>();
                fish.Presence = 1f;
                fish.FollowSwimmerWhenNoGesture = true;
                GestureBus.SetPose("");
                PerformerState.Valid = true;
                PerformerState.Velocity = new Vector3(3.2f, -0.5f, 0f);
                PerformerState.Speed = PerformerState.Velocity.magnitude;

                fish.TriggerPlungeShockwave(0.9f);
                fish.UpdateGesture(0.15f);
                Assert.Greater(fish.FlowAmount, 0.3f, "Expected plunge shockwave scatter to activate FlowAmount");

                // After shockwave fades, fast horizontal/vertical swimming should drive slipstream without hand pose
                for (int i = 0; i < 40; i++) fish.UpdateGesture(0.1f);
                Assert.Greater(fish.FlowAmount, 0.3f, "Expected slipstream FollowFlight to stay active while swimming fast");
            }
            finally
            {
                PerformerState.Valid = false;
                PerformerState.Velocity = Vector3.zero;
                PerformerState.Speed = 0f;
                Object.DestroyImmediate(go);
            }
        }
    }
}
